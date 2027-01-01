using System.Collections.Generic;
using UnityEngine;

// Связь тел с остальным миром: карта клеток тел, удары снарядов и взрывов, толчки персонажа.
// Часть класса BodyManager.
public partial class BodyManager
{
    [Tooltip("Множитель импульса взрыва (скорость тела = импульс * энергия / масса)")]
    public float blastImpulse = 30f;
    [Tooltip("Максимальная прибавка скорости телу от одного взрыва, м/с")]
    public float blastMaxSpeed = 12f;
    [Tooltip("Ускорение, с которым персонаж толкает лёгкое тело, м/с^2")]
    public float pushAccel = 14f;
    [Tooltip("Масса, до которой тело толкается с полным ускорением; тяжелее - слабее")]
    public float pushMassRef = 600f;

    public static BodyManager Instance;

    struct CellRef
    {
        public Body b;
        public int k;
    }

    readonly Dictionary<int, CellRef> cellMap = new Dictionary<int, CellRef>();
    // A row of 16 bits covers one chunk row. Only chunks with actual body
    // voxels allocate a page. The dictionary remains authoritative on hits.
    ushort[][] bodyRows;
    readonly List<int> mappedChunks=new();
    readonly Stack<ushort[]> rowPool=new();

    void ClearCellMap()
    {
        cellMap.Clear();
        foreach(int chunk in mappedChunks)
        {
            var rows=bodyRows[chunk];
            System.Array.Clear(rows,0,rows.Length);
            rowPool.Push(rows);
            bodyRows[chunk]=null;
        }
        mappedChunks.Clear();
    }

    void MapCell(int i,Body b,int k)
    {
        int chunk=i>>VoxelWorld.ChunkShift;
        if(bodyRows==null || bodyRows.Length<=chunk)System.Array.Resize(ref bodyRows,w.chunkCount);
        var rows=bodyRows[chunk];
        if(rows==null)
        {
            rows=bodyRows[chunk]=rowPool.Count>0?rowPool.Pop():new ushort[VoxelWorld.ChunkVolume/VoxelWorld.ChunkSize];
            mappedChunks.Add(chunk);
        }
        rows[(i&(VoxelWorld.ChunkVolume-1))>>VoxelWorld.ChunkBits]|=(ushort)(1<<(i&VoxelWorld.ChunkMask));
        cellMap[i]=new CellRef{b=b,k=k};
    }

    void UnmapCell(int i)
    {
        if(!cellMap.Remove(i))return;
        var rows=bodyRows[i>>VoxelWorld.ChunkShift];
        rows[(i&(VoxelWorld.ChunkVolume-1))>>VoxelWorld.ChunkBits]&=(ushort)~(1<<(i&VoxelWorld.ChunkMask));
    }

    internal ushort[] BodyRows(int chunk)=>bodyRows!=null && (uint)chunk<bodyRows.Length?bodyRows[chunk]:null;

    bool Mapped(int i)
    {
        var rows=BodyRows(i>>VoxelWorld.ChunkShift);
        return rows!=null && (rows[(i&(VoxelWorld.ChunkVolume-1))>>VoxelWorld.ChunkBits]&(1<<(i&VoxelWorld.ChunkMask)))!=0;
    }
    readonly Dictionary<Body, byte[]> bodyDmg = new Dictionary<Body, byte[]>();
    readonly List<Body> blastTmp = new List<Body>();
    readonly List<Body> deadTmp = new List<Body>();

    // Карта клеток сетки, занятых вокселями тел (вызывается из Update после CollectFootprint)
    void BuildCellMap()
    {
        Instance = this;
        if (mapDirty)
        {
            mapDirty = false;
            RebuildCellMap(appendFrom);
        }

        if (bodyDmg.Count > 0)
        {
            deadTmp.Clear();
            foreach (var kv in bodyDmg)
                if (kv.Key.go == null) deadTmp.Add(kv.Key);
            for (int i = 0; i < deadTmp.Count; i++) bodyDmg.Remove(deadTmp[i]);
            deadTmp.Clear();
        }
    }

    void RebuildCellMap(int first=0)
    {
        if(first==0) ClearCellMap();
        for(int n=first;n<bodies.Count;n++)
        {
            var b=bodies[n];
            if (b.go == null) continue;
            for (int k = 0; k < b.pointCount; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                MapCell(i,b,k);
            }
        }
    }

    // Занята ли клетка вокселем тела (для персонажа, снарядов, частиц)
    internal static bool IsBodyCell(VoxelWorld world,int x,int y,int z,PlayerController moving=null)
    {
        var manager=InWorld(world);
        return manager && world.In(x,y,z) && manager.Occupies(world.Idx(x,y,z),0,moving);
    }

