using System;
using System.Threading;

[Flags]
public enum ChunkFlags
{
    None = 0, Solid = 1, Powder = 2, Liquid = 4, Gas = 8, Effect = 16,
    Reactive = 32, Lifetime = 64, MixedLiquid = 128, TickRule = 256, ContactRule = 512, Plant = 1024
}

// Между нормализациями допускаем лишние биты. Удалять их может только
// владелец чанка до обхода или поток загрузки вне симуляции.
public sealed class ChunkMaterials
{
    const int Words = 256 / 32;
    readonly int[] flags, ids;
    readonly int[] types = new int[256];
    readonly int[] partners = new int[256 * Words];
    bool ready;
    int liquidMask;
    internal bool filterContacts = true;

    internal ChunkMaterials(int count)
    {
        flags = new int[count];
        ids = new int[count * Words];
    }

    public ChunkFlags Flags(int ch) => (ChunkFlags)Volatile.Read(ref flags[ch]);
    public bool Contains(int ch, byte id) =>
        (Volatile.Read(ref ids[ch * Words + (id >> 5)]) & (1 << (id & 31))) != 0;

    static ChunkFlags Kind(MatKind kind) => kind switch {
        MatKind.Solid => ChunkFlags.Solid, MatKind.Powder => ChunkFlags.Powder,
        MatKind.Liquid => ChunkFlags.Liquid, MatKind.Gas => ChunkFlags.Gas,
        MatKind.Effect => ChunkFlags.Effect, MatKind.Plant => ChunkFlags.Plant, _ => ChunkFlags.None
    };

    internal void SetKinds(MatKind[] kinds)
    {
        ready = false;
        Array.Clear(types, 0, types.Length);
        for (int i = 1; i < kinds.Length && i < types.Length; i++)
            types[i] = (int)Kind(kinds[i]);
        RefreshFlags();
    }

    // До запуска воркеров. Правила могут измениться даже без смены ID.
    internal void Prepare(MaterialRegistry reg)
    {
        bool changed = !ready;
        int n = reg.n;
        liquidMask = 0;
        for (int m = 1; m < n; m++)
        {
            if (reg.kind[m]==MatKind.Liquid) liquidMask |= 1 << m;
            ChunkFlags value = Kind(reg.kind[m]);
            if (reg.lifeCh[m] > 0) value |= ChunkFlags.Lifetime;
            Array.Clear(partners, m * Words, Words);
            if (reg.hasRule[m])
            {
                value |= ChunkFlags.Reactive;
                if (reg.tickRules[m] != null) value |= ChunkFlags.TickRule;
                for (int other = 0; other < n; other++)
                {
                    if (reg.contacts[m * n + other] == null) continue;
                    value |= ChunkFlags.ContactRule;
                    partners[m * Words + (other >> 5)] |= 1 << (other & 31);
                }
            }
            changed |= types[m] != (int)value;
            types[m] = (int)value;
        }
        if (changed) RefreshFlags();
        ready = true;
    }

    void RefreshFlags()
    {
        for (int ch = 0; ch < flags.Length; ch++)
        {
            int value = flags[ch] & (int)ChunkFlags.MixedLiquid;
            for (int k = 0; k < Words; k++)
            {
                uint bits = (uint)ids[ch * Words + k];
                while (bits != 0) value |= types[k * 32 + CellOperations.PopFirst(ref bits)];
            }
            flags[ch] = value;
        }
    }

    internal void Reset(int ch)
    {
        flags[ch] = 0;
        Array.Clear(ids, ch * Words, Words);
    }

    internal void Clear()
    {
        Array.Clear(flags, 0, flags.Length);
        Array.Clear(ids, 0, ids.Length);
    }

    // Один писатель при нормализации, без атомарных операций.
    internal void Collect(int ch, byte m)
    {
        ids[ch * Words + (m >> 5)] |= 1 << (m & 31);
        flags[ch] |= types[m];
    }

    // Как и Collect, вызывается только владельцем чанка до обхода.
    internal void CollectMix(int ch, LiquidMix mix)
    {
        for (int k = 0; k < mix.Count; k++) Collect(ch, mix.Id(k));
        flags[ch] |= (int)ChunkFlags.MixedLiquid;
    }

