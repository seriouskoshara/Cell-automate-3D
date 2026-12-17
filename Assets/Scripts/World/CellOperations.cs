public class CellOperations
{
    readonly VoxelWorld w;
    MatKind[] kind = new MatKind[0];
    int n;

    // Диагностика для теста T05: масса, отсечённая порогом minMass
    public float removedMass;
    public int removedCells;

    // Учёт массы воды: создана из ничего / уничтожена
    public float createdMass;
    public float destroyedMass;

    public CellOperations(VoxelWorld world) { w = world; }

    public void SetKinds(MatKind[] k) { kind = k; n = k.Length; }

    public bool IsLiquid(byte m) { return m != 0 && m < n && kind[m] == MatKind.Liquid; }

    // Материал, который хранит массу воды при смене фазы (лёд, пар)
    public bool Carries(byte m)
    {
        return m != 0 && m < n && (kind[m] == MatKind.Solid || kind[m] == MatKind.Gas);
    }

    bool Holds(byte m) { return IsLiquid(m) || Carries(m); }

    public void ResetCounters()
    {
        removedMass = 0f; removedCells = 0;
        createdMass = 0f; destroyedMass = 0f;
    }

    // Создать: материал + явная масса для жидкости
    public void Create(int i, byte m, float liquidMass = 1f)
    {
        w.g[i] = m;
        w.mass[i] = IsLiquid(m) ? liquidMass : 0f;
        w.MarkDirty(i);
    }

    // Удалить: материал и масса (потерянная масса воды учитывается)
    public void Clear(int i)
    {
        if (w.mass[i] > 0f && Holds(w.g[i])) destroyedMass += w.mass[i];
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.MarkDirty(i);
    }

    // Превратить: масса воды сохраняется при переходах жидкость <-> лёд/пар.
    // Если запомненной массы нет, жидкость получает 1 (учитывается в createdMass).
    public void Transform(int i, byte m)
    {
        if (m == 0) { Clear(i); return; }

        byte old = w.g[i];
        float carried = Holds(old) ? w.mass[i] : 0f;

        if (IsLiquid(m))
        {
            if (carried > 0f) w.mass[i] = carried;
            else { w.mass[i] = 1f; createdMass += 1f; }
        }
        else if (Carries(m))
        {
            w.mass[i] = carried;
        }
        else
        {
            if (carried > 0f) destroyedMass += carried;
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
        w.MarkDirty(i); w.MarkDirty(j);
    }

    // Подготовка тика (только активные чанки): у жидкости без массы масса 1,
    // у льда и пара масса сохраняется, у остальных 0
    public void NormalizeMass()
    {
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            if (!w.chunkActive[ch]) continue;
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            for (int i = b; i < e; i++)
            {
                byte m = w.g[i];
                if (IsLiquid(m))
                {
                    if (w.mass[i] <= 0f) { w.mass[i] = 1f; createdMass += 1f; w.MarkDirty(i); }
                }
                else if (!Carries(m))
                {
                    if (w.mass[i] != 0f) { w.mass[i] = 0f; w.MarkDirty(i); }
                }
            }
        }
    }

    // Передать массу в буфере newMass: списать у i, зачислить в j
    public void Transfer(int i, int j, byte m, float f)
    {
        w.newMass[i] -= f;
        w.newMass[j] += f;
        if (w.g[j] == 0) w.g[j] = m;
        w.MarkDirty(i); w.MarkDirty(j);
    }

    // Удалить малый остаток жидкости (с учётом потерянной массы)
    public void RemoveResidue(int i)
    {
        removedMass += w.newMass[i];
        removedCells++;
        w.g[i] = 0;
        w.newMass[i] = 0f;
        w.MarkDirty(i);
    }
}