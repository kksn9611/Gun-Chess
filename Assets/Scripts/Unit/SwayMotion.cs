using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Makes hair and skirt follow the body with a delay, using the "Sway" bones and shapes added by the Blender export (sway.py).
/// Runs after the animation and only moves what no clip touches, so it works on top of every motion.
/// </summary>
[DefaultExecutionOrder(10)] // after KneelCloth
public class SwayMotion : MonoBehaviour
{
    private const float Step = 1f / 90f; // physics step in seconds
    private const float MaxSpeed = 15f; // anything faster is a jump to another tile and restarts the sway (running is about 5)
    private const float FloorGap = 0.03f;
    private const float SkirtReach = 0.06f; // hem travel at full shape weight, same as SKIRT in sway.py
    private const float StepAngle = 55f; // thigh lift at full "Step" shape weight, same as STEP in sway.py

    // Tuning //

    /// <summary>How one kind of hair moves.</summary>
    private readonly struct Feel
    {
        public readonly float Frequency; // swings per second
        public readonly float Damping; // 1 = no overshoot
        public readonly float Drag; // seconds the hair trails behind a steady movement
        public readonly float Droop; // how far it hangs down when the head tilts
        public readonly float Outward; // max angle away from the body
        public readonly float Inward; // max angle toward the face, neck or back
        public readonly float Hanging; // max angle while the head is bowed or lying

        public Feel(float frequency, float damping, float drag, float droop, float outward, float inward, float hanging)
        {
            Frequency = frequency; Damping = damping; Drag = drag; Droop = droop; Outward = outward; Inward = inward; Hanging = hanging;
        }
    }

    private static readonly Feel FrontHair = new Feel(3.4f, 0.35f, 0.012f, 0.25f, 14f, 4f, 16f);
    private static readonly Feel BackHair = new Feel(2.9f, 0.32f, 0.022f, 0.40f, 22f, 7f, 28f);
    private static readonly Feel TiedHair = new Feel(2.1f, 0.36f, 0.034f, 1.00f, 26f, 9f, 55f);
    private static readonly Feel Skirt = new Feel(3.0f, 0.38f, 0.016f, 0f, 0f, 0f, 0f);

    // State //

    private class Joint
    {
        public Transform bone, tail;
        public Quaternion rest; // local rotation without sway
        public Vector3 axis; // direction to the tail in bone space
        public Feel feel;
        public Spring spring;
    }

    private struct Spring
    {
        public Vector3 position, velocity, lastTarget;
    }

    private readonly List<Joint> joints = new List<Joint>();
    private Transform head, pelvis;
    private readonly Transform[] thighs = new Transform[2], calves = new Transform[2]; // left, right
    private Quaternion headFrame, pelvisFrame; // bone rotation -> upright character rotation
    private Spring skirtSpring;
    private SkinnedMeshRenderer[] skirts;
    private int[][] shapes; // per skirt: forward, back, left, right, up, kneel
    private int[][] stepShapes; // per skirt: left, right thigh lifted while the back of the cloth hangs
    private bool started;

