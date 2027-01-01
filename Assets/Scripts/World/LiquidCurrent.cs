using System;
using UnityEngine;

[Serializable]
public struct CurrentSettings
{
    public bool enabled, inertia, vortices;
    public bool bodies, cloth, player, particles, powder, gas, effects;
    public bool erosion, pressure, uproot;

    public static CurrentSettings Default => new CurrentSettings
    {
        enabled = true, inertia = true, vortices = true, bodies = true, cloth = true,
        player = true, particles = true, powder = true, gas = true, effects = true
    };
}

// Поток через грани в клетках/с. Текущий перенос делится между обоими
// концами ребра: в сквозной струе вход и выход дают одну скорость.
internal sealed partial class LiquidCurrent
{
    sealed class Page
    {
        internal readonly Vector3[] flux = new Vector3[VoxelWorld.ChunkVolume];
        internal readonly int[] stamp = new int[VoxelWorld.ChunkVolume];
        internal readonly uint[] touched = new uint[VoxelWorld.ChunkVolume / 32];
        internal readonly byte[] heading = new byte[VoxelWorld.ChunkVolume];
        internal int last;
    }

    internal CurrentSettings Settings { get; private set; } = CurrentSettings.Default;

    // На главном потоке после JoinSimulation. Во время шага читается снимок.
    internal void Configure(CurrentSettings value)
    {
        var old = Settings;
        if (value.enabled != old.enabled || value.inertia != old.inertia || value.vortices != old.vortices)
            Clear();
        else if (value.erosion != old.erosion || value.pressure != old.pressure || value.uproot != old.uproot)
            damage.Clear();
        Settings = value;
    }

    const int Lifetime = 12;
    readonly Page[] pages;
    readonly VoxelWorld world;
    int tick;
    float rate = 30f;

    internal LiquidCurrent(VoxelWorld world)
    {
        this.world = world;
        pages = new Page[world.chunkCount];
    }

    internal bool Near(int chunk)
    {
        if (!Settings.enabled) return false;
        if (pages[chunk] != null) return true;
        for (int face = 0; face < 6; face++)
        {
            int neighbor = world.Neighbor(chunk, face);
            if (neighbor >= 0 && pages[neighbor] != null) return true;
        }
        return false;
    }

    internal void Clear()
    {
        Array.Clear(pages, 0, pages.Length);
        damage.Clear();
    }
    internal bool HasDamage => damage.Count!=0;

    internal void Forget(int chunk)
    {
        pages[chunk] = null;
        if (damage.Count == 0) return;
        expired.Clear();
        foreach (int i in damage.Keys)
            if (world.ChunkOf(i) == chunk) expired.Add(i);
        foreach (int i in expired) damage.Remove(i);
    }

    // Один раз за тик мира, включая пропущенные и дробные шаги Flow.
    internal void Advance(float stepsPerSecond)
    {
        if (!Settings.enabled) return;
        tick++;
        rate = Mathf.Max(1f, stepsPerSecond);
        for (int c = 0; c < pages.Length; c++)
            if (pages[c] != null && tick - pages[c].last >= Lifetime) Forget(c);
    }

    Vector3 Read(Page page, int slot, int tick)
    {
        int age = tick - page.stamp[slot];
        if (!Settings.inertia && age != 0) return Vector3.zero;
        return (uint)age >= Lifetime ? Vector3.zero : page.flux[slot] / (1 << age);
    }

    void Add(int i, Vector3 velocity)
    {
        int chunk = i >> VoxelWorld.ChunkShift, slot = i & (VoxelWorld.ChunkVolume - 1);
        var page = pages[chunk] ??= new Page();
        if (tick - page.stamp[slot] > 1) page.heading[slot] = 0;
        page.touched[slot >> 5] |= 1u << (slot & 31);
        page.flux[slot] = Read(page, slot, tick) + velocity;
        page.stamp[slot] = page.last = tick;
    }

