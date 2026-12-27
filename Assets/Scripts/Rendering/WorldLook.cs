using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// Временные настройки камеры игры. Исходный профиль сцены остаётся неизменным.
internal sealed class WorldLook
{
    readonly UniversalAdditionalCameraData camera;
    readonly AntialiasingMode originalAA;
    readonly bool originalPost;
    readonly CameraOverrideOption oldDepth, oldColor;
    readonly Volume volume;
    static readonly int Haze = Shader.PropertyToID("_CellHaze");
    readonly Vector4 oldHaze = Shader.GetGlobalVector(Haze);
    readonly Bloom bloom;
    readonly ColorAdjustments grading;
    readonly Vignette vignette;
    readonly Material outline;
    readonly OutlinePass pass;
    bool drawOutline;

    // Собственный проход только у игровой камеры, после непрозрачных объектов.
    // Смешивание аппаратное, без дополнительной копии цвета.
    sealed class OutlinePass : ScriptableRenderPass
    {
        readonly Material material;
        sealed class Data { public Material material; }
        internal OutlinePass(Material material)
        {
            this.material=material;
            renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer frame)
        {
            var resources=frame.Get<UniversalResourceData>();
            using var builder=graph.AddRasterRenderPass<Data>("Voxel depth outline",out var data);
            data.material=material;
            builder.UseTexture(resources.cameraDepthTexture);
            builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.ReadWrite);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Read);
            builder.SetRenderFunc(static (Data d,RasterGraphContext ctx)=>
                ctx.cmd.DrawProcedural(Matrix4x4.identity,d.material,0,MeshTopology.Triangles,3));
        }
    }

    void BeforeCamera(ScriptableRenderContext context,Camera target)
    {
        if(drawOutline && camera && camera.gameObject==target.gameObject)
            camera.scriptableRenderer.EnqueuePass(pass);
    }
#if UNITY_EDITOR
    bool restoreLightIcons;

    void RestoreLightIcons()
    {
        UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        if (!restoreLightIcons) return;
        restoreLightIcons = false;
        UnityEditor.GizmoUtility.SetIconEnabled(typeof(Light), true);
    }

    void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
    {
        if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) RestoreLightIcons();
    }
#endif

    public WorldLook(Camera target)
    {
        var shader=Resources.Load<Shader>("DepthOutline");
        if(shader && shader.isSupported)
        {
            outline=new Material(shader) { hideFlags=HideFlags.HideAndDontSave };
            pass=new OutlinePass(outline);
            RenderPipelineManager.beginCameraRendering+=BeforeCamera;
        }
        camera = target.GetUniversalAdditionalCameraData();
        oldDepth = camera.requiresDepthOption;
        oldColor = camera.requiresColorOption;
        camera.requiresDepthTexture = camera.requiresColorTexture = true;
        originalAA = camera.antialiasing;
        originalPost = camera.renderPostProcessing;
        volume = new GameObject("World visuals").AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 50;
        bloom = volume.profile.Add<Bloom>();
        grading = volume.profile.Add<ColorAdjustments>();
        vignette = volume.profile.Add<Vignette>();
#if UNITY_EDITOR
        // Unity draws a bulb for every pooled point light when Gizmos are visible.
        if (Application.isPlaying && !Application.isBatchMode &&
            UnityEditor.GizmoUtility.TryGetGizmoInfo(typeof(Light), out var info) && info.iconEnabled)
        {
            restoreLightIcons = true;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
            UnityEditor.GizmoUtility.SetIconEnabled(typeof(Light), false);
        }
#endif
    }

    public void Apply(WorldController world)
    {
        bool enabled = world.visualFilters;
        Color c = QualitySettings.activeColorSpace == ColorSpace.Linear ? world.hazeColor.linear : world.hazeColor;
        Shader.SetGlobalVector(Haze, new Vector4(c.r,c.g,c.b, enabled ? world.hazeDensity : 0));
        volume.enabled = enabled;
        camera.renderPostProcessing = enabled || originalPost;
        camera.antialiasing = enabled && world.smoothEdges
            ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : originalAA;
        drawOutline=enabled && outline && world.graphics.depthOutline>0;
        if (!enabled) return;
        if(drawOutline)
        {
            outline.SetFloat("_DepthStep",1.5f*world.voxelSize);
            outline.SetFloat("_Opacity",world.graphics.depthOutline);
        }
        bloom.threshold.Override(1.15f);
        bloom.intensity.Override(world.bloomIntensity);
        grading.contrast.Override(world.contrast);
        grading.saturation.Override(world.saturation);
        vignette.intensity.Override(world.edgeShade);
    }

    internal void Suspend() => drawOutline=false;

    public void Dispose()
    {
        RenderPipelineManager.beginCameraRendering-=BeforeCamera;
        if(outline) Object.Destroy(outline);
#if UNITY_EDITOR
        RestoreLightIcons();
#endif
        Shader.SetGlobalVector(Haze,oldHaze);
        if (camera)
        {
            camera.requiresDepthOption = oldDepth;
            camera.requiresColorOption = oldColor;
            camera.antialiasing = originalAA;
            camera.renderPostProcessing = originalPost;
        }
        if (!volume) return;
        var profile = volume.profile;
        foreach (var component in profile.components) Object.Destroy(component);
        Object.Destroy(profile);
        Object.Destroy(volume.gameObject);
    }
}
