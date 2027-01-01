using UnityEngine;
using System.Collections.Generic;

internal sealed partial class VillagePopulation
{
    // У каждого бегущего не более одного запроса. В очереди храним
    // персонажа, а не координаты, чтобы выбирать выход по свежим данным.
    const int EscapeBudget=2;
    readonly Queue<Creature> escapeQueue=new();
    bool batchEscape;

    void ProcessEscapes()
    {
        batchEscape=false;
        int left=EscapeBudget;
        while(left>0 && escapeQueue.Count!=0)
        {
            var c=escapeQueue.Dequeue();
            c.morale.queued=false;
            if(c.body==null || !c.Alive || !c.morale.fleeing || c.growing>0) continue;
            Escape(c);
            left--;
        }
    }

    void RequestEscape(Creature c)
    {
        ref var m=ref c.morale;
        if(m.queued) return;
        m.queued=true;
        escapeQueue.Enqueue(c);
        if(c.tactics.action is (Intent.Flee or Intent.Hide) && !(m.hiding &&
            (c.visible || Unsafe(c,c.position)))) return;
        // Пока ждём полной оценки, сразу прерываем бой. Короткий шаг
        // проходит через тот же Steer, что и обычное движение.
        var away=Flat(c.position-m.threat).normalized;
        var p=c.position+away*1.5f;
        if(!Loaded(p) || !SafeSegment(c,c.position,p)) p=c.position;
        m.hiding=m.seekingCover=m.homeLeg=false;
        m.exitStep=m.pendingStep=true;
        SetAction(c,Intent.Flee,p,0);
    }

    bool Tethered(Creature c,out Vector3 anchor)
    {
        anchor=default;
        if(c.pen?.PrivatelyTethered!=true) return false;
        var post=c.pen.Tether;
        anchor=(Vector3)post*vs;
        return world.In(post.x,post.y,post.z) && world.g[world.Idx(post.x,post.y,post.z)]!=0;
    }

    // Дальняя цель только за пределами всех известных зон. Если вокруг
    // опасность, короткий отрезок выхода может заканчиваться ещё внутри.
    bool Refuge(Creature c,Vector3 point)
    {
        if(Unsafe(c,point) || !Footing(c,point) ||
            Tethered(c,out var anchor) && Flat(point-anchor).magnitude>17*vs) return false;
        var threat=c.morale.threat;
        return SegmentDistanceSq(c.position,point,threat)+.01f>=
            Mathf.Min(16,Flat(threat-c.position).sqrMagnitude);
    }

    bool FindRefuge(Creature c,out Vector3 goal)
    {
        var threat=c.morale.threat;
        Vector3 chosen=default;
        float best=float.NegativeInfinity;
        void Consider(Vector3 p,float bonus)
        {
            if(p==default || !Refuge(c,p)) return;
            float score=bonus-Flat(p-c.position).magnitude;
            if(!Clear(threat+Vector3.up*vs*5,p+Vector3.up*c.body.height*.55f)) score+=8;
            if(score>best) { best=score;chosen=p; }
        }
        Consider(c.resident?.home??c.spawn,14);
        foreach(var a in active)
        {
            if(a==c || !a.Alive || a.morale.fleeing ||
                (a.position-c.position).sqrMagnitude>30*30 ||
                !Companion(a,c)) continue;
            if(!Clear(Eyes(c.body),Eyes(a.body))) continue;
            Consider(a.position+Flat(c.position-a.position).normalized*1.7f,8);
        }
        goal=chosen;
        return best>float.NegativeInfinity;
    }

    // Дом известен по адресу, но рельеф за окном симуляции неизвестен.
    // Продвигаемся проверенными участками без принудительной загрузки чанков.
    bool HomeLeg(Creature c,out Vector3 goal)
    {
        goal=c.position;
        var home=c.resident?.home??c.spawn;
        if(home==default || Loaded(home) || Unsafe(c,home) || Tethered(c,out _)) return false;
        var delta=Flat(home-c.position);
        if(delta.sqrMagnitude<9 || Vector3.Dot(delta,Flat(c.position-c.morale.threat))<0) return false;
        var dir=delta.normalized;
        for(float d=Mathf.Min(12,delta.magnitude);d>=3;d-=3)
        {
            var p=c.position+dir*d;
            if(!SafeSegment(c,c.position,p) || !EscapeFloor(c,ref p)) continue;
            goal=p;
            return true;
        }
        return false;
    }

