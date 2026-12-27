using UnityEngine;

// Расписание симуляции: уровни по расстоянию до персонажа (Full/Reduced), сон чанков
// и заморозка колонок вокруг выгруженных (буферное кольцо borderRing)
public class SimScheduler
{
    readonly SimContext c;
    readonly VoxelWorld w;

    // Кольцо замороженных колонок вокруг выгруженных, в чанках (минимум 1)
    public int borderRing = 1;

    readonly int layer;
    readonly bool[] colFrozen;
    bool anyFrozen;
    int lastVersion;
    int lastRing = 1;

    public SimScheduler(SimContext ctx)
    {
        c = ctx; w = ctx.w;
        layer = w.ncx * w.ncz;
        colFrozen = new bool[layer];
    }

    public int SleepingCount()
    {
        int n = 0;
        for (int i = 0; i < w.chunkCount; i++) if (w.chunkSleep[i]) n++;
        return n;
    }

    // Колонка (cx, cz) выгружена: проверяем самый нижний чанк колонки
    bool ColumnUnloaded(int cx, int cz)
    {
        return !w.chunkLoaded[cz * w.ncx + cx];
    }

    // Замороженные колонки: сама выгруженная и все в пределах ring чанков от неё
    void RebuildFrozen(int ring)
    {
        System.Array.Clear(colFrozen, 0, colFrozen.Length);
        anyFrozen = false;
        if (w.Windowed)
        {
            // За краем окна нет данных. За настоящим краем карты нет соседа.
            int left = w.MinX >> VoxelWorld.ChunkBits, front = w.MinZ >> VoxelWorld.ChunkBits;
            int right = left + w.ncx, back = front + w.ncz;
            for (int i = 0; i < layer; i++)
            {
                w.ChunkCoords(i, out int x, out _, out int z);
                colFrozen[i] = (left > 0 && x < left + ring) || (front > 0 && z < front + ring) ||
                    (right < VoxelWorld.MapColumns && x >= right - ring) ||
                    (back < VoxelWorld.MapColumns && z >= back - ring);
                anyFrozen |= colFrozen[i];
            }
            return;
        }
        for (int cz = 0; cz < w.ncz; cz++)
            for (int cx = 0; cx < w.ncx; cx++)
            {
                if (!ColumnUnloaded(cx, cz)) continue;
                anyFrozen = true;
                for (int dz = -ring; dz <= ring; dz++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        int qx = cx + dx, qz = cz + dz;
                        if (qx < 0 || qz < 0 || qx >= w.ncx || qz >= w.ncz) continue;
                        colFrozen[qz * w.ncx + qx] = true;
                    }
            }
    }

