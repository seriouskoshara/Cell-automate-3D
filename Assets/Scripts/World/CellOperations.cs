using System;

public class CellOperations
{
    // Масса потока в чанке, при которой чанк получает событие (будится и помечается грязным для рендера)
    const float EventEps = 0.002f;

    // Грань чанка: C x C клеток
    const int CB = VoxelWorld.ChunkBits;
    const int FS = 1 << (2 * CB);

    readonly VoxelWorld w;
    MatKind[] kind = new MatKind[0];
    int n;

    // Таблицы по ID материала (размер 256, ID хранится в byte)
    readonly bool[] liq = new bool[256];
    readonly bool[] car = new bool[256];

    // Чанк содержит жидкость (пересчитывается в NormalizeMass, дополняется при создании и переносе)
    public readonly bool[] chunkLiquid;

    // Накопленная масса потока по чанку с последнего события (затухает в NormalizeMass)
    public readonly float[] flowAcc;

    // Просьбы к соседним чанкам внутри тика (применяются в ApplyPending):
    // liqFace - чанк-сосед по грани получил жидкость; flowOut/flowJ - масса потока через грань
    // и последняя клетка приёмника, из которой берутся пометки при срабатывании события
    readonly uint[] liqFace;
    readonly float[] flowOut;
    readonly int[] flowJ;

    // Заявки на материал для пустых клеток своего чанка (применяются в ApplyFlow)
    public readonly byte[] claim;
    readonly int[][] claimList;
    readonly int[] claimCnt;

    // Буферы граней: масса, перетекающая из клетки на грани чанка в клетку соседнего чанка.
    // Индекс слота: (чанк * 6 + грань) * FS + k. Пишет только чанк-источник
    readonly float[] faceAmt;
    readonly byte[] faceMat;
    readonly int[] faceList;
    readonly int[] faceCnt;

    // Счётчики массы по чанкам: запись идёт в чанк-источник (обрабатывающий клетку), чтение суммирует по всем чанкам.
    // Диагностика для теста T05: масса, отсечённая порогом minMass
    readonly float[] cRemovedMass;
    readonly int[] cRemovedCells;
    // Учёт массы воды: создана из ничего / уничтожена
    readonly float[] cCreatedMass;
    readonly float[] cDestroyedMass;

    // [Э9] Запас сверх нормы, который клетка воды принимает при вытеснении жидкости твёрдым телом или песком
    public float evictOverfill = 0.25f;

    public float removedMass
    {
        get { return SumF(cRemovedMass); }
        set { SetF(cRemovedMass, value); }
    }

    public int removedCells
    {
        get { int s = 0; for (int k = 0; k < cRemovedCells.Length; k++) s += cRemovedCells[k]; return s; }
        set { Array.Clear(cRemovedCells, 0, cRemovedCells.Length); if (cRemovedCells.Length > 0) cRemovedCells[0] = value; }
    }

    public float createdMass
    {
        get { return SumF(cCreatedMass); }
        set { SetF(cCreatedMass, value); }
    }

    public float destroyedMass
    {
        get { return SumF(cDestroyedMass); }
        set { SetF(cDestroyedMass, value); }
    }

    static float SumF(float[] a)
    {
        double s = 0.0;
        for (int k = 0; k < a.Length; k++) s += a[k];
        return (float)s;
    }

    static void SetF(float[] a, float value)
    {
        Array.Clear(a, 0, a.Length);
        if (a.Length > 0) a[0] = value;
    }

    public CellOperations(VoxelWorld world)
    {
        w = world;
        int cc = w.chunkCount;
        chunkLiquid = new bool[cc];
        flowAcc = new float[cc];
        liqFace = new uint[cc];
        flowOut = new float[cc * 6];
        flowJ = new int[cc * 6];
        claim = new byte[w.Length];
        claimList = new int[cc][];
        claimCnt = new int[cc];
        faceAmt = new float[cc * 6 * FS];
        faceMat = new byte[cc * 6 * FS];
        faceList = new int[cc * 6 * FS];
        faceCnt = new int[cc];
        cRemovedMass = new float[cc];
        cRemovedCells = new int[cc];
        cCreatedMass = new float[cc];
        cDestroyedMass = new float[cc];
        for (int c = 0; c < chunkLiquid.Length; c++) chunkLiquid[c] = true;
    }

