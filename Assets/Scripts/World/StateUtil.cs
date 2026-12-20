public enum StateKind : byte { None = 0, Timer = 1, Charge = 2, Direction = 3 }

public enum StateMerge : byte { WeightedAvg = 0, Max = 1, Min = 2, Own = 3, Other = 4 }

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