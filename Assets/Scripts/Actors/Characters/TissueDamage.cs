using System.Collections.Generic;
using UnityEngine;

internal sealed partial class TissueBody
{
    // Count each human organ on its own grid. Its reference volume is set
    // before applying scars. Grip and locomotion still use small local sites.
    sealed class Core
    {
        internal Grid grid;
        internal int bit,material;
        internal Vector3Int center;
        internal int cells,threshold;
        internal bool byVolume;
        internal int Remaining=>byVolume?(material==0?grid.count:grid.counts[material]):cells;
        internal bool Working=>Remaining>threshold;
        internal bool Includes(Vector3Int p,int m)=> !byVolume && (material==0 || material==m) &&
            (p-center).sqrMagnitude<=2;
    }
    readonly List<Core> cores=new();
    readonly Dictionary<int,float> residual=new();
    internal System.Action<TissueBody,ActorHit> onResolved;
    internal bool Pending {get;private set;}
    internal int Removed {get;private set;}

    // Время жизни — до конца текущего Finish. След дробины, выбившей
    // больше всего ячеек, задаёт начало, направление и выход брызг.
    internal struct Channel
    {
        internal Vector3 entry,exit,axis;
        internal int outer,cells;
        internal bool through,bone;
    }
    internal Channel channel;
    // Детали отдельных попаданий живут до onResolved. Для обычного
    // одиночного попадания достаточно сводного канала без массива.
    Channel[] traces;
    internal int ChannelCount {get;private set;}
    internal Channel ChannelAt(int i)=>ChannelCount==1 ? channel : traces[i];

    void RememberChannel(in Channel trace)
    {
        if(trace.cells==0)return;
        if(ChannelCount==1)
        {
            traces??=new Channel[6];
            traces[0]=channel;
        }
        if(ChannelCount==0)ChannelCount=1;
        else if(ChannelCount<traces.Length)traces[ChannelCount++]=trace;
        else
        {
            int least=0;
            for(int i=1;i<traces.Length;i++)if(traces[i].cells<traces[least].cells)least=i;
            if(trace.cells>traces[least].cells)traces[least]=trace;
        }
        if(trace.cells>channel.cells)channel=trace;
    }

    // Десятые доли вокселя анатомии. Для залпа копим целые числа
    // до Finish, не создавая частицу на каждую удалённую клетку.
    internal int BloodTenths {get;private set;}
    internal int BloodPart {get;private set;}
    Vector3Int bloodCell;

    internal static int BloodYield(int material,bool human)=>BodyMaterials.Default.Get(material,human).blood;

    internal float BloodVolume(float vs)
    {
        // Шаг сетки повреждений равен 1/16 единицы модели по каждой оси.
        // У животных возможен неодинаковый масштаб по трём осям.
        float side=actor.ModelUnit/(16*vs);
        return BloodTenths*.1f*side*side*side*Mathf.Abs(actor.transform.localToWorldMatrix.determinant);
    }

    // Культя движется вместе с ближайшим сохранившимся суставом.
    internal int Stump(int part)
    {
        while(parts.TryGetValue(part,out var g) && !g.Available && part!=root)
            part=g.parent;
        return part;
    }

    internal Vector3 BloodPoint(Vector3 fallback)
    {
        if(fallback!=default)return fallback;
        return actor.Surfaces.TryGetValue(BloodPart,out var mesh) && mesh
            ? mesh.transform.TransformPoint(((Vector3)bloodCell+Vector3.one*.5f)/16)
            : actor.transform.position;
    }
    internal int LostVolume {get;private set;}
    internal int VitalTypes {get;private set;}
    internal bool Flying=>Linked(11,true) && Linked(14,true);

    internal int ActiveCores(int bit)
    {
        int count=0;
        foreach(var core in cores)if(core.bit==bit && core.Working && Linked(core.grid.id))count++;
        return count;
    }

