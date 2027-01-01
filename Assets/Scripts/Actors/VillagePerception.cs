using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal enum Intent { Idle, Patrol, Return, Investigate, Search, Pursue, Strike, Fetch, Strafe, Reload, Reposition, Cover, Call, Guard, Flank,
        Intercept, Hold, Retreat, Flee, Regroup, SpringBack, Ambush, KeepRange, OpenDoor, Climb, Chop, Detour, EvadeSight, Assess, Hide,
        EscapeMaterial, Extinguish }

    internal sealed partial class Creature
    {
        internal (bool valid,Vector3 from,Vector3 to,bool clear) sightProbe;
        internal Vector3 lastSeen,waypoint,spawn,facing,observedSpeed,aimPoint;
        internal float memory,think,routeDelay,cooldown,sampleAge,searchTime;
        internal bool visible;
        internal PlayerController target;
        internal Intent intent;
        internal double asleepSince;
        internal float rest,walkUntil;
        internal int patrolStep;
        internal Vector3 patrolPoint;
    }

    // В обычном забеге единственная цель — герой. Участники одной стороны
    // не попадают в этот список, но по-прежнему могут попасть под пулю.
    internal readonly List<PlayerController> opponents=new();

    static Vector3 Flat(Vector3 v) => new Vector3(v.x,0,v.z);
    static Vector3 Eyes(PlayerController b) => b.pos+Vector3.up*(b.height*.8f);

    void Alert(Creature c,Vector3 position,float duration)
    {
        c.lightClue=LightClue.None;
        c.decision.noiseDistance=0;
        EndFollowMark(c);
        bool same=c.memory>0 && Flat(c.lastSeen-position).sqrMagnitude<.25f;
        c.lastSeen=position;
        c.memory=Mathf.Max(c.memory,duration);
        if(!same)
        {
            c.routeDelay=c.think=c.searchTime=c.walkUntil=0;
            c.ClearPath();
            c.detour=default;
            c.requested=false;
            c.retry=0;
            c.tactics.direction=default;
            c.tactics.next=0;
            c.tactics.checkedCover=false;
            if(c.tactics.action==Intent.Ambush) EndAction(c);
        }
        if(c.body==null && clock!=null) c.asleepSince=clock.elapsed;
    }

    internal void Noise(Vector3 where,float range,int except=0,Threat threat=Threat.None)
    {
        var danger=threat==Threat.None?default:Danger(where,threat);
        foreach(var c in all)
        {
            float heard=range*(c.effects?.hearing??1);
            if(!c.Alive || c.returnCycle!=0 || (where-c.position).sqrMagnitude>heard*heard) continue;
            if(threat!=Threat.None) HeardDanger(c,danger,threat,except!=0);
            if(c.id==except || c.visible || c.morale.fleeing) continue;
            // Выстрел союзника не замещает более свежую информацию о самой цели.
            if(except!=0 && c.memory>0) continue;
            // За 6 с житель проходит около 14 м, а звук слышен на 48 м.
            // Дать время на дорогу к источнику и короткий осмотр, не обновляя
            // саму отметку при перемещении скрытого игрока.
            float distance=Flat(where-c.position).magnitude;
            float travel=distance/Mathf.Max(1,c.speed);
            Alert(c,where,Mathf.Clamp(3+travel*1.25f,6,30));
            if(c.memory<=28.4f) c.decision.noiseDistance=distance;
            if(debug!=null)
            {
                debug.lastNoise[c.id]=where;
                debug.Log(c,$"Шум от #{except} • {where}");
            }
        }
    }

    bool Clear(Vector3 a,Vector3 b,bool bullet=false)=>Clear(a,b,out _,bullet);

    bool Clear(Vector3 a,Vector3 b,out int obstacle,bool bullet=false) =>
        SightLine.Clear(world,registry,vs,a,b,out obstacle,bullet);

    bool See(Creature c,PlayerController foe,out Vector3 point,bool prepared)
    {
        var eye=Eyes(c.body);
        point=foe.Bounds.center;
        var to=point-eye;
        float radius=Sight(c);
        if(to.sqrMagnitude>radius*radius) return false;
        if(to.sqrMagnitude>CreatureProfile.NearSight*CreatureProfile.NearSight && c.memory<=0 &&
            Vector3.Dot(c.facing,Flat(to).normalized)<CreatureProfile.SightDot-(c.effects?.visionArc??0)) return false;
        var probe=c.sightProbe;
        bool cached=prepared && probe.valid && foe==hero && eye.Equals(probe.from) && point.Equals(probe.to);
        if(cached ? probe.clear : Clear(eye,point)) return true;
        if(c.anatomy!=null && c.body.Actor)
            foreach(var n in c.anatomy.nodes.Values)
                if(n.eye && c.anatomy.Usable(n.id) && c.body.Actor.Surfaces.TryGetValue(n.id,out var s) && s &&
                    Clear(s.transform.TransformPoint(n.bounds.center),point))return true;
        if(c.effects?.smell>0 && c.memory<=0 && to.sqrMagnitude<c.effects.smell*c.effects.smell)
            Alert(c,foe.pos,2);
        point=Eyes(foe);
        if(Clear(eye,point)) return true;
        point=foe.pos+Vector3.up*(foe.height*.22f);
        return Clear(eye,point);
    }

    void ForgetSight(Creature c,bool finishStep=false)
    {
        if(c.diving) PullUp(c);
        c.tactics.next=0;
        c.tactics.reserve=false;
        c.tactics.sawReload=false;
        c.tactics.direction=Vector3.ClampMagnitude(c.observedSpeed*.65f,3);
        c.target=null;
        c.wing=0;
        c.support=false;
        c.visible=false;
        c.tactics.evadeTime=0;
        // Сохраняется лишь уже выбранный шаг в мире, без ссылки на цель,
        // без направления на скрытого противника и без нового поиска позиции.
        var old=c.decision;
        c.decision=default;
        if(finishStep && c.tacticTime>0 && old.firePoint.HasValue &&
            old.plan==c.intent && c.intent is (Intent.Strafe or Intent.Reposition))
        {
            c.decision.plan=old.plan;
            c.decision.firePoint=old.firePoint;
            c.decision.remaining=old.remaining;
        }
        else c.tacticTime=0;
        c.decision.cause=DecisionCause.Lost;
        c.strafeSide=0;
        c.observedSpeed=default;
        c.shotFlash=0;
        c.callTime=0;
        CancelAim(c);
    }

    void Sense(Creature c,float dt,bool prepared=false)
    {
        AdvanceDecision(c,dt);
        c.sampleAge+=dt;
        // Если уже прошли часть пути к звуку, дать закончить подход за углом.
        // Только один раз, с прежней отметкой. Нового знания о цели нет.
        if(c.memory>0 && c.memory<=dt && c.decision.noiseDistance>0)
        {
            float start=c.decision.noiseDistance;
            c.decision.noiseDistance=0;
            if(!c.visible && c.intent is (Intent.Investigate or Intent.OpenDoor or Intent.Detour) &&
                Flat(c.position-c.lastSeen).magnitude<=start-1.5f)
            {
                c.memory+=1.6f;
                debug?.Log(c,"Заканчивает подход к шуму • ещё 1,6 с");
            }
        }
        c.memory=Mathf.Max(0,c.memory-dt);
        if(c.memory<=0) c.lightClue=LightClue.None;
        c.think-=dt;
        if(c.target!=null && (c.target.life.Dead || !opponents.Contains(c.target))) c.think=0;
        if(c.think>0) return;
        c.think=(c.visible?.075f:.16f)+(c.id%5)*.009f;
        // На заведомо недостижимой дальности одиночная цель не требует
        // лучей обзора. Шум немедленно сбрасывает задержку через Alert.
        if(fullRadius>=0 && c.target==null && c.memory<=0 && opponents.Count==1 && opponents[0]==hero)
        {
            int band=DistanceBand(c);
            if(band>0)
            {
                float range=Sight(c)+4;
                if(Flat(hero.pos-c.position).sqrMagnitude>range*range)
                {
                    c.think+=(band==1 ? .08f : .22f);
                    return;
                }
            }
        }
        PlayerController found=null;
        Vector3 contact=default;
        float best=float.PositiveInfinity;
        foreach(var foe in opponents)
        {
            if(foe==null || foe.life.Dead || foe==c.body) continue;
            float score=(foe.pos-c.position).sqrMagnitude*(foe==c.target?.7f:1);
            if(score>=best || !See(c,foe,out var point,prepared)) continue;
            found=foe;
            contact=point;
            best=score;
        }
        if(found==null)
        {
            if(c.visible)
            {
                // Короткое перекрытие обзора во время сближения. Сразу
                // теряем цель и прицел, но ещё идём к последней отметке.
                bool following=c.rifle!=null && c.target==hero && !hero.life.Dead;
                ForgetSight(c,following);
                if(following && (c.intent==Intent.Pursue || c.decision.firePoint.HasValue))
                    c.decision.followMark=.35f;
            }
            return;
        }
        if(found!=c.target)
        {
            bool alerted=c.memory>0;
            // Только подтверждённый контакт. Пятно света не выдаёт оружие.
            if(c.resident!=null && found==hero && shooter?.active==true && nightLamp &&
                c.rifle==null && c.tool==null && heroSight.Illuminates(c.body.Bounds.center) &&
                dangerTime>=c.morale.surpriseAfter)
            {
                Scare(c,15,found.pos);
                c.morale.surpriseAfter=dangerTime+30;
            }
            bool resume=alerted && found==hero && c.decision.followMark>0 &&
                c.intent is (Intent.Pursue or Intent.Strafe or Intent.Reposition);
            if(c.tactics.action==Intent.Ambush)
            {
                EndAction(c);
                // Дать прочитать выход из засады даже при заряженном ружье.
                c.cooldown=Mathf.Max(c.cooldown,.35f);
            }
            ForgetSight(c,resume);
            c.decision.cause=DecisionCause.Contact;
            if(!c.profile.CanDive && !c.CanCharge && c.anger<=0 && !c.furious)
                c.decision.delay=Reaction(c)*(alerted?.6f:1);
            // Повторная оценка идёт на ходу. Запрет выстрела и окрика
            // до конца реакции остаётся тем же, что при новом контакте.
            if(resume) c.decision.followMark=c.decision.delay;
            c.routeDelay=0;
        }
        else if(c.sampleAge>0)
        {
            var velocity=Flat(found.pos-c.lastSeen)/c.sampleAge;
            c.observedSpeed=velocity.sqrMagnitude>144 ? Vector3.zero : Vector3.Lerp(c.observedSpeed,velocity,.78f);
        }
        c.sampleAge=0;
        c.target=found;
        c.lightClue=LightClue.None;
        c.tactics.sawReload=found==hero && shooter?.RunGun?.Remaining>0;
        c.walkUntil=0;
        c.visible=true;
        c.aimPoint=contact;
        c.facing=Flat(contact-c.position).normalized;
        c.lastSeen=found.pos;
        c.memory=MemoryDuration(c);
        c.searchTime=0;
    }

    Vector3 Destination(Creature c,float dt, Purpose? selected=null)
    {
        var task=selected??SelectTask(c,new Situation(c),dt);
        if(task==Purpose.Protect)
        {
            c.intent=Intent.Guard;
            var guard=Vector3.Lerp(c.ward.position,c.lastSeen,c.Person?.6f:.65f);
            return Flat(c.position-guard).sqrMagnitude<1?c.lastSeen:guard;
        }
        if(task==Purpose.Fight) { c.intent=Intent.Pursue; return c.lastSeen; }
        if(task==Purpose.Investigate)
        {
            if(c.searchTime<=0 && (c.position-c.lastSeen).sqrMagnitude>1.3f*1.3f)
            {
                c.intent=c.decision.followMark>0 ? Intent.Pursue : Intent.Investigate;
                return c.lastSeen;
            }
            c.intent=Intent.Search;
            c.searchTime+=dt;
            // Обследуем окрестность последней отметки. Координаты скрывшейся цели не читаются.
            int turn=Mathf.FloorToInt(c.searchTime/1.35f);
            if(turn==0 && c.tactics.direction.sqrMagnitude>.25f)
            {
                var ahead=c.lastSeen+c.tactics.direction;
                if(Loaded(ahead) && c.body.Fits(ahead,vs)) return ahead;
            }
            var dir=Quaternion.Euler(0,c.id*137+turn*112,0)*Vector3.forward;
            return c.lastSeen+dir*(1.6f+.35f*(turn%3));
        }
        c.searchTime=0;
        if(c.meeting!=null && !c.meeting.pier)
        {
            bool near=Flat(c.position-c.spawn).sqrMagnitude<.09f;
            c.intent=near?Intent.Idle:Intent.Return;
            return near?c.position:c.spawn;
        }
        if(c.walkUntil>0)
        {
            c.walkUntil-=dt;
            if(Flat(c.position-c.patrolPoint).sqrMagnitude>.09f && c.walkUntil>0)
            {
                c.intent=Intent.Patrol;
                return c.patrolPoint;
            }
            c.walkUntil=0;
            c.rest=1.5f+.45f*(c.id%5);
        }
        // Короткие обходы своего двора. После тревоги сначала вернуться домой.
        if(Flat(c.position-c.spawn).sqrMagnitude>25 ||
            (c.intent!=Intent.Idle && c.intent!=Intent.Patrol && Flat(c.position-c.spawn).sqrMagnitude>.36f))
        {
            c.intent=Intent.Return;
            return c.spawn;
        }
        c.intent=Intent.Idle;
        if((c.rest-=dt)<=0)
        {
            c.rest=2+(c.id%6)*.5f;
            float radius=c.pen!=null ? 1.4f : c.Person ? 2.25f : 4;
            float yaw=(c.id*71+137*++c.patrolStep)%360;
            var point=c.spawn+Quaternion.Euler(0,yaw,0)*Vector3.forward*radius;
            if(Loaded(point) && c.body.Fits(point,vs) &&
                (c.kind==Species.Crow || !c.body.Fits(point-Vector3.up*vs,vs)) &&
                Clear(c.body.Bounds.center,point+Vector3.up*(c.body.height*.5f)))
            {
                c.patrolPoint=point;
                c.walkUntil=4;
            }
        }
        return c.position;
    }
}

