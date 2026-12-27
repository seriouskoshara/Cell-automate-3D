using UnityEngine;

// Только на главном потоке между тиками мира. Площадь модели не влияет на скорость нанесения.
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

    internal void Update(float dt)
    {
        elapsed += dt;
        while (elapsed + 1e-6f >= Interval)
        {
            elapsed -= Interval;
            if (!actor.life.Dead) Sample(Interval);
        }
    }

    void Sample(float dt)
    {
        var life = actor.life;
        var layer = life.surface;
        var c = reg.surfaces;
        layer.BeginContact();
        var box = actor.Bounds;
        var lo = Vector3Int.FloorToInt(box.min/vs - Vector3.one*.04f);
        var hi = Vector3Int.FloorToInt(box.max/vs + Vector3.one*.04f);
        var head = actor.pos + Vector3.up*(actor.height*.9f);
        var eye = Vector3Int.FloorToInt(head/vs);
        bool submerged = false, smoke = false;
        int ignite = -1, oil = -1;
        ActorHit impact = default;
        igniteDelay -= dt;
        dripDelay -= dt;
        for (int y = lo.y; y <= hi.y; y++)
        for (int z = lo.z; z <= hi.z; z++)
        for (int x = lo.x; x <= hi.x; x++)
        {
            if (!w.In(x,y,z)) continue;
            int k = w.Idx(x,y,z);
            byte id = w.g[k];
            if (id == 0 && BodyManager.ContactMaterial(w,k,out byte body,out var motion,out float mass))
            {
                var hit=DebrisHit(body==reg.glass,mass,motion,box.center);
                if (hit.amount>impact.amount) impact=hit;
                layer.Touch(body);
                continue;
            }
            if (id == 0 || id >= reg.n) continue;
            bool atHead = x == eye.x && y == eye.y && z == eye.z;
            if (reg.kind[id] == MatKind.Liquid)
            {
                float level = y + w.mass[k];
                if (level <= box.min.y/vs + .001f || y >= box.max.y/vs) continue;
                if (atHead && level > head.y/vs) submerged = true;
                var mix = w.Mixture(k);
                for (int j = 0; j < mix.Count; j++) layer.Touch(mix.Id(j),mix.Volume(j));
                if (mix.Count == 1 && c.profiles[id].role == SurfaceRole.Fuel && w.mass[k] >= .5f) oil = k;
            }
            else
            {
                if (atHead && c.profiles[id].role == SurfaceRole.Smoke) smoke = true;
                layer.Touch(id);
                if (reg.kind[id] == MatKind.Solid && c.Pair(id,c.fire) && c.profiles[id].role == SurfaceRole.None)
                    ignite = k;
            }
        }
        life.Breathe(dt,submerged,smoke,head);
        ApplyImpact(life,impact);
        layer.Tick(life,c,dt,box.center);
        if (life.Dead) return;
        if (ignite >= 0 && igniteDelay <= 0 && layer[c.fire] > .2f)
        {
            byte target = w.g[ignite], state = w.state[ignite], source = c.fire;
            if (ShotContact.React(reg,ref target,ref source,w.mass[ignite],ref state,++seed,true)
                && target != 0 && c.profiles[target].role == SurfaceRole.Heat)
            {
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
            if (!w.In(p.x,p.y,p.z) || BodyManager.IsBodyCell(w,p.x,p.y,p.z)) return;
            int k = w.Idx(p.x,p.y,p.z);
            byte id = w.g[oil], state = w.state[oil];
            if (w.g[k] == 0 && ops.TryDeposit(k,LiquidMix.Pure(id,.25f),state,w.ChunkOf(k)))
            {
                ops.TransformExact(oil,id,w.ChunkOf(oil),w.mass[oil]-.25f);
                w.state[oil] = state;
                lastDrip = actor.pos;
                dripDelay = .4f;
            }
        }
    }

    // В единицах массы Rigidbody одиночный куб камня весит около 16.
    // Мелкие свободные частицы опасны только режущей кромкой.
    internal static ActorHit DebrisHit(bool sharp,float mass,Vector3 velocity,Vector3 point)
    {
        if (mass>=25 && velocity.sqrMagnitude>25)
        {
            float loss=(velocity.magnitude-5)*Mathf.Lerp(1,2.5f,Mathf.InverseLerp(25,150,mass));
            return new ActorHit(Mathf.Min(25,loss),DamageType.Physical,"Удар предмета",point,velocity*.3f);
        }
        if (sharp && velocity.sqrMagnitude>36)
            return new ActorHit(Mathf.Min(6,(velocity.magnitude-6)*.6f),DamageType.Physical,
                "Осколок стекла",point,velocity.normalized);
        return default;
    }

    internal static void ApplyImpact(ActorLife life,ActorHit hit)
    {
        if (hit.amount<=0 || life.impactDelay>0) return;
        life.Hit(hit);
        life.impactDelay=.5f;
    }
}
