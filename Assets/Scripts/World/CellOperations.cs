using System;

public class CellOperations
{
    // Масса потока в чанке, при которой чанк получает событие (будится и помечается грязным для рендера)
    const float EventEps = 0.002f;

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

    // Счётчики массы по чанкам: запись идёт в чанк клетки, чтение суммирует по всем чанкам.
    // Диагностика для теста T05: масса, отсечённая порогом minMass
    readonly float[] cRemovedMass;
    readonly int[] cRemovedCells;
    // Учёт массы воды: создана из ничего / уничтожена
    readonly float[] cCreatedMass;
    readonly float[] cDestroyedMass;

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
        chunkLiquid = new bool[w.chunkCount];
        flowAcc = new float[w.chunkCount];
        cRemovedMass = new float[w.chunkCount];
        cRemovedCells = new int[w.chunkCount];
        cCreatedMass = new float[w.chunkCount];
        cDestroyedMass = new float[w.chunkCount];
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
        if (w.mass[i] > 0f && Holds(w.g[i])) cDestroyedMass[i >> VoxelWorld.ChunkShift] += w.mass[i];
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.MarkDirty(i);
    }

    // Превратить: масса воды сохраняется при переходах жидкость <-> лёд/пар.
    // Если запомненной массы нет, жидкость получает 1 (учитывается в createdMass).
    public void Transform(int i, byte m)
    {
        if (m == 0) { Clear(i); return; }

        int ch = i >> VoxelWorld.ChunkShift;
        byte old = w.g[i];
        float carried = Holds(old) ? w.mass[i] : 0f;

        if (liq[m])
        {
            if (carried > 0f) w.mass[i] = carried;
            else { w.mass[i] = 1f; cCreatedMass[ch] += 1f; }
            chunkLiquid[ch] = true;
        }
        else if (car[m])
        {
            w.mass[i] = carried;
        }
        else
        {
            if (carried > 0f) cDestroyedMass[ch] += carried;
            w.mass[i] = 0f;
        }
        w.g[i] = m;
        w.MarkDirty(i);
    }

    // Обменять: материал вместе с его массой
    public void Swap(int i, int j)
    {
        byte t = w.g[i]; w.g[i] = w.g[j]; w.g[j] = t;
        float mm = w.mass[i]; w.mass[i] = w.mass[j]; w.mass[j] = mm;
        w.moved[i] = true; w.moved[j] = true;
        if (liq[w.g[i]]) chunkLiquid[i >> VoxelWorld.ChunkShift] = true;
        if (liq[w.g[j]]) chunkLiquid[j >> VoxelWorld.ChunkShift] = true;
        w.MarkDirty(i); w.MarkDirty(j);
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

    // Передать массу в буфере newMass: списать у i, зачислить в j.
    // Событие (пробуждение и грязный рендер) только когда в чанке накопился заметный поток;
    // появление жидкости в пустой клетке помечается сразу
    public void Transfer(int i, int j, byte m, float f)
    {
        w.newMass[i] -= f;
        w.newMass[j] += f;
        chunkLiquid[j >> VoxelWorld.ChunkShift] = true;

        if (w.g[j] == 0)
        {
            w.g[j] = m;
            w.MarkDirty(j);
        }

        int ci = i >> VoxelWorld.ChunkShift;
        flowAcc[ci] += f;
        if (flowAcc[ci] >= EventEps)
        {
            flowAcc[ci] = 0f;
            w.MarkDirty(i);
        }

        int cj = j >> VoxelWorld.ChunkShift;
        if (cj != ci)
        {
            flowAcc[cj] += f;
            if (flowAcc[cj] >= EventEps)
            {
                flowAcc[cj] = 0f;
                w.MarkDirty(j);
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
        chunkLiquid[j >> VoxelWorld.ChunkShift] = true;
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