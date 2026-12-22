using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

// Замер производительности для AllTests (F9): тик симуляции в нескольких сценариях и подготовка рендера.
// Мир 128x64x128, как в WorldController по умолчанию. Рендер проверяется на тестовом мире с кубами
// размером 0.001, чтобы они не мешались в сцене; нагрузка на CPU такая же. Тени в замере выключены.
public static class PerfBench
{
    class E
    {
        public VoxelWorld w;
        public CellOperations ops;
        public SimContext ctx;
        public SimulationManager sim;
    }

    const int SX = 128, SY = 64, SZ = 128;

    static E Make(MaterialRegistry reg, int seed)
    {
        var e = new E();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(reg.kind);
        e.ctx = new SimContext(e.w, e.ops, reg, new SimRandom((uint)seed));
        e.sim = new SimulationManager(e.ctx);
        return e;
    }

    static void Terrain(E e, MaterialLibrary lib, int seed)
    {
        WorldGenerator.Generate(e.w, e.ops, lib, seed, new GenSettings());
        e.w.WakeAll();
    }

    static void Flood(E e, byte idWater)
    {
        for (int y = 30; y < 50; y++)
            for (int z = 40; z < 80; z++)
                for (int x = 40; x < 80; x++)
                {
                    int i = e.w.Idx(x, y, z);
                    if (e.w.g[i] == 0) e.ops.Create(i, idWater, 1f);
                }
        e.w.WakeAll();
    }

    static string Stat(List<double> t, out double avg)
    {
        var s = new List<double>(t);
        s.Sort();
        double sum = 0;
        foreach (var v in t) sum += v;
        avg = sum / t.Count;
        double med = s[s.Count / 2];
        double p95 = s[Math.Min(s.Count - 1, (int)(s.Count * 0.95))];
        double max = s[s.Count - 1];
        return "среднее " + avg.ToString("F2") + " мс, медиана " + med.ToString("F2")
            + ", p95 " + p95.ToString("F2") + ", макс " + max.ToString("F2");
    }

