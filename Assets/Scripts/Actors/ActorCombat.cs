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

    internal void Clear()
    {
        Enemy?.Dispose();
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
            if (!w.In(p.x,p.y,p.z) || reg.Walkable(w.g[w.Idx(p.x,p.y,p.z)]) || BodyManager.IsBodyCell(p.x,p.y,p.z))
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
    }

    internal bool Aim(Ray ray, out Vector3 point)
    {
        point = default;
        if (Enemy == null || Enemy.life.Dead || !Enemy.Bounds.IntersectRay(ray,out float distance)) return false;
        point = ray.GetPoint(distance)/vs;
        return true;
    }

    internal bool Projectile(Vector3 pos, Vector3 velocity, GunRound round, byte body, byte effect)
    {
        if (Enemy == null || Enemy.life.Dead || !Enemy.Bounds.Contains(pos*vs)) return false;
        var life = Enemy.life;
        life.Hit(new ActorHit(round.ImpactDamage,DamageType.Physical,"Пуля",pos*vs,velocity.normalized*round.damage*3));
        life.surface.Apply(body,.55f,reg.surfaces);
        if (effect != body) life.surface.Apply(effect,.55f,reg.surfaces);
        return true;
    }

    internal bool Fragment(Vector3 pos,Vector3 velocity,byte material)
    {
        Vector3 point = pos*vs;
        var target = !player.life.Dead && player.Bounds.Contains(point) ? player :
            Enemy != null && !Enemy.life.Dead && Enemy.Bounds.Contains(point) ? Enemy : null;
        if (target == null) return false;
        var life = target.life;
        life.surface.Apply(material,.15f,reg.surfaces);
        float speed = velocity.magnitude*vs;
        if (reg.kind[material] == MatKind.Solid && speed > 6 && life.impactDelay <= 0)
        {
            life.Hit(new ActorHit(Mathf.Min(20,speed-6),DamageType.Physical,"Осколок",point,velocity.normalized*2));
            life.impactDelay = .25f;
        }
        return true;
    }

    internal void Step(float dt)
    {
        if (dt <= 0) return;
        playerContact.Update(dt);
        if (Enemy == null) return;
        if (Enemy.life.Dead) { Clear(); message = "Противник погиб."; return; }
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
        Vector3 wish = visible && !close ? horizontal.normalized : default;
        Enemy.Step(dt,0,vs,wish.x,wish.z,false);
        Enemy.PrepareRig(dt,vs);
        if (visible && close && !Enemy.life.Dead)
        {
            player.life.surface.Exchange(Enemy.life.surface,reg.surfaces,dt);
            if (attack <= 0)
            {
                player.life.Hit(new ActorHit(12,DamageType.Physical,"Удар противника",player.Bounds.center,horizontal.normalized*3));
                attack = 1.2f;
            }
        }
    }
}
