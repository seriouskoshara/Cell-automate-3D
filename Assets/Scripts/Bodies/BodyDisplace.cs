using UnityEngine;

// Вытеснение сыпучего вещества телами (часть класса BodyManager).
// Жидкость вытесняется самой симуляцией: см. CellOperations.EvictLiquid (вызывается при штамповке в BodyManager.StampAll).
public partial class BodyManager
{
    [Header("Вытеснение")]
    public bool displacePowder = true;
    [Tooltip("Сколько клеток просматривает поиск пустого места для вытесненного сыпучего")]
    public int maxSearchCells = 3000;
    [Tooltip("Сколько клеток жидкости тела вытесняют за один тик (остальные ждут следующих тиков)")]
    public int evictPerTick = 48;
    [Tooltip("Запас сверх нормы, который клетка воды принимает при вытеснении (давление)")]
    public float evictOverfill = 0.25f;

    int displacedCells;

    void DisplaceAll()
    {
        ops.evictOverfill = evictOverfill;
        displacedCells = 0;
        if (!displacePowder) return;

        for (int q = 0; q < fpList.Count; q++)
        {
            int i = fpList[q];
            byte id = w.g[i];
            if (id != 0 && isPow[id]) DisplacePowder(i, id);
        }
    }

    // Вытеснить сыпучее вещество в ближайшую пустую клетку вне следа тел
    void DisplacePowder(int src, byte id)
    {
        bfsQ.Clear();
        bfsSeen.Clear();
        bfsQ.Add(src);
        bfsSeen.Add(src);
        int head = 0;

        while (head < bfsQ.Count && bfsQ.Count < maxSearchCells)
        {
            int i = bfsQ[head++];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 0; d < 6; d++)
            {
                int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                if (!w.In(nx, ny, nz)) continue;
                int j = w.Idx(nx, ny, nz);
                if (!bfsSeen.Add(j)) continue;
                if (fp.Contains(j)) { bfsQ.Add(j); continue; }
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
                if (w.g[j] != 0) continue;

                w.g[j] = id;
                w.mass[j] = 0f;
                w.g[src] = 0;
                w.mass[src] = 0f;
                w.MarkDirty(j);
                w.MarkDirty(src);
                displacedCells++;
                return;
            }
        }
    }
}