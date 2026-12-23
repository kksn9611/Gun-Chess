using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds a character prefab from the FBX + JSON pair exported by the Blender character panel.
/// Exporting again under the same name updates model and materials; anything added to the prefab is kept.
/// </summary>
public class CharacterImporter : AssetPostprocessor
{
    private const string Root = "Assets/Characters/";
    private const string TextureFolder = Root + "Shared/Textures/";
    private const string ShaderName = "GunChess/CharacterToon";
    private const string ModelObject = "Model"; // child that holds the FBX instance and the Animator

    private static readonly HashSet<string> pending = new HashSet<string>();

    // Exported Data //

    [Serializable]
    private class CharacterInfo
    {
        public string name;
        public float lift; // shoe sole height below the bare foot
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
            string character = Path.GetFileNameWithoutExtension(path);
            if (path == JsonPath(character) || path == ModelPath(character)) pending.Add(character);
        }
        ScheduleBuild();
    }

    /// <summary>
    /// Pick up characters whose build was lost to a domain reload.
    /// </summary>
    [InitializeOnLoadMethod]
    private static void FindUnbuilt()
    {
        if (!Directory.Exists(Root)) return;
        foreach (string folder in Directory.GetDirectories(Root))
        {
            string character = Path.GetFileName(folder);
            if (File.Exists(JsonPath(character)) && !File.Exists(PrefabPath(character))) pending.Add(character);
        }
        ScheduleBuild();
    }

    private static void ScheduleBuild()
    {
        if (pending.Count == 0) return;
        EditorApplication.update -= BuildPending;
        EditorApplication.update += BuildPending; // assets cannot be created during import; delayCall stalls while unfocused
    }

    private static string JsonPath(string character) => $"{Root}{character}/{character}.json";
    private static string ModelPath(string character) => $"{Root}{character}/{character}.fbx";
    private static string PrefabPath(string character) => $"{Root}{character}/{character}.prefab";

    private static void BuildPending()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= BuildPending;

        string[] names = new string[pending.Count];
        pending.CopyTo(names);
        pending.Clear();
        foreach (string character in names) Build(character);
    }

    [MenuItem("Tools/Characters/Rebuild All")]
    private static void RebuildAll()
    {
        if (!AssetDatabase.IsValidFolder(Root.TrimEnd('/'))) return;
        foreach (string folder in AssetDatabase.GetSubFolders(Root.TrimEnd('/'))) Build(Path.GetFileName(folder));
    }

    private static void Build(string character)
    {
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonPath(character));
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath(character));
        if (json == null || model == null) return; // the other file has not arrived yet

        CharacterInfo info = JsonUtility.FromJson<CharacterInfo>(json.text);
        Shader shader = Shader.Find(ShaderName);
        if (info?.materials == null || shader == null)
        {
            Debug.LogError($"[CharacterImporter] {character}: {(shader == null ? "shader " + ShaderName + " not found" : "invalid JSON")}");
            return;
        }

        SetupModel((ModelImporter)AssetImporter.GetAtPath(ModelPath(character)));
        AssignMaterials(character, info, shader);
        SavePrefab(character, info.lift);
        Debug.Log($"[CharacterImporter] {character} ready: {PrefabPath(character)}");
    }

    /// <summary>
    /// Write the exported colors into material assets and make the FBX use them.
    /// </summary>
    private static void AssignMaterials(string character, CharacterInfo info, Shader shader)
    {
        string folder = $"{Root}{character}/Materials";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Root + character, "Materials");

        ModelImporter importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath(character));
        Dictionary<AssetImporter.SourceAssetIdentifier, UnityEngine.Object> map = importer.GetExternalObjectMap();
        bool remapped = false;

        foreach (MaterialInfo m in info.materials)
        {
            string path = $"{folder}/{m.name}.mat";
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
    /// Create the prefab once; later exports only touch the model height, since the nested FBX updates itself.
    /// </summary>
    private static void SavePrefab(string character, float lift)
    {
        string path = PrefabPath(character);
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            Transform child = contents.transform.Find(ModelObject);
            if (child == null) Debug.LogWarning($"[CharacterImporter] {character}: '{ModelObject}' child not found, height not updated");
            else if (!Mathf.Approximately(child.localPosition.y, lift))
            {
                child.localPosition = new Vector3(child.localPosition.x, lift, child.localPosition.z);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            PrefabUtility.UnloadPrefabContents(contents);
            return;
        }

        var scene = EditorSceneManager.NewPreviewScene(); // keeps the open scene clean
        try
        {
            GameObject root = new GameObject(character);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath(character)), root.transform);
            model.name = ModelObject;
            model.transform.localPosition = new Vector3(0f, lift, 0f);
            model.GetComponent<Animator>().applyRootMotion = false; // units are moved by code
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    // Helpers //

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
