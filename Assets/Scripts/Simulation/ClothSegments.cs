using System.Collections.Generic;
using UnityEngine;

// Редактор хранит кубы. В симуляции один узел заменяет прямой участок волокна.
internal readonly struct ClothSegment
{
    internal readonly Bounds box;
    internal readonly int source;

    ClothSegment(Bounds box, int source)
    {
        this.box = box;
        this.source = source;
    }

    // Из двух соседних количеств выбираем то, при котором длина ближе к единице.
    internal static int CountForLength(float length)
    {
        int n = Mathf.Max(1,Mathf.FloorToInt(length));
        return length/n - 1 <= 1 - length/(n+1) ? n : n+1;
    }

    internal static List<ClothSegment> Pack(BlockModel.ClothDefinition pattern,
        List<BlockModel.Block> blocks, MatDef[] materials)
    {
        var down = BlockModel.Axis(pattern.downAxis);
        var across = BlockModel.Axis(pattern.widthAxis);
        if (pattern.height < 1 && pattern.width > pattern.height) (down,across) = (across,down);
        var grid = new Dictionary<Vector3Int,int>(blocks.Count);
        var used = new bool[blocks.Count];
        var result = new List<ClothSegment>();
        var run = new List<int>();
        // Модель может быть сдвинута относительно сетки мира, в том числе у рабицы.
        Vector3Int Key(Vector3 p) => Vector3Int.RoundToInt((p - blocks[0].min) * 1024);
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.divisions > 1 && materials[i]?.kind == MatKind.Cloth &&
                !(pattern.pins == BlockModel.ClothPins.Selected && b.clothPin))
                grid[Key(b.min)] = i;
        }

        int Neighbor(int i, Vector3 direction)
        {
            var b = blocks[i];
            var p = b.min + direction * b.Size;
            if (!grid.TryGetValue(Key(p), out int j) || j == i || used[j]) return -1;
            var other = blocks[j];
            return b.divisions == other.divisions && b.materialId == other.materialId &&
                (other.min - p).sqrMagnitude <= b.Size * b.Size * 1e-8f ? j : -1;
        }

        // У сетки пересечения и повороты остаются отдельными узлами.
        var joints = new List<int>();
        foreach (int i in grid.Values)
            if (materials[i].clothHole > 0 &&
                (Neighbor(i,down) >= 0 || Neighbor(i,-down) >= 0) &&
                (Neighbor(i,across) >= 0 || Neighbor(i,-across) >= 0))
                joints.Add(i);
        foreach (int i in joints) grid.Remove(Key(blocks[i].min));

        for (int i = 0; i < blocks.Count; i++)
        {
            if (used[i]) continue;
            var b = blocks[i];
            if (!grid.TryGetValue(Key(b.min),out int entry) || entry != i)
            {
                result.Add(new ClothSegment(b.Box,i));
                continue;
            }
            Vector3 axis = Neighbor(i,down) >= 0 || Neighbor(i,-down) >= 0 ? down : across;
            int first = i;
            int prev;
            while ((prev = Neighbor(first,-axis)) >= 0) first = prev;
            run.Clear();
            for (int j = first; j >= 0; j = Neighbor(j,axis))
            {
                used[j] = true;
                run.Add(j);
            }
            // Распределяем остаток по всей длине, без короткого хвоста.
            int count = CountForLength(run.Count * b.Size);
            for (int k = 0; k < count; k++)
            {
                int start = k * run.Count / count, end = (k+1) * run.Count / count;
                var box = blocks[run[start]].Box;
                box.Encapsulate(blocks[run[end-1]].Box);
                result.Add(new ClothSegment(box,run[start]));
            }
        }
        return result;
    }

    internal bool Touches(ClothSegment other)
    {
        Vector3 delta = box.center - other.box.center;
        Vector3 reach = box.extents + other.box.extents;
        int faces = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            float overlap = reach[axis] - Mathf.Abs(delta[axis]);
            if (overlap < -.00002f) return false;
            if (overlap <= .00002f) faces++;
        }
        return faces == 1;
    }
}
