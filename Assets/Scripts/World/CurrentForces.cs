using System.Collections.Generic;
using UnityEngine;

internal sealed partial class LiquidCurrent
{
    // Направление предыдущего шага влияет только на порядок допустимых
    // переносов. Проверки перепада, состава и свободного места остаются в Flow.
    internal int FirstDirection(int i, int fallback)
    {
        if (!Settings.enabled || (!Settings.inertia && !Settings.vortices)) return fallback;
        var page = pages[world.ChunkOf(i)];
        if (page == null) return fallback;
        int local = i & (VoxelWorld.ChunkVolume-1);
        int heading = page.heading[local];
        return heading == 0 || tick - page.stamp[local] > 1 ? fallback : heading - 1;
    }

    struct Wear
    {
        internal byte material;
        internal float accumulated;
        internal int last;
    }

    readonly Dictionary<int, Wear> damage = new Dictionary<int, Wear>();
    readonly List<int> expired = new List<int>();
    readonly List<(int cell, Vector3 impulse)> turns = new List<(int, Vector3)>();
    readonly List<(int cell, byte material, Vector3 velocity)> broken = new List<(int, byte, Vector3)>();

    bool Liquid(SimContext c, Vector3Int p, out int i)
    {
        i = -1;
        if (!world.In(p.x,p.y,p.z)) return false;
        i = world.Idx(p.x,p.y,p.z);
        return world.chunkLoaded[world.ChunkOf(i)] && c.ops.IsLiquid(world.g[i]) && world.mass[i] > 0;
    }

    // Ограниченная высота столба с учётом плотности каждого слоя смеси.
    float Head(SimContext c, Vector3Int p)
    {
        float head = 0;
        for (int h = 0; h < 16 && Liquid(c,p,out int i); h++, p.y++)
            head += world.Mixture(i).Weight(c.reg.dens);
        return head;
    }

