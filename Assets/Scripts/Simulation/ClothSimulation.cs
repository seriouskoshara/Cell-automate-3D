using System;
using System.Collections.Generic;
using UnityEngine;

// Кубы связаны по общим граням. Вспомогательные связи действуют только пока целы обе опорные связи.
public sealed class ClothSimulation
{
    struct Link
    {
        public int a, b, parentA, parentB;
        public bool broken;
        public float length, stiffness, overload;
    }

    readonly Vector3[] positions, previous, pins;
    readonly bool[] pinned;
    readonly Link[] links;
    readonly bool[] torn;
    readonly float[] loads, buoyancy, drag;
    readonly Vector3[] current;
    readonly MatDef[] materials;
    readonly float[] sizes;
    readonly Vector3[] rest, contacts;
    readonly List<int>[] neighbors;
    public int BrokenLinks { get; private set; }
    public int Holes { get; private set; }
    public bool Torn(int i) => torn[i];
    public float Load(int i) => loads[i];
    public float Size(int i) => sizes[i];
    public MatDef Material(int i) => materials[i];
    public float Mass(int i) => Density(i) * sizes[i] * sizes[i] * sizes[i];
    float Density(int i) => Mathf.Max(.05f, materials[i]?.density ?? 1) + loads[i];
    float Stretch(int i) => materials[i]?.kind == MatKind.Cloth ?
        Mathf.Clamp(materials[i].clothStretch, .05f, 3f) : float.PositiveInfinity;
    float Stiffness(int i) => materials[i]?.kind == MatKind.Cloth ?
        Mathf.Clamp(materials[i].clothStiffness, .05f, 1) : 1;
    public void SetLoad(int i, float load) => loads[i] = Mathf.Max(0, load);
    internal int MaterialVersion { get; private set; }
    internal void SetMaterial(int i, MatDef material)
    {
        if (materials[i] == material) return;
        materials[i] = material;
        MaterialVersion++;
    }

    public void SetFluid(int i, float fraction, float fluidDensity, float scale, float resistance, Vector3 velocity = default)
    {
        buoyancy[i] = fraction * fluidDensity * scale / Density(i);
        drag[i] = fraction * Mathf.Max(0, resistance);
        current[i] = velocity * Mathf.Clamp(materials[i]?.currentResponse ?? 1, 0, 3);
    }

    public void Tear(int i)
    {
        if (torn[i]) return;
        torn[i] = true;
        pinned[i] = false;
        Holes++;
    }

    public void Impulse(int i, Vector3 displacement)
    {
        if (!pinned[i] && !torn[i]) previous[i] -= displacement / Density(i);
    }

    public int Count => positions.Length;
    public Vector3 Position(int i) => positions[i];
    public bool IsPinned(int i) => pinned[i];

    public static ClothSimulation Create(BlockModel.ClothDefinition pattern, List<BlockModel.Block> blocks,
        MaterialLibrary library, MatDef replacement, float unit, Quaternion rotation, Vector3 offset)
    {
        if (!library || !pattern.ValidAxes) return null;
        var source = blocks != null && blocks.Count > 0 ? blocks :
            pattern.Generate(replacement ?? library.materials.Find(m => m.id == pattern.materialId));
        if (source == null || source.Count == 0 || source.Count > BlockModel.ClothDefinition.Limit) return null;
        var mats = new MatDef[source.Count];
        for (int i = 0; i < source.Count; i++)
        {
            var b = source[i];
            if (b.IsWedge || b.divisions <= 0 || (uint)b.materialId >= library.materials.Count) return null;
            var m = library.materials[b.materialId];
            if (m == null || m.id != b.materialId || m.id <= 0) return null;
            mats[i] = replacement != null && m.kind == MatKind.Cloth && m.id == pattern.materialId ? replacement : m;
        }
        return new ClothSimulation(pattern, source, mats, unit, rotation, offset);
    }

