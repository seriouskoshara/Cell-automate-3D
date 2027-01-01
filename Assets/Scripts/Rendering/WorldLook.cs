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
    static readonly int NightPalette = Shader.PropertyToID("_NightPalette");
    readonly Vector4 oldHaze = Shader.GetGlobalVector(Haze);
    readonly Bloom bloom;
    readonly ColorAdjustments grading;
    readonly Vignette vignette;
    readonly Material outline;
    readonly DepthPass pass;
    readonly Camera view;
    readonly Material sky;
    readonly DepthPass horizonPass = new("Village horizon");
    readonly VillageHorizon horizon = new();
    readonly VillageSkins skins=new();
    internal VillageHorizon Horizon => sky ? horizon : null;
    static readonly int MoonAxis = Shader.PropertyToID("_CellMoonAxis");
    Vector4 moonAxis, previousMoon, previousHaze;
    bool firstPerson;
    float wind;
    readonly DepthPass projectorPass=new("Xeno light",vertices:6);
    internal Material Projector { set => projectorPass.material=value; }
    readonly ChestLight lamp = new ChestLight();
    bool drawOutline;

    // Собственный проход только у игровой камеры, после непрозрачных объектов.
    // Смешивание аппаратное, без дополнительной копии цвета.
    sealed class DepthPass : ScriptableRenderPass
    {
        internal Material material;
        internal Mesh silhouettes,actors;
        internal VillageSkins skins;
        internal System.Collections.Generic.List<Mesh> landscape;
        readonly string label;
        readonly int vertices;
        sealed class Data
        {
            public Material material;
            public int vertices;
            public Mesh silhouettes,actors;
            public VillageSkins skins;
            public System.Collections.Generic.List<Mesh> landscape;
        }
        internal DepthPass(string label,Material material=null,int vertices=3)
        {
            this.label=label;
            this.material=material;
            this.vertices=vertices;
            renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }
        public override void RecordRenderGraph(RenderGraph graph,ContextContainer frame)
        {
            var resources=frame.Get<UniversalResourceData>();
            using var builder=graph.AddRasterRenderPass<Data>(label,out var data);
            data.material=material;
            data.vertices=vertices;
            data.silhouettes=silhouettes;
            data.landscape=silhouettes ? landscape : null;
            data.actors=actors;
            data.skins=silhouettes ? skins : null;
            builder.UseTexture(resources.cameraDepthTexture);
            builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.ReadWrite);
            if(data.silhouettes || data.actors)
            {
                // За плоскостью отсечения у деревни своя глубина. Нельзя
                // перезаписывать глубину игры, нужную воде, лучу и проекции.
                var depth=graph.GetTextureDesc(resources.activeDepthTexture);
                depth.name="Village horizon depth";
                depth.depthBufferBits=DepthBits.Depth24;
                depth.clearBuffer=true;
                builder.SetRenderAttachmentDepth(builder.CreateTransientTexture(depth),AccessFlags.Write);
            }
            else builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Read);
            builder.SetRenderFunc(static (Data d,RasterGraphContext ctx)=>
            {
                if(d.silhouettes) ctx.cmd.DrawMesh(d.silhouettes,Matrix4x4.identity,d.material,0,1);
                if(d.actors) ctx.cmd.DrawMesh(d.actors,Matrix4x4.identity,d.material,0,1);
                d.skins?.Draw(ctx.cmd,d.material);
                if(d.landscape!=null)
                    foreach(var page in d.landscape)
                        ctx.cmd.DrawMesh(page,Matrix4x4.identity,d.material,0,1);
                ctx.cmd.DrawProcedural(Matrix4x4.identity,d.material,0,MeshTopology.Triangles,d.vertices);
            });
        }
    }

    void BeforeCamera(ScriptableRenderContext context,Camera target)
    {
        if(!camera || camera.gameObject!=target.gameObject) return;
        // Режим освещения игровой камеры не зависит от поддержки VillageSky.
        if(firstPerson)
        {
            previousHaze=Shader.GetGlobalVector(Haze);
            Shader.SetGlobalVector(Haze,Vector4.zero);
            previousMoon=Shader.GetGlobalVector(MoonAxis);
            Shader.SetGlobalVector(MoonAxis,moonAxis);
        }
        if(lamp.Active) camera.scriptableRenderer.EnqueuePass(lamp);
        if(drawOutline) camera.scriptableRenderer.EnqueuePass(pass);
        if(horizonPass.material) camera.scriptableRenderer.EnqueuePass(horizonPass);
        if(projectorPass.material) camera.scriptableRenderer.EnqueuePass(projectorPass);
    }

    void AfterCamera(ScriptableRenderContext context, Camera target)
    {
        if(target!=view) return;
        if(firstPerson)
        {
            Shader.SetGlobalVector(Haze,previousHaze);
            Shader.SetGlobalVector(MoonAxis,previousMoon);
        }
        if(lamp.Active) lamp.ClearCamera();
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
        view=target;
        var horizonShader=Resources.Load<Shader>("VillageSky");
        if(horizonShader && horizonShader.isSupported)
            sky=new Material(horizonShader) { hideFlags=HideFlags.HideAndDontSave };
        var shader=Resources.Load<Shader>("DepthOutline");
        if(shader && shader.isSupported)
        {
            outline=new Material(shader) { hideFlags=HideFlags.HideAndDontSave };
            pass=new DepthPass("Voxel depth outline",outline);
        }
        camera = target.GetUniversalAdditionalCameraData();
        RenderPipelineManager.beginCameraRendering+=BeforeCamera;
        RenderPipelineManager.endCameraRendering+=AfterCamera;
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

    internal void ObserveRoofs(VoxelWorld world,VillagePlan plan)=>horizon.ObserveRoofs(world,plan);

    public void Apply(WorldController world, float night)
    {
        lamp.Update(world);
        var o = world.graphics;
        firstPerson=world.FirstPerson;
        if(!firstPerson && horizon.Ready)
        {
            horizonPass.actors=horizonPass.silhouettes=null;
            horizonPass.landscape=null;
            // Сохраняем подготовленный план до смены мира. Это также
            // оставляет прежние преграды для выпущенных снарядов.
        }
        horizonPass.material=firstPerson ? sky : null;
        if(firstPerson)
        {
            var axis=SceneQuality.MoonDirection(o);
            moonAxis=new Vector4(axis.x,axis.y,axis.z,1);
        }
        if(horizonPass.material)
        {
            if(!world.paused) wind+=Time.deltaTime;
            sky.SetVector("_SkyTime",new Vector4(night, o.moonlight, o.nightAmbient*.01f, wind));
            var village=world.Voxels?.buildings?.village;
            horizon.vista.Prepare(village,world.voxelSize);
            horizonPass.silhouettes=horizon.Update(village,view.transform.position,world.voxelSize);
            horizonPass.landscape=horizon.vista.Select(view,horizon.ViewDepth);
            horizonPass.skins=skins;
            horizonPass.actors=horizonPass.silhouettes ? horizon.People(view,world.Population,skins) : null;
            sky.SetVector("_TreeFocus",horizon.TreeFocus);
            sky.SetVector("_VillageGrid",new Vector4(1f/world.voxelSize,(VillagePlan.Ground+1)*world.voxelSize,
                horizonPass.silhouettes ? 1f : 0f,horizon.vista.Ready ? horizon.ViewDepth : VillageHorizon.GroundRange));
        }
        float moon = o.nightAmbient * .01f * Mathf.Clamp01(o.moonlight / .32f);
        Shader.SetGlobalVector(NightPalette, new Vector4(night * .01f * o.nightPalette,
            1f / world.voxelSize, moon, world.Voxels?.HasPointLights == true ? 1 : 0));
        bool enabled = world.visualFilters;
        Color c = Color.Lerp(world.hazeColor,world.graphics.moonColor*.18f,night);
        if(QualitySettings.activeColorSpace == ColorSpace.Linear)c=c.linear;
        c *= SceneQuality.AmbientScale(world.graphics, night);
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
        bloom.threshold.Override(Mathf.Lerp(1.15f,.93f,night));
        bloom.intensity.Override(world.bloomIntensity);
        grading.contrast.Override(world.contrast);
        grading.saturation.Override(world.saturation);
        vignette.intensity.Override(world.edgeShade);
    }

    internal void Suspend()
    {
        firstPerson=false;
        Projector=null;
        horizonPass.material=null;
        horizonPass.actors=horizonPass.silhouettes=null;
        horizonPass.landscape=null;
        horizon.Dispose();
        skins.Dispose();
        drawOutline=false;
        lamp.Suspend();
        Shader.SetGlobalVector(NightPalette,Vector4.zero);
    }

    public void Dispose()
    {
        RenderPipelineManager.beginCameraRendering-=BeforeCamera;
        RenderPipelineManager.endCameraRendering-=AfterCamera;
        horizon.Dispose();
        skins.Dispose();
        if(sky) Object.Destroy(sky);
        lamp.Dispose();
        Shader.SetGlobalVector(NightPalette,Vector4.zero);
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