internal sealed partial class VillagePopulation
{
    // Только стенд Village. Здесь нельзя читать сетку во время фоновой симуляции.
    internal void DrawBehaviour(Camera cam)
    {
        if(!cam || Event.current.type!=EventType.Repaint) return;
        var original=GUI.color;
        var matrix=GUI.matrix;
        Vector2 ScreenPoint(Vector3 point)
        {
            var p=cam.WorldToScreenPoint(point);
            return new Vector2(p.x,Screen.height-p.y);
        }
        void Line(Vector2 a,Vector2 b,Color color)
        {
            Vector2 d=b-a;
            if(d.sqrMagnitude<1) return;
            GUI.color=color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y,d.magnitude,2),Texture2D.whiteTexture);
            GUI.matrix=matrix;
        }
        foreach(var c in active)
        {
            if(!c.Alive || debug==null && c.body.HiddenFromPlayer) continue;
            var at=cam.WorldToViewportPoint(c.body.Bounds.center);
            if(at.z<=0 || at.x<0 || at.x>1 || at.y<0 || at.y>1) continue;
            var start=ScreenPoint(c.position);
            var from=start;
            for(int i=c.path.Count-1;i>=0;i--)
            {
                var next=ScreenPoint(c.path[i]);
                Line(from,next,Color.cyan);
                from=next;
            }
            if(c.path.Count==0 && c.intent!=Intent.Idle) Line(start,ScreenPoint(c.waypoint),Color.cyan);
            if(c.visible) Line(ScreenPoint(Eyes(c.body)),ScreenPoint(c.aimPoint),Color.red);
            else if(c.memory>0) Line(start,ScreenPoint(c.lastSeen),Color.yellow);
            string label=c.intent==Intent.Strafe && c.support?"Прикрытие":Inspector.intents[(int)c.intent];
            GUI.color=original;
            var top=ScreenPoint(Eyes(c.body));
            XenoMenu.Banner(new Rect(top.x-70,top.y-25,140,21),$"#{c.id} {label}"+(c.rifle!=null?$" · {c.rifle.rounds}":""),GunPaint.Ice,12);
        }
        GUI.color=original;
        XenoMenu.Banner(new Rect(Screen.width*.5f-232,96,464,24),$"Путь — голубой   Цель — красный   Память — жёлтый   Очередь {requests.Count}",GunPaint.Text,13);
    }
}
