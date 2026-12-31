using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// On death the unit plays one of its weapon's death motions at random, the gun and sunglasses fall off, and the eyes close.
/// Visual only; everything is put back when the unit is reset for the next round.
/// </summary>
[DefaultExecutionOrder(10)] // after the animation has placed the hand
public class DeathLook : MonoBehaviour
{
    private const float EyesClose = 0.25f; // seconds after death
    private const float DefaultDrop = 0.32f; // for a death clip that is not in DeathMotions
    private const string DeathSlot = "Death"; // clip name in the base controller
    private const float ClosedEyes = 2f; // column in the face texture
    private const string GlassesPart = "MOD_Eyewear_Sunglasses"; // goggles are strapped on and stay
    private const string HeadBone = "head";

    private static readonly int Expression = Shader.PropertyToID("_Expression");
    private static readonly Vector3 DefaultThrow = new Vector3(0.2f, 0.3f, 0.6f);
    private static readonly System.Random Dice = new System.Random(); // own source, so battle rolls stay the same
    private static readonly Dictionary<(AnimatorOverrideController, AnimationClip), AnimatorOverrideController> Variants =
        new Dictionary<(AnimatorOverrideController, AnimationClip), AnimatorOverrideController>(); // shared by all units

    private UnitAI ai;
    private Animator animator;
    private AnimatorOverrideController controller; // as set on the prefab
    private DeathMotions.Motion[] motions;
    private DeathMotions.Motion motion = new DeathMotions.Motion
        { gunDrop = DefaultDrop, gunThrow = DefaultThrow, glassesDrop = DefaultDrop, glassesThrow = DefaultThrow };
    private SkinnedMeshRenderer face;
    private Transform gun;
    private Vector3 gunLocalPosition;
    private Quaternion gunLocalRotation;
    private FallingItem fallingGun;
    private SkinnedMeshRenderer glasses;
    private Transform head, glassesBone; // the glasses follow glassesBone instead of the head once they are off
    private Transform[] wornBones, looseBones;
    private FallingItem fallingGlasses;

    private bool dead, eyesClosed, gunDropped, glassesDropped;
    private float time;

