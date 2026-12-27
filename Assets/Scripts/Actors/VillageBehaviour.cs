using UnityEngine;

internal sealed partial class VillagePopulation
{
    void Behave(Creature c,float dt)
    {
        Sober(c);
        if(c.company!=0) CountCompany(c);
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
                if(c.callTime>=(c.company>0?.85f:0)) { Signal(c); c.callTimer=c.profile.CallPeriod; c.callTime=0; }
            }
        }
        else c.callTime=0;
        if(c.memory<=0) c.life.Heal(Recovery(c)*dt);
        var goal=Destination(c,dt);
        c.anger-=dt;
        if(c.profile.CanDive)
        {
            FlyCrow(c,goal,Mathf.Min(.05f,dt));
            return;
        }
        float reach=Reach(c);
        bool close=foe!=null && !foe.life.Dead && range<=reach && c.visible &&
            Clear(body.Bounds.center,foe.Bounds.center);
        if(close && c.tool!=null) close=CanReach(c,foe);
        if(c.profile.CanShoot) TickRifle(c,dt);
        // У тарана уже есть видимый разбег. Удар в упор требует замаха.
        bool ram=c.charge>0 && !body.Striking;
        bool hit=ram ? close && c.cooldown<=0 : body.Strike(dt,foe,close,ref c.cooldown,c.attackDelay,
            Windup(c),StrikeDot(c),close?null:ChopDestination(c));
        if(!ram && body.ContactFrame && !hit) HitLandscape(c);
        else if(hit && c.Weapon==ToolKind.Scythe) HitLandscape(c);
        bool stop=close || body.Striking;
        if(stop)
        {
            c.intent=Intent.Strike;
            CancelAim(c);
        }
        else if(c.profile.CanShoot) Armed(c,range,ref goal);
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
            HitOpponent(c,foe,dt);
        }
        if(!ram && body.ContactFrame && c.Weapon==ToolKind.Scythe)
            foreach(var other in opponents)
                if(other!=foe && !other.life.Dead && CanReach(c,other) &&
                    Vector3.Dot(Flat(other.pos-c.position).normalized,body.StrikeHeading)>=StrikeDot(c))
                    HitOpponent(c,other,dt);
        body.walkSpeed=WalkSpeed(c);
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
        debug?.Log(c,"Гибель • "+c.life.Last.source);
        world?.sound?.Call(c,true,true);
        c.fallen=new FallenBody(c.body,vs,!c.Person);
        if(!c.retired && !c.excluded && c.life.Dead) AwardShard(c.id);
        Loot(c);
        DropTool(c);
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
            if(!CloseTo(witness,c) && witness.owner!=c.root &&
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
        internal Vector3 drive;
        internal float charge,doorDelay;
        internal int friends;
    }

    static bool Young(Species kind) =>
        kind is Species.Chick or Species.Calf or Species.Piglet or Species.Kid or Species.Lamb;

    internal sealed partial class Creature
    {
        internal long heard;
        internal double heardAt;
        internal int caller;
        internal Vector3 callOrigin;
        internal string callReason;
    }

    long signalID;
    readonly System.Collections.Generic.HashSet<int> nearbyRoots=new();

    void CountCompany(Creature c)
    {
        nearbyRoots.Clear();
        foreach(var a in active)
            if(a.root!=c.root && a.Alive && c.company==a.company &&
                (a.position-c.position).sqrMagnitude<64) nearbyRoots.Add(a.root);
        c.friends=nearbyRoots.Count;
    }

    Tie Opinion(Creature a,Creature b)=>a.resident!=null && b.resident!=null &&
        ties.TryGetValue((a.root,b.root),out var t)?t:null;

    bool CloseTo(Creature a,Creature b)
    {
        if(a.spouse!=0 && a.spouse==b.root) return true;
        var link=Opinion(a,b);
        return link!=null && (link.reasons.Contains("Родня") || link.attachment>=75 && link.trust>=60);
    }

    void Signal(Creature c)
    {
        world?.sound?.Call(c,true);
        if(c.kind is Species.Cock or Species.Crow or Species.Dog) Noise(c.position,26,c.id);
        long id=++signalID;
        debug?.Log(c,$"Увидел цель • окрик {id}");
        foreach(var a in all)
        {
            if(c==a || !a.Alive || a.visible || a.heard==id) continue;
            float sq=(a.position-c.position).sqrMagnitude;
            if(sq>65*65) continue;
            var link=Opinion(a,c);
            bool family=CloseTo(a,c);
            bool mates=c.company!=0 && c.company==a.company;
            bool related=a.owner==c.root || c.owner==a.root || c.pack!=0 && a.pack==c.pack;
            bool trusted=link!=null && link.trust>=55 && link.help>=35;
            bool nearby=(c.Person || c.kind==Species.Dog) && (a.Person || a.kind==Species.Dog);
            float radius=family || mates?65:related || trusted?38:nearby?18:0;
            if(link!=null && link.trust<25 && !family) radius=8;
            if(radius==0 || sq>radius*radius) continue;
            if(a.owner==c.root && active.Exists(other=>other.root==c.root && other.visible &&
                other.Alive && (other.position-a.position).sqrMagnitude<sq)) continue;
            if(!Clear(Eyes(c.body),a.body!=null?Eyes(a.body):a.position+Vector3.up*vs*6) && sq>36) continue;
            if(a.memory>0 && !family && a.memory>6) continue;
            a.heard=id;a.heardAt=clock?.elapsed??0;a.caller=c.id;a.callOrigin=c.position;
            a.callReason=family?"Близкий":mates?"Компания":trusted?"Доверие":related?"Стая или хозяин":"Рядом";
            // Слышна позиция зовущего. Координаты противника нужно получить самостоятельно.
            Alert(a,c.position,family?18:mates || related || trusted?12:6);
            debug?.Log(a,$"Окрик {id} от #{c.id} • {a.callReason} • поиск у {a.callOrigin}");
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
        if(c.profile.CanCharge)
        {
            c.charge-=dt;
            if(c.charge<=-CreatureProfile.ChargeRecovery && c.visible && !b.Striking && (c.lastSeen-b.pos).magnitude>CreatureProfile.ChargeRange)
            {
                c.charge=CreatureProfile.ChargeDuration;
                c.rush=Vector3.ProjectOnPlane(c.lastSeen-b.pos,Vector3.up).normalized;
            }
            if(c.charge>0)
            {
                b.walkSpeed=ChargeSpeed(b.walkSpeed,c.charge);
                dir=c.rush;
                if(!b.Fits(b.pos+dir*vs,vs))
                {
                    world?.sound?.Hit(b.Bounds.center+dir*(b.radius+vs),false);
                    shooter?.Ram((b.Bounds.center+dir*(b.radius+vs))/vs,c.force);
                    c.charge=0;
                }
            }
        }
        else if(c.memory>0 && c.profile.JumpsObstacles)
            jump=!b.Fits(b.pos+dir*vs,vs);
        if(c.Person && (c.doorDelay-=dt)<=0 && dir.sqrMagnitude>.001f)
        {
            if(c.intent!=Intent.Patrol && !b.Fits(b.pos+dir.normalized*(2*vs),vs))
                BodyManager.Instance?.OpenForResident(b,dir.normalized);
            c.doorDelay=.35f;
        }
        // Развести преследователей, не сдвигая их через коллизии мира.
        if(c.charge<=0 && !c.AtTable)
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
        if(c.resident!=null) dir=ResidentMotion(c,dir,b.walkSpeed,Mathf.Min(.05f,dt));
        b.Step(dt,0,vs,dir.x,dir.z,jump);
    }

    internal static Vector3 ResidentMotion(Creature c,Vector3 wish,float speed,float dt)
    {
        var data=c.resident.settings;
        if(speed<=0 || c.body?.WindingUp==true) return c.drive=Vector3.zero;
        float current=c.drive.magnitude,target=wish.magnitude*speed;
        Vector3 heading=current>.001f?c.drive/current:wish.normalized;
        if(target>.001f)
            heading=Vector3.RotateTowards(heading,wish.normalized,
                VillageCatalog.ByBuild(data.turnDegrees,c.root)*Mathf.Deg2Rad*dt,0);
        // На крутом повороте сбрасываем ход. Иначе радиус поворота на бегу
        // больше расстояния до узла пути и человек нарезает круги у дверей.
        if(target>.001f) target*=Mathf.Clamp01(Vector3.Dot(heading,wish.normalized));
        var rates=target>current?data.acceleration:data.braking;
        c.drive=heading*Mathf.MoveTowards(current,target,VillageCatalog.ByBuild(rates,c.root)*dt);
        return c.drive/speed;
    }
}
