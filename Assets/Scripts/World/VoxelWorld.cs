using System;
using System.Runtime.CompilerServices;

public partial class VoxelWorld
{
    public const int ChunkBits = 4;
    public const int ChunkSize = 1 << ChunkBits;
    public const int ChunkMask = ChunkSize - 1;
    public const int ChunkShift = 3 * ChunkBits;
    public const int ChunkVolume = 1 << ChunkShift;

    public readonly int sx, sy, sz;
    public readonly int ncx, ncy, ncz;
    public readonly int chunkCount;
    public readonly ChunkMaterials materials;
    internal readonly LiquidCurrent current;
    internal SurfaceStains stains;
    internal WindowPanes panes;
    internal bool PaneAt(int cell) => panes?.At(cell)!=null;

    public readonly byte[] g;
    // У жидкости mass — суммарное заполнение, g — преобладающий материал.
    // Дополнительные данные нужны только чанкам, где есть смесь.
    readonly LiquidMix[][] mixtures;
    public MassField mass;
    public MassField newMass;
    public readonly bool[] moved;
    readonly bool[] movedChunks;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetMoved(int i)
    {
        moved[i] = true;
        movedChunks[i >> ChunkShift] = true;
    }

    // Между тиками, после барьера воркеров. Писатели ставят один и тот же флаг.
    internal void BeginMoves()
    {
        if (!Windowed) { ClearMoved(); return; }
        for (int ch=0; ch<chunkCount; ch++)
        {
            if (!movedChunks[ch]) continue;
            Array.Clear(moved,ChunkBase(ch),ChunkVolume);
            movedChunks[ch]=false;
        }
    }

    // [Правила] Байт состояния клетки (таймер, заряд или направление по материалу). 0 по умолчанию
    public byte[] state, newState;

    // Признак изменения чанка для рендера (MeshDirty)
    public readonly bool[] chunkDirty;
    // IDs set by the renderer. Only air and non-occluding gas/effects can
    // change in this layer. Simulation wake-up still crosses chunk borders.
    internal readonly bool[] plume=new bool[256], plumeDirty;
    internal readonly bool[] lightDirty, plantDirty, mixDirty;
    // Уровень симуляции: считать ли чанк в этом тике и сколько тиков он «пропустил»
    public readonly bool[] chunkActive;
    // Участок Reduced доступен для связного потока даже между его тиками.
    // Замороженное кольцо и выгруженные колонки сюда не входят.
    public readonly bool[] chunkReduced;
    public readonly byte[] chunkMul;
    internal readonly byte[] timerTicks;
    // Сон чанка: спит, счётчик тихих тиков, было ли изменение в текущем тике
    public readonly bool[] chunkSleep;
    public readonly int[] chunkQuiet;
    public readonly bool[] chunkEvent;
    // Загружен ли чанк в мир. Выгруженный: данные лежат в складе, в мире пусто, не считается и не рисуется
    public readonly bool[] chunkLoaded;
    // Растёт при каждой загрузке и выгрузке колонки (планировщик пересчитывает замороженные колонки)
    public int loadVersion;

    // Чанки, затронутые потоком жидкости в этом тике: активные и их соседи по граням
    public readonly int[] flowSet;
    public int flowSetCount;
    readonly bool[] flowMark;

    // Соседние чанки по граням: -x, +x, -z, +z, -y, +y (или -1)
    readonly int[] nb;
    // Все 26 соседей: индекс (dx+1) + (dy+1)*3 + (dz+1)*9 (или -1)
    readonly int[] nb26;
    readonly (int x,int y,int z)[] chunkPosition;

    // Отложенные события. Внутри тика чанк пишет только свои флаги; просьбы к соседям
    // копятся в масках своего чанка и применяются в ApplyPendingFlags (фаза 5 контракта)
    public bool deferEvents;
    readonly uint[] pendWake, pendMixWake;

    // Пометки клеток в чужих чанках: список принадлежит чанку-источнику (тот, что обрабатывает клетку),
    // применяется серийно в ApplyPendingFlags
    readonly int[][] xList;
    readonly int[] xCnt;

    static int ChunksFor(int size) => 1 + ((size - 1) >> ChunkBits);

    internal static bool FitsMassArray(int sx, int sy, int sz)
    {
        if (sx <= 0 || sy <= 0 || sz <= 0) return false;
        // Сохраняем предел прежней плотной сетки для индексов и прочих
        // массивов. В расчёт входит самый тяжёлый случай заполнения всех страниц.
        const int maxChunks = int.MaxValue / (sizeof(float) * ChunkVolume);
        return (long)ChunksFor(sx) * ChunksFor(sy) <= maxChunks / ChunksFor(sz);
    }

