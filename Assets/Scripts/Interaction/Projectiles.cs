using UnityEngine;
using UnityEngine.Rendering;
using CellRules;

// Контакт двух материалов без временной записи летящего вокселя в сетку.
// Для пары поддерживаем прямые превращения X/Y, без операций над соседями.
internal static class ShotContact
{
    internal static bool React(MaterialRegistry reg, ref byte body, ref byte effect,
        float mass, ref byte state, uint seed, bool impact)
    {
        if (body == 0 || effect == 0 || body >= reg.n || effect >= reg.n) return false;
        var rule = reg.contacts[body * reg.n + effect];
        if (rule == null || rule.sets.Length == 0) return false;
        bool first = rule.mx == body;
        var a = first ? rule.x : rule.y;
        var b = first ? rule.y : rule.x;
        if (a.spaces.Count != 0 || b.spaces.Count != 0 ||
            !a.Check(mass, state) || !b.Check(reg.kind[effect] == MatKind.Liquid ? 1 : 0, 0)) return false;
        // В полёте вес задаёт вероятность за тик. При единственном ударе
        // выбираем один из ненулевых исходов пропорционально его весу.
        float roll = RuleBook.Roll(seed);
        if (impact) roll *= rule.thresholds[rule.thresholds.Length - 1];
        int k = 0;
        while (k < rule.sets.Length && roll >= rule.thresholds[k]) k++;
        if (k == rule.sets.Length) return false;
        var set = rule.sets[k];
        foreach (var result in set)
            if (result.src.action != ResultAction.SetMaterial ||
                (result.src.target != ResultTarget.X && result.src.target != ResultTarget.Y)) return false;
        byte old = body, oldEffect = effect, oldState = state;
        foreach (var result in set)
        {
            var row = result.src;
            seed = RuleBook.Mix(seed + 1);
            if (RuleBook.Roll(seed) >= row.chance) continue;
            if ((row.target == ResultTarget.X) != first) { effect = result.mat; continue; }
            body = result.mat;
            state = row.stateMode switch
            {
                StateSetMode.Keep => state,
                StateSetMode.Set => (byte)row.stateMin,
                StateSetMode.Random => (byte)(row.stateMin + RuleBook.Mix(seed) % (uint)(1 + row.stateMax - row.stateMin)),
                _ => (byte)0
            };
        }
        return old != body || oldEffect != effect || oldState != state;
    }
}

// Снаряды: физические объекты, летящие по клеткам мира.
// Позиции и скорости в клетках. Вызывать только когда фоновый тик не идёт.
public partial class Projectiles
{
    struct P
    {
        public Vector3 pos, vel;
        public GunRound round;
        public Vector3 target, side;
        public float age, distance, wave, nextTrail, farRange;
        public byte trail, body, effect, state;
        public float nextReaction,nextSeek, spiral;
        public Vector3 barrel;
        public Vector3? lastFree;
        public bool tracking,launched;
        public int samples;
        public int source;
        public ImpactWaves.Group lightGroup;
        public bool Neon => NeonShot(source,round);
        public bool passed,waiting;
        public uint seed;
        public ShotAppearance look;
        public float nextLight;
        public Vector3 trailStart;
    }

    static bool NeonShot(int source,GunRound r) =>
        source==0 || r.glow || r.effect!=0 || r.Carrier && r.payload!=GunCard.Buckshot;

    readonly CellOperations ops;
    readonly MaterialLibrary library;
    MaterialPropertyBlock props;
    readonly Vector4[] colors = new Vector4[1023];
    readonly Vector4[] cores = new Vector4[1023], edges = new Vector4[1023], coats = new Vector4[1023];
    readonly ShotEffects fx = new();
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;

    P[] a = new P[256];
    int count;
    uint sequence;

    Mesh mesh;
    Material mat;
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    internal Shotgun owner;
    internal System.Action<float> blocked;
    internal System.Action hitActor;
    internal float FarRangeCells => fromEyes ? fp?.combat?.FarRangeCells ?? 0 : 0;
    internal bool HasFarShots
    {
        get
        {
            foreach(var b in flying)if(b.farRange>0)return true;
            for(int i=0;i<count;i++)if(a[i].farRange>0)return true;
            return false;
        }
    }
    // Учитываем номинальный ход. Дуга с поправкой на тяжесть чуть длиннее
    // прямой от ствола до цели, в том числе у самой границы обзора.
    static float FlightTime(float range,float speed)=>Mathf.Min(6,range/Mathf.Max(1,speed));
    public int Count { get { return count; } }

    public Projectiles(VoxelWorld world, MaterialRegistry registry, FreeParticles particles, CellOperations operations, MaterialLibrary lib)
    {
        ops = operations; library = lib; w = world; reg = registry; fp = particles;
        fx.waves=new ImpactWaves(w,reg);
        if(fp!=null) fp.waves=fx.waves;
    }