    // Только предметы BodyManager. Геометрия персонажей (в том числе отделённые
    // конечности) не участвует в поиске поверхности для ударной волны.
    internal static bool WaveGrid(VoxelWorld world,int index,out ImpactWaves.Grid grid,
        out Vector3Int local,out Quaternion rotation)
    {
        grid=default;
        local=default;
        rotation=Quaternion.identity;
        var m=InWorld(world);
        if(!m || !m.cellMap.TryGetValue(index,out var hit) || !hit.b.go)return false;
        var b=hit.b;
        int i=b.ptsVox[hit.k];
        grid=new ImpactWaves.Grid(b.vox,b.nx,b.ny,b.nz);
        local=new Vector3Int(i%b.nx,i/(b.nx*b.nz),i/b.nx%b.nz);
        rotation=b.go.transform.rotation;
        return true;
    }

    // У луча уже есть проверенный индекс. Не ищем менеджер и чанк на каждом шаге.
    internal bool Occupies(int index,byte ignoreMaterial,PlayerController moving=null)
    {
        if(!Mapped(index) || !cellMap.TryGetValue(index,out var hit)) return false;
        if(ignoreMaterial!=0 && hit.b.ptsMat[hit.k]==ignoreMaterial) return false;
        return moving==null || hit.b.insideAtCreation==null || !hit.b.insideAtCreation.Contains(moving);
    }

    // Для жидкой основы вытесняем воксель из тела. Пересобираем каждое тело один раз.
    internal static bool ConvertBody(VoxelWorld world,int cell,byte material,byte hull)
    {
        var m=InWorld(world);
        if(!m || m.w!=world || !m.cellMap.TryGetValue(cell,out var hit) || !hit.b.go) return false;
        var b=hit.b;
        int k=hit.k, vi=b.ptsVox[k];
        byte old=b.vox[vi];
        if(old==0 || old==hull || float.IsInfinity(m.reg.strength[old])) return false;
        if(m.isSol[material]) SetSolidMaterial(b,k,material);
        else
        {
            b.vox[vi]=b.ptsMat[k]=0;
            b.vm[vi]=0;
            m.UnmapCell(cell);
            if(!m.blastTmp.Contains(b)) m.blastTmp.Add(b);
        }
        b.cellState[vi]=0;
        world.MarkDirty(cell);
        return !m.isSol[material];
    }

    internal static void FinishConversion(VoxelWorld world)
    {
        var m=InWorld(world);
        if(!m || m.w!=world || m.blastTmp.Count==0) return;
        foreach(var body in m.blastTmp) if(body.go) m.Reshape(body);
        m.blastTmp.Clear();
        m.stCount=0;
    }

    public static bool IsBodyCell(int x, int y, int z)
    {
        var m = Instance;
        if (m == null || m.w == null || m.cellMap.Count == 0) return false;
        if (!m.w.In(x, y, z)) return false;
        return m.cellMap.ContainsKey(m.w.Idx(x, y, z));
    }

    internal static bool AimFace(VoxelWorld world,int cell,Ray ray,out AimSurface face)
    {
        face=default;
        var manager=InWorld(world);
        if(!manager || !manager.cellMap.TryGetValue(cell,out var hit) || !hit.b.go)return false;
        var b=hit.b;
        face=AimSurface.Box(ray,new Bounds(b.pts[hit.k],Vector3.one*b.vs),b.go.transform);
        return face.normal!=Vector3.zero;
    }

    internal static bool ContactMaterial(VoxelWorld world,int cell,out byte id,out Vector3 velocity) =>
        ContactMaterial(world,cell,out id,out velocity,out _);

    internal static bool ContactMaterial(VoxelWorld world,int cell,out byte id,out Vector3 velocity,out float mass)
    {
        var m=InWorld(world);
        if(m && m.w==world)return m.ContactAt(cell,out id,out velocity,out mass);
        id=0;mass=0;velocity=default;
        return false;
    }

    internal bool HasContacts(VoxelWorld world)=>w==world && cellMap.Count!=0;

    internal bool ContactId(int cell,out byte id)
    {
        id=0;
        if(!cellMap.TryGetValue(cell,out var hit) || !hit.b.go)return false;
        id=hit.b.ptsMat[hit.k];
        return true;
    }

