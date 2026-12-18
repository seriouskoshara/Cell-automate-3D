using System;
using UnityEngine;

public sealed class NormalizeMassPhaseCheck : MonoBehaviour
{
    const byte Air = 0;
    const byte Water = 1;
    const byte Ice = 2;
    const byte Sand = 3;
    const byte Steam = 4;

    [ContextMenu("Проверить N1: NormalizeMass")]
    public void RunCheck()
    {
        try
        {
            CellOperations oldOps;
            CellOperations newOps;
            var oldWorld = BuildWorld(out oldOps);
            var newWorld = BuildWorld(out newOps);
            var created = new int[newWorld.chunkCount];

            float createdBefore = oldOps.createdMass;

            oldOps.NormalizeMass();
            NormalizeMassPhase.RunSerial(newWorld, newOps, created);

            int createdTotal = 0;
            for (int ch = 0; ch < created.Length; ch++)
                createdTotal += created[ch];

            Require(createdTotal == 2, "Ожидалось восстановление массы ровно в двух клетках.");
            Require(
                oldOps.createdMass - createdBefore == createdTotal,
                "Вклад в createdMass отличается от старого прохода.");
            Require(newOps.createdMass == createdBefore, "Новый проход напрямую изменил общий счётчик.");
            Require(SameFloat(oldOps.destroyedMass, newOps.destroyedMass), "Изменился destroyedMass.");
            Require(SameFloat(oldOps.removedMass, newOps.removedMass), "Изменился removedMass.");
            Require(oldOps.removedCells == newOps.removedCells, "Изменился removedCells.");

            Compare(oldWorld, oldOps, newWorld, newOps, "до применения событий");

            int diagonal = newWorld.ChunkOf(newWorld.Idx(32, 32, 32));
            Require(newWorld.chunkSleep[diagonal], "Диагональный сосед проснулся раньше применения событий.");

            oldOps.ApplyPending();
            newOps.ApplyPending();

            Compare(oldWorld, oldOps, newWorld, newOps, "после применения событий");

            Require(!newWorld.chunkSleep[diagonal], "Диагональный сосед не проснулся.");
            Require(newWorld.chunkQuiet[diagonal] == 0, "Счётчик тишины соседа не сброшен.");
            Require(!newWorld.chunkDirty[diagonal], "Диагональный сосед не должен стать dirty только от пробуждения.");

            int face = newWorld.ChunkOf(newWorld.Idx(32, 0, 0));
            Require(newWorld.chunkDirty[face], "Сосед по грани не помечен dirty.");

            int skipped = newWorld.Idx(34, 1, 1);
            Require(SameFloat(newWorld.mass[skipped], -1f), "Масса в неактивном чанке изменилась.");

            Debug.Log("N1 PASS: массы побитно равны, вклад created = 2, флаги совпали до и после событий.", this);
        }
        catch (Exception ex)
        {
            Debug.LogError("N1 FAIL: " + ex.Message, this);
        }
    }

    static VoxelWorld BuildWorld(out CellOperations ops)
    {
        var world = new VoxelWorld(35, 35, 35);
        ops = new CellOperations(world);
        ops.SetKinds(new[]
        {
            MatKind.Empty,
            MatKind.Liquid,
            MatKind.Solid,
            MatKind.Powder,
            MatKind.Gas
        });

        for (int ch = 0; ch < world.chunkCount; ch++)
        {
            world.chunkDirty[ch] = false;
            world.chunkEvent[ch] = false;
            world.chunkSleep[ch] = true;
            world.chunkQuiet[ch] = 7;
            ops.flowAcc[ch] = 0.001f * (ch + 1);
        }

        int main = world.ChunkOf(world.Idx(0, 0, 0));
        for (int ch = 0; ch < world.chunkCount; ch++)
            world.chunkActive[ch] = ch == main;

        Put(world, 1, 1, 1, Water, 0f);
        Put(world, 31, 31, 31, Water, -0.5f);
        Put(world, 31, 1, 1, Air, 0.25f);
        Put(world, 2, 1, 1, Sand, 0.5f);
        Put(world, 3, 1, 1, Ice, 0.375f);
        Put(world, 4, 1, 1, Steam, 0.125f);
        Put(world, 5, 1, 1, Water, 0.75f);
        Put(world, 34, 1, 1, Water, -1f);

        ops.createdMass = 3f;
        ops.destroyedMass = 0.25f;
        ops.removedMass = 0.125f;
        ops.removedCells = 1;

        world.deferEvents = true;
        return world;
    }

    static void Put(VoxelWorld world, int x, int y, int z, byte material, float mass)
    {
        int i = world.Idx(x, y, z);
        world.g[i] = material;
        world.mass[i] = mass;
    }

    static void Compare(
        VoxelWorld a, CellOperations aOps,
        VoxelWorld b, CellOperations bOps, string stage)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (a.g[i] != b.g[i] || !SameFloat(a.mass[i], b.mass[i]))
                throw new InvalidOperationException(stage + ": разные данные клетки " + i);
        }

        for (int ch = 0; ch < a.chunkCount; ch++)
        {
            if (a.chunkDirty[ch] != b.chunkDirty[ch] ||
                a.chunkEvent[ch] != b.chunkEvent[ch] ||
                a.chunkSleep[ch] != b.chunkSleep[ch] ||
                a.chunkQuiet[ch] != b.chunkQuiet[ch] ||
                a.chunkActive[ch] != b.chunkActive[ch] ||
                aOps.chunkLiquid[ch] != bOps.chunkLiquid[ch] ||
                !SameFloat(aOps.flowAcc[ch], bOps.flowAcc[ch]))
            {
                throw new InvalidOperationException(stage + ": разные флаги или накопитель чанка " + ch);
            }
        }
    }

    static bool SameFloat(float a, float b)
    {
        return BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    }

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}