using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Restore the scene and pipeline when the sandbox stops.
internal sealed class SceneQuality
{
    Light sun;
    Quaternion rotation;
    Color color, ambient, background;
    float intensity, distance, scale;
    LightShadows shadows;
    UniversalRenderPipelineAsset pipeline;
    Camera camera;
    bool cycling;
    static readonly int NightFill=Shader.PropertyToID("_CellNightFill");
    Vector4 oldFill;
    readonly FrameTiming[] timing = new FrameTiming[1];
    double frame, gpu, cpu;
    int samples, gpuSamples;
    float last;
    string label;

    public float Apply(Camera target, WorldController world)
    {
        var o = world.graphics;
        if (!camera)
        {
            camera = target;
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
        if (!sun)
        {
            sun = RenderSettings.sun;
            if (!sun)
                foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                    if (light.type == LightType.Directional && light.enabled) { sun = light; break; }
            if (!sun) return 1;
            rotation = sun.transform.rotation;
            color = sun.color;
            intensity = sun.intensity;
            shadows = sun.shadows;
        }
        sun.shadows = !world.shadows ? LightShadows.None : o.softShadows ? LightShadows.Soft : LightShadows.Hard;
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
        float high = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.02f,.65f,altitude));
        sun.transform.rotation = Quaternion.Euler(altitude < 0 ? angle+180 : angle,o.azimuth,0);
        sun.color = Color.Lerp(o.moonColor,Color.Lerp(new Color(1,.55f,.29f),color,high),day);
        sun.intensity = intensity * Mathf.Lerp(o.moonlight,o.daylight,day) * Mathf.Sqrt(Mathf.Abs(altitude));
        float exposure = Mathf.Lerp(.18f+.5f*o.moonlight,1,day);
        RenderSettings.ambientLight = Color.Lerp(o.moonColor*.12f,ambient,day);
        // Мягкий рассеянный свет в тени крыши, пропорциональный свету луны.
        Shader.SetGlobalVector(NightFill,(Vector4)o.moonColor*((1-day)*o.moonlight*.27f));
        target.backgroundColor = Color.Lerp(new Color(.016f,.025f,.08f),background,day);
        return exposure;
    }

    void RestoreDay()
    {
        cycling = false;
        Shader.SetGlobalVector(NightFill,oldFill);
        if (sun) { sun.transform.rotation = rotation; sun.intensity = intensity; sun.color = color; }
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
        if (label != null) GUI.Box(new Rect(8,Screen.height-60,Mathf.Min(780,Screen.width-16),26),label);
    }

    public void Dispose()
    {
        if (cycling) RestoreDay();
        if (sun) sun.shadows = shadows;
        if (pipeline) { pipeline.renderScale = scale; pipeline.shadowDistance = distance; }
        camera = null;
        pipeline = null;
        sun = null;
    }
}
