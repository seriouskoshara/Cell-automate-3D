using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    [Header("Модели дверей и ткани")]
    public BlockModel doorModel;
    public BlockModel clothModel;

    internal bool InstallHouseDoor(WorldController owner, BlockModel model, Vector3Int anchor, Vector3Int across)
    {
        if (!TryInit() || wc!=owner) return false;
        RefreshCollidable();
        if (!TryPlaceDoor(model,anchor,across)) return false;
        CollectFootprint();
        BuildCellMap();
        BuildStamps();
        return true;
    }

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
        // В плотно заполненном проёме ось на середине толщины заводит угол в косяк.
        // Вынесем её на внешнюю грань. Зазор для PhysX не меняет штамп и геометрию модели.
        if (model.houseRole==BlockModel.HouseRole.Door)
        {
            pivotCell+=Vector3.Cross(Vector3.up,direction)*(.5f*Mathf.Sign(angle));
            foreach (var box in body.go.GetComponents<BoxCollider>())
                box.size-=Vector3.one*(vs*.16f);
        }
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
        return HangVoxels(model.cloth, model.blocks, centerCell, outward, overrideFabric);
    }

    bool HangVoxels(BlockModel.ClothDefinition pattern, System.Collections.Generic.List<BlockModel.Block> blocks,
        Vector3Int centerCell, Vector3Int outward, MatDef replacement)
    {
        if (!pattern.ValidAxes || !wc.library) return false;
        wc.JoinSimulation();
        var material = GetClothMaterial();
        if (material == null) return false;
        if (blocks == null || blocks.Count == 0)
            blocks = pattern.Generate(replacement ?? wc.library.materials.Find(m => m.id == pattern.materialId));
        if (blocks == null || blocks.Count == 0) return false;
        Vector3 down = BlockModel.Axis(pattern.downAxis), right = BlockModel.Axis(pattern.widthAxis);
        var rotation = Quaternion.LookRotation(outward,Vector3.up) *
            Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(down,right),-down));
        var bounds = blocks[0].Box;
        foreach (var b in blocks) bounds.Encapsulate(b.Box);
        Vector3 extent = rotation * bounds.extents;
        float depth = Mathf.Abs(Vector3.Dot(extent,outward));
        float vs = wc.voxelSize;
        Vector3 offset = ((Vector3)centerCell + Vector3.one*.5f + (Vector3)outward*(.51f+depth)
            + Vector3.up*(.49f - Mathf.Abs(extent.y)) - rotation*bounds.center)*vs;
        var sim = ClothSimulation.Create(pattern,blocks,wc.library,replacement,vs,rotation,offset);
        if (sim == null) return false;
        var anchors = new Vector3Int[sim.Count];
        int count = 0;
        for (int i=0; i<sim.Count; i++)
        {
            if (!sim.IsPinned(i)) continue;
            Vector3 p = sim.Position(i)/vs;
            p -= (Vector3)outward * Vector3.Dot(p - ((Vector3)centerCell + Vector3.one*.5f),outward);
            anchors[i] = Vector3Int.FloorToInt(p);
            if (!AnchorPresent(anchors[i])) sim.SetPinned(i,false);
            else count++;
        }
        if (count == 0) return false;
        AddClothSheet(sim, anchors, offset, pattern.iterations, pattern.windScale, material);
        return true;
    }
}
