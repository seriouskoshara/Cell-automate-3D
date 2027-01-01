using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Animal families often enter together. Keep separate slots for their
    // common mesh and individual mutations so neither evicts a resident.
    enum Lane { Resident, MutatedAnimal, Species, Shot }
    sealed class Incoming
    {
        internal Creature owner;
        internal ResidentLook look;
        internal ResidentMorph morph;
        internal int cycle;
        internal Task<ResidentModel.Draft> layout;
        internal Task<GrowthBody> restore;
        internal Task<TissueBody> tissue;
        internal Task<bool> part;
        internal BlockModel original,grown;
        internal GrowthBody anatomy;
        internal ResidentSurface surface;
        internal List<BlockModel.Block>[] groups;
        internal int next,building;
        internal readonly Dictionary<int,Mesh> meshes=new();
        internal bool done;
        internal Lane lane;
        internal bool shared=>lane==Lane.Species;
        internal Species species;

        internal bool Matches(Creature c)=>c==owner && cycle==c.cycle && species==c.kind && CanPrepare(c) &&
            (!c.Person || c.resident.look.Equals(look) && c.morph.Equals(morph));

        internal void Dispose()
        {
            foreach(var mesh in meshes.Values)ResidentModel.Free(mesh);
            if(species==Species.Human)ResidentModel.Release(original);
            ResidentModel.Release(grown);
        }
    }

    readonly List<Incoming> incoming=new(5);
    readonly HashSet<Species> preparedSpecies=new();
    Vector3 previousScan,scanDirection;
    readonly Stack<ResidentSurface> surfacePool=new();
    long checkedWindow=-1;

    // У обычной раны исходный скелет прежний. BindWounds применяет шрамы
    // к шаблону и обновляет поверхность до показа. Ампутация меняет скелет.
    static bool CanPrepare(Creature c)=>c.body==null && c.returnCycle==0 && c.Alive && (!c.Person || c.resident?.hasLook==true) &&
        !c.dressed && c.saved==null && c.anatomy==null && (!c.Wounded || c.Person || c.HasGrowth) &&
        c.scars?.Coated!=true && c.missing==0 && c.cuts.Count==0 &&
        c.life.substances.Empty && c.growing<=0 && (c.HasGrowth || c.side==0) && c.fallen==null;

    // Один дополнительный слот на время полёта. Никаких ссылок на
    // траекторию или гарантии попадания, только заготовка анатомии.
    float shotTime;
    internal void PrepareShot(Creature c)
    {
        if(!c.Person && !c.HasGrowth || !CanPrepare(c) || !human || !world.Windowed || !all.Contains(c))return;
        foreach(var job in incoming)
        {
            if(job.owner==c){if(job.lane==Lane.Shot)shotTime=6.1f;return;}
            if(job.lane==Lane.Shot && !job.done)return;
        }
        for(int i=incoming.Count-1;i>=0;i--)
            if(incoming[i].lane==Lane.Shot){incoming[i].Dispose();incoming.RemoveAt(i);}
        shotTime=6.1f;
        StartIncoming(c,Lane.Shot);
    }

    int EdgeDistance(Creature c)
    {
        int x=Mathf.FloorToInt(c.position.x/vs),z=Mathf.FloorToInt(c.position.z/vs);
        return Math.Max(Math.Max(world.MinX+10-x,x-world.MaxX+11),Math.Max(world.MinZ+10-z,z-world.MaxZ+11));
    }

    void ClearIncoming()
    {
        foreach(var job in incoming)job.Dispose();
        incoming.Clear();
        surfacePool.Clear();preparedSpecies.Clear();
    }

    void PrepareIncoming(bool scan)
    {
#if UNITY_EDITOR
        if(disableIncoming)return;
#endif
        bool routine=world.Windowed && world.sx>20 && world.sz>20 && fullRadius>=0 &&
            human && renderer!=null && !float.IsPositiveInfinity(refresh);
        if(!routine && incoming.Count==0)return;
        long start=PerfStats.Now();
        long window=((long)world.MinX<<32)|(uint)world.MinZ;
        if(checkedWindow!=window){scan=true;checkedWindow=window;}
        for(int i=incoming.Count-1;i>=0;i--)
        {
            var job=incoming[i];
            bool shot=job.lane==Lane.Shot;
            if(!routine && !shot)continue;
            if(shot ? shotTime<=0 || job.owner.body!=null || scan && !job.Matches(job.owner) :
                scan && (!job.Matches(job.owner) || EdgeDistance(job.owner)>112))
            {
                job.Dispose();incoming.RemoveAt(i);continue;
            }
            if(job.done || PerfStats.ToMs(PerfStats.Now()-start)>=2)continue;
            try
            {
                AdvanceIncoming(job);
                if(job.shared && job.done){job.Dispose();incoming.RemoveAt(i);scan=true;}
            }
            catch(Exception e)
            {
                // A failed speculative build must not prevent a normal wake.
                Debug.LogException(e);
                job.Dispose();incoming.RemoveAt(i);
            }
        }
        if(scan && routine)
        {
            var delta=Flat(hero.pos-previousScan);
            if(previousScan!=default && delta.sqrMagnitude>.04f)scanDirection=delta.normalized;
            previousScan=hero.pos;
            // Keep a finished look for a quick turn, unless a resident in the
            // direction of motion will enter the window appreciably earlier.
            SelectIncoming(Lane.Resident,2);
            SelectIncoming(Lane.MutatedAnimal,2);
            SelectIncoming(Lane.Species,1);
        }
        PerfStats.prepareTicks+=PerfStats.Now()-start;
    }

    // Estimate how far the player must travel before the window includes
    // both coordinates. A creature beyond a side edge can be in front of the
    // player and still never enter the window during a straight walk.
    int Priority(Creature c)
    {
        int x=Mathf.FloorToInt(c.position.x/vs),z=Mathf.FloorToInt(c.position.z/vs);
        int dx=x-Math.Clamp(x,world.MinX+10,world.MaxX-11);
        int dz=z-Math.Clamp(z,world.MinZ+10,world.MaxZ-11);
        if(dx==0 && dz==0)return -1000;
        if(scanDirection==default)return Math.Max(Math.Abs(dx),Math.Abs(dz));
        static float TravelTo(int delta,float speed)=>delta==0?0:
            delta*speed>0 && Mathf.Abs(speed)>.12f?delta/speed:256;
        return Mathf.CeilToInt(Mathf.Max(TravelTo(dx,scanDirection.x),TravelTo(dz,scanDirection.z)));
    }

    void SelectIncoming(Lane lane,int capacity)
    {
        int count=0,worst=-1,high=int.MinValue;
        for(int i=0;i<incoming.Count;i++)
        {
            var job=incoming[i];
            if(job.lane!=lane)continue;
            count++;
            int score=Priority(job.owner);
            if(score>high){high=score;worst=i;}
        }
        Creature best=null;
        // Warm one chunk while stationary. With a direction, look four
        // chunks ahead and keep the current job across small course changes.
        int low=scanDirection==default?17:65;
        if(count==capacity)low=Math.Min(low,high-8);
        foreach(var c in all)
        {
            if(c.body!=null || (c.Person?Lane.Resident:c.HasGrowth?Lane.MutatedAnimal:Lane.Species)!=lane)continue;
            int edge=EdgeDistance(c);
            if(edge<=0 || edge>=low || !CanPrepare(c))continue;
            bool shared=lane==Lane.Species;
            if(shared && (preparedSpecies.Contains(c.kind) ||
                shapes.TryGetValue(c.kind,out var shape) && sharedSurfaces.ContainsKey((shape,0))))continue;
            int score=Priority(c);
            if(score>=low)continue;
            bool pending=false;
            foreach(var job in incoming)
                if(job.owner==c || shared && job.shared && job.species==c.kind){pending=true;break;}
            if(pending)continue;
            best=c;low=score;
        }
        if(best==null)return;
        if(count==capacity){incoming[worst].Dispose();incoming.RemoveAt(worst);}
        StartIncoming(best,lane);
    }

    void StartIncoming(Creature c,Lane lane)
    {
        var job=new Incoming{owner=c,species=c.kind,lane=lane,morph=c.morph,cycle=c.cycle};
        if(!c.Person)
        {
            job.original=Shape(c.kind);
            incoming.Add(job);
            if(c.HasGrowth)StartRestore(job);
            return;
        }
        job.look=c.resident.look;
        var kit=ResidentKit.For(job.look);
        job.layout=growthWorkers.StartNew(()=>ResidentModel.PrepareDetached(kit,job.look,job.morph));
        incoming.Add(job);
    }

    void StartRestore(Incoming job)
    {
        // A pulse or wake may change the live collections before this task ends.
        var c=job.owner;
        var copy=new Creature{checkpoint=c.checkpoint,checkpointAt=c.checkpointAt};
        copy.history.AddRange(c.history);
        foreach(var pair in c.contents)copy.contents.Add(pair.Key,pair.Value);
        foreach(var pair in c.condition)copy.condition.Add(pair.Key,pair.Value);
        var basis=c.checkpoint==null?GrowthBody.Detached(job.original,c.Person):null;
        job.restore=growthWorkers.StartNew(()=>Restore(copy,basis?.Invoke()));
    }

    void AdvanceIncoming(Incoming job)
    {
        if(job.layout!=null)
        {
            if(!job.layout.IsCompleted)return;
            var draft=job.layout.GetAwaiter().GetResult();
            job.layout=null;
            job.original=ResidentModel.Materialize(draft,Shape(Species.Human));
            tissues.Apply(job.original.library,true);
            if(job.owner.HasGrowth){StartRestore(job);return;}
        }
        if(job.restore!=null)
        {
            if(!job.restore.IsCompleted)return;
            job.anatomy=job.restore.GetAwaiter().GetResult();job.restore=null;
            job.grown=job.anatomy.Materialize(job.original,live:true);
        }
        var model=job.grown?job.grown:job.original;
        if(job.groups==null)
        {
            var groups=ResidentSurface.Group(model);
            if(groups==null){job.done=true;return;}
            if(job.lane!=Lane.Shot)
            {
                job.surface=surfacePool.Count>0?surfacePool.Pop():new ResidentSurface();
                job.surface.SetPalette(model);
            }
            var snapshot=job.groups=new List<BlockModel.Block>[groups.Length];
            foreach(var p in model.parts)
            {
                if((uint)p.id>=groups.Length){job.done=true;return;}
                snapshot[p.id]=new List<BlockModel.Block>(groups[p.id]);
            }
            if(groups[0].Count==0)snapshot[0]=new List<BlockModel.Block>();
            if(config?.voxelDamage==true && !job.owner.legacyDamage && model.residentGrid &&
                model.GetPart(job.owner.Person?14:AnimalModel.Body)!=null)
            {
                var skeleton=model.parts.ConvertAll(p=>p.Copy());
                // Only extra limbs and organs have nonstandard tissue roles.
                // A partial wake can hand the real anatomy to combat before
                // the worker finishes, so keep its role data independent.
                GrowthBody anatomy=null;
                if(job.anatomy!=null)
                {
                    anatomy=new GrowthBody();
                    foreach(var pair in job.anatomy.nodes)
                        if(pair.Key>=32)anatomy.nodes.Add(pair.Key,pair.Value.Copy());
                }
                bool humanModel=job.owner.Person;
                job.tissue=growthWorkers.StartNew(()=>TissueBody.PrepareTemplate(skeleton,snapshot,humanModel,anatomy));
            }
        }
        if(job.tissue?.IsCompleted==true)
        {
            TissueBody.RegisterTemplate(model,job.tissue.GetAwaiter().GetResult());
            job.tissue=null;
        }
        if(job.lane==Lane.Shot)
        {
            job.done=job.tissue==null;
            return;
        }
        if(job.part!=null)
        {
            if(!job.part.IsCompleted)return;
            if(job.part.GetAwaiter().GetResult())
            {
                var mesh=job.surface.Upload(model.name,job.building);
                mesh.hideFlags=HideFlags.HideAndDontSave;
                if(!job.shared)job.meshes.Add(job.building,mesh);
                else if(!sharedSurfaces.TryAdd((model,job.building),mesh))ResidentModel.Free(mesh);
            }
            job.part=null;
        }
        while(job.next<model.parts.Count)
        {
            int id=model.parts[job.next++].id;
            var blocks=job.groups[id];
            if(blocks.Count==0)continue;
            job.building=id;
            var input=new ResidentSurface.PartInput(model,id,game:true);
            var builder=job.surface;
            job.part=growthWorkers.StartNew(()=>builder.Prepare(input,blocks,out _));
            return;
        }
        if(job.tissue!=null)return;
        job.done=true;
        // Rebuild uses the fixed base as the marker for a fully grouped
        // model. Empty parts are also valid results and need no second scan.
        for(int i=0;i<job.groups.Length;i++)
        {
            if(job.groups[i]?.Count!=0)continue;
            if(job.shared)sharedSurfaces.TryAdd((model,i),null);
            else job.meshes.TryAdd(i,null);
        }
        if(job.shared)preparedSpecies.Add(job.species);
        surfacePool.Push(job.surface);job.surface=null;
        job.groups=null;
    }

    Dictionary<int,Mesh> TakeIncoming(Creature c,out BlockModel grown)
    {
        grown=null;
        int i=incoming.Count-1;
        while(i>=0 && incoming[i].owner!=c)i--;
        if(i<0)
        {
#if UNITY_EDITOR
            if(c.Person || c.HasGrowth)loadTrace?.AppendLine($"MISS #{c.id} eligible={CanPrepare(c)} edge={EdgeDistance(c)}");
#endif
            return null;
        }
        var job=incoming[i];incoming.RemoveAt(i);
        if(job.shared || !job.Matches(c) || !job.original || c.HasGrowth && !job.grown)
        {
            job.Dispose();
            return null;
        }
        if(c.Person)
        {
            c.dressed=job.original;
            c.dressed.name=c.name+" · "+job.look.build;
            c.resizing=false;
            if(c.shape!=null)c.shape.Built(c.shape.Revision);
            dressedPeople.Add(c);
        }
        if(job.anatomy!=null)
        {
            c.Attach(job.anatomy,vs);
            grown=job.grown;
        }
        PerfStats.preparedActors++;
        foreach(var mesh in job.meshes.Values)if(mesh)PerfStats.preparedParts++;
        return job.meshes;
    }
}
