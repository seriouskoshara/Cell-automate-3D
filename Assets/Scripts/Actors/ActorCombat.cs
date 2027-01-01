using System.Collections.Generic;
using UnityEngine;

// Стенд песочницы. Одна живая цель появляется только по команде игрока.
internal sealed partial class ActorCombat
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;
    readonly float vs;
    readonly PlayerController player;
    readonly BlockModel model;
    readonly VitalSettings enemyStats;
    ActorContact playerContact, enemyContact;
    internal PlayerController Enemy { get; private set; }
    FallenBody fallen;
    internal VillagePopulation population;
    internal Projectiles effects;
    readonly ActorLife.Volley volley=new();
    ActorLife.Volley current;
    readonly Dictionary<PlayerController,(Vector3 at,Vector3 velocity,Vector3 axis,float damage,Color32 light,ImpactWaves.Group group)> impacts=new();
    readonly TissueBuckets buckets=new();
    List<VillagePopulation.Creature> Candidates(Vector3 from,Vector3 to)=>current==null?
        population.active:buckets.Query(population.active,from,to,vs);
    int volleyDepth;
    internal void BeginShots(){volleyDepth++;current=volley;}
    internal void FinishShots()
    {
        if(--volleyDepth>0)return;
        current=null;
        buckets.Reset();
        volley.Flush();
        foreach(var pair in impacts)
        {
            var p=pair.Value;
            if(pair.Key.life.Dead)effects?.Defeated(pair.Key,p.at,p.velocity,p.axis,p.damage,vs,p.light,p.group);
        }
        impacts.Clear();
    }
    internal void PlayerWound(ActorHit hit,float loss)=>
        effects?.Blood(hit.point/vs,hit.WoundAxis,loss,loss>=player.life.HP,directed:hit.FromShot);
    internal string message = "";
    float attack;
    readonly Queue<(Vector3 center,float radius,float damage)> pending = new();

    internal ActorCombat(VoxelWorld world, CellOperations operations, MaterialRegistry registry, float scale,
        PlayerController hero, BlockModel model, VitalSettings enemyStats)
    {
        w = world;
        ops = operations;
        reg = registry;
        vs = scale;
        player = hero;
        this.model = model;
        this.enemyStats = enemyStats;
        playerContact = new ActorContact(player,w,ops,reg,vs);
    }

    internal void AttachTarget(PlayerController target)
    {
        Enemy=target;
        enemyContact=new ActorContact(target,w,ops,reg,vs);
    }

    internal void SampleTarget(float dt)=>enemyContact?.Update(dt);

    internal void Clear()
    {
        Enemy?.Dispose();
        fallen?.Unload();
        fallen = null;
        Enemy = null;
        enemyContact = null;
        pending.Clear();
        message = "";
        attack = 0;
    }

#if ENABLE_MONO
    static bool physicsReady;
