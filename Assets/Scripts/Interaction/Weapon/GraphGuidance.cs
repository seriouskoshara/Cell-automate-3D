using System.Collections.Generic;
using UnityEngine;
using Node=GunGraph.Node;

public partial class Projectiles
{
    // У каждой ветви свой экземпляр тела. Захват цели происходит один раз
    // после подъёма, дальше меняется только направление к этому персонажу.
    sealed class Guidance
    {
        internal GunFrame frame;
        internal Node node;
        internal Rigidbody body;
        internal Vector3 anchor,course;
        internal float unit,rise,hold,range,speed,turn,elapsed,lifetime;
        internal bool gravity,lockTrigger;
        internal PlayerController target;
        internal VillagePopulation.Creature resident;

        internal void Release()
        {
            if(body)body.useGravity=gravity;
            if(lockTrigger)frame.run.owner.ReleaseFire();
        }
    }

    readonly List<Guidance> guided=new();
    internal int GuidedCount=>guided.Count;

    void ClearGuidance()
    {
        foreach(var item in guided)item.Release();
        guided.Clear();
    }

    void StartGuidance(GunValues v,Node n)
    {
        var f=v.frame;
        var rb=f.Get(v.Input(n,1))?.body;
        var manager=BodyManager.InWorld(w);
        if(!manager || !rb || !rb.gameObject.activeInHierarchy || rb.isKinematic)return;
        foreach(var other in guided)
            if(other.body==rb){f.run.Report("Тело уже наводится");return;}
        if(guided.Count>=32){f.run.Report("Самонаведение · предел 32 тела");return;}
        float unit=manager.BodyUnit;
        int height=v.Set(n,0);
        var item=new Guidance{
            frame=f,node=n,body=rb,unit=unit,gravity=rb.useGravity,
            anchor=rb.worldCenterOfMass+Vector3.up*(height*unit),
            rise=height/12f,hold=v.Set(n,1)*.01f,range=v.Set(n,2)*unit,
            speed=v.Set(n,3)*unit,turn=v.Set(n,4)*Mathf.Deg2Rad,
            lockTrigger=!f.flight && v.g.Launches(v.g.Next(n.id))
        };
        if(item.lockTrigger)f.run.owner.HoldFire();
        rb.useGravity=false;
        rb.linearVelocity=height==0?Vector3.zero:Vector3.up*(12*unit);
        guided.Add(item);
    }

    void Acquire(Guidance item,Vector3 position)
    {
        var combat=fp.combat;
        if(combat==null)return;
        float best=item.range*item.range;
        void Consider(PlayerController actor,VillagePopulation.Creature resident)
        {
            if(actor==null || actor==combat.GraphPlayer || actor.life.Dead)return;
            var box=actor.Bounds;
            float distance=box.SqrDistance(position);
            if(distance>best || !Loaded(Vector3Int.FloorToInt(box.center/item.unit),out _))return;
            best=distance;
            item.target=actor;
            item.resident=resident;
        }
        Consider(combat.Enemy,null);
        if(combat.population!=null)
            foreach(var c in combat.population.active)if(c.Alive)Consider(c.body,c);
    }

    void StepGuidance(float dt)
    {
        for(int i=guided.Count-1;i>=0;i--)
        {
            var item=guided[i];
            var rb=item.body;
            bool miss=false;
            var center=Vector3.zero;
            if(rb && rb.gameObject.activeInHierarchy && !rb.isKinematic)
            {
                center=rb.worldCenterOfMass/item.unit;
                if(Loaded(Vector3Int.FloorToInt(center),out _) && AdvanceGuidance(item,dt,out miss))continue;
            }
            guided.RemoveAt(i);
            item.Release();
            if(!miss)continue;
            // Сигнал «Нет цели» и его продолжение используют реальное положение
            // тела, даже если подъём был остановлен потолком.
            var f=item.frame;
            f.point=f.center=center;
            f.cell=Vector3Int.FloorToInt(center);
            f.contact=false;
            f.Record(item.node,at:center);
            Resume(f,item.node);
        }
    }

    bool AdvanceGuidance(Guidance item,float dt,out bool miss)
    {
        miss=false;
        var rb=item.body;
        var position=rb.worldCenterOfMass;
        if(item.target==null)
        {
            item.elapsed+=dt;
            if(item.elapsed<item.rise+item.hold)
            {
                var delta=item.anchor-position;
                // Двигаем физическое тело, не перенося его сквозь перекрытия.
                rb.linearVelocity=item.elapsed<item.rise
                    ?Vector3.ClampMagnitude(delta/dt,12*item.unit)
                    :Vector3.zero;
                return true;
            }
            Acquire(item,position);
            if(item.target==null){miss=true;return false;}
            item.lifetime=1+1.5f*item.range/item.speed;
            if(item.lockTrigger){item.frame.run.owner.ReleaseFire();item.lockTrigger=false;}
        }
        var target=item.target;
        if(target.life.impactBody==rb)return false;
        if(target.life.Dead || (item.resident!=null
            ? !item.resident.Alive || item.resident.body!=target
            : fp.combat?.Enemy!=target))return false;
        var point=target.Bounds.center;
        if(!Loaded(Vector3Int.FloorToInt(point/item.unit),out _))return false;
        var desired=(point-position).normalized;
        if(desired==default || (item.lifetime-=dt)<=0)return false;
        item.course=item.course==default?desired:Vector3.RotateTowards(item.course,desired,item.turn*dt,0);
        rb.linearVelocity=item.course*item.speed;
        return true;
    }
}