    // Улица может подниматься и опускаться. Ищем ближайший уровень опоры
    // в пределах метра от ног. Проходимость самого пути проверит навигация.
    bool EscapeFloor(Creature c,ref Vector3 p)
    {
        if(!Loaded(p)) return false;
        if(c.profile.CanDive) return c.body.Fits(p,vs);
        p.y=Mathf.Round(p.y/vs)*vs;
        bool free=c.body.Fits(p,vs);
        float step=free?-vs:vs;
        for(int i=0;i<Mathf.CeilToInt(1/vs)+(free?1:0);i++)
        {
            p.y+=step;
            if(c.body.Fits(p,vs)==free) continue;
            if(free) p.y+=vs;
            return Footing(c,p);
        }
        return false;
    }

    // Не запрашиваем поиск пути для каждого кандидата. До восьми направлений,
    // сначала наружу из перекрывающихся зон, затем к закрытой от угрозы точке.
    bool ExitStep(Creature c,bool stalled,out Vector3 goal)
    {
        var origin=c.position;
        var threat=c.morale.threat;
        var away=Flat(origin-threat).normalized;
        if(c.morale.zones!=null)
            foreach(var z in c.morale.zones)
                if(z.until>dangerTime && Flat(origin-z.center).sqrMagnitude<=z.radius*z.radius)
                    away+=Flat(origin-z.center).normalized;
        if(away.sqrMagnitude<.01f) away=Quaternion.Euler(0,c.id*137,0)*Vector3.forward;
        away=Quaternion.Euler(0,(c.id%5-2)*6,0)*away.normalized;
        float best=float.NegativeInfinity;
        goal=origin;
        bool tied=Tethered(c,out var anchor);
        for(int i=0;i<8;i++)
        {
            var dir=Quaternion.Euler(0,i*45,0)*away;
            var p=origin+dir*(tied?Mathf.Min(3,14*vs):stalled?3:6);
            if(tied && Flat(p-anchor).magnitude>17*vs) continue;
            if(!SafeSegment(c,origin,p) || !EscapeFloor(c,ref p)) continue;
            float score=Vector3.Dot(dir,away)*6;
            if(!stalled) score+=Vector3.Dot(dir,c.morale.exitDirection)*3;
            if(!Unsafe(c,p)) score+=4;
            if(!Clear(threat+Vector3.up*vs*5,p+Vector3.up*c.body.height*.55f)) score+=3;
            if(!Clear(Eyes(c.body),Eyes(c.body)+dir*2)) score-=7;
            if(stalled && Vector3.Dot(dir,Flat(c.tactics.point-origin).normalized)>.8f) score-=9;
            if(score>best) { goal=p;best=score; }
        }
        return best>float.NegativeInfinity;
    }

    // Учитываем только запомненный источник. Стена должна закрывать
    // и корпус, и голову присевшего жителя.
    bool Screened(Creature c,Vector3 p)
    {
        var source=c.morale.threat+Vector3.up*vs*5;
        return !Clear(source,p+Vector3.up*c.body.height*.75f) &&
            !Clear(source,p+Vector3.up*c.body.height*.4f);
    }

    bool NearbyCover(Creature c,out Vector3 goal)
    {
        var away=Flat(c.position-c.morale.threat).normalized;
        if(away==default) away=Vector3.forward;
        goal=c.position;
        // Сначала ближнее кольцо. Обход от направления бегства к бокам.
        for(int radius=3;radius<=6;radius+=3)
        for(int i=0;i<7;i++)
        {
            int angle=(i%2==0?1:-1)*((i+1)/2)*45;
            var p=c.position+Quaternion.Euler(0,angle,0)*away*radius;
            if(!EscapeFloor(c,ref p) || !Refuge(c,p) || !Screened(c,p) || !Straight(c,p)) continue;
            goal=p;
            return true;
        }
        return false;
    }

    void Settle(Creature c)
    {
        ref var m=ref c.morale;
        m.blocked=m.exitStep=false;
        m.exposed=!Screened(c,c.position);
        if(m.exposed && !c.profile.CanDive && NearbyCover(c,out var shelter))
        {
            m.hiding=false;
            m.seekingCover=true;
            m.reviewAt=dangerTime+.5;
            m.progressAt=dangerTime+2;
            m.progress=c.position;
            SetAction(c,Intent.Flee,shelter,0);
            return;
        }
        // В чистом поле сохраняем позицию вместо бесконечной смены целей.
        m.hiding=true;
        m.seekingCover=false;
        m.reviewAt=dangerTime+(m.exposed?4:1);
        if(c.tactics.action!=Intent.Hide) SetAction(c,Intent.Hide,c.position,0);
        c.tactics.point=c.position;
    }

