using System;
using System.Runtime.CompilerServices;

public class VoxelWorld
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

    public readonly byte[] g;
    // У жидкости mass — суммарное заполнение, g — преобладающий материал.
    // Дополнительные данные нужны только чанкам, где есть смесь.
    readonly LiquidMix[][] mixtures;
    public float[] mass;
    public float[] newMass;
    public readonly bool[] moved;

    // [Правила] Байт состояния клетки (таймер, заряд или направление по материалу). 0 по умолчанию
    public byte[] state, newState;

    // Признак изменения чанка для рендера (MeshDirty)
    public readonly bool[] chunkDirty;
    // Уровень симуляции: считать ли чанк в этом тике и сколько тиков он «пропустил»
    public readonly bool[] chunkActive;
    // Участок Reduced доступен для связного потока даже между его тиками.
    // Замороженное кольцо и выгруженные колонки сюда не входят.
    public readonly bool[] chunkReduced;
    public readonly byte[] chunkMul;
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

    // Отложенные события. Внутри тика чанк пишет только свои флаги; просьбы к соседям
    // копятся в масках своего чанка и применяются в ApplyPendingFlags (фаза 5 контракта)
    public bool deferEvents;
    readonly uint[] pendFace;
    readonly uint[] pendWake;

    // Пометки клеток в чужих чанках: список принадлежит чанку-источнику (тот, что обрабатывает клетку),
    // применяется серийно в ApplyPendingFlags
    readonly int[][] xList;
    readonly int[] xCnt;

    public VoxelWorld(int sx, int sy, int sz)
    {
        this.sx = sx; this.sy = sy; this.sz = sz;
        ncx = (sx + ChunkMask) >> ChunkBits;
        ncy = (sy + ChunkMask) >> ChunkBits;
        ncz = (sz + ChunkMask) >> ChunkBits;
        chunkCount = ncx * ncy * ncz;
        materials = new ChunkMaterials(chunkCount);
        int len = chunkCount << ChunkShift;
        g = new byte[len];
        mixtures = new LiquidMix[chunkCount][];
        mass = new float[len];
        newMass = new float[len];
        moved = new bool[len];
        state = new byte[len];      // [Правила]
        newState = new byte[len];   // [Правила]

        chunkDirty = new bool[chunkCount];
        chunkActive = new bool[chunkCount];
        chunkReduced = new bool[chunkCount];
        chunkMul = new byte[chunkCount];
        chunkSleep = new bool[chunkCount];
        chunkQuiet = new int[chunkCount];
        chunkEvent = new bool[chunkCount];
        chunkLoaded = new bool[chunkCount];
        flowSet = new int[chunkCount];
        flowMark = new bool[chunkCount];
        pendFace = new uint[chunkCount];
        pendWake = new uint[chunkCount];
        xList = new int[chunkCount][];
        xCnt = new int[chunkCount];
        for (int c = 0; c < chunkCount; c++) { chunkActive[c] = true; chunkMul[c] = 1; chunkLoaded[c] = true; }

        nb = new int[chunkCount * 6];
        nb26 = new int[chunkCount * 27];
        int layer = ncx * ncz;
        for (int c = 0; c < chunkCount; c++)
        {
            int cx, cy, cz;
            ChunkCoords(c, out cx, out cy, out cz);
            nb[c * 6 + 0] = cx > 0 ? c - 1 : -1;
            nb[c * 6 + 1] = cx < ncx - 1 ? c + 1 : -1;
            nb[c * 6 + 2] = cz > 0 ? c - ncx : -1;
            nb[c * 6 + 3] = cz < ncz - 1 ? c + ncx : -1;
            nb[c * 6 + 4] = cy > 0 ? c - layer : -1;
            nb[c * 6 + 5] = cy < ncy - 1 ? c + layer : -1;

            for (int dz = -1; dz <= 1; dz++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int qx = cx + dx, qy = cy + dy, qz = cz + dz;
                        int idx = (dx + 1) + (dy + 1) * 3 + (dz + 1) * 9;
                        if (qx < 0 || qy < 0 || qz < 0 || qx >= ncx || qy >= ncy || qz >= ncz)
                            nb26[c * 27 + idx] = -1;
                        else
                            nb26[c * 27 + idx] = (qy * ncz + qz) * ncx + qx;
                    }
        }
        MarkAllDirty();
    }

    public int Length { get { return g.Length; } }

    internal bool HasMixturePage(int chunk) => mixtures[chunk] != null;

    public bool IsMixed(int i)
    {
        var page = mixtures[i >> ChunkShift];
        return page != null && page[i & (ChunkVolume - 1)].Count > 1;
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

    // Номер чанка в старших битах, локальный индекс (y, z, x по 5 бит) в младших 15
    public int Idx(int x, int y, int z)
    {
        int chunk = (((y >> ChunkBits) * ncz + (z >> ChunkBits)) * ncx) + (x >> ChunkBits);
        return (chunk << ChunkShift)
             | ((y & ChunkMask) << (2 * ChunkBits))
             | ((z & ChunkMask) << ChunkBits)
             | (x & ChunkMask);
    }

    public bool In(int x, int y, int z)
    {
        return x >= 0 && y >= 0 && z >= 0 && x < sx && y < sy && z < sz;
    }

    public int ChunkOf(int i) { return i >> ChunkShift; }

    public int ChunkBase(int chunk) { return chunk << ChunkShift; }

    public void ChunkCoords(int chunk, out int cx, out int cy, out int cz)
    {
        cx = chunk % ncx;
        int t = chunk / ncx;
        cz = t % ncz;
        cy = t / ncz;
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

    void FaceDirty(int c, int f)
    {
        if (deferEvents) { pendFace[c] |= 1u << f; return; }
        int n = nb[c * 6 + f];
        if (n >= 0) chunkDirty[n] = true;
    }

    void WakeNb(int c, int k)
    {
        if (deferEvents) { pendWake[c] |= 1u << k; return; }
        int n = nb26[c * 27 + k];
        if (n >= 0) { chunkDirty[n] = true; chunkSleep[n] = false; chunkQuiet[n] = 0; }
    }

    // Запись в клетку: пометка для рендера, событие и пробуждение чанка;
    // на границе чанка пробуждаются и соседи (включая диагональных).
    // В режиме deferEvents флаги соседей только запоминаются в масках чанка
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkDirty(int i)
    {
        int c = i >> ChunkShift;
        chunkDirty[c] = true;
        chunkEvent[c] = true;
        chunkSleep[c] = false;
        chunkQuiet[c] = 0;

        int l = i & (ChunkVolume - 1);
        int lx = l & ChunkMask;
        int lz = (l >> ChunkBits) & ChunkMask;
        int ly = l >> (2 * ChunkBits);

        int ax = lx == 0 ? 0 : (lx == ChunkMask ? 2 : 1);
        int ay = ly == 0 ? 0 : (ly == ChunkMask ? 2 : 1);
        int az = lz == 0 ? 0 : (lz == ChunkMask ? 2 : 1);
        if (ax == 1 && ay == 1 && az == 1) return;

        if (ax == 0) FaceDirty(c, 0);
        else if (ax == 2) FaceDirty(c, 1);
        if (az == 0) FaceDirty(c, 2);
        else if (az == 2) FaceDirty(c, 3);
        if (ay == 0) FaceDirty(c, 4);
        else if (ay == 2) FaceDirty(c, 5);

        int xa = ax == 1 ? 1 : 2;
        int ya = ay == 1 ? 1 : 2;
        int za = az == 1 ? 1 : 2;
        for (int a = 0; a < xa; a++)
        {
            int ox = a == 0 ? 1 : ax;
            for (int b = 0; b < ya; b++)
            {
                int oy = b == 0 ? 1 : ay;
                for (int d = 0; d < za; d++)
                {
                    int oz = d == 0 ? 1 : az;
                    if (ox == 1 && oy == 1 && oz == 1) continue;
                    WakeNb(c, ox + oy * 3 + oz * 9);
                }
            }
        }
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
    public void MarkDirtyFrom(int owner, int j)
    {
        if (deferEvents && (j >> ChunkShift) != owner)
        {
            int cnt = xCnt[owner];
            int[] l = xList[owner];
            if (l == null) { l = new int[64]; xList[owner] = l; }
            else if (cnt == l.Length) { Array.Resize(ref l, cnt * 2); xList[owner] = l; }
            l[cnt] = j;
            xCnt[owner] = cnt + 1;
            return;
        }
        MarkDirty(j);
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
            for (int t = 0; t < cnt; t++) MarkDirty(l[t]);
        }
        deferEvents = prevDefer;

        for (int c = 0; c < chunkCount; c++)
        {
            uint pf = pendFace[c];
            if (pf != 0)
            {
                pendFace[c] = 0;
                for (int f = 0; f < 6; f++)
                {
                    if ((pf & (1u << f)) == 0) continue;
                    int n = nb[c * 6 + f];
                    if (n >= 0) chunkDirty[n] = true;
                }
            }
            uint pw = pendWake[c];
            if (pw != 0)
            {
                pendWake[c] = 0;
                for (int k = 0; k < 27; k++)
                {
                    if ((pw & (1u << k)) == 0) continue;
                    int n = nb26[c * 27 + k];
                    if (n >= 0) { chunkDirty[n] = true; chunkSleep[n] = false; chunkQuiet[n] = 0; }
                }
            }
        }
    }

    public void MarkAllDirty()
    {
        for (int c = 0; c < chunkDirty.Length; c++) chunkDirty[c] = true;
    }

    public void WakeAll()
    {
        for (int c = 0; c < chunkCount; c++) { chunkSleep[c] = false; chunkQuiet[c] = 0; }
    }

    public void Clear()
    {
        materials.Clear();
        Array.Clear(mixtures, 0, mixtures.Length);
        Array.Clear(g, 0, g.Length);
        Array.Clear(mass, 0, mass.Length);
        Array.Clear(newMass, 0, newMass.Length);
        Array.Clear(moved, 0, moved.Length);
        Array.Clear(state, 0, state.Length);        // [Правила]
        Array.Clear(newState, 0, newState.Length);  // [Правила]
        Array.Clear(pendFace, 0, pendFace.Length);
        Array.Clear(pendWake, 0, pendWake.Length);
        Array.Clear(xCnt, 0, xCnt.Length);
        MarkAllDirty();
        WakeAll();
    }

    public void ClearMoved() { Array.Clear(moved, 0, moved.Length); }

    public void CopyMassToBuffer()
    {
        Array.Copy(mass, newMass, mass.Length);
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
    public void BuildFlowSet()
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
    }

    // [Правила] mass и state -> newMass и newState для чанков набора
    public void CopyMassForSet()
    {
        for (int k = 0; k < flowSetCount; k++)
        {
            int b = flowSet[k] << ChunkShift;
            Array.Copy(mass, b, newMass, b, ChunkVolume);
            Array.Copy(state, b, newState, b, ChunkVolume);
        }
    }

    // [Правила] newMass и newState -> mass и state для чанков набора (замена обмена буферов)
    public void CommitMassForSet()
    {
        for (int k = 0; k < flowSetCount; k++)
        {
            int b = flowSet[k] << ChunkShift;
            Array.Copy(newMass, b, mass, b, ChunkVolume);
            Array.Copy(newState, b, state, b, ChunkVolume);
        }
    }
}
