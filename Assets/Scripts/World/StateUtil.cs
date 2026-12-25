using UnityEngine;

public enum StateKind : byte
{
    [InspectorName("Нет")] None = 0,
    [InspectorName("Таймер")] Timer = 1,
    [InspectorName("Заряд")] Charge = 2,
    [InspectorName("Направление")] Direction = 3
}

public enum StateMerge : byte
{
    [InspectorName("Среднее по массе")] WeightedAvg = 0,
    [InspectorName("Максимум")] Max = 1,
    [InspectorName("Минимум")] Min = 2,
    [InspectorName("Своё")] Own = 3,
    [InspectorName("Чужое")] Other = 4
}

public static class StateUtil
{
    // own - состояние приёмника, other - приходящее. Массы: прежняя масса приёмника и масса потока
    public static byte Merge(StateMerge p, byte own, float ownMass, byte other, float otherMass)
    {
        // Материал ещё указан в g, но приёмник мог уже отдать всю массу на этом шаге.
        if (otherMass <= 0f) return own;
        if (ownMass <= 0f) return other;
        switch (p)
        {
            case StateMerge.Max: return own > other ? own : other;
            case StateMerge.Min: return own < other ? own : other;
            case StateMerge.Own: return own;
            case StateMerge.Other: return other;
            default:
                float t = ownMass + otherMass;
                return (byte)(((own * ownMass) + (other * otherMass)) / t + 0.5f);
        }
    }
}