    public VoxelWorld(int sx, int sy, int sz)
    {
        if (!FitsMassArray(sx, sy, sz))
            throw new ArgumentOutOfRangeException(nameof(sx),
                $"Недопустимая сетка {sx} × {sy} × {sz}. Размеры должны быть положительными, масса при полном заполнении меньше 2 ГиБ на буфер.");
        this.sx = sx; this.sy = sy; this.sz = sz;
        ncx = ChunksFor(sx);
        ncy = ChunksFor(sy);
        ncz = ChunksFor(sz);
        chunkCount = ncx * ncy * ncz;
        materials = new ChunkMaterials(chunkCount);
        current = new LiquidCurrent(this);
        int len = chunkCount << ChunkShift;
        g = new byte[len];
        mixtures = new LiquidMix[chunkCount][];
        mass = new MassField(chunkCount);
        newMass = new MassField(chunkCount);
        moved = new bool[len];
        movedChunks = new bool[chunkCount];
        state = new byte[len];      // [Правила]
        newState = new byte[len];   // [Правила]

        chunkDirty = new bool[chunkCount];
        plumeDirty = new bool[chunkCount];
        mixDirty = new bool[chunkCount];
        lightDirty = new bool[chunkCount];
        plantDirty = new bool[chunkCount];
        chunkActive = new bool[chunkCount];
        chunkReduced = new bool[chunkCount];
        chunkMul = new byte[chunkCount];
        timerTicks = new byte[chunkCount];
        chunkSleep = new bool[chunkCount];
        chunkQuiet = new int[chunkCount];
        chunkEvent = new bool[chunkCount];
        chunkLoaded = new bool[chunkCount];
        flowSet = new int[chunkCount];
        flowMark = new bool[chunkCount];
        pendWake = new uint[chunkCount];
        pendMixWake = new uint[chunkCount];
        xList = new int[chunkCount][];
        xCnt = new int[chunkCount];
        for (int c = 0; c < chunkCount; c++) { chunkActive[c] = true; chunkMul[c] = 1; chunkLoaded[c] = true; }

        nb = new int[chunkCount * 6];
        nb26 = new int[chunkCount * 27];
        chunkPosition = new (int,int,int)[chunkCount];
        BuildNeighbors();
        MarkAllDirty();
    }

    void BuildNeighbors(bool moveX=false, bool moveZ=false)
    {
        int layer = ncx * ncz;
        for (int cz=firstZ; cz<firstZ+ncz; cz++)
        for (int cx=firstX; cx<firstX+ncx; cx++)
        {
            // При сдвиге на один чанк связи меняются только у краёв и прежнего края.
            if ((moveX || moveZ) &&
                !(moveX && (cx-firstX < 2 || firstX+ncx-cx <= 2)) &&
                !(moveZ && (cz-firstZ < 2 || firstZ+ncz-cz <= 2))) continue;
            for (int cy=0; cy<ncy; cy++) BuildColumnSlot(cx,cy,cz,layer);
        }
    }

