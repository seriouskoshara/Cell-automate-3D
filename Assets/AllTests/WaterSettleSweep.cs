using System.Text;
using UnityEngine;

// Этап 9: время успокоения воды при разном боковом демпфировании (LiquidSystem.LateralDampMax).
// Бассейн 24x10x24 с двумя слоями воды и блоком сверху; каждые 10 тиков измеряется размах высоты и шахматка.
// Режим 1: один шаг воды за тик. Режим 2: адаптивная вода 15 шаг/с (как в тяжёлой сцене, множитель ограничен 1,0).
// После теста значение LateralDampMax возвращается обратно
public static class WaterSettleSweep
{
    const int SX = 24, SY = 10, SZ = 24;
    const int Ticks = 1500;
    const int Every = 10;
    const float Limit = 0.05f;
    const float Tight = 0.01f;
    const float CheckerLimit = 0.05f;

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        float saved = LiquidSystem.LateralDampMax;
        float[] damps = { 0.5f, 0.7f, 0.85f, 1.0f };
        try
        {
            for (int mode = 0; mode < 2; mode++)
            {
                sb.AppendLine("##### Режим " + (mode + 1) + ": " + (mode == 0 ? "один шаг воды за тик" : "адаптивная вода 15 шаг/с") + " #####");
                for (int k = 0; k < damps.Length; k++)
                {
                    LiquidSystem.LateralDampMax = damps[k];
                    One(sb, fix, mode, damps[k]);
                }
                sb.AppendLine();
            }
        }
        finally
        {
            LiquidSystem.LateralDampMax = saved;
        }
    }

    static void One(StringBuilder sb, TestFixture fix, int mode, float damp)
    {
        var e = new TestFixture.Env();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(fix.reg.kind);
        e.ctx = new SimContext(e.w, e.ops, fix.reg, new SimRandom((uint)fix.seed));
        e.sim = new SimulationManager(e.ctx);
        fix.Basin(e, 2);
        for (int y = 3; y <= 6; y++)
            for (int z = 9; z <= 14; z++)
                for (int x = 9; x <= 14; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);

        if (mode == 1)
        {
            e.sim.stepsPerSecond = fix.stepsPerSecond;
            e.sim.adaptiveLiquid = true;
            e.sim.liquidRateMax = 15f;
            e.sim.liquidRateMin = 5f;
            e.sim.liquidShare = 0.25f;
            e.sim.liquidSpeedComp = true;
            e.sim.liquidSpeedMax = 2f;
        }

        float m0 = fix.LiquidMass(e);
        int t05 = -1, t01 = -1;
        float maxChecker = 0f, maxStepLate = 0f;
        for (int t = 1; t <= Ticks; t++)
        {
            e.sim.Step();
            if (t % Every != 0) continue;
            float range, checker, step;
            Measure(fix, e, out range, out checker, out step);
            if (checker > maxChecker) maxChecker = checker;
            if (t05 < 0 && range <= Limit) t05 = t;
            if (t01 < 0 && range <= Tight) t01 = t;
            if (t > 600 && step > maxStepLate) maxStepLate = step;
        }
        float m1 = fix.LiquidMass(e);
        float resid = m0 - m1 - e.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        bool ok = pct <= 0.01f && maxChecker <= CheckerLimit;
        sb.AppendLine("S Демпфирование " + damp.ToString("F2") + ": размах <= " + Limit.ToString("F2") + " за " + Fmt(t05)
            + " тиков, <= " + Tight.ToString("F2") + " за " + Fmt(t01) + ", макс. чёт/нечёт " + maxChecker.ToString("F3")
            + ", макс. перепад соседей после тика 600 " + maxStepLate.ToString("F3") + ", невязка " + pct.ToString("F4") + "%, отсечено "
            + e.ops.removedMass.ToString("F3") + " => " + (ok ? "рябь не появилась" : "есть рябь или потеря массы"));
    }

    static string Fmt(int t) { return t < 0 ? ">" + Ticks : t.ToString(); }

    static void Measure(TestFixture fix, TestFixture.Env e, out float range, out float checker, out float maxStep)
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

        double evenSum = 0, oddSum = 0;
        int evenN = 0, oddN = 0;
        float hMin = float.MaxValue, hMax = 0f;
        maxStep = 0f;
        for (int z = 1; z < SZ - 1; z++)
            for (int x = 1; x < SX - 1; x++)
            {
                float v = h[z * SX + x];
                if (v < hMin) hMin = v;
                if (v > hMax) hMax = v;
                if (((x + z) & 1) == 0) { evenSum += v; evenN++; }
                else { oddSum += v; oddN++; }
                if (x + 1 < SX - 1) maxStep = Mathf.Max(maxStep, Mathf.Abs(v - h[z * SX + x + 1]));
                if (z + 1 < SZ - 1) maxStep = Mathf.Max(maxStep, Mathf.Abs(v - h[(z + 1) * SX + x]));
            }
        range = hMax - hMin;
        double ev = evenN > 0 ? evenSum / evenN : 0.0;
        double od = oddN > 0 ? oddSum / oddN : 0.0;
        checker = (float)System.Math.Abs(ev - od);
    }
}