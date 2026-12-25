using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// F10: автоматический замер рендера. Четыре прохода (база, свет, грани, без теней), по framesToMeasure кадров каждый.
// Отчёт: экран слева внизу, Console, файл RenderProbeReport.txt в persistentDataPath.
public class RenderProbe : MonoBehaviour
{
    public int warmupFrames = 30;
    public int framesToMeasure = 300;

    class Res
    {
        public string name;
        public List<float> frames = new List<float>();
        public int ftN, gpuN;
        public double curved, cameraMs;
        public int cameraSamples;
        public double cpuTotal, cpuMain, cpuRender, gpu;
        public double batches, setPass, draws, tris, verts, casters, gcAlloc;
        public double renderMs, rebuildMs, flushMs, guiMs, inputMs, cubes, chRebuilt, chTotal;
    }

    static readonly string[] names = { "База", "Свет", "Свет + грани", "Без теней" };
    static readonly bool[] shadowFlags = { true, true, true, false };
    static readonly string[] studyNames = { "Кубы 4/36", "Меш 4/36", "Меш 3/36", "Меш 2/36",
        "Меш 4/24", "Medium 4/36", "Жёсткие 4/36", "Medium 2/24", "Без теней" };
    [System.NonSerialized] public bool studyShadows;
    public System.Action<int> capturePhase;
    int PhaseCount => studyShadows ? studyNames.Length : names.Length;
    UniversalRenderPipelineAsset pipeline;
    UniversalAdditionalLightData sunData;
    int oldCascades;
    SoftShadowQuality oldQuality;
    float oldDistance;
    bool oldChunk, oldSoft, oldSimple;

    readonly List<Res> results = new List<Res>();
    readonly FrameTiming[] ft = new FrameTiming[1];

    bool running;
    int phase;
    int warm;
    Res cur;
    WorldController wc;
    bool origShadows, origGrid, origRounded;
#if UNITY_EDITOR
    // Batch mode has no game view. Submit a real URP camera to an offscreen target.
    public Camera offscreen;
    UnityEngine.Profiling.CustomSampler cameraSampler;
    UnityEngine.Profiling.Recorder cameraRecorder;
    void LateUpdate()
    {
        if (!running || !offscreen) return;
        cameraSampler.Begin();
        try { offscreen.Render(); }
        finally { cameraSampler.End(); }
    }
#endif
    public bool Running => running;
    public string Report => lastReport;
    string status = "";
    string lastReport = "";

