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
        public readonly ClothSurface surface = new ClothSurface();
        public Material[] materials = System.Array.Empty<Material>();
        public MeshRenderer renderer;
        public Material template;
        public Texture2D condition;
        public Color32[] pixels;
        public int iterations;
        public LiquidMix[] water;
        public float[] heat;
        public byte[] contentState, fabricState;
        public float reactionTime;
        public int tick;
        public float windScale;
    }

    readonly List<ClothSheet> clothSheets = new List<ClothSheet>();
    Material sheetMaterial;

    Material GetClothMaterial()
    {
        if (sheetMaterial != null) return sheetMaterial;
        var shader = Resources.Load<Shader>("VoxelLiquid");
        if (!shader) return null;
        sheetMaterial = clothMaterial && clothMaterial.shader == shader ? new Material(clothMaterial) : new Material(shader);
        return sheetMaterial;
    }

    // Верхний край крепится к открытым граням клеток. Потерянные крепления освобождаются.
    public bool TryHangCloth(Vector3Int centerCell, Vector3Int outward)
    {
        if (w == null || wc == null || isSol == null || clothSheets.Count >= maxClothSheets ||
            outward.y != 0 || Mathf.Abs(outward.x) + Mathf.Abs(outward.z) != 1) return false;
        var fabric = wc.library?.materials.Find(m => m.kind == MatKind.Cloth);
        if (fabric == null) return false;
        var pattern = new BlockModel.ClothDefinition { materialId = fabric.id, iterations = clothIterations };
        int d = pattern.Divisions(fabric);
        pattern.width = Mathf.Clamp(clothWidth,2,32)/(float)d;
        pattern.height = Mathf.Clamp(clothHeight,2,48)/(float)d;
        return HangVoxels(pattern,null,centerCell,outward,fabric);
    }

    void AddClothSheet(ClothSimulation sim, Vector3Int[] anchors, Vector3 corner,
        int iterations, float windScale, Material material)
    {
        var sheet = new ClothSheet
        {
            simulation = sim, anchors = anchors, origin = corner,
            iterations = Mathf.Clamp(iterations, 1, 16), windScale = Mathf.Max(0f, windScale),
            template = material, mesh = new Mesh { name = "Cloth" },
            go = new GameObject("Cloth")
        };
        sheet.water = new LiquidMix[sim.Count];
        sheet.heat = new float[sim.Count];
        sheet.contentState = new byte[sim.Count];
        sheet.fabricState = new byte[sim.Count];
        sheet.condition = new Texture2D(ClothSurface.StateWidth, (sim.Count+ClothSurface.StateWidth-1)/ClothSurface.StateWidth, TextureFormat.RGBA32, false, true)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        sheet.pixels = new Color32[sheet.condition.width * sheet.condition.height];
        sheet.go.transform.position = corner;
        sheet.mesh.MarkDynamic();
        sheet.go.AddComponent<MeshFilter>().sharedMesh = sheet.mesh;
        sheet.renderer = sheet.go.AddComponent<MeshRenderer>();
        UpdateClothSurface(sheet);
        clothSheets.Add(sheet);
    }

    static void ApplyClothMaterial(Material m, MatDef fabric)
    {
        VoxelRenderer.ApplySurface(m, fabric, fabric.color, 0);
        m.SetVector("_Fabric",new Vector4(1, fabric.colorVariation,0,0));
    }

    void UpdateClothSurface(ClothSheet sheet)
    {
        var sim = sheet.simulation;
        sheet.surface.Build(sheet.mesh,sim,sheet.origin);
        int oldCount = sheet.materials.Length;
        if (oldCount < sheet.surface.Materials.Count)
        {
            System.Array.Resize(ref sheet.materials,sheet.surface.Materials.Count);
            for (int i=oldCount; i<sheet.materials.Length; i++)
            {
                sheet.materials[i] = new Material(sheet.template);
                sheet.materials[i].SetTexture("_SurfaceCondition",sheet.condition);
            }
            sheet.renderer.sharedMaterials = sheet.materials;
        }
        for (int i=0; i<sheet.materials.Length; i++) ApplyClothMaterial(sheet.materials[i],sheet.surface.Materials[i]);
        bool dirty = false;
        for (int i=0; i<sim.Count; i++)
        {
            float capacity = NodeVolume(sheet,i) * sim.Material(i).absorbency;
            byte wet = (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(sheet.water[i].Total / Mathf.Max(capacity, 1e-8f)));
            byte hot = (byte)Mathf.RoundToInt(255 * Mathf.Clamp01(sheet.heat[i] * 4));
            if (sheet.pixels[i].r == wet && sheet.pixels[i].g == hot && sheet.pixels[i].a == 255) continue;
            sheet.pixels[i] = new Color32(wet, hot, 0, 255);
            dirty = true;
        }
        if (!dirty) return;
        sheet.condition.SetPixels32(sheet.pixels);
        sheet.condition.Apply(false, false);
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
    float contactRadius = .02f;
    float contactMass;

    Vector3 ProjectClothGrid(Vector3 p, Vector3 old, Body body)
    {
        float radius = contactRadius * wc.voxelSize / (body?.vs ?? wc.voxelSize);
        int steps = Mathf.Clamp(Mathf.CeilToInt((p - old).magnitude * 3), 1, 64);
        for (int step = 1; step <= steps; step++)
        {
            Vector3 sample = Vector3.Lerp(old, p, (float)step / steps);
            Vector3 corrected = ProjectSample(sample, old, body, radius);
            if ((corrected - sample).sqrMagnitude > 1e-12f) return corrected;
        }
        return p;
    }

    Vector3 ProjectSample(Vector3 p, Vector3 old, Body body, float radius)
    {
        var c = Vector3Int.FloorToInt(p);
        if (!ClothSolid(body, c.x, c.y, c.z))
        {
            for (int axis = 0; axis < 3; axis++)
            {
                float f = p[axis] - c[axis];
                int sign = f < radius ? -1 : f > 1-radius ? 1 : 0;
                if (sign == 0) continue;
                var neighbor = c;
                neighbor[axis] += sign;
                if (ClothSolid(body, neighbor.x, neighbor.y, neighbor.z))
                    p[axis] = c[axis] + (sign < 0 ? radius : 1-radius);
            }
            return p;
        }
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
                    result[axis] = face + sign * radius;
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
        var player = wc.Player;
        if (player != null)
        {
            float radius = player.radius + contactRadius * vs;
            var center = player.pos + Vector3.up * Mathf.Clamp(p.y - player.pos.y,
                player.radius, player.height - player.radius);
            Vector3 delta = p - center;
            if (delta.sqrMagnitude < radius * radius)
                p = center + (delta.sqrMagnitude > 1e-10f ? delta.normalized : Vector3.forward) * radius;
        }
        foreach (var b in bodies)
        {
            if (!b.go) continue;
            float reach = b.radius + contactRadius * vs + (p-old).magnitude;
            if ((p - b.rb.position).sqrMagnitude > reach * reach) continue;
            var rot = b.rb.rotation;
            var inv = Quaternion.Inverse(rot);
            Vector3 offset = new Vector3(b.nx, b.ny, b.nz) * .5f;
            Vector3 local = inv * (p - b.rb.position) / b.vs + offset;
            Vector3 prev = inv * (old - b.rb.position) / b.vs + offset;
            Vector3 projected = ProjectClothGrid(local, prev, b);
            Vector3 shift = rot * ((projected - local) * b.vs);
            if (shift.sqrMagnitude < 1e-12f) continue;
            if (!b.rb.isKinematic && contactMass > 0)
                b.rb.AddForceAtPosition(-Vector3.ClampMagnitude(shift / Time.fixedDeltaTime, 3f) * contactMass, p, ForceMode.Impulse);
            p += shift;
        }
        return ProjectClothGrid(p / vs, old / vs, null) * vs;
    }

    // Индекс общих контактов на один шаг, включая кубы одной модели.
    readonly Dictionary<Vector3Int, int> clothBuckets = new Dictionary<Vector3Int, int>();
    readonly List<(ClothSimulation sim, int node, float radius, int next)> clothNodes =
        new List<(ClothSimulation, int, float, int)>();

    void SeparateSheets()
    {
        clothBuckets.Clear();
        clothNodes.Clear();
        float bin = wc.voxelSize;
        foreach (var sheet in clothSheets)
        {
            if (!sheet.go) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.Torn(i)) continue;
                float radius = sim.Size(i)*.5f;
                var cell = Vector3Int.FloorToInt(sim.Position(i) / bin);
                for (int z = -1; z <= 1; z++)
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (!clothBuckets.TryGetValue(cell + new Vector3Int(x,y,z), out int k)) continue;
                    while (k >= 0)
                    {
                        var other = clothNodes[k];
                        sim.Separate(i, other.sim, other.node, radius + other.radius);
                        k = other.next;
                    }
                }
                int next = clothBuckets.TryGetValue(cell, out int head) ? head : -1;
                clothBuckets[cell] = clothNodes.Count;
                clothNodes.Add((sim, i, radius, next));
            }
        }
        clothNodes.Clear();
    }

    void StepCloth(float dt)
    {
        if (clothSheets.Count == 0) return;
        if (dt > 0) SeparateSheets();
        for (int n = clothSheets.Count - 1; n >= 0; n--)
        {
            var sheet = clothSheets[n];
            if (sheet.go == null) { DestroySheet(sheet); clothSheets.RemoveAt(n); continue; }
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
            sim.Step(dt, Physics.gravity, sheet.iterations, wind: clothWind * sheet.windScale, voxelCollision: Project);
            Vector3 Project(int index,Vector3 position,Vector3 previous)
            {
                contactRadius = sim.Size(index)*.5f / wc.voxelSize;
                contactMass = sim.Mass(index)*massScale / sheet.iterations;
                return CollideCloth(position,previous);
            }
            bool below = true;
            for (int i = 0; i < sim.Count; i++)
                if (sheet.water[i].Total > 0 || (!sim.Torn(i) && sim.Position(i).y >= killBelowY)) { below = false; break; }
            if (below) { DestroySheet(sheet); clothSheets.RemoveAt(n); continue; }
        }
        if (clothSheets.Count == 0) return;
        foreach (var sheet in clothSheets) UpdateClothSurface(sheet);
    }

    public static float ClothWater(VoxelWorld world)
    {
        var manager = Instance;
        if (!manager || manager.w != world) return 0;
        float volume = 0;
        foreach (var sheet in manager.clothSheets)
            foreach (var mix in sheet.water) volume += mix.Total;
        foreach (var sheet in manager.distantCloth)
            foreach (var mix in sheet.water) volume += mix.Total;
        return volume;
    }

    StoredReaction storedReaction;
    StoredReaction Reactions
    {
        get
        {
            if (storedReaction == null || !storedReaction.Matches(w, ops, reg))
                storedReaction = new StoredReaction(w, ops, reg, (uint)wc.seed);
            return storedReaction;
        }
    }

    float NodeVolume(ClothSheet sheet, int node)
    {
        float size = sheet.simulation.Size(node)/wc.voxelSize;
        return size*size*size;
    }

    void ApplyVoxelResult(ClothSheet sheet, int i, StoredReaction.Outcome outcome)
    {
        var sim = sheet.simulation;
        if (outcome == StoredReaction.Outcome.Removed) sim.Tear(i);
        else if (outcome == StoredReaction.Outcome.Changed && Reactions.ResultMaterial != sim.Material(i).id)
            sim.SetMaterial(i,wc.library.materials[Reactions.ResultMaterial]);
    }

    void Soak(ClothSheet sheet, int node, int cell, float dt)
    {
        var src = w.Mixture(cell);
        float volume = NodeVolume(sheet, node);
        float capacity = sheet.simulation.Material(node).absorbency * volume;
        float limit = Mathf.Min(capacity, sheet.water[node].Total + dt * volume);
        for (int k = src.Count - 1; k >= 0; k--)
        {
            byte id = src.Id(k);
            if (ReactContents(sheet, node, cell, cell, id)) continue;
            if (reg.contacts[sheet.simulation.Material(node).id * reg.n + id] == null) continue;
            var outcome = Reactions.Apply(cell, cell, id, (byte)sheet.simulation.Material(node).id, true,
                ref sheet.water[node], ref sheet.fabricState[node], limit, sheet.tick + node);
            ApplyVoxelResult(sheet,node,outcome);
            if (sheet.simulation.Torn(node)) break;
        }
        sheet.simulation.SetLoad(node, sheet.water[node].Weight(reg.dens) / volume);
    }

    bool ReactContents(ClothSheet sheet, int i, int origin, int otherCell, byte other)
    {
        int tick = unchecked(sheet.tick * 65537 + i * 31 + origin);
        bool timer = otherCell < 0;
        var mix = sheet.water[i];
        for (int k = 0; k < mix.Count; k++)
        {
            byte id = mix.Id(k);
            if ((timer ? reg.tickRules[id] : reg.contacts[id * reg.n + other]) == null) continue;
            var outcome = Reactions.Apply(origin, otherCell, other, id, false, ref sheet.water[i],
                ref sheet.contentState[i], float.PositiveInfinity, tick);
            if (outcome != StoredReaction.Outcome.None) return true;
        }

        return false;
    }

    bool ReactNode(ClothSheet sheet, int i, int origin, int otherCell, byte other, float dt)
    {
        if (ReactContents(sheet, i, origin, otherCell, other)) return true;
        bool timer = otherCell < 0;
        int tick = unchecked(sheet.tick * 65537 + i * 31 + origin);
        int fabric = sheet.simulation.Material(i).id;
        if ((timer ? reg.tickRules[fabric] : reg.contacts[fabric * reg.n + other]) == null) return false;
        float heat = sheet.heat[i] + dt * sheet.simulation.Material(i).flammability / (1 + sheet.simulation.Load(i) * 5);
        var result = Reactions.Apply(origin, otherCell, other, (byte)fabric, true, ref sheet.water[i],
            ref sheet.fabricState[i], NodeVolume(sheet,i) * sheet.simulation.Material(i).absorbency, tick, timer || reg.kind[other] != MatKind.Effect || heat >= .25f);
        if (result == StoredReaction.Outcome.Pending) sheet.heat[i] = heat;
        ApplyVoxelResult(sheet,i,result);
        return result != StoredReaction.Outcome.None;
    }

    void ReleaseWater(ClothSheet sheet, int node, Vector3Int p)
    {
        if (sheet.water[node].Count == 0) return;
        for (int d = -1; d < 6; d++)
        {
            var c = d < 0 ? p : p + new Vector3Int(DX[d], DY[d], DZ[d]);
            if (!w.In(c.x, c.y, c.z)) continue;
            int j = w.Idx(c.x, c.y, c.z);
            if (!w.chunkLoaded[w.ChunkOf(j)]) continue;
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
        float frequency = Mathf.Max(1f, reg.StepsPerSecond);
        sheet.reactionTime += dt * frequency;
        int ticks = Mathf.FloorToInt(sheet.reactionTime);
        sheet.reactionTime -= ticks;
        sheet.tick += ticks;
        for (int i = 0; i < sim.Count; i++)
        {
            int materialId = sim.Material(i).id;
            if ((uint)materialId >= reg.n || (uint)materialId >= wc.library.materials.Count) sim.Tear(i);
            else sim.SetMaterial(i,wc.library.materials[materialId]);
            var p = Vector3Int.FloorToInt(sim.Position(i) / wc.voxelSize);
            if (sim.Torn(i)) { ReleaseWater(sheet, i, p); continue; }
            sim.SetFluid(i, 0, 0, 0, 0);
            if (!w.In(p.x, p.y, p.z)) continue;
            int cell = w.Idx(p.x, p.y, p.z);
            if (!w.chunkLoaded[w.ChunkOf(cell)]) continue;
            float volume = NodeVolume(sheet, i);
            sim.SetLoad(i, sheet.water[i].Weight(reg.dens) / volume);
            if (ops.IsLiquid(w.g[cell]))
            {
                var fluid = SampleLiquid(cell, p.x, p.y, p.z);
                float depth = p.y + fluid.f - sim.Position(i).y / wc.voxelSize;
                float immersed = Mathf.Clamp01(.5f + depth / Mathf.Max(.01f, sim.Size(i)/wc.voxelSize));
                if (immersed > 0 && ticks > 0) Soak(sheet, i, cell, ticks / frequency * immersed);
                if (sim.Torn(i)) { ReleaseWater(sheet, i, p); continue; }
                // Вода вытесняет воздух из пор. Учитываем её массу и потерю воздушного объёма.
                float displaced = Mathf.Clamp01(1 - sheet.water[i].Total / volume);
                sim.SetFluid(i, immersed, fluid.density, buoyancyScale * displaced, waterDrag, w.current.Settings.cloth ? fluid.velocity : Vector3.zero);
            }
            if (ticks == 0) continue;
            float elapsed = ticks / frequency;
            bool reacted = false;
            for (int d = -1; d < 6 && !reacted; d++)
            {
                var c = d < 0 ? p : p + new Vector3Int(DX[d], DY[d], DZ[d]);
                if (!w.In(c.x, c.y, c.z)) continue;
                int j = w.Idx(c.x, c.y, c.z);
                byte id = w.g[j];
                if (!w.chunkLoaded[w.ChunkOf(j)]) continue;
                if (ops.IsLiquid(id))
                {
                    if (d >= 0 && sheet.water[i].Count > 0)
                    {
                        var mix = w.Mixture(j);
                        for (int k = 0; !reacted && k < mix.Count; k++)
                            reacted = ReactContents(sheet, i, cell, j, mix.Id(k));
                    }
                    continue;
                }
                reacted = ReactNode(sheet, i, cell, j, id, elapsed);
            }
            if (!reacted) reacted = ReactNode(sheet, i, cell, -1, 0, elapsed);
            if (!reacted) sheet.heat[i] = Mathf.Max(0, sheet.heat[i] - elapsed * .5f);
            if (sim.Torn(i)) ReleaseWater(sheet, i, p);
            sim.SetLoad(i, sheet.water[i].Weight(reg.dens) / volume);
        }
    }

    static void ImpactCloth(ClothSheet sheet, int i, float energy, Vector3 kick)
    {
        float limit = sheet.simulation.Material(i)?.strength ?? 0;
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

            var bounds = sheet.mesh.bounds;
            if (bounds.SqrDistance(start - sheet.origin) > step.sqrMagnitude) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.Torn(i)) continue;
                var inverse = Quaternion.Inverse(sim.Rotation(i));
                var ray = new Ray(inverse * (start - sim.Position(i)), inverse * step);
                var cube = new Bounds(Vector3.zero,Vector3.one*sim.Size(i));
                if (cube.Contains(ray.origin) || (cube.IntersectRay(ray,out float distance) && distance <= step.magnitude))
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

    static void DestroySheet(ClothSheet sheet)
    {
        if (sheet.go) Destroy(sheet.go);
        Destroy(sheet.mesh);
        foreach (var m in sheet.materials) Destroy(m);
        Destroy(sheet.condition);
    }

    void ClearCloth()
    {
        foreach (var sheet in clothSheets) DestroySheet(sheet);
        clothSheets.Clear();
        if (sheetMaterial != null) Destroy(sheetMaterial);
        sheetMaterial = null;
    }
}
