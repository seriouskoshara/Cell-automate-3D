using System.Text;
using UnityEngine;

// Этап 9, W5: при какой скорости множителя потока воды (liquidSpeedMax) прорыв плотины остаётся устойчивым.
// Частота воды фиксирована 15 шаг/с, поэтому множитель равен min(liquidSpeedMax, sps / 15).
public static class WaterScaleSweepTests
{
    const int SX = 24, SY = 10, SZ = 24;
    const int Ticks = 450;
    const int Every = 15;
    const float CheckerLimit = 0.05f;

    struct Res
    {
        public float maxChecker, maxStep, range, pct, removed;
        public int tChecker;
    }

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        float[] scales = { 1.0f, 1.25f, 1.5f, 1.75f, 2.0f };
        float best = 0f;
        bool contiguous = true;
        for (int k = 0; k < scales.Length; k++)
        {
            Res r = Dam(fix, scales[k]);
            bool stable = r.pct <= 0.01f && r.maxChecker <= CheckerLimit;
            if (stable && contiguous) best = scales[k];
            else contiguous = false;
            sb.AppendLine("W5 Множитель потока " + scales[k].ToString("F2") + ": отсечено " + r.removed.ToString("F3")
                + ", невязка " + r.pct.ToString("F4") + "%, макс. чёт/нечёт " + r.maxChecker.ToString("F3") + " (тик " + r.tChecker + ")"
                + ", макс. перепад соседей " + r.maxStep.ToString("F3") + ", размах в конце " + r.range.ToString("F3")
                + " => " + (stable ? "устойчиво" : "неустойчиво"));
        }
        sb.AppendLine("W5 Итог: наибольший устойчивый множитель " + best.ToString("F2") + " (при 15 шаг/с) => " + (best >= 1f ? "PASS" : "FAIL"));
    }

    static Res Dam(TestFixture fix, float speedMax)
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
                for (int x = 1; x <= 6; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);

        e.sim.stepsPerSecond = fix.stepsPerSecond;
        e.sim.adaptiveLiquid = true;
        e.sim.liquidRateMax = 15f;
        e.sim.liquidRateMin = 5f;
        e.sim.liquidShare = 0.25f;
        e.sim.liquidSpeedComp = true;
        e.sim.liquidSpeedMax = speedMax;

        float m0 = fix.LiquidMass(e);
        var res = new Res();
        for (int t = 1; t <= Ticks; t++)
        {
            e.sim.Step();
            if (t % Every != 0) continue;
            float checker, step, range;
            Measure(fix, e, out checker, out step, out range);
            if (checker > res.maxChecker) { res.maxChecker = checker; res.tChecker = t; }
            if (step > res.maxStep) res.maxStep = step;
            res.range = range;
        }
        float m1 = fix.LiquidMass(e);
        res.removed = e.ops.removedMass;
        float resid = m0 - m1 - res.removed;
        res.pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        return res;
    }

    static void Measure(TestFixture fix, TestFixture.Env e, out float checker, out float maxStep, out float range)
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