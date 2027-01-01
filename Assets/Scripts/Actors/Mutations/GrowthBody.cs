using System;
using System.Collections.Generic;
using UnityEngine;
using Block=BlockModel.Block;
using Part=BlockModel.Part;

// A snapshot owns only value data. The renderer and the original resident never
// share mutable parts, material lists or attachment positions with a worker.
internal sealed class GrowthBody
{
    internal sealed class Node
    {
        internal int id,parent,side,coating;
        internal string title,program;
        internal Vector3 pivot,low,high,axis,centroid;
        internal Bounds bounds;
        internal long volume,mass;
        internal double boneStrength;
        internal float control=1,injury,force=1,armor,capacity,fill;
        internal bool present=true,mature=true,foot,hand,eye,mouth,borrowed;
        internal GrowthKind kind;
        internal bool Works=>present && mature && volume>0 && injury<1;
        internal Node Copy()=>(Node)MemberwiseClone();
    }

    internal readonly SortedDictionary<int,Node> nodes=new();
    internal List<Block> blocks;
    bool sharedBlocks;
    // Detached tissue is immutable. A future signal can restore a local branch.
    internal readonly Dictionary<int,List<Block>> lost=new();
    internal GrowthBody detached;
    internal bool human;
    internal int next=32, added, removed, tick;
    internal readonly List<Vector3> roots=new();
    internal readonly List<Block> displaced=new(),erased=new();
    internal string conflict;
    internal string status="";
    internal Vector3 grip;
    internal Vector3 tissueScale;
    internal float scale;
    internal float SizeFactor=>scale/(human?ResidentLook.WorldScale:1);
    internal long baseVolume,baseMass;
    internal BodyMaterials materials=BodyMaterials.Default;
    internal int fingers=5;
    internal readonly List<string> log=new();
    internal GrowthBody(BlockModel source, bool human=true)
    {
        Capture(source,human);
        InitNodes(source.parts,null);
    }

    void Capture(BlockModel source,bool person)
    {
        human=person;
        materials=source.library?.bodyPalette??BodyMaterials.Default;
        tissueScale=source.tissueScale;
        scale=human?ResidentLook.WorldScale:1;
        blocks=new List<Block>(source.blocks);
        var point=source.rig?.MainPoint(source);
        if(point!=null)grip=point.position;
    }

    // Snapshot the Unity model now. Split organs and measure the private
    // block list later, without reading the live rig or touching Unity objects.
    internal static Func<GrowthBody> Detached(BlockModel source,bool human)
    {
        var body=new GrowthBody();
        body.Capture(source,human);
        var skeleton=new List<Part>(source.parts);
        return ()=>{body.InitNodes(skeleton,null);return body;};
    }

    // Same skeleton as ResidentModel.Materialize, without cloning a Unity
    // asset for a sleeping resident whose body only exists in a growth job.
    internal GrowthBody(ResidentModel.Draft draft,List<Part> skeleton,BodyMaterials materials=null)
    {
        this.materials=materials??BodyMaterials.Default;
        human=true;scale=ResidentLook.WorldScale;
        tissueScale=draft.scale;
        blocks=draft.blocks;
        grip=draft.joints[15];
        InitNodes(skeleton,draft.joints);
    }

    void InitNodes(List<Part> skeleton,Vector3[] joints)
    {
        foreach(var p in skeleton)
        {
            var pivot=joints!=null && p.id is >=1 and <=14?joints[p.id]:p.pivot;
            next=Math.Max(next,p.id+1);
            nodes.Add(p.id,new Node{id=p.id,title=p.name,parent=p.parentId,pivot=pivot,
                low=p.lower,high=p.upper,side=Math.Sign(pivot.x),
                foot=human?p.id is 8 or 9:p.name!=null && (p.name.Contains("стоп")||p.name.Contains("лап")||p.name.Contains("копыт")),
                hand=human && p.id is 12 or 13});
        }
        SeparateOrgans();
        Measure();
        foreach(var n in nodes.Values){baseVolume+=n.volume;baseMass+=n.mass;}
    }
    internal GrowthBody(){}

    // The motor reads the measured skeleton, not the voxel list. Some wounds
    // and practice sessions edit nodes directly, without running Measure().
    internal ulong MotorStamp()
    {
        ulong hash=14695981039346656037UL;
        void Add(long value){unchecked{hash=(hash^(ulong)value)*1099511628211UL;}}
        void Point(Vector3 v){Add(v.x.GetHashCode());Add(v.y.GetHashCode());Add(v.z.GetHashCode());}
        Add(human?1:0);Add(next);Add(scale.GetHashCode());
        foreach(var n in nodes.Values)
        {
            Add(n.id);Add(n.parent);Add((int)n.kind);Add(n.side);
            Add((n.present?1:0)|(n.mature?2:0)|(n.hand?4:0)|(n.foot?8:0)|
                (n.borrowed?16:0)|(n.mouth?32:0));
            Add(n.program?.GetHashCode()??0);
            Add(n.control.GetHashCode());Add(n.injury.GetHashCode());Add(n.force.GetHashCode());
            Add(n.volume);Add(n.mass);Add(n.boneStrength.GetHashCode());Point(n.centroid);Point(n.pivot);
            Point(n.bounds.center);Point(n.bounds.extents);
            Point(n.low);Point(n.high);Point(n.axis);
        }
        return hash;
    }

