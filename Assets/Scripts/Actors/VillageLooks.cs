using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    readonly HashSet<Creature> dressedPeople=new();
    readonly Dictionary<(BlockModel,int),Mesh> sharedSurfaces=new();

    internal sealed partial class Creature
    {
        internal LinkedListNode<Creature> saved;
        internal Dictionary<int,Mesh> surfaces;
        internal long surfaceBytes;
        internal GrowthBody cachedGrowth;
        internal TissueBody cachedTemplate;
        internal List<BlockModel.Block> cachedBlocks;
        internal int cachedCycle;
        internal double expires;
        internal float seated;
        internal bool AtTable=>meeting!=null && !meeting.pier && seat>=0 && seat<4 &&
            !visible && memory<=0 && growing<=0 && (position-spawn).sqrMagnitude<.09f;
    }

    void Pose(Creature c,float dt,bool wake=false)
    {
        var actor=c.body.Actor;
        if(!actor || c.resident==null || !actor.UsesRig) return;
        bool near=c.AtTable && !c.body.Striking;
        bool sit=false;
        if(near)
        {
            var site=c.meeting;
            int side=(c.seat&1)==0?-1:1;
            var plank=site.seats[c.seat]+site.along*(side*(VillagePlan.StreetPlace.BodyRadius+1))+
                Vector3Int.up*(VillagePlan.StreetPlace.BenchHeight-1);
            sit=world.In(plank.x,plank.y,plank.z) && registry.woody[world.g[world.Idx(plank.x,plank.y,plank.z)]];
            c.facing=(Vector3)site.along*(-side);
            c.body.Face(c.facing,dt,540);
        }
        float target=sit?1:0;
        c.seated=wake?target:Mathf.MoveTowards(c.seated,target,dt*(sit?3:6));
        float lean=(c.resident.age>=60?8:0)+(c.root%3==2?4:0);
        actor.ResidentPose(lean,c.seated,VillagePlan.StreetPlace.BenchHeight*vs,2.65f*vs);
    }

    internal BlockModel FacingModel(Creature c)=>FacingModel(c,false);

    BlockModel FacingModel(Creature c,bool updateGrip)
    {
        if(!c.Person || c.resident==null)return Shape(c.kind);
        if(!updateGrip && c.dressed && c.dressedTool==c.Weapon && !c.refreshGrip)return c.dressed;
        var original=Shape(c.kind);
        if(!c.dressed)
        {
            var look=c.resident.look;
            // Standalone actors can receive tools before a census exists.
            if(!c.resident.hasLook)look.build=(ResidentLook.Build)(c.root%3+(c.resident.woman?3:0));
            c.dressed=ResidentModel.Create(look,c.morph,original);
            tissues.Apply(c.dressed.library,true);
            ResidentLimbs.Apply(c.dressed,c.missing);
            c.dressed.name=c.name+" · "+look.build;
            c.resizing=false;
            if(c.shape!=null)c.shape.Built(c.shape.Revision);
            dressedPeople.Add(c);
        }
        // Swapping a tool must not apply a queued resize under a low ceiling.
        if(c.dressed.rig.MainPoint(c.dressed) is BlockModel.Attachment grip)
        {
            var source=original ? original.rig?.MainPoint(original) : null;
            if(c.gripHand is 12 or 13 && grip.partId is 12 or 13 && c.gripHand!=grip.partId)
            {
                grip.partId=c.gripHand;
                grip.position=Vector3.Scale(grip.position,new Vector3(-1,1,1));
            }
            grip.mounted=!c.CanGrip ? null : c.tool!=null ? ToolModel(c.tool.kind,c.ToolGrafted) : source?.mounted;
            grip.socketName=c.tool!=null ? "Хват" : source?.socketName;
            grip.socketKey=c.tool!=null ? "handle" : source?.socketKey;
        }
        c.dressedTool=c.Weapon;
        return c.dressed;
    }

    // При быстром развороте на границе окна оставляем ненадолго только
    // готовую внешность. Контакты, оружие и поза создаются заново.
    const long LookBudget=96L*1024*1024;
    readonly LinkedList<Creature> recentLooks=new();
    long lookBytes;
    readonly List<(int part,long bytes)> surfaceCosts=new();

    bool CanKeepLook(Creature c) => world.Windowed && fullRadius>=0 && clock!=null &&
        c.Alive && !c.Wounded && c.scars?.Coated!=true && c.missing==0 && !c.resizing && c.growing<=0 && c.life.substances.Empty &&
        (c.HasGrowth ? c.cuts.Count==0 && (c.saved==null || c.cachedCycle==c.cycle) :
            c.Person && c.side==0 && c.dressed && c.dressed.residentGrid);

    void SaveLook(Creature c)
    {
        c.surfaces=c.body.Actor.TakeSurfaces();
        // Оценка с учётом копий на CPU и GPU, индексов и блоков модели.
        c.cachedCycle=c.cycle;
        c.cachedGrowth=c.anatomy;
        c.surfaceBytes=4096L+(c.dressed?64L*c.dressed.blocks.Capacity:0);
        if(c.cachedGrowth!=null)
        {
            c.surfaceBytes+=96L*c.cachedGrowth.blocks.Capacity+512L*c.cachedGrowth.nodes.Count;
            var model=c.body.Actor.model;
            if(ReferenceEquals(model.blocks,c.cachedGrowth.blocks))
            {
                var basis=TissueBody.TemplateFor(model);
                if(basis!=null && c.surfaceBytes+basis.TemplateBytes()<=LookBudget)
                {
                    c.cachedTemplate=basis;
                    c.cachedBlocks=model.blocks;
                    c.surfaceBytes+=basis.TemplateBytes();
                }
            }
            foreach(var lost in c.cachedGrowth.lost.Values)c.surfaceBytes+=64L*lost.Capacity;
        }
        surfaceCosts.Clear();
        long total=c.surfaceBytes;
        foreach(var pair in c.surfaces)
        {
            var mesh=pair.Value;
            long stride=0;
            for(int stream=0;stream<mesh.vertexBufferCount;stream++)stride+=mesh.GetVertexBufferStride(stream);
            long bytes=1024L+2L*stride*mesh.vertexCount+8L*mesh.GetIndexCount(0)+ResidentSurface.SourceBytes(mesh);
            surfaceCosts.Add((pair.Key,bytes));
            total+=bytes;
        }
        if(total<=LookBudget)c.surfaceBytes=total;
        else
        {
            // A large skinned mutant could evict every other entry and then
            // itself. Retain the most expensive parts that still fit. Rebuild
            // fills in missing meshes on wake, using the same anatomy.
            surfaceCosts.Sort((a,b)=>b.bytes.CompareTo(a.bytes));
            foreach(var item in surfaceCosts)
            {
                if(c.surfaceBytes+item.bytes<=LookBudget){c.surfaceBytes+=item.bytes;continue;}
                ResidentModel.Free(c.surfaces[item.part]);
                c.surfaces.Remove(item.part);
            }
            if(c.surfaceBytes>LookBudget)
            {
                c.cachedGrowth=null;c.cachedTemplate=null;c.cachedBlocks=null;c.surfaces=null;
                ReleaseLook(c);
                return;
            }
        }
        lookBytes+=c.surfaceBytes;
        c.expires=clock.elapsed+12;
        c.saved=recentLooks.AddLast(c);
        TrimLooks();
    }

    void TrimLooks()
    {
        while(recentLooks.First!=null && (lookBytes>LookBudget || recentLooks.First.Value.expires<=clock.elapsed))
            ReleaseLook(recentLooks.First.Value);
    }

    Dictionary<int,Mesh> RestoreLook(Creature c)
    {
        if(c.saved==null) return null;
        recentLooks.Remove(c.saved);
        c.saved=null;
        c.cachedGrowth=null;
        c.cachedTemplate=null;
        c.cachedBlocks=null;
        lookBytes-=c.surfaceBytes;
        var surfaces=c.surfaces;
        c.surfaces=null;
        return surfaces;
    }

    void ReleaseLook(Creature c)
    {
        if(c.saved!=null)
            foreach(var mesh in RestoreLook(c).Values)
                ResidentModel.Free(mesh);
        if(!dressedPeople.Remove(c))return;
        ResidentModel.Release(c.dressed);
        c.dressed=null;
    }

    void ReleaseLooks()
    {
        while(recentLooks.First!=null) ReleaseLook(recentLooks.First.Value);
        foreach(var c in dressedPeople)
        {
            ResidentModel.Release(c.dressed);
            c.dressed=null;
        }
        dressedPeople.Clear();
        foreach(var mesh in sharedSurfaces.Values) ResidentModel.Free(mesh);
        sharedSurfaces.Clear();
    }
}