    internal bool ContactAt(int cell,out byte id,out Vector3 velocity,out float mass)
    {
        id=0;mass=0;velocity=default;
        if(!Mapped(cell) || !cellMap.TryGetValue(cell,out var hit) || !hit.b.go)return false;
        id = hit.b.ptsMat[hit.k];
        if (hit.b.rb && !hit.b.rb.IsSleeping())
        {
            mass = hit.b.rb.mass;
            velocity = hit.b.rb.GetPointVelocity(hit.b.go.transform.TransformPoint(hit.b.pts[hit.k]));
        }
        return true;
    }

    static void SetSolidMaterial(Body b, int k, byte id)
    {
        b.vox[b.ptsVox[k]] = b.ptsMat[k] = id;
        if (b.paint!=null) b.paint[b.ptsVox[k]]=0;
        b.materialsDirty = true;
    }

    internal static bool ReactToShot(VoxelWorld world, int cell, byte source, uint seed, FreeParticles particles, Vector3 velocity)
    {
        var m = InWorld(world);
        if (m == null || m.w != world || !m.cellMap.TryGetValue(cell, out var hit) ||
            hit.b.go == null) return false;
        // Контакт видим и при реакции без взрыва, и при недостаточном уроне.
        var position = hit.b.go.transform.TransformPoint(hit.b.pts[hit.k]) / m.wc.voxelSize;
        particles?.BodyImpact(position, hit.b.ptsMat[hit.k], velocity);
        if (!m.ReactVoxel(hit.b, hit.k, source, seed)) return false;
        world.MarkDirty(cell);
        return true;
    }

    bool ReactVoxel(Body b, int k, byte source, uint seed)
    {
        int vi = b.ptsVox[k];
        byte target = b.vox[vi], state = b.cellState[vi];
        if (!isSol[target] ||
            !ShotContact.React(reg, ref target, ref source, b.vm[vi], ref state, seed, true) ||
            !isSol[target] || (target == b.vox[vi] && state == b.cellState[vi])) return false;
        if (target != b.vox[vi]) SetSolidMaterial(b, k, target);
        b.cellState[vi] = state;
        return true;
    }

    // Взрыв или попадание в точке (клетки сетки): ломает воксели тел и толкает их
    internal static void Blast(VoxelWorld world, FreeParticles particles, int cx, int cy, int cz, float radius, float power, Vector3 dir)
    {
        var m = InWorld(world);
        if (m == null || m.w != world) return;
        m.BlastCloth(new Vector3(cx + .5f, cy + .5f, cz + .5f), radius, power);
        if (m.bodies.Count == 0) return;
        m.BlastImpl(particles, cx, cy, cz, radius, power, dir);
    }

    // Толчок тела персонажем: клетка тела, в которую упёрся персонаж, и направление движения
    public static void PushFromPlayer(int x, int y, int z, Vector3 dir) =>
        PushFromPlayer(x, y, z, dir, Time.fixedDeltaTime);

    public static void PushFromPlayer(int x, int y, int z, Vector3 dir, float dt) =>
        PushFromPlayer(x,y,z,dir,dt,false);

    internal static void KickFromPlayer(VoxelWorld world, Vector3Int cell, Vector3 dir)
    {
        if (Instance && Instance.w == world)
            PushFromPlayer(cell.x,cell.y,cell.z,dir,0,true);
    }

    static void PushFromPlayer(int x, int y, int z, Vector3 dir, float dt, bool kick)
    {
        var m = Instance;
        if (m == null || m.w == null) return;
        if (!m.w.In(x, y, z)) return;
        CellRef r;
        if (!m.cellMap.TryGetValue(m.w.Idx(x, y, z), out r)) return;
        var b = r.b;
        if (b.go == null) return;

        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) return;
        dir.Normalize();

