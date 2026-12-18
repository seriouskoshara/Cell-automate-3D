using UnityEngine;

public class LiquidSystem
{
    readonly SimContext c;

    // Минимальная масса одного переноса. Слишком большое значение мешает воде выравниваться
    // на больших объёмах (уклон поверхности копится), слишком малое не даёт чанку заснуть
    const float MinTransfer = 0.00001f;

    // Масса не выше этого значения считается пустой клеткой (шум float)
    const float EmptyEps = 1e-6f;

    // Наибольшее демпфирование бокового потока. Боковой обмен идёт по старой массе (все клетки одновременно),
    // и без демпфирования шахматное распределение переворачивается каждый шаг и не затухает (замер WaterFrontDump,
    // 18 декабря 2026). Демпфирование применяется всегда, а не только при f > minFlow, как у тонкой плёнки.
    // Шахматка затухает при damp * вязкость * множитель шага меньше 1. Чем больше значение, тем быстрее вода успокаивается
    // (замер WaterSettleSweep, 18 декабря 2026: 0,5 -> 0,85 ускоряет успокоение примерно на 36%).
    // Поле статическое, чтобы тест WaterSettleSweep мог перебирать значения без пересборки
    public static float LateralDampMax = 0.85f;

    // Порог бокового потока. Клетка с массой меньше порога не отдаёт воду в стороны (вниз отдаёт всегда),
    // но принимает воду от соседей, пока не накопит порог. Тонкая плёнка на кромке перестаёт растекаться и мерцать.
    // Масса не теряется. Погрешность поверхности не больше порога. 0 отключает порог
    public static float LateralMinMass = 0.03f;

    // Шаги локального индекса внутри чанка: x на 1, z на 32, y на 1024
    const int Mask = VoxelWorld.ChunkMask;
    const int CS = VoxelWorld.ChunkSize;
    const int ZS = 1 << VoxelWorld.ChunkBits;
    const int YS = 1 << (2 * VoxelWorld.ChunkBits);

    // Номер вызова Flow: соль генератора чанка (за один тик Flow может вызываться несколько раз)
    int flowCount;

    // Метка времени после копирования массы (для замера фазы обхода)
    long flowT1;

    public LiquidSystem(SimContext ctx) { c = ctx; }

    // Обмен целой клеткой: плотная жидкость тонет в более лёгкой
    public void StepSwap(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        int below = c.w.Idx(x, y - 1, z);
        byte t = c.w.g[below];
        if (t != 0 && t != m && c.Disp(m, below)) c.ops.Swap(i, below);
    }

    float Stable(float total)
    {
        float mc = c.maxCompress;
        if (total <= 1f) return 1f;
        if (total < 2f + mc) return (1f + total * mc) / (1f + mc);
        return (total + mc) * 0.5f;
    }

    // Приёмник в соседнем чанке: g не меняется во время прохода, читаем как есть
    bool CanFlow(byte m, int j)
    {
        byte t = c.w.g[j];
        return t == 0 || t == m;
    }

    // Приёмник в том же чанке: пустая клетка может быть уже занята заявкой другого вещества
    bool CanFlowLocal(byte m, int j)
    {
        byte t = c.w.g[j];
        if (t == 0)
        {
            byte cl = c.ops.claim[j];
            return cl == 0 || cl == m;
        }
        return t == m;
    }

    // Подходит ли клетка j как приёмник остатка: та же жидкость, чанк загружен и
    // входит в набор потока (тот же чанк, что и у i, либо активный)
    bool MergeTarget(int i, int j, byte m)
    {
        var w = c.w;
        if (w.g[j] != m) return false;
        int cj = j >> VoxelWorld.ChunkShift;
        if (!w.chunkLoaded[cj]) return false;
        return cj == (i >> VoxelWorld.ChunkShift) || w.chunkActive[cj];
    }

    // Сосед для слива остатка: вниз, 4 стороны, вверх; -1 если нет
    int FindMerge(int i, byte m)
    {
        var w = c.w;
        int x, y, z;
        w.Coords(i, out x, out y, out z);

        if (y > 0)
        {
            int j = w.Idx(x, y - 1, z);
            if (MergeTarget(i, j, m)) return j;
        }
        for (int d = 0; d < 4; d++)
        {
            int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
            if (!w.In(nx, y, nz)) continue;
            int j = w.Idx(nx, y, nz);
            if (MergeTarget(i, j, m)) return j;
        }
        if (y + 1 < w.sy)
        {
            int j = w.Idx(x, y + 1, z);
            if (MergeTarget(i, j, m)) return j;
        }
        return -1;
    }