    ProfilerRecorder rBatches, rSetPass, rDraws, rTris, rVerts, rCasters, rGc;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindFirstObjectByType<RenderProbe>() != null) return;
        var go = new GameObject("RenderProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<RenderProbe>();
    }

    static double Val(ProfilerRecorder r)
    {
        return r.Valid ? (double)r.LastValue : 0.0;
    }

    public void StartRun()
    {
        if (running) return;
        wc = FindFirstObjectByType<WorldController>();
        if (wc == null) { status = "RenderProbe: WorldController не найден"; return; }

#if UNITY_EDITOR
        if (offscreen)
        {
            cameraSampler = UnityEngine.Profiling.CustomSampler.Create("Voxel offscreen camera",true);
            cameraRecorder = cameraSampler.GetRecorder();
            cameraRecorder.enabled = true;
        }
#endif
        origShadows = wc.shadows;
        origGrid = wc.graphics.cellLight;
        origRounded = wc.graphics.rounded;
        if (studyShadows)
        {
            pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            sunData = RenderSettings.sun.GetUniversalAdditionalLightData();
            oldQuality = sunData.softShadowQuality;
            oldCascades = pipeline.shadowCascadeCount;
            oldDistance = wc.graphics.shadowDistance;
            oldSoft = wc.graphics.softShadows;
            oldSimple = wc.graphics.simpleRoundedShadows;
            oldChunk = wc.graphics.chunkShadows;
        }
        results.Clear();

        rBatches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        rSetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        rDraws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        rTris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        rVerts = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
        rCasters = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");
        rGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");

        phase = 0;
        running = true;
        BeginPhase();
    }

    void BeginPhase()
    {
        cur = new Res { name = studyShadows ? studyNames[phase] : names[phase] };
        wc.shadows = studyShadows ? phase != 8 : shadowFlags[phase];
        wc.graphics.cellLight = studyShadows || phase > 0;
        wc.graphics.rounded = studyShadows || phase >= 2;
        if (studyShadows)
        {
            wc.graphics.simpleRoundedShadows = true;
            wc.graphics.chunkShadows = phase != 0;
            wc.graphics.softShadows = phase != 6;
            wc.graphics.shadowDistance = phase == 4 || phase == 7 ? 24 : 36;
            pipeline.shadowCascadeCount = phase == 2 ? 3 : phase == 3 || phase == 7 ? 2 : 4;
            sunData.softShadowQuality = phase == 5 || phase == 7 ? SoftShadowQuality.Medium : SoftShadowQuality.High;
        }
        warm = 0;
        status = "Замер: " + cur.name + " (" + (phase + 1) + "/" + PhaseCount + ")...";
    }

    void Update()
    {
        if (WorldController.MapOpen) return;
        if (!running) return;
        if (!wc) { StopRun(); return; }

        FrameTimingManager.CaptureFrameTimings();

        if (warm < warmupFrames)
        {
            warm++;
            if (warm == warmupFrames) PerfStats.Reset();
            return;
        }

        cur.frames.Add(Time.unscaledDeltaTime * 1000f);
        cur.curved += wc.Voxels.curved;
#if UNITY_EDITOR
        if (offscreen && cameraRecorder.gpuSampleBlockCount > 0)
        {
            cur.cameraSamples++;
            cur.cameraMs += cameraRecorder.gpuElapsedNanoseconds / 1000000.0;
        }
#endif
        cur.batches += Val(rBatches);
        cur.setPass += Val(rSetPass);
        cur.draws += Val(rDraws);
        cur.tris += Val(rTris);
        cur.verts += Val(rVerts);
        cur.casters += Val(rCasters);
        cur.gcAlloc += Val(rGc);

        uint got = FrameTimingManager.GetLatestTimings(1, ft);
        if (got > 0 && ft[0].cpuFrameTime > 0.0)
        {
            cur.ftN++;
            cur.cpuTotal += ft[0].cpuFrameTime;
            cur.cpuMain += ft[0].cpuMainThreadFrameTime;
            cur.cpuRender += ft[0].cpuRenderThreadFrameTime;
            if (ft[0].gpuFrameTime > 0) { cur.gpu += ft[0].gpuFrameTime; cur.gpuN++; }
        }

        if (cur.frames.Count >= framesToMeasure) EndPhase();
    }

    void EndPhase()
    {
        int n = cur.frames.Count;
        cur.batches /= n; cur.setPass /= n; cur.draws /= n; cur.tris /= n;
        cur.verts /= n; cur.casters /= n; cur.gcAlloc /= n;
        if (cur.ftN > 0)
        {
            cur.cpuTotal /= cur.ftN; cur.cpuMain /= cur.ftN;
            cur.cpuRender /= cur.ftN;
        }
        cur.renderMs = PerfStats.ToMs(PerfStats.renderTicks) / n;
        cur.rebuildMs = PerfStats.ToMs(PerfStats.rebuildTicks) / n;
        cur.flushMs = PerfStats.ToMs(PerfStats.flushTicks) / n;
        cur.guiMs = PerfStats.ToMs(PerfStats.guiTicks) / n;
        cur.inputMs = PerfStats.ToMs(PerfStats.inputTicks) / n;
        cur.cubes = (double)PerfStats.cubes / n;
        cur.chRebuilt = (double)PerfStats.chunksRebuilt / n;
        cur.chTotal = (double)PerfStats.chunksTotal / n;

        if (cur.cameraSamples>0) cur.cameraMs /= cur.cameraSamples;
        cur.curved /= n;
        if (cur.gpuN > 0) cur.gpu /= cur.gpuN;
        results.Add(cur);
        capturePhase?.Invoke(phase);
        phase++;
        if (phase < PhaseCount) BeginPhase();
        else Finish();
    }

    void OnDisable()
    {
        if (running) StopRun();
    }

    void StopRun()
    {
        running = false;
#if UNITY_EDITOR
        if (cameraRecorder != null) cameraRecorder.enabled = false;
#endif
        if (wc)
        {
            wc.shadows = origShadows;
            wc.graphics.cellLight = origGrid;
            wc.graphics.rounded = origRounded;
            if (studyShadows)
            {
                wc.graphics.chunkShadows = oldChunk;
                wc.graphics.simpleRoundedShadows = oldSimple;
                wc.graphics.softShadows = oldSoft;
                wc.graphics.shadowDistance = oldDistance;
                if (pipeline) pipeline.shadowCascadeCount = oldCascades;
                if (sunData) sunData.softShadowQuality = oldQuality;
            }
        }
        Dispose(ref rBatches); Dispose(ref rSetPass); Dispose(ref rDraws); Dispose(ref rTris);
        Dispose(ref rVerts); Dispose(ref rCasters); Dispose(ref rGc);

    }

    void Finish()
    {
        StopRun();
        lastReport = BuildReport();
        status = "Готово. Отчёт: Console и " + Path.Combine(Application.persistentDataPath, "RenderProbeReport.txt");
        Debug.Log(lastReport);
        File.AppendAllText(Path.Combine(Application.persistentDataPath, "RenderProbeReport.txt"), lastReport + "\n");
    }

    static void Dispose(ref ProfilerRecorder r)
    {
        if (r.Valid) r.Dispose();
    }

    static float Median(List<float> l)
    {
        var s = new List<float>(l);
        s.Sort();
        return s[s.Count / 2];
    }

    static float P95(List<float> l)
    {
        var s = new List<float>(l);
        s.Sort();
        return s[Mathf.Min(s.Count - 1, (int)(s.Count * 0.95f))];
    }

    static float Max(List<float> l)
    {
        float m = 0f;
        foreach (float v in l) if (v > m) m = v;
        return m;
    }

    static float Avg(List<float> l)
    {
        float s = 0f;
        foreach (float v in l) s += v;
        return s / l.Count;
    }

    static string Verdict(Res r)
    {
        if (r.ftN == 0) return "FrameTimingManager не дал данных (нужна сборка или включить Frame Timing Stats)";
        if (r.cameraSamples > 0) return "Измерена камера GPU, полное время GPU — отдельный счётчик";
        if (r.gpuN == 0) return "Время GPU недоступно, узкое место не определено";
        if (r.gpu > 0.0 && r.gpu >= r.cpuMain && r.gpu >= r.cpuRender) return "упор в GPU";
        if (r.cpuRender >= r.cpuMain) return "упор в рендер-поток CPU (подготовка и отправка отрисовки)";
        return "упор в главный поток CPU";
    }

    string Row(string label, System.Func<Res, string> f)
    {
        var sb = new StringBuilder(label.PadRight(34));
        for (int i = 0; i < results.Count; i++) sb.Append(f(results[i]).PadLeft(16));
        return sb.ToString();
    }

    string BuildReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("RenderProbe " + System.DateTime.Now);
        sb.AppendLine("Режим: " + (Application.isEditor ? "РЕДАКТОР (цифры завышены, лучше сборка)" : "сборка"));