        float mass = Mathf.Max(b.rb.mass, 1f);
        float scale = Mathf.Clamp01(m.pushMassRef / mass);
        Vector3 pt = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * m.wc.voxelSize;
        if (b.hinge != null)
        {
            if (b.hinge.locked)
            {
                m.mechanicsStatus = b.hinge.lockType == BlockModel.DoorLock.Key ? "Заперто на ключ" : "Закрыто на засов";
                return;
            }
            // Шаг персонажа идёт в Update. Интегрируем силу по времени контакта,
            // иначе при высоком FPS до одного шага PhysX накопится несколько полных толчков.
            pt = b.rb.position + b.rb.rotation * b.pts[r.k];
        }
        if (kick || b.hinge != null)
            b.rb.AddForceAtPosition(dir * ((kick ? 6f : m.pushAccel * dt) * scale * mass), pt, ForceMode.Impulse);
        else b.rb.AddForceAtPosition(dir * (m.pushAccel * scale * mass), pt, ForceMode.Force);
    }

    void BlastImpl(FreeParticles particles, int cx, int cy, int cz, float radius, float power, Vector3 dir)
    {
        float vs = wc.voxelSize;
        Vector3 c = new Vector3(cx + 0.5f, cy + 0.5f, cz + 0.5f) * vs;
        float r = Mathf.Max(radius * vs, 1e-4f);
        Vector3 dn = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.zero;

        var strTab = new float[reg.n];
        var lib = wc.library;
        if (lib != null)
            for (int i = 1; i < reg.n && i < lib.materials.Count; i++)
                strTab[i] = MaterialStrength.Get(lib.materials[i].name, lib.materials[i].kind);

        blastTmp.Clear();
        for (int bi = 0; bi < bodies.Count; bi++)
        {
            var b = bodies[bi];
            if (b.go == null) continue;
            var t = b.go.transform;
            if ((t.position - c).magnitude > r + b.radius) continue;

            byte[] dm;
            if (!bodyDmg.TryGetValue(b, out dm) || dm.Length != b.vox.Length)
            {
                dm = new byte[b.vox.Length];
                bodyDmg[b] = dm;
            }

            bool broke = false;
            Vector3 hitSum = Vector3.zero;
            int hitN = 0;
            var pixelBasis=t.rotation;
            for (int k = 0; k < b.pointCount; k++)
            {
                Vector3 p = t.TransformPoint(b.pts[k]);
                float d = (p - c).magnitude;
                if (d > r) continue;
                hitSum += p;
                hitN++;

                int vi = b.ptsVox[k];
                if (b.vox[vi] == 0) continue;
                float e = power * (1f - d / r);
                if (e <= 0f) continue;

                float s = strTab[b.ptsMat[k]];
                if (float.IsPositiveInfinity(s)) continue;

                bool kill;
                if (s <= 0f || b.ptsMat[k]==reg.glass) kill = true;
                else
                {
                    int add = Mathf.Max(1, Mathf.CeilToInt(e / s * 255f));
                    int cur = dm[vi] + add;
                    if (cur >= 255) { dm[vi] = 0; kill = true; }
                    else { dm[vi] = (byte)cur; kill = false; }
                }

                if (kill)
                {
                    Vector3 outward = (p - c).normalized - dn * .85f + Vector3.up * .32f;
                    particles.RecordBreak(p / vs,b.vox[vi]);
                    var key=b.shadeOrigin+new Vector3Int(vi%b.nx,vi/(b.nx*b.nz),vi/b.nx%b.nz);
                    particles.BodyDebris(p / vs, b.vox[vi], outward, e, pixelKey:key,
                        pixelBasis:pixelBasis,pixelStep:b.vs/vs,finish:b.paint==null?0:-b.paint[vi]);
                    b.vox[vi] = 0;
                    b.vm[vi] = 0f;
                    broke = true;
                    lostTotal++;
                }
            }
            if (hitN == 0) continue;
            b.surfaceRevision++;

            // Импульс: часть от центра взрыва, часть по направлению снаряда
            Vector3 hp = hitSum / hitN;
            Vector3 radial = hp - c;
            float hd = radial.magnitude;
            radial = hd > 1e-4f ? radial / hd : (dn.sqrMagnitude > 0f ? dn : Vector3.up);
            Vector3 push = radial * 0.5f + dn * 0.5f;
            push = push.sqrMagnitude > 1e-6f ? push.normalized : radial;

            float fall = 1f - Mathf.Clamp01(hd / r);
            float dvm = blastImpulse * power * fall / Mathf.Max(b.rb.mass, 1f);
            dvm = Mathf.Min(dvm, blastMaxSpeed);
            Vector3 dv = push * dvm;

            b.rb.linearVelocity += dv;
            Vector3 lever = hp - b.rb.worldCenterOfMass;
            float l2 = lever.sqrMagnitude;
            if (l2 > 1e-6f)
                b.rb.angularVelocity += Vector3.Cross(lever, dv) / Mathf.Max(l2, vs * vs);
            b.rb.WakeUp();

            if (broke) blastTmp.Add(b);
        }

        if (blastTmp.Count > 0)
        {
            for (int i = 0; i < blastTmp.Count; i++)
                if (blastTmp[i].go != null) Reshape(blastTmp[i]);
            blastTmp.Clear();
            // Старые штампы относятся к разрушенным телам: на этот тик тела в сетку не пишем
            stCount = 0;
        }
    }
}
