using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;

// Прогресс забега и состояние оружия. Полигон получает независимую копию программ.
internal sealed partial class NodeWeapon
{
    internal sealed class Barrel
    {
        internal GunGraph graph;
        internal readonly GunMemory memory=new();
        internal Dictionary<int,int> alternation=new();
        internal BarrelProgram program;
        internal GunGraph spentGraph;
        internal int capacity=7;
        internal float remaining,duration;
        internal bool Ready=>remaining<=0 && program!=null;
    }
    internal readonly List<Barrel> barrels=new();
    readonly Dictionary<K,int> owned=new();
    internal MaterialTree materials {get;private set;}
    internal Dictionary<K,byte> ids=>materials.ids;
    internal readonly List<K> stock=new();
    internal GunGraph.Definition Definition(K k)=>materials.entries.TryGetValue(k,out var entry)?entry.def:GunGraph.Schema(k);
    internal void RefreshMaterials(MaterialLibrary lib,MaterialRegistry reg)
    {
        materials=new MaterialTree(lib,reg);
        // Пересчитываем только будущие спуски. Идущая серия замкнула свою программу,
        // списанные стволы сохраняют время и схему на момент спуска.
        lastIssue=null;
        foreach(var b in barrels)
        {
            string error=BarrelProgram.Compile(b.graph,materials,out b.program);
            lastIssue??=error;
        }
    }
    readonly Queue<Barrel> spent=new();
    readonly HashSet<int> kills=new();
    readonly HashSet<long> pickups=new();
    internal int earned {get;private set;}
    internal int paid {get;private set;}
    internal int Points=>earned-paid;
    internal bool Reloading {get;private set;}
    int pendingFire;
    internal bool Busy=>pendingFire>0;
    internal void HoldFire()=>pendingFire++;
    internal void ReleaseFire()=>pendingFire--;
    internal float Remaining {get {float total=0;foreach(var b in spent)total+=b.remaining;return total;}}
    internal int Next=>barrels.FindIndex(b=>b.Ready);
    internal int Pending=>spent.Count;
    internal int Finds=>pickups.Count;
    internal float Progress=>Reloading?1-spent.Peek().remaining/spent.Peek().duration:1;
    internal readonly GunMemory bank=new();
    internal float memory=>bank.numbers.TryGetValue(0,out float value)?value:0;
    internal BarrelProgram.Lane[] print=>bank.shapes.TryGetValue(0,out var shape)?shape.lanes:null;
    internal int fired,volleys;
    internal string lastIssue;
    readonly List<(float when,Action fire)> scheduled=new();
    float clock;
    bool reloadAfter;
    internal Action<BarrelProgram> launch;
    internal Func<(Vector3 origin,Vector3 aim)> currentAim;
    internal Action<Vector3,Vector3,GunRound,int> discharged;
    internal void Schedule(float delay,Action action,bool lockTrigger=true)
    {
        if(lockTrigger)
        {
            HoldFire();
            var callback=action;
            action=()=>{ReleaseFire();callback();};
        }
        float at=clock+delay;
        int i=scheduled.Count;
        while(i>0 && scheduled[i-1].when>at)i--;
        scheduled.Insert(i,(at,action));
    }

