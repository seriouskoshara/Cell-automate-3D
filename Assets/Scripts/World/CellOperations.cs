using System;
using System.Collections.Generic;

public class CellOperations
{
    internal WeaponResidue weaponResidue;
    WeaponResidue idleResidue;
    // Пустой буфер убираем с пути симуляции и используем снова при следующем выстреле.
    internal void TrackShot(int cell,byte material,UnityEngine.Color32 tint)
    {
        if(weaponResidue==null)
        {
            weaponResidue=idleResidue??new WeaponResidue(w);
            idleResidue=null;
        }
        weaponResidue.Track(cell,material,tint);
    }

    internal void DrainShots(ShotEffects effects,float dt)
    {
        if(weaponResidue==null)return;
        weaponResidue.Drain(effects,dt);
        if(weaponResidue.Count!=0)return;
        idleResidue=weaponResidue;
        weaponResidue=null;
    }

    // Только между тиками, когда ApplyFlow и ApplyPending завершены.
    internal void RecycleChunk(int ch)
    {
        weaponResidue?.Recycle(ch);
        faceAmt[ch] = null;
        faceList[ch] = null;
        pendingMix[ch] = null;
        claimList[ch] = null;
        liquidBeyondFace[ch] = null;
        faceCnt[ch] = claimCnt[ch] = walkCount[ch] = 0;
        liqFace[ch] = 0;
        flowAcc[ch] = 0;
        flowCellsReady[ch] = chunkLiquid[ch] = false;
        flowMaterial[ch] = 0;
        liquidLayers[ch] = 0;
        Array.Clear(flowOut, ch * 6, 6);
        Array.Clear(claim, w.ChunkBase(ch), VoxelWorld.ChunkVolume);
    }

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
    // Индекс младшего бита ненулевого слова (последовательность де Брёйна).
    static readonly byte[] bitIndex = {
        0, 1, 28, 2, 29, 14, 24, 3, 30, 22, 20, 15, 25, 17, 4, 8,
        31, 27, 13, 23, 21, 19, 16, 7, 26, 12, 18, 6, 11, 5, 10, 9
    };

    internal static int PopFirst(ref uint bits)
    {
        uint low = bits & unchecked(0u - bits);
        bits &= bits - 1;
        return bitIndex[unchecked(low * 0x077CB531u) >> 27];
    }

    // В WalkChunk биты обозначают позиции в перестановке, затем FlowChunk
    // перезаписывает свои слова физическими индексами для EndFlow.
    internal readonly uint[] phaseCells;
    internal const int SparseLimit = VoxelWorld.ChunkVolume / 8;
    internal readonly ushort[] walkCandidates;
    internal readonly int[] walkCount; // -1: плотный чанк или снимок устарел
    internal bool useWalkMask = true;
    internal readonly bool[] inertSolid = new bool[256];
    internal readonly bool[] flowCellsReady;
    internal bool useFlowMask = true;
    internal bool fastDiffusion = true;
    internal bool skipDryLayers = true;
    internal readonly ushort[] liquidLayers;
    internal bool normalizedFlow;
    // Состав чанка на шаге потока: 0 — нет, 1..254 — один ID, 255 — несколько.
    internal readonly byte[] flowMaterial;

    // Накопленная масса потока по чанку с последнего события (затухает в NormalizeMass)
    public readonly float[] flowAcc;

    // Просьбы к соседним чанкам внутри тика (применяются в ApplyPending):
    // liqFace - чанк-сосед по грани получил жидкость; flowOut/flowJ - масса потока через грань
    // и последняя клетка приёмника, из которой берутся пометки при срабатывании события
    readonly uint[] liqFace;
    readonly System.Collections.Generic.List<int>[] liquidBeyondFace;
    readonly float[] flowOut;
    readonly int[] flowJ;

