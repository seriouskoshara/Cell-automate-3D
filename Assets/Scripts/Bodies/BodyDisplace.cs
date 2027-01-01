using System.Collections.Generic;
using UnityEngine;

// Вытеснение сыпучего вещества телами (часть класса BodyManager).
// Вода на месте насыпи вытесняется перед переносом порошка, вода внутри тела — при StampAll.
public partial class BodyManager
{
    public bool displacePowder = true;
    [Tooltip("Сколько клеток жидкости тела вытесняют за один тик (остальные ждут следующих тиков)")]
    public int evictPerTick = 48;

    int displacedCells;
    readonly PowderDisplacement powderDisplacement = new PowderDisplacement();

    void DisplaceAll()
    {
        displacedCells = 0;
        if (!displacePowder) return;
        if (!powderDisplacement.Begin(w, ops, isPow, fp)) return;
        foreach (var b in bodies)
            if (b.go != null) displacedCells += powderDisplacement.Displace(new System.ReadOnlySpan<int>(b.cellIdx,0,b.pointCount));
    }
}

// Отдельный контур для каждого связного горизонтального сечения тела.
// Места приёма — снаружи проекции ВСЕХ тел, а не над их верхними гранями.
internal sealed class PowderDisplacement
{
    VoxelWorld w;
    CellOperations ops;
    bool[] isPow;
    HashSet<int> footprint;
    readonly HashSet<int> columns = new HashSet<int>();
    readonly HashSet<int> bodyColumns = new HashSet<int>();
    readonly HashSet<int> remaining = new HashSet<int>();
    readonly HashSet<int> seen = new HashSet<int>();
    readonly List<int> layer = new List<int>();
    readonly List<int> sources = new List<int>();
    readonly List<Vector3Int> outlets = new List<Vector3Int>();

    internal bool Begin(VoxelWorld world, CellOperations operations, bool[] powders, HashSet<int> occupied)
    {
        w = world;
        ops = operations;
        isPow = powders;
        footprint = occupied;
        bool contact = false;
        foreach (int i in occupied)
            if (isPow[w.g[i]]) { contact = true; break; }
        if (!contact) return false;

        columns.Clear();
        foreach (int i in footprint)
        {
            w.Coords(i, out int x, out _, out int z);
            columns.Add(z * w.sx + x);
        }
        return true;
    }

    internal int Displace(System.ReadOnlySpan<int> bodyCells)
    {
        // Контакт найден для мира в целом. Контур нужен только тем
        // предметам, под которыми сейчас действительно есть порошок.
        int first=0;
        while (first<bodyCells.Length)
        {
            int cell=bodyCells[first];
            if (cell>=0 && isPow[w.g[cell]]) break;
            first++;
        }
        if (first==bodyCells.Length) return 0;
        remaining.Clear();
        bodyColumns.Clear();
        foreach (int i in bodyCells)
        {
            if (i < 0) continue;
            remaining.Add(i);
            w.Coords(i, out int x, out _, out int z);
            bodyColumns.Add(z * w.sx + x);
        }

        int moved = 0;
        foreach (int i in bodyCells.Slice(first))
        {
            if (i < 0 || !isPow[w.g[i]] || !remaining.Contains(i)) continue;
            CollectLayer(i);
            moved += Spread();
        }
        return moved;
    }

    void CollectLayer(int start)
    {
        layer.Clear();
        sources.Clear();
        seen.Clear();
        seen.Add(start);
        outlets.Clear();
        layer.Add(start);
        for (int k = 0; k < layer.Count; k++)
        {
            int i = layer[k];
            if (remaining.Remove(i) && isPow[w.g[i]]) sources.Add(i);
            w.Coords(i, out int x, out int y, out int z);
            for (int d = 0; d < 4; d++)
            {
                int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
                if (!w.In(nx, y, nz)) continue;
                int j = w.Idx(nx, y, nz);
                if (!seen.Add(j) || !w.chunkLoaded[w.ChunkOf(j)]) continue;
                int column = nz * w.sx + nx;
                // У наклонного куба нижнее сечение уже проекции. Ищем край
                // под свесом, но забираем порошок только из самого следа.
                if (bodyColumns.Contains(column))
                {
                    if ((remaining.Contains(j) || !footprint.Contains(j)) && (CanReceive(w.g[j]) || isPow[w.g[j]]))
                        layer.Add(j);
                    continue;
                }
                if (columns.Contains(column)) continue;
                int top = FreeHeight(nx, y, nz);
                if (top < w.sy) outlets.Add(new Vector3Int(nx, top, nz));
            }
        }
    }

    bool CanReceive(byte id) => id == 0 || ops.IsLiquid(id);

    // Насыпь начинается на поверхности порошка, даже если она под водой.
    // Стены и выгруженные чанки по-прежнему перекрывают выход.
    int FreeHeight(int x, int y, int z)
    {
        for (; y < w.sy; y++)
        {
            int i = w.Idx(x, y, z);
            if (!w.chunkLoaded[w.ChunkOf(i)]) break;
            if (CanReceive(w.g[i])) return y;
            if (!isPow[w.g[i]]) break;
        }
        return w.sy;
    }

    int Spread()
    {
        int moved = 0;
        while (moved < sources.Count)
        {
            int lowest = w.sy, count = 0;
            foreach (var p in outlets)
            {
                if (p.y < lowest) { lowest = p.y; count = 1; }
                else if (p.y == lowest) count++;
            }
            if (lowest == w.sy) break; // Остаток ждёт следующего кадра.

            // Неполный ряд тоже распределяем по контуру, а не у первого угла.
            int take = Mathf.Min(count, sources.Count - moved);
            int acc = count / 2;
            for (int k = 0; k < outlets.Count && moved < sources.Count; k++)
            {
                var p = outlets[k];
                if (p.y != lowest) continue;
                acc += take;
                if (acc < count) continue;
                acc -= count;
                int dst = w.Idx(p.x, p.y, p.z);
                if (w.g[dst] != 0 && !ops.EvictLiquid(dst, -1, w.ChunkOf(dst), footprint))
                {
                    // Запертая жидкость: пробуем другой выход с тем же зерном.
                    p.y = w.sy;
                    outlets[k] = p;
                    continue;
                }
                int src = sources[moved++];
                w.g[dst] = w.g[src];
                w.materials.Add(dst, w.g[dst]);
                w.mass[dst] = w.mass[src];
                w.state[dst] = w.state[src];
                w.g[src] = 0;
                w.mass[src] = 0f;
                w.state[src] = 0;
                w.MarkDirty(dst);
                w.MarkDirty(src);
                p.y = FreeHeight(p.x, p.y + 1, p.z);
                outlets[k] = p;
            }
        }
        return moved;
    }
}