    internal NodeWeapon(MaterialLibrary lib,MaterialRegistry reg)
    {
        RefreshMaterials(lib,reg);
        AddBarrel(true);
    }
    bool AddBarrel(bool shotgun)
    {
        var graph=GunGraph.Basic(shotgun:shotgun,material:materials.startMaterial);
        lastIssue=BarrelProgram.Compile(graph,materials,out var program);
        // Даже при пустой библиотеке оставляем первый ствол доступным для редактирования.
        if(lastIssue!=null && barrels.Count>0)return false;
        if(!Sandbox)foreach(var n in graph.nodes)
        {
            if(n.Def.weight==0)continue;
            if(!owned.ContainsKey(n.kind))stock.Add(n.kind);
            owned[n.kind]=Owned(n.kind)+1;
        }
        barrels.Add(new Barrel{graph=graph,program=program});
        return true;
    }
    NodeWeapon(){}
    internal NodeWeapon Preview(int at,GunGraph draft,bool replay=false)
    {
        var gun=new NodeWeapon{materials=materials,Sandbox=Sandbox};
        for(int i=0;i<barrels.Count;i++)
        {
            var b=barrels[i];
            gun.barrels.Add(new Barrel{capacity=b.capacity,graph=b.graph?.Copy(),program=b.program});
        }
        if(draft!=null)
        {
            if(Check(at,draft,out var p)!=null)return null;
            gun.barrels[at].graph=draft.Copy();
            gun.barrels[at].program=p;
        }
        // Для повторения на полигоне возвращаем порядок стволов и память на момент нажатия.
        if(replay)
        {
            gun.fired=fired;gun.volleys=volleys;
            bank.CopyTo(gun.bank);
            for(int i=0;i<barrels.Count;i++)
            {
                barrels[i].memory.CopyTo(gun.barrels[i].memory);
                gun.barrels[i].alternation=new(barrels[i].alternation);
            }
            foreach(var b in spent)
            {
                var target=gun.barrels[barrels.IndexOf(b)];
                target.duration=b.duration;target.remaining=b.remaining;target.spentGraph=b.spentGraph;
                gun.spent.Enqueue(target);
            }
        }
        return gun;
    }
    internal int Owned(K k)=>owned.TryGetValue(k,out int n)?n:0;
    internal int Available(K k,int except,IReadOnlyDictionary<int,GunGraph> drafts=null)
    {
        int n=Owned(k);
        for(int i=0;i<barrels.Count;i++)
        {
            if(i==except)continue;
            var g=drafts!=null && drafts.TryGetValue(i,out var edit)?edit:barrels[i].graph;
            if(g!=null)foreach(var node in g.nodes)if(node.kind==k)n--;
        }
        return n;
    }
    internal string Check(int at,GunGraph draft,out BarrelProgram p,IReadOnlyDictionary<int,GunGraph> drafts=null)
    {
        if(Sandbox)return BarrelProgram.Compile(draft,materials,out p);
        p=null;
        if(draft.Weight>barrels[at].capacity)return $"Вес {draft.Weight} превышает предел {barrels[at].capacity}";
        var counts=new Dictionary<K,int>();
        foreach(var n in draft.nodes)
        {
            if(n.Def.weight==0)continue;
            counts.TryGetValue(n.kind,out int used);
            if(used>=Available(n.kind,at,drafts))return Definition(n.kind).name+" · нет свободного экземпляра";
            counts[n.kind]=used+1;
        }
        return BarrelProgram.Compile(draft,materials,out p);
    }
    internal string Apply(int at,GunGraph draft)
    {
        string e=Check(at,draft,out var p);
        if(e!=null)return e;
        Install(at,draft,p);
        return null;
    }
    internal void Install(int at,GunGraph draft,BarrelProgram compiled)
    {
        var b=barrels[at];
        b.graph=draft.Copy();b.program=compiled;
        // Отложенные события старой схемы продолжают менять только свой словарь.
        b.alternation=new();
        lastIssue=null;
    }
    internal bool Kill(int id)
    {
        if(!kills.Add(id))return false;
        earned++;return true;
    }
    internal bool Collect(long id)
    {
        if(!pickups.Add(id))return false;
        earned++;return true;
    }
    internal string Requirement(K k)
    {
        if(k<K.Water)return null;
        if(!materials.entries.TryGetValue(k,out var e))return "Нет в библиотеке";
        if(Sandbox || materials.Unlocked(this,e))return null;
        return string.Join(" или ",e.paths.ConvertAll(p=>p.Title));
    }
    internal bool Buy(K k)
    {
        if(Points<1 || Requirement(k)!=null || k<K.Water && (!GunGraph.Catalog.TryGetValue(k,out var d) || d.weight==0))return false;
        stock.Remove(k);
        stock.Insert(0,k);
        owned[k]=Owned(k)+1;
        paid++;return true;
    }
    internal bool Expand(int index)
    {
        if(Points<1 || index<0 || index>=barrels.Count)return false;
        barrels[index].capacity++;paid++;return true;
    }
    internal bool Grow()
    {
        if(!Sandbox && Points<1)return false;
        if(!AddBarrel(false))return false;
        if(!Sandbox)paid++;
        return true;
    }
    internal bool Pull()
    {
        if(Busy || Next<0)return false;
        lastIssue=null;
        var b=barrels[Next];
        Reloading=false;
        var program=b.program;
        b.spentGraph=program.graph;
        b.duration=b.remaining=program.seconds;
        spent.Enqueue(b);
        var run=new GunRun{owner=this,barrel=b,seed=++fired,alternation=b.alternation};
        void Tick(int i){volleys++;launch?.Invoke(program.AtTrigger(run,i));}
        for(int i=2;i<=program.ticks;i++)
        {
            int number=i;
            Schedule((i-1)*program.interval,()=>Tick(number));
        }
        Tick(1);
        return true;
    }
    internal bool Reload()
    {
        if(spent.Count==0 || Reloading || reloadAfter)return false;
        if(Busy)reloadAfter=true;
        else Reloading=true;
        return true;
    }
    internal void Step(float dt,float rate=1)
    {
        if(dt<=0)return;
        if(scheduled.Count>0)
        {
            float end=clock+dt;
            while(scheduled.Count>0 && scheduled[0].when<=end+1e-6f)
            {
                var job=scheduled[0];scheduled.RemoveAt(0);
                clock=job.when;job.fire();
                if(!Busy && reloadAfter)
                {
                    dt=Mathf.Max(0,end-clock);
                    reloadAfter=false;Reloading=true;
                }
            }
            clock=scheduled.Count>0?end:0;
        }
        if(Busy)return;
        if(reloadAfter){reloadAfter=false;Reloading=true;}
        if(!Reloading)return;
        float budget=dt*Mathf.Max(0,rate);
        while(spent.Count>0)
        {
            var b=spent.Peek();
            if(b.remaining>budget+1e-6f){b.remaining-=budget;break;}
            budget=Mathf.Max(0,budget-b.remaining);
            b.remaining=0;spent.Dequeue();
            b.memory.alternation.Clear();
            foreach(var n in b.spentGraph.nodes)
                if(n.kind==K.Counter && n.values[5]==1 && n.interval!=2)
                    (n.interval==0?bank:b.memory).numbers.Remove(n.value);
            b.spentGraph=null;
        }
        Reloading=spent.Count>0;
    }
}