    // Изменённые ID и составы публикуются только после обработки всех граней.
    public readonly byte[] claim;
    readonly LiquidMix[][] pendingMix;
    readonly int[][] claimList;
    readonly int[] claimCnt;

    // Буферы граней: масса, перетекающая из клетки на грани чанка в клетку соседнего чанка.
    // Индекс слота: (чанк * 6 + грань) * FS + k. Пишет только чанк-источник
    readonly float[][] faceAmt;
    readonly ushort[][] faceList;
    readonly int[] faceCnt;

    // Счётчики массы по чанкам: запись идёт в чанк-источник (обрабатывающий клетку), чтение суммирует по всем чанкам.
    // Диагностика для теста T05: масса, отсечённая порогом minMass
    readonly float[] cRemovedMass;
    readonly int[] cRemovedCells;
    // Учёт массы воды: создана из ничего / уничтожена
    readonly float[] cCreatedMass;
    readonly float[] cDestroyedMass;

    // Политика слияния состояния по ID материала. По умолчанию среднее по массе
    public readonly StateMerge[] mergeOf = new StateMerge[256];

    // Учёт уничтоженной массы в счётчик чанка (для правил)
    public void AddDestroyed(int chunk, float amount)
    {
        cDestroyedMass[chunk] += amount;
    }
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

    // Пробное выполнение карточки не должно отправлять координаты локальных ячеек в мир.
    internal bool previewOnly;
    public CellOperations(VoxelWorld world)
    {
        w = world;
        int cc = w.chunkCount;
        chunkLiquid = new bool[cc];
        phaseCells = new uint[w.Length >> 5];
        walkCandidates = new ushort[cc * SparseLimit];
        walkCount = new int[cc];
        flowCellsReady = new bool[cc];
        liquidLayers = new ushort[cc];
        flowMaterial = new byte[cc];
        flowAcc = new float[cc];
        liqFace = new uint[cc];
        liquidBeyondFace = new System.Collections.Generic.List<int>[cc];
        flowOut = new float[cc * 6];
        flowJ = new int[cc * 6];
        claim = new byte[w.Length];
        pendingMix = new LiquidMix[cc][];
        claimList = new int[cc][];
        claimCnt = new int[cc];
        faceAmt = new float[cc][];
        faceList = new ushort[cc][];
        faceCnt = new int[cc];
        cRemovedMass = new float[cc];
        cRemovedCells = new int[cc];
        cCreatedMass = new float[cc];
        cDestroyedMass = new float[cc];
        for (int c = 0; c < chunkLiquid.Length; c++) chunkLiquid[c] = true;
    }

    public void SetKinds(MatKind[] k)
    {
        w.materials.SetKinds(k);
        kind = k;
        n = k.Length;
        Array.Clear(liq, 0, liq.Length);
        Array.Clear(car, 0, car.Length);
        for (int m = 1; m < n && m < 256; m++)
        {
            liq[m] = kind[m] == MatKind.Liquid;
            // Включая связанную воду в мокром песке/грязи.
            car[m] = !liq[m] && kind[m] != MatKind.Empty;
        }
        for (int c = 0; c < chunkLiquid.Length; c++) chunkLiquid[c] = true;
    }

    public bool IsLiquid(byte m) { return liq[m]; }

    // Материал, который хранит массу воды при смене фазы (лёд, пар)
    public bool Carries(byte m) { return car[m]; }

    bool Holds(byte m) { return liq[m] || car[m]; }

    // Твёрдый ли материал m (для событий опор)
    bool IsSolidMat(byte m)
    {
        return m != 0 && m < n && kind[m] == MatKind.Solid;
    }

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
            // Сосед участника Y может находиться за ребром чанка-владельца.
            (liquidBeyondFace[owner] ??= new System.Collections.Generic.List<int>()).Add(target);
            return;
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
            var extra = liquidBeyondFace[ci];
            if (extra != null)
            {
                foreach (int target in extra) chunkLiquid[target] = true;
                extra.Clear();
            }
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