    internal ClothSimulation(BlockModel.ClothDefinition pattern, List<BlockModel.Block> blocks, MatDef[] mats,
        float unit, Quaternion rotation, Vector3 offset)
    {
        int n = blocks.Count;
        materials = mats;
        sizes = new float[n];
        contacts = new Vector3[n];
        positions = new Vector3[n]; previous = new Vector3[n]; pins = new Vector3[n]; rest = new Vector3[n];
        pinned = new bool[n]; torn = new bool[n]; loads = new float[n];
        current = new Vector3[n]; buoyancy = new float[n]; drag = new float[n];
        neighbors = new List<int>[n];
        var constraints = new List<Link>();
        Vector3 u = BlockModel.Axis(pattern.widthAxis), v = BlockModel.Axis(pattern.downAxis);
        float top = float.PositiveInfinity;
        float bin = 0;
        for (int i = 0; i < n; i++)
        {
            var b = blocks[i];
            bin = Mathf.Max(bin,b.Size);
            top = Mathf.Min(top, Vector3.Dot(v,b.Box.center) - b.Size*.5f);
            sizes[i] = b.Size * unit;
            rest[i] = positions[i] = previous[i] = pins[i] = offset + rotation * b.Box.center * unit;
            neighbors[i] = new List<int>(6);
        }
        int left = -1, right = -1;
        var buckets = new Dictionary<Vector3Int,List<int>>();
        for (int i = 0; i < n; i++)
        {
            var b = blocks[i];
            var center = b.Box.center;
            if (pattern.pins == BlockModel.ClothPins.Selected) pinned[i] = b.clothPin;
            else if (Vector3.Dot(v,center) - b.Size*.5f <= top + .00001f)
            {
                pinned[i] = pattern.pins == BlockModel.ClothPins.TopEdge;
                if (left < 0 || Vector3.Dot(u,center - blocks[left].Box.center) < 0) left = i;
                if (right < 0 || Vector3.Dot(u,center - blocks[right].Box.center) > 0) right = i;
            }
            var key = Vector3Int.FloorToInt(center / (bin * 1.001f));
            for (int x=-1; x<=1; x++)
            for (int y=-1; y<=1; y++)
            for (int z=-1; z<=1; z++)
            {
                if (!buckets.TryGetValue(key + new Vector3Int(x,y,z), out var list)) continue;
                foreach (int j in list)
                {
                    if (!BlockModel.TouchingFace(b, blocks[j])) continue;
                    neighbors[i].Add(constraints.Count);
                    neighbors[j].Add(constraints.Count);
                    Add(i,j,1,-1,-1);
                }
            }
            if (!buckets.TryGetValue(key,out var bucket)) buckets[key] = bucket = new List<int>();
            bucket.Add(i);
        }
        if (pattern.pins == BlockModel.ClothPins.Corners && left >= 0) pinned[left] = pinned[right] = true;
        // Изгиб и сдвиг вдоль пути из двух граней. Пустые клетки не соединяем.
        for (int i = 0; i < n; i++)
        {
            var edges = neighbors[i];
            for (int j=0; j<edges.Count; j++)
            for (int k=0; k<j; k++)
            {
                var a = constraints[edges[j]]; var b = constraints[edges[k]];
                int x = a.a == i ? a.b : a.a, y = b.a == i ? b.b : b.a;
                float dot = Vector3.Dot((rest[x]-rest[i]).normalized,(rest[y]-rest[i]).normalized);
                if (dot < .1f) Add(x,y,dot < -.9f ? .2f : .45f,edges[j],edges[k]);
            }
        }
        links = constraints.ToArray();
        void Add(int a,int b,float stiffness,int parentA,int parentB)
        {
            constraints.Add(new Link { a=a,b=b,stiffness=stiffness,parentA=parentA,parentB=parentB,
                length=Vector3.Distance(rest[a],rest[b]) });
        }
    }

    bool Cut(int index)
    {
        ref var l = ref links[index];
        return l.broken || torn[l.a] || torn[l.b];
    }

    public Quaternion Rotation(int i)
    {
        Vector3 first = default, moved = default;
        foreach (int edge in neighbors[i])
        {
            if (Cut(edge)) continue;
            var l = links[edge];
            int j = l.a == i ? l.b : l.a;
            Vector3 r = rest[j]-rest[i], p = positions[j]-positions[i];
            if (p.sqrMagnitude < 1e-12f) continue;
            if (first == Vector3.zero) { first = r.normalized; moved = p.normalized; continue; }
            if (Mathf.Abs(Vector3.Dot(first,r.normalized)) < .95f && Mathf.Abs(Vector3.Dot(moved,p.normalized)) < .95f)
                return Quaternion.LookRotation(p,moved) * Quaternion.Inverse(Quaternion.LookRotation(r,first));
        }
        return first == Vector3.zero ? Quaternion.identity : Quaternion.FromToRotation(first,moved);
    }

    internal void Separate(int i, ClothSimulation other, int j, float distance)
    {
        Vector3 delta = positions[i] - other.positions[j];
        if (delta.sqrMagnitude >= distance * distance) return;
        float a = pinned[i] ? 0 : 1 / Mass(i);
        float b = other.pinned[j] ? 0 : 1 / other.Mass(j);
        if (a+b == 0) return;
        float length = delta.magnitude;
        Vector3 normal = length > 1e-6f ? delta / length : Vector3.forward;
        Vector3 shift = normal * ((distance - length) / (a + b));
        // В складке один куб может касаться сразу многих других. Суммируем
        // смещения по исходным позициям, затем ограничиваем общее смещение.
        contacts[i] += shift * a;
        other.contacts[j] -= shift * b;
    }