    static void Include(ref int word, int bits)
    {
        int old = Volatile.Read(ref word);
        while ((old & bits) != bits)
        {
            int actual = Interlocked.CompareExchange(ref word, old | bits, old);
            if (actual == old) return;
            old = actual;
        }
    }

    internal void Add(int i, byte m)
    {
        if (m == 0) return;
        int ch = i >> VoxelWorld.ChunkShift;
        Include(ref ids[ch * Words + (m >> 5)], 1 << (m & 31));
        Include(ref flags[ch], types[m]);
    }

    internal void AddMix(int i, LiquidMix mix)
    {
        for (int k = 0; k < mix.Count; k++) Add(i, mix.Id(k));
        if (mix.Count > 1)
            Include(ref flags[i >> VoxelWorld.ChunkShift], (int)ChunkFlags.MixedLiquid);
    }

    // Для небольшой библиотеки все возможные партнёры помещаются в одно
    // слово. Если среди них есть жидкость, учитываем и скрытые примеси соседа.
    internal int ContactMask(VoxelWorld w, int cell, byte m, int n)
    {
        if (!filterContacts || !ready || n > 32) return -1;
        int mask = partners[m * Words];
        if (w.IsMixed(cell))
        {
            var mix = w.Mixture(cell);
            for (int k=0; k<mix.Count; k++) mask |= partners[mix.Id(k)*Words];
        }
        if ((mask & liquidMask) != 0) mask |= liquidMask;
        return mask;
    }

    // До запуска воркеров или после барьера. Индекс может содержать лишние
    // биты, поэтому разрешаем сон только при доказанном отсутствии контактов.
    internal bool Passive(VoxelWorld w, int ch, int n)
    {
        const ChunkFlags fixedKinds = ChunkFlags.Solid | ChunkFlags.Plant;
        var f = Flags(ch);
        if (!ready || (f & ~(fixedKinds | ChunkFlags.Reactive | ChunkFlags.ContactRule)) != 0)
            return false;
        if ((f & ChunkFlags.ContactRule) == 0) return true;
        if (!filterContacts) return false;

        int words = (n+31)/32;
        for (int k=0; k<words; k++)
        {
            int wanted = 0;
            for (int j=0; j<words; j++)
            {
                uint bits = (uint)ids[ch*Words+j];
                while (bits!=0)
                    wanted |= partners[(j*32+CellOperations.PopFirst(ref bits))*Words+k];
            }
            if (wanted==0) continue;
            // Воздух не входит в индекс. Реакции через грань учитывают
            // примеси соседей, включая другой физический край кольца.
            if ((k==0 && (wanted&1)!=0) || (ids[ch*Words+k]&wanted)!=0) return false;
            for (int face=0; face<6; face++)
            {
                int neighbor=w.Neighbor(ch,face);
                if (neighbor>=0 && (ids[neighbor*Words+k]&wanted)!=0) return false;
            }
        }
        return true;
    }

    internal bool CanContact(VoxelWorld w, int cell, byte m, int n)
    {
        if (!filterContacts || !ready) return true;
        int ch = cell >> VoxelWorld.ChunkShift;
        if ((Flags(ch) & ChunkFlags.ContactRule) == 0 ||
            (types[m] & (int)ChunkFlags.ContactRule) == 0) return false;
        // Воздух может появиться при любом перемещении.
        if ((partners[m * Words] & 1) != 0) return true;
        for (int k = 0; k < (n + 31) / 32; k++)
        {
            int wanted = partners[m * Words + k];
            if (wanted == 0) continue;
            if ((Volatile.Read(ref ids[ch * Words + k]) & wanted) != 0) return true;
            // Локальные координаты упакованы в порядке x, z, y.
            // За грань дотягивается только клетка на этой грани.
            for (int axis = 0; axis < 3; axis++)
            {
                int pos = (cell >> (axis * VoxelWorld.ChunkBits)) & VoxelWorld.ChunkMask;
                if (pos != 0 && pos != VoxelWorld.ChunkMask) continue;
                int neighbor = w.Neighbor(ch, 2 * axis + (pos == 0 ? 0 : 1));
                if (neighbor >= 0 && (Volatile.Read(ref ids[neighbor * Words + k]) & wanted) != 0)
                    return true;
            }
        }
        return false;
    }
}
