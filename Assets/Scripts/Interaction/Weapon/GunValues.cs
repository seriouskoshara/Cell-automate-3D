using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Op=GunGraph.Op;
using Node=GunGraph.Node;
using CellRules;

internal sealed class GunMemory
{
    internal readonly Dictionary<int,float> numbers=new();
    internal readonly Dictionary<int,GraphShape> shapes=new();
    internal readonly Dictionary<int,int> alternation=new();
    internal void CopyTo(GunMemory target)
    {
        foreach(var p in numbers)target.numbers[p.Key]=p.Value;
        foreach(var p in shapes)target.shapes[p.Key]=p.Value;
        foreach(var p in alternation)target.alternation[p.Key]=p.Value;
    }
}

internal sealed class GunRun
{
    internal readonly GunMemory local=new();
    internal NodeWeapon owner;
    internal NodeWeapon.Barrel barrel;
    internal Dictionary<int,int> alternation;
    internal int seed,serial,cycle;
    internal Vector3 muzzle,aim;
    internal readonly Dictionary<(int node,int cycle),int> choices=new();
    internal void Report(string issue)
    {
        if(owner.lastIssue==issue)return;
        owner.lastIssue=issue;
        Debug.LogWarning("Оружие · "+issue);
    }
    internal GunMemory Memory(Node n)=>n.values[1] switch{2=>local,1=>barrel.memory,_=>owner.bank};
}

// Данные завершённых команд сохраняются только в их собственной ветви.
internal sealed class GunResult
{
    internal Rigidbody body;
    internal GunResult parent;
    internal int id;
    internal float number;
    internal GraphShape shape;
    internal Vector3 point,axis,normal;
    internal byte sample,state;
}

internal struct GunFrame
{
    internal BarrelProgram plan,payload;
    internal Projectiles.GraphShot projectile;
    internal Color light;
    internal GunRun run;
    internal Vector3 origin,aim,point,axis,normal;
    internal Vector3Int cell;
    internal int tick,branch,cycle,targetType;
    internal float retained;
    internal float Strength=>flight?retained:1;
    internal Vector3 center;
    internal Quaternion orientation;
    internal GunFrame Fork()
    {
        var next=this;
        next.branch=++run.serial;
        return next;
    }
    internal bool contact,flight;
    internal byte sample,state;
    internal GunResult data;
    internal void Record(Node n,float number=0,GraphShape shape=null,Vector3? at=null,Rigidbody body=null)
    {
        data=new GunResult{parent=data,id=n.id,number=number,shape=shape,point=at??point,body=body,axis=axis,normal=normal,sample=sample,state=state};
    }
    internal GunResult Get(Node n)
    {
        for(var p=data;p!=null;p=p.parent)if(p.id==n.id)return p;
        return null;
    }
}