    // В FlowChunk оба индекса принадлежат одному писателю. Заявки между
    // чанками и выравнивание поверхности применяются последовательно.
    internal void Record(int i, int j, float amount)
    {
        if (!Settings.enabled || amount <= 0 || i == j) return;
        Vector3 direction;
        if ((i >> VoxelWorld.ChunkShift) == (j >> VoxelWorld.ChunkShift))
        {
            const int mask = VoxelWorld.ChunkMask, bits = VoxelWorld.ChunkBits;
            direction = new Vector3((j & mask) - (i & mask), (j >> (2*bits)) - (i >> (2*bits)),
                ((j >> bits) & mask) - ((i >> bits) & mask));
        }
        else
        {
            world.Coords(i, out int x, out int y, out int z);
            world.Coords(j, out int a, out int b, out int c);
            direction = new Vector3(a-x, b-y, c-z);
        }
        // Половина веса у текущего тика, половина у истории.
        var v = direction * ((Settings.inertia ? .25f : .5f) * rate * amount);
        Add(i, v);
        Add(j, v);
    }

    // Для смеси перенос задают все компоненты пропорционально их объёму.
    internal Vector3 Velocity(int i, MaterialRegistry reg)
    {
        var velocity = At(i);
        if (velocity.sqrMagnitude == 0) return Vector3.zero;
        byte id = world.g[i];
        if (id >= reg.n || reg.kind[id] != MatKind.Liquid || world.mass[i] <= 0) return Vector3.zero;
        if (!world.IsMixed(i)) return velocity * reg.CurrentResponse(id);
        var mix = world.Mixture(i);
        float response = 0;
        for (int k = 0; k < mix.Count; k++) response += mix.Volume(k) * reg.CurrentResponse(mix.Id(k));
        return velocity * (response / mix.Total);
    }

    // Клеточный материал занимает место жидкости. Читаем поток вокруг
    // него за предыдущий тик, а перемещаем штатным обменом двух клеток.
    internal bool Carry(SimContext c, int x, int y, int z, int i, byte m, int step)
    {
        var kind = c.reg.kind[m];
        if (!Settings.enabled || (kind == MatKind.Powder ? !Settings.powder :
            kind == MatKind.Gas ? !Settings.gas : !Settings.effects)) return false;
        float response = c.reg.CurrentResponse(m);
        if (response <= 0) return false;
        Vector3 flow = Vector3.zero;
        float volume = 0;
        bool afloat = false;
        for (int d = 0; d < 6; d++)
        {
            int a = x + Dirs.NX[d], b = y + Dirs.NY[d], h = z + Dirs.NZ[d];
            if (!world.In(a,b,h)) continue;
            int j = world.Idx(a,b,h);
            if (!world.chunkLoaded[world.ChunkOf(j)] || !c.ops.IsLiquid(world.g[j])) continue;
            float v = Mathf.Clamp01(world.mass[j]);
            if (b < y && v > 0) afloat = true;
            flow += Velocity(j, c.reg) * v;
            volume += v;
        }
        if (volume <= 0 || flow.sqrMagnitude < 1e-8f) return false;
        flow /= Mathf.Max(1f, volume);
        float chance = flow.magnitude * response * c.stepMul / (rate * Mathf.Max(.25f,c.reg.dens[m]));
        uint hash = CellRules.RuleBook.Hash(c.rnd.WorldSeed, step, i, -3);
        if (CellRules.RuleBook.Roll(hash) >= chance) return false;
        // Выбор оси пропорционален проекции потока, без расходования генератора чанка.
        float ax = Mathf.Abs(flow.x), ay = Mathf.Abs(flow.y), az = Mathf.Abs(flow.z);
        float pick = CellRules.RuleBook.Roll(CellRules.RuleBook.Mix(hash)) * (ax + ay + az);
        if (pick < ax) x += Math.Sign(flow.x);
        else if (pick < ax + ay) y += Math.Sign(flow.y);
        else z += Math.Sign(flow.z);
        if (!world.In(x,y,z)) return false;
        int target = world.Idx(x,y,z);
        if (!world.chunkLoaded[world.ChunkOf(target)] || world.moved[target]) return false;
        if (!c.ops.IsLiquid(world.g[target]) && !(afloat && world.g[target] == 0)) return false;
        c.ops.Swap(i,target);
        return true;
    }

    internal Vector3 At(int i)
    {
        int chunk = i >> VoxelWorld.ChunkShift;
        var page = pages[chunk];
        if (page == null || !world.chunkLoaded[chunk]) return Vector3.zero;
        return Vector3.ClampMagnitude(Read(page, i & (VoxelWorld.ChunkVolume - 1), tick), rate);
    }
}
