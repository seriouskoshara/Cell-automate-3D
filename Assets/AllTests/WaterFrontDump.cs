using System.Text;
using UnityEngine;

// Диагностика этапа 9: кромка растекающейся воды (фронт). Ничего не проверяет.
// Карта нижнего слоя воды (y=1) по массе клетки и статистика рождений и смертей клеток за окно в 30 тиков.
// Режим 1: обычный. Режим 2: как в игре (адаптивная вода + сон), без карты.
public static class WaterFrontDump
{
    const int SX = 48, SY = 10, SZ = 48;
    const int Window = 30;
    const int Last = 150;

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        RunMode(sb, fix, 0);
        RunMode(sb, fix, 1);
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
        for (int y = 1; y <= 4; y++)
            for (int z = 20; z <= 27; z++)
                for (int x = 20; x <= 27; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);

        if (mode == 1)
        {
            e.sim.useSleep = true;
            e.sim.stepsPerSecond = fix.stepsPerSecond;
            e.sim.adaptiveLiquid = true;
            e.sim.liquidRateMax = 60f;
            e.sim.liquidRateMin = 5f;
            e.sim.liquidShare = 0.25f;
            e.sim.liquidSpeedComp = true;
            e.sim.liquidSpeedMax = 2f;
        }

        sb.AppendLine("##### Режим " + (mode + 1) + ": " + (mode == 0 ? "обычный" : "как в игре (адаптивная вода + сон)") + " #####");
        var prev = new bool[SX * SZ];
        Occupancy(fix, e, prev);
        int births = 0, deaths = 0;
        var cur = new bool[SX * SZ];
        for (int t = 1; t <= Last; t++)
        {
            e.sim.Step();
            Occupancy(fix, e, cur);
            for (int i = 0; i < cur.Length; i++)
            {
                if (cur[i] && !prev[i]) births++;
                else if (!cur[i] && prev[i]) deaths++;
                prev[i] = cur[i];
            }
            if (t % Window == 0)
            {
                Stats(sb, fix, e, t, births, deaths);
                births = 0;
                deaths = 0;
                if (mode == 0 && (t == 60 || t == 150)) Map(sb, fix, e, t);
            }
        }
        sb.AppendLine();
    }

    static void Occupancy(TestFixture fix, TestFixture.Env e, bool[] occ)
    {
        for (int z = 0; z < SZ; z++)
            for (int x = 0; x < SX; x++)
            {
                int i = e.w.Idx(x, 1, z);
                occ[z * SX + x] = e.w.g[i] == fix.idWater && e.w.mass[i] > 0f;
            }
    }

    static void Stats(StringBuilder sb, TestFixture fix, TestFixture.Env e, int tick, int births, int deaths)
    {
        int n0 = 0, n1 = 0, n2 = 0, n3 = 0, nBig = 0;
        double fringeMass = 0, total = 0;
        float minM = float.MaxValue;
        for (int z = 1; z < SZ - 1; z++)
            for (int x = 1; x < SX - 1; x++)
            {
                int i = e.w.Idx(x, 1, z);
                if (e.w.g[i] != fix.idWater) continue;
                float m = e.w.mass[i];
                if (m <= 0f) continue;
                total += m;
                if (m < minM) minM = m;
                if (m < 0.03f) { n0++; fringeMass += m; }
                else if (m < 0.06f) { n1++; fringeMass += m; }
                else if (m < 0.1f) { n2++; fringeMass += m; }
                else if (m < 0.3f) n3++;
                else nBig++;
            }
        sb.AppendLine("тик " + tick + ": клеток <0,03: " + n0 + ", 0,03-0,06: " + n1 + ", 0,06-0,1: " + n2 + ", 0,1-0,3: " + n3 + ", >=0,3: " + nBig
            + ", мин. масса " + (minM == float.MaxValue ? 0f : minM).ToString("F4") + ", масса кромки (<0,1) " + fringeMass.ToString("F3")
            + " из " + total.ToString("F3") + "; за последние " + Window + " тиков родилось " + births + ", умерло " + deaths
            + ", отсечено всего " + e.ops.removedMass.ToString("F3"));
    }

    static void Map(StringBuilder sb, TestFixture fix, TestFixture.Env e, int tick)
    {
        sb.AppendLine("--- тик " + tick + ": нижний слой воды (y=1). . нет, , <0,03, : 0,03-0,06, - 0,06-0,1, + 0,1-0,3, o 0,3-0,8, # >=0,8 ---");
        for (int z = 1; z < SZ - 1; z++)
        {
            var line = new StringBuilder("z" + z.ToString("00") + " ");
            for (int x = 1; x < SX - 1; x++)
            {
                int i = e.w.Idx(x, 1, z);
                char ch = '.';
                if (e.w.g[i] == fix.idWater && e.w.mass[i] > 0f)
                {
                    float m = e.w.mass[i];
                    if (m < 0.03f) ch = ',';
                    else if (m < 0.06f) ch = ':';
                    else if (m < 0.1f) ch = '-';
                    else if (m < 0.3f) ch = '+';
                    else if (m < 0.8f) ch = 'o';
                    else ch = '#';
                }
                line.Append(ch);
            }
            sb.AppendLine(line.ToString());
        }
        sb.AppendLine();
    }
}