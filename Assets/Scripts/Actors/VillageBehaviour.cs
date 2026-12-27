using UnityEngine;

internal sealed partial class VillagePopulation
{
    void Behave(Creature c,float dt)
    {
        c.cooldown-=dt;c.routeDelay-=dt;
        var body=c.body;
        var foe=c.target;
        var delta=foe==null?Vector3.zero:foe.pos-c.position;
        float range=foe==null ? float.PositiveInfinity : delta.magnitude;
        c.callTimer-=dt;
        if(c.visible)
        {
            if(c.callTimer<=0)
            {
                c.callTime+=dt;
                if(c.callTime>=(c.company>0?.85f:0)) { Signal(c); c.callTimer=c.Person || c.kind==Species.Dog ? 1.8f : 4; c.callTime=0; }
            }
        }
        else c.callTime=0;
        if(c.memory<=0) c.life.Heal(c.Level(Mutation.Recovery)*dt);
        var goal=Destination(c,dt);
        c.anger-=dt;
        if(c.kind==Species.Crow)
        {
            FlyCrow(c,goal,Mathf.Min(.05f,dt));
            return;
        }
        float reach=body.radius+(foe?.radius??0)+.25f;
        bool close=foe!=null && !foe.life.Dead && range<=reach && c.visible &&
            Clear(body.Bounds.center,foe.Bounds.center);
        if(c.Person) TickRifle(c,dt);
        // У тарана уже есть видимый разбег. Удар в упор требует замаха.
        bool ram=c.charge>0 && !body.Striking;
        bool hit=ram ? close && c.cooldown<=0 : body.Strike(dt,foe,close,ref c.cooldown,c.attackDelay);
        bool stop=close || body.Striking;
        if(stop)
        {
            c.intent=Intent.Strike;
            CancelAim(c);
        }
        else if(c.Person) Armed(c,range,ref goal);
        if(!stop && c.visible && c.rifle==null && c.intent!=Intent.Fetch)
            Intercept(c,range,ref goal);
        if(!stop && c.memory>0 && c.pack!=0 && !Young(c.kind))
        {
            foreach(var young in active)
            {
                if(young.pack!=c.pack || !Young(young.kind) || !young.Alive ||
                    (young.position-c.position).sqrMagnitude>100) continue;
                if((young.position-c.lastSeen).sqrMagnitude>=100) continue;
                goal=Vector3.Lerp(young.position,c.lastSeen,.65f);
                if(Flat(c.position-goal).sqrMagnitude<1) goal=c.lastSeen;
                c.intent=Intent.Guard;
                break;
            }
        }
        if(hit)
        {
            if(ram) c.cooldown=c.attackDelay;
            if(foe!=hero) world?.sound?.Hit(foe.Bounds.center,true);
            body.life.surface.Exchange(foe.life.surface,registry.surfaces,dt);
            foe.life.Hit(new ActorHit(c.force*(c.anger>0?1.8f:1)*(1+.1f*Mathf.Min(c.friends,4)),DamageType.Physical,"Атака заражённого",foe.Bounds.center,delta.normalized*3*c.mass));
        }
        body.walkSpeed=c.speed*(c.anger>0?1.6f:c.furious?1.12f:1);
        if(c.intent==Intent.Patrol) body.walkSpeed*=.42f;
        var dir=Steer(c,goal,dt,stop);
        AnimalMotion(c,ref dir,dt);
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal float anger,callTimer,callTime;
        internal int shots;
        internal bool furious;
        internal FallenBody fallen;
    }

