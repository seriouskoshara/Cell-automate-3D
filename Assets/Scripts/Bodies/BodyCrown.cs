using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    // Координаты в исходной сетке остаются теми же при расколе. Листва не добавляет коллайдеров.
    struct AttachedLeaf
    {
        public Vector3Int cell, anchor;
        public byte material;
        public float noise;
    }

    readonly HashSet<int> cutWood = new HashSet<int>();
    readonly HashSet<int> crownCells = new HashSet<int>();
    readonly List<int> crownWalk = new List<int>();
    readonly List<int> roots = new List<int>();
    readonly Dictionary<int, int> nearest = new Dictionary<int, int>();

    Vector3Int GridPoint(int i)
    {
        w.Coords(i, out int x, out int y, out int z);
        return new Vector3Int(x, y, z);
    }

    void AttachCrown(Body body, List<int> cells)
    {
        cutWood.Clear();
        foreach (int i in cells) if (reg.woody[w.g[i]]) cutWood.Add(i);
        if (cutWood.Count == 0) return;
        crownCells.Clear();
        crownWalk.Clear();
        roots.Clear();
        nearest.Clear();

        // Собираем связанные кроны и все опоры, включая древесину оставшихся деревьев.
        crownWalk.AddRange(cutWood);
        for (int h = 0; h < crownWalk.Count; h++)
        {
            int i = crownWalk[h];
            var p = GridPoint(i);
            int root = int.MaxValue;
            for (int d = 0; d < 6; d++)
            {
                int x = p.x + DX[d], y = p.y + DY[d], z = p.z + DZ[d];
                if (!w.In(x,y,z)) continue;
                int j = w.Idx(x,y,z);
                if (!w.chunkLoaded[w.ChunkOf(j)]) { root = -1; continue; }
                byte id = w.g[j];
                if (id >= reg.n) continue;
                if (reg.woody[id]) root = Mathf.Min(root,j);
                if (reg.anchors[id] == PlantAnchor.Wood && crownCells.Add(j)) crownWalk.Add(j);
            }
            if (!cutWood.Contains(i) && root != int.MaxValue)
            {
                roots.Add(i);
                nearest[i] = root;
            }
        }
        // Общую крону делим по кратчайшему пути до древесины, при равенстве порядок стабилен.
        roots.Sort();
        for (int h = 0; h < roots.Count; h++)
        {
            int i = roots[h], anchor = nearest[i];
            var p = GridPoint(i);
            for (int d = 0; d < 6; d++)
            {
                int x = p.x + DX[d], y = p.y + DY[d], z = p.z + DZ[d];
                if (!w.In(x,y,z)) continue;
                int j = w.Idx(x,y,z);
                if (!crownCells.Contains(j) || nearest.ContainsKey(j)) continue;
                nearest[j] = anchor;
                roots.Add(j);
            }
            if (!cutWood.Contains(anchor)) continue;
            body.crown ??= new List<AttachedLeaf>();
            body.crown.Add(new AttachedLeaf { cell = p, anchor = GridPoint(anchor), material = w.g[i],
                noise = VoxelRenderer.Hash(p.x,p.y,p.z) });
            ops.Clear(i);
        }
    }

    static Vector3 LeafCenter(Body b, Vector3Int cell) =>
        ((Vector3)(cell - b.shadeOrigin) + Vector3.one * .5f - new Vector3(b.nx,b.ny,b.nz) * .5f) * b.vs;

    void SplitCrown(Body old, int firstPiece)
    {
        if (old.crown == null) return;
        foreach (var leaf in old.crown)
        {
            Body owner = null;
            for (int j = firstPiece; j < bodies.Count; j++)
            {
                var piece = bodies[j];
                var p = leaf.anchor - piece.shadeOrigin;
                if ((uint)p.x >= piece.nx || (uint)p.y >= piece.ny || (uint)p.z >= piece.nz) continue;
                if (!reg.woody[piece.vox[(p.y * piece.nz + p.z) * piece.nx + p.x]]) continue;
                owner = piece;
                break;
            }
            if (owner == null)
                GetFp()?.ShedLeaves(old.go.transform.TransformPoint(LeafCenter(old, leaf.cell)) / old.vs, leaf.material);
            else
            {
                owner.crown ??= new List<AttachedLeaf>();
                owner.crown.Add(leaf);
            }
        }
    }

    void RenderCrown(Body b, Matrix4x4 matrix, VoxelRenderer renderer)
    {
        if (b.crown == null) return;
        for (int i = b.crown.Count - 1; i >= 0; i--)
        {
            var leaf = b.crown[i];
            var center = LeafCenter(b, leaf.cell);
            Vector3 world = matrix.MultiplyPoint3x4(center) / b.vs;
            var p = Vector3Int.FloorToInt(world);
            bool ground = p.y < 0 || (w.In(p.x,p.y,p.z) && isSol[w.g[w.Idx(p.x,p.y,p.z)]]);
            if (ground)
            {
                GetFp()?.ShedLeaves(world + Vector3.up, leaf.material);
                b.crown[i] = b.crown[b.crown.Count-1];
                b.crown.RemoveAt(b.crown.Count-1);
            }
            else renderer.QueueLeaf(leaf.material, matrix, center, b.vs, leaf.noise);
        }
    }
}
