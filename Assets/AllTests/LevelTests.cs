using System.Text;
using UnityEngine;

// Уровни симуляции (4c): ближний чанк каждый тик, дальний реже, масса через границу Full/Reduced.
public static class LevelTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        // L1: ближний чанк считается каждый тик, дальний раз в 4 тика
        var e1 = fix.Make(128, 32, 128);
        e1.sim.useLevels = true; e1.sim.fullRadius = 1; e1.sim.reducedPeriod = 4;
        e1.sim.SetFocus(10, 10, 10);
        int near = 0, far = 0;
        int farChunk = (0 * e1.w.ncz + 3) * e1.w.ncx + 3;
        for (int t = 0; t < 8; t++)
        {
            e1.sim.Step();
            if (e1.w.chunkActive[0]) near++;
            if (e1.w.chunkActive[farChunk]) far++;
        }
        bool ok1 = near == 8 && far == 2;
        sb.AppendLine("L1 Расписание за 8 тиков: ближний чанк " + near + " раз (ожидается 8), дальний " + far + " (2), активных в последнем тике "
            + e1.sim.activeChunks + " из " + e1.w.chunkCount + " => " + (ok1 ? "PASS" : "FAIL"));

        // L2: при fullRadius на весь мир результат совпадает с выключенными уровнями
        var a = fix.Make(64, 32, 64);
        var b = fix.Make(64, 32, 64);
        b.sim.useLevels = true; b.sim.fullRadius = 99; b.sim.reducedPeriod = 4; b.sim.SetFocus(5, 5, 5);
        foreach (var e in new[] { a, b })
        {
            fix.Basin(e, 3);
            for (int y = 8; y < 14; y++)
                for (int z = 30; z < 36; z++)
                    for (int x = 30; x < 36; x++)
                        e.ops.Create(e.w.Idx(x, y, z), fix.idSand);
        }
        for (int t = 0; t < 150; t++) { a.sim.Step(); b.sim.Step(); }
        int dg = 0, dm = 0;
        for (int i = 0; i < a.w.Length; i++)
        {
            if (a.w.g[i] != b.w.g[i]) dg++;
            if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) dm++;
        }
        sb.AppendLine("L2 Уровни при полном радиусе = без уровней: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));

        // L3: масса воды сохраняется через границы между Full и Reduced
        var e3 = fix.Make(192, 16, 64);
        e3.sim.useLevels = true; e3.sim.fullRadius = 1; e3.sim.reducedPeriod = 4; e3.sim.SetFocus(5, 5, 5);
        fix.Basin(e3, 3);
        float m0 = fix.LiquidMass(e3);
        int minActive = int.MaxValue;
        for (int t = 0; t < 300; t++)
        {
            e3.sim.Step();
            if (e3.sim.activeChunks < minActive) minActive = e3.sim.activeChunks;
        }
        float m1 = fix.LiquidMass(e3);
        float resid = m0 - m1 - e3.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        bool ok3 = pct <= 0.01f && minActive < e3.w.chunkCount;
        sb.AppendLine("L3 Бассейн 192x16x64 через границы Full/Reduced: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e3.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", мин. активных чанков " + minActive + " из " + e3.w.chunkCount + " => " + (ok3 ? "PASS" : "FAIL"));
    }
}
