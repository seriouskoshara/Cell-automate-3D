using System.Text;
using UnityEngine;

// Адаптивная частота воды. Частота зависит от измеренного времени, поэтому проверяются инварианты:
// масса сохраняется (невязка в допуске) и частота лежит в пределах [нижняя граница, liquidRateMax].
public static class AdaptiveTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        var e = fix.ColumnWorld();
        e.sim.stepsPerSecond = fix.stepsPerSecond;
        e.sim.adaptiveLiquid = true;
        e.sim.liquidRateMax = 60f;
        e.sim.liquidRateMin = 5f;
        e.sim.liquidShare = 0.25f;
        e.sim.liquidSpeedComp = true;
        e.sim.liquidSpeedMax = 2f;

        float m0 = fix.LiquidMass(e);
        float rLow = float.MaxValue, rHigh = 0f;
        for (int t = 0; t < 600; t++)
        {
            e.sim.Step();
            if (e.sim.liquidRate < rLow) rLow = e.sim.liquidRate;
            if (e.sim.liquidRate > rHigh) rHigh = e.sim.liquidRate;
        }
        float m1 = fix.LiquidMass(e);
        float resid = m0 - m1 - e.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        float lo = Mathf.Max(e.sim.liquidRateMin, fix.stepsPerSecond * 2f / Mathf.Max(2, e.sim.sleepAfter));
        bool inRange = rLow >= lo - 0.001f && rHigh <= e.sim.liquidRateMax + 0.001f;
        bool ok = pct <= 0.01f && inRange;
        sb.AppendLine("A1 Адаптивная вода, столб 600 тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", частота воды " + rLow.ToString("F1") + " ... " + rHigh.ToString("F1") + " шаг/с (допустимо " + lo.ToString("F1") + " ... "
            + e.sim.liquidRateMax.ToString("F1") + "), Flow " + e.sim.flowMs.ToString("F2") + " мс => " + (ok ? "PASS" : "FAIL"));
    }
}