    static double Ms(long t0)
    {
        return (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    // Радиус Full для сценариев с уровнями: 1 чанк вокруг точки отсчёта, остальное Reduced (раз в 4 тика)
    static void Tick(StringBuilder sb, string name, E e, bool sleep, bool levels, int warm, int measure, double budget)
    {
        e.sim.useSleep = sleep;
        e.sim.useLevels = levels;
        e.sim.fullRadius = 1;
        e.sim.reducedPeriod = 4;
        e.sim.SetFocus(SX / 2, 20, SZ / 2);

        for (int t = 0; t < warm; t++) e.sim.Step();

        var times = new List<double>();
        long act = 0, slp = 0;
        PerfStats.Reset();
        int gc0 = GC.CollectionCount(0);
        for (int t = 0; t < measure; t++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            e.sim.Step();
            times.Add(Ms(t0));
            act += e.sim.activeChunks;
            slp += e.sim.sleepingChunks;
        }
        int gc = GC.CollectionCount(0) - gc0;
        string phases = " [фазы, мс/тик: расписание " + (PerfStats.ToMs(PerfStats.phSched) / measure).ToString("F2")
            + ", NormalizeMass " + (PerfStats.ToMs(PerfStats.phNorm) / measure).ToString("F2")
            + ", обход клеток " + (PerfStats.ToMs(PerfStats.phMain) / measure).ToString("F2")
            + ", Flow " + (PerfStats.ToMs(PerfStats.phFlow) / measure).ToString("F2")
            + " (копия массы " + (PerfStats.ToMs(PerfStats.phFlowCopy) / measure).ToString("F2")
            + ", обход " + (PerfStats.ToMs(PerfStats.phFlowMain) / measure).ToString("F2")
            + ", остатки " + (PerfStats.ToMs(PerfStats.phFlowRem) / measure).ToString("F2")
            + $" [заявки {PerfStats.ToMs(PerfStats.phClaims)/measure:F2}, слияния и отбор {PerfStats.ToMs(PerfStats.phResidue)/measure:F2}, поверхность {PerfStats.ToMs(PerfStats.phBalance)/measure:F2}]"
            + ", возврат " + (PerfStats.ToMs(PerfStats.phFlowCommit) / measure).ToString("F2") + ")"
            + ", сон " + (PerfStats.ToMs(PerfStats.phSleep) / measure).ToString("F2") + "]";
        double avg;
        string st = Stat(times, out avg);
        sb.AppendLine(name + ": тик " + st + "; активных чанков в среднем " + (act / (double)measure).ToString("F1")
            + " из " + e.w.chunkCount + ", спит " + (slp / (double)measure).ToString("F1") + "; сборок мусора gen0 " + gc
            + " => " + (avg <= budget ? "в бюджете" : "ВЫШЕ БЮДЖЕТА") + " (" + budget.ToString("F1") + " мс)" + phases);
    }

    static void FloodSmall(E e, byte idWater)
    {
        for (int y = 30; y < 36; y++)
            for (int z = 50; z < 62; z++)
                for (int x = 50; x < 62; x++)
                {
                    int i = e.w.Idx(x, y, z);
                    if (e.w.g[i] == 0) e.ops.Create(i, idWater, 1f);
                }
        e.w.WakeAll();
    }

    // Адаптивная частота воды: частота зависит от измеренного времени, поэтому выводится среднее по замеру
    static void TickAdaptive(StringBuilder sb, string name, E e, float sps, int warm, int measure, double budget)
    {
        e.sim.useSleep = true;
        e.sim.useLevels = true;
        e.sim.fullRadius = 1;
        e.sim.reducedPeriod = 4;
        e.sim.SetFocus(SX / 2, 20, SZ / 2);
        e.sim.stepsPerSecond = sps;
        e.sim.adaptiveLiquid = true;
        e.sim.liquidRateMax = 60f;
        e.sim.liquidRateMin = 5f;
        e.sim.liquidShare = 0.25f;
        e.sim.liquidSpeedComp = true;
        e.sim.liquidSpeedMax = 2f;

        for (int t = 0; t < warm; t++) e.sim.Step();

        PerfStats.Reset();
        var times = new List<double>();
        double rateSum = 0;
        for (int t = 0; t < measure; t++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            e.sim.Step();
            times.Add(Ms(t0));
            rateSum += e.sim.liquidRate;
        }
        double avg;
        string st = Stat(times, out avg);
        double model = e.sim.flowMs > 0.0001f ? e.sim.liquidShare * 1000.0 / e.sim.flowMs : e.sim.liquidRateMax;
        sb.AppendLine(name + ": тик " + st + "; частота воды в среднем " + (rateSum / measure).ToString("F1") + " шаг/с (последняя "
            + e.sim.liquidRate.ToString("F1") + "), Flow " + e.sim.flowMs.ToString("F2") + " мс, модель phi*1000/T_flow = "
            + model.ToString("F1") + " шаг/с; Flow за тик " + (PerfStats.ToMs(PerfStats.phFlow) / measure).ToString("F2") + " мс"
            + " => " + (avg <= budget ? "в бюджете" : "ВЫШЕ БЮДЖЕТА") + " (" + budget.ToString("F1") + " мс)");
    }

    public static void Run(StringBuilder sb, MaterialLibrary lib, MaterialRegistry reg, float stepsPerSecond, int seed, byte idWater)
    {
        double budget = 1000.0 / Math.Max(1f, stepsPerSecond);
        if (Application.isBatchMode)
        {
            bool enabled = SimulationManager.ParallelEnabled;
            int previous = SimulationManager.ParallelThreads;
            try
            {
                foreach (int limit in new[] { 1, 2, 4, 6, 8, 12, 16 })
                {
                    SimulationManager.ParallelEnabled = limit > 1;
                    SimulationManager.ParallelThreads = limit;
                    var flood = Make(reg, seed);
                    Terrain(flood, lib, seed);
                    Flood(flood, idWater);
                    Tick(sb, "MT" + limit + " Потоп", flood, false, false, 5, 60, budget);
                }
            }
            finally
            {
                SimulationManager.ParallelThreads = previous;
                SimulationManager.ParallelEnabled = enabled;
            }
        }
        sb.AppendLine("Система: " + SystemInfo.processorType + ", " + SystemInfo.processorCount + " потоков, " + SystemInfo.graphicsDeviceName
            + ", " + (Application.isEditor ? "редактор" : "сборка"));
        sb.AppendLine("Мир " + SX + "x" + SY + "x" + SZ + " = " + (SX * SY * SZ) + " клеток, бюджет тика " + budget.ToString("F1") + " мс");
        sb.AppendLine("Замер идёт в редакторе с включённой отладкой и поэтому занижает скорость; для итоговых цифр повторить в сборке.");

        // --- Тик симуляции ---
        var e1 = Make(reg, seed);
        Tick(sb, "B1 Пустой мир, без сна", e1, false, false, 10, 60, budget);

        var e2 = Make(reg, seed); Terrain(e2, lib, seed);
        Tick(sb, "B2 Рельеф, без сна и уровней (полный обход)", e2, false, false, 100, 60, budget);

        var e3 = Make(reg, seed); Terrain(e3, lib, seed);
        Tick(sb, "B3 Рельеф, сон, после 300 тиков успокоения", e3, true, false, 300, 60, budget);

        var e4 = Make(reg, seed); Terrain(e4, lib, seed);
        Tick(sb, "B4 Рельеф, сон + уровни (Full 1 чанк, период 4)", e4, true, true, 300, 60, budget);

        var e5 = Make(reg, seed); Terrain(e5, lib, seed); Flood(e5, idWater);
        Tick(sb, "B5 Потоп 40x20x40, без сна", e5, false, false, 0, 60, budget);

        var e6 = Make(reg, seed); Terrain(e6, lib, seed); Flood(e6, idWater);
        Tick(sb, "B6 Потоп 40x20x40, сон + уровни (Full 1 чанк, период 4)", e6, true, true, 0, 60, budget);

        var e7 = Make(reg, seed); Terrain(e7, lib, seed); Flood(e7, idWater);
        TickAdaptive(sb, "B11 Потоп 40x20x40, сон + уровни, адаптивная вода", e7, stepsPerSecond, 60, 120, budget);

        var e8 = Make(reg, seed); Terrain(e8, lib, seed); FloodSmall(e8, idWater);
        TickAdaptive(sb, "B12 Малый объём воды 12x6x12, адаптивная вода", e8, stepsPerSecond, 60, 120, budget);

        // --- Подготовка рендера (CPU) ---
        var er = Make(reg, seed); Terrain(er, lib, seed);
        for (int t = 0; t < 100; t++) er.sim.Step();

        var vr = new VoxelRenderer(er.w, reg);
        vr.voxelSize = 0.001f;
        vr.shadows = false;
        vr.cullChunks = false;
        vr.Refresh(lib);

        PerfStats.Reset();
        long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
        vr.Render();
        double full = Ms(r0);
        sb.AppendLine("B7 Рендер, полная пересборка мира: " + full.ToString("F2") + " мс (пересборка " + PerfStats.ToMs(PerfStats.rebuildTicks).ToString("F2")
            + ", вывод " + PerfStats.ToMs(PerfStats.flushTicks).ToString("F2") + "), кубов " + PerfStats.cubes
            + ", чанков пересобрано " + PerfStats.chunksRebuilt + " из " + PerfStats.chunksTotal);

        int n = 30;
        PerfStats.Reset();
        var rt = new List<double>();
        for (int i = 0; i < n; i++)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            vr.Render();
            rt.Add(Ms(t0));
        }
        double ravg;
        string rs = Stat(rt, out ravg);
        sb.AppendLine("B8 Рендер, мир не менялся: " + rs + " (вывод " + (PerfStats.ToMs(PerfStats.flushTicks) / n).ToString("F2")
            + " мс, пересборка " + (PerfStats.ToMs(PerfStats.rebuildTicks) / n).ToString("F2") + " мс), кубов за кадр " + (PerfStats.cubes / n)
            + ", чанков пересобрано за кадр " + (PerfStats.chunksRebuilt / (double)n).ToString("F2"));

        var ef = Make(reg, seed); Terrain(ef, lib, seed); Flood(ef, idWater);
        ef.sim.useSleep = true;
        var vf = new VoxelRenderer(ef.w, reg);
        vf.voxelSize = 0.001f; vf.shadows = false; vf.cullChunks = false;
        vf.Refresh(lib);
        vf.Render();
        PerfStats.Reset();
        var ft = new List<double>();
        for (int i = 0; i < n; i++)
        {
            ef.sim.Step();
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            vf.Render();
            ft.Add(Ms(t0));
        }
        double favg;
        string fs = Stat(ft, out favg);
        sb.AppendLine("B9 Рендер при активной воде: " + fs + " (вывод " + (PerfStats.ToMs(PerfStats.flushTicks) / n).ToString("F2")
            + " мс, пересборка " + (PerfStats.ToMs(PerfStats.rebuildTicks) / n).ToString("F2") + " мс), кубов за кадр " + (PerfStats.cubes / n)
            + ", чанков пересобрано за кадр " + (PerfStats.chunksRebuilt / (double)n).ToString("F2") + " из " + er.w.chunkCount);

        long mem = GC.GetTotalMemory(false);
        sb.AppendLine("B10 Память управляемой кучи: " + (mem / 1048576.0).ToString("F1") + " МБ");

        PerfStats.Reset();
        Resources.UnloadUnusedAssets();
    }
}
