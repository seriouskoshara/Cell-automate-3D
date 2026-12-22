using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    [Header("Ткань")]
    [Range(2, 32)] public int clothWidth = 9;
    [Range(2, 48)] public int clothHeight = 11;
    [Range(1, 16)] public int clothIterations = 6;
    [Min(0)] public int maxClothSheets = 8;
    public Vector3 clothWind = new Vector3(.3f, 0f, .15f);
    public Material clothMaterial;

    sealed class ClothSheet
    {
        public ClothSimulation simulation;
        public Vector3Int[] anchors;
        public GameObject go;
        public Mesh mesh;
        public Vector3 origin;
        public Vector3[] vertices;
        public int iterations, holes;
        public int[] triangles;
        public int fabricId;
        public LiquidMix[] water;
        public float[] heat;
        public float area;
        public MatDef fabric;
        public float windScale;
    }

    readonly List<ClothSheet> clothSheets = new List<ClothSheet>();
    Material sheetMaterial;

    Material GetClothMaterial()
    {
        if (sheetMaterial != null) return sheetMaterial;
        if (clothMaterial != null) sheetMaterial = new Material(clothMaterial);
        else
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (shader == null) return null;
            sheetMaterial = new Material(shader);
            var color = new Color(.55f, .23f, .14f);
            if (sheetMaterial.HasProperty("_BaseColor")) sheetMaterial.SetColor("_BaseColor", color);
            if (sheetMaterial.HasProperty("_Color")) sheetMaterial.SetColor("_Color", color);
        }
        if (sheetMaterial.HasProperty("_Cull")) sheetMaterial.SetInt("_Cull", 0);
        sheetMaterial.doubleSidedGI = true;
        return sheetMaterial;
    }

    // Верхний край крепится к открытым граням клеток. Потерянные крепления освобождаются.
    public bool TryHangCloth(Vector3Int centerCell, Vector3Int outward)
    {
        if (w == null || wc == null || isSol == null || clothSheets.Count >= maxClothSheets ||
            outward.y != 0 || Mathf.Abs(outward.x) + Mathf.Abs(outward.z) != 1) return false;
        wc.JoinSimulation();
        var material = GetClothMaterial();
        if (material == null) return false;
        int width = Mathf.Clamp(clothWidth, 2, 32), height = Mathf.Clamp(clothHeight, 2, 48);
        Vector3Int tangent = Vector3Int.RoundToInt(Vector3.Cross(Vector3.up, outward));
        Vector3Int first = centerCell - tangent * ((width - 1) / 2);
        var anchors = new Vector3Int[width];
        var attached = new bool[width];
        int count = 0;
        for (int x = 0; x < width; x++)
        {
            var p = first + tangent * x;
            anchors[x] = p;
            attached[x] = AnchorPresent(p) && !ClothSolid(null, p.x + outward.x, p.y, p.z + outward.z);
            if (attached[x]) count++;
        }
        if (count < 2) return false;

        float vs = wc.voxelSize;
        Vector3 corner = ((Vector3)first + Vector3.one * .5f +
            (Vector3)outward * .54f + Vector3.up * .35f) * vs;
        var sim = new ClothSimulation(width, height, vs, corner, tangent, Vector3.down);
        for (int x = 0; x < width; x++) if (!attached[x]) sim.SetPinned(x, false);

        AddClothSheet(sim, anchors, corner, clothIterations, 1f, material, wc.library?.materials.Find(m => m.kind == MatKind.Cloth));
        return true;
    }

    void AddClothSheet(ClothSimulation sim, Vector3Int[] anchors, Vector3 corner,
        int iterations, float windScale, Material material, MatDef fabric)
    {
        int width = sim.Width, height = sim.Height;
        var sheet = new ClothSheet
        {
            simulation = sim, anchors = anchors, origin = corner,
            iterations = Mathf.Clamp(iterations, 1, 16), windScale = Mathf.Max(0f, windScale),
            vertices = new Vector3[sim.Count], mesh = new Mesh { name = "Cloth" },
            go = new GameObject("Cloth")
        };
        sheet.fabric = fabric;
        sheet.fabricId = fabric?.id ?? -1;
        sheet.water = new LiquidMix[sim.Count];
        sheet.heat = new float[sim.Count];
        sheet.area = Vector3.Cross(sim.Position(1) - corner, sim.Position(width) - corner).magnitude /
            (wc.voxelSize * wc.voxelSize);
        sim.Configure(fabric);
        Color? color = fabric?.color;
        sheet.go.transform.position = corner;
        sheet.mesh.MarkDynamic();
        var triangles = new int[(width - 1) * (height - 1) * 6];
        var uv = new Vector2[sim.Count];
        int t = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                uv[i] = new Vector2((float)x / (width - 1), 1f - (float)y / (height - 1));
                if (x + 1 == width || y + 1 == height) continue;
                triangles[t++] = i; triangles[t++] = i + width; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + width; triangles[t++] = i + width + 1;
            }
        FillClothVertices(sheet);
        sheet.mesh.vertices = sheet.vertices;
        sheet.mesh.uv = uv;
        sheet.mesh.triangles = sheet.triangles = triangles;
        sheet.mesh.RecalculateNormals();
        sheet.mesh.RecalculateBounds();
        sheet.go.AddComponent<MeshFilter>().sharedMesh = sheet.mesh;
        var renderer = sheet.go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        if (color.HasValue)
        {
            var properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color.Value);
            properties.SetColor("_Color", color.Value);
            renderer.SetPropertyBlock(properties);
        }
        clothSheets.Add(sheet);
    }

    void FillClothVertices(ClothSheet sheet)
    {
        for (int i = 0; i < sheet.vertices.Length; i++)
            sheet.vertices[i] = sheet.simulation.Position(i) - sheet.origin;
    }

    bool ClothSolid(Body body, int x, int y, int z)
    {
        if (body != null)
        {
            if ((uint)x >= body.nx || (uint)y >= body.ny || (uint)z >= body.nz) return false;
            return body.vox[(y * body.nz + z) * body.nx + x] != 0;
        }
        if (!w.In(x, y, z)) return false;
        int i = w.Idx(x, y, z);
        if (!w.chunkLoaded[w.ChunkOf(i)]) return false;
        byte id = w.g[i];
        return isSol[id] || reg.blockingPlant[id] || (sandCollides && isPow[id]);
    }

    // Ближайшая открытая грань вокселя в локальных координатах сетки.
    Vector3 ProjectClothGrid(Vector3 p, Vector3 old, Body body)
    {
        var c = Vector3Int.FloorToInt(p);
        if (!ClothSolid(body, c.x, c.y, c.z)) return p;
        float best = float.PositiveInfinity;
        Vector3 result = p;
        for (int d = 0; d < 6; d++)
        {
            int dx = DX[d], dy = DY[d], dz = DZ[d];
            for (int n = 1; n <= 8; n++)
            {
                if (ClothSolid(body, c.x + dx * n, c.y + dy * n, c.z + dz * n)) continue;
                int axis = dx != 0 ? 0 : dy != 0 ? 1 : 2;
                int sign = dx + dy + dz;
                float face = c[axis] + (sign > 0 ? n : 1 - n);
                float distance = Mathf.Abs(face - p[axis]);
                if (distance < best)
                {
                    best = distance;
                    result = p;
                    result[axis] = face + sign * .02f;
                }
                break;
            }
        }
        if (!float.IsPositiveInfinity(best)) return result;
        var prev = Vector3Int.FloorToInt(old);
        return ClothSolid(body, prev.x, prev.y, prev.z) ? p : old;
    }

    Vector3 CollideCloth(Vector3 p, Vector3 old)
    {
        float vs = wc.voxelSize;
        p = ProjectClothGrid(p / vs, old / vs, null) * vs;
        foreach (var b in bodies)
        {
            if (b.go == null || (p - b.rb.position).sqrMagnitude > b.radius * b.radius) continue;
            var rot = b.rb.rotation;
            var inv = Quaternion.Inverse(rot);
            Vector3 offset = new Vector3(b.nx, b.ny, b.nz) * .5f;
            Vector3 local = inv * (p - b.rb.position) / vs + offset;
            Vector3 prev = inv * (old - b.rb.position) / vs + offset;
            Vector3 projected = ProjectClothGrid(local, prev, b);
            p = b.rb.position + rot * ((projected - offset) * vs);
        }
        return p;
    }

    void StepCloth(float dt)
    {
        for (int n = clothSheets.Count - 1; n >= 0; n--)
        {
            var sheet = clothSheets[n];
            if (sheet.go == null) { Destroy(sheet.mesh); clothSheets.RemoveAt(n); continue; }
            var sim = sheet.simulation;
            for (int x = 0; x < sheet.anchors.Length; x++)
            {
                if (!sim.IsPinned(x)) continue;
                var p = sheet.anchors[x];
                if (!w.In(p.x, p.y, p.z)) { sim.SetPinned(x, false); continue; }
                int i = w.Idx(p.x, p.y, p.z);
                if (w.chunkLoaded[w.ChunkOf(i)] && !isSol[w.g[i]]) sim.SetPinned(x, false);
            }
            InteractCloth(sheet, dt);
            sim.Step(dt, Physics.gravity, sheet.iterations, CollideCloth, clothWind * sheet.windScale);
            if (sheet.holes != sim.Holes)
            {
                sheet.holes = sim.Holes;
                var visible = new List<int>();
                var t = sheet.triangles;
                for (int k = 0; k < t.Length; k += 3)
                {
                    if (sim.Torn(t[k]) || sim.Torn(t[k+1]) || sim.Torn(t[k+2])) continue;
                    visible.Add(t[k]); visible.Add(t[k+1]); visible.Add(t[k+2]);
                }
                sheet.mesh.SetTriangles(visible, 0);
            }
            bool below = true;
            for (int i = 0; i < sim.Count; i++)
                if (sheet.water[i].Total > 0 || (!sim.Torn(i) && sim.Position(i).y >= killBelowY)) { below = false; break; }
            if (below) { Destroy(sheet.go); Destroy(sheet.mesh); clothSheets.RemoveAt(n); continue; }
            FillClothVertices(sheet);
            sheet.mesh.vertices = sheet.vertices;
            sheet.mesh.RecalculateNormals();
            sheet.mesh.RecalculateBounds();
        }
    }

    public static float ClothWater(VoxelWorld world)
    {
        var manager = Instance;
        if (!manager || manager.w != world) return 0;
        float volume = 0;
        foreach (var sheet in manager.clothSheets)
            foreach (var mix in sheet.water) volume += mix.Total;
        return volume;
    }

    // Поддерживаем простые контактные карточки X=полотно, Y=компонент мира.
    // Состояние X — впитанный объём и степень нагрева, без временных вокселей.
    float ContactWeight(int fabric, byte other, float volume, byte state, bool absorb)
    {
        if ((uint)fabric >= reg.n || other >= reg.n) return 0;
        var card = reg.contacts[fabric * reg.n + other];
        if (card == null || card.mx != fabric || !card.y.Check(volume, state) ||
            !card.x.Check(0, 0) || card.x.spaces.Count != 0 || card.y.spaces.Count != 0) return 0;
        float weight = 0;
        for (int k = 0; k < card.sets.Length; k++)
        {
            var rows = card.sets[k];
            if (rows.Length != 1) continue;
            var row = rows[0];
            if (row.src.target != CellRules.ResultTarget.X ||
                row.src.action != CellRules.ResultAction.SetMaterial) continue;
            if (absorb ? row.mat != fabric || row.src.mass != CellRules.MassMode.Move || row.src.amount != 0
                       : row.mat != other || row.src.mass != CellRules.MassMode.Keep) continue;
            weight += row.src.chance * (card.thresholds[k] - (k == 0 ? 0 : card.thresholds[k-1]));
        }
        return weight;
    }

    void Soak(ClothSheet sheet, int node, int cell, float dt)
    {
        var src = w.Mixture(cell);
        float capacity = sheet.fabric.absorbency * sheet.area;
        for (int k = src.Count - 1; k >= 0; k--)
        {
            byte id = src.Id(k);
            float rate = ContactWeight(sheet.fabricId, id, src.Volume(k), w.state[cell], true);
            float amount = Mathf.Min(capacity - sheet.water[node].Total, rate * dt * sheet.area);
            amount = Mathf.Min(amount, src.Volume(k));
            if (amount <= 0 || !sheet.water[node].Add(id, amount)) continue;
            src.Remove(id, amount);
            w.SetMixture(cell, src);
            if (src.Count == 0) w.state[cell] = w.newState[cell] = 0;
            w.newMass[cell] = w.mass[cell];
            w.MarkDirty(cell);
            sheet.simulation.SetLoad(node, sheet.water[node].Weight(reg.dens) / sheet.area);
        }
    }

    void ReleaseWater(ClothSheet sheet, int node, Vector3Int p)
    {
        if (sheet.water[node].Count == 0) return;
        for (int d = -1; d < 6; d++)
        {
            var c = d < 0 ? p : p + new Vector3Int(DX[d], DY[d], DZ[d]);
            if (!w.In(c.x, c.y, c.z)) continue;
            int j = w.Idx(c.x, c.y, c.z);
            var held = sheet.water[node];
            float part = Mathf.Min(1, (1 - w.mass[j]) / held.Total);
            if (part <= 0 || !ops.TryDeposit(j, held.Scaled(part), 0, w.ChunkOf(j))) continue;
            sheet.water[node] = held.Scaled(1 - part);
            if (part >= 1) break;
        }
    }

    void InteractCloth(ClothSheet sheet, float dt)
    {
        var sim = sheet.simulation;
        if (wc.library && (uint)sheet.fabricId < wc.library.materials.Count)
            sheet.fabric = wc.library.materials[sheet.fabricId];
        if (sheet.fabric == null || sheet.fabric.kind != MatKind.Cloth) return;
        sim.Configure(sheet.fabric);
        for (int i = 0; i < sim.Count; i++)
        {
            var p = Vector3Int.FloorToInt(sim.Position(i) / wc.voxelSize);
            if (sim.Torn(i)) { ReleaseWater(sheet, i, p); continue; }
            if (!w.In(p.x, p.y, p.z)) continue;
            int cell = w.Idx(p.x, p.y, p.z);
            if (!w.chunkLoaded[w.ChunkOf(cell)]) continue;
            if (ops.IsLiquid(w.g[cell])) Soak(sheet, i, cell, dt);
            byte flame = 0;
            float heat = 0;
            for (int d = -1; d < 6; d++)
            {
                var c = d < 0 ? p : p + new Vector3Int(DX[d], DY[d], DZ[d]);
                if (!w.In(c.x, c.y, c.z)) continue;
                int j = w.Idx(c.x, c.y, c.z);
                byte id = w.g[j];
                if (id == 0 || !w.chunkLoaded[w.ChunkOf(j)] || ops.IsLiquid(id)) continue;
                heat = ContactWeight(sheet.fabricId, id, w.mass[j], w.state[j], false);
                if (heat > 0) { flame = id; break; }
            }
            float rate = heat * sheet.fabric.flammability / (1 + sim.Load(i) * 5);
            sheet.heat[i] = Mathf.Max(0, sheet.heat[i] + dt * (rate > 0 ? rate : -.5f));
            if (flame == 0 || sheet.heat[i] < .25f) continue;
            sim.Tear(i);
            if (w.g[cell] == 0) ops.Create(cell, flame);
            ReleaseWater(sheet, i, p);
        }
    }

    static void ImpactCloth(ClothSheet sheet, int i, float energy, Vector3 kick)
    {
        float limit = sheet.fabric?.strength ?? 0;
        if (energy >= (limit > 0 ? limit : 8f)) sheet.simulation.Tear(i);
        else sheet.simulation.Impulse(i, kick);
    }

    internal static void ShootCloth(VoxelWorld world, Vector3 start, Vector3 step, float speed)
    {
        var m = Instance;
        if (!m || m.w != world || m.clothSheets.Count == 0) return;
        m.TraceCloth(start, step, speed);
    }

    void TraceCloth(Vector3 start, Vector3 step, float speed)
    {
        float vs = wc.voxelSize;
        start *= vs; step *= vs;
        foreach (var sheet in clothSheets)
        {
            float radius = vs * Mathf.Max(.2f, Mathf.Sqrt(sheet.area) * .75f);
            var bounds = sheet.mesh.bounds;
            if (bounds.SqrDistance(start - sheet.origin) > Mathf.Pow(radius + step.magnitude, 2)) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.Torn(i)) continue;
                Vector3 delta = sim.Position(i) - start;
                float t = Mathf.Clamp01(Vector3.Dot(delta, step) / Mathf.Max(1e-10f, step.sqrMagnitude));
                if ((delta - t * step).sqrMagnitude <= radius * radius)
                    ImpactCloth(sheet, i, speed, step.normalized * (.03f * vs));
            }
        }
    }

    void BlastCloth(Vector3 center, float radius, float power)
    {
        if (radius <= 0 || power <= 0) return;
        foreach (var sheet in clothSheets)
            for (int i = 0; i < sheet.simulation.Count; i++)
            {
                Vector3 delta = sheet.simulation.Position(i) / wc.voxelSize - center;
                float energy = power * (1 - delta.magnitude / radius);
                if (energy > 0) ImpactCloth(sheet, i, energy,
                    delta.normalized * (wc.voxelSize * Mathf.Min(.3f, energy * .02f)));
            }
    }

    // При ручной очистке мокрые узлы ждут свободного места для возврата жидкости.
    void RemoveCloth()
    {
        foreach (var sheet in clothSheets)
            for (int i = 0; i < sheet.simulation.Count; i++)
                sheet.simulation.Tear(i);
        StepCloth(0);
    }

    void ClearCloth()
    {
        foreach (var sheet in clothSheets)
        {
            if (sheet.go != null) Destroy(sheet.go);
            if (sheet.mesh != null) Destroy(sheet.mesh);
        }
        clothSheets.Clear();
        if (sheetMaterial != null) Destroy(sheetMaterial);
        sheetMaterial = null;
    }
}