    internal void ResolveContacts()
    {
        for (int i=0; i<Count; i++)
        {
            var shift = Vector3.ClampMagnitude(contacts[i], sizes[i]*.15f);
            contacts[i] = default;
            positions[i] += shift;
            previous[i] += shift;
        }
    }

    public void SetPinned(int i, bool value)
    {
        if (pinned[i] == value) return;
        pinned[i] = value;
        if (value) pins[i] = positions[i];
        previous[i] = positions[i];
    }

    // collision возвращает исправленную позицию частицы.
    public void Step(float dt, Vector3 acceleration, int iterations,
        Func<Vector3, Vector3, Vector3> collision = null, Vector3 wind = default, Func<int, Vector3, Vector3, Vector3> voxelCollision = null)
    {
        if (dt <= 0f) return;
        // Сначала развести складки, чтобы в конце шага земля осталась
        // последним ограничением и кубы не выталкивались сквозь пол.
        ResolveContacts();
        // Делим шаг по времени, чтобы вес длинной шторы не рвал верхние связи
        // до того, как ограничения успеют передать нагрузку соседям.
        int steps = Mathf.Clamp(iterations,1,16);
        float h = dt / steps, damping = Mathf.Pow(.995f,1f/steps);
        for (int pass = 0; pass < steps; pass++)
        {
            Integrate(h, acceleration, wind, damping, pass == 0 ? 1f/steps : 1);
            for (int k = 0; k < links.Length; k++)
            {
                var link = links[k];
                int a = link.a, b = link.b;
                if (Cut(k) || (link.parentA >= 0 && (Cut(link.parentA) || Cut(link.parentB)))) continue;
                float wa = pinned[a] ? 0f : 1f / Mass(a);
                float wb = pinned[b] ? 0f : 1f / Mass(b);
                if (wa + wb == 0f) continue;
                Vector3 delta = positions[b] - positions[a];
                float length = delta.magnitude;
                if (length < 1e-6f) continue;
                if (link.parentA < 0)
                {
                    // Однократный пик при ударе и расправлении складки не рвёт волокно.
                    // Накопление идёт в секундах, независимо от количества подшагов.
                    bool stretched = length > link.length * (1f + Mathf.Min(Stretch(a), Stretch(b)));
                    links[k].overload = stretched ? link.overload + h : 0f;
                    if (links[k].overload >= .02f)
                    {
                        links[k].broken = true;
                        BrokenLinks++;
                        continue;
                    }
                }
                Vector3 correction = delta * Mathf.Min(Stiffness(a), Stiffness(b)) * ((length - link.length) / length * link.stiffness / (wa + wb));
                positions[a] += correction * wa;
                positions[b] -= correction * wb;
            }
            if (collision == null && voxelCollision == null) continue;
            for (int i = 0; i < Count; i++)
            {
                if (torn[i] || pinned[i]) continue;
                Vector3 p = positions[i], projected = voxelCollision != null ? voxelCollision(i,p,previous[i]) : collision(p,previous[i]);
                Vector3 shift = projected - p;
                if (shift.sqrMagnitude < 1e-12f) continue;
                Vector3 normal = shift.normalized, velocity = p - previous[i];
                velocity -= normal * Mathf.Min(0f, Vector3.Dot(velocity, normal));
                positions[i] = projected;
                previous[i] = projected - velocity * .65f;
            }
        }

        for (int i=0; i<Count; i++)
            previous[i] = positions[i] - (positions[i] - previous[i])*steps;
    }

    void Integrate(float dt, Vector3 acceleration, Vector3 wind, float damping, float velocityScale)
    {
        float dt2 = dt*dt;
        for (int i = 0; i < Count; i++)
        {
            if (torn[i]) continue;
            if (pinned[i]) { positions[i] = previous[i] = pins[i]; continue; }
            Vector3 p = positions[i];
            float sail = materials[i]?.kind == MatKind.Cloth ? Mathf.Max(0,materials[i].clothSail) : 1;
            Vector3 force = acceleration * (1f - buoyancy[i]) + wind * (sail / Density(i));
            positions[i] += ((p - previous[i]) * (damping * velocityScale) + (force + current[i] * drag[i]) * dt2) / (1f + drag[i] * dt);
            previous[i] = p;
        }
    }
}