    void Death(Creature c)
    {
        world?.sound?.Call(c,true,true);
        c.fallen=new FallenBody(c.body,vs,!c.Person);
        Loot(c);
        Emit(c,0,true);
        if(c.Level(Mutation.Detonation)>0 && shooter!=null)
        {
            world?.sound?.Blast(c.body.Bounds.center,4);
            shooter.Ram(c.body.Bounds.center/vs,48);
        }
        if(c.rifle!=null)
        {
            c.rifle.position=c.position;
            c.rifle.reload=0;
            c.rifle.holder=0;
            c.rifle=null;
        }
        foreach(var witness in active)
        {
            if(!witness.Alive || (witness.position-c.position).sqrMagnitude>24*24 ||
                !Clear(witness.body.Bounds.center,c.position+Vector3.up*vs)) continue;
            if(witness.spouse!=c.root && witness.owner!=c.root &&
                !(witness.pack!=0 && witness.pack==c.pack)) continue;
            witness.furious=!all.Exists(a=>a.root==c.root && a.Alive);
            witness.anger=witness.furious ? 20 : 5;
            if(!witness.visible) Alert(witness,c.position,30);
        }
    }

}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal Vector3 rush;
        internal float charge,doorDelay;
        internal int friends;
    }

    static bool Young(Species kind) =>
        kind is Species.Chick or Species.Calf or Species.Piglet or Species.Kid or Species.Lamb;

    void Signal(Creature c)
    {
        world?.sound?.Call(c,true);
        if(c.kind is Species.Cock or Species.Crow or Species.Dog) Noise(c.position,26,c.id);
        c.friends=0;
        foreach(var a in all)
        {
            if(c==a || !a.Alive) continue;
            bool mates=c.company!=0 && c.company==a.company;
            float sq=(a.position-c.position).sqrMagnitude;
            if(mates && sq<64) c.friends++;
            if(sq>(mates?65*65:38*38)) continue;
            // Из двух потомков хозяина стадом управляет ближайший видящий опасность.
            if(a.owner==c.root && active.Exists(other=>other.root==c.root && other.visible &&
                other.Alive && (other.position-a.position).sqrMagnitude<sq)) continue;
            if(a.visible) continue;
            bool related=mates || a.owner==c.root || c.owner==a.root || a.root==c.spouse ||
                         c.pack!=0 && a.pack==c.pack;
            // Жители соседних дворов слышат окрик. Передаётся только отметка,
            // стрелять по ней или ретранслировать её без своего контакта нельзя.
            bool nearby=sq<=18*18 && (c.Person || c.kind==Species.Dog) &&
                        (a.Person || a.kind==Species.Dog);
            if(related || nearby) Alert(a,c.lastSeen,related?12:6);
        }
    }

    void AnimalMotion(Creature c,ref Vector3 dir,float dt)
    {
        var b=c.body;
        bool jump=false;
        if(c.pen?.PrivatelyTethered==true)
        {
            var post=c.pen.Tether;
            var rope=Vector3.ProjectOnPlane(c.position-(Vector3)post*vs,Vector3.up);
            if(world.In(post.x,post.y,post.z) && world.g[world.Idx(post.x,post.y,post.z)]!=0 &&
               rope.magnitude>vs*17 && Vector3.Dot(dir,rope)>=0)
                dir=-rope.normalized;
        }
        if(c.kind is Species.Bull or Species.Ram or Species.Boar or Species.Buck)
        {
            c.charge-=dt;
            if(c.charge<=-2 && c.visible && !b.Striking && (c.lastSeen-b.pos).magnitude>3)
            {
                c.charge=.95f;
                c.rush=Vector3.ProjectOnPlane(c.lastSeen-b.pos,Vector3.up).normalized;
            }
            if(c.charge>0)
            {
                b.walkSpeed*=2.1f;
                dir=c.rush;
                if(!b.Fits(b.pos+dir*vs,vs))
                {
                    world?.sound?.Hit(b.Bounds.center+dir*(b.radius+vs),false);
                    shooter?.Ram((b.Bounds.center+dir*(b.radius+vs))/vs,c.force);
                    c.charge=0;
                }
            }
        }
        else if(c.memory>0 && c.kind is Species.Cat or Species.Goat or Species.Kid or Species.Rabbit)
            jump=!b.Fits(b.pos+dir*vs,vs);
        if(c.Person && (c.doorDelay-=dt)<=0 && dir.sqrMagnitude>.001f)
        {
            if(c.intent!=Intent.Patrol && !b.Fits(b.pos+dir.normalized*(2*vs),vs))
                BodyManager.Instance?.OpenForResident(b,dir.normalized);
            c.doorDelay=.35f;
        }
        // Развести преследователей, не сдвигая их через коллизии мира.
        if(c.charge<=0)
        {
            Vector3 offset=default;
            void Avoid(PlayerController other)
            {
                var d=b.pos-other.pos;
                if(d.y>=other.height || -d.y>=b.height) return;
                d.y=0;
                float min=b.radius+other.radius+(other==hero?.18f:.34f);
                if(d.sqrMagnitude>=min*min) return;
                if(d.sqrMagnitude<.0001f) d=c.id%2==0?Vector3.right*.01f:Vector3.left*.01f;
                offset+=d.normalized*Mathf.Clamp01((min-d.magnitude)/Mathf.Max(.12f,b.radius*.5f));
            }
            foreach(var opponent in opponents) if(!opponent.life.Dead) Avoid(opponent);
            foreach(var neighbour in active)
                if(neighbour!=c && neighbour.Alive) Avoid(neighbour.body);
            dir=Vector3.ClampMagnitude(dir+offset*1.6f,1);
        }
        if(!c.visible && dir.sqrMagnitude>.01f) c.facing=dir.normalized;
        b.Step(dt,0,vs,dir.x,dir.z,jump);
    }
}