    private void Awake()
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "head") head = t;
            else if (t.name == "pelvis") pelvis = t;
            else if (t.name == "thigh_l") thighs[0] = t;
            else if (t.name == "thigh_r") thighs[1] = t;
            else if (t.name == "calf_l") calves[0] = t;
            else if (t.name == "calf_r") calves[1] = t;
            else if (t.name.StartsWith("Sway") && t.childCount > 0) joints.Add(CreateJoint(t)); // parents come before children
        }

        skirts = System.Array.FindAll(GetComponentsInChildren<SkinnedMeshRenderer>(true), r => FindShape(r, "SwayF") >= 0);
        shapes = System.Array.ConvertAll(skirts, r => new[]
            { FindShape(r, "SwayF"), FindShape(r, "SwayB"), FindShape(r, "SwayL"), FindShape(r, "SwayR"), FindShape(r, "SwayU"), FindShape(r, "Kneel") });
        stepShapes = System.Array.ConvertAll(skirts, r => new[] { FindShape(r, "StepL"), FindShape(r, "StepR") });

        if (head == null || pelvis == null) { enabled = false; return; }
        headFrame = Quaternion.Inverse(head.rotation) * transform.rotation;
        pelvisFrame = Quaternion.Inverse(pelvis.rotation) * transform.rotation;
    }

    private static Joint CreateJoint(Transform bone)
    {
        Transform tail = bone.GetChild(0);
        char kind = bone.name[4];
        return new Joint
        {
            bone = bone, tail = tail, rest = bone.localRotation, axis = tail.localPosition.normalized,
            feel = kind == 'F' ? FrontHair : kind == 'T' ? TiedHair : BackHair
        };
    }

    private void OnEnable() => started = false;

    // Update //

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return; // paused

        if (Vector3.Distance(pelvis.position, skirtSpring.lastTarget) > MaxSpeed * dt) started = false;
        Quaternion upright = head.rotation * headFrame;
        foreach (Joint joint in joints) SwayHair(joint, upright, dt);
        SwaySkirt(dt);
        started = true;
    }

    private void SwayHair(Joint joint, Quaternion upright, float dt)
    {
        Quaternion rest = joint.bone.parent.rotation * joint.rest;
        Vector3 root = joint.bone.position;
        Vector3 restDirection = rest * joint.axis;
        float length = joint.tail.localPosition.magnitude * joint.bone.lossyScale.x;
        Vector3 droop = (Vector3.down - upright * Vector3.down) * (length * joint.feel.Droop); // zero while the head is upright
        Vector3 target = root + restDirection * length + droop;

        Vector3 swing = Simulate(ref joint.spring, target, joint.feel, dt) + droop;
        Vector3 direction = restDirection * length + swing;
        direction.y = Mathf.Max(direction.y, transform.position.y + FloorGap - root.y); // lie on the floor, not in it

        // Softly limit the angle; tighter toward the head so strands stay out of the face
        Vector3 outward = Vector3.ProjectOnPlane(target - head.position, upright * Vector3.up).normalized;
        float side = Mathf.InverseLerp(-0.6f, 0.6f, Vector3.Dot(swing.normalized, outward));
        float limit = Mathf.Lerp(joint.feel.Inward, joint.feel.Outward, side);
        limit = Mathf.Lerp(limit, joint.feel.Hanging, 1.3f * (1f - Vector3.Dot(upright * Vector3.up, Vector3.up)));
        float angle = Vector3.Angle(restDirection, direction);
        angle = limit * (float)System.Math.Tanh(angle / limit);
        Vector3 turnAxis = Vector3.Cross(restDirection, direction);
        joint.bone.rotation = turnAxis.sqrMagnitude < 1e-10f ? rest : Quaternion.AngleAxis(angle, turnAxis.normalized) * rest;
    }

    private void SwaySkirt(float dt)
    {
        Quaternion frame = pelvis.rotation * pelvisFrame;
        Vector3 swing = Simulate(ref skirtSpring, pelvis.position, Skirt, dt);
        if (skirts.Length == 0) return;

        swing = Quaternion.Inverse(frame) * swing / (SkirtReach * transform.lossyScale.x);
        if (swing.sqrMagnitude > 1e-6f) swing *= (float)System.Math.Tanh(swing.magnitude) / swing.magnitude;

        for (int i = 0; i < skirts.Length; i++)
        {
            int[] shape = shapes[i];
            float free = shape[5] < 0 ? 100f : 100f - skirts[i].GetBlendShapeWeight(shape[5]); // the kneeling shape already fits the legs
            skirts[i].SetBlendShapeWeight(shape[0], Mathf.Max(0f, swing.z) * free);
            skirts[i].SetBlendShapeWeight(shape[1], Mathf.Max(0f, -swing.z) * free);
            skirts[i].SetBlendShapeWeight(shape[2], Mathf.Max(0f, -swing.x) * free);
            skirts[i].SetBlendShapeWeight(shape[3], Mathf.Max(0f, swing.x) * free);
            skirts[i].SetBlendShapeWeight(shape[4], Mathf.Max(0f, swing.y) * free);
            for (int leg = 0; leg < 2; leg++)
                if (stepShapes[i][leg] >= 0) skirts[i].SetBlendShapeWeight(stepShapes[i][leg], ThighLift(leg, frame) * free);
        }
    }

    /// <summary>
    /// How far a thigh is lifted forward, 0 to 1. Measured from the pelvis and from the ground, and the smaller one counts:
    /// with a bowed body and straight legs the cloth hangs along the legs.
    /// </summary>
    private float ThighLift(int leg, Quaternion frame)
    {
        if (thighs[leg] == null || calves[leg] == null) return 0f;
        Vector3 direction = calves[leg].position - thighs[leg].position;
        return Mathf.Clamp01(Mathf.Min(ForwardAngle(direction, frame), ForwardAngle(direction, transform.rotation)) / StepAngle);
    }

    private static float ForwardAngle(Vector3 direction, Quaternion frame)
    {
        direction = Quaternion.Inverse(frame) * direction;
        return Mathf.Atan2(direction.z, -direction.y) * Mathf.Rad2Deg;
    }

    // Helpers //

    /// <summary>Move the spring toward the target and return its offset from it.</summary>
    private Vector3 Simulate(ref Spring spring, Vector3 target, Feel feel, float dt)
    {
        if (!started)
        {
            spring.position = spring.lastTarget = target;
            spring.velocity = Vector3.zero;
            return Vector3.zero;
        }

        int steps = Mathf.Clamp(Mathf.CeilToInt(dt / Step), 1, 12);
        float h = dt / steps, w = 2f * Mathf.PI * feel.Frequency;
        Vector3 from = spring.lastTarget, targetVelocity = (target - from) / dt;
        for (int i = 1; i <= steps; i++)
        {
            Vector3 goal = Vector3.Lerp(from, target, (float)i / steps) - targetVelocity * feel.Drag;
            spring.velocity += (w * w * (goal - spring.position) + 2f * feel.Damping * w * (targetVelocity - spring.velocity)) * h;
            spring.position += spring.velocity * h;
        }
        spring.lastTarget = target;
        return spring.position - target;
    }

    private static int FindShape(SkinnedMeshRenderer r, string shape)
    {
        Mesh mesh = r.sharedMesh;
        for (int i = 0; mesh != null && i < mesh.blendShapeCount; i++)
            if (mesh.GetBlendShapeName(i).EndsWith(shape)) return i; // Unity may prefix the mesh name
        return -1;
    }
}