    const int Grip=8,Step=16,Pull=32;
    void CoreAt(Grid g,int bit,int material=0,Vector3? near=null)
    {
        if(material!=0 && g.counts[material]==0)return;
        if(human && bit<Grip)
        {
            int volume=material==0?g.count:g.counts[material];
            cores.Add(new Core{grid=g,bit=bit,material=material,byVolume=true,threshold=volume/2});
            return;
        }
        var box=new Bounds();bool found=false;
        foreach(var b in g.original)if(material==0 || b.materialId==material)
            {if(!found)box=b.Box;else box.Encapsulate(b.Box);found=true;}
        if(!found)return;
        var core=new Core{grid=g,bit=bit,material=material};
        var centre=near??(box.center*16);
        float best=float.PositiveInfinity;
        foreach(var b in g.original)if(material==0 || b.materialId==material)
            {
                var min=Vector3Int.RoundToInt(b.min*16);
                var p=Vector3Int.Max(min,Vector3Int.Min(min+Vector3Int.one*(16/b.divisions-1),
                    Vector3Int.FloorToInt(centre)));
                float d=((Vector3)p+Vector3.one*.5f-centre).sqrMagnitude;
                if(d<best){best=d;core.center=p;}
            }
        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
        {
            var p=core.center+new Vector3Int(x,y,z);
            int m=g.Get(p);
            if(m!=0 && core.Includes(p,m))core.cells++;
        }
        if(core.cells==0)return;
        // Animals have no organ palette. Use half of the head/body site.
        if(bit<Grip)core.threshold=core.cells/2;
        g.localSites=true;
        cores.Add(core);
    }

    void InitRoles()
    {
        foreach(var g in parts.Values)
        {
            Anchors(g);
            if(!human)
            {
                if(g.id==AnimalModel.Head)CoreAt(g,1);
                if(g.id==AnimalModel.Body)CoreAt(g,2);
            }
            else
            {
                CoreAt(g,1,57);CoreAt(g,2,60);CoreAt(g,4,58);CoreAt(g,4,59);
            }
            int support=g.counts[56]>0?56:g.counts[82]>0?82:g.counts[55]>0?55:0;
            if(human && g.id is 12 or 13)CoreAt(g,Grip,support);
            if(human && g.id is 10 or 11)CoreAt(g,Pull,support,g.pivot);
            if(human?g.id is 8 or 9:g.id is 7 or 10 or 13 or 16)CoreAt(g,Step,support);
            if(g.id>=32 && growth!=null && growth.nodes.TryGetValue(g.id,out var node))
            {
                if(node.hand)CoreAt(g,Grip,support);
                if(node.foot)CoreAt(g,Step,support);
                int bit=node.program switch {"Brain" or "ShiftBrain"=>1,"Heart"=>2,"Lung"=>4,_=>0};
                if(bit!=0 && !cores.Exists(c=>c.grid==g && c.bit==bit))CoreAt(g,bit);
            }
        }
    }

    internal bool Linked(int id,bool support=false)
    {
        for(int depth=0;depth<parts.Count && id>0;depth++)
        {
            if(!parts.TryGetValue(id,out var g) || !g.Available)return false;
            if(id==root)return true;
            if(support && (!g.load || g.hasBone && g.counts[56]+g.counts[64]+g.counts[65]+g.counts[82]==0 ||
                endsBone.TryGetValue(id,out var a) && !a.reached))return false;
            id=g.parent;
        }
        return false;
    }

