using System.Text;
using UnityEngine;

// Сон чанков (4c-2): каменный пол засыпает, правка будит соседа, столб воды сохраняет массу.
public static class SleepTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        // S1: мир из одного камня засыпает целиком
        var e = fix.Make(64, 32, 64);
        e.sim.useSleep = true;
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 64; x++)
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
        for (int t = 0; t < 32; t++) e.sim.Step();
        bool ok1 = e.sim.sleepingChunks == e.w.chunkCount && e.sim.activeChunks == 0;
        sb.AppendLine("S1 Каменный пол: спит " + e.sim.sleepingChunks + " из " + e.w.chunkCount + ", активных " + e.sim.activeChunks
            + " (ожидается все спят, 0 активных) => " + (ok1 ? "PASS" : "FAIL"));

        // S2: правка на границе чанка будит чанк и соседа, песок падает, затем всё снова засыпает
        e.ops.Create(e.w.Idx(31, 10, 10), fix.idSand);
        e.sim.Step();
        int woke = e.sim.activeChunks;
        for (int t = 0; t < 80; t++) e.sim.Step();
        bool landed = e.w.g[e.w.Idx(31, 4, 10)] == fix.idSand && fix.CountId(e, fix.idSand) == 1;
        for (int t = 0; t < 60; t++) e.sim.Step();
        bool again = e.sim.sleepingChunks == e.w.chunkCount;
        bool ok2 = woke == 2 && landed && again;
        sb.AppendLine("S2 Песок на границе чанков: проснулось " + woke + " (ожидается 2), упал на пол " + landed
            + ", снова спят все " + again + " => " + (ok2 ? "PASS" : "FAIL"));

        // S3: вода из столба со сном сохраняет массу, часть чанков засыпает
        var c1 = fix.ColumnWorld();
        float m0 = fix.LiquidMass(c1);
        for (int t = 0; t < 600; t++) c1.sim.Step();
        float m1 = fix.LiquidMass(c1);
        float resid = m0 - m1 - c1.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        int slept = c1.sim.sleepingChunks;
        bool ok3 = pct <= 0.01f && slept >= 1;
        sb.AppendLine("S3 Столб воды 600 тиков со сном: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + c1.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", спит " + slept + " из " + c1.w.chunkCount + " => " + (ok3 ? "PASS" : "FAIL"));

        // S4: детерминизм со сном
        var c2 = fix.ColumnWorld();
        for (int t = 0; t < 600; t++) c2.sim.Step();
        int dg = 0, dm = 0;
        for (int i = 0; i < c1.w.Length; i++)
        {
            if (c1.w.g[i] != c2.w.g[i]) dg++;
            if (Mathf.Abs(c1.w.mass[i] - c2.w.mass[i]) > 1e-6f) dm++;
        }
        sb.AppendLine("S4 Два прогона столба со сном: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));

        foreach (float mass in new[] { .25f, .125f })
        {
            var drop = fix.Make(32, 32, 1);
            SlowWater(drop.sim);
            var w = drop.w;
            for (int x = 0; x < 32; x++) drop.ops.Create(w.Idx(x, 15, 0), fix.idStone);
            int src = w.Idx(17, 16, 0), dst = w.Idx(17, 0, 0);
            drop.ops.Create(src, fix.idWater, mass);
            for (int t = 0; t < 700; t++) drop.sim.Step();
            bool asleep = w.chunkSleep[w.ChunkOf(src)] && w.mass[src] == mass;
            drop.ops.Clear(w.Idx(17, 15, 0));
            bool awake = !w.chunkSleep[w.ChunkOf(src)];
            for (int t = 0; t < 32; t++) drop.sim.Step();
            bool fell = w.g[src] == 0;
            for (int t = 0; t < 1300; t++) drop.sim.Step();
            bool ok = asleep && awake && fell && w.g[dst] == fix.idWater && w.mass[dst] == mass
                && fix.LiquidMass(drop) == mass && w.chunkSleep[w.ChunkOf(dst)];
            sb.AppendLine($"S5 Вода {mass} после удаления опоры на границе чанков, падение и повторный сон => {(ok ? "PASS" : "FAIL")}");
        }

        var channel = fix.Make(48, 1, 1);
        SlowWater(channel.sim);
        channel.ops.Create(channel.w.Idx(15, 0, 0), fix.idStone);
        for (int x = 16; x < 47; x++)
            channel.ops.Create(channel.w.Idx(x, 0, 0), fix.idWater, x == 16 ? .5f : .25f);
        for (int t = 0; t < 800; t++) channel.sim.Step();
        bool flat = channel.sim.sleepingChunks == channel.w.chunkCount;
        for (int x = 16; x < 48; x++)
            flat &= channel.w.mass[channel.w.Idx(x, 0, 0)] == .25f;
        sb.AppendLine("S6 Выравнивание через два чанка Reduced с разными фазами => " + (flat ? "PASS" : "FAIL"));
    }

    static void SlowWater(SimulationManager sim)
    {
        sim.useSleep = sim.useLevels = sim.adaptiveLiquid = true;
        sim.sleepAfter = 20;
        sim.fullRadius = 0;
        sim.reducedPeriod = 32;
        sim.stepsPerSecond = 60;
        sim.liquidRateMin = sim.liquidRateMax = 15;
        sim.SetFocus(0, 0, 0);
    }
}