    // По обе стороны края закладываем встречные контуры циркуляции.
    // Суммарный импульс каждого контура нулевой, за стену он не проходит.
    void Curl(SimContext c, Vector3Int p, int i, Vector3Int n, float impact)
    {
        Vector3Int side = n.x != 0 ? Vector3Int.forward : Vector3Int.right;
        if (!Liquid(c,p-n,out int back)) return;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var tangent = side * sign;
            if (!Liquid(c,p+tangent,out int edge) || !Liquid(c,p+tangent-n,out int rear)) continue;
            float impulse = impact * .12f;
            turns.Add((i, (Vector3)(tangent+n)*impulse));
            turns.Add((edge, (Vector3)(tangent-n)*impulse));
            turns.Add((rear, (Vector3)(-tangent-n)*impulse));
            turns.Add((back, (Vector3)(n-tangent)*impulse));
        }
    }

    void LoadFace(SimContext c, int j, Vector3Int p, Vector3Int n, Vector3 velocity, float impact, float density)
    {
        var reg = c.reg;
        byte m = world.g[j];
        float strength = reg.strength[m];
        if (float.IsInfinity(strength) || reg.CurrentResponse(m) <= 0) return;
        float speed2 = velocity.sqrMagnitude;
        float load = 0;
        if (reg.kind[m] == MatKind.Plant)
        {
            if (!Settings.uproot) return;
            strength = strength > 0 ? strength : reg.anchors[m] == PlantAnchor.Ground ? 1f : .45f;
            load = Mathf.Max(0, density * speed2 * .04f - .5f);
        }
        else
        {
            // Касательный сдвиг размывает грунт. Нормальный удар нагружает
            // преграду с поправкой на встречное давление с обратной стороны.
            if (Settings.erosion && reg.erodibility[m] > 0)
            {
                float normal = Vector3.Dot(velocity,n);
                load += reg.erodibility[m] * Mathf.Max(0,density * (speed2 - normal*normal) * .05f - .3f);
            }
            if (Settings.pressure && impact > 1f)
            {
                float head = Mathf.Max(0, Head(c,p) - Head(c,p+2*n));
                load += Mathf.Max(0, .08f*density*impact*impact + .1f*head - strength*.15f);
            }
        }
        if (load <= 0) return;
        damage.TryGetValue(j, out var wear);
        if (wear.material != m || tick - wear.last > 12) wear = new Wear { material = m };
        if (wear.accumulated >= strength) return;
        wear.accumulated += load * reg.CurrentResponse(m) / rate;
        wear.last = tick;
        damage[j] = wear;
        if (wear.accumulated >= strength)
            broken.Add((j,m,Vector3.ClampMagnitude(velocity,rate)));
    }

    static bool HasBanks(VoxelWorld w, int ch, ChunkFlags needed)
    {
        if ((w.materials.Flags(ch) & needed) != 0) return true;
        for (int d = 0; d < 6; d++)
        {
            int neighbor = w.Neighbor(ch,d);
            if (neighbor >= 0 && (w.materials.Flags(neighbor) & needed) != 0) return true;
        }
        return false;
    }

    // Внутри чанка проверяем соседей линейными индексами до пересчёта координат.
    // На границе используем обычный путь с проверкой загрузки.
    static bool OpenWater(VoxelWorld w, MatKind[] kinds, int i)
    {
        const int row = VoxelWorld.ChunkSize, layer = row * row;
        int local = i & (VoxelWorld.ChunkVolume-1);
        int x = local & (row-1), z = local & (layer-row), y = local & ((row-1)*layer);
        if (x == 0 || z == 0 || y == 0 || x == row-1 || z == layer-row || y == (row-1)*layer) return false;
        return kinds[w.g[i+1]] < MatKind.Solid && kinds[w.g[i-1]] < MatKind.Solid &&
               kinds[w.g[i+row]] < MatKind.Solid && kinds[w.g[i-row]] < MatKind.Solid &&
               kinds[w.g[i+layer]] < MatKind.Solid && kinds[w.g[i-layer]] < MatKind.Solid;
    }

    // Серийно после всех переносов. Пока идёт обход, не меняем ни поле,
    // ни состав мира. Урон и завихрения зависят от одного снимка.
    internal void Finish(SimContext c, FreeParticles particles)
    {
        var o = Settings;
        if (!o.enabled) return;
        bool destructive = particles != null && (o.erosion || o.pressure || o.uproot);
        turns.Clear();
        broken.Clear();
        for (int ch = 0; ch < pages.Length; ch++)
        {
            var page = pages[ch];
            if (page == null || page.last != tick || !world.chunkLoaded[ch]) continue;
            var needed = o.uproot ? ChunkFlags.Solid | ChunkFlags.Plant : ChunkFlags.Solid;
            bool banks = (destructive || o.vortices) && HasBanks(world,ch,needed);
            for (int word = 0; word < page.touched.Length; word++)
            {
                uint mask = page.touched[word];
                page.touched[word] = 0;
                while (mask != 0)
                {
                    int slot = (word << 5) + CellOperations.PopFirst(ref mask);
                    int i = (ch << VoxelWorld.ChunkShift) + slot;
                    page.heading[slot] = 0;
                    if (!c.ops.IsLiquid(world.g[i]) || world.mass[i] <= 0) continue;
                    Vector3 v = page.flux[slot];
                    if (o.inertia && Mathf.Max(Mathf.Abs(v.x),Mathf.Abs(v.z)) > .1f*rate)
                        page.heading[slot] = (byte)(Mathf.Abs(v.x) > Mathf.Abs(v.z) ? (v.x > 0 ? 1 : 2) : (v.z > 0 ? 3 : 4));
                    if (!banks || v.sqrMagnitude < 1 || OpenWater(world,c.reg.kind,i)) continue;
                    world.Coords(i,out int x,out int y,out int z);
                    var p = new Vector3Int(x,y,z);
                    for (int d = 0; d < 6; d++)
                    {
                        if (!destructive && v[d >> 1] * ((d & 1) == 0 ? 1 : -1) <= .3333f) continue;
                        var n = new Vector3Int(Dirs.NX[d],Dirs.NY[d],Dirs.NZ[d]);
                        var q = p+n;
                        if (!world.In(q.x,q.y,q.z)) continue;
                        int j = world.Idx(q.x,q.y,q.z);
                        if (!world.chunkLoaded[world.ChunkOf(j)]) continue;
                        var kind = c.reg.kind[world.g[j]];
                        if (kind != MatKind.Solid && kind != MatKind.Plant) continue;
                        if (kind == MatKind.Plant && !o.uproot) continue;
                        Vector3 flow = Velocity(i,c.reg);
                        float impact = Vector3.Dot(flow,n);
                        if (o.vortices && impact > 1f && kind == MatKind.Solid) Curl(c,p,i,n,impact);
                        if (destructive) LoadFace(c,j,p,n,flow,impact,world.Mixture(i).Weight(c.reg.dens));
                    }
                }
            }
        }
        foreach (var t in turns) Add(t.cell,t.impulse);
        foreach (var hit in broken)
        {
            damage.Remove(hit.cell);
            world.Coords(hit.cell, out _, out int y, out _);
            if (world.g[hit.cell] == hit.material && !(particles.protectBottom && y == 0))
                particles.Emit(hit.cell,hit.velocity);
        }
        if (damage.Count == 0) return;
        expired.Clear();
        foreach (var pair in damage)
            if (world.g[pair.Key] != pair.Value.material || tick - pair.Value.last > 12)
                expired.Add(pair.Key);
        foreach (int i in expired) damage.Remove(i);
    }
}
