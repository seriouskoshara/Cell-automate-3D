using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Свободные частицы: вещество, вылетевшее из сетки (взрыв, выстрел).
// Позиции и скорости в клетках. Вызывать только когда фоновый тик не идёт.
// Здесь же накапливается урон твёрдых клеток от взрывов.
public partial class FreeParticles
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;

    internal ActorCombat combat;
    public int cap;
    public int count;
    public float gravity = 60f;        // клеток/с^2
    public float drag = 0.02f;         // потеря скорости, 1/с
    public float restitution = 0.3f;   // доля скорости после отскока
    public float friction = 0.85f;     // множитель скорости по другим осям при ударе
    public float landSpeed = 8f;       // ниже этой скорости после удара об пол частица садится
    public int maxBounces = 3;
    public float maxAge = 8f;          // после этого времени садимся при следующем контакте с полом
    public int landRadius = 3;         // радиус поиска свободной клетки при посадке

    public bool protectBottom = true;  // слой y = 0 не разрушается взрывами (как в кисти)

    public float lostMass;             // масса, которой не нашлось места
    public int lostCount;
    public int landedCount;
    public int removalPercent;
    public bool returnDebrisToWorld = true;
    public int discardedDebris;

    public bool TryAddTrail(Vector3 pos, byte material, Vector3 velocity=default,float volume=1,
        float? shotDamage=null,bool fromMuzzle=false,float coating=1,float? bounce=null,float shotPower=0)
    {
        if (count >= cap || material == 0 || material >= reg.n) return false;
        var c = Vector3Int.FloorToInt(pos);
        if (!w.In(c.x, c.y, c.z) || BodyManager.IsBodyCell(w,c.x, c.y, c.z)) return false;
        int i = w.Idx(c.x, c.y, c.z);
        if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || w.PaneAt(i)) return false;
        int k = NewSlot();
        visuals[k].shotDamage=shotDamage;
        visuals[k].shotPower=shotPower;
        visuals[k].coating=coating;
        visuals[k].elasticity=bounce;
        visuals[k].fromMuzzle=fromMuzzle;
        px[k] = pos.x; py[k] = pos.y; pz[k] = pos.z;
        vx[k]=velocity.x; vy[k]=velocity.y; vz[k]=velocity.z;
        page[k] = 0; pbounce[k] = pstate[k] = 0;
        pmat[k] = material;
        pm[k] = IsLiquidId(material) ? volume : 0f;
        if (pm[k] > 0) ops.AddCreated(w.ChunkOf(i), pm[k]);
        return true;
    }

    // Прочность по ID материала (энергия до разрушения клетки), 0 = нет прочности
    readonly float?[] elasticity=new float?[256];
    readonly float[] strength = new float[256];
    readonly float[] threshold=new float[256];
    internal byte hull;

    // Накопленный урон клетки (0..254) и материал, для которого он накоплен
    internal readonly CellPages<byte> dmg, dmgMat, charred;

    float[] px, py, pz, vx, vy, vz, pm, page;

    public void ReflectIncoming(Vector3 center, float radius)
    {
        for (int i = 0; i < count; i++)
        {
            Vector3 offset = new Vector3(px[i], py[i], pz[i]) - center;
            if (offset.sqrMagnitude > radius * radius) continue;
            Vector3 velocity = new Vector3(vx[i], vy[i], vz[i]);
            if (Vector3.Dot(velocity, offset) >= 0) continue;
            velocity = Vector3.Reflect(velocity, offset.normalized);
            w.sound?.Shield(center*w.sound.Scale);
            vx[i] = velocity.x;
            vy[i] = velocity.y;
            vz[i] = velocity.z;
            if(visuals[i].represented)details[visuals[i].detail-1].velocity=velocity;
        }
    }
    byte[] pmat, pbounce, pstate;
    // Для чистой жидкости достаточно pmat и pm. Ключ смеси — текущий слот пула.
    readonly Dictionary<int, LiquidMix> mixtures = new Dictionary<int, LiquidMix>();

    Mesh mesh;
    Material particleMaterial;
    MaterialPropertyBlock properties;
    readonly Vector4[] colors = new Vector4[1023];
    MaterialLibrary library;
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    public FreeParticles(VoxelWorld world, CellOperations operations, MaterialRegistry registry, int capacity)
    {
        w = world;
        ops = operations;
        reg = registry;
        cap = Mathf.Max(100, capacity);
        px = new float[cap]; py = new float[cap]; pz = new float[cap];
        vx = new float[cap]; vy = new float[cap]; vz = new float[cap];
        pm = new float[cap]; page = new float[cap];
        visuals = new FragmentVisual[cap];
        pmat = new byte[cap]; pbounce = new byte[cap]; pstate = new byte[cap];

        dmg = new CellPages<byte>(w.chunkCount);
        dmgMat = new CellPages<byte>(w.chunkCount);
        charred = new CellPages<byte>(w.chunkCount);
        w.stains ??= new SurfaceStains(w,reg);

    }

    public void Dispose()
    {
        visualBuffer?.Dispose();
        visualBuffer=null;
        if (particleMaterial != null) UnityEngine.Object.Destroy(particleMaterial);
        if (dropMesh) UnityEngine.Object.Destroy(dropMesh);
    }

    // Пересчитать таблицу прочности по библиотеке материалов (вызывать при смене таблиц)
    public void SetLibrary(MaterialLibrary lib)
    {
        library = lib;
        Array.Clear(strength, 0, strength.Length);
        Array.Clear(elasticity,0,elasticity.Length);
        Array.Clear(threshold,0,threshold.Length);
        hull=0;
        if (lib == null) return;
        int n = Mathf.Min(lib.materials.Count, reg.n);
        for (int i = 1; i < n; i++)
        {
            var def = lib.materials[i];
            elasticity[i]=def.customElasticity ? def.Elasticity : null;
            strength[i] = MaterialStrength.Get(def.name, def.kind);
            if(def.customImpact && !float.IsInfinity(strength[i])) strength[i]=def.ImpactStrength;
            threshold[i]=Mathf.Max(0,def.damageThreshold);
            if(def.name=="Hull") hull=(byte)i;
        }
        // Накопленный урон относится к старым материалам: сбрасываем
        dmg.Clear();
        dmgMat.Clear();
        breaks = 0;
        charred.Clear();
    }

    public void Clear()
    {
        breaks=blastCount=0;
        Array.Clear(visuals,0,count);
        Array.Clear(details,0,detailCount);
        count = 0;
        mixtures.Clear();
        detailCount = 0;
        debrisClock=0;
        visualImpact=default;
        weaponImpact=false;
        ops.weaponResidue=null;
    }

    public void ResetStats()
    {
        lostMass = 0f; lostCount = 0; landedCount = 0;
        discardedDebris = 0;
        dmg.Clear();
        dmgMat.Clear();
        breaks = 0;
        charred.Clear();
    }

    // Масса в полёте (входит в баланс: масса сетки + масса частиц)
    public float InFlightMass()
    {
        double s = 0.0;
        for (int k = 0; k < count; k++) s += pm[k];
        return (float)s;
    }

    bool Passable(byte id)
    {
        if (id == 0) return true;
        return id < reg.n && (reg.kind[id] == MatKind.Gas || (reg.kind[id] == MatKind.Plant && !reg.blockingPlant[id]));
    }

    bool IsLiquidId(byte id)
    {
        return id != 0 && id < reg.n && reg.kind[id] == MatKind.Liquid;
    }

    // Только данные пула. В серийной фазе реакций вызывающий код сам очищает
    // источник через CellOperations; никакие Unity-объекты здесь не нужны.
    internal bool TryAddFragment(int i, Vector3 v)
    {
        if (count >= cap) return false;
        byte m = w.g[i];
        if (m == 0 || m >= reg.n) return false;
        int x, y, z;
        w.Coords(i, out x, out y, out z);
        int k = NewSlot();
        px[k] = x + 0.5f; py[k] = y + 0.5f; pz[k] = z + 0.5f;
        vx[k] = v.x; vy[k] = v.y; vz[k] = v.z;
        pmat[k] = m; pm[k] = w.mass[i]; pstate[k] = w.state[i];
        page[k] = 0f; pbounce[k] = 0;
        visuals[k].broken=true;
        visuals[k].origin=new Vector3(px[k],py[k],pz[k]);
        if (w.IsMixed(i)) mixtures[k] = w.Mixture(i);
        return true;
    }

    // У отделившейся щепки нет клетки-источника в мире. Таймер горения
    // и переносимая масса возвращаются в сетку при обычной посадке.
    internal void AddBodyFragment(Vector3 position, Vector3 velocity, byte material, byte state, float mass)
    {
        int k=NewSlot();
        px[k]=position.x; py[k]=position.y; pz[k]=position.z;
        vx[k]=velocity.x; vy[k]=velocity.y; vz[k]=velocity.z;
        visuals[k].broken=true;
        visuals[k].origin=position;
        pmat[k]=material; pm[k]=mass; pstate[k]=state;
        page[k]=0; pbounce[k]=0;
    }

    internal bool Crumble(int i,Vector3 velocity)
    {
        if(!Emit(i,velocity))return false;
        visuals[count-1].collapse=true;
        return true;
    }

    public bool Emit(int i, Vector3 v)
    {
        if (!TryAddFragment(i, v)) return false;
        ClearSource(i);
        return true;
    }

    // На лист приходится одно событие звука и до четырёх физических осколков.
    // Вызывается также из последовательной фазы реакций, без UnityEngine.Random.
    internal void Shards(BoundsInt area,Vector3 velocity)
    {
        if(reg.glass==0) return;
        RecordBreak(area.center,reg.glass);
        var along=area.size.x>1 ? Vector3.right : Vector3.forward;
        var normal=Vector3.Cross(along,Vector3.up);
        var push=Vector3.ClampMagnitude(velocity,40)*.65f;
        for(int j=0;j<4 && count<cap;j++)
        {
            float side=(j&1)==0 ? -1 : 1, up=j<2 ? -1 : 1;
            var p=area.center+along*(side*.23f*Mathf.Max(area.size.x,area.size.z))+Vector3.up*(up*.23f*area.size.y);
            var v=push+along*(side*7)+Vector3.up*(4+up*5)+normal*(side*up*12);
            int k=NewSlot();
            px[k]=p.x; py[k]=p.y; pz[k]=p.z;
            vx[k]=v.x; vy[k]=v.y; vz[k]=v.z;
            pmat[k]=reg.glass; pm[k]=page[k]=0; pbounce[k]=pstate[k]=0;
            visuals[k].shard=true;
        }
    }

    internal int BreakPanes(int x,int y,int z,float radius,float power,Vector3 direction)
    {
        if(w.panes==null || reg.glass==0 || power<=0 || power<threshold[reg.glass] ||
            float.IsInfinity(strength[reg.glass])) return 0;
        return w.panes.Blast(new Vector3Int(x,y,z),radius,direction.normalized*power,this);
    }

    // Масса перешла в частицу, поэтому не списываем её как уничтоженную.
    void ClearSource(int i)
    {
        w.stains.Forget(i);
        ops.weaponResidue?.Forget(i);
        if (!ops.previewOnly && reg.kind[w.g[i]] == MatKind.Solid) SupportEvents.Lost(i);
        w.ClearMixture(i);
        w.state[i] = 0;
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.MarkDirty(i);
    }

    void Remove(int k)
    {
        int last = count - 1;
        if(visuals[k].represented)details[visuals[k].detail-1].particle=0;
        mixtures.Remove(k);
        if (k != last)
        {
            if (mixtures.TryGetValue(last, out var mix))
            {
                mixtures[k] = mix;
                mixtures.Remove(last);
            }
            visuals[k] = visuals[last];
            if(visuals[k].represented)details[visuals[k].detail-1].particle=k+1;
            px[k] = px[last]; py[k] = py[last]; pz[k] = pz[last];
            vx[k] = vx[last]; vy[k] = vy[last]; vz[k] = vz[last];
            pm[k] = pm[last]; pmat[k] = pmat[last]; pstate[k] = pstate[last];
            page[k] = page[last]; pbounce[k] = pbounce[last];
        }
        visuals[last]=default;
        count = last;
    }

    // Нормаль поверхности в точке: направление в сторону свободных клеток вокруг
    Vector3 SurfaceNormal(int cx, int cy, int cz)
    {
        Vector3 sum = Vector3.zero;
        for (int dz = -2; dz <= 2; dz++)
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    int x = cx + dx, y = cy + dy, z = cz + dz;
                    if (!w.In(x, y, z)) continue;
                    if (!Passable(w.g[w.Idx(x, y, z)])) continue;
                    Vector3 o = new Vector3(dx, dy, dz);
                    sum += o / o.sqrMagnitude;
                }
        if (sum.sqrMagnitude < 1e-6f) return Vector3.up;
        return sum.normalized;
    }

    // Прямое попадание в оболочку. Короткий вертикальный срез по направлению
    // выстрела позволяет пробить проход с верхней камеры. Мир за срезом не трогаем.
    internal float HullThreshold => hull == 0 ? float.PositiveInfinity : threshold[hull];
    internal int HullDamage(float energy) => hull == 0 || energy < HullThreshold ||
        float.IsInfinity(strength[hull]) ? 0 : DamageUnits(strength[hull],energy);

    static int DamageUnits(float s,float e) => Mathf.Max(1,Mathf.CeilToInt(e / s * 255f));

    internal bool Breach(Vector3Int at,Vector3 direction,float power,Color32 light=default)
    {
        if(hull==0 || !w.In(at.x,at.y,at.z) || w.g[w.Idx(at.x,at.y,at.z)]!=hull) return false;
        if(HullDamage(power)==0) return true;
        direction.y=0;
        if(direction.sqrMagnitude<.01f) return false;
        var axis=direction.normalized;
        bool broken=false;
        for(int z=-7;z<=7;z++)
        for(int x=-7;x<=7;x++)
        {
            float depth=x*axis.x+z*axis.z;
            if(depth< -1.5f || depth>2.5f || Mathf.Abs(x*axis.z-z*axis.x)>5.5f) continue;
            for(int y=-8;y<=15;y++)
            {
                var cell=at+new Vector3Int(x,y,z);
                if(cell.y<=0 || !w.In(cell.x,cell.y,cell.z)) continue;
                int index=w.Idx(cell.x,cell.y,cell.z);
                if(w.g[index]!=hull || !ApplyDamage(index,hull,strength[hull],power)) continue;
                RecordBreak(index);
                var offset=(Vector3)(cell-at);
                BreakVoxel((Vector3)cell+Vector3.one*.5f,hull,DebrisKind.Pierce,offset,axis,power,
                    Mathf.Clamp01(1-offset.magnitude*.095f),default,light);
                ClearSource(index);
                broken=true;
            }
        }
        if(broken) BodyManager.CheckSupport(at.x,at.y,at.z,10,power,direction,w);
        return true;
    }

    // Урон твёрдой клетке i (материал m) с энергией e. true - клетка разрушена
    bool ApplyDamage(int i, byte m, float s, float e)
    {
        int add = DamageUnits(s,e);
        int cur = (dmgMat[i] == m) ? dmg[i] : 0;
        cur += add;
        if (cur < 255)
        {
            dmg[i] = (byte)cur;
            dmgMat[i] = m;
            w.chunkDirty[w.ChunkOf(i)] = true;
            return false;
        }
        dmg[i] = 0;
        dmgMat[i] = 0;
        return true;
    }

    // ---- Взрыв: вырезает клетки шара с учётом прочности и выбрасывает часть как частицы ----
    // power - энергия взрыва в центре; энергия в клетке = power * (1 - d / radius).
    // impactDir - направление снаряда (может быть нулевым).
    // Written by simulation, consumed after the simulation fence.
    // Последовательная фаза реакций. Читать только после JoinSimulation.
    readonly Vector4[] blastSounds=new Vector4[32];
    int blastCount;
    internal void QueueBlastSound(int x,int y,int z,float radius)
    {
        if(blastCount<blastSounds.Length) blastSounds[blastCount++]=new Vector4(x+.5f,y+.5f,z+.5f,radius);
    }

    internal void PlayBlasts()
    {
        if(w.sound!=null)
            for(int i=0;i<blastCount;i++)
            {
                var hit=blastSounds[i];
                w.sound.Blast((Vector3)hit*w.sound.Scale,hit.w);
            }
        blastCount=0;
    }

    internal Vector4 visualImpact;
    internal bool weaponImpact;
    internal void RecordImpact(int x, int y, int z, float radius,bool weapon=false)
    {
        if (radius >= visualImpact.w)
        {
            visualImpact = new Vector4(x+.5f,y+.5f,z+.5f,radius);
            weaponImpact=weapon;
        }
    }

    // У каждого слоя свой список. Изменение сетки и случайные числа остаются в порядке Y/Z/X.
    List<int>[] blastLayers;
    void ScanBlast(int cx, int cy, int cz, int r, float r2, int low, int high)
    {
        blastLayers ??= new List<int>[w.sy];
        var options = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = SimulationManager.ThreadCount() };
        System.Threading.Tasks.Parallel.For(low, high, options, y =>
        {
            var cells = blastLayers[y] ??= new List<int>();
            cells.Clear();
            float dy = y - cy;
            for (int z = Math.Max(w.MinZ, cz - r); z <= Math.Min(w.MaxZ - 1, cz + r); z++)
            {
                float dz = z - cz;
                if (dy * dy + dz * dz > r2) continue;
                for (int x = Math.Max(w.MinX, cx - r); x <= Math.Min(w.MaxX - 1, cx + r); x++)
                {
                    float dx = x - cx;
                    if (dx * dx + dy * dy + dz * dz <= r2 && w.g[w.Idx(x,y,z)] != 0)
                        cells.Add((z - w.MinZ) * w.sx + x - w.MinX);
                }
            }
        });
    }

    public int Explode(int cx, int cy, int cz, float radius, float power, float debris, Vector3 impactDir)
        => Explode(cx,cy,cz,radius,power,debris,impactDir,null,default);

    internal int Explode(int cx,int cy,int cz,float radius,float power,float debris,Vector3 impactDir,
        ShotEffects effects,Color light,DebrisKind kind=DebrisKind.Blast)
    {
        // [тела] Взрыв ломает воксели тел и толкает их
        var wave=effects?.waves;
        using var impact=wave!=null && wave.Current==null ?
            wave.Begin(new Vector3Int(cx,cy,cz),Vector3Int.RoundToInt(-impactDir.normalized),area:true) : default;
        RecordImpact(cx,cy,cz,radius,effects!=null);
        int first=count,firstDetail=detailCount;
        BodyManager.Blast(w, this, cx, cy, cz, radius, power, impactDir);

        int r = Mathf.CeilToInt(radius);
        int made = BreakPanes(cx,cy,cz,radius,power,impactDir);
        float r2 = radius * radius;
        Vector3 nrm = SurfaceNormal(cx, cy, cz);
        Vector3 dirN = impactDir.sqrMagnitude > 1e-6f ? impactDir.normalized : Vector3.zero;

        int low = Math.Max(0, cy - r), high = Math.Min(w.sy, cy + r + 1);
        bool scanned = r >= 16 && high > low && SimulationManager.ParallelEnabled && SimulationManager.ThreadCount() > 1;
        if (scanned) ScanBlast(cx, cy, cz, r, r2, low, high);
        for (int y = low; y < high; y++)
        {
            int minX = Math.Max(w.MinX, cx - r), maxX = Math.Min(w.MaxX - 1, cx + r);
            int minZ = Math.Max(w.MinZ, cz - r), maxZ = Math.Min(w.MaxZ - 1, cz + r);
            if (minX > maxX || minZ > maxZ) continue;
            int width = maxX - minX + 1;
            int length = scanned ? blastLayers[y].Count : width * (maxZ - minZ + 1);
            for (int index = 0; index < length; index++)
            {
                    int packed = scanned ? blastLayers[y][index] : index;
                    int x = scanned ? w.MinX + packed % w.sx : minX + packed % width;
                    int z = scanned ? w.MinZ + packed / w.sx : minZ + packed / width;
                    float dx = x - cx, dy = y - cy, dz = z - cz;
                    float d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 > r2) continue;

                    int i = w.Idx(x, y, z);
                    byte m = w.g[i];
                    if (m == 0 || m >= reg.n) continue;
                    MatKind k = reg.kind[m];
                    if (k == MatKind.Plant)
                    {
                        if (power > 0 && radius > 0 && d2 < r2)
                        {
                            BodyDebris(new Vector3(x + .5f, y + .5f, z + .5f), m, new Vector3(dx, dy, dz), power);
                            ops.Clear(i);
                        }
                        continue;
                    }
                    if (k != MatKind.Solid && k != MatKind.Powder && k != MatKind.Liquid) continue;

                    float d = Mathf.Sqrt(d2);
                    float t = 1f - d / Mathf.Max(0.01f, radius);

                    // Прочность: только у твёрдых материалов с ненулевым значением
                    float s = strength[m];
                    if (k == MatKind.Solid && s > 0f)
                    {
                        if (protectBottom && y == 0) continue;
                        if (float.IsPositiveInfinity(s)) continue;
                        float e = power * t;
                        if (e <= 0f || e<threshold[m]) continue;
                        if (m!=reg.glass && !ApplyDamage(i, m, s, e)) continue;
                    }

                    bool liquid = k == MatKind.Liquid;
                    bool toParticle = liquid || UnityEngine.Random.value < debris;
                    if (toParticle && count >= cap)
                    {
                        if (liquid) continue;      // жидкость без места не уничтожаем
                        toParticle = false;
                    }

                    float mass = (liquid || ops.Carries(m)) ? w.mass[i] : 0f;

                    if (toParticle)
                    {
                        Vector3 radial = d > 0.01f ? new Vector3(dx, dy, dz) / d : nrm;
                        float sp = power * (0.4f + 0.6f * t) * UnityEngine.Random.Range(0.7f, 1.3f);
                        Vector3 v = (radial * 0.5f + nrm * 0.5f + dirN * 0.35f) * sp;
                        v.x += UnityEngine.Random.Range(-1f, 1f) * power * 0.08f;
                        v.y += UnityEngine.Random.Range(0f, 1f) * power * 0.08f;
                        v.z += UnityEngine.Random.Range(-1f, 1f) * power * 0.08f;
                        if (!TryAddFragment(i, v)) continue;
                        made++;
                    }
                    else if (mass > 0f)
                    {
                        continue; // клетка с массой, не ставшая частицей, остаётся
                    }

                    if(k==MatKind.Solid)
                    {
                        bool visible=BreakVoxel(new Vector3(x+.5f,y+.5f,z+.5f),m,kind,new Vector3(dx,dy,dz),
                            dirN,power,t,default,light);
                        if(toParticle && visible)LinkDebris(count-1);
                    }
                    if (!liquid) RecordBreak(i);
                    ClearSource(i);
            }
        }

        // [опоры] Проверить, не осталось ли рядом твёрдое без опоры
        BodyManager.CheckSupport(cx, cy, cz, radius, power, impactDir, w);
        if(effects!=null) IlluminateDebris(first,firstDetail,light);
        else if (made > 0) Flash(new Vector3(cx + .5f, cy + .5f, cz + .5f), radius);
        return made;
    }

    // ---- Шаг частиц ----
    struct Flight { public float x, y, z; public int steps; }
    Flight[] flights;

    // Координаты и скорости частиц уже выражены в клетках.
    internal Vector3 Drift(Vector3 position, Vector3 velocity, byte material, float dt)
    {
        if (!w.current.Settings.enabled || !w.current.Settings.particles) return velocity;
        var p = Vector3Int.FloorToInt(position);
        if (!w.In(p.x,p.y,p.z) || material == 0 || material >= reg.n) return velocity;
        int cell = w.Idx(p.x,p.y,p.z);
        if (!IsLiquidId(w.g[cell]) || !w.chunkLoaded[w.ChunkOf(cell)]) return velocity;
        float depth = Mathf.Clamp01(w.mass[cell] - (position.y - p.y) + .5f);
        float drag = depth * dt * 4f / Mathf.Max(.25f, reg.dens[material]);
        Vector3 flow = w.current.Velocity(cell, reg) * reg.CurrentResponse(material);
        return (velocity + flow * drag) / (1 + drag);
    }

    Flight PrepareFlight(int k, float dt)
    {
        float damp = Mathf.Max(0f, 1f - drag * dt);
        float x = vx[k] * damp, y = (vy[k] - gravity * dt) * damp, z = vz[k] * damp;
        var velocity = Drift(new Vector3(px[k],py[k],pz[k]), new Vector3(x,y,z), pmat[k], dt);
        x = velocity.x; y = velocity.y; z = velocity.z;
        float speed = velocity.magnitude;
        return new Flight { x = x, y = y, z = z, steps = Mathf.Max(1, Mathf.CeilToInt(speed * dt / 0.5f)) };
    }

    void PrepareBatch(float dt, int workers)
    {
        flights ??= new Flight[cap];
        System.Threading.Tasks.Parallel.For(0, workers, worker =>
        {
            int end = count * (worker + 1) / workers;
            for (int i = count * worker / workers; i < end; i++) flights[i] = PrepareFlight(i, dt);
        });
    }

    public void Step(float dt) => Step(dt,false);

    // На экране гибели продолжается падение героя. Остальной мир на паузе.
    internal void Step(float dt,bool onlyBlood)
    {
        // Один пространственный индекс на шаг, независимо от залпа оружия.
        // Урон наносится сразу. В списках чанков сохраняется порядок населения.
        stepBodies=BodyManager.InWorld(w);
        try { StepParticles(dt,onlyBlood); }
        finally
        {
            stepBodies=null;
            fragmentTargets.Reset();
        }
    }

    readonly TissueBuckets fragmentTargets=new();
    BodyManager stepBodies;

    void StepParticles(float dt,bool onlyBlood)
    {
        dt = Mathf.Min(dt, 0.05f);
        if(!onlyBlood)
        {
            for(int i=0;i<count;i++)
                if(visuals[i].broken || visuals[i].shard)OnFirstFlight(i);
            StepDetails(dt);
        }
        int workers = !onlyBlood && SimulationManager.ParallelEnabled ? Math.Min(count / 2048, SimulationManager.ThreadCount()) : 0;
        if (workers > 1) PrepareBatch(dt, workers);
        int k = 0;
        while (k < count)
        {
            // Частица остаётся в пуле со своей массой и скоростью до возврата участка.
            if (onlyBlood && !visuals[k].bleeding || w.Windowed && !w.ContainsXZ((int)px[k],(int)pz[k])) { k++; continue; }
            OnFirstFlight(k);
            int before=count;
            bool landed=visuals[k].represented ? AdvanceDebris(k) :
                Advance(k, dt, workers > 1 ? flights[k] : PrepareFlight(k, dt));
            // Попадание осколка может добавить капли в конец пула уже после PrepareBatch.
            if(count!=before)workers=0;
            if (landed)
            {
                Remove(k);
                if (workers > 1 && k < count) flights[k] = flights[count];
            }
            else k++;
        }
    }

    // true - частица приземлилась и удалена
    bool Advance(int k, float dt, Flight flight)
    {
        vx[k] = flight.x; vy[k] = flight.y; vz[k] = flight.z;

        page[k] += dt;


        int n = flight.steps;
        float h = dt / n;

        for (int s = 0; s < n; s++)
        {
            if (MoveAxis(k, 0, h)) return true;
            if (MoveAxis(k, 1, h)) return true;
            if (MoveAxis(k, 2, h)) return true;
            if (combat != null && !visuals[k].touchedActor)
                visuals[k].touchedActor = combat.Fragment(new Vector3(px[k],py[k],pz[k]),new Vector3(vx[k],vy[k],vz[k]),
                    pmat[k],visuals[k].shotDamage,visuals[k].fromMuzzle,pm[k],visuals[k].coating,fragmentTargets,
                    visuals[k].shotPower);
            if(visuals[k].touchedActor)visuals[k].contact=false;
        }
        return false;
    }

    // Движение по одной оси с отскоком. true - частица села
    bool MoveAxis(int k, int axis, float h)
    {
        float x = px[k], y = py[k], z = pz[k];
        float v = axis == 0 ? vx[k] : (axis == 1 ? vy[k] : vz[k]);
        float d = v * h;
        if (axis == 0) x += d; else if (axis == 1) y += d; else z += d;

        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y), cz = Mathf.FloorToInt(z);

        if (!w.ContainsXZ(cx,cz))
        {
            if (axis == 0) vx[k] = 0;
            if (axis == 2) vz[k] = 0;
            return false;
        }
        if (cy < 0)
        {
            LandCurrent(k);
            return true;
        }
        if (cy >= w.sy)
        {
            px[k] = x; py[k] = y; pz[k] = z;
            return false;
        }

        int hit = w.Idx(cx, cy, cz);
        byte g = w.g[hit];

        // [тела] Воксель тела твёрдый для частицы
        bool open=!w.PaneAt(hit) && stepBodies?.Occupies(hit,0)!=true;
        if (open && (Passable(g) || (IsLiquidId(g) && reg.kind[pmat[k]] == MatKind.Solid)))
        {
            px[k] = x; py[k] = y; pz[k] = z;
            return false;
        }

        if(visuals[k].contact)
        {
            Vector3Int normal=default;
            normal[axis]=v>0?-1:1;
            ParticleHit(k,new Vector3Int(cx,cy,cz),normal);
        }

        // Поток из дула расходует силу один раз на первом твёрдом препятствии.
        if(visuals[k].shotPower>0 && g!=0 && reg.kind[g]==MatKind.Solid &&
            !(protectBottom && cy==0) && !w.PaneAt(hit) && w.chunkLoaded[w.ChunkOf(hit)])
        {
            float power=visuals[k].shotPower;
            visuals[k].shotPower=0;
            if(BreakLayer(hit,ref power))
            {
                if(BreakVoxel(new Vector3(cx+.5f,cy+.5f,cz+.5f),g,DebrisKind.Pierce,default,
                    new Vector3(vx[k],vy[k],vz[k]),power,1,default,visuals[k].light))
                    details[detailCount-1].group=visuals[k].group;
                ops.Clear(hit);
                ForgetDamage(hit);
                w.TouchAwake(hit);
                px[k]=x;py[k]=y;pz[k]=z;
                return false;
            }
        }

        if(open && IsLiquidId(pmat[k]) && g!=0 && reg.kind[g]==MatKind.Solid)
            w.stains.Splash(hit,pmat[k],axis,v,new Vector3(x,y,z));

        // Жидкость поглощает частицу. Капля из раны оседает при первом контакте.
        if (IsLiquidId(g) || visuals[k].bleeding)
        {
            LandCurrent(k, open && IsLiquidId(g) ? hit : -1);
            return true;
        }

        // Твёрдое: отскок по этой оси, трение по остальным
        if(pbounce[k]==0 && Mathf.Abs(v)>13 && reg.kind[pmat[k]]==MatKind.Solid)
            w.sound?.Fragment(new Vector3(x,y,z)*w.sound.Scale,pmat[k],Mathf.Abs(v)*w.sound.Scale*.041f);
        if (pbounce[k] < byte.MaxValue) pbounce[k]++;
        float bounce=visuals[k].elasticity ?? elasticity[pmat[k]] ?? restitution;
        if (axis == 0) { vx[k] = -vx[k] * bounce; vy[k] *= friction; vz[k] *= friction; }
        else if (axis == 2) { vz[k] = -vz[k] * bounce; vx[k] *= friction; vy[k] *= friction; }
        else
        {
            bool floor = vy[k] < 0f;
            vy[k] = -vy[k] * bounce;
            vx[k] *= friction; vz[k] *= friction;
            if (floor)
            {
                float sp = Mathf.Sqrt(vx[k] * vx[k] + vy[k] * vy[k] + vz[k] * vz[k]);
                if (page[k] >= maxAge || sp < landSpeed || pbounce[k] >= maxBounces)
                {
                    LandCurrent(k);
                    return true;
                }
            }
        }
        return false;
    }

    void LandCurrent(int k, int hit = -1)
    {
        // Кровь остаётся в балансе и при удалении 100% строительного мусора.
        if(visuals[k].bleeding)
        {
            var drop=LiquidMix.Pure(pmat[k],pm[k]);
            if(hit>=0 && ops.TryDeposit(hit,drop,0,w.ChunkOf(hit)) ||
                DepositBlood(new Vector3(px[k],py[k],pz[k]),drop,false))
                landedCount++;
            else { lostMass+=pm[k]; lostCount++; }
            return;
        }
        var kind = reg.kind[pmat[k]];
        if (visuals[k].shard || !returnDebrisToWorld && (kind == MatKind.Solid || kind == MatKind.Powder))
        {
            Scatter(k,true);
            if (pm[k] > 0) ops.AddDestroyed(w.ChunkOf(w.Idx(
                Mathf.Clamp((int)px[k], w.MinX, w.MaxX - 1), Mathf.Clamp((int)py[k], 0, w.sy - 1),
                Mathf.Clamp((int)pz[k], w.MinZ, w.MaxZ - 1))), pm[k]);
            discardedDebris++;
            return;
        }
        if (removalPercent >= 100 || (removalPercent > 0 && UnityEngine.Random.Range(0, 100) < removalPercent))
        {
            Scatter(k,true);
            int cell = w.Idx(Mathf.Clamp((int)px[k], w.MinX, w.MaxX - 1),
                Mathf.Clamp((int)py[k], 0, w.sy - 1), Mathf.Clamp((int)pz[k], w.MinZ, w.MaxZ - 1));
            if (pm[k] > 0) ops.AddDestroyed(w.ChunkOf(cell), pm[k]);
            landedCount++;
            return;
        }
        bool liquid = IsLiquidId(pmat[k]);
        LiquidMix mix = default;
        if (liquid)
        {
            if (!mixtures.TryGetValue(k, out mix)) mix = LiquidMix.Pure(pmat[k], pm[k]);
            // При ударе координаты частицы ещё в предыдущей (обычно пустой) клетке.
            if (hit >= 0 && ops.TryDeposit(hit, mix, pstate[k], w.ChunkOf(hit)))
            {
                MarkLanding(k,hit);
                landedCount++;
                return;
            }
        }

        int x = Mathf.Clamp(Mathf.FloorToInt(px[k]), w.MinX, w.MaxX - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(py[k]), 0, w.sy - 1);
        int z = Mathf.Clamp(Mathf.FloorToInt(pz[k]), w.MinZ, w.MaxZ - 1);
        bool solid = reg.kind[pmat[k]] == MatKind.Solid;
        int current = w.Idx(x, y, z);
        // Камень на дне вытесняет жидкость в свободную клетку над столбом.
        if (solid && IsLiquidId(w.g[current]) && Supported(x, y, z))
        {
            int top = y + 1;
            while (top < w.sy && IsLiquidId(w.g[w.Idx(x, top, z)])) top++;
            if (top < w.sy)
            {
                int above = w.Idx(x, top, z);
                if (w.g[above] == 0 && !w.PaneAt(above) && !BodyManager.IsBodyCell(w,x, top, z))
                    ops.Swap(current, above);
            }
        }
        int i = FindLanding(x, y, z, liquid, mix, solid);
        if (i < 0 || (liquid && !ops.TryDeposit(i, mix, pstate[k], w.ChunkOf(i))))
        {
            lostMass += pm[k];
            lostCount++;
            return;
        }
        if (!liquid)
        {
            if (w.mass[i] > 0) ops.Clear(i);
            ops.Create(i, pmat[k], pm[k]);
            w.state[i] = pstate[k];
            if (ops.Carries(pmat[k])) w.mass[i] = pm[k];
            if(visuals[k].represented)RemoveDetail(visuals[k].detail-1);
        }
        if(liquid)MarkLanding(k,i);
        landedCount++;
    }

    void MarkLanding(int k,int cell)
    {
        if(!visuals[k].payload || page[k]>1.6f)return;
        ops.TrackShot(cell,pmat[k],visuals[k].light);
    }

    bool CanLand(int i, bool liquid, LiquidMix mix)
    {
        if (!w.chunkLoaded[w.ChunkOf(i)] || w.PaneAt(i)) return false;
        byte g = w.g[i];
        if (!liquid) return Passable(g);
        return g == 0 || (IsLiquidId(g) && w.Mixture(i).CanCombine(mix));
    }

    // Для твёрдой частицы проверяем опору непосредственно под местом посадки.
    bool Supported(int x, int y, int z)
    {
        if (BodyManager.IsBodyCell(w,x, y, z)) return false;
        if (y == 0) return true;
        byte below = w.g[w.Idx(x, y - 1, z)];
        return below != 0 && below < reg.n && (reg.kind[below] == MatKind.Solid || reg.kind[below] == MatKind.Powder);
    }

    int FindLanding(int x, int y, int z, bool liquid, LiquidMix mix, bool solid)
    {
        int i0 = w.Idx(x, y, z);
        if (CanLand(i0, liquid, mix) && (!solid || Supported(x, y, z))) return i0;

        int bi = -1;
        float bd = float.MaxValue;
        int R = landRadius;
        for (int dz = -R; dz <= R; dz++)
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    int xx = x + dx, yy = y + dy, zz = z + dz;
                    if (!w.In(xx, yy, zz)) continue;
                    float dd = dx * dx + dy * dy * 1.5f + dz * dz;
                    if (dd >= bd) continue;
                    int i = w.Idx(xx, yy, zz);
                    if (CanLand(i, liquid, mix) && (!solid || Supported(xx, yy, zz))) { bi = i; bd = dd; }
                }
        return bi;
    }

}