    public void SetKinds(MatKind[] k)
    {
        kind = k;
        n = k.Length;
        Array.Clear(liq, 0, liq.Length);
        Array.Clear(car, 0, car.Length);
        for (int m = 1; m < n && m < 256; m++)
        {
            liq[m] = kind[m] == MatKind.Liquid;
            car[m] = kind[m] == MatKind.Solid || kind[m] == MatKind.Gas;
        }
        for (int c = 0; c < chunkLiquid.Length; c++) chunkLiquid[c] = true;
    }

    public bool IsLiquid(byte m) { return liq[m]; }

    // Материал, который хранит массу воды при смене фазы (лёд, пар)
    public bool Carries(byte m) { return car[m]; }

    bool Holds(byte m) { return liq[m] || car[m]; }

    public void ResetCounters()
    {
        Array.Clear(cRemovedMass, 0, cRemovedMass.Length);
        Array.Clear(cRemovedCells, 0, cRemovedCells.Length);
        Array.Clear(cCreatedMass, 0, cCreatedMass.Length);
        Array.Clear(cDestroyedMass, 0, cDestroyedMass.Length);
    }

    // Пометить, что в чанке target есть жидкость. Если target - чужой чанк (owner обрабатывает клетку)
    // и идёт тик, просьба запоминается в маске owner
    void MarkLiquid(int owner, int target)
    {
        if (owner == target) { chunkLiquid[target] = true; return; }
        if (w.deferEvents)
        {
            int f = w.FaceOf(owner, target);
            if (f >= 0) { liqFace[owner] |= 1u << f; return; }
        }
        chunkLiquid[target] = true;
    }

    // Применить накопленные просьбы к соседям (серийно, после параллельной фазы)
    public void ApplyPending()
    {
        bool prev = w.deferEvents;
        w.deferEvents = false;

        w.ApplyPendingFlags();

        int cc = w.chunkCount;
        for (int ci = 0; ci < cc; ci++)
        {
            uint lf = liqFace[ci];
            if (lf != 0)
            {
                liqFace[ci] = 0;
                for (int f = 0; f < 6; f++)
                {
                    if ((lf & (1u << f)) == 0) continue;
                    int nn = w.Neighbor(ci, f);
                    if (nn >= 0) chunkLiquid[nn] = true;
                }
            }
            int b = ci * 6;
            for (int f = 0; f < 6; f++)
            {
                float a = flowOut[b + f];
                if (a == 0f) continue;
                flowOut[b + f] = 0f;
                int nn = w.Neighbor(ci, f);
                if (nn < 0) continue;
                flowAcc[nn] += a;
                if (flowAcc[nn] >= EventEps)
                {
                    flowAcc[nn] = 0f;
                    w.MarkDirty(flowJ[b + f]);
                }
            }
        }

        w.deferEvents = prev;
    }

    // ---- Поток жидкости: перенос внутри чанка и через грань ----

    void PushClaim(int ch, int j)
    {
        int[] l = claimList[ch];
        int cnt = claimCnt[ch];
        if (l == null) { l = new int[256]; claimList[ch] = l; }
        else if (cnt == l.Length) { Array.Resize(ref l, cnt * 2); claimList[ch] = l; }
        l[cnt] = j;
        claimCnt[ch] = cnt + 1;
    }

