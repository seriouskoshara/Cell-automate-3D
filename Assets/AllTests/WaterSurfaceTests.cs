using System;
using System.Text;
using UnityEngine;

// Этап 9: поверхность воды. W1 тонкая плёнка, W2 выравнивание и шахматка, W3 разброс отсечённой массы по seed,
// W4 движение воды (прорыв плотины) в четырёх режимах.
// Метрики считаются по колонкам: высота колонки h(x, z) = сумма масс воды по y.
public static class WaterSurfaceTests
{
    const int SX = 24, SY = 10, SZ = 24;
    const int TicksSettle = 900;
    const int TicksFilm = 600;
    const int TicksDam = 450;
    const int DamEvery = 15;
    // 1112 единиц на 484 колонках не делятся поровну на уровне ¼.
    const float RangeLimit = LiquidSystem.Unit;
    const float CheckerLimit = 0.05f;   // пробный порог разницы чёт/нечёт для W4, клеток

    struct Stats
    {
        public float range, maxStep, checker, rough, mass;
        public int wet, columns;
    }

    struct Mode
    {
        public string name;
        public bool adaptive, parallel, sleep;
        public float rateMax;
        public Mode(string name, bool adaptive, float rateMax, bool parallel, bool sleep)
        {
            this.name = name; this.adaptive = adaptive; this.rateMax = rateMax; this.parallel = parallel; this.sleep = sleep;
        }
    }

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        ThinFilm(sb, fix);
        Settle(sb, fix);
        SeedSpread(sb, fix);
        Moving(sb, fix);
    }

    static TestFixture.Env MakeSeeded(TestFixture fix, int seed)
    {
        var e = new TestFixture.Env();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(fix.reg.kind);
        e.ctx = new SimContext(e.w, e.ops, fix.reg, new SimRandom((uint)seed));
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

    static Stats Measure(TestFixture fix, TestFixture.Env e)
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

        var s = new Stats();
        float hMin = float.MaxValue, hMax = 0f;
        double evenSum = 0, oddSum = 0, roughSum = 0;
        int evenN = 0, oddN = 0, roughN = 0;
        for (int z = 1; z < SZ - 1; z++)
            for (int x = 1; x < SX - 1; x++)
            {
                float v = h[z * SX + x];
                s.columns++;
                s.mass += v;
                if (v > 0f) s.wet++;
                if (v < hMin) hMin = v;
                if (v > hMax) hMax = v;
                if (((x + z) & 1) == 0) { evenSum += v; evenN++; }
                else { oddSum += v; oddN++; }
                if (x + 1 < SX - 1) s.maxStep = Mathf.Max(s.maxStep, Mathf.Abs(v - h[z * SX + x + 1]));
                if (z + 1 < SZ - 1) s.maxStep = Mathf.Max(s.maxStep, Mathf.Abs(v - h[(z + 1) * SX + x]));
                if (x >= 2 && x <= SX - 3 && z >= 2 && z <= SZ - 3)
                {
                    float avg = 0.25f * (h[z * SX + x - 1] + h[z * SX + x + 1] + h[(z - 1) * SX + x] + h[(z + 1) * SX + x]);
                    roughSum += Mathf.Abs(v - avg);
                    roughN++;
                }
            }
        s.range = hMax - hMin;
        double ev = evenN > 0 ? evenSum / evenN : 0.0;
        double od = oddN > 0 ? oddSum / oddN : 0.0;
        s.checker = (float)Math.Abs(ev - od);
        s.rough = roughN > 0 ? (float)(roughSum / roughN) : 0f;
        return s;
    }

    static float ResidPct(float m0, float m1, float removed)
    {
        float resid = m0 - m1 - removed;
        return m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
    }

    static TestFixture.Env FilmWorld(TestFixture fix, int seed)
    {
        var e = MakeSeeded(fix, seed);
        fix.Basin(e, 0);
        AddBlock(fix, e, 8, 15, 1, 6, 8, 15);
        return e;
    }

    // W1: тонкая плёнка. Критерий вердикта только по массе, поверхность выводится для анализа
    static void ThinFilm(StringBuilder sb, TestFixture fix)
    {
        var e = FilmWorld(fix, fix.seed);
        float m0 = fix.LiquidMass(e);
        for (int t = 0; t < TicksFilm; t++) e.sim.Step();
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var s = Measure(fix, e);
        bool ok = pct <= 0.01f;
        sb.AppendLine("W1 Тонкая плёнка, блок 8x6x8 растекается по полу " + TicksFilm + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + (m0 - m1 - e.ops.removedMass).ToString("F4")
            + ", мокрых колонок " + s.wet + " из " + s.columns + ", размах высоты " + s.range.ToString("F3")
            + ", макс. перепад соседей " + s.maxStep.ToString("F3") + ", разница чёт/нечёт " + s.checker.ToString("F3")
            + " => " + (ok ? "PASS" : "FAIL"));
    }

    // W2: выравнивание. Два слоя воды плюс блок сверху; после выравнивания поверхность должна быть ровной
    static void Settle(StringBuilder sb, TestFixture fix)
    {
        var e = MakeSeeded(fix, fix.seed);
        fix.Basin(e, 2);
        AddBlock(fix, e, 9, 14, 3, 6, 9, 14);
        float m0 = fix.LiquidMass(e);
        for (int t = 0; t < TicksSettle; t++) e.sim.Step();
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var s = Measure(fix, e);
        float mean = s.columns > 0 ? s.mass / s.columns : 0f;
        bool ok = pct <= 0.01f && s.range <= RangeLimit;
        sb.AppendLine("W2 Выравнивание " + TicksSettle + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", средняя высота " + mean.ToString("F3")
            + ", размах " + s.range.ToString("F3") + " (порог " + RangeLimit.ToString("F2") + "), макс. перепад соседей " + s.maxStep.ToString("F3")
            + ", разница чёт/нечёт " + s.checker.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
    }

    // W3: та же плёнка при разных seed: отсечённая масса не должна прыгать, невязка всегда в допуске
    static void SeedSpread(StringBuilder sb, TestFixture fix)
    {
        const int runs = 8;
        float minRem = float.MaxValue, maxRem = 0f, maxPct = 0f;
        for (int k = 0; k < runs; k++)
        {
            var e = FilmWorld(fix, fix.seed + k * 101 + 1);
            float m0 = fix.LiquidMass(e);
            for (int t = 0; t < TicksFilm; t++) e.sim.Step();
            float m1 = fix.LiquidMass(e);
            float rem = e.ops.removedMass;
            if (rem < minRem) minRem = rem;
            if (rem > maxRem) maxRem = rem;
            float pct = ResidPct(m0, m1, rem);
            if (pct > maxPct) maxPct = pct;
        }
        bool ok = maxPct <= 0.01f;
        sb.AppendLine("W3 Плёнка при " + runs + " разных seed, " + TicksFilm + " тиков: отсечено мин. " + minRem.ToString("F3")
            + ", макс. " + maxRem.ToString("F3") + ", макс. невязка " + maxPct.ToString("F4") + "% => " + (ok ? "PASS" : "FAIL"));
    }

    // W4: движение воды. Прорыв плотины: блок воды у левой стенки стекает по полу.
    // Каждые DamEvery тиков замеряется шахматка (разница чёт/нечёт), шероховатость и перепад соседей
    static void Moving(StringBuilder sb, TestFixture fix)
    {
        var modes = new[]
        {
            new Mode("обычный режим", false, 60f, false, false),
            new Mode("адаптивная вода 15 шаг/с, множитель 2", true, 15f, false, false),
            new Mode("параллельное ядро", false, 60f, true, false),
            new Mode("сон чанков", false, 60f, false, true)
        };
        bool prevPar = SimulationManager.ParallelEnabled;
        try
        {
            for (int k = 0; k < modes.Length; k++)
                Dam(sb, fix, modes[k], (char)('a' + k));
        }
        finally
        {
            SimulationManager.ParallelEnabled = prevPar;
        }
    }

    static void Dam(StringBuilder sb, TestFixture fix, Mode mode, char letter)
    {
        var e = MakeSeeded(fix, fix.seed);
        fix.Basin(e, 0);
        AddBlock(fix, e, 1, 6, 1, 6, 1, SZ - 2);
        e.sim.useSleep = mode.sleep;
        if (mode.adaptive)
        {
            e.sim.stepsPerSecond = fix.stepsPerSecond;
            e.sim.adaptiveLiquid = true;
            e.sim.liquidRateMax = mode.rateMax;
            e.sim.liquidRateMin = 5f;
            e.sim.liquidShare = 0.25f;
            e.sim.liquidSpeedComp = true;
            e.sim.liquidSpeedMax = 2f;
        }
        SimulationManager.ParallelEnabled = mode.parallel;

        float m0 = fix.LiquidMass(e);
        float maxChecker = 0f, maxRough = 0f, maxStep = 0f;
        int tChecker = 0;
        for (int t = 1; t <= TicksDam; t++)
        {
            e.sim.Step();
            if (t % DamEvery != 0) continue;
            var s = Measure(fix, e);
            if (s.checker > maxChecker) { maxChecker = s.checker; tChecker = t; }
            if (s.rough > maxRough) maxRough = s.rough;
            if (s.maxStep > maxStep) maxStep = s.maxStep;
        }
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var fin = Measure(fix, e);
        bool ok = pct <= 0.01f && maxChecker <= CheckerLimit;
        sb.AppendLine("W4" + letter + " Прорыв плотины, " + mode.name + ", " + TicksDam + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + (m0 - m1 - e.ops.removedMass).ToString("F4")
            + ", макс. чёт/нечёт " + maxChecker.ToString("F3") + " (тик " + tChecker + ", порог " + CheckerLimit.ToString("F2") + ")"
            + ", макс. шероховатость " + maxRough.ToString("F3") + ", макс. перепад соседей " + maxStep.ToString("F3")
            + ", в конце: размах " + fin.range.ToString("F3") + ", чёт/нечёт " + fin.checker.ToString("F3")
            + " => " + (ok ? "PASS" : "FAIL"));
    }
}
