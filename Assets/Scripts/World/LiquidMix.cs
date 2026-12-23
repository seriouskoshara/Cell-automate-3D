using System;
using System.Runtime.CompilerServices;

// Объёмы в единицах клетки, не доли от суммы. Нет ссылок: снимки потока
// и частицы копируют состав по значению. ID 0 зарезервирован для воздуха.
public struct LiquidMix
{
    public const int Capacity = 4;
    byte a, b, c, d;
    float va, vb, vc, vd;

    public int Count => d != 0 ? 4 : c != 0 ? 3 : b != 0 ? 2 : a != 0 ? 1 : 0;
    public float Total => va + vb + vc + vd;
    public byte Id(int k) => k switch { 0 => a, 1 => b, 2 => c, 3 => d, _ => throw new ArgumentOutOfRangeException() };
    public float Volume(int k) => k switch { 0 => va, 1 => vb, 2 => vc, 3 => vd, _ => throw new ArgumentOutOfRangeException() };
    public float Amount(byte id) => id == a ? va : id == b ? vb : id == c ? vc : id == d ? vd : 0;

    public byte Dominant
    {
        get
        {
            if (c == 0) return b != 0 && (vb > va || (vb == va && b < a)) ? b : a;
            byte id = a;
            float best = va;
            for (int k = 1; k < Count; k++)
            {
                float v = Volume(k);
                if (v > best || (v == best && Id(k) < id)) { best = v; id = Id(k); }
            }
            return id;
        }
    }

    public static LiquidMix Pure(byte id, float volume) =>
        id == 0 || volume <= 0 ? default : new LiquidMix { a = id, va = volume };

    public float Weight(float[] dens)
    {
        if (b != 0 && c == 0) return dens[a] * va + dens[b] * vb;
        float mass = 0;
        for (int k = 0; k < Count; k++) mass += dens[Id(k)] * Volume(k);
        return mass;
    }

    public LiquidMix Scaled(float factor) => factor <= 0 ? default : new LiquidMix
    {
        a = a, b = b, c = c, d = d,
        va = va * factor, vb = vb * factor, vc = vc * factor, vd = vd * factor
    };

    public bool Add(byte id, float amount)
    {
        if (id == 0 || !(amount > 0)) return false;
        if (a == id || a == 0) { a = id; va += amount; }
        else if (b == id || b == 0) { b = id; vb += amount; }
        else if (c == id || c == 0) { c = id; vc += amount; }
        else if (d == id || d == 0) { d = id; vd += amount; }
        else return false;
        return true;
    }

    public float Remove(byte id, float amount)
    {
        if (amount <= 0 || id == 0) return 0;
        float take = Math.Min(amount, Amount(id));
        if (take <= 0) return 0;
        if (a == id) va -= take;
        else if (b == id) vb -= take;
        else if (c == id) vc -= take;
        else vd -= take;
        if (va <= 0) { a = b; va = vb; b = 0; vb = 0; }
        if (vb <= 0) { b = c; vb = vc; c = 0; vc = 0; }
        if (vc <= 0) { c = d; vc = vd; d = 0; vd = 0; }
        if (vd <= 0) d = 0;
        return take;
    }

    // В потоке чаще всего встречаются две одинаковые пары, иногда в
    // обратном порядке. Сохраняем порядок левой клетки, как в TryCombine.
    internal static bool DiffusePair(in LiquidMix x, in LiquidMix y, float vx, float vy,
                                     out LiquidMix left, out LiquidMix right, out bool changed)
    {
        left = right = default;
        changed = false;
        if (x.c != 0 || y.c != 0 || x.a == 0 || y.a == 0) return false;
        byte first = x.a, second = x.b;
        if (second == 0) second = y.a == first ? y.b : y.a;
        if ((y.a != first && y.a != second) || (y.b != 0 && y.b != first && y.b != second))
            return false;
        float u = y.a == first ? y.va : y.b == first ? y.vb : 0f;
        float v = y.a == first ? y.vb : y.va;
        float tx = x.va + x.vb, ty = y.va + y.vb;
        if (Math.Abs(x.va / tx - u / ty) <= 0.0001f &&
            Math.Abs(x.vb / tx - v / ty) <= 0.0001f) return true;

        // Как и в общем расчёте, складываем доли в double.
        // Правой клетке достаётся остаток после округления.
        double total = (double)vx + vy;
        double sumA = (double)x.va + u, sumB = (double)x.vb + v;
        float a1 = (float)(0.5 * (x.va + sumA * vx / total));
        float b1 = (float)(0.5 * (x.vb + sumB * vx / total));
        left = Pair(first,a1,second,b1);
        right = Pair(first,(float)(sumA-a1),second,(float)(sumB-b1));
        changed = true;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static LiquidMix Pair(byte first, float u, byte second, float v)
    {
        if (u <= 0) return Pure(second,v);
        if (v <= 0) return Pure(first,u);
        return new LiquidMix { a=first, b=second, va=u, vb=v };
    }

    public bool CanCombine(LiquidMix other)
    {
        int count = Count;
        if (count + other.Count <= Capacity) return true;
        for (int k = 0; k < other.Count; k++)
            if (Amount(other.Id(k)) == 0 && ++count > Capacity) return false;
        return true;
    }

    // Отказ целиком: пятая примесь никогда не замещает существующую.
    public bool TryCombine(LiquidMix other)
    {
        var result = this;
        for (int k = 0; k < other.Count; k++)
            if (!result.Add(other.Id(k), other.Volume(k))) return false;
        this = result;
        return true;
    }
}
