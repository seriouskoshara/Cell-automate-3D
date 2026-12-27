using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal Vector3 tacticPoint;
        internal float tacticTime, strideTime, shotFlash;
        internal Vector3 stride;
        internal int strafeSide;
        internal bool blockedShot;
    }

    static (float spread,float reload,float distance,float lead) Training(Creature c) => c.skill switch
    {
        Skill.Hunter=>(1.5f,2.2f,30f,1f),
        Skill.Farmer=>(4f,2.8f,22f,.72f),
        Skill.Drunk=>(14f,5f,10f,.12f),
        _=>(7f,3.5f,16f,.45f)
    };

    const float ShotSpacing=.48f;
    float RifleRange(Creature c,System.Collections.Generic.List<StatStep> steps=null) =>
        StatValue.Start(Stat.Range,Training(c).distance,steps,StatSource.Skill,(int)c.skill)
            .Apply(StatSource.Cartridge,StatOp.AtMost,vs*Shooter.ResidentRound.range).value;

    static float ShotInterval(Creature c,float range,System.Collections.Generic.List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.ShotInterval,ShotSpacing,steps);
        if(c.support && c.rifle.rounds==2 && range>4)
            v=v.Apply(StatSource.Cover,StatOp.Set,1.35f,condition:StatCondition.Supporting);
        return v.value;
    }

    static void CancelAim(Creature c)
    {
        c.body?.Aim(Vector3.zero);
    }

    void TickRifle(Creature c,float dt)
    {
        c.tacticTime-=dt;
        c.strideTime-=dt;
        c.shotFlash-=dt;
        var gun=c.rifle;
        if(gun==null) return;
        gun.position=c.position;
        if(gun.rounds>0) return;
        float duration = Training(c).reload;
        if(gun.reload<=0)
        {
            gun.reload=duration;
            world?.sound?.Reload(c.position,false,false);
        }
        float before=gun.reload;
        gun.reload-=dt*c.life.surface.Reload;
        float insert=duration*(1-Shotgun.InsertAt);
        if(before>insert && gun.reload<=insert)
            world?.sound?.Play("Cartridge",SoundBus.Weapon,c.position,.51f,12);
        if(gun.reload<=0)
        {
            gun.rounds=2; gun.reload=0;
            world?.sound?.Reload(c.position,false,true);
        }
        c.mount?.SyncReload(1-gun.reload/duration);
    }

    bool FindRifle(Creature c,float range,ref Vector3 goal)
    {
        if(!c.CanGrip)return false;
        Rifle chosen=null;
        float best=c.memory>0 ? 18*18 : 8*8;
        foreach(var gun in rifles)
        {
            if(gun.holder!=0) continue;
            float d=(gun.position-c.position).sqrMagnitude;
            if(d>=best || (gun.lot!=c.lot && !Clear(Eyes(c.body),gun.position+Vector3.up*vs))) continue;
            best=d;chosen=gun;
        }
        if(chosen==null) return false;
        if(best>1.8f*1.8f || !Clear(c.body.Bounds.center,chosen.position+Vector3.up*vs))
        {
            if(range>3) { goal=chosen.position; c.intent=Intent.Fetch; }
            return false;
        }
        DropTool(c);
        chosen.holder=c.id;
        c.rifle=chosen;
        Stats(c);
        c.mount?.SetVisible(true);
        return true;
    }

    static Vector3 Shoulder(PlayerController body) => body.pos+Vector3.up*(body.height*.65f);

    // Ствол и цель в метрах. Скорость и гравитация выстрела в клетках.
    Vector3 Lead(Creature c,Vector3 muzzle,out float flight)
    {
        var round=Shooter.ResidentRound;
        float speed=round.speed*vs;
        var v=c.observedSpeed*Training(c).lead;
        var point=c.aimPoint;
        for(int i=0;i<4;i++)
        {
            float t=(point-muzzle).magnitude/speed;
            point=c.aimPoint+v*t+Vector3.up*(round.gravity*vs*.5f*t*t);
        }
        flight=(point-muzzle).magnitude/speed;
        return point;
    }

    static Vector3 Scatter(Creature c,Vector3 direction,int seed)
    {
        var rng=new SimRandom((uint)seed);
        rng.Seed(c.id,c.shots+1);
        float angle=Spread(c);
        return Quaternion.LookRotation(direction)*Quaternion.Euler(
            (rng.Rf()*2-1)*angle,(rng.Rf()*2-1)*angle,0)*Vector3.forward;
    }

    bool FireLane(Creature c,Vector3 from,Vector3 to)
    {
        if(!Clear(from,to,true)) return false;
        Vector3 delta=to-from;
        var ray=new Ray(from,delta.normalized);
        float length=delta.magnitude;
        foreach(var a in active)
        {
            if(a==c || !a.Alive) continue;
            var bounds=a.body.Bounds;
            if(bounds.Contains(from) || bounds.IntersectRay(ray,out float d) && d<length) return false;
        }
        return true;
    }

    bool LineUp(Creature c,Vector3 start,Vector3 muzzle,out Vector3 point)
    {
        point=Lead(c,muzzle,out float time);
        var round=Shooter.ResidentRound;
        if(time<.001f || time>round.range/round.speed || !FireLane(c,start,muzzle)) return false;
        // Выбор позиции проверяет номинальную дугу. Разброс применяется только к реальной пуле.
        int parts=Mathf.Max(1,Mathf.CeilToInt(time*5));
        Vector3 prev=muzzle;
        for(int i=1;i<=parts;i++)
        {
            float f=(float)i/parts;
            Vector3 next=Vector3.Lerp(muzzle,point,f)-Vector3.up*(.5f*round.gravity*vs*time*time*f*f);
            if(!FireLane(c,prev,next)) return false;
            prev=next;
        }
        return true;
    }

    // Решение о выстреле не управляет ногами. Стрелять можно на первом же
    // свободном такте, в том числе во время манёвра или зова товарищей.
    void Armed(Creature c,float range,ref Vector3 goal)
    {
        if(c.rifle==null && (FindTool(c,range,ref goal) || !FindRifle(c,range,ref goal))) return;
        if(c.rifle.rounds==0)
        {
            CancelAim(c);
            c.intent=Intent.Reload;
            if(Manoeuvre(c,true,ref goal)) goal=c.position;
            return;
        }
        if(!c.visible || shooter==null)
        {
            CancelAim(c);
            return;
        }
        var start=Shoulder(c.body);
        var dir=(c.aimPoint-start).normalized;
        var muzzle=start+dir*(c.body.radius+vs);
        if(range>RifleRange(c) || c.target==hero && shooter.OffscreenAhead(c.body.Bounds.center))
        {
            CancelAim(c);
            return;
        }
        c.body.Aim(dir);
        if(!c.support || range<=4) c.cooldown=Mathf.Min(c.cooldown,ShotSpacing);
        if(c.cooldown<=0)
        {
            if(c.mount?.Ready==true)
            {
                c.body.Aim(Lead(c,muzzle,out _)-muzzle);
                c.body.PrepareRig(0,vs);
                c.body.Actor.Apply();
                muzzle=c.mount.Muzzle(2-c.rifle.rounds);
            }
            if(!LineUp(c,start,muzzle,out var point))
            {
                Manoeuvre(c,false,ref goal);
                if(c.intent!=Intent.Reposition) Strafe(c,range,ref goal);
                return;
            }
            c.blockedShot=false;
            Vector3 launch=Scatter(c,(point-muzzle).normalized,village.Seed);
            shooter.EnemyShot(c.id,start/vs,(muzzle-start)/vs,launch,point/vs);
            c.shots++;
            debug?.Log(c,"Выстрел • линия свободна");
            c.body.ShowShot(launch);
            Noise(c.position,42,c.id);
            c.shotFlash=.24f;
            // У прикрывающего остаётся патрон, пока сосед уходит заряжать.
            c.cooldown=ShotInterval(c,range);
            c.rifle.rounds--;
            if(c.rifle.rounds==0)
            {
                c.tacticTime=c.strideTime=0;
                TickRifle(c,0);
            }
        }
        Strafe(c,range,ref goal);
    }

    // Короткий участок движения фиксируется в мире, иначе пересчёт каждый
    // кадр заставляет стрелка метаться у угла или бегать кругами.
    void Strafe(Creature c,float range,ref Vector3 goal)
    {
        float preferred=Training(c).distance*(c.anger>0 ? .25f : .52f);
        if(c.strideTime<=0 || c.stride!=c.position && Flat(c.stride-c.position).sqrMagnitude<.16f)
        {
            var forward=Flat(c.lastSeen-c.position).normalized;
            var right=Vector3.Cross(Vector3.up,forward);
            float advance=Mathf.Clamp(range-preferred,-2.4f,2.8f);
            if(c.wing!=0) c.strafeSide=c.wing;
            if(c.strafeSide==0) c.strafeSide=c.id%2==0?1:-1;
            c.strideTime=.95f+.13f*(c.id%4);
            c.stride=c.position;
            float best=float.NegativeInfinity;
            for(int i=0;i<8;i++)
            {
                float side=i%2==0?c.strafeSide:-c.strafeSide;
                var move=right*side*(i<4?2.3f:1.05f);
                if(i%4<2) move+=forward*advance;
                var p=c.position+move;
                if(!Loaded(p) || !c.body.Fits(p,vs) || c.body.Fits(p-Vector3.up*vs,vs) ||
                    !Clear(c.body.Bounds.center,c.body.Bounds.center+move)) continue;
                float score= -Mathf.Abs(Flat(c.lastSeen-p).magnitude-preferred);
                if(FireLane(c,Shoulder(c.body)+move,c.aimPoint)) score+=5;
                score-=Crowding(c,p);
                if(side==c.strafeSide) score+=c.wing==0?.7f:2;
                if(i<4) score+=.55f;
                if(score<=best) continue;
                best=score;
                c.stride=p;
            }
            if(c.stride==c.position)
            {
                c.strideTime=.25f;
                return;
            }
            c.routeDelay=0;
            c.strafeSide=-c.strafeSide;
        }
        if(c.stride==c.position) return;
        c.intent=Intent.Strafe;
        goal=c.stride;
    }
}

