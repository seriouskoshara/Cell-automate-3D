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
    float visibleUntil;
    readonly FrameTiming[] timing=new FrameTiming[1];
    double gpuMs;
    int gpuFrames,collections;
    long heap;
    int packed,unpacked;
    double initialCpu,started;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    // GetThreadTimes reports time actually scheduled on one logical processor.
    // GetSystemTimes includes idle time in kernel time. Sample only at F11 boundaries.
    struct CpuSample
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern System.IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GetThreadTimes(System.IntPtr thread,out long start,out long end,out long kernel,out long user);

        long busy,total,main;
        internal static CpuSample Read()
        {
            var sample=new CpuSample();
            if(GetThreadTimes(GetCurrentThread(),out _,out _,out long k,out long u))
                sample.main=k+u;
            if(ParallelSwitch.GetSystemTimes(out long idle,out long kernel,out long user))
            {
                sample.total=kernel+user;
                sample.busy=sample.total-idle;
            }
            return sample;
        }

        internal void Report(StringBuilder sb,CpuSample first,double wallMs)
        {
            if(first.total>0 && total>first.total)
                sb.AppendLine($"CPU всей системы {100d*(busy-first.busy)/(total-first.total):F1}% за время замера");
            if(first.main>0 && main>=first.main && wallMs>0)
            {
                double mainMs=(main-first.main)/10000d;
                sb.AppendLine($"Главный поток Unity {System.Math.Min(100,100*mainMs/wallMs):F1}% времени на одном логическом процессоре");
            }
        }
    }
    CpuSample initialUsage;
#endif

    // Sample only at the endpoints. TotalProcessorTime includes renderer,
    // simulation workers and editor work, and can exceed elapsed wall time.
    internal static double ProcessMs()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        try
        {
            using var process=System.Diagnostics.Process.GetCurrentProcess();
            return process.TotalProcessorTime.TotalMilliseconds;
        }
        catch(System.NotSupportedException){return double.NaN;}
        catch(System.ComponentModel.Win32Exception){return double.NaN;}
#else
        return double.NaN;
