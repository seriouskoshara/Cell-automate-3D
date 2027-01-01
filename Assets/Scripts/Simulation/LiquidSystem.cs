using UnityEngine;

public class LiquidSystem
{
    readonly SimContext c;

    // Поток переносит целые четверти. Компоненты смеси сохраняют точные доли.
    public const float Unit = .25f;
    const float EmptyEps = 1e-6f;
    public static float LateralDampMax = .85f;

    internal static int Units(float volume) => System.Math.Max(0, (int)((volume + EmptyEps) * 4f));
    internal static float Height(float volume) => volume <= 0f ? 0f :
        Mathf.Clamp(Mathf.CeilToInt((volume - EmptyEps) * 4f), 1, 4) * Unit;

    // Демпфирование меняет скорость переноса, а не размер последней порции.
    static int Rate(int available, float speed)
    {
        if (available <= 0 || speed <= 0) return 0;
        return Mathf.Clamp(Mathf.CeilToInt(available * speed), 1, available);
    }

    // Шаги локального индекса внутри чанка в порядке x, z, y.
    const int Mask = VoxelWorld.ChunkMask;
    const int CS = VoxelWorld.ChunkSize;
    const int ZS = 1 << VoxelWorld.ChunkBits;
    const int YS = 1 << (2 * VoxelWorld.ChunkBits);

    // Номер вызова Flow: соль генератора чанка (за один тик Flow может вызываться несколько раз)
    int flowCount;
    public void ResetSequence() => flowCount = 0;

    // Метка времени после копирования массы (для замера фазы обхода)
    long flowT1;
    LiquidSurface surface;

    public LiquidSystem(SimContext ctx) { c = ctx; }

    // Разные составы обмениваются по массе содержимого. У однородной
    // жидкости разность заполнения устраняет Flow, а не перестановка клеток.
    public void StepSwap(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        var w = c.w;
        int below = (y & Mask) != 0 ? i - YS : w.Idx(x, y - 1, z);
        byte t = w.g[below];
        if (t == 0 || w.moved[below] || c.reg.kind[t] == MatKind.Solid || c.reg.kind[t] == MatKind.Plant) return;
        bool mixed = w.IsMixed(i) || w.IsMixed(below);
        if (t == m && !mixed) return;
        if (mixed && c.ops.IsLiquid(t))
        {
            var a = w.Mixture(i);
            var b = w.Mixture(below);
            if (a.Weight(c.reg.dens) <= b.Weight(c.reg.dens) + 1e-6f || !Different(a, b)) return;
        }
        else if (c.CellMass(i) <= c.CellMass(below) + 1e-6f) return;
        c.ops.Swap(i, below);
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
        return t == 0 ? !c.w.PaneAt(j) : c.ops.IsLiquid(t);
    }