    void InitGraphics()
    {
        props = new MaterialPropertyBlock();
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);

        mat = new Material(Shader.Find("Hidden/ShotVoxel"));
        mat.enableInstancing = true;
    }

    const float FlashDuration = .139f;
    internal bool fromEyes;
    float FlashTime => fromEyes ? .064f : FlashDuration;
    struct Flash
    {
        public Vector3 tip;
        public Quaternion rotation;
        public float age,phase,pressure;
        public int muzzle;
        public bool resident;
        public ShotAppearance look;
    }
    readonly System.Collections.Generic.List<Flash> flashes = new();
    readonly Flash[] mountedFlashes=new Flash[3];
    int mountedCount;
    internal int FlashCount => flashes.Count;

    // В F2 нет стрелка со скелетом. Отдача двигает только изображение
    // ружья и начало пламени, точки выстрела остаются в сетке полигона.
    internal Vector3 RangeKick(ref Quaternion aim)
    {
        float force=0;
        foreach(var f in flashes)
        {
            if(f.resident)continue;
            float t=f.age/FlashDuration;
            force+=f.pressure*9.48f*t*(1-t)*(1-t)*(1-t);
        }
        force=Mathf.Min(force,1.55f)*(owner?.damper==true?.54f:1);
        var rest=aim;
        aim*=Quaternion.Euler(-6.5f*force,0,0);
        return (aim*Vector3.forward-rest*Vector3.forward)*6-rest*Vector3.forward*(.86f*force);
    }

    internal void MuzzleFlash(Vector3 tip, Vector3 direction,GunRound round=default,int muzzle=-1,bool resident=false,int copies=1)
    {
        if(direction.sqrMagnitude<.0001f)return;
        flashes.Add(new Flash { tip = tip, rotation = Quaternion.LookRotation(direction),
            muzzle=muzzle,resident=resident,phase=Noise01()*Mathf.PI*2,
            pressure=resident?1:ShotAppearance.Pressure(round,copies),
            look=resident ? new ShotAppearance(new Color(1,.51f,.12f),GunCard.Blast,false,0,null)
                : ShotAppearance.Resolve(round,library,reg) });
        Powder(tip,direction.normalized,flashes[^1].look.edge);
        if(!resident)MuzzleSpray(flashes[^1]);
    }

    // У полигона своя камера и слой. Свет, дым и следы не попадают в активный мир.
    internal Camera rangeCamera;
    int EffectLayer=>rangeCamera?31:0;
    float EffectScale(VoxelRenderer renderer)=>renderer?.voxelSize??WeaponRange.Unit;

    internal void RenderEffects(VoxelRenderer renderer, float dt,WeaponMount mount=null,Vector3 rangeKick=default)
    {
        haloCount=0;
        strokeCount=0;
        mountedCount=0;
        strokeUnit=EffectScale(renderer);
        for (int i = 0; i < count; i++)
            if(a[i].launched && a[i].Neon)
            {
                ref var p=ref a[i];
                bool pellet=p.round.payload==GunCard.Buckshot;
                if(!p.waiting)
                    Streak(p.trailStart,p.pos,pellet?.54f:Mathf.Clamp(p.round.size,.29f,.54f)*3.6f,p.look.core,-1.34f);
                if(!pellet || (p.seed&3)==0) renderer?.WeaponLight(p.pos,p.look.core,p.look.intensity*(pellet?.7f:2.1f));
                Halo(p.pos,EffectScale(renderer),p.look.core,pellet?3.1f:5.7f+p.round.size,
                    (pellet?.43f:.93f)*p.look.intensity,true);
            }

        // Рисуем после выстрелов обеих сторон, даже если снаряд уже попал в цель.
        int n = 0;
        for (int i = flashes.Count-1; i >= 0; i--)
        {
            var f = flashes[i];
            float duration=f.resident?.073f:FlashTime;
            float t=f.age/duration;
            var origin=f.tip+f.rotation*Vector3.forward;
            float pressure=1-Mathf.SmoothStep(0,1,t);
            renderer?.WeaponLight(origin,f.look.core,(f.resident?4:(fromEyes?6:15)*f.pressure)*pressure);
            Halo(origin,EffectScale(renderer),f.look.core,f.resident?4:fromEyes?3:10,
                (f.resident?.7f:fromEyes?.65f:1.75f)*pressure);
            // У игрока окончательное положение стволов станет известно в событии Posed.
            if(!f.resident && f.muzzle>=0 && mount?.Ready==true && mountedCount<mountedFlashes.Length)
                mountedFlashes[mountedCount++]=f;
            else DrawMuzzle(f,t,f.tip+(f.resident?Vector3.zero:rangeKick));
            f.age += dt;
            if (f.age >= duration) flashes.RemoveAt(i);
            else flashes[i] = f;
        }
        DrawDebris(EffectScale(renderer),ref n);
        DrawEffects(renderer,ref n);
        DrawMotes(strokeUnit,ref n);
        if (n > 0) Draw(n,true);
        DrawHalos();
        DrawSmoke(strokeUnit);
        DrawStreaks();
    }

    public void Clear() { count = mountedCount = 0; flashes.Clear(); emitters.Clear(); fx.Clear(); ClearDebris(); ClearGraphs(); ops.weaponResidue=null; }

    public void Dispose()
    {
        ClearGuidance();
        ClearDebris();
        if(fp?.waves==fx.waves)fp.waves=null;
        fx.waves.Clear();
        if(mat) Object.Destroy(mat);
        if(haloMaterial) Object.Destroy(haloMaterial);
        if(streakMaterial) Object.Destroy(streakMaterial);
        if(limbMaterial) Object.Destroy(limbMaterial);
        if(w.rangeBodies) w.rangeBodies.CloseRange();
    }

    public void Spawn(Vector3 start, Vector3 velocity, Vector3 target, GunRound round, Vector3 barrel = default,int source=0)
        => SpawnVolley(start,velocity,target,round,barrel,source,null);

    internal void SpawnVolley(Vector3 start,Vector3 velocity,Vector3 target,GunRound round,Vector3 barrel,
        int source,ImpactWaves.Group group)
    {
        // Старые программы песочницы и персонажей передают только тип заряда.
        if(round.volume<=0) round.volume=1;
        if(round.impulse<=0) round.impulse=1;
        if (count == a.Length) System.Array.Resize(ref a, count * 2);
        byte body = round.material != null ? round.materialId : GunMaterial.Resolve(round.body, library, reg);
        var p = new P {
            pos = start, vel = velocity, target = target, round = round, body = body, source=source, lightGroup=group,
            farRange=source==0 ? FarRangeCells : 0,
            effect = round.effect, seed = RuleBook.Mix(++sequence),
            side = Vector3.Cross(Vector3.up, velocity).normalized,
            look = NeonShot(source,round) ? ShotAppearance.Resolve(round,library,reg) : default,
            nextLight = .65f,
            trail = GunMaterial.Resolve(round.trail, library, reg),
            nextTrail = 3/round.Rate
        };
        if(round.delay>0)
        {
            p.barrel=barrel;
            Enqueue(p);
            return;
        }
        p.launched=true;
        // Если ствол упирается в стену, попадание происходит перед срезом.
        bool open=round.payload==GunCard.Open;
        bool instant=round.trigger==GunCard.Immediate;
        int steps = Mathf.CeilToInt(barrel.magnitude * 4);
        for (int i = 1; i <= steps; i++)
        {
            BodyManager.ShootCloth(w, p.pos, barrel / steps, p.vel.magnitude);
            var before=p.pos;
            p.pos = start + barrel * ((float)i / steps);
            var c = Vector3Int.FloorToInt(p.pos);
            if (w.In(c.x,c.y,c.z) &&
                Blocked(c,p))
            {
                p.lastFree=before;
                if(open) { p.pos=before;Release(p,false); }
                else if(instant) Finish(p,GunCard.Immediate);
                else if(!ContactStage(p,before))
                {
                    if(Deflect(ref p,c,before)) Enqueue(p);
                    else Finish(p,GunCard.Contact);
                }
                return;
            }
            if (!open && !instant && HitActor(p,before)) return;
        }
        if(open) {Release(p,false);return;}
        if(instant) {Finish(p,GunCard.Immediate);return;}
        p.trailStart=p.pos;
        if (!ReactInFlight(ref p)) a[count++] = p;
    }

    bool ReactInFlight(ref P p)
    {
        if (p.effect == 0 || p.age < p.nextReaction) return false;
        p.nextReaction += 1f / Mathf.Max(1, reg.StepsPerSecond);
        byte effect = p.effect, body = p.body;
        p.seed = RuleBook.Mix(p.seed + 1);
        if (!ShotContact.React(reg, ref p.body, ref p.effect, ops.IsLiquid(body) ? 1 : 0,
            ref p.state, p.seed, false)) return false;
        if (p.body == 0)
        {
            fx.Flash(p.pos,p.look.core,.63f,3);
            return true;
        }
        if (p.body != body)
        {
            // Например, Oil + Fire: порция топлива сгорела, огонь остаётся в мире.
            if (p.body == effect || reg.kind[p.body] == MatKind.Effect || reg.kind[p.body] == MatKind.Gas)
            {
                Deposit(p.pos, p.body, p.state);
                return true;
            }
            p.round.material = library.materials[p.body].Copy();
            p.round.materialId = p.body;
        }
        if(p.body!=body || p.effect!=effect)
            p.look=Appearance(p);
        return false;
    }

    void Deposit(Vector3 pos, byte id, byte state = 0,float amount=1,Color tint=default)
    {
        if (id == 0) return;
        var c = Vector3Int.FloorToInt(pos);
        if (!w.In(c.x,c.y,c.z) || BodyManager.IsBodyCell(w,c.x,c.y,c.z)) return;
        int i = w.Idx(c.x,c.y,c.z);
        if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || w.PaneAt(i)) return;
        ops.Create(i,id,amount);
        w.state[i] = state;
        if (ops.IsLiquid(id)) ops.AddCreated(i >> VoxelWorld.ChunkShift, amount);
        if(tint.a==0)tint=ShotAppearance.Neon(library.materials[id].color,Color.cyan);
        if(reg.kind[id] is MatKind.Liquid or MatKind.Gas or MatKind.Effect)
            ops.TrackShot(i,id,tint);
        fx.Cell(Center(c),tint,.21f,1.045f);
    }

    void ConvertCells(Vector3Int center,byte material,float radius,Color color)
    {
        if(material==0 || material>=reg.n) return;
        fp.combat?.Convert((Vector3)center+Vector3.one*.5f,radius,material,library);
        int reach=Mathf.CeilToInt(radius);
        for(int y=-reach;y<=reach;y++)
        for(int z=-reach;z<=reach;z++)
        for(int x=-reach;x<=reach;x++)
        {
            if(x*x+y*y+z*z>radius*radius) continue;
            var q=center+new Vector3Int(x,y,z);
            if(q.y<=0 || !w.In(q.x,q.y,q.z)) continue;
            int i=w.Idx(q.x,q.y,q.z);
            if(!w.chunkLoaded[w.ChunkOf(i)]) continue;
            if(w.PaneAt(i) && reg.glass!=0 && material!=reg.glass)
            {
                // Цельный лист заменяется клетками стекла. Меняется только зона попадания.
                var pane=w.panes.At(i);
                w.panes.Break(pane,null,default);
                foreach(var cell in pane.area.allPositionsWithin)
                {
                    if(!w.In(cell.x,cell.y,cell.z)) continue;
                    int at=w.Idx(cell.x,cell.y,cell.z);
                    if(w.g[at]==0 && w.chunkLoaded[w.ChunkOf(at)]) ops.Create(at,reg.glass);
                }
            }
            if(BodyManager.IsBodyCell(w,q.x,q.y,q.z))
            {
                if(BodyManager.ConvertBody(w,i,material,fp.hull))
                {
                    if(w.g[i]==0)Deposit(Center(q),material,tint:color);
                    else fx.Cell(Center(q),color);
                }
                continue;
            }
            byte old=w.g[i];
            if(old==0 || old==material || old==fp.hull || float.IsInfinity(reg.strength[old]) || w.PaneAt(i)) continue;
            ops.Transform(i,material);
            fx.Cell(Center(q),color,.22f,1.035f,(q-center).magnitude*.014f);
            fp.ForgetDamage(i);
            w.TouchAwake(i);
        }
        BodyManager.FinishConversion(w);
    }

    void Trace(Vector3 pos,byte id,float amount,int step)
    {
        if(id==0 || id>=reg.n) return;
        bool liquid=ops.IsLiquid(id);
        // Остаток малых доз накапливается вдоль пути. Минимальный поток жидкости — ¼ клетки.
        float quantum=liquid ? .25f : 1;
        float dose=(Mathf.Floor(step*amount/quantum)-Mathf.Floor((step-1)*amount/quantum))*quantum;
        if(dose<=0) return;
        if(reg.kind[id] is MatKind.Gas or MatKind.Effect) Deposit(pos,id);
        else if(fp?.TryAddTrail(pos,id,default,dose)==true)
            fp.IlluminateLast(ShotAppearance.Neon(library.materials[id].color,Color.cyan));
    }

    bool Blocked(Vector3Int p,P shot)
    {
        int i=w.Idx(p.x,p.y,p.z);
        return (shot.round.payload==GunCard.Absorber && w.g[i]!=0 && reg.kind[w.g[i]]==reg.kind[shot.body]) ||
            !Passable(reg,w.g[i],shot.effect) || w.PaneAt(i) || BodyManager.IsBodyCell(w,p.x,p.y,p.z);
    }

    internal static bool Passable(MaterialRegistry reg,byte id,byte effect)
    {
        if (id == 0) return true;
        return id < reg.n && (reg.kind[id] == MatKind.Gas || (reg.kind[id] == MatKind.Plant && !reg.blockingPlant[id]) ||
            (id == effect && reg.kind[id] == MatKind.Effect));
    }

    void Remove(int k)
    {
        a[k] = a[count - 1];
        count--;
    }

    public void Step(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        fx.Step(dt);
        StepDebris(dt);
        ops.DrainShots(fx,dt);
        if(w.rangeBodies) w.rangeBodies.StepRange(dt);
        TickEmitters(dt);
        // Заряд на таймере, добавленный в Finish, должен получить следующий шаг ровно один раз.
        var combat=fp?.combat;
        combat?.BeginShots();
        try { StepGraphs(dt);for(int k=count-1;k>=0;k--) if(Advance(k,dt)) Remove(k); }
        finally { combat?.FinishShots(); }
    }

    bool HitActor(P p,Vector3 before)
    {
        (PlayerController body,float mass) contact=default;
        TissueShot shape=default;
        if(fp?.combat!=null && p.round.size>0 && p.vel!=default && p.pos!=before)
        {
            // Снаряд прежней мастерской рисуется одним кубом с ребром round.size.
            var rotation=Quaternion.LookRotation(p.vel);
            var step=p.pos-before;
            var hit=fp.combat.FirstActor(before,step,Vector3.one*p.round.size,rotation,false,
                source:p.source,surfacesOnly:true);
            if(hit.body!=null)
            {
                p.pos=hit.point;
                contact=(hit.body,hit.mass);
                if(hit.body.life.tissue!=null)
                    shape=TissueShot.Cube(before+step*hit.time,rotation,step.normalized,fp.combat.GraphUnit,
                        p.round.size,p.round.power,p.round.tissueMultiplier>0?p.round.tissueMultiplier:1);
            }
        }
        else if(fp?.combat!=null)p.pos=fp.combat.FirstTissue(before,p.pos,p.source,out contact);
        if(p.round.onImpact!=null && fp?.combat!=null && fp.combat.HasTarget(p.pos,p.source))
            return ContactStage(p,before,actor:true);
        if((p.round.payload is GunCard.Exchange or GunCard.Compressor) && fp?.combat!=null && fp.combat.HasTarget(p.pos,p.source))
        {
            Finish(p,GunCard.Contact,true);
            return true;
        }
        if (fp?.combat == null || !fp.combat.Projectile(p.pos,p.vel,p.round,p.body,p.effect,p.source,
            contact:contact,shape:shape)) return false;
        Finish(p,GunCard.Contact,true);
        return true;
    }

    ImpactWaves.Scope ContactWave(P p,Vector3Int cell)
    {
        if(!p.Neon)return default;
        var normal=p.lastFree.HasValue ? Vector3Int.FloorToInt(p.lastFree.Value)-cell : Vector3Int.zero;
        if(normal.sqrMagnitude!=1)normal=Axis(-p.vel);
        return fx.waves.Begin(cell,normal,p.lightGroup,p.round.payload==GunCard.Buckshot,
            p.round.payload is GunCard.Convert or GunCard.Blast);
    }

    void Finish(P p, GunCard cause, bool actor = false)
    {
        GunRound r = p.round;
        bool payload = r.trigger == cause;
        var c = Vector3Int.FloorToInt(p.pos);
        if (!w.In(c.x,c.y,c.z)) return;
        bool blast = r.Explodes(cause);
        // Персонаж может стоять вплотную к стене или частично внутри её клетки.
        // Не ищем в этой клетке поверхность, если первым остановил снаряд персонаж.
        using var contact=actor?default:ContactWave(p,c);
        var face=actor?p.pos:p.lastFree??p.pos;
        if(!actor && p.Neon && cause==GunCard.Contact && !p.waiting && r.ContactEnergy>0)
        {
            int index=w.Idx(c.x,c.y,c.z);
            byte material=w.PaneAt(index)?reg.glass:w.g[index];
            if(material==0 && BodyManager.ContactMaterial(w,index,out byte id,out _))material=id;
            var normal=Vector3Int.FloorToInt(face)-c;
            SurfaceSpray(face,normal.sqrMagnitude==1?(Vector3)normal:-p.vel.normalized,
                material,p.look.edge,r.payload==GunCard.Buckshot);
        }
        if(!actor && cause==GunCard.Contact && p.lastFree.HasValue && ops.IsLiquid(p.body))
        {
            var before=Vector3Int.FloorToInt(face);
            int axis=c.x!=before.x?0:c.y!=before.y?1:2;
            w.stains?.Splash(w.Idx(c.x,c.y,c.z),p.body,axis,p.vel[axis],p.pos);
        }
        if(p.Neon && !p.waiting && p.distance>0)EndTrail(p,face);
        if(actor && p.Neon && cause==GunCard.Contact && !p.waiting && r.ImpactDamage>0 &&
            r.payload!=GunCard.Compressor)
            fx.Burst(p.pos,-p.vel,p.look.Impact,GunCard.Contact,r.payload==GunCard.Buckshot?.76f:1,
                (p.seed&1023)*.006135923f);
        if(blast)
        {
            if(!actor)fx.Flash(face,p.look.Impact,Mathf.Clamp(r.radius*.55f,1,3),17);
            Pulse(p,face,GunCard.Blast,-p.vel);
        }
        else if(r.payload==GunCard.Buckshot && cause==GunCard.Contact)
            Pulse(p,face,GunCard.Buckshot,-p.vel);
        if (p.source == 0 && cause == GunCard.Contact && owner != null)
        {
            if (actor && r.payload!=GunCard.Compressor) hitActor?.Invoke();
            int at = w.Idx(c.x,c.y,c.z);
            byte target = actor || BodyManager.IsBodyCell(w,c.x,c.y,c.z) || w.IsMixed(at) ? (byte)0 :
                w.PaneAt(at) ? reg.glass : w.g[at];
            owner.Contact(r,p.pos,target);
            if (fp != null && target != 0 && target == fp.hull && r.ContactEnergy < fp.HullThreshold)
            {
                blocked?.Invoke(fp.HullThreshold-r.ContactEnergy);
                w.sound?.Play("Latch",SoundBus.Weapon,p.pos*w.sound.Scale,.52f,10,local:true);
            }
        }
        if (blast)
        {
            w.sound?.Blast(p.pos*w.sound.Scale,r.radius);
            fp.combat?.Blast(p.pos,r.radius,r.BlastDamage);
        }
        else if(cause==GunCard.Contact) w.sound?.Hit(p.pos*w.sound.Scale,actor);
        if((r.trigger is GunCard.Timer or GunCard.Remote or GunCard.Expiry) && cause==GunCard.Contact)
        {
            // Снаряд остаётся у препятствия до срабатывания. Не наносить удар повторно.
            if(count==a.Length) System.Array.Resize(ref a,count*2);
            p.waiting=true;
            a[count++]=p;
            return;
        }
        if(payload && Special(p,c)) return;
        if(payload && r.payload is GunCard.Deposit or GunCard.Reflector)
        {
            fx.Flash(face,p.look.Impact,1.17f);
            Pulse(p,face,r.payload,-p.vel);
        }
        if(!actor && cause==GunCard.Contact && fp!=null && fp.Breach(c,p.vel,r.ContactEnergy,default))
        {
            if(blast) Release(p,true);
            else if(payload && r.payload==GunCard.Deposit && reg.kind[p.body]!=MatKind.Solid)
                Deposit(p.pos-p.vel.normalized,p.body,0,r.volume,p.look.core);
            return;
        }
        bool reacted = actor;
        if (!actor && cause == GunCard.Contact)
        {
            int i = w.Idx(c.x,c.y,c.z);
            byte target = w.g[i], state = w.state[i];
            byte source = p.effect != 0 ? p.effect : p.body;
            if (BodyManager.IsBodyCell(w,c.x,c.y,c.z))
            {
                int first=fp.count,detail=fp.DetailCount;
                reacted = BodyManager.ReactToShot(w, i, source, p.seed, fp, p.vel);
                if(p.Neon) fp.IlluminateDebris(first,detail,default);
            }
            else if (!w.IsMixed(i) && ShotContact.React(reg, ref target, ref source, w.mass[i], ref state, p.seed, true)
                && (target != w.g[i] || state != w.state[i]))
            {
                ops.Transform(i, target);
                w.state[i] = state;
                w.TouchAwake(i);
                reacted = true;
            }
        }
        if ((cause == GunCard.Contact && !reacted) || blast)
            fp.Explode(c.x,c.y,c.z,r.radius,r.Energy(cause),.6f,p.vel,p.Neon && !actor?fx:null,
                default,blast?DebrisKind.Blast:DebrisKind.Pellet);
        if(blast) Release(p,true);
        if(payload && r.payload is GunCard.Deposit or GunCard.Reflector) Fill(p,r.volume);
    }

    void EndTrail(P p,Vector3 end)
    {
        var segment=end-p.trailStart;
        if(segment.sqrMagnitude>.001f)
            fx.Trail(end,p.look.core,p.round.size,segment,p.round.payload==GunCard.Buckshot);
    }

    bool Advance(int k, float dt)
    {
        P p = a[k];
        GunRound r = p.round;
        if(r.delay>0)
        {
            p.round.delay=Mathf.Max(0,r.delay-dt);
            if(p.round.delay==0 && !p.launched)
            {
                SpawnVolley(p.pos,p.vel,p.target,p.round,p.barrel,p.source,p.lightGroup);
                return true;
            }
            a[k]=p;
            return false;
        }
        if(p.waiting)
        {
            if(r.trigger==GunCard.Remote) return false;
            p.age+=dt;
            if(p.age>=(r.trigger==GunCard.Expiry?1:r.TimerSeconds)-1e-6f) { Finish(p,r.trigger);return true; }
            a[k]=p;
            return false;
        }
        if(r.seek!=0 && p.age>=p.nextSeek) Seek(ref p);
        Vector3 to = p.target - p.pos;
        if(r.returning && p.age>=.22f*r.Duration)
        {
            to=ownerPosition-p.pos;
            if(to.sqrMagnitude<=2) return true;
            p.vel=to.normalized*r.speed;
        }
        else if(p.tracking) p.vel=to.normalized*r.speed;
        else if (r.guided && Vector3.Dot(to,p.vel) > 0)
            p.vel = Vector3.RotateTowards(p.vel,to.normalized * r.speed,dt * 4,0);
        // Заканчиваем шаг точно на таймере. Ускорение действует вдоль всей
        // дуги, иначе при низком FPS пуля систематически проходит ниже прицела.
        bool timer = r.trigger == GunCard.Timer && p.age + dt >= r.TimerSeconds - .000001f;
        if (timer) dt = Mathf.Max(0,r.TimerSeconds-p.age);
        float life=p.farRange>0 ? FlightTime(p.farRange,r.speed) : float.PositiveInfinity;
        if(p.age>=life)return true;
        dt=Mathf.Min(dt,life-p.age);
        int n = Mathf.Max(1, Mathf.CeilToInt((p.vel.magnitude + r.gravity*dt + 24) * dt * 2));
        for (int s = 0; s < n; s++)
        {
            float h = dt / n;
            p.age += h;
            float wave = r.sine ? Mathf.Sin(p.age * 24) : 0;
            Vector3 step = p.vel * h + p.side * (wave - p.wave);
            if(r.spiral)
            {
                float vertical=Mathf.Cos(p.age*20)-1;
                step+=Vector3.up*(vertical-p.spiral)+p.side*(Mathf.Sin(p.age*20)-Mathf.Sin((p.age-h)*20));
                p.spiral=vertical;
            }
            step.y -= .5f * r.gravity * h * h;
            p.vel.y -= r.gravity * h;
            p.wave = wave;
            p.distance += step.magnitude;
            var before=p.pos;
            p.pos += step;
            if(r.returning && p.age>=.22f*r.Duration && (p.pos-ownerPosition).sqrMagnitude<2) return true;
            var c = Vector3Int.FloorToInt(p.pos);
            bool inside=c.y>=w.sy ? w.ContainsXZ(c.x,c.z) : Loaded(c,out _);
            if (c.y<0 || !inside && p.farRange<=0) return true;
            if (inside) BodyManager.ShootCloth(w,before,step,p.vel.magnitude);
            if (p.Neon && p.distance>=p.nextLight)
            {
                EndTrail(p,before);
                p.trailStart=before;
                p.nextLight=p.distance+Mathf.Max(.72f,p.vel.magnitude*(r.payload==GunCard.Buckshot?.021f:.012f));
            }
            if (inside && c.y < w.sy && Blocked(c,p))
            {
                p.lastFree=before;
                if(ContactStage(p,before)) return true;
                if(Deflect(ref p,c,before)) {a[k]=p;return false;}
                Finish(p,GunCard.Contact);
                return true;
            }
            if(inside && HitActor(p,before)) return true;
            if(p.farRange>0 && fp.combat.FarHit(before,p.pos,p.vel,r))return true;
            if(!inside)
            {
                // За окном нет ячеек для следов. Не воспроизводим их при возврате.
                p.nextTrail=Mathf.Max(p.nextTrail,p.distance+3/r.Rate);
                continue;
            }
            if(ReactInFlight(ref p))return true;
            while (p.trail != 0 && p.distance >= p.nextTrail)
            {
                Vector3 pos = p.pos - p.vel.normalized * 2;
                int sample=++p.samples;
                if(r.trails==null) Trace(pos,p.trail,1,sample);
                else foreach(var t in r.trails)
                    TrailAt(p,t,sample,pos);
                p.nextTrail += 3/r.Rate;
            }
            if(p.source!=0 && p.distance>=r.range) return true;
        }
        if(p.age>=life-.000001f)return true;
        if(p.source!=0 && !p.passed) w.sound?.Pass(p.pos*w.sound.Scale,ref p.passed);
        if (timer && p.age >= r.TimerSeconds - .000001f) Finish(p,GunCard.Timer);
        else if (r.trigger==GunCard.Expiry && p.age>=1) Finish(p,GunCard.Expiry);
        else { a[k] = p; return false; }
        return true;
    }

    void Draw(int n, bool projectile = false,Mesh shape=null)
    {
        if (props == null) InitGraphics();
        // У деталей оружия альфа — непрозрачность, у снарядов — свечение.
        if (!projectile) for (int i = 0; i < n; i++) colors[i].w = 0;
        props.SetFloat("_KeepInView",projectile && !rangeCamera ? 0 : 1);
        props.SetVectorArray("_Tint", colors);
        props.SetVectorArray("_ShotCore",cores);
        props.SetVectorArray("_ShotEdge",edges);
        props.SetVectorArray("_ShotCoat",coats);
        Graphics.DrawMeshInstanced(shape?shape:mesh, 0, mat, buf, n, props, ShadowCastingMode.Off, false,EffectLayer,rangeCamera);
        System.Array.Clear(cores,0,n);
        System.Array.Clear(edges,0,n);
        System.Array.Clear(coats,0,n);
    }

    public void DrawAttachments(WeaponMount mount, Shotgun gun)
    {
        if(mountedCount>0)
        {
            strokeCount=0;
            for(int i=0;i<mountedCount;i++)
            {
                var f=mountedFlashes[i];
                var live=mount.Muzzle(f.muzzle)/strokeUnit;
                DrawMuzzle(f,Mathf.Clamp01(f.age/FlashTime),(live-f.tip).sqrMagnitude<16 ? live : f.tip);
            }
            mountedCount=0;
            DrawStreaks();
        }
        var axis=mount.Left.rotation;
        var tip=(mount.Left.position+mount.Right.position)*.5f;
        float unit=mount.Scale;
        int n=GunGeometry.Attachments(gun,library,reg,tip,axis,unit,mount.Handle.position,
            mount.Handle.rotation,gun.triple?mount.Muzzle(2):default,buf,colors);
        void Box(Vector3 center, Vector3 size, Color tint)
        {
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(center, axis, size * unit);
        }
        for(int side=0;side<gun.Muzzles;side++)
        {
            var origin=mount.Muzzle(side);
            if(gun.Manual && gun.OpenAmount>.05f)
            {
                bool feeding=!gun.HasRound(side) && gun.InsertSide==side && gun.InsertWeight>0;
                float travel=feeding ? 1-gun.InsertWeight : 0;
                if(gun.HasRound(side) || feeding || (gun.Spent&(1<<side))!=0)
                {
                    var breech=mount.Breech(side);
                    Vector3 rim=breech+axis*new Vector3(-travel*.7f,travel*.9f,-.08f-travel*1.7f)*unit;
                    Box(rim+axis*Vector3.forward*.43f*unit,new Vector3(.38f,.38f,.84f),
                        new Color(.78f,.11f,.045f));
                    Box(rim,new Vector3(.47f,.47f,.19f),new Color(.98f,.7f,.28f));
                }
            }
            int slot=gun.Next;
            if(gun.Manual) slot=side;
            else if(!gun.volley) while(slot<gun.programs.Length && slot%gun.Muzzles!=side)slot++;
            bool loaded=gun.Manual ? gun.HasRound(side) :
                slot<gun.programs.Length && (gun.Remaining<=0 || gun.ReloadProgress>=Shotgun.InsertAt);
            if(fromEyes && gun.nodes!=null)
            {
                // Латунные метки на казённой части поднимаются только
                // над заряженными стволами и следуют за шарниром.
                if(side<gun.nodes.barrels.Count && gun.nodes.barrels[side].Ready)
                {
                    var latch=mount.Breech(side)+axis*new Vector3(0,.29f,.62f)*unit;
                    Box(latch,new Vector3(.16f,.08f,.36f),new Color(.84f,.62f,.27f));
                }
            }
            else if(loaded)
            {
                var look=ShotAppearance.Resolve(gun.Preview(slot).round,library,reg);
                cores[n]=Radiance(look.core,1.9f);
                Box(origin+axis*new Vector3(0,.27f,-3.9f)*unit,new Vector3(.32f,.16f,.74f),look.core);
            }
            foreach(var flash in flashes) if(flash.muzzle==side)
            {
                float t=flash.age/FlashTime;
                cores[n]=Radiance(flash.look.core,4*(1-t));
                Box(origin+axis*new Vector3(0,.3f,-4f*(1-t))*unit,new Vector3(.44f,.14f,.8f),flash.look.core);
            }
        }
        if (n > 0) Draw(n);
    }

    public void DrawGun(Vector3 origin, Quaternion aim, float vs, Shotgun gun)
    {
        Draw(GunGeometry.Fallback(origin,aim,vs,gun,library,reg,buf,colors,gun.OpenAmount));
    }

    public void Render(float vs)
    {
        if(flying.Count!=0)RenderGraphs(vs);
        if (count == 0) return;
        int n = 0;
        for (int k = 0; k < count; k++)
        {
            if(!a[k].launched || !a[k].Neon) continue;
            Vector3 v = a[k].vel;
            Quaternion rot = v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;
            float sz = a[k].round.size * vs;
            var look = a[k].look;
            Color tint = look.surface;
            tint.a = 0;
            cores[n]=Radiance(look.core,look.intensity*1.35f);
            edges[n]=Radiance(look.edge,5.2f);
            if(look.Coated) coats[n]=look.coat;
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(a[k].pos * vs, rot, Vector3.one*sz);
            if (n == buf.Length)
            {
                Draw(n, true);
                n = 0;
            }
        }
        if (n > 0)
            Draw(n, true);
    }
}
