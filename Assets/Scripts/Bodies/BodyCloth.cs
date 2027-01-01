using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public partial class BodyManager
{
    [Range(2, 32)] public int clothWidth = 9;
    [Range(2, 48)] public int clothHeight = 11;
    [Range(1, 16)] public int clothIterations = 6;
    [Min(0)] public int maxClothSheets = 8;
    [Tooltip("Удалять части ткани и рабицы, потерявшие связь со всеми креплениями. Провода остаются.")]
    public bool removeDetachedCloth = true;
    [Tooltip("Секунды симуляции до удаления. При нуле обрывки исчезают сразу.")]
    [Range(0, 10)] public float detachedClothLifetime = .8f;
    public Vector3 clothWind = new Vector3(.3f, 0f, .15f);
    public Material clothMaterial;

    sealed class ClothSheet
    {
        public ClothSimulation simulation;
        public Vector3Int[] anchors;
        public GameObject go;
        public Mesh mesh;
        public bool sharedMesh, meshDirty;
        public readonly List<(Body body, Vector3 position, Quaternion rotation, int shape)> supports = new();
        public Bounds bounds;
        public Vector3 origin;
        public readonly ClothSurface surface = new ClothSurface();
        public Material[] materials = System.Array.Empty<Material>();
        public MeshRenderer renderer;
        public Material template;
        public Texture2D condition;
        public Color32[] pixels;
        public int iterations;
        public System.Func<int, Vector3, Vector3, Vector3> project;
        public System.Func<Vector3, float, float> freeRadius;
        public Bounds region;
        public readonly List<int> nearby = new();
        public readonly List<(int body, Vector3 force, Vector3 point)> impulses = new();
        public LiquidMix[] water;
        public float? waterVolume = 0;
        public float[] heat;
        public byte[] contentState, fabricState;
        public float reactionTime;
        public int tick,contactCheck;
        public float windScale;
        public bool sleeping, fence, inWindow;
        public bool rigid, falling, resumeNeeded;
        public BoxCollider rigidBox;
        public Rigidbody rigidBody;
        public int rigidHoles;
        public Vector3 storedSpeed;
        public bool net;
        public int railY;
        public Color? curtain;
        public bool Fixture => fence || curtain.HasValue;
        public System.Action unloadIntact;
        public int[] pinnedEdge;
        public Vector3[] netSample;
        public float quietTime;
        public int windowVersion=-1;
        public Vector2Int sleepMin,sleepMax;
    }

    readonly List<ClothSheet> clothSheets = new List<ClothSheet>();
    Material sheetMaterial;

    bool ClothLimitReached()
    {
        int count=0;
        foreach (var sheet in clothSheets)
            if (!sheet.simulation.IsCable && !sheet.Fixture && sheet.simulation.Holes < sheet.simulation.Count) count++;
        return count>=maxClothSheets;
    }

    Material GetClothMaterial()
    {
        if (sheetMaterial != null) return sheetMaterial;
        var shader = Resources.Load<Shader>("VoxelLiquid");
        if (!shader) return null;
        sheetMaterial = clothMaterial && clothMaterial.shader == shader ? new Material(clothMaterial) : new Material(shader);
        return sheetMaterial;
    }

    // Верхний край крепится к открытым граням клеток. Потерянные крепления освобождаются.
    public bool TryHangCloth(Vector3Int centerCell, Vector3Int outward, MatDef fabric=null)
    {
        if (w == null || wc == null || isSol == null || ClothLimitReached() ||
            outward.y != 0 || Mathf.Abs(outward.x) + Mathf.Abs(outward.z) != 1) return false;
        fabric ??= wc.library?.materials.Find(m => m.kind == MatKind.Cloth);
        if (fabric == null) return false;
        var pattern = new BlockModel.ClothDefinition { materialId = fabric.id, iterations = clothIterations };
        int d = pattern.Divisions(fabric);
        pattern.width = Mathf.Clamp(clothWidth,2,32)/(float)d;
        pattern.height = Mathf.Clamp(clothHeight,2,48)/(float)d;
        if (fabric.id==ChainLink.Id && fabric.clothHole>0)
        {
            var net=ChainLink.Generate(pattern,fabric,out var turn);
            if (turn!=Quaternion.identity) pattern.pins=BlockModel.ClothPins.Selected;
            return HangVoxels(pattern,net,centerCell,outward,fabric,turn);
        }
        return HangVoxels(pattern,null,centerCell,outward,fabric,Quaternion.identity);
    }

    void AddClothSheet(ClothSimulation sim, Vector3Int[] anchors, Vector3 corner,
        int iterations, float windScale, Material material, System.Action unloadIntact=null, Color? curtain=null, NetPattern net=null,CurtainPattern drape=null)
    {
        var sheet = new ClothSheet
        {
            simulation = sim, anchors = anchors, origin = corner,
            iterations = Mathf.Clamp(iterations, 1, 16), windScale = Mathf.Max(0f, windScale),
            template = material,
            go = new GameObject(sim.IsCable ? "Провод" : curtain.HasValue ? "Штора" : unloadIntact!=null ? "Рабица" : "Cloth"),
            sleeping=sim.IsCable || unloadIntact!=null, fence=unloadIntact!=null && !curtain.HasValue,
            net=net!=null || (!sim.IsCable && sim.Material(0).id==ChainLink.Id),
            railY=Mathf.RoundToInt(corner.y/wc.voxelSize),
            curtain=curtain, unloadIntact=unloadIntact
        };
        if (!sim.IsCable)
        {
            var edge=new List<int>();
            for (int i=0;i<sim.Count;i++) if (sim.IsPinned(i)) edge.Add(i);
            sheet.pinnedEdge=edge.ToArray();
        }
        sheet.project = (index, position, previous) => CollideCloth(position, previous,
            sim.Size(index)*.5f / wc.voxelSize, sim.Mass(index)*massScale / sheet.iterations, sheet);
        sheet.freeRadius = (center, reach) => FreeRadius(sheet, center, reach);
        sheet.water = new LiquidMix[sim.Count];
        sheet.heat = new float[sim.Count];
        sheet.contentState = new byte[sim.Count];
        sheet.fabricState = new byte[sim.Count];
        sheet.go.transform.position = corner;
        var filter = sheet.go.AddComponent<MeshFilter>();
        sheet.renderer = sheet.go.AddComponent<MeshRenderer>();
        if (net != null || drape != null)
        {
            // До первого движения или намокания экземпляру достаточно
            // общей сетки и сухого материала нужного цвета.
            sheet.sharedMesh = true;
            sheet.renderer.sharedMaterial = net!=null ? net.material : drape.MaterialFor(material,curtain.Value);
            sheet.mesh = net!=null ? net.mesh : drape.mesh;
            sheet.bounds = sheet.mesh.bounds;
            filter.sharedMesh = sheet.mesh;
        }
        else
        {
            CreateClothMesh(sheet);
            if (!sim.IsCable || CableInWindow(sheet,true)) UpdateClothSurface(sheet);
        }
        clothSheets.Add(sheet);
        netsDirty |= sheet.net;
    }

    static void CreateClothMesh(ClothSheet sheet)
    {
        int count = sheet.simulation.Count;
        sheet.sharedMesh = false;
        sheet.mesh = new Mesh { name = "Cloth" };
        sheet.mesh.MarkDynamic();
        sheet.go.GetComponent<MeshFilter>().sharedMesh = sheet.mesh;
        sheet.condition = new Texture2D(ClothSurface.StateWidth, (count+ClothSurface.StateWidth-1)/ClothSurface.StateWidth, TextureFormat.RGBA32, false, true)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        sheet.pixels = new Color32[sheet.condition.width * sheet.condition.height];
    }

    static void ApplyClothMaterial(Material m, MatDef fabric)
    {
        VoxelRenderer.ApplySurface(m, fabric, fabric.color, 0);
        m.SetVector("_Fabric",new Vector4(1, fabric.colorVariation,fabric.id==ChainLink.Id ? 1 : 0,0));
    }

    // Между кадрами может пройти несколько шагов PhysX. Для контактов нужны
    // свежие габариты, а вершины, материалы и влажность достаточно обновить один раз.
    void LateUpdate()
    {
        foreach (var sheet in clothSheets)
            if (sheet.meshDirty && sheet.go && sheet.renderer.enabled) UpdateClothSurface(sheet);
    }

    static void UpdateClothBounds(ClothSheet sheet)
    {
        var sim = sheet.simulation;
        var lo = Vector3.one * float.MaxValue;
        var hi = Vector3.one * float.MinValue;
        for (int i=0; i<sim.SegmentCount; i++)
        {
            if (!sim.Visible(i)) continue;
            var center = sim.Position(i) - sheet.origin;
            var extent = Vector3.one * Mathf.Sqrt(sim.ReachSquared(i));
            lo = Vector3.Min(lo,center-extent);
            hi = Vector3.Max(hi,center+extent);
        }
        if (hi.x>=lo.x) sheet.bounds.SetMinMax(lo,hi);
        sheet.meshDirty = true;
    }

    void UpdateClothSurface(ClothSheet sheet)
    {
        sheet.meshDirty = false;
        var sim = sheet.simulation;
        // После первого движения секция получает собственную геометрию и текстуру.
        if (sheet.sharedMesh) CreateClothMesh(sheet);
        sheet.surface.Prepare(sheet.mesh,sim,sheet.origin);
        sheet.surface.Upload(sheet.mesh);
        sheet.bounds = sheet.mesh.bounds;
        netsDirty |= sheet.net;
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
        for (int i=0; i<sheet.materials.Length; i++)
        {
            var fabric=sheet.surface.Materials[i];
            ApplyClothMaterial(sheet.materials[i],fabric);
            if (sheet.curtain is Color color && fabric.kind==MatKind.Cloth)
                sheet.materials[i].SetColor("_BaseColor",color);
        }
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
    Vector3 ProjectClothGrid(Vector3 p, Vector3 old, Body body, float contactRadius)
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

    // Один снимок PhysX на весь шаг. Во время расчёта читаем только
    // координаты, размеры и воксели. Импульсы возвращаем на главном потоке.
    struct ClothBody
    {
        public Body body;
        public Vector3 position;
        public Quaternion rotation, inverse;
        public Bounds bounds;
        public bool sleeping, kinematic;
    }
    ClothBody[] clothBodies = System.Array.Empty<ClothBody>();
    int clothBodyCount;
    float clothFixedTime;

    void CaptureClothBodies()
    {
        clothFixedTime = Time.fixedDeltaTime;
        if (clothBodies.Length < bodies.Count) System.Array.Resize(ref clothBodies, bodies.Count * 2);
        int count = 0;
        foreach (var b in bodies)
        {
            if (!b.go) continue;
            ref var item = ref clothBodies[count++];
            item.body = b;
            item.position = b.rb.position;
            item.rotation = b.rb.rotation;
            item.inverse = Quaternion.Inverse(item.rotation);
            item.bounds = new Bounds(item.position, BodyExtents(b, item.rotation) * 2f);
            item.sleeping = b.rb.IsSleeping();
            item.kinematic = b.rb.isKinematic;
        }
        if (count < clothBodyCount) System.Array.Clear(clothBodies, count, clothBodyCount-count);
        clothBodyCount = count;
    }

    // Мир неподвижен между JoinSimulation и концом шага. Проверяем сразу
    // объём, в котором оба конца сегмента могут двигаться без столкновений.
    float FreeRadius(ClothSheet sheet, Vector3 center, float reach)
    {
        float vs = wc.voxelSize;
        float reserve = vs * .2f;
        float radius = reach + reserve + vs*.005f;
        var player = wc.Player;
        if (player != null && player.Bounds.SqrDistance(center) <= radius*radius) return 0;
        var extent = Vector3.one * radius;
        if (clothBodyCount != 0 && (!sheet.region.Contains(center-extent) || !sheet.region.Contains(center+extent)))
            return 0;
        foreach (int k in sheet.nearby)
            if (clothBodies[k].bounds.SqrDistance(center) <= radius*radius) return 0;
        var lo = Vector3Int.FloorToInt((center-extent)/vs);
        var hi = Vector3Int.FloorToInt((center+extent)/vs);
        for (int y=lo.y; y<=hi.y; y++)
        for (int z=lo.z; z<=hi.z; z++)
        for (int x=lo.x; x<=hi.x; x++)
            if (ClothSolid(null,x,y,z)) return 0;
        return reserve;
    }

    // Один отбор на полотно вместо опроса всех Rigidbody для каждого куба на каждом подшаге.
    void GatherClothBodies(ClothSheet sheet)
    {
        sheet.nearby.Clear();
        sheet.region = sheet.bounds;
        sheet.region.center += sheet.origin;
        sheet.region.Expand(2 * wc.voxelSize);
        float reach = sheet.simulation.MaxSize * .5f + wc.voxelSize;
        for (int k = 0; k < clothBodyCount; k++)
        {
            var box = clothBodies[k].bounds;
            box.Expand(2 * reach);
            if (sheet.region.Intersects(box)) sheet.nearby.Add(k);
        }
    }

    Vector3 CollideCloth(Vector3 p, Vector3 old, float contactRadius, float contactMass, ClothSheet sheet = null)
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
        // Быстрый узел может вылететь за запас у границы предыдущего кадра.
        bool localOnly = sheet != null && sheet.region.Contains(p) && (p-old).sqrMagnitude <= vs*vs;
        int count = localOnly ? sheet.nearby.Count : clothBodyCount;
        float reach = count==0 ? 0 : contactRadius*vs+(p-old).magnitude;
        for (int k = 0; k < count; k++)
        {
            int index = localOnly ? sheet.nearby[k] : k;
            ref var item = ref clothBodies[index];
            if (item.bounds.SqrDistance(p) > reach * reach) continue;
            var b = item.body;
            Vector3 offset = new Vector3(b.nx, b.ny, b.nz) * .5f;
            Vector3 local = item.inverse * (p - item.position) / b.vs + offset;
            Vector3 prev = item.inverse * (old - item.position) / b.vs + offset;
            Vector3 projected = ProjectClothGrid(local, prev, b, contactRadius);
            Vector3 shift = item.rotation * ((projected - local) * b.vs);
            if (shift.sqrMagnitude < 1e-12f) continue;
            if (!item.kinematic && contactMass > 0)
                sheet.impulses.Add((index, -Vector3.ClampMagnitude(shift / clothFixedTime, 3f) * contactMass, p));
            p += shift;
            reach=contactRadius*vs+(p-old).magnitude;
        }
        return ProjectClothGrid(p / vs, old / vs, null, contactRadius) * vs;
    }

    // Индекс общих контактов на один шаг, включая кубы одной модели.
    struct ClothNode
    {
        public Vector3Int cell;
        public int sheet, node, next;
        public float radius;
    }
    int[] clothBuckets = System.Array.Empty<int>();
    ClothNode[] clothNodes = System.Array.Empty<ClothNode>();

    void SeparateSheets()
    {
        int count = 0;
        float bin = 0;
        foreach (var sheet in clothSheets)
            if (!sheet.rigid && !sheet.sleeping && sheet.simulation.Holes < sheet.simulation.Count)
            {
                bin = Mathf.Max(bin, sheet.simulation.MaxSize);
                count += sheet.simulation.Count - sheet.simulation.Holes;
            }
        if (bin <= 0) return;
        // На узел приходится 27 поисков. Храним цепочки в плоском буфере,
        // нулевой индекс означает конец. Совпадения хеша сверяем по координатам.
        int capacity = Mathf.NextPowerOfTwo(count);
        if (clothNodes.Length <= capacity)
        {
            clothNodes = new ClothNode[capacity + 1];
            clothBuckets = new int[capacity * 4];
        }
        int mask = capacity * 4 - 1;
        System.Array.Clear(clothBuckets, 0, mask + 1);
        int Bucket(int x, int y, int z) => unchecked(x*73856093 ^ y*19349663 ^ z*83492791) & mask;
        int used = 0;
        for (int n = 0; n < clothSheets.Count; n++)
        {
            var sheet = clothSheets[n];
            if (!sheet.go || sheet.sleeping || sheet.rigid) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.Count; i++)
            {
                if (sim.Torn(i) || sim.Frozen(i)) continue;
                float radius = sim.Size(i)*.5f;
                var cell = Vector3Int.FloorToInt(sim.Position(i) / bin);
                for (int z = cell.z-1; z <= cell.z+1; z++)
                for (int y = cell.y-1; y <= cell.y+1; y++)
                for (int x = cell.x-1; x <= cell.x+1; x++)
                {
                    for (int k = clothBuckets[Bucket(x,y,z)]; k != 0; k = clothNodes[k].next)
                    {
                        ref var other = ref clothNodes[k];
                        if (other.cell.x != x || other.cell.y != y || other.cell.z != z) continue;
                        sim.Separate(i, clothSheets[other.sheet].simulation, other.node, radius + other.radius);
                    }
                }
                int bucket = Bucket(cell.x, cell.y, cell.z);
                clothNodes[++used] = new ClothNode { cell=cell, sheet=n, node=i, radius=radius, next=clothBuckets[bucket] };
                clothBuckets[bucket] = used;
            }
        }
    }

    readonly List<ClothSheet> movingSheets = new();
    readonly ParallelOptions clothOptions = new();
    System.Action<int> solveSheet;
    Vector3 clothGravity;
    float clothDt;

    readonly Dictionary<int,float> contactTotals = new();
    void ApplyClothImpulses(ClothSheet sheet, bool settled)
    {
        if (sheet.impulses.Count==0) return;
        if (settled)
        {
            contactTotals.Clear();
            foreach (var impulse in sheet.impulses)
            {
                contactTotals.TryGetValue(impulse.body, out float sum);
                contactTotals[impulse.body] = sum + impulse.force.magnitude;
            }
        }
        foreach (var impulse in sheet.impulses)
        {
            var rb = clothBodies[impulse.body].body.rb;
            if (settled && contactTotals[impulse.body] < rb.mass*.001f) continue;
            rb.AddForceAtPosition(impulse.force, impulse.point, ForceMode.Impulse);
        }
        sheet.impulses.Clear();
    }

    void SolveSheet(int index)
    {
        var sheet = movingSheets[index];
        var sim = sheet.simulation;
        sim.Step(clothDt, clothGravity, sheet.iterations, wind: clothWind * sheet.windScale,
            voxelCollision: sheet.project, freeRadius: sheet.freeRadius,
            nodeWorkers: movingSheets.Count==1 && SimulationManager.ParallelEnabled ? SimulationManager.ThreadCount() : 1);
        UpdateClothBounds(sheet);
    }

    // Форма неподвижной ткани сохраняется. Полностью оторванное полотно
    // перемещается как один бокс без вращения, включая адреса реакций и попаданий.
    void SyncRigidCloth(ClothSheet sheet)
    {
        if(!sheet.falling || !sheet.rigidBody)return;
        Vector3 position=sheet.rigidBody.position;
        if(position.Equals(sheet.origin))return;
        sheet.simulation.TranslateRigid(position-sheet.origin);
        sheet.origin=position;
        sheet.windowVersion=-1;
        netsDirty|=sheet.net;
    }

    void SetClothMode(ClothSheet sheet,bool rigid,float dt)
    {
        if(sheet.rigid==rigid)return;
        var sim=sheet.simulation;
        sheet.rigid=rigid;
        sheet.quietTime=0;
        if(rigid)
        {
            if(!sheet.rigidBox)sheet.rigidBox=sheet.go.AddComponent<BoxCollider>();
            sheet.rigidHoles=-1;
            if(!sheet.sleeping)
                foreach(int pin in sheet.pinnedEdge)
                    if(sim.IsPinned(pin)) { sim.ResumeCloth(Vector3.zero); break; }
            return;
        }
        SyncRigidCloth(sheet);
        Vector3 speed=sheet.falling ? sheet.rigidBody.linearVelocity : Vector3.zero;
        if(sheet.falling)sheet.rigidBody.isKinematic=true;
        sheet.falling=false;
        sheet.rigidBox.enabled=false;
        // Если за границей обзора остались вода, ожоги или потерянные
        // крепления, первый обычный шаг обновит и форму, и текстуру.
        if(sheet.resumeNeeded)WakeCloth(sheet);
        sheet.resumeNeeded=false;
        if(!sheet.sleeping)sim.ResumeCloth(speed*dt);
    }

    void RigidShape(ClothSheet sheet,float dt)
    {
        var sim=sheet.simulation;
        if(sheet.rigidHoles!=sim.Holes)
        {
            if(sim.Holes!=0 || sheet.rigidHoles>=0)UpdateClothBounds(sheet);
            sheet.rigidHoles=sim.Holes;
            sheet.rigidBox.enabled=sim.Holes<sim.Count;
            if(sim.Holes==sim.Count)return;
            sheet.rigidBox.center=sheet.bounds.center;
            sheet.rigidBox.size=Vector3.Max(sheet.bounds.size,Vector3.one*.001f);
            netsDirty|=sheet.net;
        }
        if(sheet.falling || sim.Holes==sim.Count)return;
        foreach(int pin in sheet.pinnedEdge)if(sim.IsPinned(pin))return;
        // Не создаём динамические тела у закреплённых штор.
        if(!sheet.rigidBody)sheet.rigidBody=sheet.go.AddComponent<Rigidbody>();
        var rb=sheet.rigidBody;
        rb.constraints=RigidbodyConstraints.FreezeRotation;
        rb.isKinematic=false;
        float mass=0;
        for(int i=0;i<sim.Count;i++)if(!sim.Torn(i))mass+=sim.Mass(i);
        rb.mass=Mathf.Max(.01f,mass*massScale);
        rb.linearVelocity=sim.MeanMotion()/Mathf.Max(dt,.001f);
        sheet.falling=true;
        WakeCloth(sheet);
    }

    void StepCloth(float dt, bool deferMesh=false)
    {
        if (clothSheets.Count == 0) return;
        CaptureClothBodies();
        bool useSight=wc.Player!=null && wc.Grid==w && wc.Sight.range>0 && !wc.Player.life.Dead;
        for (int n = clothSheets.Count - 1; n >= 0; n--)
        {
            var sheet = clothSheets[n];
            if (sheet.go == null) { DestroySheet(sheet); clothSheets.RemoveAt(n); continue; }
            var sim = sheet.simulation;
            int mounts=sheet.pinnedEdge?.Length ?? sheet.anchors.Length;
            for (int j = 0; j < mounts; j++)
            {
                int index=sheet.pinnedEdge != null ? sheet.pinnedEdge[j] : j;
                int x = sim.IsCable && j==1 ? sim.Count-1 : index;
                if (!sim.IsPinned(x)) continue;
                var p = sheet.anchors[index];
                if (!w.In(p.x, p.y, p.z))
                {
                    if (!sim.IsCable) { sim.SetPinned(x,false); WakeCloth(sheet); }
                    continue;
                }
                int i = w.Idx(p.x, p.y, p.z);
                if (w.chunkLoaded[w.ChunkOf(i)] && !isSol[w.g[i]])
                {
                    sim.SetPinned(x,false);
                    WakeCloth(sheet);
                }
            }
            if (sim.RemoveDetached(dt, removeDetachedCloth ? detachedClothLifetime : -1)) WakeCloth(sheet);
            if(!sim.IsCable)
            {
                SyncRigidCloth(sheet);
                var box=sheet.bounds;
                box.center+=sheet.origin;
                // Небольшой запас только при выходе, чтобы на границе обзора не дрожала форма.
                bool outside=useSight && !wc.Sight.Overlaps(box,sheet.rigid?0:wc.voxelSize);
                SetClothMode(sheet,outside,dt);
                if(sheet.rigid)RigidShape(sheet,dt);
            }
            if (sheet.sleeping && ClothContact(sheet)) WakeCloth(sheet);
        }
        if (dt > 0) SeparateSheets();
        // Жидкость и реакции записывают в общую сетку в прежнем порядке.
        // После этого каждое полотно меняет только собственные массивы.
        movingSheets.Clear();
        for (int n = clothSheets.Count - 1; n >= 0; n--)
        {
            var sheet = clothSheets[n];
            if (sheet.sleeping) continue;
            InteractCloth(sheet, dt);
            if(sheet.rigid)
            {
                sheet.resumeNeeded=true;
                if(sheet.rigidHoles!=sheet.simulation.Holes)RigidShape(sheet,dt);
                continue;
            }
            if (sheet.simulation.Holes == sheet.simulation.Count) continue;
            GatherClothBodies(sheet);
            if (sheet.sharedMesh) CreateClothMesh(sheet);
            if (sheet.curtain.HasValue) PerfStats.curtainSteps++;
            movingSheets.Add(sheet);
        }
        clothDt = dt;
        clothGravity = Physics.gravity;
        int threads = SimulationManager.ParallelEnabled ? SimulationManager.ThreadCount() : 1;
        if (threads > 1 && movingSheets.Count > 1)
        {
            clothOptions.MaxDegreeOfParallelism = System.Math.Min(threads, movingSheets.Count);
            Parallel.For(0, movingSheets.Count, clothOptions, solveSheet ??= SolveSheet);
        }
        else for (int i = 0; i < movingSheets.Count; i++) SolveSheet(i);
        movingSheets.Clear();

        for (int n = clothSheets.Count - 1; n >= 0; n--)
        {
            var sheet = clothSheets[n];
            if (sheet.sleeping) continue;
            var sim = sheet.simulation;
            // Порог для суммарного импульса, чтобы множество слабых ударов
            // по лёгкой детали не потерялось. В движении передаём все импульсы.
            bool settled = !sheet.falling && sheet.Fixture && sim.Holes < sim.Count &&
                (sheet.rigid ? (sheet.quietTime+=dt)>=.25f : NetSettled(sheet, dt));
            if (settled) RememberSupports(sheet);
            ApplyClothImpulses(sheet,settled);
            bool below = true;
            for (int i = 0; i < sim.Count; i++)
                if (sheet.water[i].Total > 0 || (!sim.Torn(i) && sim.Position(i).y >= killBelowY)) { below = false; break; }
            if (below) { DestroySheet(sheet); clothSheets.RemoveAt(n); continue; }
            // Все кубы удалены, но для возврата жидкости ещё нет места.
            if (sim.Holes == sim.Count) { sheet.renderer.enabled = false; continue; }
            if (sheet.Fixture) sheet.sleeping = settled;
            else if (sim.IsCable)
            {
                if (!CableInWindow(sheet,true)) continue;
                UpdateClothBounds(sheet);
                sheet.quietTime=sim.Moving(.1f*dt) ? 0 : sheet.quietTime+dt;
                sheet.sleeping=sheet.quietTime>=.5f;
            }
            netsDirty |= sheet.net;
            if (!deferMesh && (!sheet.rigid || sheet.meshDirty)) UpdateClothSurface(sheet);
        }
    }

    public static float ClothWater(VoxelWorld world)
    {
        var manager = Instance;
        if (!manager || manager.w != world) return 0;
        float volume = 0;
        foreach (var sheet in manager.clothSheets) volume += Volume(sheet);
        foreach (var sheet in manager.distantCloth) volume += Volume(sheet);
        return volume;

        // Содержимое спящих и выгруженных полотен не меняется между шагами.
        static float Volume(ClothSheet sheet)
        {
            if (sheet.waterVolume.HasValue) return sheet.waterVolume.Value;
            float sum = 0;
            foreach (var mix in sheet.water) sum += mix.Total;
            sheet.waterVolume = sum;
            return sum;
        }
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
        float vs = wc.voxelSize;
        return sheet.simulation.Volume(node)/(vs*vs*vs);
    }

    void ApplyVoxelResult(ClothSheet sheet, int i, StoredReaction.Outcome outcome)
    {
        var sim = sheet.simulation;
        if (outcome == StoredReaction.Outcome.Removed) sim.Tear(i);
        else if (outcome == StoredReaction.Outcome.Changed && Reactions.ResultMaterial != sim.Material(i).id)
        {
            sim.SetMaterial(i,wc.library.materials[Reactions.ResultMaterial]);
            sheet.meshDirty=true;
        }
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
        sheet.waterVolume = null;
        float frequency = Mathf.Max(1f, reg.StepsPerSecond);
        sheet.reactionTime += dt * frequency;
        int ticks = Mathf.FloorToInt(sheet.reactionTime);
        sheet.reactionTime -= ticks;
        sheet.tick += ticks;
        for (int i = 0; i < sim.Count; i++)
        {
            if (sim.Frozen(i) || (sim.Torn(i) && sheet.water[i].Count == 0)) continue;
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
            if (ticks == 0 || ((sim.IsCable || sheet.Fixture) && !reg.hasRule[materialId] && sheet.water[i].Total==0)) continue;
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
        WakeCloth(sheet);
        float limit = sheet.simulation.Material(i)?.strength ?? 0;
        if (energy >= (limit > 0 ? limit : 8f)) sheet.simulation.Sever(i);
        else
        {
            sheet.simulation.Impulse(i, kick);
            if (sheet.simulation.IsCable) sheet.simulation.Impulse(i+1, kick);
        }
    }

    static bool HitSegment(ClothSimulation sim, int i, Ray ray, out float distance)
    {
        distance = 0;
        var delta = sim.Position(i) - ray.origin;
        if (Vector3.Cross(delta,ray.direction).sqrMagnitude > sim.ReachSquared(i)) return false;
        sim.Segment(i,out var center,out var rotation,out var size);
        var inverse = Quaternion.Inverse(rotation);
        var local = new Ray(inverse * (ray.origin-center), inverse * ray.direction);
        var box = new Bounds(Vector3.zero,size);
        return box.Contains(local.origin) || box.IntersectRay(local,out distance);
    }

    // Сначала проверяем весь меш, затем только узлы полотен на луче.
    // Луч через просвет в сетке или разрыв ткани не вызывает срез.
    internal static int ClothViewLevel(VoxelWorld world,Vector3 start,Vector3 end,float vs)
    {
        var manager=Instance;
        if (!manager || manager.w!=world) return -1;
        var ray=new Ray(start,end-start);
        float nearest=(end-start).magnitude;
        int level=-1;
        foreach (var sheet in manager.clothSheets)
        {
            if (!sheet.renderer || !sheet.renderer.enabled || !sheet.go.activeInHierarchy) continue;
            var bounds=sheet.bounds;
            bounds.center+=sheet.origin;
            if (!bounds.IntersectRay(ray,out float entry) || entry>nearest) continue;
            var sim=sheet.simulation;
            for (int i=0;i<sim.SegmentCount;i++)
            {
                if (!sim.Visible(i) || !HitSegment(sim,i,ray,out float hit) || hit>=nearest) continue;
                nearest=hit;
                level=Mathf.FloorToInt(ray.GetPoint(hit).y/vs);
            }
        }
        return level;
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
        var ray = new Ray(start,step);
        float length = step.magnitude;
        foreach (var sheet in clothSheets)
        {
            var bounds = sheet.bounds;
            bounds.center += sheet.origin;
            if (!bounds.Contains(start) && (!bounds.IntersectRay(ray,out float entry) || entry > length)) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.SegmentCount; i++)
            {
                if (sim.Visible(i) && HitSegment(sim,i,ray,out float distance) && distance <= length)
                    ImpactCloth(sheet, i, speed, step.normalized * (.03f * vs));
            }
        }
    }

    void BlastCloth(Vector3 center, float radius, float power)
    {
        if (radius <= 0 || power <= 0) return;
        foreach (var sheet in clothSheets)
        {
            float vs=wc.voxelSize;
            if (sheet.bounds.SqrDistance(center*vs-sheet.origin)>radius*radius*vs*vs) continue;
            var sim = sheet.simulation;
            for (int i = 0; i < sim.SegmentCount; i++)
            {
                if (!sim.Visible(i)) continue;
                sim.Segment(i,out var point,out var rotation,out var size);
                Vector3 delta = point - center*vs;
                float distance = Mathf.Sqrt(new Bounds(Vector3.zero,size).SqrDistance(Quaternion.Inverse(rotation)*delta));
                float energy = power * (1 - distance / (radius*vs));
                if (energy > 0) ImpactCloth(sheet, i, energy,
                    delta.normalized * (wc.voxelSize * Mathf.Min(.3f, energy * .02f)));
            }
        }
    }

    // При ручной очистке мокрые узлы ждут свободного места для возврата жидкости.
    void RemoveCloth()
    {
        foreach (var sheet in clothSheets)
        {
            WakeCloth(sheet);
            for (int i = 0; i < sheet.simulation.Count; i++)
                sheet.simulation.Tear(i);
        }
        StepCloth(0);
    }

    void DestroySheet(ClothSheet sheet)
    {
        netsDirty |= sheet.net;
        if (sheet.go) Destroy(sheet.go);
        if (!sheet.sharedMesh) Destroy(sheet.mesh);
        foreach (var m in sheet.materials) Destroy(m);
        Destroy(sheet.condition);
    }

    void ClearCloth()
    {
        foreach (var sheet in clothSheets) DestroySheet(sheet);
        clothSheets.Clear();
        System.Array.Clear(clothBodies, 0, clothBodyCount);
        clothBodyCount = 0;
        ClearNetPatterns();
        foreach(var pattern in curtainPatterns.Values)
        {
            if(pattern.mesh) Destroy(pattern.mesh);
            foreach(var color in pattern.colors.Values) Destroy(color);
        }
        curtainPatterns.Clear();
        if (sheetMaterial != null) Destroy(sheetMaterial);
        sheetMaterial = null;
    }
}