internal sealed class GunValues
{
    internal struct Reading
    {
        internal Vector3 point;
        internal byte sample,state;
        internal float count,fraction;
        internal bool found;
        internal GraphShape shape;
    }
    internal readonly GunFrame frame;
    internal readonly Projectiles world;
    internal readonly GunGraph g;
    internal Quaternion Rotation=>frame.contact && !frame.orientation.Equals(default(Quaternion))?frame.orientation:Quaternion.LookRotation(frame.axis.sqrMagnitude>.001f?frame.axis:Vector3.forward);
    Dictionary<int,float> numbers;
    Dictionary<int,bool> tests;
    Dictionary<int,Reading> readings;
    Dictionary<int,GraphShape> shapes;
    Dictionary<int,Vector3> vectors;
    Dictionary<int,byte> materials;
    Dictionary<GraphShape,GraphShape.Mask> masks;
    internal Dictionary<int,(int query,bool accepted)> filters;
    internal int filterQuery;
    internal GunValues(GunFrame frame,Projectiles world=null)
    {this.frame=frame;this.world=world;g=frame.plan.graph;}
    internal GunValues Fork(GunResult data)
    {
        if(world==null)return this;
        var next=frame.Fork();
        next.data=data??frame.data;
        return new GunValues(next,world);
    }
    internal Node Input(Node n,int i)=>g.Input(n,i);
    internal static float Calculate(Op op,float a,float b)=>op switch
    {
        Op.Add=>a+b,Op.Subtract=>a-b,Op.Multiply=>a*b,Op.Divide=>b==0?0:a/b,
        Op.Min=>Mathf.Min(a,b),Op.Max=>Mathf.Max(a,b),_=>b
    };
    internal bool Variable(Node n,int index)
    {
        int i=n.Def.settings[index].input;
        return i>=0 && Dynamic(g.Dependency(n.links[i]));
    }
    internal int Set(Node n,int index)
    {
        if(index>=n.Def.settings.Count)return 0;
        var s=n.Def.settings[index];
        if(s.input<0 || n.links[s.input]==0)return n.values[index];
        if(world==null && Variable(n,index))return Bounds(n,index).max;
        return Resolve(n,index,out _,out _);
    }
    // У некоторых источников границы известны до спуска. Например, номер
    // третьего такта не превратится в десять копий даже при таком лимите карты.
    internal (int min,int max) Bounds(Node n,int index)
    {
        var s=n.Def.settings[index];
        var src=Input(n,s.input);
        var op=n.Operation(s.input,src);
        (int low,int high)=src.Parameter(n.links[s.input])?Bounds(src,0):src.kind switch
        {
            K.Queue=>(1,Set(src,0)),
            K.Counter=>(src.values[2],src.values[3]),
            _=>(-1000000,1000000)
        };
        if(op==Op.Divide && low<=0 && high>=0)return (s.min,s.max);
        int Apply(int b)=>s.Clamp(Calculate(op,n.values[index],b));
        int a=Apply(low),b=Apply(high);
        return (Math.Min(a,b),Math.Max(a,b));
    }
    // Прогноз, инспектор и игра округляют один раз, уже после операции.
    internal int Resolve(Node n,int index,out float operand,out float raw)
    {
        var s=n.Def.settings[index];
        operand=Num(n,s.input);
        raw=Limit(Calculate(n.Operation(s.input,Input(n,s.input)),n.values[index],operand));
        return s.Clamp(raw);
    }
    Dictionary<int,bool> dynamicNodes;
    Dictionary<int,bool> branchInputs;
    internal bool PerBranch(Node n)
    {
        if(n==null || n.Step || n.Watches)return false;
        if((branchInputs??=new()).TryGetValue(n.id,out bool result))return result;
        if(n.kind==K.Random && n.interval==2)return true;
        foreach(int link in n.links)if(PerBranch(g.Dependency(link)))return branchInputs[n.id]=true;
        return branchInputs[n.id]=false;
    }
    internal bool Dynamic(Node n)
    {
        if(n==null)return false;
        if((dynamicNodes??=new()).TryGetValue(n.id,out bool result))return result;
        if(n.kind is not (K.Number or K.Arithmetic or K.Add or K.Remap))return true;
        foreach(int link in n.links)if(Dynamic(g.Dependency(link)))return dynamicNodes[n.id]=true;
        return dynamicNodes[n.id]=false;
    }
    internal Reading Read(Node n)
    {
        if((readings??=new()).TryGetValue(n.id,out var r))return r;
        if(world!=null)r=world.Sense(this,n);
        return readings[n.id]=r;
    }
    internal (byte id,byte state) Sample(Node n,int i)
    {
        var src=Input(n,i);
        if(src==null)return (frame.sample,frame.state);
        if(src.kind==K.Sample){var r=Read(src);return (r.sample,r.state);}
        var data=frame.Get(src);
        return data==null?(frame.sample,frame.state):(data.sample,data.state);
    }
    internal byte Matter(Node n,int i)
    {
        var src=Input(n,i);
        if(src==null)return 0;
        if(src.kind>=K.Water)return frame.plan.materials.ids[src.kind];
        if(frame.payload!=null && frame.payload.fire.links[3]==n.links[i])return frame.payload.material;
        if((materials??=new()).TryGetValue(src.id,out byte result))return result;
        if(src.kind==K.ChooseMatter)result=Matter(src,Test(src,0)?1:2);
        else
        {
            byte id=Sample(src,0).id;
            result=frame.plan.installed.Contains(id)?id:Matter(src,1);
        }
        return materials[src.id]=result;
    }
    internal static float Limit(float value)=>float.IsNaN(value)?0:Mathf.Clamp(value,-1000000,1000000);
    internal float Num(Node dest,int i)
    {
        int wire=dest.links[i];
        if(wire==0)return 0;
        if((numbers??=new()).TryGetValue(wire,out float known))return known;
        var n=g.Find(wire);
        if(n.Parameter(wire))return numbers[wire]=frame.Get(n)?.number??Set(n,0);
        float a,b;
        switch(n.kind)
        {
            case K.Number:a=n.value/(n.interval==0?1:n.interval==1?10f:100f);break;
            case K.Probe:a=frame.sample;break;
            case K.Recall:
                if(frame.run==null || !frame.run.Memory(n).numbers.TryGetValue(n.value,out a))a=Num(n,0);
                break;
            case K.Add:case K.Arithmetic:
                a=Num(n,0);b=Num(n,1);
                a=Calculate((Op)((int)Op.Add+n.value),a,b);break;
            case K.Remap:
                int from=Set(n,0),to=Set(n,1);
                float t=from==to?0:(Num(n,0)-from)/(to-from);
                a=Mathf.LerpUnclamped(Set(n,2),Set(n,3),n.values[4]==0?Mathf.Clamp01(t):t);break;
            case K.Random:
                a=Num(n,0);b=Num(n,1);
                if(a>b)(a,b)=(b,a);
                int repeat=n.interval switch{1=>frame.cycle,2=>frame.branch,_=>0};
                float pick=RuleBook.Roll(RuleBook.Mix(unchecked((uint)((frame.run?.seed??0)*730201+n.id*599+repeat))));
                if(n.value==0)a=Mathf.Lerp(a,b,pick);
                else if(Mathf.Ceil(a)>Mathf.Floor(b))a=Mathf.Round(a);
                else a=Mathf.Min(Mathf.Floor(b),Mathf.Floor(Mathf.Lerp(Mathf.Ceil(a),Mathf.Floor(b)+1,pick)));
                break;
            case K.Direction:a=Vector3.Distance(Vector(n,0),Vector(n,1));break;
            case K.Sample:a=Read(n).sample;break;
            case K.FindTarget:a=Read(n).count;break;
            case K.Count:a=GunGraph.Socket(wire)==0?Read(n).count:Read(n).fraction;break;
            default:a=frame.Get(n)?.number??0;break;
        }
        return numbers[wire]=Limit(a);
    }
    internal bool Test(Node dest,int i)
    {
        var n=Input(dest,i);
        if((tests??=new()).TryGetValue(n.id,out bool result))return result;
        switch(n.kind)
        {
            case K.And:result=Test(n,0) && Test(n,1);break;
            case K.Or:result=Test(n,0) || Test(n,1);break;
            case K.Not:result=!Test(n,0);break;
            case K.Match:
                var sample=Sample(n,1);
                byte id=n.links[0]==0?(byte)n.interval:Matter(n,0);
                result=n.value switch{1=>world!=null && world.SameClass(sample.id,id),2=>sample.state==n.interval,_=>id==sample.id};
                break;
            case K.TestPoint:result=world!=null && world.CheckPoint(this,Input(n,0),Vector(n,1));break;
            case K.Greater:result=Num(n,0)>Num(n,1);break;
            case K.Compare:
                float delta=Num(n,0)-Num(n,1),eps=Set(n,1)*.01f;
                result=n.value switch{1=>Mathf.Abs(delta)>eps,2=>delta>eps,3=>delta< -eps,4=>delta>=-eps,5=>delta<=eps,_=>Mathf.Abs(delta)<=eps};break;
            case K.Recall:result=frame.run!=null && frame.run.Memory(n).numbers.ContainsKey(n.value);break;
            case K.FromPrint:result=frame.run!=null && frame.run.Memory(n).shapes.ContainsKey(n.value);break;
            case K.Print:result=frame.Get(n)?.shape!=null;break;
            case K.BySample:result=frame.plan.installed.Contains(Sample(n,0).id);break;
            default:result=Read(n).found;break;
        }
        return tests[n.id]=result;
    }
    internal Vector3 Vector(Node dest,int i)
    {
        int wire=dest.links[i];
        bool dir=dest.Def.inputs[i]==GunGraph.Port.Direction;
        if(wire==0)return dir?frame.axis:frame.point;
        if((vectors??=new()).TryGetValue(wire,out var result))return result;
        return vectors[wire]=EvaluateVector(g.Find(wire),GunGraph.Socket(wire),dir);
    }
    Vector3 EvaluateVector(Node n,int port,bool dir)
    {
        switch(n.kind)
        {
            case K.Trigger:
                var start=frame.run?.muzzle??frame.origin;
                var target=frame.run?.aim??frame.aim;
                return port==1?start:port==2?(target-start).normalized:target;
            case K.FindTarget:return Read(n).found?Read(n).point:frame.aim;
            case K.Move:return Vector(n,0)+Vector(n,1)*Set(n,0);
            case K.Direction:
                var delta=Vector(n,1)-Vector(n,0);
                return delta.sqrMagnitude<1e-8f?frame.axis:delta.normalized;
            default:
                var data=frame.Get(n);
                if(!dir)return data?.point??frame.point;
                return port==3?data?.normal??frame.normal:data?.axis??frame.axis;
        }
    }
    internal GraphShape.Mask Mask(GraphShape shape)
    {
        if((masks??=new()).TryGetValue(shape,out var mask))return mask;
        return masks[shape]=new GraphShape.Mask(shape,Rotation);
    }
    internal GraphShape Shape(Node dest,int i)
    {
        var n=Input(dest,i);
        if(n==null)return null;
        // Повторное чтение входной фигуры в полёте или на касании должно
        // видеть тот же слепок, даже если исходная ячейка памяти перезаписана.
        if(frame.payload!=null && frame.payload.fire.links[1]==dest.links[i])return frame.payload.basis;
        if((world==null || !n.Step && !n.Watches) && frame.plan.constantShapes!=null &&
            frame.plan.constantShapes.TryGetValue(n.id,out var fixedShape))return fixedShape;
        if((shapes??=new()).TryGetValue(n.id,out var result))return result;
        if(n.kind==K.FromPrint)
        {
            if(frame.run==null || !frame.run.Memory(n).shapes.TryGetValue(n.value,out result))result=Shape(n,0);
        }
        else if(n.kind==K.Scan)result=Read(n).shape;
        else if(n.Step || n.Watches)result=frame.Get(n)?.shape;
        else
        {
            try{result=GraphShape.Build(n,this);}
            catch(InvalidOperationException ex) when(world!=null)
            {
                // Содержимое памяти и слепок мира могли измениться после применения схемы.
                frame.run.Report(ex.Message);
                result=null;
            }
        }
        return shapes[n.id]=result??new GraphShape{lanes=Array.Empty<BarrelProgram.Lane>()};
    }
}