#endif
    }

    void StartSample()
    {
        PerfStats.Reset();
        heap=System.GC.GetTotalMemory(false);
        collections=System.GC.CollectionCount(0);
        gpuMs=0;gpuFrames=0;
        packed=GrowthSnapshot.packCount;unpacked=GrowthSnapshot.unpackCount;
        initialCpu=ProcessMs();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        initialUsage=CpuSample.Read();
#endif
        started=Time.realtimeSinceStartupAsDouble;
    }

    void Update()
    {
        if (WorldController.MapOpen) return;
        if (!running) return;
        if (warm < warmupFrames)
        {
            warm++;
            if (warm == warmupFrames) StartSample();
            return;
        }
        if(FrameTimingManager.IsFeatureEnabled())
        {
            FrameTimingManager.CaptureFrameTimings();
            if(FrameTimingManager.GetLatestTimings(1,timing)>0 && timing[0].gpuFrameTime>0)
            {
                gpuMs+=timing[0].gpuFrameTime;
                gpuFrames++;
            }
        }
        times.Add(Time.unscaledDeltaTime * 1000f);
        if (times.Count >= framesToMeasure) Finish();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen) return;
        Event e = Event.current;
        if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F11 && !running)
        {
            times.Clear();
            warm = 0;
            if(warmupFrames<=0)StartSample();
            running = true;
            lastReport = "Замер идёт...";
        }
        if (!WorldController.HudHidden && (running || Time.realtimeSinceStartup<visibleUntil))
            GUI.Label(new Rect(10, Screen.height - 60, Screen.width-20, 50), lastReport);
    }

    void Finish()
    {
        running = false;
        double wall=1000*(Time.realtimeSinceStartupAsDouble-started);
        double cpu=ProcessMs()-initialCpu;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        var usage=CpuSample.Read();
#endif
        int n = times.Count;
        List<float> s = new List<float>(times);
        s.Sort();
        float median = s[n / 2];
        float p95 = s[Mathf.Min(n - 1, (int)(n * 0.95f))];
        float p99=s[Mathf.Min(n-1,(int)(n*.99f))];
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
        double cubes = (double)PerfStats.cubes / n;
        double chRebuilt = (double)PerfStats.chunksRebuilt / n;
        double chTotal = (double)PerfStats.chunksTotal / n;

        var sb = new StringBuilder();
        sb.AppendLine("FrameProbe " + System.DateTime.Now);
        sb.AppendLine("Кадров: " + n + ", vSync: " + QualitySettings.vSyncCount + ", targetFrameRate: " + Application.targetFrameRate);
        sb.AppendLine("Кадр, мс: медиана " + median.ToString("F2") + ", среднее " + avg.ToString("F2") + ", p95 " + p95.ToString("F2") + ", p99 " + p99.ToString("F2") + ", макс " + max.ToString("F2"));
        sb.AppendLine("FPS по медиане: " + (1000f / median).ToString("F1"));
        sb.AppendLine("Режим: " + (Application.isEditor ? "редактор" : "сборка"));
        sb.AppendLine("Среднее за кадр, мс: тик " + sim.ToString("F2") + ", рендер всего " + render.ToString("F2")
            + " (подготовка " + prep.ToString("F2") + " = пересборка " + rebuild.ToString("F2") + " + сборка " + assemble.ToString("F2")
            + ", вывод " + flush.ToString("F2") + "), OnGUI " + gui.ToString("F2")
            + ", ввод " + input.ToString("F2"));
        sb.AppendLine($"Шагов за кадр в среднем {PerfStats.simSteps/(double)n:F2} для клеток и {PerfStats.physicsSteps/(double)n:F2} для физики. Фоновая симуляция может перекрываться с другими этапами.");
        sb.AppendLine($"Сетка мира {PerfStats.ToMs(PerfStats.gridTicks)/n:F2} мс/кадр, в том числе отправка геометрии {PerfStats.ToMs(PerfStats.gridDrawTicks)/n:F2} мс/кадр");
        sb.AppendLine("Чанков пересобрано за кадр (среднее): " + chRebuilt.ToString("F2") + " из " + chTotal.ToString("F0"));
        sb.AppendLine("Тиков за замер: " + PerfStats.simSteps + ", средний тик " + simStep.ToString("F2") + " мс, макс тик " + simMax.ToString("F2") + " мс");
        sb.AppendLine("Кубов за кадр (среднее): " + cubes.ToString("F0"));
        double seconds=System.Math.Max(.001,sum*.001);
        sb.AppendLine($"Клетки {PerfStats.simSteps/seconds:F1} тиков/с, пропущено {PerfStats.droppedSeconds*1000:F1} мс, физика {PerfStats.physicsSteps} шагов, ожидание тика {PerfStats.ToMs(PerfStats.joinTicks)/n:F3} мс/кадр");
        sb.AppendLine($"Свет {PerfStats.lightBytes/1048576d:F2} МиБ, локальных областей {PerfStats.lightPatches}, полных расчётов {PerfStats.lightFull}");
        sb.AppendLine($"GPU, экземпляров до отсева {PerfStats.gpuInstances/n} за кадр, загрузка геометрии {PerfStats.gpuUploadBytes/1048576d:F2} МиБ");
        sb.AppendLine($"Шторы за замер, активных шагов {PerfStats.curtainSteps}, пробуждений {PerfStats.curtainWakes}");
        sb.AppendLine(PerfStats.LoadReport(n));
        if(gpuFrames>0)sb.AppendLine($"Среднее время GPU {gpuMs/gpuFrames:F2} мс по {gpuFrames} отсчётам");
        else sb.AppendLine("Unity не вернула измерения времени GPU");
        sb.AppendLine($"Сборок мусора {System.GC.CollectionCount(0)-collections}, изменение занятой памяти {(System.GC.GetTotalMemory(false)-heap)/1048576d:F1} МиБ");
        sb.AppendLine($"Кадр {Screen.width} × {Screen.height}, {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, {SystemInfo.renderingThreadingMode}");
        if(cpu>0 && wall>0)
        {
            int logical=System.Environment.ProcessorCount;
            sb.AppendLine($"Весь процесс Unity {100*cpu/wall/logical:F1}% CPU, {cpu/n:F2} мс/кадр по всем потокам, в среднем {cpu/wall:F2} из {logical} логических процессоров");
        }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        usage.Report(sb,initialUsage,wall);
#endif
        var population=FindAnyObjectByType<WorldController>()?.Population;
        if(population!=null)
        {
            var data=population.GrowthStorage();
            sb.AppendLine($"Цикл {population.clock?.cycle}, население {data.total}, выгружено мутантов {data.unloaded}. "+
                $"Событий {data.count}, массивы состояния и пересадки {data.history/1024d:F1} КиБ, "+
                $"сжатых снимков {data.snapshots} ({data.saved/1024d:F1} КиБ). "+
                $"За замер упаковано {GrowthSnapshot.packCount-packed}, распаковано {GrowthSnapshot.unpackCount-unpacked}.");
        }
        lastReport=$"Кадр {median:F1} мс, p95 {p95:F1} мс, p99 {p99:F1} мс. Пик существ {PerfStats.activePeak}. Отчёт в FrameProbeReport.txt";
        visibleUntil=Time.realtimeSinceStartup+10;
        var report=sb.ToString();
        Debug.Log(report);
        File.AppendAllText(Path.Combine(Application.persistentDataPath, "FrameProbeReport.txt"), report + "\n");
    }
}
internal sealed partial class VillagePopulation
{
    // Count unique payloads, including sleeping residents. Children may
    // share both an older checkpoint and events with their parent.
    internal (int total,int unloaded,int count,int snapshots,long history,long saved) GrowthStorage()
    {
        var snapshots=new HashSet<byte[]>();
        var events=new HashSet<GrowthEvent>();
        long saved=0,history=0;
        int unloaded=0;
        foreach(var c in all)
        {
            if(c.body==null && c.HasGrowth)unloaded++;
            if(c.checkpoint!=null && snapshots.Add(c.checkpoint))saved+=c.checkpoint.LongLength;
            foreach(var e in c.history)
                if(events.Add(e))
                {
                    history+=4L*((e.cuts?.Length??0)+(e.stateParts?.Length??0)+(e.controls?.Length??0)+
                        (e.injuries?.Length??0)+(e.contents?.Length??0));
                    history+=2L*(e.tissue?.Length??0);
                }
        }
        return (all.Count,unloaded,events.Count,snapshots.Count,history,saved);
    }
}