#endif
    internal void Respawn()
    {
        Clear();
        player.Respawn(vs);
        playerContact = new ActorContact(player,w,ops,reg,vs);
#if ENABLE_MONO
        // Pay the first JIT and job creation costs during village setup.
        if(!physicsReady && population!=null && player.Actor)
        {
            FallMotion.WarmUp(player,vs);
            TissueFlood.WarmUp();
            physicsReady=true;
        }
#endif
    }

    internal void ToggleEnemy()
    {
        if (Enemy != null) { Clear(); return; }
        if (player.life.Dead) return;
        var foe = new PlayerController(w,reg,model,vs,player.radius*2/vs,enemyStats);
        for (int ring = 6; ring >= 2; ring--)
        for (int dir = 0; dir < 16; dir++)
        for (int offset = 0; offset <= 8; offset++)
        {
            float angle = dir*Mathf.PI/8;
            var point = player.pos + new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle))*ring;
            point.y = Mathf.Round(point.y/vs)*vs + (offset%2 == 0 ? 1 : -1)*((offset+1)/2)*vs;
            var cell = Vector3Int.FloorToInt(point/vs);
            if (!w.In(cell.x,cell.y,cell.z) || !w.chunkLoaded[w.ChunkOf(w.Idx(cell.x,cell.y,cell.z))] ||
                !foe.Fits(point,vs) || foe.Fits(point-Vector3.up*.05f,vs) ||
                !ClearPath(point+Vector3.up*(foe.height*.5f),player.Bounds.center)) continue;
            Enemy = foe;
            foe.injury=(hit,loss)=>effects?.Blood(hit.point/vs,hit.WoundAxis,loss,loss>=foe.life.HP,directed:hit.FromShot);
            fallen?.Unload();
            fallen = null;
            if (foe.Actor) new WeaponMount(foe.Actor).SetVisible(false);
            foe.pos = point;
            foe.Step(0,0,vs,0,0,false);
            enemyContact = new ActorContact(foe,w,ops,reg,vs);
            attack = .8f;
            message = "";
            return;
        }
        foe.Dispose();
        message = "Нет места. Выйдите на ровную площадку.";
    }

    bool ClearPath(Vector3 a, Vector3 b)
    {
        int n = Mathf.CeilToInt((b-a).magnitude*2/vs);
        for (int i = 1; i < n; i++)
        {
            var p = Vector3Int.FloorToInt(Vector3.Lerp(a,b,(float)i/n)/vs);
            if (!w.In(p.x,p.y,p.z) || w.PaneAt(w.Idx(p.x,p.y,p.z)) ||
                reg.Walkable(w.g[w.Idx(p.x,p.y,p.z)]) || BodyManager.IsBodyCell(w,p.x,p.y,p.z))
                return false;
        }
        return true;
    }

    // Вызов из последовательной фазы фоновых реакций. Читаем очередь только после JoinSimulation.
    internal void QueueBlast(int x,int y,int z,float radius,float energy) =>
        pending.Enqueue((new Vector3(x+.5f,y+.5f,z+.5f),radius,energy*.6f));

    internal void ResolveBlasts()
    {
        while (pending.Count > 0)
        {
            var hit = pending.Dequeue();
            Blast(hit.center, hit.radius, hit.damage);
        }
    }

    internal void Blast(Vector3 center,float radius,float damage,Color32 light=default)
    {
        if(damage>0 && radius>0) population?.Noise(center*vs,55,threat:VillagePopulation.Threat.Blast);
        void Apply(PlayerController target)
        {
            if (target == null || target.life.Dead || radius <= 0) return;
            Vector3 point = target.Bounds.ClosestPoint(center*vs);
            float strength = Mathf.Clamp01(1-Vector3.Distance(point,center*vs)/(radius*vs));
            Vector3 dir = (target.Bounds.center-center*vs).normalized;
            var movement=target.FallVelocity;
            target.life.Hit(new ActorHit(damage*strength,DamageType.Blast,"Взрыв",point,
                target.life.ExternalImpulse(dir*strength*8)));
            if(target!=player && target.life.Dead)
                effects?.Defeated(target,point/vs,movement/vs,dir,damage*strength,vs,light);
        }
        Apply(player);
        Apply(Enemy);
        if(population!=null)
        {
            foreach(var c in population.active) Apply(c.body);
            foreach(var foe in population.opponents)
                if(foe!=player && foe!=Enemy) Apply(foe);
        }
    }

    internal void UpdateVisibility(in PlayerSight sight)
    {
        if(Enemy!=null) Enemy.SetHiddenFromPlayer(!sight.Sees(Enemy,w,reg,vs));
        if(population==null) return;
        foreach(var f in population.fragments)if(f.body!=null)f.body.SetHiddenFromPlayer(!sight.Sees(f.body,w,reg,vs));
        foreach(var c in population.active)
        {
            if(!c.Alive)continue;
            bool hidden=!sight.Sees(c.body,w,reg,vs);
            if(hidden==c.body.HiddenFromPlayer)continue;
            c.body.SetHiddenFromPlayer(hidden);
            if(!hidden)population.Reveal(c);
        }
    }

    internal bool Aim(Ray ray, out Vector3 point,out AimSurface face,bool exact=true)
    {
        float best=float.PositiveInfinity;
        PlayerController seen=null;
        MeshFilter part=null;
        void Consider(PlayerController actor)
        {
            if(actor!=null && !actor.life.Dead && !actor.HiddenFromPlayer && actor.life.tissue!=null)
            {
                if(actor.life.tissue.Raycast(ray,ref best,out var struck)){seen=actor;part=struck;}
                return;
            }
            if(actor!=null && !actor.life.Dead && !actor.HiddenFromPlayer && actor.Actor && actor.Actor.grown!=null)
            {
                if(actor.Actor.grown.Raycast(ray,ref best,out var struck)){seen=actor;part=struck;}
                return;
            }
            if(actor==null || actor.life.Dead || actor.HiddenFromPlayer ||
                !actor.Bounds.IntersectRay(ray,out float d) || d>=best) return;
            var model=actor.Actor;
            if(!model || model.Surfaces.Count==0) { best=d;seen=actor;part=null;return; }
            // Только после общей проверки тела учитываем положение его движущихся частей.
            foreach(var surface in model.Surfaces.Values)
            {
                if(!surface || !surface.sharedMesh || !surface.gameObject.activeSelf) continue;
                var inv=surface.transform.worldToLocalMatrix;
                var direction=inv.MultiplyVector(ray.direction);
                var local=new Ray(inv.MultiplyPoint3x4(ray.origin),direction);
                if(surface.sharedMesh.bounds.IntersectRay(local,out float distance))
                {
                    distance/=direction.magnitude;
                    if(distance<best){best=distance;seen=actor;part=surface;}
                }
            }
        }
        Consider(Enemy);
        if(population!=null)foreach(var f in population.fragments)Consider(f.body);
        if(population!=null) foreach(var c in population.active) Consider(c.body);
        face=part ? AimSurface.Box(ray,part.sharedMesh.bounds,part.transform) :
            seen!=null ? AimSurface.Box(ray,seen.Bounds) : default;
        // На обычном ходу центр осыпи проникает внутрь силуэта, чтобы половина
        // заряда не пролетала над макушкой. Q оставляет точное касание поверхности.
        if(!exact && seen!=null && ray.direction.y<-.01f)
        {
            float chest=(seen.pos.y+seen.height*.69f-ray.origin.y)/ray.direction.y;
            if(chest>best && seen.Bounds.Contains(ray.GetPoint(chest)))best=chest;
        }
        point=float.IsPositiveInfinity(best) ? default : ray.GetPoint(best)/vs;
        return !float.IsPositiveInfinity(best);
    }

    PlayerController At(Vector3 point,int source,out float mass,TissueBuckets nearby=null)
    {
        mass=1;
        if(population!=null)foreach(var f in population.fragments)
            if(f.body!=null && !f.body.life.Dead && f.body.Actor.grown.Part(point)!=0)
            {mass=VillagePopulation.Fragment.Mass;return f.body;}
        if(source!=0 && !player.life.Dead && player.Bounds.Contains(point)) return player;
        if(source!=0 && population!=null)
            foreach(var foe in population.opponents)
                if(foe!=player && !foe.life.Dead && foe.Bounds.Contains(point)) return foe;
        if(Enemy!=null && !Enemy.life.Dead && (Enemy.life.tissue!=null?Enemy.life.tissue.Part(point)!=0:Enemy.Bounds.Contains(point)))return Enemy;
        if(population!=null)
        {
            var pos=point/vs;
            var candidates=nearby?.Query(population.active,pos,pos,vs) ?? Candidates(pos,pos);
            foreach(var c in candidates)
                if(c.id!=source && c.Alive && (c.life.tissue!=null?c.life.tissue.Part(point)!=0:c.body.Actor && c.body.Actor.grown!=null?
                    c.body.Actor.grown.Part(point)!=0:c.body.Bounds.Contains(point)))
                {
                    mass=c.mass;
                    return c.body;
                }
        }
        return null;
    }

    internal void Convert(Vector3 center,float radius,byte id,MaterialLibrary lib)
    {
        var point=center*vs;
        float reach=radius*vs;
        void Apply(PlayerController target)
        {
            if(target==null || target.Bounds.SqrDistance(point)>reach*reach) return;
            target.life.substances.Convert(target.Actor,point,reach,id,lib);
            target.life.ApplyMaterial(id,1,reg.surfaces,point);
        }
        VisitActors(Apply);
    }

    internal void VisitActors(System.Action<PlayerController> visit)
    {
        visit(player);
        if(Enemy!=null) visit(Enemy);
        if(population==null) return;
        foreach(var f in population.fragments)if(f.body!=null)visit(f.body);
        foreach(var c in population.active) if(c.body!=null) visit(c.body);
        foreach(var other in population.opponents) if(other!=player && other!=Enemy) visit(other);
    }

    // Один удар на противника, включая того, кто остановил снаряд.
    // Дальность проверяем по ближайшей точке тела, тянем за его центр.
    internal bool Compress(Vector3 center,GunRound round,byte material,byte effect,int source)
    {
        var point=center*vs;
        float radius=round.CompressionRadius*vs;
        bool hit=false;
        void Apply(PlayerController target,float mass)
        {
            if(target==null || target.life.Dead || target.Bounds.SqrDistance(point)>radius*radius) return;
            var delta=point-target.Bounds.center;
            // Горизонтальный импульс персонажа затухает с коэффициентом 6/с.
            // Ограничиваем бросок до центра. Тяжёлые цели тянутся слабее.
            float speed=12*round.impulse*Mathf.Sqrt(round.power/32)/Mathf.Max(.5f,mass);
            Vector3 pull=Vector3.ClampMagnitude(delta*6,speed);
            HitByRound(target.life,reg.surfaces,round,material,effect,target.Bounds.ClosestPoint(point),pull);
            hit=true;
        }
        Apply(Enemy,1);
        if(source!=0) Apply(player,1);
        if(population!=null)
        {
            foreach(var c in population.active)
                if(c.id!=source && c.Alive) Apply(c.body,c.mass);
            if(source!=0)
                foreach(var other in population.opponents)
                    if(other!=player && other!=Enemy) Apply(other,1);
        }
        return hit;
    }

    // The terrain check for this segment has already passed in Projectiles.
    // Test the whole free interval: a thin finger can lie between two samples.
    internal Vector3 FirstTissue(Vector3 from,Vector3 to,int source,out (PlayerController body,float mass) contact)
    {
        contact=default;
        if(from==to || population==null && Enemy?.life.tissue==null)return to;
        var ray=new Ray(from*vs,to-from);
        float length=(to-from).magnitude*vs;
        float best=length;
        bool hit=Enemy!=null && !Enemy.life.Dead && Enemy.life.tissue!=null && Enemy.life.tissue.Raycast(ray,ref best,out _);
        if(hit)contact=(Enemy,1);
        if(population!=null)foreach(var c in Candidates(from,to))
        {
            if(!c.Alive || c.id==source || !c.body.Actor)continue;
            bool struck=c.life.tissue!=null?c.life.tissue.Raycast(ray,ref best,out _):
                c.body.Actor.grown!=null && c.body.Actor.grown.Raycast(ray,ref best,out _);
            if(struck){hit=true;contact=(c.body,c.mass);}
        }
        if(population!=null)foreach(var f in population.fragments)
            if(f.body!=null && !f.body.life.Dead && f.body.Actor.grown.Raycast(ray,ref best,out _))
            {hit=true;contact=(f.body,VillagePopulation.Fragment.Mass);}
        // Sample just inside the struck cell so the damage path can recover its owner.
        return hit?ray.GetPoint(Mathf.Min(length,best+vs*.001f))/vs:to;
    }

    internal bool HasTarget(Vector3 pos,int source)=>At(pos*vs,source,out _)!=null;

    internal bool Projectile(Vector3 pos, Vector3 velocity, GunRound round, byte body, byte effect,int source=0,
        Color32 light=default,ImpactWaves.Group group=null,(PlayerController body,float mass) contact=default,
        in TissueShot shape=default)
    {
        float mass=contact.mass;
        var target=contact.body??At(pos*vs,source,out mass);
        if(target==null) return false;
        var movement=target.FallVelocity;
        // Скорость здесь в клетках/с, в том числе после отскока. Массу и
        // долю заряда применяем один раз ниже, после вычисления оси раны.
        var transfer=velocity*((2.4f/160)/Mathf.Max(.15f,mass));
        HitByRound(target.life,reg.surfaces,round,body,effect,pos*vs,transfer,current,shape);
        if(current!=null && target.life.tissue?.Pending==true)
            impacts[target]=(pos,movement/vs,velocity.normalized,round.ImpactDamage,light,group);
        else if(target!=player && target.life.Dead)
            effects?.Defeated(target,pos,movement/vs,velocity,round.ImpactDamage,vs,light,group);
        return true;
    }

    internal static void HitByRound(ActorLife life, SurfaceCatalog catalog, GunRound round,
        byte body,byte effect,Vector3 point,Vector3 impulse,ActorLife.Volley volley=null,in TissueShot shape=default)
    {
        // У нодного снаряда геометрия влияет на массу, но дозу покрытия задаёт группа.
        float volume=round.coatingVolume>0 ? round.coatingVolume : round.volume;
        float dose=.55f*round.Coating*(volume>0 ? volume : 1);
        bool compress=round.payload==GunCard.Compressor;
        // Берём ось полёта до применения множителей отбрасывания. У сжимателя радиальная тяга.
        var direction=compress ? Vector3.zero : shape.Defined ? shape.axis : impulse.normalized;
        if(!compress) impulse*=round.Mass*(round.impulse>0 ? round.impulse : 1);
        int version=life.HitVersion;
        life.Hit(new ActorHit(round.ImpactDamage,DamageType.Physical,compress ? "Сжиматель" : "Пуля",point,impulse,direction),volley,shape);
        // Нулевой урон основы и иммунитет не отменяют притяжение.
        if(compress && version==life.HitVersion && !life.Dead)life.AddImpulse(impulse);
        life.ApplyMaterial(body,dose,catalog,point);
        if(effect!=body) life.ApplyMaterial(effect,dose,catalog,point);
    }

    internal bool Fragment(Vector3 pos,Vector3 velocity,byte material,float? shotDamage=null,
        bool fromMuzzle=false,float volume=1,float coating=1,TissueBuckets nearby=null,float shotPower=0)
    {
        Vector3 point = pos*vs;
        var target=At(point,fromMuzzle?0:-1,out _,nearby);
        if (target == null) return false;
        var life = target.life;
        life.ApplyMaterial(material,(fromMuzzle ? .55f : .15f)*(volume>0 ? volume : 1)*(coating>0 ? coating : 1),reg.surfaces,point);
        int previousHit=life.HitVersion;
        if(shotDamage.HasValue)
        {
            if(shotDamage.Value>0 && velocity.sqrMagnitude>36)
            {
                // У свободного осколка нет игрового отбрасывания. Показываем
                // только брызги по направлению полёта, без повторного урона.
                var axis=life.UsesTissue?velocity.normalized:default;
                var shape=life.UsesTissue && shotPower>0
                    ? TissueShot.Cube(pos,Quaternion.identity,axis,vs,1,shotPower) : default;
                life.Hit(new ActorHit(shotDamage.Value,DamageType.Physical,fromMuzzle?"Выстрел":"Осколок",point,
                    shotDirection:axis),null,shape);
                if(life.HitVersion!=previousHit && !life.UsesTissue)effects?.Blood(pos,velocity.normalized,life.LastLoss,life.Dead);
            }
        }
        else if (material!=0 && material==reg.glass)
            ActorContact.ApplyImpact(life,ActorContact.DebrisHit(true,0,velocity*vs,point));
        // Обработка ранения может изменить анатомию до следующего осколка.
        if(life.HitVersion!=previousHit)nearby?.Reset();
        return true;
    }

    void Kick()
    {
        Vector3 dir = player.Visual.forward;
        Vector3 start = player.pos + Vector3.up * (.32f * player.height);
        // В полёте носок идёт вперёд и вниз. Начало луча берём в момент
        // контакта, а не в точке отрыва. Отбрасывание остаётся горизонтальным.
        var ray = new Ray(start, (dir-Vector3.up*player.KickSlope).normalized);
        var boot = new Bounds(start, Vector3.one * (.22f * player.height));
        float distance = (player.Airborne ? .5f : .43f) * player.height, mass = 1;
        PlayerController target = null;
        void Consider(PlayerController other, float weight)
        {
            if (other == null || other.life.Dead || Vector3.Dot(other.pos - player.pos, dir) < 0) return;
            var box = other.Bounds;
            box.Expand(boot.size);
            float d = 0;
            if (!box.Contains(start) && (!box.IntersectRay(ray, out d) || d > distance)) return;
            distance = d;
            target = other;
            mass = weight;
        }
        Consider(Enemy, 1);
        if (population != null)
            foreach (var c in population.active)
                if (c.Alive) Consider(c.body, c.mass);

        // Сначала проходим ботинком до ближайшей цели. Стена, дверь или сетка
        // перехватывает удар, даже если за ней вплотную стоит противник.
        int steps = Mathf.Max(1, Mathf.CeilToInt(distance / (.25f * vs)));
        for (int i = 0; i <= steps; i++)
        {
            boot.center = ray.GetPoint(distance * i / steps);
            var lo = Vector3Int.FloorToInt(boot.min / vs);
            var hi = Vector3Int.FloorToInt(boot.max / vs);
            if (BodyManager.NetBlocks(w, boot)) { w.sound?.Hit(boot.center, false); return; }
            for (int y = lo.y; y <= hi.y; y++)
            for (int z = lo.z; z <= hi.z; z++)
            for (int x = lo.x; x <= hi.x; x++)
            {
                if (!player.SolidCell(x,y,z)) continue;
                BodyManager.KickFromPlayer(w, new Vector3Int(x,y,z), dir);
                w.sound?.Hit(new Vector3(x+.5f,y+.5f,z+.5f)*vs, false);
                return;
            }
        }
        if (target == null) return;
        Vector3 point = target.Bounds.ClosestPoint(boot.center);
        Vector3 impulse = (dir * 9 + Vector3.up * 2) / Mathf.Max(.5f, mass);
        target.BreakStrike();
        target.life.Hit(new ActorHit(15, DamageType.Physical, "Пинок", point, impulse,
            contact:ActorHit.Contact.Blunt));
        w.sound?.Hit(point, true);
    }

    internal void TickKick(float dt)
    {
        if(player.AdvanceKick(dt)) Kick();
    }

    internal void Step(float dt)
    {
        if (dt <= 0) return;
        playerContact.Update(dt);
        TickKick(dt);
        if(population!=null)
        {
            long start=PerfStats.Now();
            PerfStats.crowd=default;
            population.Tick(dt);
            PerfStats.crowd.total=PerfStats.Now()-start;
            PerfStats.actorTicks+=PerfStats.crowd.total;
#if UNITY_EDITOR
            // Damage outside this step must not be attributed to the population.
            PerfStats.lastCrowd=PerfStats.crowd;
#endif
            if(PerfStats.crowd.total>PerfStats.slowestCrowd.total)PerfStats.slowestCrowd=PerfStats.crowd;
            PerfStats.actorFrames++;
            PerfStats.activeSum+=population.active.Count;
            PerfStats.activePeak=Mathf.Max(PerfStats.activePeak,population.active.Count);
        }
        if (Enemy != null && Enemy.life.Dead)
        {
            fallen = new FallenBody(Enemy,vs,effects:effects);
            Enemy = null;
            enemyContact = null;
            message = "Противник погиб.";
        }
        fallen?.Step(dt);
        if (Enemy == null) return;
        var delta = player.pos - Enemy.pos;
        if (delta.sqrMagnitude > 40*40 || !w.ContainsXZ(Mathf.FloorToInt(Enemy.pos.x/vs),Mathf.FloorToInt(Enemy.pos.z/vs)))
        {
            Clear();
            message = "Противник остался за пределами стенда.";
            return;
        }
        enemyContact.Update(dt);
        if (Enemy.life.Dead || player.life.Dead) return;
        attack -= dt;
        float reach = Enemy.radius+player.radius;
        Vector3 horizontal = new Vector3(delta.x,0,delta.z);
        bool visible = ClearPath(Enemy.Bounds.center, player.Bounds.center);
        bool close = horizontal.magnitude <= reach+.1f && Mathf.Abs(delta.y) < player.height*.7f;
        bool hit = Enemy.Strike(dt,player,visible && close,ref attack,1.2f);
        Vector3 wish = visible && !close && !Enemy.Striking ? horizontal.normalized : default;
        Enemy.Step(dt,0,vs,wish.x,wish.z,false);
        Enemy.PrepareRig(dt,vs);
        if (visible && close && !Enemy.life.Dead)
        {
            player.life.surface.Exchange(Enemy.life.surface,reg.surfaces,dt,player,Enemy);
            if (hit && !Enemy.life.Dead)
                player.life.Hit(new ActorHit(12,DamageType.Physical,"Удар противника",player.Bounds.center,horizontal.normalized*3));
        }
    }
}