    internal bool CanHold(int id)=>parts.TryGetValue(id,out var g) && (g.roles&Grip)!=0 && Linked(id,true);
    internal bool CanStep(int id)=>parts.TryGetValue(id,out var g) && (g.roles&Step)!=0 && Linked(id,true);
    internal bool Assembling;
    void Abilities()
    {
        int mask=0;
        foreach(var g in parts.Values)g.roles=0;
        foreach(var core in cores)if(core.Working && Linked(core.grid.id))
        {
            if(core.bit<Grip)mask|=core.bit;
            else core.grid.roles|=core.bit;
        }
        VitalTypes=mask;
        int need=human?7:3;
        Alive&=Assembling || (mask&need)==need;
        Feet=Hands=Pulls=Hand=0;CanAttack=false;
        if(!Alive)return;
        foreach(var g in parts.Values)
        {
            int id=g.id;
            if(!Linked(id,true))continue;
            GrowthBody.Node node=null;
            growth?.nodes.TryGetValue(id,out node);
            if(node!=null && (!node.present || !node.mature))continue;
            if((g.roles&Grip)!=0)
            {
                Hands++;
                if(Hand==0 || id==13 || Hand!=13 && id==12)Hand=id;
            }
            if((g.roles&Step)!=0)Feet++;
            if((g.roles&Pull)!=0 || id>=32 && (g.roles&Grip)!=0)Pulls++;
            if(node?.mouth==true || node?.kind is GrowthKind.Jaw or GrowthKind.Spike or GrowthKind.Pincer)CanAttack=true;
        }
        CanAttack|=human?Hands>0:Linked(AnimalModel.Head);
    }

    bool Remove(Grid g,Vector3Int p,bool save,bool record=true,bool cauterized=false)=>
        Remove(g,p,save,out _,record,cauterized)!=0;

    byte Remove(Grid g,Vector3Int p,bool save,out float cost,bool record=true,bool cauterized=false)
    {
        byte old=g.Erase(p);
        if(old==0){cost=0;return 0;}
        if(record)RecordCut(g,p,old);
        var cell=materials.Get(old,human);
        cost=cell.strength;
        g.removedMass+=cell.mass;
        if(save)scars.Remember(g.id,p,old);
        // Восстановление шрамов (save=false) и целые отделившиеся
        // фрагменты (record=false) не являются новым разрушением.
        if(save && record && !cauterized)
        {
            int amount=cell.blood;
            if(amount>0 && BloodTenths==0){BloodPart=g.id;bloodCell=p;}
            BloodTenths+=amount;
        }
        if(g.localSites)foreach(var core in cores)if(core.grid==g && core.Includes(p,old))core.cells--;
        if(record)Removed++;else LostVolume++;
        return old;
    }

    internal bool Cut(int part,Vector3Int p)
    {
        if(!parts.TryGetValue(part,out var g) || !g.Available || !Remove(g,p,true))return false;
        LastPart=part;Pending=true;
        return true;
    }

    float Cost(int m)=>materials.Get(m,human).strength;
    internal int Excavate(Grid grid,Vector3Int center,int radius)
    {
        int before=Removed;
        for(int y=-radius;y<=radius;y++)for(int z=-radius;z<=radius;z++)for(int x=-radius;x<=radius;x++)
            if(x*x+y*y+z*z<=radius*radius)Remove(grid,center+new Vector3Int(x,y,z),true);
        if(Removed!=before){LastPart=grid.id;Pending=true;}
        return Removed-before;
    }

    bool Find(Vector3 point,Vector3 axis,bool exact,out Grid part,out Vector3Int at)
    {
        part=null;at=default;float best=float.PositiveInfinity;
        foreach(var pair in actor.Surfaces)
        {
            if(!parts.TryGetValue(pair.Key,out var g) || !g.Available || !pair.Value || !pair.Value.gameObject.activeSelf)continue;
            var t=pair.Value.transform;
            var p=t.InverseTransformPoint(point);
            var cell=Vector3Int.FloorToInt(p*16);
            if(g.Get(cell)!=0){part=g;at=cell;return true;}
            var toward=exact?axis:t.TransformPoint(g.bounds.center)-point;
            if(toward==Vector3.zero)toward=t.forward;
            var d=t.InverseTransformVector(toward.normalized);
            if(g.Raycast(new Ray(p,d),best*d.magnitude,out float distance,out cell) && distance/d.magnitude<best)
            {part=g;at=cell;best=distance/d.magnitude;}
        }
        return part!=null;
    }