    private void Awake()
    {
        ai = GetComponentInParent<UnitAI>();
        if (ai == null) { enabled = false; return; } // character shown without a unit

        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.name == "SK_Face") face = r;
            else if (r.name == GlassesPart) glasses = r;
        }
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == "GunSlot" && t.childCount > 0) gun = t.GetChild(0);
        if (gun != null) MeasureGun();
        if (glasses != null) MeasureGlasses();

        animator = ai.GetComponent<Animator>();
        controller = animator.runtimeAnimatorController as AnimatorOverrideController;
        DeathMotions table = Resources.Load<DeathMotions>(DeathMotions.ResourcePath);
        if (controller != null && table != null) motions = table.Find(controller[DeathSlot]);
        PickMotion();

        ai.OnStateChanged += OnStateChanged;
    }

    private void OnDestroy()
    {
        if (ai != null) ai.OnStateChanged -= OnStateChanged;
    }

    private void MeasureGun()
    {
        gunLocalPosition = gun.localPosition;
        gunLocalRotation = gun.localRotation;

        MeshFilter body = null; // largest mesh of the gun
        foreach (MeshFilter m in gun.GetComponentsInChildren<MeshFilter>(true))
            if (m.sharedMesh != null && (body == null || Size(m).magnitude > Size(body).magnitude)) body = m;
        if (body == null) { gun = null; return; }

        Vector3 size = Size(body);
        Vector3 thin = size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
        Vector3 lengthwise = size.x >= size.y && size.x >= size.z ? Vector3.right : size.y >= size.z ? Vector3.up : Vector3.forward;
        Vector3 center = gun.InverseTransformPoint(body.transform.TransformPoint(body.sharedMesh.bounds.center));
        Vector3 thinAxis = gun.InverseTransformDirection(body.transform.TransformDirection(thin));
        Vector3 longAxis = gun.InverseTransformDirection(body.transform.TransformDirection(lengthwise));
        fallingGun = new FallingItem(gun, center, thinAxis, longAxis, Mathf.Min(size.x, size.y, size.z) * 0.5f, Mathf.Max(size.x, size.y, size.z) * 0.5f, false);
    }

    private void MeasureGlasses()
    {
        wornBones = glasses.bones;
        int index = System.Array.FindIndex(wornBones, b => b != null && b.name == HeadBone);
        if (index < 0) { glasses = null; return; }
        head = wornBones[index];

        glassesBone = new GameObject("GlassesBone").transform;
        glassesBone.SetParent(head, false);
        glassesBone.SetParent(ai.transform, true); // same size as the head
        looseBones = (Transform[])wornBones.Clone();
        looseBones[index] = glassesBone;

        Matrix4x4 toHead = glasses.sharedMesh.bindposes[index];
        Bounds bounds = glasses.sharedMesh.bounds; // model space of the mesh: x across the face, z up
        Vector3 half = bounds.extents * head.lossyScale.y;
        fallingGlasses = new FallingItem(glassesBone, toHead.MultiplyPoint3x4(bounds.center), toHead.MultiplyVector(Vector3.forward).normalized,
            toHead.MultiplyVector(Vector3.right).normalized, half.z, half.x, true);
    }

    private static Vector3 Size(MeshFilter m) => Vector3.Scale(m.sharedMesh.bounds.size, Abs(m.transform.lossyScale));
    private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

    // State //

    private void OnStateChanged(UnitState state)
    {
        if (state == UnitState.Dead)
        {
            dead = true;
            eyesClosed = gunDropped = glassesDropped = false;
            time = 0f;
            fallingGun?.Begin();
            fallingGlasses?.Begin();
        }
        else if (dead) Restore();
    }

    private void Restore()
    {
        dead = false;
        PickMotion();
        if (eyesClosed) SetExpression(null);
        if (glassesDropped) glasses.bones = wornBones;
        if (!gunDropped) return;
        gun.localPosition = gunLocalPosition;
        gun.localRotation = gunLocalRotation;
    }

    private void LateUpdate()
    {
        if (!dead) return;
        float dt = Time.deltaTime;
        time += dt;

        if (!eyesClosed && time >= EyesClose)
        {
            eyesClosed = true;
            SetExpression(ClosedEyes);
        }
        if (dt <= 0f) return;
        if (fallingGun != null) MoveGun(dt);
        if (fallingGlasses != null) MoveGlasses(dt);
    }

    // Motion //

    /// <summary>Choose the motion for the next death. Done while alive, so nothing changes at the moment of death.</summary>
    private void PickMotion()
    {
        if (motions == null) return;
        motion = motions[Dice.Next(motions.Length)];
        AnimatorOverrideController wanted = controller[DeathSlot] == motion.clip ? controller : Variant(motion.clip);
        if (animator.runtimeAnimatorController != wanted) animator.runtimeAnimatorController = wanted;
    }

    private AnimatorOverrideController Variant(AnimationClip clip)
    {
        if (Variants.TryGetValue((controller, clip), out AnimatorOverrideController variant) && variant != null) return variant;
        variant = Instantiate(controller);
        variant.name = controller.name;
        variant[DeathSlot] = clip;
        return Variants[(controller, clip)] = variant;
    }

    // Eyes //

    private void SetExpression(float? value)
    {
        if (face == null) return;
        Material[] materials = face.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] == null || !(materials[i].name.StartsWith("M_Eyes") || materials[i].name.StartsWith("M_Mouth"))) continue;
            MaterialPropertyBlock block = null; // null removes the override
            if (value.HasValue)
            {
                block = new MaterialPropertyBlock();
                block.SetFloat(Expression, value.Value);
            }
            face.SetPropertyBlock(block, i);
        }
    }

    // Falling items //

    private void MoveGun(float dt)
    {
        if (gunDropped) { fallingGun.Fall(dt, ai.transform.position.y); return; }
        fallingGun.Follow(dt);
        if (time < motion.gunDrop) return;

        gunDropped = true;
        Vector3 spin = (new Vector3(Roll(), Roll(), Roll()) * 100f + Vector3.up * 60f) * motion.gunThrow.magnitude; // a gun that slips from the hand does not tumble
        fallingGun.Release(ai.transform.TransformDirection(motion.gunThrow), spin); // land beside the body, not under it
    }

    private void MoveGlasses(float dt)
    {
        if (glassesDropped) { fallingGlasses.Fall(dt, ai.transform.position.y); return; }
        if (time < motion.glassesDrop) return;

        glassesDropped = true;
        glassesBone.SetPositionAndRotation(head.position, head.rotation);
        glasses.bones = looseBones;
        Vector3 speed = ai.transform.TransformDirection(motion.glassesThrow) * head.lossyScale.y; // clears the bigger head of a 3 star unit too
        fallingGlasses.Release(speed, Vector3.up * (Roll() * 90f));
    }

    private static float Roll() => (float)Dice.NextDouble() * 2f - 1f; // -1 to 1
}
