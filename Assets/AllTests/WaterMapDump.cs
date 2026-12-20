using System.Text;
using UnityEngine;

// Диагностика этапа 9: печатает карты высот воды и профиль по слоям. Ничего не проверяет.
// Нужна, чтобы увидеть шахматку на краю воды (береговая линия), которую не ловят усреднённые метрики.
public static class WaterMapDump
{
    const int SX = 24, SY = 10, SZ = 24;

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        var e = Make(fix);
        fix.Basin(e, 0);
        AddBlock(fix, e, 1, 6, 1, 6, 1, SZ - 2);
        int t = 0;
        t = Advance(e, t, 90);
        Dump(sb, fix, e, "Прорыв плотины, тик " + t, 12);
        t = Advance(e, t, 300);
        Dump(sb, fix, e, "Прорыв плотины, тик " + t, 12);

        e = Make(fix);
        fix.Basin(e, 0);
        AddBlock(fix, e, 8, 15, 1, 6, 8, 15);
        t = 0;
        t = Advance(e, t, 60);
        Dump(sb, fix, e, "Плёнка, тик " + t, 12);
        t = Advance(e, t, 300);
        Dump(sb, fix, e, "Плёнка, тик " + t, 12);
    }

    static TestFixture.Env Make(TestFixture fix)
    {
        var e = new TestFixture.Env();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(fix.reg.kind);
        e.ctx = new SimContext(e.w, e.ops, fix.reg, new SimRandom((uint)fix.seed));
        e.sim = new SimulationManager(e.ctx);
        return e;
    }

    static void AddBlock(TestFixture fix, TestFixture.Env e, int x0, int x1, int y0, int y1, int z0, int z1)
    {
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);
    }

    static int Advance(TestFixture.Env e, int from, int to)
    {
        for (int t = from; t < to; t++) e.sim.Step();
        return to;
    }

    static void Dump(StringBuilder sb, TestFixture fix, TestFixture.Env e, string title, int zRow)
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

        sb.AppendLine("--- " + title + ": карта высот колонок (масса x10, точка = пусто), строки z, столбцы x ---");
        var head = new StringBuilder("     ");
        for (int x = 1; x < SX - 1; x++) head.Append(x.ToString().PadLeft(3));
        sb.AppendLine(head.ToString());
        for (int z = 1; z < SZ - 1; z++)
        {
            var line = new StringBuilder("z" + z.ToString("00") + "  ");
            for (int x = 1; x < SX - 1; x++)
            {
                int v = Mathf.RoundToInt(h[z * SX + x] * 10f);
                line.Append(v == 0 ? "  ." : v.ToString().PadLeft(3));
            }
            sb.AppendLine(line.ToString());
        }

        sb.AppendLine("--- " + title + ": профиль по слоям, ряд z=" + zRow + ", масса клетки воды на y=1..7 (точка = нет воды) ---");
        for (int x = 1; x < SX - 1; x++)
        {
            var line = new StringBuilder("x" + x.ToString("00") + "  ");
            for (int y = 1; y <= 7; y++)
            {
                int i = w.Idx(x, y, zRow);
                if (w.g[i] == fix.idWater) line.Append(w.mass[i].ToString("F2").PadLeft(6));
                else line.Append("     .");
            }
            sb.AppendLine(line.ToString());
        }
        sb.AppendLine();
    }
}