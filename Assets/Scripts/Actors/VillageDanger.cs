using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal enum Threat { None, Chase=10, Fight=15, Shot=30, Blast=40 }

    internal struct DangerZone
    {
        internal Vector3 center;
        internal float radius;
        internal double until;
        internal int id;
    }

    internal struct Morale
    {
        internal float fear,threshold,hp;
        internal int missing;
        internal int lastEvent;
        internal double asleepAt,alarmAfter;
        internal bool cried,queued,pendingStep;
        internal double shotAfter,blastAfter,contactAfter,surpriseAfter,holdUntil,reviewAt,quietSince,progressAt;
        internal bool fleeing,hiding,blocked,exitStep,exposed,seekingCover,homeLeg;
        internal Vector3 threat,progress,exitDirection;
        internal List<DangerZone> zones;
    }

    internal sealed partial class Creature
    {
        internal Morale morale;
    }

    double dangerTime;
    int incident;
    const float DangerLifetime=60;
    const int ZoneLimit=8;

    // Один номер события для всех свидетелей. У каждого собственный снимок:
    // неуслышанный выстрел не расширяет известную ему зону.
    DangerZone Danger(Vector3 where,Threat kind) => new DangerZone {
        center=where,radius=(float)kind,until=dangerTime+DangerLifetime,id=++incident };

    void RememberDanger(Creature c,DangerZone news)
    {
        ref var m=ref c.morale;
        var zones=m.zones??=new List<DangerZone>(ZoneLimit);
        if(m.fleeing && !m.exitStep && !m.hiding) m.reviewAt=0;
        int oldest=0;
        for(int i=zones.Count-1;i>=0;i--)
        {
            var z=zones[i];
            if(z.until<=dangerTime) { zones.RemoveAt(i); continue; }
            if(z.id==news.id) return;
            if(Flat(z.center-news.center).sqrMagnitude>z.radius*z.radius*.25f) continue;
            // Не тащим центр за бегущим игроком.
            news.center=z.center;
            news.radius=Mathf.Max(z.radius,news.radius);
            zones[i]=news;
            return;
        }
        if(zones.Count==ZoneLimit)
        {
            for(int i=1;i<zones.Count;i++) if(zones[i].until<zones[oldest].until) oldest=i;
            zones[oldest]=news;
        }
        else zones.Add(news);
    }

    bool Unsafe(Creature c,Vector3 point)
    {
        if(c.morale.zones==null) return false;
        foreach(var z in c.morale.zones)
            if(z.until>dangerTime && Flat(point-z.center).sqrMagnitude<=z.radius*z.radius) return true;
        return false;
    }

    // Кратчайшее расстояние от известной угрозы до отрезка пути.
    static float SegmentDistanceSq(Vector3 from,Vector3 to,Vector3 point)
    {
        var line=Flat(to-from);
        var delta=Flat(point-from);
        float t=Mathf.Clamp01(Vector3.Dot(line,delta)/Mathf.Max(.0001f,line.sqrMagnitude));
        return (delta-line*t).sqrMagnitude;
    }

    bool EscapePassage(Creature c,Vector3 from,Vector3 to)
    {
        if(!c.morale.fleeing && c.tactics.action is not (Intent.Retreat or Intent.Regroup)) return true;
        return SafeSegment(c,from,to);
    }

    bool SafeSegment(Creature c,Vector3 from,Vector3 to)
    {
        var threat=c.morale.threat;
        if(threat!=default && SegmentDistanceSq(from,to,threat)+.001f<Mathf.Min(9,Flat(from-threat).sqrMagnitude)) return false;
        if(c.morale.zones!=null)
            foreach(var z in c.morale.zones)
            {
                if(z.until<=dangerTime) continue;
                float r=z.radius*z.radius;
                if(Flat(from-z.center).sqrMagnitude>r && SegmentDistanceSq(from,to,z.center)<=r) return false;
            }
        return true;
    }

    void Scare(Creature c,float amount,Vector3 source)
    {
        ref var m=ref c.morale;
        m.fear=Mathf.Min(100,m.fear+amount);
        m.threat=c.visible?c.lastSeen:source;
        m.quietSince=dangerTime;
    }

    void HeardDanger(Creature c,DangerZone zone,Threat kind,bool friendly)
    {
        if(zone.id<=c.morale.lastEvent) return;
        c.morale.lastEvent=zone.id;
        RememberDanger(c,zone);
        if(friendly) return;
        // Звук поддерживает тревогу. Долгая стрельба сама по себе не
        // доводит здоровую группу до паники, а ранения учитываются отдельно.
        bool nearBlast=kind==Threat.Blast && (zone.center-c.position).sqrMagnitude<=15*15;
        if(nearBlast && dangerTime>=c.morale.blastAfter)
        {
            c.morale.blastAfter=dangerTime+.75;
            Scare(c,25,zone.center);
        }
        if(!nearBlast && (kind is Threat.Shot or Threat.Blast) && dangerTime>=c.morale.shotAfter)
        {
            c.morale.shotAfter=dangerTime+1;
            Scare(c,Mathf.Clamp(20-c.morale.fear,0,10),zone.center);
        }
    }

    static float PanicThreshold(Creature c)=>PanicThreshold(c,new Situation(c));

    static float PanicThreshold(Creature c,in Situation state)
    {
        float limit=c.resident?.temper switch {
            "Пугливый"=>30, "Осторожный"=>50, "Агрессивный"=>80,
            "Упрямый"=>90, "Безрассудный"=>110, _=>65 };
        if(!c.Person) limit=c.kind switch {
            Species.Wolf or Species.Dog=>75,
            Species.Fox or Species.Cat=>50,
            Species.Crow=>45,
            _ when c.CanCharge=>85,
            _ when Young(c.kind)=>25,
            _=>40 };
        if(c.traits.Contains(Mutation.Detonation)) return 121;
        if(state.angry) limit+=15;
        if(c.traits.Contains(Mutation.Vitality)) limit+=10;
        float health=state.health;
        return limit+Mathf.Min(20,state.alcohol*5)+(state.armed?10:0)+
            Mathf.Min(15,state.support*5)-(health<.25f?20:health<.5f?10:0);
    }

    struct Alarm
    {
        internal Creature listener;
        internal double due;
        internal Vector3 source;
        internal float amount;
        internal DangerZone zone;
    }
    readonly List<Alarm> alarms=new();
    static bool SameGroup(Creature a,Creature b) =>
        a.company!=0 && a.company==b.company || a.pack!=0 && a.pack==b.pack ||
        a.owner==b.root && b.root!=0 || b.owner==a.root && a.root!=0;

    bool Companion(Creature a,Creature b) => SameGroup(a,b) || CloseTo(a,b);

    // Вызывается ровно при входе в бегство. Один канал на свидетеля,
    // распространение следующей волны возможно лишь на последующих тактах.
    void SpreadPanic(Creature c)
    {
        var zone=Danger(c.position,Threat.Chase);
        bool cry=c.Person && c.morale.fear>=c.morale.threshold+10;
        c.morale.cried=cry;
        if(cry) world?.sound?.PanicCall(c);
        foreach(var a in Near(c.position,15))
        {
            if(a==c || !a.Alive || a.morale.fleeing || a.morale.alarmAfter>dangerTime ||
                a.growing>0 || !a.Person && !SameGroup(a,c)) continue;
            var delta=c.position-a.position;
            float sq=delta.sqrMagnitude;
            if(sq>225) continue;
            bool looking=sq<=CreatureProfile.NearSight*CreatureProfile.NearSight ||
                Vector3.Dot(a.facing,Flat(delta).normalized)>=CreatureProfile.SightDot;
            bool open=(looking || cry && sq<=144) && Clear(Eyes(a.body),Eyes(c.body));
            bool seen=looking && open;
            if(!seen && !(cry && sq<=(open?144:16))) continue;
            bool together=Companion(a,c);
            // Соседние крики одной толпы не создают очередь из N² событий.
            a.morale.alarmAfter=dangerTime+2;
            alarms.Add(new Alarm {listener=a,source=c.position,zone=zone,amount=together?15:5,
                due=dangerTime+.3+.9*VoxelRenderer.Hash(village.Seed,c.id,a.id)});
        }
    }

    void DeliverPanic()
    {
        for(int i=alarms.Count-1;i>=0;i--)
        {
            var alarm=alarms[i];
            if(dangerTime<alarm.due) continue;
            alarms[i]=alarms[^1];
            alarms.RemoveAt(alarms.Count-1);
            var c=alarm.listener;
            if(!c.Alive || c.body==null || c.morale.fleeing) continue;
            RememberDanger(c,alarm.zone);
            Scare(c,alarm.amount,alarm.source);
        }
    }

    void UpdateMorale(Creature c,float dt)
    {
        ref var m=ref c.morale;
        if(c.life.tissue is TissueBody t && (t.reaction.burning>0 || t.touchingHazard || t.reaction.pain>.15f))
        {
            float fear=(t.reaction.burning>0?24:0)+t.reaction.pain*18+(t.touchingHazard?10:0);
            Scare(c,fear*dt,t.touchingHazard?t.hazardPoint:c.position);
        }
        float lost=c.life.UsesTissue?(c.observedDamage==c.life.HitVersion?0:c.life.LastLoss):m.hp-c.life.HP;
        c.observedDamage=c.life.HitVersion;
        m.hp=c.life.HP;
        if(lost>0 || (c.missing & ~m.missing)!=0)
        {
            var from=c.visible?c.lastSeen:c.position;
            RememberDanger(c,Danger(from,Threat.Fight));
            Scare(c,(c.missing & ~m.missing)!=0 ? 45 : Mathf.Min(lost*100/c.life.Max,30),from);
        }
        m.missing=c.missing;
        if(c.visible)
        {
            m.threat=c.lastSeen;
            m.quietSince=dangerTime;
            if(dangerTime>=m.contactAfter)
            {
                bool close=Flat(c.lastSeen-c.position).sqrMagnitude<9;
                RememberDanger(c,Danger(c.lastSeen,close?Threat.Fight:Threat.Chase));
                m.contactAfter=dangerTime+1;
            }
        }
        c.situation=new Situation(c);
        m.threshold=PanicThreshold(c,c.situation);
        if(!m.fleeing && m.fear>=m.threshold && !c.diving && c.charge<=0 &&
            c.jumpAxis==default && c.stagger<=0)
        {
            m.fleeing=true;
            m.alarmAfter=dangerTime+30;
            m.exitDirection=default;
            m.holdUntil=dangerTime+5+c.root%6;
            m.reviewAt=0;
            m.progress=c.position;
            m.progressAt=dangerTime+2;
            CancelAim(c);
            c.body.BreakStrike();
            SpreadPanic(c);
            debug?.Log(c,"Паника • бегство");
        }
        if(!c.visible && m.fear>0 && dangerTime>m.quietSince+1)
            m.fear=Mathf.Max(0,m.fear-dt*(Unsafe(c,c.position)?.5f:m.hiding && !m.exposed?4:2));
    }
}
