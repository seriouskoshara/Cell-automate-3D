using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Restore the scene and pipeline when the sandbox stops.
internal sealed class SceneQuality
{
    // Сцену может использовать и редактор. На выходе возвращаем ровно те
    // направленные источники, которые работали до запуска игрового вида.
    readonly System.Collections.Generic.List<Light> directional = new();
    Color ambient, background;
    float distance, scale;
    UniversalRenderPipelineAsset pipeline;
    Camera camera;
    bool cycling;
    internal float Night { get; private set; }
    static readonly int NightFill=Shader.PropertyToID("_CellNightFill");
    Vector4 oldFill;
    readonly FrameTiming[] timing = new FrameTiming[1];
    double frame, gpu, cpu;
    int samples, gpuSamples;
    float last;
    string label;

    internal static float NightExposure(float moonlight) => .10f+.43f*moonlight;

    // Направление от наблюдателя к луне. Вместе с часами меняются и диск,
    // и освещённые грани. Никакого дополнительного источника теней.
    internal static Vector3 MoonDirection(RenderOptions options)
    {
        float hour = options.cycle ? options.hour : 12;
        float altitude = 22 * Mathf.Cos(hour * 15 * Mathf.Deg2Rad);
        return Quaternion.Euler(-altitude, options.azimuth + hour * 15, 0) * Vector3.forward;
    }

    // Уровень применяется к освещению до тоновой коррекции камеры.
    internal static float AmbientScale(RenderOptions o, float night) =>
        Mathf.Lerp(1, Mathf.Clamp01(o.nightAmbient * .01f), night);

    public float Apply(Camera target, WorldController world)
    {
        var o = world.graphics;
        if (!camera)
        {
            camera = target;
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (light.type == LightType.Directional && light.enabled)
                {
                    directional.Add(light);
                    light.enabled = false;
                }
            background = target.backgroundColor;
            ambient = RenderSettings.ambientLight;
            oldFill=Shader.GetGlobalVector(NightFill);
            pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (pipeline)
            {
                distance = pipeline.shadowDistance;
                scale = pipeline.renderScale;
            }
        }
        if (pipeline)
        {
            float desired = Mathf.Clamp(o.renderScale,.5f,1.25f);
            if (!Mathf.Approximately(pipeline.renderScale,desired)) pipeline.renderScale = desired;
            float range = world.shadows ? o.shadowDistance : 0;
            if (pipeline.shadowDistance != range) pipeline.shadowDistance = range;
        }
        if (!o.cycle)
        {
            if (cycling) RestoreDay();
            return 1;
        }
        cycling = true;
        if (!o.freezeTime && !world.paused)
            o.hour = Mathf.Repeat(o.hour + Time.deltaTime*24/Mathf.Max(1,o.daySeconds),24);
        float angle = (o.hour - 6)*15;
        float altitude = Mathf.Sin(angle*Mathf.Deg2Rad);
        float day = Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.15f,.22f,altitude));
        Night = 1-day;
        // В WorldLight ноль означает, что параметры ещё не заданы (яркость 1).
        float exposure = Mathf.Lerp(NightExposure(o.moonlight),Mathf.Max(.0001f,o.daylight),day);
        RenderSettings.ambientLight = Color.Lerp(o.moonColor*.12f,ambient,day);
        // Мягкий рассеянный свет в тени крыши, пропорциональный свету луны.
        float ambientScale = AmbientScale(o, Night);
        Vector4 fill = (Vector4)o.moonColor * (Night * o.moonlight * .20f);
        fill.w = 1 - ambientScale;
        Shader.SetGlobalVector(NightFill, fill);
        target.backgroundColor = Color.Lerp(new Color(.016f,.025f,.08f) * ambientScale,background,day);
        return exposure;
    }

    void RestoreDay()
    {
        cycling = false;
        Night = 0;
        Shader.SetGlobalVector(NightFill,oldFill);
        if (camera) camera.backgroundColor = background;
        RenderSettings.ambientLight = ambient;
    }

    public void Measure(long start, VoxelRenderer renderer)
    {
        FrameTimingManager.CaptureFrameTimings();
        if (FrameTimingManager.GetLatestTimings(1,timing)>0 && timing[0].gpuFrameTime>0)
        {
            gpu += timing[0].gpuFrameTime;
            gpuSamples++;
        }
        frame += Time.unscaledDeltaTime*1000;
        cpu += PerfStats.ToMs(PerfStats.Now()-start);
        samples++;
        if (Time.unscaledTime-last < .5f) return;
        last = Time.unscaledTime;
        string gpuMs = gpuSamples > 0 ? (gpu/gpuSamples).ToString("F2") : "н/д";
        label = $"{1000*samples/frame:F0} FPS   Кадр {frame/samples:F2} мс   CPU рендер {cpu/samples:F2} мс   GPU {gpuMs} мс   Кубы {renderer.drawn}   Скруглено {renderer.curved}";
        frame = gpu = cpu = samples = gpuSamples = 0;
    }

    public void Draw()
    {
        if (label != null) XenoMenu.Banner(new Rect(8,Screen.height-60,Mathf.Min(780,Screen.width-16),26),label,GunPaint.Ice,12);
    }

    public void Dispose()
    {
        if (cycling) RestoreDay();
        foreach (var source in directional) if (source) source.enabled = true;
        directional.Clear();
        if (pipeline) { pipeline.renderScale = scale; pipeline.shadowDistance = distance; }
        camera = null;
        pipeline = null;
    }
}