    // Один шаг воды: подготовка, обход всех чанков, завершение
    public void Flow()
    {
        int salt = BeginFlow();
        int chunkCount = c.w.chunkCount;
        for (int chunk = 0; chunk < chunkCount; chunk++)
            FlowChunk(chunk, salt);
        EndFlow();
    }

    // Подготовка шага: номер вызова, набор затронутых чанков, копия массы.
    // Возвращает соль генератора для FlowChunk
    public int BeginFlow()
    {
        var w = c.w;

        flowCount++;

        long f0 = PerfStats.Now();

        // Копируем массу только в чанках, которых может коснуться поток
        w.BuildFlowSet();
        w.CopyMassForSet();

        flowT1 = PerfStats.Now();
        PerfStats.phFlowCopy += flowT1 - f0;

        return flowCount * 2 + 1;
    }

    // Обход одного чанка. Пишет только данные своего чанка: newMass, заявки, буферы граней,
    // flowAcc, chunkLiquid и пометки. Чтение соседей - только g, mass, moved.
    // Может выполняться на другом потоке со своим SimContext (свой генератор и flowScale)
    public void FlowChunk(int chunk, int salt)
    {
        var w = c.w;
        var ops = c.ops;
        if (!w.chunkActive[chunk] || !ops.chunkLiquid[chunk]) return;

        var g = w.g;
        var kind = c.reg.kind;
        var visc = c.reg.visc;
        var dampOf = c.reg.dampOf;
        int n = c.reg.n;
        float minFlow = c.minFlow;
        float gDamp = c.flowDamping;
        float fs = c.flowScale;
        float dampMax = LateralDampMax;
        float latMin = LateralMinMass;
        float[] mass = w.mass;

        // Генератор чанка: зависит только от seed мира, номера вызова Flow и номера чанка
        c.rnd.Seed(salt, chunk);

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int x0 = cx << VoxelWorld.ChunkBits;
        int y0 = cy << VoxelWorld.ChunkBits;
        int z0 = cz << VoxelWorld.ChunkBits;
        int x1 = x0 + VoxelWorld.ChunkSize;
        if (x1 > w.sx) x1 = w.sx;

        for (int ly = 0; ly < VoxelWorld.ChunkSize; ly++)
        {
            int y = y0 + ly;
            if (y >= w.sy) break;

            for (int lz = 0; lz < VoxelWorld.ChunkSize; lz++)
            {
                int z = z0 + lz;
                if (z >= w.sz) break;

                // Индекс первой клетки строки в чанке
                int rowBase = (chunk << VoxelWorld.ChunkShift) | (ly * YS) | (lz * ZS);

                for (int x = x0; x < x1; x++)
                {
                    int lx = x - x0;
                    int i = rowBase | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n || kind[m] != MatKind.Liquid || w.moved[i]) continue;

                    float rem = mass[i];
                    if (rem <= 0f) continue;
                    float vf = 1f - visc[m];
                    float damp = dampOf[m] > 0f ? dampOf[m] : gDamp;
                    float latDamp = damp < dampMax ? damp : dampMax;

                    // Вниз
                    if (y > 0)
                    {
                        bool local = ly > 0;
                        int j = local ? i - YS : w.Idx(x, y - 1, z);
                        if (local ? CanFlowLocal(m, j) : CanFlow(m, j))
                        {
                            float below = mass[j];
                            float f = Stable(rem + below) - below;
                            if (f > minFlow) f *= damp;
                            f *= fs;
                            f = Mathf.Clamp(f, 0f, Mathf.Min(1f, rem));
                            if (f >= MinTransfer)
                            {
                                if (local) ops.TransferLocal(i, j, m, f);
                                else ops.TransferOut(i, chunk, 4, lz * CS + lx, j, m, f);
                                rem -= f;
                            }
                        }
                    }
                    if (rem <= 0f) continue;

                    // В стороны, в случайном порядке. Клетка с массой меньше порога вбок не отдаёт
                    if (rem >= latMin)
                    {
                        int s = c.rnd.Ri(4);
                        for (int k = 0; k < 4; k++)
                        {
                            int d = (s + k) & 3;
                            int dx = Dirs.DX[d], dz = Dirs.DZ[d];
                            int nx = x + dx, nz = z + dz;
                            if (!w.In(nx, y, nz)) continue;
                            int nlx = lx + dx, nlz = lz + dz;
                            bool inChunk = ((nlx | nlz) & ~Mask) == 0;
                            int j = inChunk ? i + dx + dz * ZS : w.Idx(nx, y, nz);
                            if (!(inChunk ? CanFlowLocal(m, j) : CanFlow(m, j))) continue;
                            // Боковой поток демпфируется всегда: иначе у тонкой плёнки шахматка не затухает
                            float f = (rem - mass[j]) * 0.25f * latDamp;
                            f = Mathf.Clamp(f * vf * fs, 0f, rem);
                            if (f >= MinTransfer)
                            {
                                if (inChunk) ops.TransferLocal(i, j, m, f);
                                else
                                {
                                    int face = dx < 0 ? 0 : (dx > 0 ? 1 : (dz < 0 ? 2 : 3));
                                    int kk = dx != 0 ? ly * CS + lz : ly * CS + lx;
                                    ops.TransferOut(i, chunk, face, kk, j, m, f);
                                }
                                rem -= f;
                            }
                            if (rem <= 0f) break;
                        }
                    }
                    if (rem <= 0f) continue;

                    // Вверх
                    if (y + 1 < w.sy)
                    {
                        bool local = ly < Mask;
                        int j = local ? i + YS : w.Idx(x, y + 1, z);
                        if (local ? CanFlowLocal(m, j) : CanFlow(m, j))
                        {
                            float f = rem - Stable(rem + mass[j]);
                            if (f > minFlow) f *= damp;
                            f *= fs;
                            f = Mathf.Clamp(f, 0f, rem);
                            if (f >= MinTransfer)
                            {
                                if (local) ops.TransferLocal(i, j, m, f);
                                else ops.TransferOut(i, chunk, 5, lz * CS + lx, j, m, f);
                                rem -= f;
                            }
                        }
                    }
                }
            }
        }
    }

    // Завершение шага (серийно): заявки, буферы граней, просьбы к соседям, остатки, возврат массы
    public void EndFlow()
    {
        var w = c.w;
        var ops = c.ops;
        var g = w.g;
        var kind = c.reg.kind;
        var minOf = c.reg.minMassOf;
        var hasLiquid = ops.chunkLiquid;
        int n = c.reg.n;
        float gMin = c.minMass;

        long f2 = PerfStats.Now();
        PerfStats.phFlowMain += f2 - flowT1;

        // Применить заявки и буферы граней, затем просьбы чанков к соседям
        // до прохода по остаткам: чанк, получивший воду, должен попасть в обработку остатков
        ops.ApplyFlow();
        ops.ApplyPending();

        // Остатки (серийно): пустые клетки очищаются, малые остатки сливаются в соседей,
        // изолированные капли удаляются. Обходим весь набор потока, а не только активные чанки
        float[] nm = w.newMass;
        int[] set = w.flowSet;
        int setCount = w.flowSetCount;
        for (int k = 0; k < setCount; k++)
        {
            int ch = set[k];
            if (!w.chunkLoaded[ch] || !hasLiquid[ch]) continue;
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            for (int i = b; i < e; i++)
            {
                byte m = g[i];
                if (m == 0 || m >= n || kind[m] != MatKind.Liquid) continue;

                float mm = minOf[m] > 0f ? minOf[m] : gMin;
                float v = nm[i];
                if (v >= mm) continue;

                if (v <= EmptyEps) { ops.RemoveEmpty(i); continue; }

                int j = FindMerge(i, m);
                if (j >= 0) ops.MergeResidue(i, j);
                else ops.RemoveResidue(i);
            }
        }

        long f3 = PerfStats.Now();
        PerfStats.phFlowRem += f3 - f2;

        // Возвращаем результат в mass только для затронутых чанков
        w.CommitMassForSet();

        PerfStats.phFlowCommit += PerfStats.Now() - f3;
    }
}