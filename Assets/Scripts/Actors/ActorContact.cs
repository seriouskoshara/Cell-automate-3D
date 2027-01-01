using UnityEngine;

// Между тиками мира можно параллельно читать сетку. Урон и реакции применяются по очереди.
internal sealed class ActorContact
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;
    readonly float vs;
    readonly PlayerController actor;
    float elapsed, igniteDelay, dripDelay;
    Vector3 lastDrip;
    uint seed;
    const float Interval = 1f/30;

    internal ActorContact(PlayerController actor, VoxelWorld world, CellOperations operations, MaterialRegistry registry, float scale)
    {
        this.actor = actor;
        w = world;
        ops = operations;
        reg = registry;
        vs = scale;
    }

    struct Scan
    {
        public Bounds box;
        public Vector3 head;
        public bool submerged, smoke, exposed;
        public int ignite, oil;
    }
    Scan scan;
    bool ready;
    int reactionStep;
    Bounds reach;
    System.Collections.Generic.List<(Bounds box,byte id,float dose)> samples;

    void Sample(byte id,int x,int y,int z,float volume=1,float height=1)
    {
        if(actor.life.tissue==null || id>=reg.n)return;
        var p=reg.surfaces.profiles[id];
        if(!TissueBody.Local(p) || p.gain<=0)return;
        float dose=p.gain*volume*Interval;
        // Grid reads advance in X. Coalesce identical runs before projecting
        // them onto the posed joints, especially in deep water.
        if(samples?.Count>0 && p.role==SurfaceRole.Water)
        {
            var last=samples[^1];
            var end=last.box.max;
            if(last.id==id && last.dose==dose && Mathf.Abs(end.x-x*vs)<vs*.001f &&
                Mathf.Abs(end.z-(z+1)*vs)<vs*.001f && Mathf.Abs(end.y-(y+height)*vs)<vs*.001f &&
                Mathf.Abs(last.box.size.y-height*vs)<vs*.001f)
            {
                end.x=(x+1)*vs;
                last.box.max=end;
                samples[^1]=last;
                return;
            }
        }
        var box=new Bounds(new Vector3(x+.5f,y+height*.5f,z+.5f)*vs,new Vector3(1,height,1)*vs);
        if(p.role==SurfaceRole.Heat)box.Expand(vs*.4f);
        (samples??=new()).Add((box,id,dose));
    }

    internal bool Due(float dt) => elapsed + dt + 1e-6f >= Interval && !actor.life.Dead;

    // Broad phase includes posed hands, horns and growths beyond the movement
    // collider. Capture Unity transforms before dispatching any grid readers.
    internal void CaptureReach()
    {
        var t=actor.life.tissue;
        reach=t!=null && t.actor?t.Outside:actor.Bounds;
    }

    // Один персонаж принадлежит одному исполнителю. Записывается только его
    // буфер контактов. Rigidbody и Transform разрешены лишь в основном потоке.
    internal void Prepare(float dt, BodyManager bodies)
    {
        ready = Due(dt) && ReadGrid(bodies, true);
    }

    internal void Update(float dt) => Update(dt, false);

    int motionStep=-1;

    // false отменяет предварительное чтение для остальных персонажей.
    internal bool Update(float dt, bool prepared)
    {
        elapsed += dt;
        bool unchanged = true;
        // Механические удары проверяем до выталкивания, на каждом шаге тел.
        // Период 1/30 с остаётся только для проб среды и покрытий.
        var manager=BodyManager.InWorld(w);
        if(dt>0 && manager && motionStep!=manager.MotionStep && !actor.life.Dead)
        {
            motionStep=manager.MotionStep;
            if(manager.Impact(actor,out var hit,out var body,out var strike))
            {
                int version=actor.life.HitVersion;
                ApplyImpact(actor.life,hit,body,strike);
                unchanged=version==actor.life.HitVersion;
            }
        }
        bool reuse = unchanged && prepared && ready;
        if(reuse && scan.box.Equals(actor.Bounds))PerfStats.batchedContacts++;
        while (elapsed + 1e-6f >= Interval)
        {
            elapsed -= Interval;
            if (actor.life.Dead) continue;
            if (!reuse || !scan.box.Equals(actor.Bounds))
            {
                CaptureReach();
                ReadGrid(manager && manager.HasContacts(w) ? manager : null, false);
            }
            int version = actor.life.HitVersion;
            bool wrote = Apply(Interval);
            reuse = !wrote && actor.life.HitVersion == version;
            unchanged &= reuse;
        }
        ready = false;
        return unchanged;
    }

    internal bool Hazard {get;private set;}

    bool ReadGrid(BodyManager bodies, bool worker)
    {
        var layer = actor.life.surface;
        var c = reg.surfaces;
        layer.BeginContact();
        samples?.Clear();
        var box = actor.Bounds;
        var lo = Vector3Int.FloorToInt(box.min/vs - Vector3.one*.04f);
        var hi = Vector3Int.FloorToInt(box.max/vs + Vector3.one*.04f);
        var bodyLo=lo;var bodyHi=hi;
        if(actor.life.tissue!=null && reach.size!=default)
        {
            lo=Vector3Int.Min(lo,Vector3Int.FloorToInt(reach.min/vs));
            hi=Vector3Int.Max(hi,Vector3Int.FloorToInt(reach.max/vs));
        }
        var head = actor.pos + Vector3.up*(actor.height*.9f);
        var eye = Vector3Int.FloorToInt(head/vs);
        bool submerged = false, smoke = false, exposed=false;
        int ignite = -1, oil = -1;
        bool hasBodies = !ReferenceEquals(bodies, null);
        // Preserve the original contact order. A span along X is contiguous
        // inside one chunk, even in a shifted world window.
        lo.x=Mathf.Max(lo.x,w.MinX);hi.x=Mathf.Min(hi.x,w.MaxX-1);
        lo.z=Mathf.Max(lo.z,w.MinZ);hi.z=Mathf.Min(hi.z,w.MaxZ-1);
        lo.y=Mathf.Max(lo.y,0);hi.y=Mathf.Min(hi.y,w.sy-1);
        int bodyMask=0;
        for (int y = lo.y; y <= hi.y; y++)
        for (int z = lo.z; z <= hi.z; z++)
        for (int x = lo.x,k=0; x <= hi.x; x++,k++)
        {
            if(x==lo.x || (x&VoxelWorld.ChunkMask)==0)
            {
                k=w.Idx(x,y,z);
                if(hasBodies)
                {
                    var rows=bodies.BodyRows(k>>VoxelWorld.ChunkShift);
                    bodyMask=rows==null?0:rows[(k&(VoxelWorld.ChunkVolume-1))>>VoxelWorld.ChunkBits];
                }
            }
            byte id = w.g[k];
            bool outside=x<bodyLo.x || y<bodyLo.y || z<bodyLo.z || x>bodyHi.x || y>bodyHi.y || z>bodyHi.z;
            if (id == 0 && (bodyMask&(1<<(x&VoxelWorld.ChunkMask)))!=0)
            {
                if (worker) return false;
                if (!bodies.ContactId(k,out byte body)) continue;
                Sample(body,x,y,z);
                if(outside)continue;
                if(body<reg.n)exposed|=c.profiles[body].role is SurfaceRole.Fire or SurfaceRole.Heat;
                layer.Touch(body);
                continue;
            }
            if (id == 0 || id >= reg.n) continue;
            bool atHead = x == eye.x && y == eye.y && z == eye.z;
            if (reg.kind[id] == MatKind.Liquid)
            {
                float level = y + w.mass[k];
                bool immersed=!outside && level>box.min.y/vs+.001f && y<box.max.y/vs;
                if(!immersed && actor.life.tissue==null)continue;
                exposed|=immersed;
                if (atHead && level > head.y/vs) submerged = true;
                var mix = w.Mixture(k);
                for (int j = 0; j < mix.Count; j++)
                {
                    if(immersed)layer.Touch(mix.Id(j),mix.Volume(j));
                    Sample(mix.Id(j),x,y,z,mix.Volume(j),w.mass[k]);
                }
                if (immersed && mix.Count == 1 && c.profiles[id].role == SurfaceRole.Fuel && w.mass[k] >= .5f) oil = k;
            }
            else
            {
                if (atHead && c.profiles[id].role == SurfaceRole.Smoke) smoke = true;
                if(!outside)
                {
                    exposed|=c.profiles[id].role is SurfaceRole.Fire or SurfaceRole.Heat;
                    layer.Touch(id);
                }
                Sample(id,x,y,z);
                if (reg.kind[id] == MatKind.Solid && c.Pair(id,c.fire) && c.profiles[id].role == SurfaceRole.None)
                    ignite = k;
            }
        }
        scan = new Scan { box=box, head=head, submerged=submerged, smoke=smoke,
            exposed=exposed, ignite=ignite, oil=oil };
        return true;
    }

    bool Apply(float dt)
    {
        var life = actor.life;
        var layer = life.surface;
        var c = reg.surfaces;
        int ignite = scan.ignite, oil = scan.oil;
        bool wrote = false;
        igniteDelay -= dt;
        dripDelay -= dt;
        Hazard=scan.exposed || scan.submerged || scan.smoke || life.impactDelay>0 || layer[c.fire]>0;
        life.Breathe(dt,scan.submerged,scan.smoke,scan.head);
        if(life.tissue is TissueBody tissue && !life.Dead)
        {
            tissue.Contact(samples,c);
            if(++reactionStep==3)
            {
                reactionStep=0;
                tissue.React(life,c);
            }
        }
        Hazard|=life.tissue is TissueBody t && (t.reaction.burning>0 || t.touchingHazard);
        layer.Tick(life,c,dt,scan.box.center);
        if (life.Dead) return true;
        if (ignite >= 0 && igniteDelay <= 0 && (life.tissue!=null?CanIgnite(life.tissue,ignite):layer[c.fire] > .2f))
        {
            byte target = w.g[ignite], state = w.state[ignite], source = c.fire;
            if (ShotContact.React(reg,ref target,ref source,w.mass[ignite],ref state,++seed,true)
                && target != 0 && c.profiles[target].role == SurfaceRole.Heat)
            {
                wrote = true;
                ops.Transform(ignite,target);
                w.state[ignite] = state;
                w.TouchAwake(ignite);
            }
            igniteDelay = .25f;
        }
        // Капля на краю лужи оплачена реальной четвертью клетки. Проценты не создают жидкость.
        if (oil >= 0 && layer[w.g[oil]] > .3f && dripDelay <= 0 &&
            (actor.pos-lastDrip).sqrMagnitude > vs*vs*4)
        {
            var p = Vector3Int.FloorToInt(actor.pos/vs + Vector3.up*.1f);
            if (!w.In(p.x,p.y,p.z) || BodyManager.IsBodyCell(w,p.x,p.y,p.z)) return wrote;
            int k = w.Idx(p.x,p.y,p.z);
            byte id = w.g[oil], state = w.state[oil];
            if (w.g[k] == 0 && ops.TryDeposit(k,LiquidMix.Pure(id,.25f),state,w.ChunkOf(k)))
            {
                ops.TransformExact(oil,id,w.ChunkOf(oil),w.mass[oil]-.25f);
                w.state[oil] = state;
                wrote = true;
                lastDrip = actor.pos;
                dripDelay = .4f;
            }
        }
        return wrote;
    }

    bool CanIgnite(TissueBody tissue,int k)
    {
        if(tissue.reaction.burning==0)return false;
        w.Coords(k,out int x,out int y,out int z);
        return tissue.BurningNear(new Vector3(x+.5f,y+.5f,z+.5f)*vs,vs);
    }

    internal const float SafeSpeed=4;
    // Масса персонажа задаётся относительно стандартного тела. Переводим
    // её в единицы Rigidbody один раз, до расчёта приведённой массы.
    static float Inertia(float weight)=>100*Mathf.Max(.1f,weight);
    internal static ActorHit DebrisHit(bool sharp,float mass,Vector3 velocity,Vector3 point,float weight=1)
    {
        if(mass>0)
        {
            float excess=velocity.sqrMagnitude-SafeSpeed*SafeSpeed;
            if(excess<=0)return default;
            float target=Inertia(weight);
            float transfer=mass/(mass+target);
            // 100 единиц работы сверх безопасного порога дают единицу урона.
            // Скорость разлёта ограничена для устойчивости шага персонажа.
            float loss=.005f*target*transfer*excess;
            var push=Vector3.ClampMagnitude(velocity*transfer,24);
            return new ActorHit(loss,DamageType.Physical,"Удар предмета",point,push);
        }
        // Свободные частицы стекла не имеют Rigidbody.
        if (sharp && velocity.sqrMagnitude>36)
            return new ActorHit(Mathf.Min(6,(velocity.magnitude-6)*.6f),DamageType.Physical,
                "Осколок стекла",point,velocity.normalized);
        return default;
    }

    internal static void ApplyImpact(ActorLife life,ActorHit hit,Rigidbody body=null,in BodyManager.Strike strike=default)
    {
        if(hit.amount<=0 || life.Dead || life.impactDelay>0 && (!body || body==life.impactBody))return;
        int version=life.HitVersion;
        var before=life.impulse;
        life.Hit(hit,null,strike:strike);
        if(body)
        {
            // Защита может погасить всю рану. Контакт и передача импульса остаются.
            if(life.HitVersion==version)life.AddImpulse(hit.impulse);
            var delta=life.impulse-before;
            life.bodyPush+=delta;
            if(!body.isKinematic && delta.sqrMagnitude>0)
            {
                var axis=delta.normalized;
                var current=body.linearVelocity;
                float remaining=Vector3.Dot(current,axis);
                if(remaining>0)body.linearVelocity=current-axis*Mathf.Min(remaining,delta.magnitude*Inertia(life.bodyMass)/body.mass);
            }
        }
        else if(life.HitVersion==version)return;
        life.impactBody=body;
        life.impactDelay=.5f;
    }
}