    LiquidMix Buffered(int i)
    {
        if (w.newMass[i] <= 0) return default;
        if (claim[i] == 0) return w.IsMixed(i) ? w.Mixture(i) : LiquidMix.Pure(w.g[i], w.newMass[i]);
        var page = pendingMix[i >> VoxelWorld.ChunkShift];
        if (page != null && page[i & (VoxelWorld.ChunkVolume - 1)].Count > 1)
            return page[i & (VoxelWorld.ChunkVolume - 1)];
        return LiquidMix.Pure(claim[i], w.newMass[i]);
    }

    void Buffer(int i, LiquidMix mix)
    {
        int ch = i >> VoxelWorld.ChunkShift;
        if (claim[i] == 0) PushClaim(ch, i);
        // Пустой источник остаётся в списке до прохода RemoveEmpty.
        claim[i] = mix.Count == 0 ? w.g[i] : mix.Dominant;
        w.newMass[i] = mix.Total;
        if (mix.Count > 1 && pendingMix[ch] == null)
            pendingMix[ch] = new LiquidMix[VoxelWorld.ChunkVolume];
        if (pendingMix[ch] != null)
            pendingMix[ch][i & (VoxelWorld.ChunkVolume - 1)] = mix.Count > 1 ? mix : default;
    }

    // Отдаётся исходный состав, а не то, что уже успело прийти в эту клетку.
    // При отказе приёмника (пятый компонент) списания нет.
    bool MoveBuffered(int i, int j, float f, bool lateral)
    {
        byte m = w.g[i];
        float before = w.newMass[j];
        // Заявки соседних чанков приходят после местных переносов.
        // Повторно проверяем место и перепад, не списывая отклонённую порцию.
        if (before + f > 1f + 1e-6f || w.newMass[i] + 1e-6f < f) return false;
        if (lateral && w.newMass[i] - before + 1e-6f < 2f * f) return false;
        if (claim[i] == 0 && !w.IsMixed(i) && !w.IsMixed(j) &&
            (claim[j] != 0 ? claim[j] == m && pendingMix[j >> VoxelWorld.ChunkShift] == null
                           : w.g[j] == 0 || w.g[j] == m))
        {
            w.newMass[i] -= f;
            w.newMass[j] += f;
            if (w.g[j] == 0 && claim[j] == 0)
            {
                claim[j] = m;
                PushClaim(j >> VoxelWorld.ChunkShift, j);
                w.MarkDirty(j);
            }
        }
        else
        {
            var src = Buffered(i);
            var dst = Buffered(j);
            var part = w.Mixture(i).Scaled(f / w.mass[i]);
            LiquidMix moved = default;
            for (int k = 0; k < part.Count; k++)
            {
                byte id = part.Id(k);
                moved.Add(id, src.Remove(id, part.Volume(k)));
            }
            if (moved.Count == 0 || !dst.TryCombine(moved)) return false;
            f = moved.Total;
            Buffer(i, src);
            Buffer(j, dst);
            if (before == 0) w.MarkDirty(j);
        }
        weaponResidue?.Flow(i,j,w.newMass[i]);
        w.current.Record(i, j, f);
        w.newState[j] = StateUtil.Merge(mergeOf[m], w.newState[j], before, w.state[i], f);
        return true;
    }

