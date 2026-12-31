using UnityEngine;

/// <summary>
/// Drapes a skirt over the raised thigh while kneeling, using the "Kneel" shape made in Blender.
/// Reads the leg pose, so it follows any animation and its transitions.
/// </summary>
public class KneelCloth : MonoBehaviour
{
    private const string ShapeName = "Kneel";

    // Right knee bend in degrees: running and dying stay below 121, kneeling is above 141
    private const float BendStart = 122f;
    private const float BendEnd = 140f;

    private Transform thigh, calf, foot; // right leg
    private SkinnedMeshRenderer[] cloths; // meshes that have the shape
    private int[] shapes; // shape index per mesh
    private float weight; // last applied weight (0-100)

    private void Awake()
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "thigh_r") thigh = t;
            else if (t.name == "calf_r") calf = t;
            else if (t.name == "foot_r") foot = t;
        }

        cloths = System.Array.FindAll(GetComponentsInChildren<SkinnedMeshRenderer>(true), r => FindShape(r) >= 0);
        shapes = System.Array.ConvertAll(cloths, FindShape);
        if (thigh == null || calf == null || foot == null || cloths.Length == 0) enabled = false;
    }

    // Pose Update //

    private void LateUpdate()
    {
        float bend = Vector3.Angle(calf.position - thigh.position, foot.position - calf.position);
        float target = Mathf.SmoothStep(0f, 100f, Mathf.InverseLerp(BendStart, BendEnd, bend));
        if (Mathf.Approximately(target, weight)) return;

        weight = target;
        for (int i = 0; i < cloths.Length; i++) cloths[i].SetBlendShapeWeight(shapes[i], weight);
    }

    // Helpers //

    private static int FindShape(SkinnedMeshRenderer r)
    {
        Mesh mesh = r.sharedMesh;
        for (int i = 0; mesh != null && i < mesh.blendShapeCount; i++)
            if (mesh.GetBlendShapeName(i).EndsWith(ShapeName)) return i; // Unity may prefix the mesh name
        return -1;
    }
}