internal sealed partial class VillagePopulation
{
    // Выбор места ограничен ближним окружением. До найденной точки ещё нужно дойти обычным маршрутом.
    bool Manoeuvre(Creature c,bool hide,ref Vector3 goal)
    {
        if(c.memory<=0) return true;
        if(hide && !c.visible && !Clear(c.lastSeen+Vector3.up*(6*vs),c.body.Bounds.center,true)) return true;
        if(c.tacticTime<=0 || c.blockedShot==hide)
        {
            c.blockedShot=!hide;
            c.tacticTime=hide ? 1.15f : .65f;
            c.tacticPoint=c.position;
            float best=float.NegativeInfinity;
            var forward=Flat(c.lastSeen-c.position).normalized;
            var right=Vector3.Cross(Vector3.up,forward);
            float preference=c.id%2==0?1:-1;
            var threat=c.visible ? c.aimPoint : c.lastSeen+Vector3.up*(6*vs);
            for(int i=0;i<12;i++)
            {
                float side=i%2==0 ? preference : -preference;
                int ring=i/4+1;
                Vector3 move=right*side*(1.15f*ring);
                if(i%4>=2) move+=forward*(hide?-1.4f:.8f);
                var candidate=c.position+move;
                if(!Loaded(candidate) || !c.body.Fits(candidate,vs) ||
                    c.body.Fits(candidate-Vector3.up*vs,vs)) continue;
                var chest=candidate+Vector3.up*c.body.height*.55f;
                bool protectedSpot=!Clear(threat,chest,true);
                var shoulder=Shoulder(c.body)+move;
                if(!hide && !FireLane(c,shoulder,threat)) continue;
                if(!Clear(c.body.Bounds.center,chest)) continue;
                float score=-move.magnitude-Crowding(c,candidate);
                if(hide)
                {
                    if(protectedSpot) score+=10;
                    score+=Vector3.Distance(candidate,c.lastSeen)-Vector3.Distance(c.position,c.lastSeen);
                }
                else if(protectedSpot) score+=3;
                if(score<=best) continue;
                best=score;
                c.tacticPoint=candidate;
            }
            c.routeDelay=0;
        }
        if((c.tacticPoint-c.position).sqrMagnitude<.12f) return hide;
        goal=c.tacticPoint;
        c.intent=hide ? Intent.Cover : Intent.Reposition;
        return false;
    }
}