    // Перенос внутри одного чанка (i и j в одном чанке). Материал пустой клетки-приёмника
    // записывается как заявка и попадает в g в ApplyFlow
    public void TransferLocal(int i, int j, byte m, float f)
    {
        w.newMass[i] -= f;
        w.newMass[j] += f;

        int ci = i >> VoxelWorld.ChunkShift;
        chunkLiquid[ci] = true;

        if (w.g[j] == 0 && claim[j] == 0)
        {
            claim[j] = m;
            PushClaim(ci, j);
            w.MarkDirty(j);
        }

        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }
    }

    // Перенос через грань: масса списывается у i и кладётся в буфер грани чанка-источника ci.
    // face: 0 -x, 1 +x, 2 -z, 3 +z, 4 -y, 5 +y; k - позиция клетки на грани; j - клетка-приёмник
    public void TransferOut(int i, int ci, int face, int k, int j, byte m, float f)
    {
        w.newMass[i] -= f;

        int fo = ci * 6 + face;
        int idx = fo * FS + k;
        if (faceAmt[idx] == 0f)
        {
            faceList[ci * 6 * FS + faceCnt[ci]] = face * FS + k;
            faceCnt[ci]++;
        }
        faceAmt[idx] += f;
        faceMat[idx] = m;

        MarkLiquid(ci, j >> VoxelWorld.ChunkShift);

        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }

        flowOut[fo] += f;
        flowJ[fo] = j;
    }

    // Клетки приёмника (j, в чанке b) и источника (src, в чанке a) для позиции k на грани face чанка a
    static void FaceCells(int face, int k, int a, int b, out int j, out int src)
    {
        const int M = VoxelWorld.ChunkMask;
        const int L = VoxelWorld.ChunkSize - 1;
        const int Y2 = 2 * CB;
        int u = k >> CB, v = k & M;
        int jl, sl;
        switch (face)
        {
            case 0: jl = (u << Y2) | (v << CB) | L; sl = (u << Y2) | (v << CB); break;
            case 1: jl = (u << Y2) | (v << CB); sl = (u << Y2) | (v << CB) | L; break;
            case 2: jl = (u << Y2) | (L << CB) | v; sl = (u << Y2) | v; break;
            case 3: jl = (u << Y2) | v; sl = (u << Y2) | (L << CB) | v; break;
            case 4: jl = (L << Y2) | (u << CB) | v; sl = (u << CB) | v; break;
            default: jl = (u << CB) | v; sl = (L << Y2) | (u << CB) | v; break;
        }
        j = (b << VoxelWorld.ChunkShift) | jl;
        src = (a << VoxelWorld.ChunkShift) | sl;
    }

    // Применить заявки и буферы граней (серийно, фиксированный порядок: по номеру чанка и грани).
    // Если пустую клетку заняло другое вещество, масса возвращается в клетку-источник
    public void ApplyFlow()
    {
        bool prev = w.deferEvents;
        w.deferEvents = false;

        int cc = w.chunkCount;
        var g = w.g;
        var newMass = w.newMass;

        for (int ch = 0; ch < cc; ch++)
        {
            int cnt = claimCnt[ch];
            if (cnt == 0) continue;
            int[] l = claimList[ch];
            for (int t = 0; t < cnt; t++)
            {
                int j = l[t];
                g[j] = claim[j];
                claim[j] = 0;
            }
            claimCnt[ch] = 0;
        }

        for (int a = 0; a < cc; a++)
        {
            int fc = faceCnt[a];
            if (fc == 0) continue;
            int lb = a * 6 * FS;
            for (int t = 0; t < fc; t++)
            {
                int code = faceList[lb + t];
                int face = code >> (2 * CB);
                int k = code & (FS - 1);
                int idx = (a * 6 + face) * FS + k;
                float amt = faceAmt[idx];
                byte m = faceMat[idx];
                faceAmt[idx] = 0f;

                int b = w.Neighbor(a, face);
                int j, src;
                FaceCells(face, k, a, b, out j, out src);

                byte tg = g[j];
                if (tg == m)
                {
                    newMass[j] += amt;
                }
                else if (tg == 0)
                {
                    g[j] = m;
                    newMass[j] += amt;
                    w.MarkDirty(j);
                }
                else
                {
                    newMass[src] += amt;
                }
            }
            faceCnt[a] = 0;
        }

        w.deferEvents = prev;
    }

    // Создать: материал + явная масса для жидкости
    public void Create(int i, byte m, float liquidMass = 1f)
    {
        w.g[i] = m;
        w.mass[i] = liq[m] ? liquidMass : 0f;
        if (liq[m]) chunkLiquid[i >> VoxelWorld.ChunkShift] = true;
        w.MarkDirty(i);
    }

    // Удалить: материал и масса (потерянная масса воды учитывается)
    public void Clear(int i)
    {
        Clear(i, i >> VoxelWorld.ChunkShift);
    }

    // То же, когда клетку обрабатывает чанк owner (пометка и счётчик идут в owner)
    public void Clear(int i, int owner)
    {
        if (w.mass[i] > 0f && Holds(w.g[i])) cDestroyedMass[owner] += w.mass[i];
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.MarkDirtyFrom(owner, i);
    }

    // Превратить: масса воды сохраняется при переходах жидкость <-> лёд/пар.
    // Если запомненной массы нет, жидкость получает 1 (учитывается в createdMass).
    public void Transform(int i, byte m)
    {
        Transform(i, m, i >> VoxelWorld.ChunkShift);
    }

    // То же, когда клетку обрабатывает чанк owner (клетка i может лежать в соседнем чанке)
    public void Transform(int i, byte m, int owner)
    {
        if (m == 0) { Clear(i, owner); return; }

        int ch = i >> VoxelWorld.ChunkShift;
        byte old = w.g[i];
        float carried = Holds(old) ? w.mass[i] : 0f;

        if (liq[m])
        {
            if (carried > 0f) w.mass[i] = carried;
            else { w.mass[i] = 1f; cCreatedMass[owner] += 1f; }
            MarkLiquid(owner, ch);
        }
        else if (car[m])
        {
            w.mass[i] = carried;
        }
        else
        {
            if (carried > 0f) cDestroyedMass[owner] += carried;
            w.mass[i] = 0f;
        }
        w.g[i] = m;
        w.MarkDirtyFrom(owner, i);
    }

    // Обменять: материал вместе с его массой
    public void Swap(int i, int j)
    {
        byte t = w.g[i]; w.g[i] = w.g[j]; w.g[j] = t;
        float mm = w.mass[i]; w.mass[i] = w.mass[j]; w.mass[j] = mm;
        w.moved[i] = true; w.moved[j] = true;
        int ci = i >> VoxelWorld.ChunkShift;
        int cj = j >> VoxelWorld.ChunkShift;
        if (liq[w.g[i]]) chunkLiquid[ci] = true;
        if (liq[w.g[j]]) MarkLiquid(ci, cj);
        w.MarkDirty(i); w.MarkDirtyFrom(ci, j);
    }

    // ---- [Э9] Вытеснение жидкости ----
    // Соседи клетки в порядке: бока, вниз, вверх
    static readonly int[] EX = { 1, -1, 0, 0, 0, 0 };
    static readonly int[] EY = { 0, 0, 0, 0, -1, 1 };
    static readonly int[] EZ = { 0, 0, 1, -1, 0, 0 };

    // Может ли клетка j принять жидкость m и сколько
    bool EvictTarget(int j, byte m, out float cap)
    {
        cap = 0f;
        if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) return false;
        byte t = w.g[j];
        if (t == 0) { cap = 1f; return true; }
        if (t == m) { cap = 1f + evictOverfill - w.mass[j]; return true; }
        return false;
    }

    void Deposit(int j, byte m, float a, int owner)
    {
        if (w.g[j] == 0) { w.g[j] = m; w.mass[j] = a; }
        else w.mass[j] += a;
        MarkLiquid(owner, j >> VoxelWorld.ChunkShift);
        w.MarkDirtyFrom(owner, j);
    }

    // Раздать массу amt жидкости m от клетки src её соседям (клетку src не трогает).
    // Сначала по запасу (бока, вниз, вверх), остаток делится поровну между подходящими соседями и запасной клеткой back.
    // Масса сохраняется; если принять некуда, она записывается как уничтоженная
    void SpreadLiquid(int src, byte m, float amt, int back, int owner)
    {
        if (amt <= 1e-6f) return;
        int x, y, z;
        w.Coords(src, out x, out y, out z);
        float left = amt;
        float cap;

        for (int d = 0; d < 6; d++)
        {
            int nx = x + EX[d], ny = y + EY[d], nz = z + EZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if (j == src) continue;
            if (!EvictTarget(j, m, out cap) || cap <= 1e-4f) continue;
            float put = cap < left ? cap : left;
            Deposit(j, m, put, owner);
            left -= put;
            if (left <= 1e-6f) return;
        }

        int cnt = 0;
        for (int d = 0; d < 6; d++)
        {
            int nx = x + EX[d], ny = y + EY[d], nz = z + EZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if (j == src) continue;
            if (EvictTarget(j, m, out cap)) cnt++;
        }
        bool useBack = back >= 0 && back != src && EvictTarget(back, m, out cap);
        if (useBack) cnt++;

        if (cnt == 0)
        {
            cDestroyedMass[owner] += left;
            return;
        }

        float each = left / cnt;
        for (int d = 0; d < 6; d++)
        {
            int nx = x + EX[d], ny = y + EY[d], nz = z + EZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if (j == src) continue;
            if (EvictTarget(j, m, out cap)) Deposit(j, m, each, owner);
        }
        if (useBack) Deposit(back, m, each, owner);
    }

    // Освободить клетку src от жидкости (в клетку придёт твёрдое): масса уходит соседям.
    // back - запасная клетка (или -1), owner - чанк, который обрабатывает клетку
    public void EvictLiquid(int src, int back, int owner)
    {
        byte m = w.g[src];
        if (m == 0 || !liq[m]) return;
        float amt = w.mass[src];
        w.g[src] = 0;
        w.mass[src] = 0f;
        w.MarkDirtyFrom(owner, src);
        SpreadLiquid(src, m, amt, back, owner);
    }

    // Сыпучее вещество из клетки i опускается в клетку j с жидкостью: жидкость раздаётся соседям j,
    // а не переезжает в освободившуюся клетку i
    public void SinkInto(int i, int j)
    {
        int ci = i >> VoxelWorld.ChunkShift;
        byte sand = w.g[i];
        float sm = w.mass[i];
        byte lm = w.g[j];
        float amt = w.mass[j];

        w.g[j] = sand;
        w.mass[j] = sm;
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.moved[i] = true;
        w.moved[j] = true;
        w.MarkDirty(i);
        w.MarkDirtyFrom(ci, j);

        if (liq[lm]) SpreadLiquid(j, lm, amt, i, ci);
    }

    // Подготовка тика (только активные чанки): у жидкости без массы масса 1,
    // у льда и пара масса сохраняется, у остальных 0. Заодно пересчитывает chunkLiquid
    // и гасит накопитель потока
    public void NormalizeMass()
    {
        var g = w.g;
        var mass = w.mass;
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            if (!w.chunkActive[ch]) continue;
            flowAcc[ch] *= 0.5f;
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            bool any = false;
            for (int i = b; i < e; i++)
            {
                byte m = g[i];
                if (m == 0)
                {
                    if (mass[i] != 0f) { mass[i] = 0f; w.MarkDirty(i); }
                    continue;
                }
                if (liq[m])
                {
                    any = true;
                    if (mass[i] <= 0f) { mass[i] = 1f; cCreatedMass[ch] += 1f; w.MarkDirty(i); }
                }
                else if (!car[m])
                {
                    if (mass[i] != 0f) { mass[i] = 0f; w.MarkDirty(i); }
                }
            }
            chunkLiquid[ch] = any;
        }
    }

    // Вклад в учёт «создано из ничего» записывается в счётчик указанного чанка
    public void AddCreated(int chunk, float amount)
    {
        cCreatedMass[chunk] += amount;
    }

    // То же, что NormalizeMass(), но через NormalizeMassPhase: по чанкам, вклад пишется в счётчик своего чанка
    public void NormalizeMassChunks()
    {
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            int created = NormalizeMassPhase.RunChunk(w, this, ch);
            if (created > 0) AddCreated(ch, created);
        }
    }

    // Передать массу в буфере newMass: списать у i, зачислить в j (прямая запись, вне Flow)
    public void Transfer(int i, int j, byte m, float f)
    {
        w.newMass[i] -= f;
        w.newMass[j] += f;

        int ci = i >> VoxelWorld.ChunkShift;
        int cj = j >> VoxelWorld.ChunkShift;
        MarkLiquid(ci, cj);

        if (w.g[j] == 0)
        {
            w.g[j] = m;
            w.MarkDirty(j);
        }

        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }

        if (cj != ci)
        {
            int face = w.deferEvents ? w.FaceOf(ci, cj) : -1;
            if (face >= 0)
            {
                flowOut[ci * 6 + face] += f;
                flowJ[ci * 6 + face] = j;
            }
            else
            {
                flowAcc[cj] += f;
                if (flowAcc[cj] >= EventEps)
                {
                    flowAcc[cj] = 0f;
                    w.MarkDirty(j);
                }
            }
        }
    }

    // Очистить клетку жидкости, отдавшую всю массу (не считается отсечением).
    // Остаток float-шума учитывается в removedMass
    public void RemoveEmpty(int i)
    {
        float v = w.newMass[i];
        if (v > 0f) cRemovedMass[i >> VoxelWorld.ChunkShift] += v;
        w.g[i] = 0;
        w.newMass[i] = 0f;
        w.MarkDirty(i);
    }

    // Слить малый остаток жидкости i в соседнюю клетку j той же жидкости (масса сохраняется)
    public void MergeResidue(int i, int j)
    {
        w.newMass[j] += w.newMass[i];
        w.newMass[i] = 0f;
        w.g[i] = 0;
        MarkLiquid(i >> VoxelWorld.ChunkShift, j >> VoxelWorld.ChunkShift);
        w.MarkDirty(i); w.MarkDirty(j);
    }

    // Удалить малый остаток жидкости (с учётом потерянной массы)
    public void RemoveResidue(int i)
    {
        int ch = i >> VoxelWorld.ChunkShift;
        cRemovedMass[ch] += w.newMass[i];
        cRemovedCells[ch]++;
        w.g[i] = 0;
        w.newMass[i] = 0f;
        w.MarkDirty(i);
    }
}