    void BuildColumnSlot(int cx,int cy,int cz,int layer)
    {
        int c = Slot(cx,cy,cz);
        chunkPosition[c] = (cx,cy,cz);
        nb[c * 6 + 0] = cx > firstX ? Slot(cx-1,cy,cz) : -1;
        nb[c * 6 + 1] = cx < firstX + ncx - 1 ? Slot(cx+1,cy,cz) : -1;
        nb[c * 6 + 2] = cz > firstZ ? Slot(cx,cy,cz-1) : -1;
        nb[c * 6 + 3] = cz < firstZ + ncz - 1 ? Slot(cx,cy,cz+1) : -1;
        nb[c * 6 + 4] = cy > 0 ? c - layer : -1;
        nb[c * 6 + 5] = cy < ncy - 1 ? c + layer : -1;

        for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int qx = cx + dx, qy = cy + dy, qz = cz + dz;
                    int idx = (dx + 1) + (dy + 1) * 3 + (dz + 1) * 9;
                    if ((uint)(qx-firstX) >= ncx || (uint)(qz-firstZ) >= ncz || (uint)qy >= ncy)
                        nb26[c * 27 + idx] = -1;
                    else
                        nb26[c * 27 + idx] = Slot(qx,qy,qz);
                }
    }

    public int Length { get { return g.Length; } }

    internal bool HasMixturePage(int chunk) => mixtures[chunk] != null;

    public bool IsMixed(int i)
    {
        var page = mixtures[i >> ChunkShift];
        return page != null && page[i & (ChunkVolume - 1)].Mixed;
    }

    // Внутри потока объём чистой жидкости уже находится в рабочем буфере.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LiquidMix BufferedMixture(int i, float volume)
    {
        var page = mixtures[i >> ChunkShift];
        if (page != null)
        {
            var mix = page[i & (ChunkVolume-1)];
            if (mix.Count > 1) return mix;
        }
        return LiquidMix.Pure(g[i],volume);
    }

    // Две пары всегда помещаются в четыре слота. Полные составы нужны
    // только если хотя бы в одной клетке есть третья примесь.
    internal bool CanMix(int i, int j)
    {
        var a = mixtures[i >> ChunkShift];
        var b = mixtures[j >> ChunkShift];
        if ((a == null || !a[i & (ChunkVolume-1)].HasThird) &&
            (b == null || !b[j & (ChunkVolume-1)].HasThird)) return true;
        return Mixture(i).CanCombine(Mixture(j));
    }

    // В серийной фазе ссылки на уже созданные страницы стабильны.
    // При появлении или исчезновении компонента нужен обычный SetMixture.
    internal bool TryDiffusePairs(int i, int j, float vi, float vj)
    {
        var a = mixtures[i >> ChunkShift];
        var b = mixtures[j >> ChunkShift];
        if (a == null || b == null) return false;
        ref var x = ref a[i & (ChunkVolume-1)];
        ref var y = ref b[j & (ChunkVolume-1)];
        if (!x.IsPair || !y.IsPair ||
            !LiquidMix.DiffusePair(ref x, ref y, vi, vj, out bool changed)) return false;
        if (!changed) return true;
        CommitPair(i, x.Dominant, x.Total);
        CommitPair(j, y.Dominant, y.Total);
        return true;
    }

    // Состав пары не изменился. Оба ID уже зарегистрированы при первом
    // SetMixture или нормализации, меняются только доли и преобладающий ID.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void CommitPair(int i, byte id, float volume)
    {
        int ch = i >> ChunkShift;
        newMass[i] = volume;
        if (g[i] != id || mass[i] != volume)
        {
            g[i] = id;
            mass[i] = volume;
            MarkDirty(i);
            return;
        }

        // Та же смесь с другими долями. Геометрия, тени и свет неизменны.
        // Соседей всё равно будим в той же фазе, что и при полном обновлении.
        mixDirty[ch] = true;
        TouchAwake(i);
        uint mask = neighborMasks[i & (ChunkVolume-1)];
        if (deferEvents) pendMixWake[ch] |= mask;
        else WakeNeighbors(ch, mask, 0);
    }

    public LiquidMix Mixture(int i)
    {
        var page = mixtures[i >> ChunkShift];
        if (page != null)
        {
            var mix = page[i & (ChunkVolume - 1)];
            if (mix.Count > 1) return mix;
        }
        return LiquidMix.Pure(g[i], mass[i]);
    }

    public void ClearMixture(int i)
    {
        var page = mixtures[i >> ChunkShift];
        if (page != null) page[i & (ChunkVolume - 1)] = default;
    }

    public void SetMixture(int i, LiquidMix mix)
    {
        materials.AddMix(i, mix);
        g[i] = mix.Dominant;
        mass[i] = mix.Total;
        if (mix.Count < 2) { ClearMixture(i); return; }
        int ch = i >> ChunkShift;
        // Два владельца могут одновременно вытеснять жидкость в разные клетки
        // одного соседнего чанка. Опубликовать страницу можно только один раз.
        if (mixtures[ch] == null)
            System.Threading.Interlocked.CompareExchange(ref mixtures[ch], new LiquidMix[ChunkVolume], null);
        mixtures[ch][i & (ChunkVolume - 1)] = mix;
    }

    // Номер чанка в старших битах, локальный индекс (y, z, x по 4 бита) в младших 12
    public int Idx(int x, int y, int z)
    {
        int chunk = Slot(x >> ChunkBits, y >> ChunkBits, z >> ChunkBits);
        return (chunk << ChunkShift)
             | ((y & ChunkMask) << (2 * ChunkBits))
             | ((z & ChunkMask) << ChunkBits)
             | (x & ChunkMask);
    }

    public bool In(int x, int y, int z)
    {
        return (uint)y < sy && ContainsXZ(x,z);
    }

    public int ChunkOf(int i) { return i >> ChunkShift; }

    public int ChunkBase(int chunk) { return chunk << ChunkShift; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ChunkCoords(int chunk, out int cx, out int cy, out int cz)
    {
        var p = chunkPosition[chunk];
        cx = p.x;
        cy = p.y;
        cz = p.z;
    }

    public void Coords(int i, out int x, out int y, out int z)
    {
        int cx, cy, cz;
        ChunkCoords(i >> ChunkShift, out cx, out cy, out cz);
        int l = i & (ChunkVolume - 1);
        x = (cx << ChunkBits) + (l & ChunkMask);
        z = (cz << ChunkBits) + ((l >> ChunkBits) & ChunkMask);
        y = (cy << ChunkBits) + ((l >> (2 * ChunkBits)) & ChunkMask);
    }

    // Сосед чанка по грани f (0..5: -x, +x, -z, +z, -y, +y) или -1
    public int Neighbor(int chunk, int f) { return nb[chunk * 6 + f]; }

    // Номер грани, по которой чанк b соседствует с чанком a, или -1
    public int FaceOf(int a, int b)
    {
        int k = a * 6;
        for (int f = 0; f < 6; f++) if (nb[k + f] == b) return f;
        return -1;
    }

    // Набор соседей на гранях, рёбрах и в углах одинаков для всех чанков.
    static readonly uint[] neighborMasks = BuildNeighborMasks();

    static uint[] BuildNeighborMasks()
    {
        var masks = new uint[ChunkVolume];
        for (int i = 0; i < ChunkVolume; i++)
        {
            int x = i & ChunkMask, z = (i >> ChunkBits) & ChunkMask, y = i >> (2 * ChunkBits);
            for (int dx = x == 0 ? -1 : 0; dx <= (x == ChunkMask ? 1 : 0); dx++)
            for (int dy = y == 0 ? -1 : 0; dy <= (y == ChunkMask ? 1 : 0); dy++)
            for (int dz = z == 0 ? -1 : 0; dz <= (z == ChunkMask ? 1 : 0); dz++)
                if (dx != 0 || dy != 0 || dz != 0)
                    masks[i] |= 1u << (13 + dx + 3*dy + 9*dz);
        }
        return masks;
    }

    void WakeNeighbors(int ch, uint wake, uint redraw, bool geometry=true)
    {
        while (wake != 0)
        {
            int bit = CellOperations.PopFirst(ref wake);
            int n = nb26[ch * 27 + bit];
            if (n < 0) continue;
            if ((redraw & (1u << bit)) != 0)
            {
                plantDirty[n] = true;
                if (geometry) chunkDirty[n] = true;
            }
            chunkSleep[n] = false;
            chunkQuiet[n] = 0;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int i)
    {
        int ch = i >> ChunkShift;
        plantDirty[ch] = lightDirty[ch] = chunkDirty[ch] = true;
        TouchAwake(i);
        uint mask = neighborMasks[i & (ChunkVolume-1)];
        if (deferEvents) pendWake[ch] |= mask;
        else WakeNeighbors(ch, mask, mask);
    }

    // Тело занимает воздух только между StampAll и UnstampAll. Кадр
    // рисует его отдельно. Опоры растений и симуляция видят штамп в тике.
    // Реальные изменения грунта и вытеснение воды по-прежнему идут через MarkDirty.
    internal void WakeBodyCell(int i)
    {
        if (deferEvents) { MarkDirty(i); return; }
        TouchAwake(i);
        int ch=i >> ChunkShift;
        plantDirty[ch]=true;
        uint mask=neighborMasks[i & (ChunkVolume-1)];
        WakeNeighbors(ch,mask,mask,geometry:false);
    }

    // [Правила] Изменилось только состояние: чанк не должен заснуть, но перерисовывать его не нужно
    public void TouchAwake(int i)
    {
        int c = i >> ChunkShift;
        chunkEvent[c] = true;
        chunkSleep[c] = false;
        chunkQuiet[c] = 0;
    }

    // Пометка клетки j, когда её обрабатывает чанк owner. Если идёт тик и j лежит в чужом чанке,
    // пометка запоминается в списке owner и применяется серийно; иначе - обычный MarkDirty
    public void MarkDirtyFrom(int owner, int j,bool plumeOnly=false)
    {
        if (deferEvents && (j >> ChunkShift) != owner)
        {
            int cnt = xCnt[owner];
            int[] l = xList[owner];
            if (l == null) { l = new int[64]; xList[owner] = l; }
            else if (cnt == l.Length) { Array.Resize(ref l, cnt * 2); xList[owner] = l; }
            l[cnt] = plumeOnly ? ~j : j;
            xCnt[owner] = cnt + 1;
            return;
        }
        if(plumeOnly) MarkPlume(j);
        else MarkDirty(j);
    }

    internal void MarkPlume(int i)
    {
        int ch=i>>ChunkShift;
        plumeDirty[ch]=lightDirty[ch]=true;
        TouchAwake(i);
        uint mask=neighborMasks[i & (ChunkVolume-1)];
        if(deferEvents)pendMixWake[ch]|=mask;
        else WakeNeighbors(ch,mask,0);
    }

    // Применить накопленные просьбы к соседям (серийно, после параллельной фазы)
    public void ApplyPendingFlags()
    {
        bool prevDefer = deferEvents;
        deferEvents = false;
        for (int c = 0; c < chunkCount; c++)
        {
            int cnt = xCnt[c];
            if (cnt == 0) continue;
            int[] l = xList[c];
            xCnt[c] = 0;
            for(int t=0;t<cnt;t++)
                if(l[t]<0)MarkPlume(~l[t]);else MarkDirty(l[t]);
        }
        deferEvents = prevDefer;

        for (int c = 0; c < chunkCount; c++)
        {
            uint redraw = pendWake[c];
            uint wake = redraw | pendMixWake[c];
            if (wake == 0) continue;
            pendWake[c] = pendMixWake[c] = 0;
            WakeNeighbors(c, wake, redraw);
        }
    }

    public void MarkAllDirty()
    {
        for (int c = 0; c < chunkDirty.Length; c++) plantDirty[c] = lightDirty[c] = chunkDirty[c] = true;
    }

    public void WakeAll()
    {
        for (int c = 0; c < chunkCount; c++) { chunkSleep[c] = false; chunkQuiet[c] = 0; }
    }

    public void Clear()
    {
        stains?.marks.Clear();
        current.Clear();
        materials.Clear();
        Array.Clear(mixtures, 0, mixtures.Length);
        Array.Clear(g, 0, g.Length);
        mass.Clear();
        newMass.Clear();
        Array.Clear(moved, 0, moved.Length);
        Array.Clear(state, 0, state.Length);        // [Правила]
        Array.Clear(newState, 0, newState.Length);  // [Правила]
        Array.Clear(pendWake, 0, pendWake.Length);
        Array.Clear(pendMixWake, 0, pendMixWake.Length);
        Array.Clear(xCnt, 0, xCnt.Length);
        MarkAllDirty();
        WakeAll();
    }

    public void ClearMoved() { Array.Clear(moved, 0, moved.Length); }

    public void CopyMassToBuffer()
    {
        for (int ch=0;ch<chunkCount;ch++) newMass.CopyChunk(ch,mass);
        Array.Copy(state, newState, state.Length);
    }

    public void SwapMassBuffers()
    {
        var t = mass; mass = newMass; newMass = t;
        var s = state; state = newState; newState = s;
    }

    // ---- Поток жидкости только по затронутым чанкам ----

    void AddFlow(int c)
    {
        if (flowMark[c]) return;
        flowMark[c] = true;
        flowSet[flowSetCount++] = c;
    }

    // Активные чанки и их соседи по граням (масса переносится только между соседними клетками)
    public void BuildFlowSet(bool[] liquid = null)
    {
        flowSetCount = 0;
        Array.Clear(flowMark, 0, flowMark.Length);
        for (int c = 0; c < chunkCount; c++)
        {
            if (!chunkActive[c]) continue;
            AddFlow(c);
            for (int f = 0; f < 6; f++)
            {
                int n = nb[c * 6 + f];
                if (n >= 0) AddFlow(n);
            }
        }
        if (liquid == null) return;
        // Сохраняем исходный порядок слияний, включая спящих соседей с водой.
        // В сухой чанк перенос возможен лишь через грань от активного источника.
        int kept = 0;
        for (int k = 0; k < flowSetCount; k++)
        {
            int ch = flowSet[k];
            bool needed = liquid[ch];
            for (int f = 0; !needed && f < 6; f++)
            {
                int n = nb[ch * 6 + f];
                needed = n >= 0 && chunkActive[n] && liquid[n];
            }
            if (needed) flowSet[kept++] = ch;
            else flowMark[ch] = false;
        }
        flowSetCount = kept;
    }

    // [Правила] mass и state -> newMass и newState для чанков набора
    public void CopyMassForSet()
    {
        for (int k = 0; k < flowSetCount; k++)
        {
            int b = flowSet[k] << ChunkShift;
            newMass.CopyChunk(flowSet[k],mass);
            Array.Copy(state, b, newState, b, ChunkVolume);
        }
    }

    // [Правила] newMass и newState -> mass и state для чанков набора (замена обмена буферов)
    public void CommitMassForSet()
    {
        for (int k = 0; k < flowSetCount; k++)
        {
            int b = flowSet[k] << ChunkShift;
            mass.CopyChunk(flowSet[k],newMass);
            Array.Copy(newState, b, state, b, ChunkVolume);
        }
    }
}
