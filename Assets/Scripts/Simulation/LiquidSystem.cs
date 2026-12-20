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
    public void ResetSequence() => flowCount = 0;

    // Метка времени после копирования массы (для замера фазы обхода)
    long flowT1;

    public LiquidSystem(SimContext ctx) { c = ctx; }

    // Разные составы обмениваются по массе содержимого. У однородной
    // жидкости разность заполнения устраняет Flow, а не перестановка клеток.
    public void StepSwap(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        var w = c.w;
        int below = w.Idx(x, y - 1, z);
        byte t = w.g[below];
        if (t == 0 || w.moved[below] || c.reg.kind[t] == MatKind.Solid) return;
        if (t == m && !w.IsMixed(i) && !w.IsMixed(below)) return;
        float upper = c.CellMass(i), lower = c.CellMass(below);
        if (upper <= lower + 1e-6f) return;
        if (c.ops.IsLiquid(t) && (w.IsMixed(i) || w.IsMixed(below)) &&
            !Different(w.Mixture(i), w.Mixture(below))) return;
        c.ops.Swap(i, below);
    }

    float Stable(float total)
    {
        float mc = c.maxCompress;
        if (total <= 1f) return 1f;
        if (total < 2f + mc) return (1f + total * mc) / (1f + mc);
        return (total + mc) * 0.5f;
    }

    // Спящий сосед может принять поток, выгруженный — нет: его данные лежат в ColumnStore.
    bool CanFlow(int j)
    {
        if (!c.w.chunkLoaded[j >> VoxelWorld.ChunkShift]) return false;
        return CanFlowLocal(j);
    }

    bool CanFlowLocal(int j)
    {
        byte t = c.w.g[j];
        return t == 0 || c.ops.IsLiquid(t);
    }

    // Подходит ли клетка j как приёмник остатка: та же жидкость, чанк загружен и
    // входит в набор потока (тот же чанк, что и у i, либо активный)
    bool MergeTarget(int i, int j, byte m)
    {
        var w = c.w;
        if (!c.ops.IsLiquid(w.g[j]) || w.newMass[j] <= EmptyEps) return false;
        if (w.IsMixed(i) || w.IsMixed(j))
        {
            var a = w.IsMixed(i) ? w.Mixture(i) : LiquidMix.Pure(m, w.newMass[i]);
            var b = w.IsMixed(j) ? w.Mixture(j) : LiquidMix.Pure(w.g[j], w.newMass[j]);
            if (!b.CanCombine(a)) return false;
        }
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

    // Подготовка шага: номер вызова, набор затронутых чанков, копия массы и состояния.
    // Возвращает соль генератора для FlowChunk
    public int BeginFlow()
    {
        var w = c.w;

        flowCount++;

        long f0 = PerfStats.Now();

        // mass и state остаются снимком источников до завершения всех переносов.
        w.BuildFlowSet();
        w.CopyMassForSet();
        System.Array.Clear(c.ops.flowMaterial, 0, w.chunkCount);

        flowT1 = PerfStats.Now();
        PerfStats.phFlowCopy += flowT1 - f0;

        return flowCount * 2 + 1;
    }

    // Обход одного чанка. Пишет только данные своего чанка: newMass, newState, заявки, буферы граней,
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
        byte uniform = 0;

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
                    if (m == 0 || m >= n || kind[m] != MatKind.Liquid) continue;
                    bool mixed = w.IsMixed(i);
                    if (uniform == 0) uniform = m;
                    if (mixed || m != uniform) uniform = byte.MaxValue;
                    if (w.moved[i]) continue;

                    float rem = mass[i];
                    if (rem <= 0f) continue;
                    float vf = 1f - visc[m];
                    float damp = dampOf[m] > 0f ? dampOf[m] : gDamp;
                    if (mixed)
                    {
                        var mix = w.Mixture(i);
                        vf = damp = 0;
                        for (int k = 0; k < mix.Count; k++)
                        {
                            byte id = mix.Id(k);
                            float share = mix.Volume(k) / rem;
                            vf += (1f - visc[id]) * share;
                            damp += (dampOf[id] > 0 ? dampOf[id] : gDamp) * share;
                        }
                    }
                    float latDamp = damp < dampMax ? damp : dampMax;

                    // Вниз
                    if (y > 0)
                    {
                        bool local = ly > 0;
                        int j = local ? i - YS : w.Idx(x, y - 1, z);
                        if (local ? CanFlowLocal(j) : CanFlow(j))
                        {
                            float below = mass[j];
                            float f = Stable(rem + below) - below;
                            if (f > minFlow) f *= damp;
                            f *= fs;
                            f = Mathf.Clamp(f, 0f, Mathf.Min(1f, rem));
                            if (f >= MinTransfer)
                            {
                                if (!local) ops.TransferOut(i, chunk, 4, lz * CS + lx, j, f);
                                if (!local || ops.TransferLocal(i, j, f)) rem -= f;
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
                            if (!(inChunk ? CanFlowLocal(j) : CanFlow(j))) continue;
                            // Боковой поток демпфируется всегда: иначе у тонкой плёнки шахматка не затухает
                            float f = (rem - mass[j]) * 0.25f * latDamp;
                            f = Mathf.Clamp(f * vf * fs, 0f, rem);
                            if (f >= MinTransfer)
                            {
                                if (inChunk)
                                {
                                    if (!ops.TransferLocal(i, j, f)) continue;
                                }
                                else
                                {
                                    int face = dx < 0 ? 0 : (dx > 0 ? 1 : (dz < 0 ? 2 : 3));
                                    int kk = dx != 0 ? ly * CS + lz : ly * CS + lx;
                                    ops.TransferOut(i, chunk, face, kk, j, f);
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
                        if (local ? CanFlowLocal(j) : CanFlow(j))
                        {
                            float f = rem - Stable(rem + mass[j]);
                            if (f > minFlow) f *= damp;
                            f *= fs;
                            f = Mathf.Clamp(f, 0f, rem);
                            if (f >= MinTransfer)
                            {
                                if (local) ops.TransferLocal(i, j, f);
                                else ops.TransferOut(i, chunk, 5, lz * CS + lx, j, f);
                            }
                        }
                    }
                }
            }
        }
        ops.flowMaterial[chunk] = uniform;
    }

    // Не проверять по три пары у каждой клетки в однородных водоёмах.
    bool NeedsDiffusion(int ch)
    {
        var w = c.w;
        var ops = c.ops;
        byte m = ops.flowMaterial[ch];
        if (m == byte.MaxValue) return true;
        for (int f = 0; f < 6; f++)
        {
            int n = w.Neighbor(ch, f);
            if (n < 0 || !w.chunkLoaded[n] || !ops.chunkLiquid[n]) continue;
            if (!w.chunkActive[n] || ops.flowMaterial[n] != m) return true;
        }
        return false;
    }

    // Разность концентраций, а не объёмов. Малый порог позволяет чанку уснуть.
    static bool Different(LiquidMix a, LiquidMix b)
    {
        float va = a.Total, vb = b.Total;
        for (int k = 0; k < a.Count; k++)
            if (Mathf.Abs(a.Volume(k) / va - b.Amount(a.Id(k)) / vb) > 0.0001f) return true;
        for (int k = 0; k < b.Count; k++)
            if (a.Amount(b.Id(k)) == 0 && b.Volume(k) / vb > 0.0001f) return true;
        return false;
    }

    // Встречный обмен равными объёмами даже в полностью заполненном бассейне.
    // Каждая пара обрабатывается один раз, после завершения всех воркеров.
    void Diffuse(int i, int j)
    {
        var w = c.w;
        byte other = w.g[j];
        if (!c.ops.IsLiquid(other) || w.newMass[j] <= EmptyEps) return;
        if (other == w.g[i] && !w.IsMixed(i) && !w.IsMixed(j)) return;
        float vi = w.newMass[i], vj = w.newMass[j];
        var a = w.IsMixed(i) ? w.Mixture(i) : LiquidMix.Pure(w.g[i], vi);
        var b = w.IsMixed(j) ? w.Mixture(j) : LiquidMix.Pure(other, vj);
        if (!Different(a, b) || !a.CanCombine(b)) return;
        // Половина пути к общей концентрации. Вторая клетка получает
        // остаток каждого компонента, чтобы не накапливать ошибку округления.
        var ids = a;
        ids.TryCombine(b);
        LiquidMix left = default, right = default;
        for (int k = 0; k < ids.Count; k++)
        {
            byte id = ids.Id(k);
            double sum = (double)a.Amount(id) + b.Amount(id);
            float v = (float)(0.5 * (a.Amount(id) + sum * vi / ((double)vi + vj)));
            left.Add(id, v);
            right.Add(id, (float)(sum - v));
        }
        w.SetMixture(i, left);
        w.SetMixture(j, right);
        w.newMass[i] = left.Total;
        w.newMass[j] = right.Total;
        w.MarkDirty(i);
        w.MarkDirty(j);
    }

    void MixNeighbors(int i)
    {
        var w = c.w;
        int local = i & (VoxelWorld.ChunkVolume - 1);
        int ch = i >> VoxelWorld.ChunkShift;
        // У границы неактивный сосед тоже входит в набор потока.
        for (int axis = 0; axis < 3; axis++)
        {
            int step = axis == 0 ? 1 : axis == 1 ? ZS : YS;
            int coord = (local / step) & Mask;
            if (coord != 0) Diffuse(i, i - step);
            else
            {
                int n = w.Neighbor(ch, axis * 2);
                if (n >= 0 && w.chunkLoaded[n]) Diffuse(i, w.ChunkBase(n) + local + Mask * step);
            }
            if (coord == Mask)
            {
                int n = w.Neighbor(ch, axis * 2 + 1);
                if (n >= 0 && w.chunkLoaded[n] && !w.chunkActive[n])
                    Diffuse(i, w.ChunkBase(n) + local - Mask * step);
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
        // изолированные капли сохраняются до появления места (в том числе при лимите 4).
        float[] nm = w.newMass;
        int[] set = w.flowSet;
        int setCount = w.flowSetCount;
        for (int k = 0; k < setCount; k++)
        {
            int ch = set[k];
            if (!w.chunkLoaded[ch] || !hasLiquid[ch]) continue;
            bool diffuse = w.chunkActive[ch] && NeedsDiffusion(ch);
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            for (int i = b; i < e; i++)
            {
                byte m = g[i];
                if (m == 0 || m >= n || kind[m] != MatKind.Liquid) continue;

                float v = nm[i];
                // Обнуляем материал и состояние даже при выключенном отсечении остатков.
                if (v <= EmptyEps) { ops.RemoveEmpty(i); continue; }
                float mm = minOf[m] > 0f ? minOf[m] : gMin;
                if (v >= mm)
                {
                    if (diffuse) MixNeighbors(i);
                    continue;
                }

                int j = FindMerge(i, m);
                if (j >= 0) ops.MergeResidue(i, j);
            }
        }

        long f3 = PerfStats.Now();
        PerfStats.phFlowRem += f3 - f2;

        // Возвращаем mass и state только для затронутых чанков.
        w.CommitMassForSet();

        PerfStats.phFlowCommit += PerfStats.Now() - f3;
    }
}