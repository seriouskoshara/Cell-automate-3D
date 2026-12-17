using System;

public static class NormalizeMassPhase
{
    // Возвращает число жидких клеток, которым была восстановлена единица массы.
    // Суммарный счётчик публикует вызывающий код после прохода.
    public static int RunChunk(VoxelWorld world, CellOperations ops, int chunk)
    {
        if (!world.chunkActive[chunk]) return 0;

        var g = world.g;
        var mass = world.mass;
        int start = world.ChunkBase(chunk);
        int end = start + VoxelWorld.ChunkVolume;
        int created = 0;
        bool hasLiquid = false;

        ops.flowAcc[chunk] *= 0.5f;

        for (int i = start; i < end; i++)
        {
            byte material = g[i];

            if (ops.IsLiquid(material))
            {
                hasLiquid = true;
                if (mass[i] <= 0f)
                {
                    mass[i] = 1f;
                    created++;
                    world.MarkDirty(i);
                }
            }
            else if (!ops.Carries(material) && mass[i] != 0f)
            {
                mass[i] = 0f;
                world.MarkDirty(i);
            }
        }

        ops.chunkLiquid[chunk] = hasLiquid;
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