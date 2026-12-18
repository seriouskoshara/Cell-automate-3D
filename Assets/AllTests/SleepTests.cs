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
    }
}
