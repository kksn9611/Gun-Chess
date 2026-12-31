using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds a character prefab from the FBX + JSON pair exported by the Blender character panel.
/// Exporting again under the same name updates model and materials; anything added to the prefab is kept.
/// </summary>
/// <remarks>Folders: Characters/{Player|Test|Shared}/{Name}/{Name}.fbx, .json, .prefab. Code passes the character's folder around.</remarks>
public class CharacterImporter : AssetPostprocessor
{
    private const string Root = "Assets/Characters/";
    private const string PlayerFolder = Root + "Player/"; // only these get BodyLook
    private const string TextureFolder = Root + "Shared/Textures/";
    private const string ShaderName = "GunChess/CharacterToon";
    private const string ModelObject = "Model"; // child that holds the FBX instance and the Animator
    private const float BoneMoved = 0.0001f; // m, the avatar keeps its own copy of the skeleton

    private static readonly HashSet<string> pending = new HashSet<string>();

    // Exported Data //

    [Serializable]
    private class CharacterInfo
    {
        public string name;
        public float lift; // shoe sole height below the bare foot
        public bool kneel; // has a skirt with a kneeling shape (KneelCloth)
        public bool sway; // has sway bones for hair and skirt (SwayMotion, DeathLook)
        public MaterialInfo[] materials;
    }

    [Serializable]
    private class MaterialInfo
    {
        public string name;
        public string baseMap;
        public string tintMask;
        public float[] tint;
        public float[] eyeRight;
        public float[] eyeLeft;
        public float[] shadow;
        public float expression;
        public float eyeRow;
        public float inside; // brightness of the inner side of skirts, 0 = same as outside
        public float opacity; // 0 = exported before this value existed, solid
    }

    // Import Settings //

    // Set from Build instead of OnPreprocessModel/Texture: those callbacks would make Unity reimport every model
    // and texture in the project whenever this script is added.

    private static void SetupModel(ModelImporter importer)
    {
        if (importer.animationType == ModelImporterAnimationType.Human) return; // already set up, keep manual changes

        importer.animationType = ModelImporterAnimationType.Human; // same skeleton as US_Soldier
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = false;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.SaveAndReimport();
    }

    private static void SetupShapes(ModelImporter importer)
    {
        if (importer.importBlendShapes) return;

        importer.importBlendShapes = true;
        importer.importBlendShapeNormals = ModelImporterNormals.Calculate; // Blender does not write shape normals
        importer.SaveAndReimport();
    }

    /// <summary>
    /// Unity guesses eyes and jaw among the bones below the head and picks hair bones. Take those out of the avatar.
    /// </summary>
    private static void SetupSwayAvatar(ModelImporter importer)
    {
        HumanDescription description = importer.humanDescription;
        HashSet<string> bones = new HashSet<string>();
        Dictionary<string, Vector3> places = new Dictionary<string, Vector3>();
        foreach (Transform t in AssetDatabase.LoadAssetAtPath<GameObject>(importer.assetPath).GetComponentsInChildren<Transform>(true))
        {
            if (IsSwayBone(t.name)) bones.Add(t.name);
            if (t.parent != null) places[t.name] = t.localPosition;
        }

        HashSet<string> known = new HashSet<string>();
        bool moved = false;
        foreach (SkeletonBone b in description.skeleton)
        {
            if (IsSwayBone(b.name)) known.Add(b.name);
            moved |= places.TryGetValue(b.name, out Vector3 place) && Vector3.Distance(place, b.position) > BoneMoved;
        }
        if (moved || !bones.SetEquals(known)) // exported again with other hair or proportions: map the skeleton anew
        {
            description.human = new HumanBone[0];
            description.skeleton = new SkeletonBone[0];
            importer.humanDescription = description;
            importer.SaveAndReimport();
            description = importer.humanDescription;
        }

        HumanBone[] body = Array.FindAll(description.human, h => !IsSwayBone(h.boneName));
        if (body.Length == description.human.Length) return;
        description.human = body;
        importer.humanDescription = description;
        importer.SaveAndReimport();
    }

    private static bool IsSwayBone(string bone) => bone.StartsWith("Sway");

    private static void SetupTexture(string path)
    {
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer.wrapMode == TextureWrapMode.Clamp) return; // already set up, keep manual changes

