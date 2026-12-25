using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public class FrameProbe : MonoBehaviour
{
    public int framesToMeasure = 300;
    public int warmupFrames = 30;

    bool running;
    int warm;
    readonly List<float> times = new List<float>();
    string lastReport = "";

    void Update()
    {
        if (WorldController.MapOpen) return;
        if (!running) return;
        if (warm < warmupFrames)
        {
            warm++;
            if (warm == warmupFrames) PerfStats.Reset();
            return;
        }
        times.Add(Time.unscaledDeltaTime * 1000f);
        if (times.Count >= framesToMeasure) Finish();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen) return;
        Event e = Event.current;
        if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F7 && !running)
        {
            times.Clear();
            warm = 0;
            running = true;
            lastReport = "Замер идёт...";
        }
        if (!WorldController.HudHidden && lastReport.Length > 0)
            GUI.Label(new Rect(10, Screen.height - 60, 600, 50), lastReport);
    }

    void Finish()
    {
        running = false;
        int n = times.Count;
        List<float> s = new List<float>(times);
        s.Sort();
        float median = s[n / 2];
        float p95 = s[Mathf.Min(n - 1, (int)(n * 0.95f))];
        float max = s[n - 1];
        float sum = 0f;
        foreach (float t in times) sum += t;
        float avg = sum / n;

        double sim = PerfStats.ToMs(PerfStats.simTicks) / n;
        double simStep = PerfStats.simSteps > 0 ? PerfStats.ToMs(PerfStats.simTicks) / PerfStats.simSteps : 0;
        double simMax = PerfStats.ToMs(PerfStats.simMaxTicks);
        double render = PerfStats.ToMs(PerfStats.renderTicks) / n;
        double flush = PerfStats.ToMs(PerfStats.flushTicks) / n;
        double rebuild = PerfStats.ToMs(PerfStats.rebuildTicks) / n;
        double prep = render - flush;
        double assemble = prep - rebuild;
        double gui = PerfStats.ToMs(PerfStats.guiTicks) / n;
        double input = PerfStats.ToMs(PerfStats.inputTicks) / n;
        double other = avg - sim - render - gui - input;
        double cubes = (double)PerfStats.cubes / n;
        double chRebuilt = (double)PerfStats.chunksRebuilt / n;
        double chTotal = (double)PerfStats.chunksTotal / n;

        var sb = new StringBuilder();
        sb.AppendLine("FrameProbe " + System.DateTime.Now);
        sb.AppendLine("Кадров: " + n + ", vSync: " + QualitySettings.vSyncCount + ", targetFrameRate: " + Application.targetFrameRate);
        sb.AppendLine("Кадр, мс: медиана " + median.ToString("F2") + ", среднее " + avg.ToString("F2") + ", p95 " + p95.ToString("F2") + ", макс " + max.ToString("F2"));
        sb.AppendLine("FPS по медиане: " + (1000f / median).ToString("F1"));
        sb.AppendLine("Режим: " + (Application.isEditor ? "редактор" : "сборка"));
        sb.AppendLine("Среднее за кадр, мс: тик " + sim.ToString("F2") + ", рендер всего " + render.ToString("F2")
            + " (подготовка " + prep.ToString("F2") + " = пересборка " + rebuild.ToString("F2") + " + сборка " + assemble.ToString("F2")
            + ", вывод " + flush.ToString("F2") + "), OnGUI " + gui.ToString("F2")
            + ", ввод " + input.ToString("F2") + ", остальное " + other.ToString("F2"));
        sb.AppendLine("Чанков пересобрано за кадр (среднее): " + chRebuilt.ToString("F2") + " из " + chTotal.ToString("F0"));
        sb.AppendLine("Тиков за замер: " + PerfStats.simSteps + ", средний тик " + simStep.ToString("F2") + " мс, макс тик " + simMax.ToString("F2") + " мс");
        sb.AppendLine("Кубов за кадр (среднее): " + cubes.ToString("F0"));
        lastReport = sb.ToString();
        Debug.Log(lastReport);
        File.AppendAllText(Path.Combine(Application.persistentDataPath, "FrameProbeReport.txt"), lastReport + "\n");
    }
}