    // The original face is a single node. Its palette identifies eye tissue.
    // Grown eyes also own their eyelids and stalk, unlike a head with sight.
    internal bool EyeCell(int part,int material)
    {
        if(!nodes.TryGetValue(part,out var n))return false;
        if(n.kind==GrowthKind.Eye)return n.eye;
        if(part!=(human?5:AnimalModel.Head) && n.kind is not (GrowthKind.Head or GrowthKind.Fork))return false;
        return material is 88 or Pupil or Iris || (human?material is >=9 and <=11:material is 7 or 14);
    }

    void SeparateOrgans()
    {
        string[] labels={"Мозг","Левое лёгкое","Правое лёгкое","Сердце","Печень","Желудок","Кишечник"};
        for(int i=0;i<blocks.Count;i++)
        {
            var b=blocks[i];
            if(!ResidentModel.Organ(b.materialId))continue;
            int id=b.materialId-40;
            if(!nodes.ContainsKey(id))nodes.Add(id,new Node{id=id,title=labels[id-17],kind=GrowthKind.Organ,
                parent=b.partId,pivot=b.Box.center,side=id==18?-1:id==19?1:0,capacity=1,fill=1,
                program=id switch{17=>"Brain",18 or 19=>"Lung",20=>"Heart",21=>"Liver",22=>"Stomach",_=>"Gut"}});
            b.partId=id;blocks[i]=b;
        }
    }

    internal float Function(string program)
    {
        float total=0;
        foreach(var n in nodes.Values)
            if(n.program==program && Usable(n.id))total+=(1-n.injury)*(n.id<32 && n.kind==GrowthKind.Organ?Mathf.Max(1,n.capacity):1);
        return total;
    }

    internal float Breath=>!human && !nodes.ContainsKey(18)?1:Mathf.Clamp(.5f*(Function("Lung")+Function("Outside")+Function("Breathe"))+
        .25f*Function("Air"),0,2.5f);

    internal float Vision
    {
        get
        {
            float sight=0;
            foreach(var n in nodes.Values)
                if(n.eye && Usable(n.id))sight+=n.control*(1-n.injury)*(n.program=="Night"?.25f:.06f);
            return 1+Math.Min(.65f,sight);
        }
    }
    internal GrowthBody Copy()=>Copy(false);

    // Bake and Extend replace the entire list. During a run we can read
    // the old list until the first in-place edit. Never publish a borrowed list.
    internal GrowthBody ForkForRun()=>Copy(true);
    GrowthBody Copy(bool borrow)
    {
        var b=new GrowthBody{human=human,scale=scale,next=next,baseVolume=baseVolume,baseMass=baseMass,materials=materials,
            blocks=borrow?blocks:new List<Block>(blocks),sharedBlocks=borrow,
            grip=grip,fingers=fingers,tissueScale=tissueScale};
        foreach(var p in nodes)b.nodes.Add(p.Key,p.Value.Copy());
        foreach(var entry in lost)b.lost.Add(entry.Key,entry.Value);
        return b;
    }

    internal void Measure()
    {
        var index=new Node[next];
        foreach(var n in nodes.Values){n.volume=n.mass=0;n.boneStrength=0;n.centroid=default;index[n.id]=n;}
        foreach(var block in blocks)
        {
            if((uint)block.partId>=index.Length || index[block.partId]==null)continue;
            var n=index[block.partId];
            if(n.volume==0)n.bounds=block.Box;
            else n.bounds.Encapsulate(block.Box);
            long d=16/block.divisions;
            long volume=d*d*d;
            var material=materials.Get(block.materialId,human);
            long mass=volume*material.mass;
            if(IsBone(block.materialId))n.boneStrength+=volume*material.strength;
            n.volume+=volume;
            n.mass+=mass;
            n.centroid+=block.Centroid*mass;
        }
        foreach(var n in nodes.Values)if(n.mass>0)n.centroid/=n.mass;
    }

    internal float MassRatio
    {
        get
        {
            long sum=0;
            foreach(var n in nodes.Values)if(n.present)sum+=n.mass;
            return sum/(float)Math.Max(1,baseMass);
        }
    }

    internal bool Linked(int id,int root)
    {
        while(id>0 && nodes.TryGetValue(id,out var p))
        {
            if(p.id==root)return true;
            id=p.parent;
        }
        return false;
    }

    internal bool Usable(int id)
    {
        while(id>0)
        {
            if(!nodes.TryGetValue(id,out var n) || !n.Works)return false;
            id=n.parent;
        }
        return true;
    }

    internal void ReplaceBlocks(List<Block> replacement)
    {
        blocks=replacement;
        sharedBlocks=false;
    }

    internal List<Block> EditBlocks(int reserve=0)
    {
        if(sharedBlocks)
        {
            var destination=new List<Block>(blocks.Count+reserve);
            destination.AddRange(blocks);
            ReplaceBlocks(destination);
        }
        return blocks;
    }

