using System.Text;
using UnityEngine;

// Диагностика этапа 9: поверхность воды на границе зон Full и Reduced (уровни симуляции), как в игре.
// Ничего не проверяет, печатает высоты колонок по трём рядам z и вторую разность вдоль x.
public static class WaterZoneDump
{
    const int SX = 64, SY = 10, SZ = 32;
    static readonly int[] DumpTicks = { 90, 240, 480 };
    static readonly int[] Rows = { 4, 16, 28 };

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        for (int mode = 0; mode < 3; mode++)
            RunMode(sb, fix, mode);
    }

    static string ModeName(int mode)
    {
        if (mode == 0) return "без уровней и сна";
        if (mode == 1) return "уровни Full/Reduced + сон";
        return "как в игре: уровни + сон + адаптивная вода";
    }

    static void RunMode(StringBuilder sb, TestFixture fix, int mode)
    {
        var e = new TestFixture.Env();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(fix.reg.kind);
        e.ctx = new SimContext(e.w, e.ops, fix.reg, new SimRandom((uint)fix.seed));
        e.sim = new SimulationManager(e.ctx);

        fix.Basin(e, 0);
        for (int y = 1; y <= 6; y++)
            for (int z = 1; z <= SZ - 2; z++)
                for (int x = 1; x <= 10; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);

        if (mode >= 1)
        {
            e.sim.useLevels = true;
            e.sim.fullRadius = 1;
            e.sim.reducedPeriod = 4;
            e.sim.SetFocus(5, 5, 16);
            e.sim.useSleep = true;
            e.sim.sleepAfter = 20;
        }
        if (mode >= 2)
        {
            e.sim.stepsPerSecond = fix.stepsPerSecond;
            e.sim.adaptiveLiquid = true;
            e.sim.liquidRateMax = 60f;
            e.sim.liquidRateMin = 5f;
            e.sim.liquidShare = 0.25f;
            e.sim.liquidSpeedComp = true;
            e.sim.liquidSpeedMax = 2f;
        }

        float m0 = fix.LiquidMass(e);
        sb.AppendLine("##### Режим " + (mode + 1) + ": " + ModeName(mode) + " #####");
        int next = 0;
        int last = DumpTicks[DumpTicks.Length - 1];
        for (int t = 1; t <= last; t++)
        {
            e.sim.Step();
            if (next < DumpTicks.Length && t == DumpTicks[next])
            {
                Dump(sb, fix, e, t);
                next++;
            }
        }
        float m1 = fix.LiquidMass(e);
        sb.AppendLine("Итог режима " + (mode + 1) + ": масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + (m0 - m1 - e.ops.removedMass).ToString("F4"));
        sb.AppendLine();
    }

    static void Dump(StringBuilder sb, TestFixture fix, TestFixture.Env e, int tick)
    {
        var w = e.w;
        var h = new float[SX * SZ];
        for (int y = 0; y < w.sy; y++)
            for (int z = 0; z < w.sz; z++)
                for (int x = 0; x < w.sx; x++)
                {
                    int i = w.Idx(x, y, z);
                    if (w.g[i] == fix.idWater) h[z * SX + x] += w.mass[i];
                }

        float maxD2 = 0f;
        int maxX = 0, maxZ = 0;
        for (int z = 1; z < SZ - 1; z++)
            for (int x = 2; x < SX - 2; x++)
            {
                float v = h[z * SX + x];
                if (v <= 0f) continue;
                float a = h[z * SX + x - 1], b = h[z * SX + x + 1];
                if (a <= 0f || b <= 0f) continue;
                float d2 = Mathf.Abs(a + b - 2f * v);
                if (d2 > maxD2) { maxD2 = d2; maxX = x; maxZ = z; }
            }

        sb.AppendLine("--- тик " + tick + ": макс. |вторая разность| " + maxD2.ToString("F3") + " в колонке x=" + maxX + ", z=" + maxZ
            + " (границы чанков по x: 15|16, 31|32, 47|48) ---");
        var head = new StringBuilder("x     ");
        for (int x = 1; x < SX - 1; x++) head.Append((x % 10).ToString().PadLeft(3));
        sb.AppendLine(head.ToString());
        for (int r = 0; r < Rows.Length; r++)
        {
            int z = Rows[r];
            var lh = new StringBuilder("z" + z.ToString("00") + " h ");
            var ld = new StringBuilder("z" + z.ToString("00") + " d2");
            for (int x = 1; x < SX - 1; x++)
            {
                float v = h[z * SX + x];
                int hv = Mathf.RoundToInt(v * 10f);
                lh.Append(hv == 0 ? "  ." : hv.ToString().PadLeft(3));
                if (x >= 2 && x <= SX - 3 && v > 0f && h[z * SX + x - 1] > 0f && h[z * SX + x + 1] > 0f)
                {
                    int dv = Mathf.RoundToInt((h[z * SX + x - 1] + h[z * SX + x + 1] - 2f * v) * 100f);
                    ld.Append(dv.ToString().PadLeft(3));
                }
                else ld.Append("  .");
            }
            sb.AppendLine(lh.ToString());
            sb.AppendLine(ld.ToString());
        }
        sb.AppendLine();
    }
}