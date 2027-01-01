using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

// Сегменты связаны по общим граням. Вспомогательные связи действуют только пока целы обе опорные связи.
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
    readonly float[] sizes, volumes;
    readonly Vector3[] dimensions;
    readonly Vector3[] rest, contacts;
    readonly List<int>[] neighbors;
    internal float MaxSize { get; }
    struct StepNode
    {
        public float inverseMass, stiffness, stretch, resistance, freeSquared;
        public Vector3 tip, forceStep, start;
        public byte missing;
    }
    StepNode[] stepNodes;
    bool supportDirty, hasDetached;
    bool[] supported;
    int[] frontier;
    float[] detachedTime;
    public int BrokenLinks { get; private set; }
    public int Holes { get; private set; }
    public bool Torn(int i) => torn[i];
    public float Load(int i) => loads[i];
    public float Size(int i) => sizes[i];
    public MatDef Material(int i) => materials[i];
    internal float Volume(int i) => volumes[i];
    public float Mass(int i) => Density(i) * volumes[i];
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
        if (Frozen(i)) Freeze(i,false);
        torn[i] = true;
        pinned[i] = false;
        supportDirty = true;
        Holes++;
    }

    // Опору передают только целые грани. Связи изгиба и сдвига в neighbors не входят.
    void RefreshSupport()
    {
        supported ??= new bool[Count];
        frontier ??= new int[Count];
        int end = 0;
        for (int i = 0; i < Count; i++)
        {
            supported[i] = pinned[i] && !torn[i];
            if (supported[i]) frontier[end++] = i;
        }
        for (int k = 0; k < end; k++)
        {
            int i = frontier[k];
            foreach (int edge in neighbors[i])
            {
                if (Cut(edge)) continue;
                var link = links[edge];
                int j = link.a == i ? link.b : link.a;
                if (supported[j]) continue;
                supported[j] = true;
                frontier[end++] = j;
            }
        }
        hasDetached = end < Count - Holes;
        supportDirty = false;
    }

    internal bool RemoveDetached(float dt, float lifetime)
    {
        if (IsCable || dt <= 0 || Holes == Count) return false;
        if (lifetime < 0)
        {
            detachedTime = null;
            return false;
        }
        if (supportDirty) RefreshSupport();
        if (!hasDetached)
        {
            detachedTime = null;
            return false;
        }
        // У оторвавшихся в разные моменты частей свои сроки, даже если они ещё раз порвались.
        detachedTime ??= new float[Count];
        int holes = Holes;
        for (int i = 0; i < Count; i++)
        {
            if (torn[i]) continue;
            if (supported[i]) { detachedTime[i] = 0; continue; }
            detachedTime[i] += dt;
            if (detachedTime[i] + 1e-6f >= lifetime) Tear(i);
        }
        return holes != Holes;
    }

    public void Impulse(int i, Vector3 displacement)
    {
        if (!Fixed(i) && !torn[i]) previous[i] -= displacement / Density(i);
    }

    public int Count => positions.Length;
    public Vector3 Position(int i) => origin+positions[i];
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

    // У длинной нити координаты соседей отличаются на сантиметры даже
    // в двух километрах от начала карты. Интегрируем относительно опоры.
    Vector3 origin;
    // В жёстком режиме узлы остаются в локальной системе полотна.
    internal void TranslateRigid(Vector3 delta) => origin += delta;
    internal void ResumeCloth(Vector3 displacement)
    {
        for(int i=0;i<Count;i++)
        {
            previous[i]=positions[i]-(Fixed(i) ? Vector3.zero : displacement);
            contacts[i]=default;
        }
    }

    internal Vector3 MeanMotion()
    {
        Vector3 sum=default;
        int n=0;
        for(int i=0;i<Count;i++)if(!torn[i] && !Fixed(i))
        {
            sum+=positions[i]-previous[i];
            n++;
        }
        return n==0?Vector3.zero:sum/n;
    }
    readonly Quaternion initialRotation=Quaternion.identity;
    readonly bool[] frozen;
    // Коэффициенты трёхдиагональной системы натяжения для одного ряда.
    struct Tension { public Vector3 axis, shift; public float diagonal, lower, value, weight; }
    readonly Tension[] tension;
    internal bool IsCable => frozen!=null;
    internal int Hidden { get; private set; }
    internal bool Frozen(int i) => frozen!=null && frozen[i];
    bool Fixed(int i) => pinned[i] || Frozen(i);

    internal void Freeze(int i,bool value)
    {
        if (frozen[i]==value || torn[i]) return;
        frozen[i]=value;
        previous[i]=positions[i];
        Hidden+=value ? 1 : -1;
        MaterialVersion++;
    }

    internal bool Moving(float threshold)
    {
        for (int i=0;i<Count;i++)
            if (!torn[i] && !Fixed(i) && (positions[i]-previous[i]).sqrMagnitude>threshold*threshold) return true;
        return false;
    }

    ClothSimulation(int n, ClothSimulation pattern = null)
    {
        materials = new MatDef[n];
        volumes = pattern?.volumes ?? new float[n];
        sizes = pattern?.sizes ?? new float[n];
        contacts = new Vector3[n];
        positions = new Vector3[n]; previous = new Vector3[n]; pins = new Vector3[n]; rest = pattern?.rest ?? new Vector3[n];
        pinned = new bool[n]; torn = new bool[n]; loads = new float[n];
        current = new Vector3[n]; buoyancy = new float[n]; drag = new float[n];
        neighbors = pattern?.neighbors ?? new List<int>[n];
    }

    // Копируем только из нетронутого шаблона. Соседство и размеры неизменны,
    // но натяжение связей, разрывы, крепления и материалы принадлежат секции.
    internal ClothSimulation(ClothSimulation pattern, Vector3 offset) : this(pattern.Count, pattern)
    {
        origin = offset;
        initialRotation = pattern.initialRotation;
        MaxSize = pattern.MaxSize;
        dimensions = pattern.dimensions;
        links = (Link[])pattern.links.Clone();
        pattern.materials.CopyTo(materials,0);
        pattern.pinned.CopyTo(pinned,0);
        rest.CopyTo(positions,0);
        rest.CopyTo(previous,0);
        rest.CopyTo(pins,0);
    }

    // Один ряд с двумя креплениями. Соседи известны заранее, поэтому
    // ни поиск по пространственным корзинам, ни промежуточная модель не нужны.
    internal static ClothSimulation Cable(Vector3 start,Vector3 end,float sag,float unit,MatDef material)
    {
        float size=unit/BlockModel.ClothDefinition.MaterialDivisions(material);
        // Шаг вдоль провисающей нити, независимо от сечения. На стыке
        // сегментов один общий узел, включая зажимы на концах пролёта.
        const int samples=64;
        Span<float> arc=stackalloc float[samples+1];
        arc[0]=0;
        Vector3 Point(float t) => (end-start)*t+Vector3.down*(4*sag*t*(1-t));
        for (int i=1;i<=samples;i++)
            arc[i]=arc[i-1]+Vector3.Distance(Point((i-1f)/samples),Point((float)i/samples));
        float distance=arc[samples];
        if (distance<=0 || unit<=0 || distance/unit>=BlockModel.ClothDefinition.Limit)
            throw new ArgumentOutOfRangeException(nameof(end));
        int segments=ClothSegment.CountForLength(distance/unit);
        var points=new Vector3[segments+1];
        int k=1;
        for (int i=1;i<segments;i++)
        {
            float target=distance*i/segments;
            while (k<samples && arc[k]<target) k++;
            points[i]=Point((k-1+Mathf.InverseLerp(arc[k-1],arc[k],target))/samples);
        }
        points[segments]=end-start;
        return new ClothSimulation(points,material,start,size);
    }

    ClothSimulation(Vector3[] points,MatDef material,Vector3 start,float size) : this(points.Length)
    {
        origin=start;
        MaxSize=size;
        frozen=new bool[Count];
        tension=new Tension[Count];
        links=new Link[2*Count-3];
        for (int i=0;i<Count;i++)
        {
            materials[i]=material;
            sizes[i]=size;
            rest[i]=Vector3.right*i;
            positions[i]=previous[i]=pins[i]=points[i];
            neighbors[i]=new List<int>(2);
            if (i==0) continue;
            neighbors[i-1].Add(i-1);
            neighbors[i].Add(i-1);
            links[i-1]=new Link { a=i-1,b=i,length=Vector3.Distance(positions[i],positions[i-1]),
                stiffness=1,parentA=-1,parentB=-1 };
            float halfVolume=links[i-1].length*size*size*.5f;
            volumes[i-1]+=halfVolume;
            volumes[i]+=halfVolume;
            if (i<2) continue;
            links[Count+i-3]=new Link { a=i-2,b=i,length=Vector3.Distance(positions[i],positions[i-2]),
                stiffness=.2f,parentA=i-2,parentB=i-1 };
        }
        pinned[0]=pinned[Count-1]=true;
    }

    internal ClothSimulation(BlockModel.ClothDefinition pattern, List<BlockModel.Block> blocks, MatDef[] mats,
        float unit, Quaternion rotation, Vector3 offset)
        : this(pattern, blocks, mats, ClothSegment.Pack(pattern,blocks,mats),unit,rotation,offset) { }

    ClothSimulation(BlockModel.ClothDefinition pattern, List<BlockModel.Block> blocks, MatDef[] mats,
        List<ClothSegment> segments, float unit, Quaternion rotation, Vector3 offset) : this(segments.Count)
    {
        origin=offset;
        initialRotation=rotation;
        int n = segments.Count;
        dimensions = new Vector3[n];
        var constraints = new List<Link>();
        Vector3 u = BlockModel.Axis(pattern.widthAxis), v = BlockModel.Axis(pattern.downAxis);
        float Top(Bounds box) => Vector3.Dot(v,box.center) - Mathf.Abs(Vector3.Dot(v,box.extents));
        float top = float.PositiveInfinity;
        float bin = 0;
        for (int i = 0; i < n; i++)
        {
            var segment = segments[i];
            var box = segment.box;
            bin = Mathf.Max(bin,Mathf.Max(box.size.x,Mathf.Max(box.size.y,box.size.z)));
            top = Mathf.Min(top, Top(box));
            int source = segment.source;
            materials[i] = mats[source];
            sizes[i] = blocks[source].Size * unit;
            MaxSize = Mathf.Max(MaxSize,sizes[i]);
            var size = dimensions[i] = box.size * unit;
            volumes[i] = size.x * size.y * size.z;
            rest[i] = positions[i] = previous[i] = pins[i] = rotation * box.center * unit;
            neighbors[i] = new List<int>(6);
        }
        int left = -1, right = -1;
        var buckets = new Dictionary<Vector3Int,List<int>>();
        for (int i = 0; i < n; i++)
        {
            var b = segments[i];
            var center = b.box.center;
            if (pattern.pins == BlockModel.ClothPins.Selected) pinned[i] = blocks[b.source].clothPin;
            else if (Top(b.box) <= top + .00001f)
            {
                pinned[i] = pattern.pins == BlockModel.ClothPins.TopEdge;
                if (left < 0 || Vector3.Dot(u,center - segments[left].box.center) < 0) left = i;
                if (right < 0 || Vector3.Dot(u,center - segments[right].box.center) > 0) right = i;
            }
            var key = Vector3Int.FloorToInt(center / (bin * 1.001f));
            for (int x=-1; x<=1; x++)
            for (int y=-1; y<=1; y++)
            for (int z=-1; z<=1; z++)
            {
                if (!buckets.TryGetValue(key + new Vector3Int(x,y,z), out var list)) continue;
                foreach (int j in list)
                {
                    if (!b.Touches(segments[j])) continue;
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

    // У провода геометрия принадлежит связи, у полотна — самому узлу.
    internal int SegmentCount => IsCable ? Count-1 : Count;
    internal bool Visible(int i) => IsCable ? !Cut(i) && !(frozen[i] && frozen[i+1]) : !torn[i];

    // Быстрый отсев до расчёта поворота. У провода отсчёт от начала связи.
    internal float ReachSquared(int i) => IsCable
        ? (positions[i+1]-positions[i]).sqrMagnitude + sizes[i]*sizes[i]*.5f
        : dimensions[i].sqrMagnitude*.25f;

    internal void Segment(int i, out Vector3 center, out Quaternion rotation, out Vector3 size)
    {
        if (IsCable)
        {
            Vector3 axis = positions[i+1] - positions[i];
            center = origin + positions[i] + axis*.5f;
            rotation = axis.sqrMagnitude > 1e-12f ? Quaternion.FromToRotation(Vector3.right,axis) : Quaternion.identity;
            size = new Vector3(axis.magnitude,sizes[i],sizes[i]);
            return;
        }
        center = Position(i);
        rotation = Rotation(i);
        size = dimensions[i];
    }

    // Только для исходной формы. Убираем полностью закрытые торцы.
    // Боковая грань длинного сегмента может быть закрыта лишь частично.
    internal int CoveredFaces(int i)
    {
        int mask = 0;
        var inverse = Quaternion.Inverse(initialRotation);
        foreach (int edge in neighbors[i])
        {
            ref var link = ref links[edge];
            int j = link.a == i ? link.b : link.a;
            var delta = inverse * (rest[j]-rest[i]);
            var reach = (dimensions[i]+dimensions[j])*.5f;
            float tolerance = sizes[i]*.001f;
            for (int axis=0; axis<3; axis++)
            {
                if (Mathf.Abs(Mathf.Abs(delta[axis])-reach[axis]) > tolerance) continue;
                int u = (axis+1)%3, v = (axis+2)%3;
                if (Mathf.Abs(delta[u])+dimensions[i][u] > reach[u]+tolerance ||
                    Mathf.Abs(delta[v])+dimensions[i][v] > reach[v]+tolerance) continue;
                mask |= 1 << (axis*2 + (delta[axis] < 0 ? 1 : 0));
            }
        }
        return mask;
    }

    internal void Sever(int i)
    {
        if (!IsCable) { Tear(i); return; }
        if (Cut(i)) return;
        Break(ref links[i]);
        if (i == 0 || Cut(i-1)) Tear(i);
        if (i+1 == Count-1 || Cut(i+1)) Tear(i+1);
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
                return Quaternion.LookRotation(p,moved) * Quaternion.Inverse(Quaternion.LookRotation(r,first)) * initialRotation;
        }
        return first == Vector3.zero ? initialRotation : Quaternion.FromToRotation(first,moved)*initialRotation;
    }

    internal void Separate(int i, ClothSimulation other, int j, float distance)
    {
        Vector3 delta = Position(i) - other.Position(j);
        if (delta.sqrMagnitude >= distance * distance) return;
        float a = Fixed(i) ? 0 : 1 / Mass(i);
        float b = other.Fixed(j) ? 0 : 1 / other.Mass(j);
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
        supportDirty = true;
        if (value) pins[i] = positions[i];
        previous[i] = positions[i];
    }

    // Обычная итерация ткани передаёт поправку от опоры лишь на несколько
    // соседей. У провода сотни узлов, но каждая связь зависит всего от двух
    // соседних. Прямой и обратный ход решают всю цепь за O(n) на подшаг.
    void SolveCable(float dt)
    {
        for (int i=0;i<Count-1;i++)
        {
            ref var row=ref tension[i];
            row.axis=default;
            row.value=row.lower=0;
            row.diagonal=1;
            float left=stepNodes[i].inverseMass,right=stepNodes[i+1].inverseMass;
            if (left+right==0 || Cut(i)) continue;
            ref var link=ref links[i];
            var delta=positions[i+1]-positions[i];
            float length=delta.magnitude;
            if (length<1e-6f) continue;
            if (Overloaded(ref link,length,dt)) continue;
            row.axis=delta/length;
            // Малая податливость сохраняет решение для прямого участка между двумя зажимами.
            row.diagonal=(left+right)*1.00001f;
            row.value=(length-link.length)*Mathf.Min(stepNodes[i].stiffness,stepNodes[i+1].stiffness);
            if (i==0 || left==0) continue;
            ref var prev=ref tension[i-1];
            float shared=-left*Vector3.Dot(prev.axis,row.axis);
            row.lower=shared/prev.diagonal;
            row.diagonal=Mathf.Max(row.diagonal*.00001f,row.diagonal-row.lower*shared);
            row.value-=row.lower*prev.value;
        }
        for (int i=Count-2;i>=0;i--)
        {
            ref var row=ref tension[i];
            ref var next=ref tension[i+1];
            row.value=row.value/row.diagonal-next.lower*next.value;
            row.weight=Mathf.Max(0,row.value)/links[i].length;
        }
        // Учитываем поворот натянутых отрезков при смещении соседей.
        // Явная поправка на длинном пролёте усиливает мелкие поперечные волны.
        float leftWeight=0;
        Vector3 leftForce=default;
        for (int i=0;i<Count;i++)
        {
            ref var row=ref tension[i];
            float inverseMass=stepNodes[i].inverseMass;
            float a=leftWeight*inverseMass, b=row.weight*inverseMass;
            var force=row.axis*row.value;
            float diagonal=1+a+b;
            row.shift=(force-leftForce)*inverseMass;
            if (i>0)
            {
                diagonal-=a*tension[i-1].lower;
                row.shift+=a*tension[i-1].shift;
            }
            row.lower=b/diagonal;
            row.shift/=diagonal;
            leftForce=force;
            leftWeight=row.weight;
        }
        for (int i=Count-1;i>=0;i--)
        {
            ref var row=ref tension[i];
            if (i+1<Count) row.shift+=row.lower*tension[i+1].shift;
            positions[i]+=row.shift;
        }
    }

    bool Overloaded(ref Link link,float length,float dt)
    {
        // Однократный пик при ударе и расправлении складки не рвёт волокно.
        float limit=1+Mathf.Min(stepNodes[link.a].stretch,stepNodes[link.b].stretch);
        float restLength=link.length;
        // На ребре вокселя контакт раздвигает два кубика. Для провода
        // проверяем растяжение на участке по обе стороны от перегиба.
        if (IsCable && length>restLength*limit)
        {
            for (int i=link.a-1;i<=link.a+1;i+=2)
            {
                if ((uint)i>=Count-1 || Cut(i)) continue;
                restLength+=links[i].length;
                length+=Vector3.Distance(positions[i],positions[i+1]);
            }
        }
        bool stretched=length>restLength*limit;
        link.overload=stretched ? link.overload+dt : 0;
        if (link.overload<(IsCable ? .08f : .02f)) return false;
        Break(ref link);
        return true;
    }

    void Break(ref Link link)
    {
        link.broken=true;
        supportDirty=true;
        BrokenLinks++;
        if (IsCable) MaterialVersion++;
    }

    void PrepareNodes(int lo,int hi,float h,Vector3 acceleration,Vector3 wind,bool collision,Func<Vector3,float,float> freeRadius)
    {
        for (int i=lo; i<hi; i++)
        {
            stepNodes[i].missing=(byte)(torn[i]?1:0);
            stepNodes[i].inverseMass = Fixed(i) || torn[i] ? 0 : 1/Mass(i);
            stepNodes[i].stiffness = Stiffness(i);
            stepNodes[i].stretch = Stretch(i);
            float sail = materials[i]?.kind == MatKind.Cloth ? Mathf.Max(0,materials[i].clothSail) : 1;
            Vector3 force = acceleration * (1f - buoyancy[i]) + wind * (sail / Density(i));
            stepNodes[i].forceStep = (force + current[i] * drag[i]) * (h*h);
            stepNodes[i].resistance = 1f + drag[i] * h;
            stepNodes[i].freeSquared = 0;
            // У длинного элемента проверяем края, чтобы нижний конец не уходил в пол.
            if (!IsCable && collision && stepNodes[i].inverseMass > 0)
            {
                var axis = dimensions[i] - Vector3.one*sizes[i];
                stepNodes[i].tip = axis.sqrMagnitude > sizes[i]*sizes[i]*.01f ? Rotation(i)*axis*.5f : default;
                if (freeRadius != null)
                {
                    stepNodes[i].start = positions[i];
                    float radius = freeRadius(Position(i),stepNodes[i].tip.magnitude + sizes[i]*.5f);
                    stepNodes[i].freeSquared = radius*radius;
                }
            }
        }
    }

    // Держим захваченные аргументы вне обычного последовательного Step.
    void PrepareParallel(int workers,float h,Vector3 acceleration,Vector3 wind,bool collision,Func<Vector3,float,float> freeRadius)
    {
        int ranges=Math.Min(workers,Count/64);
        Parallel.For(0,ranges,i=>PrepareNodes(i*Count/ranges,(i+1)*Count/ranges,h,
            acceleration,wind,collision,freeRadius));
    }

    // collision возвращает исправленную позицию частицы.
    public void Step(float dt, Vector3 acceleration, int iterations,
        Func<Vector3, Vector3, Vector3> collision = null, Vector3 wind = default, Func<int, Vector3, Vector3, Vector3> voxelCollision = null,
        Func<Vector3, float, float> freeRadius = null, int nodeWorkers = 1)
    {
        if (dt <= 0f) return;
        // Сначала развести складки, чтобы в конце шага земля осталась
        // последним ограничением и кубы не выталкивались сквозь пол.
        ResolveContacts();
        // Масса и материал постоянны на всех подшагах и общие для всех связей узла.
        int steps = Mathf.Clamp(iterations,1,16);
        float h = dt / steps;
        stepNodes ??= new StepNode[Count];
        // Позиции, соседство, тела и сетка неизменны до окончания подготовки.
        // Только для одного большого полотна. Внешний Parallel.For не вкладываем.
        bool batch=nodeWorkers>1 && Count>=192 && !IsCable;
        int workers=batch ? ParallelSwitch.FrameWorkers(nodeWorkers) : 1;
        if(batch)PerfStats.clothBatches++;
        if(workers>1)PrepareParallel(workers,h,acceleration,wind,voxelCollision!=null,freeRadius);
        else PrepareNodes(0,Count,h,acceleration,wind,voxelCollision!=null,freeRadius);
        // Делим шаг по времени, чтобы вес длинной шторы не рвал верхние связи
        // до того, как ограничения успеют передать нагрузку соседям.
        float damping = Mathf.Pow(IsCable ? .96f : materials[0]?.clothHole>0 ? .95f : .995f,1f/steps);
        // NativeArray создаём только на главном потоке и на один шаг.
        // Связи остаются в рабочем буфере между итерациями. Коллизии меняют
        // позиции, поэтому перед каждым проходом синхронизируем только их.
        using var nativeNodes=batch ? new NativeArray<StepNode>(stepNodes,Allocator.TempJob) : default;
        using var nativeLinks=batch ? new NativeArray<Link>(links,Allocator.TempJob) : default;
        using var nativePoints=batch ? new NativeArray<Vector3>(Count,Allocator.TempJob,NativeArrayOptions.UninitializedMemory) : default;
        using var breaks=batch ? new NativeArray<int>(1,Allocator.TempJob) : default;
        for (int pass = 0; pass < steps; pass++)
        {
            Integrate(damping, pass == 0 ? 1f/steps : 1);
            if (IsCable) SolveCable(h);
            int broken;
            bool damaged=Holes!=0 || BrokenLinks!=0;
            if(batch)
            {
                nativePoints.CopyFrom(positions);
                new LinkPass { nodes=nativeNodes, links=nativeLinks, points=nativePoints,
                    h=h, damaged=damaged, breaks=breaks }.Run();
                nativePoints.CopyTo(positions);
                broken=breaks[0];
            }
            else broken=SolveLinks(links,stepNodes,positions,IsCable ? Count-1 : 0,h,damaged);
            if(broken>0) { supportDirty=true; BrokenLinks+=broken; }
            if (collision == null && voxelCollision == null) continue;
            for (int i = 0; i < Count; i++)
            {
                if (torn[i] || Fixed(i)) continue;
                // Начало отрезка уже проверено на предыдущем подшаге. Как только
                // центр вышел из свободной области, проверяем и весь дальнейший путь.
                ref var node = ref stepNodes[i];
                if (node.freeSquared > 0)
                {
                    if ((positions[i]-node.start).sqrMagnitude < node.freeSquared) continue;
                    node.freeSquared = 0;
                }
                Vector3 p = Position(i), old = previous[i]+origin;
                Vector3 projected;
                var tip = stepNodes[i].tip;
                if (voxelCollision == null) projected = collision(p,old);
                else if (tip == Vector3.zero) projected = voxelCollision(i,p,old);
                else
                {
                    projected = p + (voxelCollision(i,p-tip,old-tip) - (p-tip));
                    projected += voxelCollision(i,projected+tip,old+tip) - (projected+tip);
                }
                Vector3 shift = projected - p;
                if (shift.sqrMagnitude < 1e-12f) continue;
                Vector3 normal = shift.normalized, velocity = positions[i] - previous[i];
                velocity -= normal * Mathf.Min(0f, Vector3.Dot(velocity, normal));
                positions[i] = projected-origin;
                previous[i] = positions[i] - velocity * .65f;
            }
        }

        if(batch)nativeLinks.CopyTo(links);
        for (int i=0; i<Count; i++)
            previous[i] = positions[i] - (positions[i] - previous[i])*steps;
    }

    // Проходим связи в исходном порядке. До первого разрыва нет смысла
    // проверять оба узла и две родительские связи у каждой диагонали.
    [BurstCompile(FloatMode=FloatMode.Strict)]
    struct LinkPass : IJob
    {
        public NativeArray<Link> links;
        public NativeArray<StepNode> nodes;
        public NativeArray<Vector3> points;
        public NativeArray<int> breaks;
        public float h;
        public bool damaged;
        public void Execute() => breaks[0]=SolveLinks(links.AsSpan(),nodes.AsSpan(),points.AsSpan(),0,h,damaged);
    }

    static bool Cut(Span<Link> links, Span<StepNode> nodes, int i)
    {
        ref var l=ref links[i];
        return l.broken || nodes[l.a].missing!=0 || nodes[l.b].missing!=0;
    }

    static int SolveLinks(Span<Link> links,Span<StepNode> stepNodes,Span<Vector3> positions,int start,float h,bool damaged)
    {
        int broken=0;
        for(int k=start;k<links.Length;k++)
        {
            ref var link=ref links[k];
            if(damaged && (Cut(links,stepNodes,k) || link.parentA>=0 && (Cut(links,stepNodes,link.parentA) || Cut(links,stepNodes,link.parentB)))) continue;
            ref var a=ref stepNodes[link.a];
            ref var b=ref stepNodes[link.b];
            float wa=a.inverseMass, wb=b.inverseMass;
            if(wa+wb==0) continue;
            ref var p=ref positions[link.a];
            ref var q=ref positions[link.b];
            float x=q.x-p.x, y=q.y-p.y, z=q.z-p.z;
            float length=Mathf.Sqrt(x*x+y*y+z*z);
            if(length<1e-6f) continue;
            // Основные связи троса уже прошли SolveCable. Здесь проверяем
            // только полотно, вспомогательные связи собственного разрыва не имеют.
            if(link.parentA<0)
            {
                float limit=1+Mathf.Min(a.stretch,b.stretch);
                link.overload=length>link.length*limit ? link.overload+h : 0;
                if(link.overload>=.02f)
                {
                    link.broken=true;
                    broken++;
                    damaged=true;
                    continue;
                }
            }
            // Сохраняем порядок умножений исходной векторной формулы.
            float stiffness=Mathf.Min(a.stiffness,b.stiffness);
            float scale=(length-link.length)/length*link.stiffness/(wa+wb);
            x=x*stiffness*scale; y=y*stiffness*scale; z=z*stiffness*scale;
            p.x+=x*wa; p.y+=y*wa; p.z+=z*wa;
            q.x-=x*wb; q.y-=y*wb; q.z-=z*wb;
        }
        return broken;
    }

    void Integrate(float damping, float velocityScale)
    {
        float velocity=damping*velocityScale;
        for (int i = 0; i < Count; i++)
        {
            if (torn[i]) continue;
            if (Frozen(i)) continue;
            if (pinned[i]) { positions[i] = previous[i] = pins[i]; continue; }
            Vector3 p = positions[i];
            // Сохраняем исходный порядок операций при масштабировании скорости:
            // малые различия в округлении накапливаются при провисании сетки.
            ref var node=ref stepNodes[i];
            ref var last=ref previous[i];
            positions[i]=new Vector3(
                p.x+((p.x-last.x)*velocity+node.forceStep.x)/node.resistance,
                p.y+((p.y-last.y)*velocity+node.forceStep.y)/node.resistance,
                p.z+((p.z-last.z)*velocity+node.forceStep.z)/node.resistance);
            previous[i] = p;
        }
    }
}