    internal void Sever(int id,bool measured=false)
    {
        if(id<=0 || !nodes.ContainsKey(id))return;
        var input=blocks;
        // Первый разрез живой модели: её контактный индекс ещё использует
        // исходный список. Сразу пишем уцелевшие блоки в новый, без копии
        // всего тела с последующим сдвигом. Собственный список сжимаем на месте.
        bool copy=sharedBlocks;
        if(copy)ReplaceBlocks(new List<Block>(input.Count));
        var pieces=new List<Block>[next];
        foreach(var p in nodes.Values)if(p.present && Linked(p.id,id))
        {
            lost[p.id]=pieces[p.id]=new List<Block>();
            p.present=false;
        }
        // Partition once, keeping the original order in every branch. A live
        // anatomy loses whole nodes, so all surviving bounds and centroids
        // stay valid. A mutation under construction may have other edits.
        var absent=new bool[next];
        foreach(var part in nodes.Values)if(!part.present)absent[part.id]=true;
        int keep=0;
        for(int i=0;i<input.Count;i++)
        {
            var b=input[i];
            if((uint)b.partId<absent.Length && absent[b.partId])
            {
                pieces[b.partId]?.Add(b);
                continue;
            }
            if(copy)blocks.Add(b);
            else if(keep!=i)blocks[keep]=b;
            keep++;
        }
        removed+=input.Count-keep;
        if(!copy)blocks.RemoveRange(keep,blocks.Count-keep);
        status="Отделение · "+nodes[id].title;
        if(!measured)Measure();
        else foreach(var p in nodes.Values)if(!p.present){p.volume=p.mass=0;p.boneStrength=0;p.centroid=default;}
    }

    // Only the owner of the returned clone is allowed to release its palette.
    internal BlockModel Materialize(BlockModel source,bool live=false)
    {
        var m=live?source.CloneRig():UnityEngine.Object.Instantiate(source);
        m.library=UnityEngine.Object.Instantiate(source.library);
        m.tissueScale=tissueScale;
        if(live){m.blocks=blocks;sharedBlocks=true;}
        else
        {
            m.blocks.Clear();
            m.blocks.AddRange(blocks);
        }
        FitParts(m);
        if(m.rig?.MainPoint(m) is BlockModel.Attachment point)
        {
            point.position=grip;
            if(!Usable(point.partId))point.mounted=null;
        }
        AddTissues(m.library,human,materials);
        return m;
    }

    internal void FitParts(BlockModel m)
    {
        foreach(var n in nodes.Values)
        {
            var p=m.GetPart(n.id);
            if(p==null)
            {
                p=new Part{id=n.id,name=n.title};
                m.parts.Add(p);
            }
            p.pivot=n.pivot;p.parentId=n.parent;p.lower=n.low;p.upper=n.high;
            if(n.id>=32)p.flexibleJoint=n.parent>=32 &&
                (human && n.kind is GrowthKind.Shin or GrowthKind.Forearm or GrowthKind.Hand or GrowthKind.Foot ||
                 n.kind==GrowthKind.Tentacle && n.program is "LashArms" or "MawTail");
        }
    }

    internal static void AddTissues(MaterialLibrary library,bool human,BodyMaterials materials=null)
    {
        while(library.materials.Count<80)
            library.materials.Add(new MatDef{id=library.materials.Count,color=Color.gray,kind=MatKind.Solid});
        foreach(var tissue in BodyMaterials.All)
        {
            int id=tissue.first;
            if(id<80)continue;
            if(library.materials.Exists(t=>t!=null && t.id==id))continue;
            Color color=tissue.initial.color;
            if(id==Skin)
            {
                var tone=library.materials.Find(t=>t!=null && t.id==1);
                if(tone!=null)color=Color.Lerp(tone.color,color,human?.24f:.12f);
            }
            library.materials.Add(new MatDef{id=id,name=tissue.name,color=color,kind=MatKind.Solid});
        }
        (materials??BodyMaterials.Default).Apply(library,human);
    }
    internal const int Muscle=80,Skin=81,Bone=82,Fat=84,Clot=89,Marrow=92,Enamel=93,Tendon=94,Blood=95,
        Raw=96,Horn=97,Chitin=98,Gum=99,Pupil=100,Iris=101,Down=102,Fur=103,Undercoat=104,GuardHair=105;

    // Recipes describe a shape. Resolve its tissue in the recipient's palette
    // before measuring mass, saving a branch or building a hit model. IDs 1–16
    // in native profiles already carry the individual's markings and eye colours.
    internal int HostTissue(int material,bool foreign=true)=>material switch
    {
        Skin when foreign || !human=>1,
        Down=>1,
        Fur=>human?14:1,
        Undercoat=>human?12:2,
        GuardHair=>human?16:3,
        Horn or Chitin or 90=>Bone,
        86=>Raw,
        87 or 91=>Tendon,
        88=>human?11:14,
        Pupil=>human?9:7,
        Iris=>human?10:7,
        _=>material
    };
    internal static bool IsBone(int m)=>ResidentModel.Bone(m) || m is Bone or Marrow or Enamel;
}