    internal bool Damage(ActorHit hit,float amount,in TissueShot shape=default,in BodyManager.Strike strike=default)
    {
        long begin=PerfStats.Now();
        bool changed=strike.boxes!=null ? Crush(strike,amount) :
            shape.Defined && hit.FromShot ? Carve(shape,amount/hit.amount) : DamageCells(hit,amount);
        PerfStats.crowd.cut+=PerfStats.Now()-begin;
        if(changed)PerfStats.crowd.damage++;
        return changed;
    }

    bool DamageCells(ActorHit hit,float amount)
    {
        if(!Alive || !actor || hit.type==DamageType.Suffocation)return false;
        var axis=hit.WoundAxis.normalized;
        var point=hit.point;
        if(point==default && !hit.FromShot && parts.TryGetValue(root,out var body) && actor.Surfaces.TryGetValue(root,out var chest))
            point=chest.transform.TransformPoint(body.bounds.center);
        if(!Find(point,axis,hit.FromShot,out var g,out var at))return false;
        int first=g.id;
        float energy=amount;
        // Fractions from continuous material exposure accumulate on that part.
        if(!hit.FromShot)
        {
            residual.TryGetValue(first,out var carry);
            energy+=carry;
            residual[first]=energy-Mathf.Floor(energy);
            if(energy<1)return false;
            energy=Mathf.Floor(energy);
        }
        int before=Removed;
        if(hit.type==DamageType.Blast || !hit.FromShot && hit.type==DamageType.Physical)
        {
            // Слабый тупой контакт передаёт импульс и сбивает замах.
            // Без разрушения нет раны, пересборки сетки и выброса крови.
            if(hit.contact==ActorHit.Contact.Blunt && energy<=16)
            {
                LastPart=first;
                return true;
            }
            BreakLayers(hit,energy,g,at);
        }
        else if(hit.FromShot)
        {
            var entry=actor.Surfaces[first].transform.TransformPoint(((Vector3)at+Vector3.one*.5f)/16);
            var trace=new Channel{entry=entry,axis=axis,outer=g.Get(at)};
            // Только для точечных попаданий без фигуры. Каждый шаг луча
            // удаляет одну ячейку, в том числе в перекрывающихся суставах.
            for(int step=0;energy>0 && step<128;step++)
            {
                int material=g.Get(at);
                if(material==0)break;
                energy-=Cost(material);
                var last=g;
                var cell=at;
                if(!Cut(g.id,at))break;
                if(energy<=0)break;
                if(!Find(point,axis,true,out g,out at))
                {
                    trace.exit=actor.Surfaces[last.id].transform.TransformPoint(((Vector3)cell+Vector3.one*.5f)/16);
                    trace.through=true;
                    break;
                }
            }
            trace.cells=Removed-before;
            RememberChannel(trace);
        }
        else Excavate(g,at,Mathf.Clamp(Mathf.FloorToInt(Mathf.Sqrt(energy)*1.4f),1,14));
        if(Removed==before)return false;
        LastPart=first;
        return true;
    }

    // A mobile branch receives the surviving cells only. Cells already chipped
    // off the branch are accounted for separately by the debris renderer.
    internal GrowthBody Survivors(GrowthBody source,int id)
    {
        var result=GrowthRun.Branch(source,id);
        result.blocks.Clear();
        foreach(int part in result.nodes.Keys)if(parts.TryGetValue(part,out var g))
            for(int k=0;k<g.pages.Length;k++)ResidentSurface.EmitPage(g,k,result.blocks);
        result.Measure();
        return result;
    }

    internal void Finish(ActorHit hit)
    {
        if(!Pending)return;
        Pending=false;Revision++;
        reacting|=scars.Coated;
        long start=PerfStats.Now();
        Resolve();
        long solved=PerfStats.Now();
        PerfStats.crowd.resolve+=solved-start;
        onResolved?.Invoke(this,hit);
        channel=default;
        ChannelCount=0;
        BloodTenths=0;
        BloodPart=0;
        PerfStats.crowd.wound+=PerfStats.Now()-solved;
        fragments.Clear();lostParts.Clear();
    }
}