        importer.wrapMode = TextureWrapMode.Clamp;
        importer.sRGBTexture = !Path.GetFileNameWithoutExtension(path).EndsWith("Mask");
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.SaveAndReimport();
    }

    // Build //

    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        foreach (string path in imported)
        {
            if (!path.StartsWith(Root)) continue;
            string folder = Path.GetDirectoryName(path).Replace('\\', '/');
            if (path == JsonPath(folder) || path == ModelPath(folder)) pending.Add(folder);
        }
        ScheduleBuild();
    }

    /// <summary>
    /// Pick up characters whose build was lost to a domain reload.
    /// </summary>
    [InitializeOnLoadMethod]
    private static void FindUnbuilt()
    {
        foreach (string folder in CharacterFolders())
            if (!File.Exists(PrefabPath(folder))) pending.Add(folder);
        ScheduleBuild();
    }

    private static void ScheduleBuild()
    {
        if (pending.Count == 0) return;
        EditorApplication.update -= BuildPending;
        EditorApplication.update += BuildPending; // assets cannot be created during import; delayCall stalls while unfocused
    }

    private static string JsonPath(string folder) => $"{folder}/{Path.GetFileName(folder)}.json";
    private static string ModelPath(string folder) => $"{folder}/{Path.GetFileName(folder)}.fbx";
    private static string PrefabPath(string folder) => $"{folder}/{Path.GetFileName(folder)}.prefab";

    private static List<string> CharacterFolders()
    {
        List<string> folders = new List<string>();
        if (!Directory.Exists(Root)) return folders;
        foreach (string group in Directory.GetDirectories(Root))
            foreach (string path in Directory.GetDirectories(group))
            {
                string folder = path.Replace('\\', '/');
                if (File.Exists(JsonPath(folder))) folders.Add(folder);
            }
        return folders;
    }

    private static void BuildPending()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= BuildPending;

        string[] folders = new string[pending.Count];
        pending.CopyTo(folders);
        pending.Clear();
        foreach (string folder in folders) Build(folder);
    }

    [MenuItem("Tools/Characters/Rebuild All")]
    private static void RebuildAll()
    {
        foreach (string folder in CharacterFolders()) Build(folder);
    }

    private static void Build(string folder)
    {
        string character = Path.GetFileName(folder);
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonPath(folder));
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath(folder));
        if (json == null || model == null) return; // the other file has not arrived yet

        CharacterInfo info = JsonUtility.FromJson<CharacterInfo>(json.text);
        Shader shader = Shader.Find(ShaderName);
        if (info?.materials == null || shader == null)
        {
            Debug.LogError($"[CharacterImporter] {character}: {(shader == null ? "shader " + ShaderName + " not found" : "invalid JSON")}");
            return;
        }

        SetupModel((ModelImporter)AssetImporter.GetAtPath(ModelPath(folder)));
        if (info.kneel || info.sway) SetupShapes((ModelImporter)AssetImporter.GetAtPath(ModelPath(folder)));
        if (info.sway) SetupSwayAvatar((ModelImporter)AssetImporter.GetAtPath(ModelPath(folder)));
        AssignMaterials(folder, info, shader);
        SavePrefab(folder, info);
        Debug.Log($"[CharacterImporter] {character} ready: {PrefabPath(folder)}");
    }

    /// <summary>
    /// Write the exported colors into material assets and make the FBX use them.
    /// </summary>
    private static void AssignMaterials(string folder, CharacterInfo info, Shader shader)
    {
        string character = Path.GetFileName(folder);
        if (!AssetDatabase.IsValidFolder(folder + "/Materials")) AssetDatabase.CreateFolder(folder, "Materials");

        ModelImporter importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath(folder));
        Dictionary<AssetImporter.SourceAssetIdentifier, UnityEngine.Object> map = importer.GetExternalObjectMap();
        bool remapped = false;

        foreach (MaterialInfo m in info.materials)
        {
            string path = $"{folder}/Materials/{m.name}.mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetTexture("_BaseMap", LoadTexture(character, m.baseMap));
            material.SetTexture("_TintMask", LoadTexture(character, m.tintMask));
            material.SetColor("_BaseColor", ToColor(m.tint));
            material.SetColor("_EyeRight", ToColor(m.eyeRight));
            material.SetColor("_EyeLeft", ToColor(m.eyeLeft));
            material.SetColor("_ShadowColor", ToColor(m.shadow));
            material.SetFloat("_Expression", m.expression);
            material.SetFloat("_EyeRow", m.eyeRow);
            material.SetFloat("_InsideShade", m.inside > 0f ? m.inside : 1f);
            material.SetFloat("_Part", PartOf(m.name));
            SetOpacity(material, m.opacity > 0f ? m.opacity : 1f);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material); // not SaveAssets, which would also write unrelated dirty assets

            AssetImporter.SourceAssetIdentifier id = new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name);
            if (map.TryGetValue(id, out UnityEngine.Object current) && current == material) continue;
            importer.AddRemap(id, material);
            remapped = true;
        }
        if (remapped) importer.SaveAndReimport();
    }

    /// <summary>
    /// Create the prefab once; later exports only touch the model height and the cloth scripts, since the nested FBX updates itself.
    /// </summary>
    private static void SavePrefab(string folder, CharacterInfo info)
    {
        string character = Path.GetFileName(folder);
        string path = PrefabPath(folder);
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            Transform child = contents.transform.Find(ModelObject);
            if (child == null) Debug.LogWarning($"[CharacterImporter] {character}: '{ModelObject}' child not found, height not updated");
            else
            {
                bool changed = SetScripts(child.gameObject, info, folder);
                if (!Mathf.Approximately(child.localPosition.y, info.lift))
                {
                    child.localPosition = new Vector3(child.localPosition.x, info.lift, child.localPosition.z);
                    changed = true;
                }
                if (changed) PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            PrefabUtility.UnloadPrefabContents(contents);
            return;
        }

        var scene = EditorSceneManager.NewPreviewScene(); // keeps the open scene clean
        try
        {
            GameObject root = new GameObject(character);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath(folder)), root.transform);
            model.name = ModelObject;
            model.transform.localPosition = new Vector3(0f, info.lift, 0f);
            model.GetComponent<Animator>().applyRootMotion = false; // units are moved by code
            SetScripts(model, info, folder);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    // Helpers //

    /// <summary>
    /// Make a material see-through below 1. It still writes depth, so only its front layer is drawn.
    /// </summary>
    private static void SetOpacity(Material material, float opacity)
    {
        bool clear = opacity < 1f;
        Color tint = material.GetColor("_BaseColor");
        tint.a = opacity;
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_SrcBlend", (float)(clear ? BlendMode.SrcAlpha : BlendMode.One));
        material.SetFloat("_DstBlend", (float)(clear ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
        material.SetFloat("_Cull", (float)(clear ? CullMode.Back : CullMode.Off));
        material.renderQueue = clear ? (int)RenderQueue.Transparent : -1; // -1 = from the shader
    }

    /// <summary>
    /// Add or remove the scripts the character needs. Returns true when the object changed.
    /// </summary>
    private static bool SetScripts(GameObject model, CharacterInfo info, string folder)
    {
        bool changed = SetScript<KneelCloth>(model, info.kneel);
        changed |= SetScript<SwayMotion>(model, info.sway);
        changed |= SetScript<DeathLook>(model, info.sway);
        changed |= SetScript<BodyLook>(model, folder.StartsWith(PlayerFolder));
        return changed;
    }

    private static bool SetScript<T>(GameObject model, bool wanted) where T : MonoBehaviour
    {
        T script = model.GetComponent<T>();
        if (wanted == (script != null)) return false;
        if (wanted) model.AddComponent<T>();
        else UnityEngine.Object.DestroyImmediate(script);
        return true;
    }

    /// <summary>What the shader needs to know about a surface: 1 hair, 2 eyes and mouth, 0 anything else</summary>
    private static float PartOf(string material)
    {
        if (material.StartsWith("M_Hair")) return 1f;
        return material.StartsWith("M_Eyes") || material.StartsWith("M_Mouth") ? 2f : 0f;
    }

    private static Texture2D LoadTexture(string character, string texture)
    {
        if (string.IsNullOrEmpty(texture)) return null; // shader default is white
        string path = $"{TextureFolder}{texture}.png";
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
        {
            Debug.LogWarning($"[CharacterImporter] {character}: texture {texture} not found");
            return null;
        }
        SetupTexture(path);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Color ToColor(float[] c) => c != null && c.Length >= 3 ? new Color(c[0], c[1], c[2]) : Color.white;
}