    // Подходит ли клетка j как приёмник остатка: та же жидкость, чанк загружен и
    // входит в набор потока (тот же чанк, что и у i, либо активный)
    bool MergeTarget(int i, int j, byte m)
    {
        var w = c.w;
        if (!c.ops.IsLiquid(w.g[j]) || w.newMass[j] <= EmptyEps ||
            w.newMass[j] + w.newMass[i] > 1f + EmptyEps) return false;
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
    public void Flow() => Flow(true);

    internal void Flow(bool standalone)
    {
        int salt = BeginFlow(standalone);
        int chunkCount = c.w.chunkCount;
        for (int chunk = 0; chunk < chunkCount; chunk++)
            FlowChunk(chunk, salt);
        EndFlow();
        if (standalone) c.w.current.Finish(c, null);
    }

    // Подготовка шага: номер вызова, набор затронутых чанков, копия массы и состояния.
    // Возвращает соль генератора для FlowChunk
    public int BeginFlow() => BeginFlow(true);

    internal int BeginFlow(bool standalone)
    {
        var w = c.w;
        if (standalone) w.current.Advance(c.reg.StepsPerSecond > 0 ? c.reg.StepsPerSecond : 30f);

        flowCount++;

        long f0 = PerfStats.Now();

        // mass и state остаются снимком источников до завершения всех переносов.
        // Автономный Flow может вызываться без нормализации.
        c.ops.normalizedFlow = !standalone && c.ops.skipDryLayers;
        w.BuildFlowSet(c.ops.chunkLiquid);
        w.CopyMassForSet();
        System.Array.Clear(c.ops.flowMaterial, 0, w.chunkCount);
        System.Array.Clear(c.ops.flowCellsReady, 0, w.chunkCount);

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
        float gDamp = c.flowDamping;
        float fs = c.flowScale;
        float dampMax = LateralDampMax;
        var mass = w.mass;
        var localMass = mass.Page(chunk);
        // Изменения после нормализации (включая заявки из соседних чанков)
        // делают карту слоёв недостоверной до следующего тика.
        int layers = ops.normalizedFlow && !w.chunkEvent[chunk] ? ops.liquidLayers[chunk] : -1;
        byte uniform = 0;
        var cells = ops.useFlowMask ? ops.phaseCells : null;
        // На плотном чанке линейный проход дешевле построения полного индекса.
        int maskBudget = VoxelWorld.ChunkVolume / 8;
        if (cells != null)
            System.Array.Clear(cells, chunk * (VoxelWorld.ChunkVolume / 32), VoxelWorld.ChunkVolume / 32);

        // Генератор чанка: зависит только от seed мира, номера вызова Flow и номера чанка
        c.rnd.Seed(salt, chunk);

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int x0 = cx << VoxelWorld.ChunkBits;
        int y0 = cy << VoxelWorld.ChunkBits;
        int z0 = cz << VoxelWorld.ChunkBits;
        int x1 = x0 + VoxelWorld.ChunkSize;
        if (x1 > w.MaxX) x1 = w.MaxX;

        for (int ly = 0; ly < VoxelWorld.ChunkSize; ly++)
        {
            if ((layers & (1 << ly)) == 0) continue;
            int y = y0 + ly;
            if (y >= w.sy) break;

            for (int lz = 0; lz < VoxelWorld.ChunkSize; lz++)
            {
                int z = z0 + lz;
                if (z >= w.MaxZ) break;

                // Индекс первой клетки строки в чанке
                int rowBase = (chunk << VoxelWorld.ChunkShift) | (ly * YS) | (lz * ZS);

                for (int x = x0; x < x1; x++)
                {
                    int lx = x - x0;
                    int i = rowBase | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n || kind[m] != MatKind.Liquid) continue;
                    // Даже moved и нулевая масса участвуют в обработке остатков.
                    if (cells != null)
                    {
                        if (--maskBudget == 0) cells = null;
                        else cells[i >> 5] |= 1u << (i & 31);
                    }
                    bool mixed = w.IsMixed(i);
                    if (uniform == 0) uniform = m;
                    if (mixed || m != uniform) uniform = byte.MaxValue;
                    if (w.moved[i]) continue;

                    float rem = localMass == null ? 0f : localMass[i & (VoxelWorld.ChunkVolume-1)];
                    if (rem <= 0f) continue;
                    // Внутри заполненного объёма нет места для переноса.
                    // Порядок случайных направлений для остальных клеток сохраняется.
                    if (ops.skipDryLayers && rem == 1f && ly > 0 && lx > 0 && lx < Mask && lz > 0 && lz < Mask)
                    {
                        int at = i & (VoxelWorld.ChunkVolume-1);
                        if (localMass[at-YS] == 1f && localMass[at-1] == 1f && localMass[at+1] == 1f &&
                            localMass[at-ZS] == 1f && localMass[at+ZS] == 1f)
                        {
                            c.rnd.Ri(4);
                            continue;
                        }
                    }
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
                            int space = 4 - Mathf.CeilToInt((mass[j] - EmptyEps) * 4f);
                            int down = Rate(Mathf.Min(Units(rem), space), damp * fs);
                            float f = down * Unit;
                            // Точный остаток реакции или старого мира меньше
                            // четверти падает целиком, не дробится и не округляется.
                            if (rem < Unit && rem + mass[j] <= 1f) f = rem;
                            if (f > 0f)
                            {
                                if (!local) ops.TransferOut(i, chunk, 4, lz * CS + lx, j, f);
                                if (!local || ops.TransferLocal(i, j, f)) rem -= f;
                            }
                        }
                    }
                    if (rem <= 0f) continue;

                    // Перепад в одну четверть устойчив. При большем перепаде отдаём половину разницы.
                    int remaining = Units(rem);
                    if (remaining >= 2)
                    {
                        int s = w.current.FirstDirection(i, c.rnd.Ri(4));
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
                            int occupied = Units(inChunk ? localMass[j & (VoxelWorld.ChunkVolume-1)] : mass[j]);
                            int difference = remaining - occupied;
                            if (difference < 2 || occupied >= 4) continue;
                            int available = Mathf.Min(difference / 2, 4 - occupied);
                            float f = Rate(available, latDamp * vf * fs) * Unit;
                            if (f > 0f)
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
                                remaining = Units(rem);
                                if (remaining < 2) break;
                            }
                        }
                    }
                    if (rem <= 0f) continue;

