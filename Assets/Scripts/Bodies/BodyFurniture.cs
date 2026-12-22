using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    [Header("Модели дверей и ткани")]
    public BlockModel doorModel;
    public BlockModel clothModel;

    // Устанавливает створку так, чтобы её ось проходила через грань опоры.
    public bool TryPlaceDoor(BlockModel model, Vector3Int anchor, Vector3Int direction)
    {
        if (model == null || model.furnitureKind != BlockModel.FurnitureKind.Door || model.door == null ||
            model.blocks.Count == 0 || w == null || wc == null || isSol == null ||
            bodies.Count >= maxBodies || direction.y != 0 ||
            Mathf.Abs(direction.x) + Mathf.Abs(direction.z) != 1) return false;
        wc.JoinSimulation();
        if (!AnchorPresent(anchor)) return false;
        var door = model.door;
        float angle = Mathf.Clamp(door.openAngle, -160f, 160f);
        if (Mathf.Abs(angle) < 1f) return false;

        foreach (var b in model.blocks) if (b.divisions < 1) return false;
        Bounds bounds = model.blocks[0].Box;
        foreach (var b in model.blocks) bounds.Encapsulate(b.Box);
        Vector3 axis = BlockModel.Axis(door.axis);
        Quaternion rotation = Quaternion.FromToRotation(axis, Vector3.up);
        Vector3 across = rotation * (bounds.center - door.pivot);
        across.y = 0f;
        if (across.sqrMagnitude < 1e-6f) return false;
        rotation = Quaternion.AngleAxis(Vector3.SignedAngle(across, direction, Vector3.up), Vector3.up) * rotation;

        float minY = float.PositiveInfinity;
        foreach (var b in model.blocks)
        {
            for (int c = 0; c < 8; c++)
            {
                Vector3 p = b.min + new Vector3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * b.Size;
                minY = Mathf.Min(minY, (rotation * (p - door.pivot)).y);
            }
        }
        int bottom = AnchorPresent(anchor + Vector3Int.up) ? anchor.y : anchor.y + 1;
        Vector3 pivotCell = (Vector3)anchor + Vector3.one * .5f + (Vector3)direction * .5f;
        pivotCell.y = bottom - minY;
        Vector3 origin = pivotCell - rotation * door.pivot;

        // Коллизии и штамп используют клетки мира. Мелкие блоки занимают пересечённую клетку.
        var cells = new Dictionary<int, byte>();
        var coords = new Dictionary<int, Vector3Int>();
        Vector3Int lo = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
        Vector3Int hi = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
        byte fallback = FindMaterial(spawnMaterial);
        foreach (var b in model.blocks)
        {
            Bounds box = default;
            for (int c = 0; c < 8; c++)
            {
                Vector3 p = origin + rotation * (b.min + new Vector3(c & 1, (c >> 1) & 1, (c >> 2) & 1) * b.Size);
                if (c == 0) box = new Bounds(p, Vector3.zero); else box.Encapsulate(p);
            }
            var a = Vector3Int.FloorToInt(box.min + Vector3.one * .0001f);
            var z = Vector3Int.CeilToInt(box.max - Vector3.one * .0001f) - Vector3Int.one;
            long volume = (long)(z.x - a.x + 1) * (z.y - a.y + 1) * (z.z - a.z + 1);
            if (volume < 0 || volume > 8192 || !w.In(a.x,a.y,a.z) || !w.In(z.x,z.y,z.z)) return false;
            byte mat = b.materialId > 0 && b.materialId < reg.n && b.materialId < 256 && isSol[b.materialId]
                ? (byte)b.materialId : fallback;
            if (!isSol[mat]) return false;
            for (int y = a.y; y <= z.y; y++)
                for (int zz = a.z; zz <= z.z; zz++)
                    for (int x = a.x; x <= z.x; x++)
                    {
                        int i = w.Idx(x,y,zz);
                        if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || cellMap.ContainsKey(i)) return false;
                        if (cells.ContainsKey(i)) continue;
                        if (cells.Count >= 8192) return false;
                        var p = new Vector3Int(x,y,zz);
                        cells.Add(i, mat); coords.Add(i, p);
                        lo = Vector3Int.Min(lo, p); hi = Vector3Int.Max(hi, p);
                    }
        }
        if (cells.Count == 0) return false;
        var size = hi - lo + Vector3Int.one;
        long total = (long)size.x * size.y * size.z;
        if (total > 65536) return false;
        var vox = new byte[(int)total];
        foreach (var pair in cells)
        {
            var p = coords[pair.Key] - lo;
            vox[(p.y * size.z + p.z) * size.x + p.x] = pair.Value;
        }
        float vs = wc.voxelSize;
        Vector3 center = ((Vector3)lo + (Vector3)size * .5f) * vs;
        var body = CreateBody(vox, new float[vox.Length], size.x, size.y, size.z,
            center, Quaternion.identity, Vector3.zero, Vector3.zero, null, lo);
        if (body == null) return false;
        if (!TryAttachHinge(body.go, anchor, pivotCell * vs, Vector3.up, Mathf.Min(0, angle), Mathf.Max(0, angle)))
        {
            Destroy(body.go); bodies.Remove(body); return false;
        }
        var visualGo = new GameObject("Створка");
        visualGo.transform.SetParent(body.go.transform, false);
        visualGo.transform.localPosition = origin * vs - center;
        visualGo.transform.localRotation = rotation;
        visualGo.transform.localScale = Vector3.one * vs;
        var visual = visualGo.AddComponent<FurnitureDoorVisual>();
        if (visual.Build(model)) body.furnitureVisual = visual;
        else Destroy(visualGo);
        return true;
    }

    public bool TryHangClothModel(BlockModel model, Vector3Int centerCell, Vector3Int outward, MatDef overrideFabric = null)
    {
        if (model == null || model.furnitureKind != BlockModel.FurnitureKind.Cloth || model.cloth == null ||
            w == null || wc == null || isSol == null || clothSheets.Count >= maxClothSheets ||
            outward.y != 0 || Mathf.Abs(outward.x) + Mathf.Abs(outward.z) != 1) return false;
        var pattern = model.cloth;
        if (!pattern.ValidAxes || pattern.width <= 0f || pattern.height <= 0f) return false;
        wc.JoinSimulation();
        var material = GetClothMaterial();
        if (material == null) return false;
        int cols = Mathf.Clamp(pattern.columns, 2, 32), rows = Mathf.Clamp(pattern.rows, 2, 48);
        Vector3 tangent = Vector3.Cross(Vector3.up, outward);
        float vs = wc.voxelSize;
        Vector3 corner = ((Vector3)centerCell + Vector3.one * .5f + (Vector3)outward * .54f +
            Vector3.up * .35f - tangent * (pattern.width * .5f)) * vs;
        var sim = new ClothSimulation(cols, rows, pattern.width * vs / (cols - 1),
            pattern.height * vs / (rows - 1), corner, tangent, Vector3.down);
        var anchors = new Vector3Int[cols];
        int count = 0;
        for (int x = 0; x < cols; x++)
        {
            var p = Vector3Int.FloorToInt((sim.Position(x) / vs) - (Vector3)outward * .08f);
            anchors[x] = p;
            bool pin = (pattern.pins == BlockModel.ClothPins.TopEdge || x == 0 || x == cols - 1) && AnchorPresent(p);
            if (!pin) sim.SetPinned(x, false); else count++;
        }
        if (count < 2) return false;
        var library = wc.library ? wc.library : model.library;
        var fabric = overrideFabric ?? (library ? library.materials.Find(m => m.id == pattern.materialId) : null);
        AddClothSheet(sim, anchors, corner, pattern.iterations, pattern.windScale, material, fabric);
        return true;
    }
}