#if UNITY_EDITOR
        if (offscreen) sb.AppendLine($"Камера URP: {offscreen.pixelWidth}x{offscreen.pixelHeight}, отдельная RenderTexture");
#endif
        sb.AppendLine("Экран: " + Screen.width + "x" + Screen.height + ", vSync " + QualitySettings.vSyncCount
            + ", targetFrameRate " + Application.targetFrameRate);
        sb.AppendLine("GPU: " + SystemInfo.graphicsDeviceName + ", CPU: " + SystemInfo.processorType
            + " x" + SystemInfo.processorCount);
        var rp = GraphicsSettings.currentRenderPipeline;
        sb.AppendLine("Render pipeline: " + (rp != null ? rp.name : "Built-in"));
        sb.AppendLine("Сетка: " + wc.sx + "x" + wc.sy + "x" + wc.sz + ", кадров на проход: " + framesToMeasure
            + ", simInBackground: " + wc.simInBackground);
        sb.AppendLine($"Скругление до {wc.graphics.roundDistance:F1} м, простые тени кубов: {wc.graphics.simpleRoundedShadows}, шагов света: {wc.graphics.lightSteps}");
        sb.AppendLine("FrameTimingManager: " + (FrameTimingManager.IsFeatureEnabled() ? "включён" : "выключен"));
        sb.AppendLine();

        var head = new StringBuilder("".PadRight(34));
        for (int i = 0; i < results.Count; i++) head.Append(results[i].name.PadLeft(16));
        sb.AppendLine(head.ToString());
        sb.AppendLine(Row("Кадр медиана, мс", r => Median(r.frames).ToString("F2")));
        sb.AppendLine(Row("Кадр среднее, мс", r => Avg(r.frames).ToString("F2")));
        sb.AppendLine(Row("Кадр p95, мс", r => P95(r.frames).ToString("F2")));
        sb.AppendLine(Row("Кадр макс, мс", r => Max(r.frames).ToString("F2")));
        sb.AppendLine(Row("FPS по медиане", r => (1000f / Median(r.frames)).ToString("F1")));
        sb.AppendLine(Row("CPU кадр (FrameTiming), мс", r => r.cpuTotal.ToString("F2")));
        sb.AppendLine(Row("  главный поток, мс", r => r.cpuMain.ToString("F2")));
        sb.AppendLine(Row("  рендер-поток, мс", r => r.cpuRender.ToString("F2")));
        sb.AppendLine(Row("  GPU, мс", r => r.gpuN > 0 ? r.gpu.ToString("F2") : "н/д"));
        if (results.Exists(r => r.cameraSamples > 0))
            sb.AppendLine(Row("  GPU камеры, мс",r=>r.cameraSamples>0?r.cameraMs.ToString("F2"):"н/д"));
        sb.AppendLine(Row("Скруглено кубов", r => r.curved.ToString("F0")));
        sb.AppendLine(Row("Рендер VoxelRenderer всего, мс", r => r.renderMs.ToString("F2")));
        sb.AppendLine(Row("  пересборка чанков, мс", r => r.rebuildMs.ToString("F2")));
        sb.AppendLine(Row("  вывод (RenderMeshInstanced), мс", r => r.flushMs.ToString("F2")));
        sb.AppendLine(Row("OnGUI, мс", r => r.guiMs.ToString("F2")));
        sb.AppendLine(Row("Ввод, мс", r => r.inputMs.ToString("F2")));
        sb.AppendLine(Row("Кубов за кадр", r => r.cubes.ToString("F0")));
        sb.AppendLine(Row("Чанков пересобрано за кадр", r => r.chRebuilt.ToString("F2") + "/" + r.chTotal.ToString("F0")));
        sb.AppendLine(Row("Batches", r => r.batches.ToString("F0")));
        sb.AppendLine(Row("SetPass calls", r => r.setPass.ToString("F0")));
        sb.AppendLine(Row("Draw calls", r => r.draws.ToString("F0")));
        sb.AppendLine(Row("Треугольники", r => r.tris.ToString("F0")));
        sb.AppendLine(Row("Вершины", r => r.verts.ToString("F0")));
        sb.AppendLine(Row("Источники теней (casters)", r => r.casters.ToString("F0")));
        sb.AppendLine(Row("GC alloc за кадр, байт", r => r.gcAlloc.ToString("F0")));
        sb.AppendLine();
        for (int i = 0; i < results.Count; i++)
            sb.AppendLine("Вывод [" + results[i].name + "]: " + Verdict(results[i]));
        if (results.Count == 4)
        {
            float a = Median(results[2].frames), b = Median(results[3].frames);
            sb.AppendLine("Выигрыш от отключения теней: " + (a - b).ToString("F2") + " мс на кадр ("
                + (a > 0f ? ((a - b) / a * 100f).ToString("F0") : "0") + "%)");
        }
        return sb.ToString();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen) return;
        Event e = Event.current;
        if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F10 && !running)
            StartRun();

        string t = running ? status : (lastReport.Length > 0 ? status + "\n" + lastReport : status);
        if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && !running)
        {
            status = lastReport = "";
            return;
        }
        if (WorldController.HudHidden || t.Length == 0 || Application.isBatchMode) return;
        var panel = new Rect(10,10,Mathf.Min(Screen.width-20,960),Mathf.Min(Screen.height-20,running ? 52 : 720));
        GUI.DrawTexture(panel, Texture2D.blackTexture);
        GUI.Label(new Rect(panel.x+8,panel.y+6,panel.width-16,panel.height-12),t);
    }
}