                    // Вверх
                    if (remaining > 4 && y + 1 < w.sy)
                    {
                        bool local = ly < Mask;
                        int j = local ? i + YS : w.Idx(x, y + 1, z);
                        if (local ? CanFlowLocal(j) : CanFlow(j))
                        {
                            int excess = Mathf.Min(remaining - 4, 4 - Units(mass[j]));
                            float f = Rate(excess, damp * fs) * Unit;
                            if (f > 0f)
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
        ops.flowCellsReady[chunk] = cells != null;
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
        if (!c.ops.IsLiquid(other)) return;
        float vj = w.newMass[j];
        if (vj <= EmptyEps) return;
        float vi = w.newMass[i];
        if (c.ops.fastDiffusion && w.TryDiffusePairs(i,j,vi,vj)) return;
        if (other == w.g[i] && !w.IsMixed(i) && !w.IsMixed(j)) return;
        DiffuseGeneral(i,j,vi,vj);
    }

    void DiffuseGeneral(int i, int j, float vi, float vj)
    {
        var w = c.w;
        var a = w.BufferedMixture(i,vi);
        var b = w.BufferedMixture(j,vj);
        LiquidMix left, right;
        if (c.ops.fastDiffusion && LiquidMix.DiffusePair(ref a, ref b, vi, vj, out bool changed))
        {
            if (!changed) return;
            left = a;
            right = b;
        }
        else
        {
            if (!Different(a, b) || !a.CanCombine(b)) return;
            // Половина пути к общей концентрации. Вторая клетка получает
            // остаток каждого компонента, чтобы не накапливать ошибку округления.
            var ids = a;
            ids.TryCombine(b);
            left = right = default;
            for (int k = 0; k < ids.Count; k++)
            {
                byte id = ids.Id(k);
                double sum = (double)a.Amount(id) + b.Amount(id);
                float v = (float)(0.5 * (a.Amount(id) + sum * vi / ((double)vi + vj)));
                left.Add(id, v);
                right.Add(id, (float)(sum - v));
            }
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
        // Внутренние клетки не требуют поиска соседних чанков.
        if ((local & Mask) != 0 && (local & Mask) != Mask &&
            (local & (Mask * ZS)) != 0 && (local & (Mask * ZS)) != Mask * ZS &&
            local >= YS && local < Mask * YS)
        {
            Diffuse(i, i-1);
            Diffuse(i, i-ZS);
            Diffuse(i, i-YS);
            return;
        }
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

    // Только чтение между ApplyPending и первым слиянием. В однородном
    // объёме без остатков нужны лишь кандидаты на открытую поверхность.
    System.Collections.Generic.List<int>[] candidates;
    bool[] simple;
    readonly System.Threading.Tasks.ParallelOptions residueOptions=new();

    void GatherSurface(int k)
    {
        var w=c.w;
        int ch=w.flowSet[k];
        simple[ch]=false;
        var ops=c.ops;
        if (!w.chunkLoaded[ch] || !w.chunkActive[ch] || !ops.chunkLiquid[ch] || NeedsDiffusion(ch)) return;
        var volumes=w.newMass.Page(ch);
        if (volumes==null) return;
        var list=candidates[ch]??=new System.Collections.Generic.List<int>();
        list.Clear();
        int b=w.ChunkBase(ch), limit=b+VoxelWorld.ChunkVolume;
        bool masked=ops.flowCellsReady[ch];
        for (int word=b>>5; word<(limit>>5); word++)
        {
            uint bits=masked ? ops.phaseCells[word] : uint.MaxValue;
            while (bits!=0)
            {
                int i=(word<<5)+CellOperations.PopFirst(ref bits);
                byte m=w.g[i];
                if (m==0 || m>=c.reg.n || c.reg.kind[m]!=MatKind.Liquid) continue;
                float v=volumes[i-b], minimum=c.reg.minMassOf[m];
                if (v<=EmptyEps || v<(minimum>0 ? minimum : c.minMass)) return;
                if (v>=Unit-EmptyEps && (i>=limit-YS || w.g[i+YS]==0)) list.Add(i);
            }
        }
        simple[ch]=true;
    }

    // Конфликтующие операции по-прежнему идут в порядке flowSet.
    public void EndFlow(int threads=1)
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
        long applied = PerfStats.Now();
        PerfStats.phClaims += applied - f2;

        // Остатки (серийно): пустые клетки очищаются, малые остатки сливаются в соседей,
        // изолированные капли сохраняются до появления места (в том числе при лимите 4).
        var nm = w.newMass;
        int[] set = w.flowSet;
        int setCount = w.flowSetCount;
        surface ??= new LiquidSurface(c);
        bool gather=threads>1 && setCount>=12;
        if (gather)
        {
            candidates??=new System.Collections.Generic.List<int>[w.chunkCount];
            simple??=new bool[w.chunkCount];
            residueOptions.MaxDegreeOfParallelism=threads;
            System.Threading.Tasks.Parallel.For(0,setCount,residueOptions,GatherSurface);
        }
        for (int k = 0; k < setCount; k++)
        {
            int ch = set[k];
            if (!w.chunkLoaded[ch] || !hasLiquid[ch]) continue;
            bool active = w.chunkActive[ch];
            bool diffuse = active && NeedsDiffusion(ch);
            var volumes = nm.Page(ch);
            var previous = w.mass.Page(ch);
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            if (gather && simple[ch] && !diffuse)
            {
                foreach (int i in candidates[ch])
                    if (volumes[i-b]>=Unit-EmptyEps && (i>=e-YS || g[i+YS]==0))
                        surface.Seed(i,previous==null ? w.mass[i]!=nm[i] : previous[i-b]!=volumes[i-b]);
                continue;
            }
            // Диффузия способна поменять материал и массу у соседей до их
            // прохода. В таком случае заново читаем исходную маску кандидатов.
            if (gather && diffuse)
                for (int f=0;f<6;f++)
                {
                    int neighbor=w.Neighbor(ch,f);
                    if (neighbor>=0) simple[neighbor]=false;
                }
            // Сосед вне FlowChunk может содержать старую воду. Для него нужен
            // полный обход. Младшие биты первыми сохраняют порядок слияний.
            bool masked = ops.flowCellsReady[ch];
            int word = b >> 5;
            uint bits = 0;
            do
            {
                int first = b, limit = e;
                if (masked)
                {
                    while (bits == 0 && word < (e >> 5)) bits = ops.phaseCells[word++];
                    if (bits == 0) break;
                    first = ((word - 1) << 5) + CellOperations.PopFirst(ref bits);
                    limit = first + 1;
                }
                for (int i = first; i < limit; i++)
                {
                    byte m = g[i];
                    if (m == 0 || m >= n || kind[m] != MatKind.Liquid) continue;

                    float v = volumes == null ? 0f : volumes[i-b];
                    // Обнуляем материал и состояние даже при выключенном отсечении остатков.
                    if (v <= EmptyEps) { ops.RemoveEmpty(i); continue; }
                    float mm = minOf[m] > 0f ? minOf[m] : gMin;
                    if (v >= mm)
                    {
                        if (diffuse) MixNeighbors(i);
                        if (active && v >= Unit - EmptyEps &&
                            ((i & (VoxelWorld.ChunkVolume - 1)) >= VoxelWorld.ChunkVolume - YS || g[i + YS] == 0))
                            surface.Seed(i, previous == null ? w.mass[i] != nm[i] : previous[i-b] != volumes[i-b]);
                        continue;
                    }

                    int j = FindMerge(i, m);
                    if (j >= 0)
                    {
                        if (gather) simple[j>>VoxelWorld.ChunkShift]=false;
                        ops.MergeResidue(i,j);
                    }
                }
            } while (masked);
        }

        long f3 = PerfStats.Now();
        PerfStats.phFlowRem += f3 - f2;
        PerfStats.phResidue += f3 - applied;

        // Возвращаем mass и state только для затронутых чанков.
        w.CommitMassForSet();

        long f4 = PerfStats.Now();
        PerfStats.phFlowCommit += f4 - f3;
        surface.Balance(flowCount);
        long balance = PerfStats.Now() - f4;
        PerfStats.phBalance += balance;
        PerfStats.phFlowRem += balance;
    }
}