    // Удерживаем позицию для самообороны. Повторный отказ маршрута
    // не меняет задачу и не отменяет начатый ответный удар.
    void HoldCorner(Creature c)
    {
        ref var m=ref c.morale;
        if(c.tactics.action!=Intent.Flee) SetAction(c,Intent.Flee,c.position,0);
        m.blocked=m.exitStep=true;
        m.seekingCover=m.homeLeg=false;
        m.reviewAt=dangerTime+1;
        m.progressAt=dangerTime+2;
        m.progress=c.position;
        c.goal=c.waypoint=c.tactics.point=c.position;
        c.drive=c.detour=default;
        c.requested=false;
        c.ClearPath();
    }

    void Escape(Creature c)
    {
        ref var m=ref c.morale;
        ref var t=ref c.tactics;
        if(m.blocked && t.action==Intent.Flee)
        {
            t.point=c.position;
            if(dangerTime<m.reviewAt || c.body.Striking) return;
        }
        bool inside=Unsafe(c,c.position);
        if(batchEscape)
        {
            bool due=m.hiding ? inside || c.visible || t.action!=Intent.Hide || dangerTime>=m.reviewAt :
                t.action!=Intent.Flee || dangerTime>=m.reviewAt || dangerTime>=m.progressAt ||
                !m.blocked && Flat(c.position-t.point).sqrMagnitude<.64f;
            if(due) RequestEscape(c);
            return;
        }
        if(m.hiding && !inside && !c.visible && dangerTime>=m.holdUntil &&
            dangerTime-m.quietSince>=30 && m.fear<=m.threshold*.4f && !Unsafe(c,c.spawn))
        {
            m.fleeing=m.hiding=false;
            EndAction(c);
            c.memory=c.searchTime=c.walkUntil=0;
            c.lightClue=LightClue.None;
            c.rest=3;
            return;
        }
        if(m.hiding && !inside && !c.visible)
        {
            if(t.action!=Intent.Hide || dangerTime>=m.reviewAt) Settle(c);
            return;
        }
        float distanceSq=Flat(c.position-t.point).sqrMagnitude;
        bool reached=distanceSq<.64f;
        bool stalled=dangerTime>=m.progressAt && Flat(c.position-m.progress).sqrMagnitude<.25f;
        if(dangerTime>=m.progressAt)
        {
            m.progressAt=dangerTime+2;
            m.progress=c.position;
        }
        bool running=t.action==Intent.Flee && !m.pendingStep;
        m.pendingStep=false;
        if(running && !stalled && (!reached || m.blocked) && dangerTime<m.reviewAt) return;
        m.reviewAt=dangerTime+.5;
        // Шестиметровый выход перестаёт быть местной целью, если при
        // обходе стены до него уже больше девяти метров. Дальние дома сохраняем.
        bool longDetour=running && m.exitStep && distanceSq>81;
        if(longDetour) m.exitDirection=Flat(c.drive).normalized;
        if(running && !longDetour && !stalled && !reached && (!m.seekingCover || Screened(c,t.point)) &&
            (c.profile.CanDive ? Loaded(t.point) && c.body.Fits(t.point,vs) : Footing(c,t.point)) &&
            (m.exitStep || m.homeLeg || !Unsafe(c,t.point)) && EscapePassage(c,c.position,t.point)) return;

        if(!inside && !c.visible && running && (reached || m.seekingCover && !stalled) && !m.homeLeg)
        {
            Settle(c);
            return;
        }
        m.hiding=m.seekingCover=m.homeLeg=false;
        var point=c.position;
        bool urgent=stalled || c.visible && Flat(c.position-m.threat).sqrMagnitude<=36;
        bool found=!urgent && !c.profile.CanDive && FindRefuge(c,out point);
        if(!urgent && !found) m.homeLeg=HomeLeg(c,out point);
        if(!inside && !c.visible && !urgent && !m.homeLeg &&
            (!found && running && reached || found && Flat(point-c.position).sqrMagnitude<=.64f))
        {
            Settle(c);
            return;
        }
        m.exitStep=!m.homeLeg && (!found || Flat(point-c.position).sqrMagnitude<=.64f);
        if(m.exitStep && !ExitStep(c,stalled,out point))
        {
            HoldCorner(c);
            return;
        }
        m.exitDirection=Flat(point-c.position).normalized;
        if(m.blocked && t.action==Intent.Flee)
        {
            CancelAim(c);
            t.point=point;
            c.routeDelay=c.retry=0;
        }
        else SetAction(c,Intent.Flee,point,0);
        m.blocked=false;
    }
}
