using System;

public static class NormalizeMassPhase
{
    // Возвращает число жидких клеток, которым была восстановлена единица массы.
    // Суммарный счётчик публикует вызывающий код после прохода.
    public static int RunChunk(VoxelWorld world, CellOperations ops, int chunk)
    {
        if (!world.chunkActive[chunk]) return 0;

        var g = world.g;
        var mass = world.mass.Page(chunk);
        var state = world.state;
        var newState = world.newState;
        int start = world.ChunkBase(chunk);
        int end = start + VoxelWorld.ChunkVolume;
        int created = 0;
        int layers = 0;
        int count = ops.useWalkMask ? 0 : -1;
        int offset = chunk * CellOperations.SparseLimit;
        var inert = ops.inertSolid;
        bool hasPage = world.HasMixturePage(chunk);
        var materials = world.materials;
        materials.Reset(chunk);
        byte previous = 0;

        ops.flowAcc[chunk] *= 0.5f;

        for (int i = start; i < end; i++)
        {
            byte m = g[i];

            if (m == 0)
            {
                // Только воздух не имеет состояния: у порошка или эффекта масса тоже нулевая.
                if (state[i] != 0 || newState[i] != 0) state[i] = newState[i] = 0;
                if (mass != null && mass[i-start] != 0f) { mass[i-start] = 0f; world.MarkDirty(i); }
                continue;
            }

            if (m != previous)
            {
                materials.Collect(chunk, m);
                previous = m;
            }
            bool mixed = hasPage && world.IsMixed(i);
            if (mixed) materials.CollectMix(chunk, world.Mixture(i));
            // Инертный блок остаётся в сетке для соседей. Его собственный
            // ход пуст, если нет примесей, реакций и распада.
            if (count >= 0 && (!inert[m] || mixed))
            {
                if (count == CellOperations.SparseLimit) count = -1;
                else ops.walkCandidates[offset + count++] = (ushort)(i - start);
            }
            if (ops.IsLiquid(m))
            {
                layers |= 1 << ((i-start) >> (2*VoxelWorld.ChunkBits));
                if (mass == null || mass[i-start] <= 0f)
                {
                    world.mass[i] = 1f;
                    mass = world.mass.Page(chunk);
                    created++;
                    world.MarkDirty(i);
                }
            }
            else if (!ops.Carries(m))
            {
                if (mass != null && mass[i-start] != 0f) { mass[i-start] = 0f; world.MarkDirty(i); }
            }
        }

        ops.chunkLiquid[chunk] = layers != 0;
        ops.liquidLayers[chunk] = (ushort)layers;
        ops.walkCount[chunk] = count;
        return created;
    }

    // Однопоточный эталон нового прохода: один результат на чанк.
    public static void RunSerial(VoxelWorld world, CellOperations ops, int[] createdByChunk)
    {
        if (createdByChunk == null || createdByChunk.Length != world.chunkCount)
            throw new ArgumentException("Нужен один элемент на чанк.", nameof(createdByChunk));

        for (int chunk = 0; chunk < world.chunkCount; chunk++)
            createdByChunk[chunk] = RunChunk(world, ops, chunk);
    }
}
