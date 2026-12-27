using System.Collections.Generic;
using UnityEngine;

// Стенд песочницы. Одна живая цель появляется только по команде игрока.
internal sealed class ActorCombat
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

    internal void Respawn()
    {
        Clear();
        player.Respawn(vs);
        playerContact = new ActorContact(player,w,ops,reg,vs);
    }

    internal void ToggleEnemy()
    {
        if (Enemy != null) { Clear(); return; }
        if (player.life.Dead) return;
        var foe = new PlayerController(w,reg,model,vs,player.radius*2/vs,enemyStats) { walkSpeed = 2.2f };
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

    internal void Blast(Vector3 center,float radius,float damage)
    {
        if(damage>0 && radius>0) population?.Noise(center*vs,55);
        void Apply(PlayerController target)
        {
            if (target == null || target.life.Dead || radius <= 0) return;
            Vector3 point = target.Bounds.ClosestPoint(center*vs);
            float strength = Mathf.Clamp01(1-Vector3.Distance(point,center*vs)/(radius*vs));
            Vector3 dir = (target.Bounds.center-center*vs).normalized;
            target.life.Hit(new ActorHit(damage*strength,DamageType.Blast,"Взрыв",point,dir*strength*8));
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

    internal bool Aim(Ray ray, out Vector3 point)
    {
        float best=float.PositiveInfinity;
        PlayerController hit=null;
        void Consider(PlayerController actor)
        {
            if(actor==null || actor.life.Dead || !actor.Bounds.IntersectRay(ray,out float d) || d>=best) return;
            best=d; hit=actor;
        }
        Consider(Enemy);
        if(population!=null) foreach(var c in population.active) Consider(c.body);
        point=hit==null ? default : ray.GetPoint(best)/vs;
        aimCenter=hit==null ? default : hit.Bounds.center/vs;
        return hit!=null;
    }

    internal Vector3 aimCenter;
    PlayerController At(Vector3 point,int source,out float mass)
    {
        mass=1;
        if(source!=0 && !player.life.Dead && player.Bounds.Contains(point)) return player;
        if(source!=0 && population!=null)
            foreach(var foe in population.opponents)
                if(foe!=player && !foe.life.Dead && foe.Bounds.Contains(point)) return foe;
        if(Enemy!=null && !Enemy.life.Dead && Enemy.Bounds.Contains(point)) return Enemy;
        if(population!=null)
            foreach(var c in population.active)
                if(c.id!=source && c.Alive && c.body.Bounds.Contains(point))
                {
                    mass=c.mass;
                    return c.body;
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
            target.life.surface.Apply(id,1,reg.surfaces);
        }
        VisitActors(Apply);
    }

    internal void VisitActors(System.Action<PlayerController> visit)
    {
        visit(player);
        if(Enemy!=null) visit(Enemy);
        if(population==null) return;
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

    internal bool HasTarget(Vector3 pos,int source)=>At(pos*vs,source,out _)!=null;

    internal bool Projectile(Vector3 pos, Vector3 velocity, GunRound round, byte body, byte effect,int source=0)
    {
        var target=At(pos*vs,source,out float mass);
        if(target==null) return false;
        HitByRound(target.life,reg.surfaces,round,body,effect,pos*vs,velocity.normalized*(3/mass));
        return true;
    }

    internal static void HitByRound(ActorLife life, SurfaceCatalog catalog, GunRound round,
        byte body,byte effect,Vector3 point,Vector3 impulse)
    {
        float dose=.55f*round.Coating*(round.volume>0 ? round.volume : 1);
        bool compress=round.payload==GunCard.Compressor;
        if(!compress) impulse*=round.damage*round.Mass*(round.impulse>0 ? round.impulse : 1);
        float hp=life.HP;
        life.Hit(new ActorHit(round.ImpactDamage,DamageType.Physical,compress ? "Сжиматель" : "Пуля",point,impulse));
        // Нулевой урон основы и иммунитет не отменяют притяжение.
        if(compress && hp==life.HP && !life.Dead) life.AddImpulse(impulse);
        life.surface.Apply(body,dose,catalog);
        if(effect!=body) life.surface.Apply(effect,dose,catalog);
    }

    internal bool Fragment(Vector3 pos,Vector3 velocity,byte material,float? shotDamage=null,
        bool fromMuzzle=false,float volume=1,float coating=1)
    {
        Vector3 point = pos*vs;
        var target=At(point,fromMuzzle?0:-1,out _);
        if (target == null) return false;
        var life = target.life;
        life.surface.Apply(material,(fromMuzzle ? .55f : .15f)*(volume>0 ? volume : 1)*(coating>0 ? coating : 1),reg.surfaces);
        if(shotDamage.HasValue)
        {
            if(shotDamage.Value>0 && velocity.sqrMagnitude>36)
                life.Hit(new ActorHit(shotDamage.Value,DamageType.Physical,fromMuzzle?"Выстрел":"Осколок",point));
        }
        else if (material!=0 && material==reg.glass)
            ActorContact.ApplyImpact(life,ActorContact.DebrisHit(true,0,velocity*vs,point));
        return true;
    }

    void Kick()
    {
        Vector3 dir = player.Visual.forward;
        Vector3 start = player.pos + Vector3.up * (.32f * player.height);
        var ray = new Ray(start, dir);
        var boot = new Bounds(start, Vector3.one * (.22f * player.height));
        float distance = .43f * player.height, mass = 1;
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
        target.life.Hit(new ActorHit(15, DamageType.Physical, "Пинок", point, impulse));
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
        population?.Tick(dt);
        if (Enemy != null && Enemy.life.Dead)
        {
            fallen = new FallenBody(Enemy,vs);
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
            player.life.surface.Exchange(Enemy.life.surface,reg.surfaces,dt);
            if (hit && !Enemy.life.Dead)
                player.life.Hit(new ActorHit(12,DamageType.Physical,"Удар противника",player.Bounds.center,horizontal.normalized*3));
        }
    }
}
