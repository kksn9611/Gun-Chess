using UnityEngine;

/// <summary>
/// Marks the face for the character shader and keeps the head out of the floor when the unit lies down.
/// The proportions of a character come from Blender (tools/proportion.py) and are not changed here.
/// </summary>
[DefaultExecutionOrder(-10)] // before DeathLook and the hair script read the head
public class BodyLook : MonoBehaviour
{
    private const float FacePart = 2f; // see _Part in CharacterToon.shader
    private const float LyingLift = 0.06f; // the head is this much bigger than the one the motions were made for
    private const float LyingHead = 0.35f, UprightHead = 0.6f; // head heights: on the floor, clearly above it (kneeling is 0.8)

    private static readonly int Part = Shader.PropertyToID("_Part");

    private Transform head;
    private Vector3 headRest; // position on the neck

    private void Awake()
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == "head") head = t;
        MarkFace();
        if (head == null) { enabled = false; return; }
        headRest = head.localPosition;
    }

    /// <summary>The skin material is shared with the body, so the face is marked on its own renderer.</summary>
    private void MarkFace()
    {
        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.name != "SK_Face") continue;
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            block.SetFloat(Part, FacePart);
            for (int i = 0; i < r.sharedMaterials.Length; i++)
                if (r.sharedMaterials[i] != null && r.sharedMaterials[i].name.StartsWith("M_Skin")) r.SetPropertyBlock(block, i); // eyes and mouth belong to DeathLook
        }
    }

    private void LateUpdate()
    {
        float height = transform.InverseTransformPoint(head.parent.TransformPoint(headRest)).y;
        float lift = LyingLift * Mathf.InverseLerp(UprightHead, LyingHead, height);
        head.localPosition = lift > 0f ? headRest + head.parent.InverseTransformVector(transform.TransformVector(Vector3.up * lift)) : headRest;
    }
}
