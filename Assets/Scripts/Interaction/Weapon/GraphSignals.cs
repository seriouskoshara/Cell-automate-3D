using System;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

public partial class Projectiles
{
    [Flags] enum Outcome { Observe=0,Direct=1,Replace=2 }

    float graphTime;
    void Later(GunFrame f,float delay,Action action,bool lockTrigger)
    {
        if(!f.flight){f.run.owner.Schedule(delay,action,lockTrigger);return;}
        float at=graphTime+delay;
        int i=waiting.Count;
        while(i>0 && waiting[i-1].time>at)i--;
        waiting.Insert(i,(at,action));
    }
    void Resume(GunFrame f,Node n,int output=0,bool reaim=false)
    {
        if(reaim && f.run.owner.currentAim!=null)
        {
            var aim=f.run.owner.currentAim();
            if((aim.aim-aim.origin).sqrMagnitude>.001f)
            {
                f.origin=f.point=aim.origin;f.aim=aim.aim;f.axis=(f.aim-f.point).normalized;
                f.cell=Vector3Int.FloorToInt(f.point);f.contact=false;f.orientation=default;
            }
        }
        if(Loaded(f.cell,out _))Execute(f,f.plan.graph.Next(n.Wire(output)));
    }

    Outcome Execute(GunFrame f,Node n)
    {
        if(n==null)return Outcome.Observe;
        var g=f.plan.graph;
        Node Next(int i=0)=>g.Next(n.Wire(i));
        var v=new GunValues(f,this);
        var result=Outcome.Observe;
        switch(n.kind)
        {
            case K.Fire:case K.Launch:
                SpawnGroup(f,n,v);return result;
            case K.Both:
                return Execute(f.Fork(),Next())|Execute(f.Fork(),Next(1));
            case K.If:
                return Execute(f,Next(v.Test(n,1)?0:1));
            case K.Alternate:
                if(!f.run.choices.TryGetValue((n.id,f.cycle),out int index))
                {
                    var order=n.value switch{0=>f.run.local.alternation,1=>f.run.barrel.memory.alternation,_=>f.run.alternation};
                    order.TryGetValue(n.id,out index);
                    order[n.id]=1-index;
                    f.run.choices[(n.id,f.cycle)]=index;
                }
                return Execute(f,Next(index));
            case K.Sequence:
                float pause=v.Set(n,0)*.01f;
                result=Execute(f.Fork(),Next());
                Later(f,pause,()=>Resume(f.Fork(),n,1),g.Launches(Next(1)));
                return f.plan.Replaces(Next(1))?result|Outcome.Replace:result;
            case K.Delay:
                Later(f,v.Set(n,0)*.01f,()=>Resume(f,n,0,n.interval!=0),g.Launches(Next()));
                return f.plan.Replaces(Next())?Outcome.Replace:result;
            case K.Queue:
                float gap=v.Set(n,1)*.01f;
                int ticks=v.Set(n,0);
                void Tick(int i)
                {
                    var tick=f.Fork();tick.tick=i;tick.cycle=++f.run.cycle;tick.Record(n,i);
                    Resume(tick,n);
                    if(i==ticks)Resume(tick,n,2);
                }
                bool launches=g.Launches(Next()) || g.Launches(Next(2));
                Tick(1);
                for(int i=2;i<=ticks;i++)
                {
                    int ordinal=i;
                    Later(f,(ordinal-1)*gap,()=>Tick(ordinal),launches);
                }
                return f.plan.Replaces(Next()) || f.plan.Replaces(Next(2))?Outcome.Replace:result;
            case K.Print:case K.StoreShape:
                var shape=n.kind==K.Print?v.Read(n).shape:v.Shape(n,1);
                if(shape?.lanes.Length>0)f.run.Memory(n).shapes[n.value]=shape;
                f.Record(n,0,shape);
                break;
            case K.Remember:case K.Counter:
                var memory=f.run.Memory(n).numbers;
                bool known=memory.TryGetValue(n.value,out float old);
                float number;
                if(n.kind==K.Counter)
                {
                    float step=v.Set(n,4);
                    number=known?old+step:n.values[2];
                    if(number>n.values[3] || number<n.values[2])number=n.values[2];
                }
                else number=v.Num(n,1)+(n.values[2]!=0?old:0);
                memory[n.value]=GunValues.Limit(number);
                f.Record(n,memory[n.value]);break;
            case K.Direct:
                f.projectile.impact?.Invoke();
                if(Next()!=null)(f.projectile.completions??=new()).Add((f,n));
                return Outcome.Direct;
            case K.Blast:
                var blast=GraphBlast(v,n);
                f.Record(n,blast.radius,at:blast.center);
                result=Outcome.Replace;break;
            case K.Compress:
                int absorbed=CompressMatter(v,n,out var origin,out var body);
                f.Record(n,absorbed,at:origin,body:body);
                result=Outcome.Replace;break;
            case K.GuideBody:
                StartGuidance(v,n);return Outcome.Replace;
            case K.Emit:case K.Replace:
                Vector3 center;
                int changed=n.kind==K.Emit?Release(v,n,out center):ReplaceMatter(v,n,out center);
                f.Record(n,changed,at:center);
                result=Outcome.Replace;break;
            case K.Grow:
                GrowMatter(v,n);return Outcome.Replace;
            case K.Pull:case K.Push:case K.Front:case K.Vortex:
                StartField(v,n);return Outcome.Replace;
        }
        return result|Execute(f,Next());
    }
}