    // Определить, какие чанки считаются в этом тике. Возвращает число активных.
    // Выгруженные и замороженные (буферное кольцо) не считаются. Спящие не считаются.
    // Full: в радиусе fullRadius чанков по горизонтали от точки отсчёта.
    // Reduced: остальные, раз в period тиков со сдвигом по номеру чанка.
    public int Update(int tick, int fx, int fz, int fullRadius, int period, bool levels, bool sleep)
    {
        if (period < 1) period = 1;
        if (fullRadius < 0) fullRadius = 0;
        int ring = Mathf.Max(1, borderRing);
        if (w.loadVersion != lastVersion || ring != lastRing)
        {
            RebuildFrozen(ring);
            lastVersion = w.loadVersion;
            int previousRing = lastRing;
            lastRing = ring;
            // Заморозка или разморозка колонок: проснуться всем, лишнее снова уснёт
            if (!w.Windowed || ring != previousRing) w.WakeAll();
        }

        int pcx = fx >> VoxelWorld.ChunkBits;
        int pcz = fz >> VoxelWorld.ChunkBits;
        int count = 0;

        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            // Таймеру нужны фактические пропуски. Первый шаг Reduced может
            // наступить раньше периода, а вернуться в Full можно между шагами.
            w.timerTicks[ch] = w.chunkReduced[ch] && !w.chunkActive[ch] && tick > 1
                ? (byte)Mathf.Min(255, w.timerTicks[ch] + 1) : (byte)1;
            w.chunkReduced[ch] = false;
            if (!w.chunkLoaded[ch] || (anyFrozen && colFrozen[ch % layer]))
            {
                w.chunkActive[ch] = false; w.chunkMul[ch] = 1;
                continue;
            }
            if (sleep && w.chunkSleep[ch])
            {
                w.chunkActive[ch] = false; w.chunkMul[ch] = 1;
                continue;
            }
            if (!levels || period == 1)
            {
                w.chunkActive[ch] = true; w.chunkMul[ch] = 1; count++;
                continue;
            }

            int cx, cy, cz;
            w.ChunkCoords(ch, out cx, out cy, out cz);
            int dh = Mathf.Max(Mathf.Abs(cx - pcx), Mathf.Abs(cz - pcz));
            if (dh <= fullRadius)
            {
                w.chunkActive[ch] = true; w.chunkMul[ch] = 1; count++;
            }
            else
            {
                w.chunkReduced[ch] = true;
                bool due = ((tick + ch) % period) == 0;
                w.chunkActive[ch] = due;
                w.chunkMul[ch] = due ? (byte)Mathf.Min(period, 255) : (byte)1;
                if (due) count++;
            }
        }
        return count;
    }

    // В конце тика: счётчик тихих тиков у обработанных чанков и решение о сне
    public void UpdateSleep(int sleepAfter, bool fullFlow = true)
    {
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            if (!w.chunkActive[ch]) continue;
            if (w.chunkEvent[ch]) continue;
            w.chunkQuiet[ch]++;
            if (w.chunkQuiet[ch] >= sleepAfter)
            {
                // Тихий тик без расчёта воды не подтверждает равновесие.
                if (!fullFlow && !w.chunkReduced[ch] && c.ops.chunkLiquid[ch]) continue;
                if (IsInert(ch)) { w.chunkSleep[ch] = true; w.chunkQuiet[ch] = 0; }
                else w.chunkQuiet[ch] = -40;
            }
        }
    }

    // Может ли чанк измениться сам по себе (без внешних записей)
    bool IsInert(int chunk)
    {
        var g = w.g;
        var reg = c.reg;
        int n = reg.n;

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int bx = cx << VoxelWorld.ChunkBits;
        int by = cy << VoxelWorld.ChunkBits;
        int bz = cz << VoxelWorld.ChunkBits;
        int ex = Mathf.Min(VoxelWorld.ChunkSize, w.MaxX - bx);
        int ey = Mathf.Min(VoxelWorld.ChunkSize, w.sy - by);
        int ez = Mathf.Min(VoxelWorld.ChunkSize, w.MaxZ - bz);
        int baseI = chunk << VoxelWorld.ChunkShift;

        for (int ly = 0; ly < ey; ly++)
            for (int lz = 0; lz < ez; lz++)
                for (int lx = 0; lx < ex; lx++)
                {
                    int i = baseI | (ly << (2 * VoxelWorld.ChunkBits)) | (lz << VoxelWorld.ChunkBits) | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n) continue;

                    var k = reg.kind[m];
                    if (k == MatKind.Gas || k == MatKind.Effect) return false;
                    if (reg.lifeCh[m] > 0f) return false;

                    int x = bx + lx, y = by + ly, z = bz + lz;
                    if (k == MatKind.Liquid && y > 0 && w.mass[i] > 0f)
                    {
                        int below = w.Idx(x, y - 1, z);
                        if (w.g[below] == 0 && w.chunkLoaded[w.ChunkOf(below)]) return false;
                    }
                    if (k == MatKind.Powder && PowderMovable(x, y, z, m)) return false;
                    if (!reg.hasRule[m] && !w.IsMixed(i)) continue;
                    var parts = new ReactionMaterials(w, c.ops, i, m);
                    for (int p = 0; p < parts.Count; p++)
                    {
                        if (!parts.TryGet(p, out byte id) || id >= n) continue;
                        if (reg.lifeCh[id] > 0f || (reg.hasRule[id] && HasReaction(x, y, z, id))) return false;
                    }
                }
        return true;
    }

    bool PowderMovable(int x, int y, int z, byte m)
    {
        if (y == 0) return false;
        if (c.Pass(m, w.Idx(x, y - 1, z))) return true;
        for (int d = 0; d < 4; d++)
        {
            int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
            if (!w.In(nx, y - 1, nz)) continue;
            if (c.Pass(m, w.Idx(nx, y, nz)) && c.Pass(m, w.Idx(nx, y - 1, nz))) return true;
        }
        return false;
    }

    bool HasReaction(int x, int y, int z, byte m)
    {
        var reg = c.reg;
        if (reg.tickRules[m] != null) return true;
        int n = reg.n;
        for (int d = 0; d < 6; d++)
        {
            int nx = x + Dirs.NX[d], ny = y + Dirs.NY[d], nz = z + Dirs.NZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
            var others = new ReactionMaterials(w, c.ops, j, w.g[j]);
            for (int p = 0; p < others.Count; p++)
                if (others.TryGet(p, out byte o) && o < n && reg.contacts[m * n + o] != null) return true;
        }
        return false;
    }
}