    public bool TransferLocal(int i, int j, float f)
    {
        if (!MoveBuffered(i, j, f, (i >> (2 * CB)) == (j >> (2 * CB)))) return false;
        int ci = i >> VoxelWorld.ChunkShift;
        chunkLiquid[ci] = true;
        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }
        return true;
    }

    // Грань однозначно задаёт источник. Состав и состояние читаются из снимка
    // при ApplyFlow, списание и приём атомарны даже при встрече пяти потоков.
    // face: 0 -x, 1 +x, 2 -z, 3 +z, 4 -y, 5 +y; k - позиция клетки на грани; j - клетка-приёмник
    public void TransferOut(int i, int ci, int face, int k, int j, float f)
    {
        int fo = ci * 6 + face;
        // Один писатель на чанк. Сухие чанки не резервируют шесть граней.
        int idx = face * FS + k;
        var amounts = faceAmt[ci] ??= new float[6 * FS];
        if (amounts[idx] == 0f)
        {
            var list = faceList[ci] ??= new ushort[6 * FS];
            list[faceCnt[ci]++] = (ushort)idx;
        }
        amounts[idx] += f;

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
    public void ApplyFlow()
    {
        bool prev = w.deferEvents;
        w.deferEvents = false;

        int cc = w.chunkCount;

        for (int a = 0; a < cc; a++)
        {
            int fc = faceCnt[a];
            if (fc == 0) continue;
            var amounts = faceAmt[a];
            for (int t = 0; t < fc; t++)
            {
                int code = faceList[a][t];
                int face = code >> (2 * CB);
                int k = code & (FS - 1);
                float amt = amounts[code];
                amounts[code] = 0f;

                int b = w.Neighbor(a, face);
                int j, src;
                FaceCells(face, k, a, b, out j, out src);

                MoveBuffered(src, j, amt, face < 4);
            }
            faceCnt[a] = 0;
        }

        for (int ch = 0; ch < cc; ch++)
        {
            var page = pendingMix[ch];
            for (int t = 0; t < claimCnt[ch]; t++)
            {
                int i = claimList[ch][t];
                // Включая новые приёмники на границе чанков после TransferOut.
                if (flowCellsReady[ch]) phaseCells[i >> 5] |= 1u << (i & 31);
                int local = i & (VoxelWorld.ChunkVolume - 1);
                if (flowMaterial[ch] == 0) flowMaterial[ch] = claim[i];
                if (flowMaterial[ch] != claim[i]) flowMaterial[ch] = byte.MaxValue;
                if (page != null && page[local].Count > 1)
                {
                    flowMaterial[ch] = byte.MaxValue;
                    w.SetMixture(i, page[local]);
                    page[local] = default;
                }
                else
                {
                    w.ClearMixture(i);
                    w.g[i] = claim[i];
                    w.materials.Add(i, claim[i]);
                }
                claim[i] = 0;
            }
            claimCnt[ch] = 0;
        }

        w.deferEvents = prev;
    }

    // Создать: материал + явная масса для жидкости
    public void Create(int i, byte m, float liquidMass = 1f)
    {
        bool plume=w.plume[w.g[i]] && w.plume[m];
        w.stains?.Forget(i);
        weaponResidue?.Forget(i);
        w.ClearMixture(i);
        w.g[i] = m;
        w.materials.Add(i, m);
        w.mass[i] = liq[m] ? liquidMass : 0f;
        w.state[i] = 0;
        if (liq[m]) chunkLiquid[i >> VoxelWorld.ChunkShift] = true;
        if(plume)w.MarkPlume(i);else w.MarkDirty(i);
    }

    // Удалить: материал и масса (потерянная масса воды учитывается)
    public void Clear(int i)
    {
        Clear(i, i >> VoxelWorld.ChunkShift);
    }

    // То же, когда клетку обрабатывает чанк owner (пометка и счётчик идут в owner)
    public void Clear(int i, int owner)
    {
        bool plume=w.plume[w.g[i]];
        w.stains?.Forget(i);
        weaponResidue?.Forget(i);
        if (!previewOnly && IsSolidMat(w.g[i])) SupportEvents.Lost(i);
        if (w.mass[i] > 0f && Holds(w.g[i])) cDestroyedMass[owner] += w.mass[i];
        w.ClearMixture(i);
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.state[i] = 0;
        w.newState[i] = 0;
        w.MarkDirtyFrom(owner, i,plume);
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
        if(w.g[i]!=m)w.stains?.Forget(i);
        if(w.g[i]!=m)weaponResidue?.Forget(i);
        if (m == 0) { Clear(i, owner); return; }

        int ch = i >> VoxelWorld.ChunkShift;
        byte old = w.g[i];
        float carried = Holds(old) ? w.mass[i] : 0f;
        w.ClearMixture(i);

        if (!previewOnly && IsSolidMat(old) && !IsSolidMat(m)) SupportEvents.Lost(i);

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
        w.state[i] = 0;
        w.g[i] = m;
        w.materials.Add(i, m);
        w.MarkDirtyFrom(owner, i,w.plume[old] && w.plume[m]);
    }

    // Распад по времени жизни не должен превращать заодно все примеси.
    // Для нежидкого результата сначала находим место остатку.
    public bool DecayPart(int i, byte id, byte result)
    {
        var rest = w.Mixture(i);
        float amount = rest.Remove(id, rest.Amount(id));
        if (amount <= 0 || id == result) return false;
        int owner = i >> VoxelWorld.ChunkShift;
        if (result == 0 || liq[result])
        {
            if (result == 0) cDestroyedMass[owner] += amount;
            else if (!rest.Add(result, amount)) return false;
            w.SetMixture(i, rest);
            w.MarkDirty(i);
            return true;
        }
        w.Coords(i, out int x, out int y, out int z);
        for (int d = 0; d < 6; d++)
        {
            int nx = x + EX[d], ny = y + EY[d], nz = z + EZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if (!TryDeposit(j, rest, w.state[i], owner)) continue;
            TransformExact(i, result, owner, amount);
            return true;
        }
        return false;
    }

    // Для карточек масса уже рассчитана явно. Не создавать промежуточную единицу
    // жидкости, которую потом пришлось бы списать обратно при Move/Create.
    public void TransformExact(int i, byte m, int owner, float mass)
    {
        bool plume=w.plume[w.g[i]] && w.plume[m];
        if(w.g[i]!=m)w.stains?.Forget(i);
        if(w.g[i]!=m)weaponResidue?.Forget(i);
        if (m == 0) { Clear(i, owner); return; }
        w.ClearMixture(i);
        if (!previewOnly && IsSolidMat(w.g[i]) && !IsSolidMat(m)) SupportEvents.Lost(i);
        w.g[i] = m;
        w.materials.Add(i, m);
        w.mass[i] = mass;
        w.state[i] = 0;
        if (liq[m]) MarkLiquid(owner, i >> VoxelWorld.ChunkShift);
        w.MarkDirtyFrom(owner, i,plume);
    }

    // Обменять: материал вместе с его массой
    public void Swap(int i, int j)
    {
        w.stains?.Swap(i,j);
        weaponResidue?.Swap(i,j);
        bool mi = w.IsMixed(i), mj = w.IsMixed(j);
        var left = mi ? w.Mixture(i) : default;
        var right = mj ? w.Mixture(j) : default;
        byte t = w.g[i]; w.g[i] = w.g[j]; w.g[j] = t;
        float mm = w.mass[i]; w.mass[i] = w.mass[j]; w.mass[j] = mm;
        if (mi) w.ClearMixture(i);
        if (mj) w.ClearMixture(j);
        if (mi) w.SetMixture(j, left);
        if (mj) w.SetMixture(i, right);
        byte st = w.state[i]; w.state[i] = w.state[j]; w.state[j] = st;
        w.SetMoved(i); w.SetMoved(j);
        int ci = i >> VoxelWorld.ChunkShift;
        int cj = j >> VoxelWorld.ChunkShift;
        if (ci != cj)
        {
            w.materials.Add(i, w.g[i]);
            w.materials.Add(j, w.g[j]);
        }
        if (liq[w.g[i]]) chunkLiquid[ci] = true;
        if (liq[w.g[j]]) MarkLiquid(ci, cj);
        bool plume=w.plume[t] && w.plume[w.g[i]];
        if(plume)w.MarkPlume(i);else w.MarkDirty(i);
        w.MarkDirtyFrom(ci,j,plume);
    }

    // ---- [Э9] Вытеснение жидкости ----
    // Соседи клетки в порядке: бока, вниз, вверх
    static readonly int[] EX = { 1, -1, 0, 0, 0, 0 };
    static readonly int[] EY = { 0, 0, 0, 0, -1, 1 };
    static readonly int[] EZ = { 0, 0, 1, -1, 0, 0 };

    bool EvictTarget(int j, LiquidMix mix, out float cap)
    {
        cap = 0f;
        if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift] || w.PaneAt(j)) return false;
        byte t = w.g[j];
        if (t == 0) { cap = 1f; return true; }
        if (liq[t] && w.Mixture(j).CanCombine(mix))
        {
            cap = 1f - w.mass[j];
            return true;
        }
        return false;
    }

    public bool TryDeposit(int j, LiquidMix mix, byte state, int owner)
    {
        if (mix.Count == 0 || !EvictTarget(j, mix, out float cap) || mix.Total > cap + 1e-6f) return false;
        var combined = w.Mixture(j);
        if (!combined.TryCombine(mix)) return false;
        Deposit(j, combined, mix.Total, state, owner);
        return true;
    }

    void Deposit(int j, LiquidMix combined, float amount, byte state, int owner)
    {
        // Вытеснение песком может заполнить ещё не посещённую позицию без moved.
        if (w.g[j] == 0) System.Threading.Interlocked.Exchange(ref walkCount[j >> VoxelWorld.ChunkShift], -1);
        w.state[j] = StateUtil.Merge(mergeOf[combined.Dominant], w.state[j], w.mass[j], state, amount);
        w.SetMixture(j, combined);
        MarkLiquid(owner, j >> VoxelWorld.ChunkShift);
        w.MarkDirtyFrom(owner, j);
    }

    readonly List<int> pressureQueue = new List<int>();
    readonly HashSet<int> pressureSeen = new HashSet<int>();

    // Бронирование до первой записи: при нехватке места тело ждёт,
    // песок может вернуть остаток в освобождённую им клетку back.
    bool SpreadLiquid(int src, LiquidMix mix, byte state, int back, int owner, HashSet<int> blocked = null)
    {
        float amt = mix.Total;
        if (amt <= 0f) return true;
        w.Coords(src, out int x, out int y, out int z);
        Span<int> targets = stackalloc int[7];
        Span<float> amounts = stackalloc float[7];
        Span<LiquidMix> deposits = stackalloc LiquidMix[7];
        int count = 0;
        float left = amt;
        // Только последовательное вытеснение телами использует общую очередь.
        // У падающего зерна есть собственная свободная клетка back.
        if (back < 0)
        {
            pressureQueue.Clear();
            pressureSeen.Clear();
            pressureQueue.Add(src);
            pressureSeen.Add(src);
        }
        for (int head = 0; left > 0f && head < (back < 0 ? pressureQueue.Count : 1); head++)
        {
            if (head > 0) w.Coords(pressureQueue[head], out x, out y, out z);
            for (int d = 0; d <= 6 && left > 0f; d++)
            {
                int j = back;
                if (d < 6)
                {
                    int nx = x + EX[d], ny = y + EY[d], nz = z + EZ[d];
                    if (!w.In(nx, ny, nz)) continue;
                    j = w.Idx(nx, ny, nz);
                    if (j == back) continue;
                }
                if (j < 0 || j == src || (back < 0 && !pressureSeen.Add(j))) continue;
                if (!EvictTarget(j, mix, out float cap)) continue;
                // Вода внутри будущего следа ещё передаёт давление, но не принимает объём.
                if (back < 0 && w.g[j] != 0 && w.mass[j] > 0f) pressureQueue.Add(j);
                if (blocked != null && blocked.Contains(j)) continue;
                float put = left <= cap + 1e-6f ? left : LiquidSystem.Units(cap) * LiquidSystem.Unit;
                if (put <= 0f) continue;
                var part = mix.Count == 1 ? LiquidMix.Pure(mix.Dominant, put) : mix.Scaled(put / amt);
                var combined = w.Mixture(j);
                if (!combined.TryCombine(part) || combined.Total > 1f + 1e-6f) continue;
                if (count == targets.Length) return false;
                deposits[count] = combined;
                targets[count] = j;
                amounts[count++] = put;
                left -= put;
            }
        }
        if (left > 0f) return false;
        for (int k = 0; k < count; k++)
        {
            Deposit(targets[k], deposits[k], amounts[k], state, owner);
            weaponResidue?.Flow(src,targets[k],k==count-1?0:1);
        }
        return true;
    }

    // Сначала раздать жидкость соседям вне следа тела. Если выхода нет,
    // исходная клетка остаётся нетронутой и замещать её нельзя.
    public bool EvictLiquid(int src, int back, int owner, HashSet<int> blocked = null)
    {
        byte m = w.g[src];
        if (m == 0 || !liq[m]) return m == 0;
        if (!SpreadLiquid(src, w.Mixture(src), w.state[src], back, owner, blocked)) return false;
        w.ClearMixture(src);
        w.state[src] = 0;
        w.g[src] = 0;
        w.mass[src] = 0f;
        w.MarkDirtyFrom(owner, src);
        return true;
    }

    // Сыпучее вещество из клетки i опускается в клетку j с жидкостью: жидкость раздаётся соседям j,
    // а не переезжает в освободившуюся клетку i
    public void SinkInto(int i, int j)
    {
        int ci = i >> VoxelWorld.ChunkShift;
        byte sand = w.g[i];
        float sm = w.mass[i];
        byte lm = w.g[j];
        var mix = w.Mixture(j);
        w.ClearMixture(j);
        byte state = w.state[j];
        w.state[j] = w.state[i];
        w.state[i] = 0;

        w.g[j] = sand;
        w.materials.Add(j, sand);
        w.mass[j] = sm;
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.SetMoved(i);
        w.SetMoved(j);
        w.MarkDirty(i);
        w.MarkDirtyFrom(ci, j);

        if (liq[lm] && !SpreadLiquid(j, mix, state, i, ci))
        {
            // Сохранённый мир может содержать сжатый объём больше клетки.
            w.SetMixture(i, mix);
            w.state[i] = state;
            chunkLiquid[ci] = true;
        }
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

    // Прямой перенос между буферами. До фиксации потока читаем newState.
    public void Transfer(int i, int j, byte m, float f)
    {
        if (i == j || f <= 0 || f > w.newMass[i] || !liq[m] || w.g[i] != m ||
            (w.g[j] != 0 && !liq[w.g[j]])) return;
        if (!TransferPortion(i, j, m, f, Buffered(i), Buffered(j), w.newState)) return;
        weaponResidue?.Flow(i,j,w.newMass[i]);
        w.current.Record(i, j, f);
        int ci = w.ChunkOf(i), cj = w.ChunkOf(j);
        MarkLiquid(ci, cj);
        w.MarkDirtyFrom(ci, j);
        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }
        if (ci == cj) return;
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

    bool TransferPortion(int i, int j, byte m, float f, LiquidMix src, LiquidMix dst, byte[] states)
    {
        float before = dst.Total;
        var part = src.Count == 1 ? LiquidMix.Pure(m, f) : src.Scaled(f / src.Total);
        if (!dst.TryCombine(part)) return false;
        var left = src.Count == 1 ? LiquidMix.Pure(m, src.Total - f) : src.Scaled(1f - f / src.Total);
        states[j] = StateUtil.Merge(mergeOf[m], states[j], before, states[i], f);
        if (left.Count == 0) states[i] = 0;
        w.SetMixture(i, left);
        w.SetMixture(j, dst);
        w.newMass[i] = w.mass[i];
        w.newMass[j] = w.mass[j];
        return true;
    }

    // После CommitMassForSet. Путь уже проверен, принимающая клетка
    // освободила четверть на предыдущем ребре. Пишем оба буфера.
    internal void RelayQuarter(int i, int j)
    {
        float transferred = Math.Min(LiquidSystem.Unit, w.mass[i]);
        byte m = w.g[i];
        if (m != 0 && (w.g[j] == 0 || w.g[j] == m) && !w.IsMixed(i) && !w.IsMixed(j))
        {
            float amount = Math.Min(LiquidSystem.Unit, w.mass[i]);
            float before = w.g[j] == 0 ? 0f : w.mass[j];
            w.state[j] = StateUtil.Merge(mergeOf[m], w.state[j], before, w.state[i], amount);
            w.newMass[i] = w.mass[i] -= amount;
            w.newMass[j] = w.mass[j] = before + amount;
            if (w.mass[i] == 0f) w.g[i] = w.state[i] = 0;
            if (w.g[j] == 0) w.materials.Add(j, m);
            w.g[j] = m;
        }
        else
        {
            var src = w.Mixture(i);
            float f = Math.Min(LiquidSystem.Unit, src.Total);
            if (!TransferPortion(i, j, m, f, src, w.Mixture(j), w.state))
                throw new InvalidOperationException("Несовместимые смеси на пути");
        }
        if(w.g[i]==0)w.stains?.Recede(i,m);
        weaponResidue?.Flow(i,j,w.newMass[i]);
        w.current.Record(i, j, transferred);
        w.newState[i] = w.state[i];
        w.newState[j] = w.state[j];
        chunkLiquid[w.ChunkOf(j)] = true;
        w.MarkDirty(i);
        w.MarkDirty(j);
    }

    // Очистить клетку жидкости, отдавшую всю массу (не считается отсечением).
    // Остаток float-шума учитывается в removedMass
    public void RemoveEmpty(int i)
    {
        w.stains?.Recede(i,w.g[i]);
        weaponResidue?.Forget(i);
        w.ClearMixture(i);
        float v = w.newMass[i];
        if (v > 0f) cRemovedMass[i >> VoxelWorld.ChunkShift] += v;
        w.g[i] = 0;
        w.newMass[i] = 0f;
        w.newState[i] = 0;
        w.MarkDirty(i);
    }

    // После ApplyFlow чистые объёмы пока ещё в newMass.
    public void MergeResidue(int i, int j)
    {
        var combined = Buffered(j);
        if (!combined.TryCombine(Buffered(i))) return;
        w.stains?.Recede(i,w.g[i]);
        weaponResidue?.Flow(i,j,0);
        w.current.Record(i, j, w.newMass[i]);
        w.newState[j] = StateUtil.Merge(mergeOf[w.g[j]], w.newState[j], w.newMass[j], w.newState[i], w.newMass[i]);
        w.SetMixture(j, combined);
        w.newMass[j] = combined.Total;
        w.ClearMixture(i);
        w.newMass[i] = 0f;
        w.newState[i] = 0;
        w.g[i] = 0;
        MarkLiquid(i >> VoxelWorld.ChunkShift, j >> VoxelWorld.ChunkShift);
        w.MarkDirty(i); w.MarkDirty(j);
    }

    public void RemoveResidue(int i)
    {
        weaponResidue?.Forget(i);
        w.ClearMixture(i);
        int ch = i >> VoxelWorld.ChunkShift;
        cRemovedMass[ch] += w.newMass[i];
        cRemovedCells[ch]++;
        w.g[i] = 0;
        w.newMass[i] = 0f;
        w.newState[i] = 0;
        w.MarkDirty(i);
    }
}
