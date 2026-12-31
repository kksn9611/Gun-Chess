using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Applies BoardLook to every game and scene view camera. Adds its passes from code, so renderer assets,
/// scenes and materials stay untouched and nothing is drawn while an option is off.
/// </summary>
public static class BoardLookRenderer
{
    private const string MapObject = "Map"; // scene root that holds the board
    private const int LastOpaqueQueue = 2500;
    private const float InnerLineStep = 0.3f; // depth jump that counts as one part covering another

    private const float FullLift = 0.11f; // brightness added to black at 100 %

    private static readonly int ShadeId = Shader.PropertyToID("_LookShade");
    private static readonly int ToneId = Shader.PropertyToID("_LookTone");
    private static readonly int SourceId = Shader.PropertyToID("_LookSource");
    private static readonly int MapId = Shader.PropertyToID("_LookMap");
    private static readonly int MaskId = Shader.PropertyToID("_LookMask");
    private static readonly int OutlineId = Shader.PropertyToID("_LookOutline");
    private static readonly ShaderTagId MaskTag = new ShaderTagId("UnitMask");

    private static BoardLook look;
    private static Material material;
    private static readonly MapPass mapPass = new MapPass();
    private static readonly OutlinePass outlinePass = new OutlinePass();
    private static readonly List<(Renderer renderer, int submesh)> mapParts = new List<(Renderer, int)>();
    private static bool mapDirty = true;

    /// <summary>Shows the original look without changing the saved options</summary>
    public static bool ShowOriginal { get; set; }

    // Setup //

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    private static void InitEditor()
    {
        UnityEditor.EditorApplication.hierarchyChanged += MarkMapDirty;
        Init();
    }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        mapDirty = true;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => mapDirty = true;
    private static void MarkMapDirty() => mapDirty = true;

    private static void CollectMap()
    {
        mapDirty = false;
        mapParts.Clear();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != MapObject) continue;
                foreach (MeshRenderer part in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Material[] materials = part.sharedMaterials;
                    for (int m = 0; m < materials.Length; m++)
                        if (materials[m] != null && materials[m].renderQueue <= LastOpaqueQueue) mapParts.Add((part, m));
                }
            }
        }
    }

    // Per Camera //

    private static void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (look == null) look = Resources.Load<BoardLook>(BoardLook.ResourcePath);
        bool active = look != null && look.shader != null && !ShowOriginal
            && (camera.cameraType == CameraType.Game || camera.cameraType == CameraType.SceneView);
        BoardLook.Values values = active ? look.current : default;

        Shader.SetGlobalVector(ShadeId, values.shade ? new Vector4(-values.shadeBottom, values.shadeTop) : Vector4.zero);
        Shader.SetGlobalVector(ToneId, values.tone ? new Vector4(values.toneShadow, values.toneShine, values.toneLift * FullLift) : Vector4.zero);
        if (!values.map && !values.outline) return;

        if (material == null) material = CoreUtils.CreateEngineMaterial(look.shader);
        ScriptableRenderer renderer = camera.TryGetComponent(out UniversalAdditionalCameraData data)
            ? data.scriptableRenderer : UniversalRenderPipeline.asset.scriptableRenderer;

        if (values.map)
        {
            if (mapDirty) CollectMap();
            mapPass.Settings = new Vector4(values.mapMute, values.mapDarken);
            if (mapParts.Count > 0) renderer.EnqueuePass(mapPass);
        }
        if (values.outline)
        {
            outlinePass.Width = values.outlineWidth;
            outlinePass.InnerStep = values.innerLines ? InnerLineStep : 0f;
            renderer.EnqueuePass(outlinePass);
        }
    }

    // Map Color //

    private class MapPass : ScriptableRenderPass
    {
        public Vector4 Settings;

        private class PassData
        {
            public TextureHandle source;
            public Vector4 settings;
        }

        public MapPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            UniversalResourceData resources = frame.Get<UniversalResourceData>();
            TextureDesc desc = graph.GetTextureDesc(resources.activeColorTexture);
            desc.name = "_LookSource";
            desc.clearBuffer = false;
            TextureHandle copy = graph.CreateTexture(desc);
            graph.AddBlitPass(resources.activeColorTexture, copy, Vector2.one, Vector2.zero, passName: "Board Look Copy");

            using var builder = graph.AddRasterRenderPass<PassData>("Board Look Map", out PassData data);
            data.source = copy;
            data.settings = Settings;
            builder.UseTexture(copy);
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
            {
                context.cmd.SetGlobalTexture(SourceId, d.source);
                context.cmd.SetGlobalVector(MapId, d.settings);
                foreach ((Renderer part, int submesh) in mapParts)
                {
                    if (part == null) { mapDirty = true; continue; } // destroyed since the last scan
                    if (part.isVisible && part.enabled && part.gameObject.activeInHierarchy) context.cmd.DrawRenderer(part, material, submesh, 0);
                }
            });
        }
    }

    // Outline //

    private class OutlinePass : ScriptableRenderPass
    {
        public float Width;
        public float InnerStep;

        private class PassData
        {
            public RendererListHandle units;
            public TextureHandle mask;
            public Vector4 settings;
        }

        public OutlinePass()
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; // tiles and effects blend over the line correctly
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            UniversalResourceData resources = frame.Get<UniversalResourceData>();
            UniversalRenderingData rendering = frame.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frame.Get<UniversalCameraData>();

            TextureDesc desc = graph.GetTextureDesc(resources.activeColorTexture);
            desc.name = "_LookMask";
            desc.format = GraphicsFormat.R32_SFloat;
            desc.clearBuffer = true;
            desc.clearColor = Color.clear;
            TextureHandle mask = graph.CreateTexture(desc);

            DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(MaskTag, rendering, cameraData,
                frame.Get<UniversalLightData>(), SortingCriteria.CommonOpaque);
            var list = new RendererListParams(rendering.cullResults, drawing, new FilteringSettings(RenderQueueRange.all)); // all: see-through decorations keep their outline

            using (var builder = graph.AddRasterRenderPass<PassData>("Board Look Unit Mask", out PassData data))
            {
                data.units = graph.CreateRendererList(list);
                builder.UseRendererList(data.units);
                builder.SetRenderAttachment(mask, 0);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) => context.cmd.DrawRendererList(d.units));
            }

            using (var builder = graph.AddRasterRenderPass<PassData>("Board Look Outline", out PassData data))
            {
                data.mask = mask;
                data.settings = new Vector4(Width * cameraData.cameraTargetDescriptor.height / 1080f, InnerStep);
                builder.UseTexture(mask);
                builder.SetRenderAttachment(resources.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalTexture(MaskId, d.mask);
                    context.cmd.SetGlobalVector(OutlineId, d.settings);
                    context.cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3);
                });
            }
        }
    }
}
