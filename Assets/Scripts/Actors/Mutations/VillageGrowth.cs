using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using K=GrowthKind;

internal sealed partial class GrowthMotor
{
    // Ends and training point to the owning body's nodes. Even a physically
    // identical clone must not share those references or the live pose.
    GrowthBody assessedBody;
    ulong motorStamp;

    internal void Capture(GrowthBody body)
    {
        assessedBody=body;
        motorStamp=body.MotorStamp();
    }

    internal bool Matches(GrowthBody body)=>body!=null && body==assessedBody && motorStamp==body.MotorStamp();
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal readonly List<GrowthEvent> history=new();
        internal readonly Dictionary<int,(float control,float injury)> condition=new();
        internal readonly List<int> cuts=new();
        internal readonly List<string> changes=new();
        internal readonly Dictionary<int,float> contents=new();
        internal void Mark(string message)
        {
            if(!HasGrowth)return;
            changes.Add($"Цикл {cycle}  •  #{id}  •  {message}");
        }
        internal int humanity=100,shows,checkpointAt;
        internal byte[] checkpoint;
        internal int partLimit=32;
        // The human loss mask uses ResidentLimbs IDs. Animal paws, wings
        // and legs use their own rig IDs, including while the model sleeps.
        internal int missingAnimal;
        internal int GraftLosses
        {
            get
            {
                if(Person)return missing & ~(1<<5);
                int lost=missingAnimal;
                foreach(int part in cuts)if(part is >=5 and <=16)lost|=1<<part;
                return lost;
            }
        }
        internal float turn;
        internal Vector3 resting=Vector3.up;
        internal GrowthBody anatomy;
        internal GrowthMotor motor;
        internal float extraReach;
        internal float fittedHeight,fitDelay;
        internal Vector3 fittedNormal;
        internal float sizeFactor=1;
        internal bool ownGrowthPalette;
        internal bool HasGrowth=>history.Count!=0;
        internal void Remember()
        {
            if(anatomy==null)return;
            condition.Clear();contents.Clear();
            missingAnimal=0;
            if(!Person)foreach(var n in anatomy.nodes.Values)
                if(n.id is >=5 and <=16 && !n.present)missingAnimal|=1<<n.id;
            if(motor!=null){turn=1;resting=motor.normal;}
            foreach(var n in anatomy.nodes.Values)if(n.capacity>0)contents[n.id]=n.fill;
            foreach(var n in anatomy.nodes.Values)
                if(n.id>=32 || n.borrowed || n.control<1 || n.injury>0)condition.Add(n.id,(n.control,n.injury));
        }
        internal void UnloadGrowth()
        {
            Unroot();
            if(motor!=null)storedPace=motor.CruiseFactor;
            Remember();anatomy=null;motor=null;
        }
        internal void Attach(GrowthBody body,float cellSize,GrowthMotor baked=null)
        {
            Unroot();
            anatomy=body;partLimit=body.next;sizeFactor=body.SizeFactor;
            motor=baked?.Matches(body)==true?baked:GrowthMotor.Assess(body,tool:tool!=null,rifle:rifle!=null,graftHand:tool?.graftHand??0);
            RefreshEffects(cellSize);
            if(body.human)
            {
                missing=0;
                foreach(var n in body.nodes.Values)if(n.id is >=1 and <=13 && !n.present)missing|=1<<n.id;
            }
        }
        // Вызывается один раз при касании земли. Перелом оставляет ткань
        // на месте и использует ту же травму, что лечение и сохранение.
        internal bool TryFracture(float landingSpeed,float cellSize)
        {
            if(motor==null || anatomy==null || !Alive || !(landingSpeed>motor.fractureSpeed) ||
                motor.supports<2 || !anatomy.Usable(motor.weakBone))return false;
            var bone=anatomy.nodes[motor.weakBone];
            float previous=bone.injury;
            bone.injury=1;
            var next=GrowthMotor.Reassess(anatomy,motor,life.tissue);
            if(next.supports==0){bone.injury=previous;return false;}
            condition[bone.id]=(bone.control,bone.injury);
            motor=next;
            body?.BreakStrike();CancelAim(this);Unroot();
            charge=0;drive=default;stagger=Mathf.Max(stagger,.2f);
            if(body?.Actor)body.Actor.growthMotor=motor;
            RefreshEffects(cellSize);
            gripHand=CanGrip?motor.hand:0;
            storedPace=motor.CruiseFactor;
            Mark("Перелом · "+bone.title);
            return true;
        }
        internal void RecalculateReach(float cellSize)
        {
            var body=anatomy;
            float left=0,right=0;
            extraReach=0;
            foreach(var e in history)
            {
                if(!body.Usable(e.part))continue;
                if(e.recipe=="Length" && e.part is 3 or 4 or 10 or 11)
                {
                    if(e.part is 3 or 10)left+=e.tick*body.scale*cellSize/16;
                    else right+=e.tick*body.scale*cellSize/16;
                }
            }
            if(!body.Usable(12))left=0;
            if(!body.Usable(13))right=0;
            effects.ExtendStrikes(body,left,right);
            int striker=effects.attacker;
            float extension=body.Linked(striker,3)?left:body.Linked(striker,4)?right:0;
            effects.reach=Mathf.Max(effects.reach,extension);
        }
    }

    sealed class GrowthJob
    {
        internal Creature actor,donor;
        internal GrowthEvent signal;
        internal GrowthEvent[] rebirth;
        internal Mutation trait;
        internal bool split,draw,recover;
        internal Task<GrowthBody> work;
        internal GrowthBody result,previewInput;
        internal GrowthMotor baked;
        internal bool unchanged;
        internal BodyScars movedScars;
        internal byte[] checkpoint;
        internal List<GrowthBody> frames;
        internal ConcurrentQueue<GrowthBody> upcoming;
        internal volatile bool cancelled;
        internal GrowthScene shot;
        internal string failure;
        internal int retries;
        internal GrowthBody left,right;
        internal GrowthEffects leftEffects,rightEffects;
        internal bool leftTool;
        internal Dictionary<int,Mesh> ready;
        internal List<int> retained;
    }

    internal bool growthEnabled;
    internal bool Processing=>pulses.Count>0 || jobs!=null;
    readonly Queue<int> pulses=new();
    List<GrowthJob> jobs;
    int submitted,completed,visibleFrame;
    float showing,preScale;
    bool froze;
    BlockModel example;
    GrowthJob featured;
    Task preview;
    GrowthView stage,second;
    GrowthFrames portraits;
    bool queuedStages,skipScene;
    float held;
    internal bool ShowingGrowth=>jobs!=null && humanJobs>0;
    int humanJobs,births;
    // Bound worker concurrency independently of presentation frequency.
    static readonly TaskFactory growthWorkers=new(new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default,4).ConcurrentScheduler);
    readonly List<int> runningJobs=new(16);
    readonly Queue<int> surfacesDue=new();
    readonly Dictionary<(Species,int,ResidentMorph),GrowthBody> growthTemplates=new();
    int warmIndex;
    long templateBytes;
    const long TemplateBudget=32L*1024*1024;

    Func<GrowthBody> DetachedBasis(Creature c)
    {
        if(!c.Person || c.checkpoint!=null || !human || human.rig?.MainPoint(human)==null ||
            human.GetPart(14)==null || growthTemplates.ContainsKey((c.kind,c.root,c.morph)))return null;
        var look=LookForGrowth(c);
        var morph=c.morph;
        var kit=ResidentKit.For(look);
        var skeleton=new List<BlockModel.Part>(human.parts);
        var palette=tissues;
        return ()=>new GrowthBody(ResidentModel.PrepareDetached(kit,look,morph),skeleton,palette);
    }

    Task<GrowthBody> warming;
    (Species,int,ResidentMorph) warmingKey;
    bool warmFull;

    // Build Unity-owned source models only on the main thread. A detached
    // template is immutable and shared across siblings, never across actors' wounds.
    GrowthBody GrowthBasis(Creature c,bool warm=false)
    {
        if(c.checkpoint!=null)return null;
        var key=(c.kind,c.Person?c.root:0,c.morph);
        if(growthTemplates.TryGetValue(key,out var template))return warm?null:template.Copy();
        var source=Basis(c);
        try
        {
            var basis=new GrowthBody(source,c.Person);
            long bytes=basis.blocks.Capacity*64L+512L*basis.nodes.Count;
            if(templateBytes+bytes<=TemplateBudget)
            {
                growthTemplates.Add(key,basis);
                templateBytes+=bytes;
                return warm?null:basis.Copy();
            }
            return basis;
        }
        finally{ResidentModel.Release(source);}
    }

    void WarmGrowth()
    {
        if(warming!=null)
        {
            if(!warming.IsCompleted)return;
            var work=warming;warming=null;
            if(work.IsFaulted)Debug.LogException(work.Exception);
            else if(!growthTemplates.ContainsKey(warmingKey))
            {
                var body=work.Result;
                long bytes=body.blocks.Capacity*64L+512L*body.nodes.Count;
                if(templateBytes+bytes>TemplateBudget)warmFull=true;
                else {growthTemplates.Add(warmingKey,body);templateBytes+=bytes;}
            }
        }
        if(warmFull || templateBytes>=TemplateBudget)return;
        // Never start a burst of model generation in a live frame.
        while(warmIndex<all.Count)
        {
            var c=all[warmIndex++];
            if(!c.Alive || c.anatomy!=null || c.checkpoint!=null || !village.InZone(c.position/vs) ||
                !ReceivesPulse(c,clock.cycle+1) || growthTemplates.ContainsKey((c.kind,c.Person?c.root:0,c.morph)))continue;
            var build=DetachedBasis(c);
            if(build==null)GrowthBasis(c,warm:true);
            else
            {
                warmingKey=(c.kind,c.root,c.morph);
                warming=growthWorkers.StartNew(build);
            }
            break;
        }
    }

    ResidentLook LookForGrowth(Creature c)=>c.resident?.hasLook==true?c.resident.look:
        ResidentLook.Generate(village.Seed,c.root,(ResidentLook.Build)(c.root%3),45);

    BlockModel Basis(Creature c)
    {
        var model=c.Person?ResidentModel.Create(LookForGrowth(c),c.morph,human):AnimalModel.Create(c.kind);
        tissues.Apply(model.library,c.Person);
        return model;
    }

    internal static void Cut(GrowthBody b,int missing,int[] cuts)
    {
        if(b.human)for(int i=1;i<=13;i++)
            if((missing&(1<<i))!=0 && b.nodes[i].present)b.Sever(i);
        if(cuts!=null)foreach(int i in cuts)if(b.nodes.TryGetValue(i,out var n) && n.present)b.Sever(i);
    }

    internal static void Inherit(GrowthBody b,int side)
    {
        if(side==0)return;
        foreach(var n in b.nodes.Values)
            if(n.side!=0 && n.side!=side){n.control=.08f;n.borrowed=true;n.injury=0;}
        for(int i=0;i<b.blocks.Count;i++)
        {
            var block=b.blocks[i];
            if(block.partId>=32 || block.Box.center.x*side>=0 || ResidentModel.Bone(block.materialId) ||
                ResidentModel.Organ(block.materialId) || block.materialId>=GrowthBody.Muscle ||
                b.EyeCell(block.partId,block.materialId))continue;
            block.materialId=1;b.blocks[i]=block;
        }
        foreach(var n in b.nodes.Values)if(n.capacity>0)n.fill*=.5f;
        b.Measure();
    }

    internal static GrowthBody Replay(GrowthBody b,IList<GrowthEvent> records,int count,int first=0)
    {
        for(int i=first;i<count;i++)
        {
            var e=records[i].Copy();
            Cut(b,e.damage,e.cuts);e.Load(b);
            if(!e.failed)b=GrowthRun.Apply(b,e);
            b.detached=null;
            Inherit(b,e.side);
        }
        return b;
    }

    GrowthBody Restore(Creature c,GrowthBody basis)
    {
        if(c.checkpoint!=null)basis=GrowthSnapshot.Unpack(c.checkpoint,tissues);
        var b=Replay(basis,c.history,c.history.Count,c.checkpointAt);
        Cut(b,c.missing,c.cuts.ToArray());
        foreach(var pair in c.contents)
            if(b.nodes.TryGetValue(pair.Key,out var organ))organ.fill=pair.Value;
        foreach(var pair in c.condition)
            if(b.nodes.TryGetValue(pair.Key,out var n)){n.injury=pair.Value.injury;n.control=pair.Value.control;}
        return b;
    }

    internal void InspectGrowth(MutationRange range,Creature c,int index)
    {
        var source=Basis(c);
        var b=new GrowthBody(source,c.Person);
        if(index<0)
        {
            range.Import(source,c.anatomy??Restore(c,b),c.humanity);return;
        }
        var e=c.history[index];
        b=Replay(b,c.history,index);
        Cut(b,e.damage,e.cuts);e.Load(b);
        range.Import(source,b,e.before,e);
    }

    internal static void FreeAltered(Creature c)
    {
        if(c.ownGrowthPalette)ResidentModel.Release(c.altered);
        else if(c.altered)ResidentModel.Free(c.altered);
        c.altered=null;c.ownGrowthPalette=false;
    }

    BlockModel GrownModel(Creature c,BlockModel original,BlockModel prepared=null)
    {
        if(c.anatomy==null)
        {
            c.Attach(Restore(c,GrowthBasis(c)),vs);
        }
        var m=prepared?prepared:c.anatomy.Materialize(original,live:c.growing<=0);
        c.ownGrowthPalette=true;
        SetGrowthGrip(c,m,original,prepared);
        return c.altered=m;
    }

    void SetGrowthGrip(Creature c,BlockModel m,BlockModel original,bool copyGrip)
    {
        // A prepared model or a previously held tool can predate the current
        // hand choice. Copy the socket before fitting it to the grown limb.
        if(copyGrip && m.rig?.MainPoint(m) is BlockModel.Attachment grip &&
            original.rig?.MainPoint(original) is BlockModel.Attachment sourceGrip)
        {
            grip.partId=sourceGrip.partId;
            grip.socketName=sourceGrip.socketName;
            grip.socketKey=sourceGrip.socketKey;
            grip.mounted=c.anatomy.Usable(grip.partId)?sourceGrip.mounted:null;
        }
        if(c.motor.hand!=0 && m.rig?.MainPoint(m) is BlockModel.Attachment point &&
            c.anatomy.nodes.TryGetValue(c.motor.hand,out var hand))
        {
            point.partId=hand.id;point.position=hand.id==13?c.anatomy.grip:hand.bounds.center;
            if(c.CanGrip)
            {
                var source=Shape(c.kind);
                point.mounted=c.tool!=null?ToolModel(c.tool.kind,c.ToolGrafted):source?.rig?.MainPoint(source)?.mounted;
            }
        }
    }

    static GrowthEffects ChildEffects(GrowthBody parent,int side,float cellSize,bool equipment,bool voxelDamage)
    {
        // Пока потомок вне кадра, у него нет собственной модели. Считаем
        // массу новой кожи и освоение конечностей в том же потоке, что и рост.
        var body=parent.Copy();
        Inherit(body,side);
        var motor=GrowthMotor.Assess(body,tool:equipment);
        return GrowthEffects.Read(body,motor,cellSize,equipment,voxelDamage);
    }

    static void ChildGrowth(Creature c,Creature child,GrowthJob job)
    {
        if(!c.HasGrowth)return;
        child.partLimit=c.partLimit;
        child.sizeFactor=c.sizeFactor;
        child.missingAnimal=c.missingAnimal;
        child.checkpoint=c.checkpoint;child.checkpointAt=c.checkpointAt;
        child.history.AddRange(c.history);
        var birth=c.history[^1].Copy();
        birth.side=child.side;child.history[^1]=birth;
        child.humanity=c.humanity;child.growing=0;
        child.extraReach=c.extraReach;
        foreach(var pair in c.condition)child.condition[pair.Key]=pair.Value;
        child.effects=job==null?c.effects:child.side<0?job.leftEffects:job.rightEffects;
        child.changes.AddRange(c.changes);
        foreach(var pair in c.contents)child.contents[pair.Key]=pair.Value*.5f;
        if(c.anatomy!=null)
        {
            foreach(var n in c.anatomy.nodes.Values)
                if(n.side!=0 && n.side!=child.side)child.condition[n.id]=(.08f,0);
        }
        if(child.side<0)c.history[^1].childA=child.id;
        else c.history[^1].childB=child.id;
    }

    static string Adapt(Mutation trait)=>trait switch {
        Mutation.Strength=>"Muscle",Mutation.Vitality=>"Heart",Mutation.Haste=>"Fast",
        Mutation.Reflex=>"Loose",Mutation.Weight=>"Fat",Mutation.Armor=>"Plate",
        Mutation.Heat=>"Skin",Mutation.Insulation=>"Corn",Mutation.Breath=>"Lung",
        Mutation.Recovery=>"Heal",Mutation.Proliferation=>"Rate",Mutation.Emitter=>"Water",
        Mutation.Detonation=>"Blast",Mutation.BlastGuard=>"Ribs",Mutation.ChemicalGuard=>"Crust",_=>"Dense"};

    static Mutation Trait(GrowthRecipe r)=>r.id switch {
        "Fast" or "Jump"=>Mutation.Haste,"Loose" or "Reflex"=>Mutation.Reflex,
        "Rate" or "Bud" or "Recursive" or "Mitosis"=>Mutation.Proliferation,
        "Heart" or "Pulse" or "Blood"=>Mutation.Vitality,"Fat"=>Mutation.Weight,
        "Skin"=>Mutation.Heat,"Corn"=>Mutation.Insulation,"Blast"=>Mutation.Detonation,
        "Ribs"=>Mutation.BlastGuard,"Crust"=>Mutation.ChemicalGuard,
        "Lung" or "Outside" or "Breathe" or "Gill" or "Air"=>Mutation.Breath,
        _ when GrowthEffects.IsEmitter(r.id)=>Mutation.Emitter,
        _ when r.kind is K.Repair or K.Regrow=>Mutation.Recovery,
        _ when r.kind is K.Plate or K.Armor=>Mutation.Armor,
        _ when r.kind is K.Muscle or K.Arm or K.Spike or K.Teeth or K.Jaw or K.Pincer or K.Tentacle or K.Forearm=>Mutation.Strength,
        _ when r.kind is K.Joint or K.Hand or K.Finger or K.Eye or K.Ear or K.Tongue=>Mutation.Reflex,
        _ when r.kind is K.Leg or K.Shin or K.Wing or K.Foot or K.Spider=>Mutation.Haste,
        _ when r.kind is K.Fork or K.Bud or K.Divide=>Mutation.Proliferation,
        _ when r.kind is K.Organ or K.Head or K.Neck or K.Sac=>Mutation.Vitality,
        _ when r.kind is K.Hair or K.Shed=>Mutation.Armor,
        _ when r.kind is K.Extend or K.Torso or K.Plant=>Mutation.Weight,
        _ when r.kind==K.Tendon=>Mutation.Haste,_=>Mutation.Recovery};

    void BeginPulse(int cycle)
    {
        jobs=new List<GrowthJob>();
        submitted=completed=visibleFrame=births=0;showing=0;
        var random=new SimRandom((uint)village.Seed);
        foreach(var c in all)
        {
            if(!c.Alive || c.cycle>=cycle)continue;
            if(c.returnCycle!=0)
            {
                if(c.returnCycle>0 && c.returnCycle<=cycle)jobs.Add(RebirthJob(c,cycle));
                continue;
            }
            if(!village.InZone(c.position/vs))continue;
            if(!ReceivesPulse(c,cycle))
            {
                // A wound already handled on impact has a matching stamp.
                // Sleeping actors without an anatomy will bake on restore.
                if(c.anatomy!=null && c.motor?.Matches(c.anatomy)!=true)RefreshMotor(c);
                continue;
            }
            random.Seed(cycle*2,c.id);
            var change=Choose(c,random);
            var rng=new System.Random(GrowthCatalog.Seed(village.Seed,c.id,cycle,1));
            bool recover=NeedsRecovery(c);
            bool directed=!recover && c.exposure.HasValue && change==c.exposure.Value;
            bool adapt=recover || directed || rng.Next(4)==0;
            var options=adapt?null:Array.FindAll(GrowthCatalog.all,r=>r.kind!=K.Divide && r.Allowed(c.Person,c.humanity) &&
                (r.id!="Graft" || c.GraftLosses!=0) &&
                (r.kind!=K.Regrow || c.GraftLosses!=0 || c.cuts.Count>0) &&
                (r.kind!=K.Repair || c.Wounded || c.life.HP<c.life.Max || c.condition.Count>0));
            var recipe=recover?GrowthCatalog.byId["Heal"]:adapt?GrowthCatalog.byId[Adapt(change)]:options[rng.Next(options.Length)];
            // A carried implement or a nearby surface can bias an undirected
            // pulse. Record the chosen recipe, never reroll from today's world.
            if(!adapt && c.body!=null && !c.profile.CanDive && c.rifle==null &&
                GrowthCatalog.Seed(village.Seed,c.id,cycle,173)%4==0)
            {
                string affinity=SurfaceAffinity(c);
                if(affinity!=null){recipe=GrowthCatalog.byId[affinity];adapt=true;}
            }
            if(!recipe.Allowed(c.Person,c.humanity))recipe=GrowthCatalog.byId["Dense"];
            if(!directed)change=Trait(recipe);
            var e=GrowthEvent.Signal(recipe.id,village.Seed,c.id,cycle,c.humanity);
            e.damage=c.missing;e.cuts=c.cuts.ToArray();e.minute=clock.elapsed/60;
            e.reward=((long)c.id<<32)|(uint)cycle;
            random.Seed(cycle*2+1,c.id);
            bool divide=random.Rf()<Chance(c)+(change==Mutation.Proliferation?config.perLevel:0);
            if(divide)e.after=Math.Max(0,e.after-25);
            e.divided=divide;
            jobs.Add(new GrowthJob{actor=c,signal=e,trait=change,split=divide,recover=recover,
                draw=!adapt && change!=Mutation.Proliferation && recipe.id is not ("Graft" or "Merge")});
        }
        PairGrowth();
        if(jobs.Count==0){jobs=null;world?.sound?.Cue("Pulse",.91f,.72f);return;}
        // Keep publication order deterministic. A worker can still draw a
        // different target or reject growth, changing the final humanity.
        jobs.Sort(CompareGrowth);
    }

#if UNITY_EDITOR
    internal void CheckPulse(int cycle,bool skipDuringReaction=false)
    {
        pulses.Enqueue(cycle);
        bool skipped=false;
        for(int i=0;i<120000 && Processing;i++)
        {
            bool skip=skipDuringReaction && !skipped && ShowingGrowth && showing>0;
            ProcessGrowth(.1f,skip);
            skipped|=skip;
            if(Processing)System.Threading.Thread.Sleep(1);
        }
        if(Processing)throw new Exception("Превышено время импульса");
        if(skipDuringReaction && (!skipped || portraits!=null || stage!=null || second!=null))
            throw new Exception("Пропуск сцены при подготовке стадий");
    }
#endif

    void PairGrowth()
    {
        var reserved=new HashSet<Creature>();
        var retire=new HashSet<Creature>();
        foreach(var j in jobs)
        {
            var e=j.signal;
            if(e.recipe is not ("Graft" or "Merge"))continue;
            int root=0;
            if(e.recipe=="Graft")
            {
                int losses=j.actor.GraftLosses;
                for(int i=1;i<=(j.actor.Person?13:16);i++)
                    if((losses&(1<<i))!=0){root=i;break;}
            }
            float best=vs*vs*144;
            GrowthJob partner=null;
            foreach(var candidate in jobs)
            {
                var other=candidate.actor;
                if(other==j.actor || candidate.rebirth!=null || candidate.recover || reserved.Contains(other) || other.kind!=j.actor.kind ||
                    candidate.signal.recipe is "Graft" or "Merge")continue;
                if(e.recipe=="Graft" && (root==0 || (other.GraftLosses&(1<<root))!=0 ||
                    candidate.signal.Rule.kind==K.Regrow || other.anatomy!=null && !other.anatomy.Usable(root)))continue;
                if(root!=0 && other.condition.TryGetValue(root,out var damage) && damage.injury>=1)continue;
                if(other.partLimit+j.actor.partLimit>510)continue;
                float dist=(other.position-j.actor.position).sqrMagnitude;
                if(dist>=best)continue;
                partner=candidate;best=dist;
            }
            if(partner==null)
            {
                e.recipe="Dense";e.after=Math.Max(0,e.before-e.Rule.cost-(e.divided?25:0));
                j.trait=Trait(e.Rule);continue;
            }
            reserved.Add(partner.actor);j.donor=partner.actor;e.donorRoot=root;
            if(e.recipe=="Merge")retire.Add(partner.actor);
            else
            {
                e.part=root;
                if(partner.actor.Person)partner.signal.damage|=ResidentLimbs.Mask((ResidentLimbs.Joint)root);
                else
                {
                    var cuts=new List<int>(partner.actor.cuts){root};
                    partner.signal.cuts=cuts.ToArray();
                }
            }
        }
        jobs.RemoveAll(j=>retire.Contains(j.actor));
        humanJobs=births=0;
        foreach(var job in jobs)if(job.actor.Person)
        {
            humanJobs++;
            if(job.split)births++;
        }
    }

    void PublishExchange(GrowthJob job)
    {
        var donor=job.donor;
        if(donor==null || job.signal.tick<=0)return;
        var c=job.actor;
        if(job.signal.recipe=="Graft")
        {
            donor.Mark("Передана часть #"+job.signal.donorRoot+" • получатель #"+c.id);
            c.Mark("Приживление от #"+donor.id);return;
        }
        ReleaseFind(donor);
        ReleaseGrip(donor);
        foreach(long right in donor.rights)if(!c.rights.Contains(right))c.rights.Add(right);
        donor.rights.Clear();donor.retired=true;archive.Add(donor);
        if(!donor.HasGrowth)donor.changes.Add($"Цикл {job.signal.cycle} • Слияние с #{c.id}");
        c.Mark("Слияние с #"+donor.id);
        donor.Mark("Слияние с #"+c.id);
        int index=active.IndexOf(donor);
        if(index>=0)Sleep(index);
        all.Remove(donor);
    }

    static int CompareGrowth(GrowthJob a,GrowthJob b)
    {
        int d=a.signal.after.CompareTo(b.signal.after);if(d!=0)return d;
        d=(a.signal.Rule.kind==K.Organ).CompareTo(b.signal.Rule.kind==K.Organ);if(d!=0)return d;
        d=a.actor.shows.CompareTo(b.actor.shows);return d!=0?d:a.actor.id.CompareTo(b.actor.id);
    }

    // Only the leading candidate retains its original anatomy between
    // completions. Jobs for sleeping residents can release their voxel data.
    void ConsiderPreview(GrowthJob job)
    {
        if(job.actor.Person && (!job.signal.failed || job.split))
        {
            if(featured==null){featured=job;return;}
            if(CompareGrowth(job,featured)<0)(featured,job)=(job,featured);
        }
        job.previewInput=null;
        if(job.actor.body!=null || job.split)return;
        job.result.blocks=new List<BlockModel.Block>();
        job.result.lost.Clear();
    }

    static GrowthEvent RecoverySignal(GrowthBody body,BodyScars scars,GrowthEvent e,bool lowHealth)
    {
        int part=scars?.LargestWound(body)??0;
        if(part==0)
        {
            float worst=0;
            foreach(var n in body.nodes.Values)
                if(n.present && n.volume>0 && n.injury>worst){part=n.id;worst=n.injury;}
        }
        if(part>0 && body.nodes.TryGetValue(part,out var limb) && limb.injury>=1 && limb.boneStrength>0 &&
            GrowthRun.HasTarget(body,GrowthCatalog.byId["BoneHeal"],part,e.before))
            return GrowthEvent.Signal("BoneHeal",e.seed,e.actor,e.cycle,e.before,part);
        if(part>0 && GrowthRun.HasTarget(body,GrowthCatalog.byId["Heal"],part,e.before))
            return GrowthEvent.Signal("Heal",e.seed,e.actor,e.cycle,e.before,part);
        var regrow=GrowthCatalog.byId["Regrow"];
        foreach(var n in body.nodes.Values)
            if(!n.present && GrowthRun.HasTarget(body,regrow,n.id,e.before))
                return GrowthEvent.Signal(regrow.id,e.seed,e.actor,e.cycle,e.before,n.id);
        return lowHealth?GrowthEvent.Signal("Heal",e.seed,e.actor,e.cycle,e.before):null;
    }

    void Submit(GrowthJob job)
    {
        var c=job.actor;
        var input=c.anatomy;
        var wounds=c.Wounded || c.scars?.Coated==true?c.scars.Copy():null;
        bool armed=c.tool!=null,rifle=c.rifle!=null,voxelDamage=c.life.UsesTissue;
        job.movedScars=null;job.baked=null;job.unchanged=false;
        var currentMotor=c.body!=null?c.motor:null;
        int graftHand=c.tool?.graftHand??0;
        bool restore=input==null;
        var prepare=restore?DetachedBasis(c):null;
        if(restore && prepare==null)input=GrowthBasis(c);
        GrowthBody tissue=null;
        bool donorRestore=false;
        if(job.donor!=null)
        {
            tissue=job.donor.anatomy;
            if(tissue==null)
            {
                tissue=GrowthBasis(job.donor);donorRestore=true;
            }
        }
        job.work=growthWorkers.StartNew(()=>
        {
            if(restore)input=Restore(c,prepare!=null?prepare():input);
            if(job.rebirth!=null)return RebuildBuried(job,input,wounds,armed,rifle,graftHand);
            var e=job.signal;
            bool donating=e.damage!=c.missing || (e.cuts?.Length??0)>c.cuts.Count;
            if(donating){input=input.Copy();Cut(input,e.damage,e.cuts);}
            // Sleeping actors only have a complete body after Restore. Use
            // exactly the same picker for them and for actors on screen.
            if(job.donor==null && (job.recover || job.draw || !GrowthRun.HasTarget(input,e.Rule,e.part,e.before)))
            {
                var picked=job.recover?RecoverySignal(input,wounds,e,c.life.HP<c.life.Max):null;
                picked??=GrowthRun.Draw(input,e.seed,e.actor,e.cycle,e.before,
                    GrowthTuning.Default,
                    village:true,wounded:c.Wounded || c.life.HP<c.life.Max,donating:donating,baked:currentMotor);
                if(picked!=null)
                {
                    picked.damage=e.damage;picked.cuts=e.cuts;picked.minute=e.minute;picked.reward=e.reward;
                    picked.divided=job.split;
                    if(job.split)picked.after=Math.Max(0,picked.after-25);
                    job.signal=e=picked;job.trait=Trait(picked.Rule);
                }
            }
            if(job.donor!=null)
            {
                if(donorRestore)tissue=Restore(job.donor,tissue);
                GrowthRun.Offer(e,tissue,job.donor.id,e.donorRoot);
            }
            e.Record(input);
            var result=GrowthRun.Apply(input,e,moveScars:(moved,section,plane,dy)=>
                job.movedScars=wounds?.Extend(moved,section,plane,dy));
            if(job.donor!=null && result.tick==0)throw new InvalidOperationException(result.status);
            if(result.tick==0)
            {
                e.failed=true;
                e.after=Math.Max(0,e.before-(job.split?25:0));
            }
            job.unchanged=e.failed && !job.split && !restore && !donating && result.detached==null &&
                currentMotor?.Matches(input)==true && input.MotorStamp()==result.MotorStamp();
            job.baked=GrowthSeries.Validate(result,job.unchanged?currentMotor:null,armed,rifle,graftHand);
            if(job.split)
            {
                job.leftTool=armed && GraftedOnLeft(result,graftHand,job.baked);
                job.leftEffects=ChildEffects(result,-1,vs,job.leftTool,voxelDamage);
                job.rightEffects=ChildEffects(result,1,vs,armed && !job.leftTool,voxelDamage);
            }
            if(!job.split && ((c.history.Count+1)%6==0 || job.donor!=null))job.checkpoint=GrowthSnapshot.Pack(result);
            e.tick=result.tick;e.result=result.status;
            job.previewInput=input;
            return result;
        });
    }

    BlockModel PreviewRig(GrowthJob job)
    {
        // GrowthView supplies all voxel data from the recorded stages. For
        // a person the input already has the measured skeleton and grip.
        var c=job.actor;
        var look=LookForGrowth(c);
        var input=job.previewInput;
        var draft=new ResidentModel.Draft(0){look=look,morph=c.morph,
            fit=new ResidentModel.Fit(look,c.morph),scale=input.tissueScale};
        for(int i=1;i<=14;i++)
            if(input.nodes.TryGetValue(i,out var node))draft.joints[i]=node.pivot;
        draft.joints[15]=input.grip;
        var model=ResidentModel.Materialize(draft,human);
        tissues.Apply(model.library,true);
        return model;
    }

    static void BuildPreview(GrowthJob job)
    {
        var input=job.previewInput;
        var result=job.result;
        int previous=0;
        for(int i=1;i<9 && job.signal.recipe!="Giant";i++)
        {
            if(job.cancelled)return;
            int t=i*result.tick/9;
            if(t<=0 || t>=result.tick || previous==t)continue;
            var body=GrowthRun.Apply(input,job.signal.Copy(),t);
            job.upcoming.Enqueue(body);
            previous=body.tick;
        }
        job.upcoming.Enqueue(result);
        if(job.split && !job.cancelled)
        {
            job.left=result.Copy();Inherit(job.left,-1);
            if(!job.cancelled){job.right=result.Copy();Inherit(job.right,1);}
        }
    }

    void AdvancePortrait(float dt)
    {
        var job=featured;
        // Consume immutable snapshots in order while the next one is still
        // growing. Only the main thread touches frames or the Unity meshes.
        bool done=preview.IsCompletedSuccessfully;
        while(job.upcoming.TryDequeue(out var body))
        {
            job.frames.Add(body);
            portraits.Add(body);
        }
        if(done && !queuedStages)
        {
            if(job.split)
            {
                portraits.Add(job.left);
                portraits.Add(job.right);
            }
            queuedStages=true;
        }
        portraits.Pump();
        // Don't start the performance while live actors are still uploading.
        if(completed!=jobs.Count || !portraits.Ready(job.previewInput))return;
        var shot=job.shot;
        float previous=showing;
        // On slower machines keep breathing in the close-up. Never stall in
        // the middle of a tear, a voice cue or the separation of two bodies.
        float until=!portraits.Ready(job.result)?GrowthScene.SiteCut-.06f:
            !queuedStages || !portraits.Complete?GrowthScene.Separate-.15f:shot.Duration;
        float next=showing+Math.Min(.1f,dt);
        showing=Math.Min(until,next);
        held+=next-showing;
        shot.Sample(showing,held);
        visibleFrame=shot.Frame(job.frames.Count);
        if(showing<shot.Duration)world?.sound?.GrowthCues(shot,job.actor,previous);
    }

    // The scene remains frozen until the final swap. Only detached meshes are built here.
    void PrepareSurfaces(GrowthJob job)
    {
        var c=job.actor;
        if(!c.body.Actor)return;
        var source=FacingModel(c);
        if(!source)return;
        var copy=job.result.Materialize(source,live:true);
        var ready=job.ready=new Dictionary<int,Mesh>();
        try
        {
            var groups=ResidentSurface.Group(copy);
            foreach(var part in copy.parts)
            {
                var actor=c.body.Actor;
                if(!c.Wounded && c.scars?.Coated!=true && c.life.substances.Empty && actor.model==c.altered &&
                    actor.grown?.Unchanged(part.id,groups?[part.id])==true)
                {
                    (job.retained??=new()).Add(part.id);
                    continue;
                }
                var mesh=BlockModelMesh.Build(copy,part.id,out _,actor.substances,groups?[part.id],actor.gameSkin);
                if(mesh)mesh.hideFlags=HideFlags.HideAndDontSave;
                ready.Add(part.id,mesh);
            }
        }
        finally{ResidentModel.Release(copy);}
    }

    internal void ProcessGrowth(float dt,bool skip=false)
    {
        if(!froze){preScale=Time.timeScale;Time.timeScale=0;froze=true;}
        if(jobs==null && pulses.Count>0)BeginPulse(pulses.Dequeue());
        if(jobs!=null)
        {
            if(skip && ShowingGrowth)
            {
                skipScene=true;
                if(preview!=null)featured.cancelled=true;
                world?.sound?.StopGrowthCues();
            }
            long start=PerfStats.Now();
            for(int q=runningJobs.Count-1;q>=0;q--)
            {
                int i=runningJobs[q];
                var j=jobs[i];
                if(!j.work.IsCompleted)continue;
                if(j.work.IsFaulted)
                {
                    j.failure=j.work.Exception.GetBaseException().Message;
                    if(j.retries++==0)
                    {
                        Debug.LogWarning("Повтор роста #"+j.actor.id+" · "+j.failure);
                        Submit(j);continue;
                    }
                    Debug.LogException(j.work.Exception);
                    // No rights, health or time have been committed at this point.
                    EndGrowth();
                    return;
                }
                else
                {
                    j.result=j.work.Result;
                    ConsiderPreview(j);
                    if(j.actor.body!=null && !j.split && !j.unchanged)surfacesDue.Enqueue(i);
                    else completed++;
                }
                j.work=null;
                runningJobs.RemoveAt(q);
            }
            // Ready inputs can queue ahead while four workers drain jobs between
            // frames. Cap retained anatomy and main-thread preparation separately.
            while(submitted<jobs.Count && runningJobs.Count<16 &&
                (runningJobs.Count==0 || PerfStats.ToMs(PerfStats.Now()-start)<2))
            {
                Submit(jobs[submitted]);
                runningJobs.Add(submitted++);
            }
            if(featured!=null && !skipScene && preview==null && submitted==jobs.Count && runningJobs.Count==0)
            {
                var selected=featured;
                selected.shot=new GrowthScene(selected.previewInput,selected.result,selected.signal);
                selected.frames=new List<GrowthBody>(10){selected.previewInput};
                selected.upcoming=new ConcurrentQueue<GrowthBody>();
                preview=growthWorkers.StartNew(()=>BuildPreview(selected));
                ResidentModel.Release(example);
                example=PreviewRig(selected);
                portraits=new GrowthFrames(example,growthWorkers);
                portraits.Add(selected.previewInput);
                stage=new GrowthView(true);
                if(selected.split)second=new GrowthView(true);
            }
            // Keep at least one surface progressing even with expensive source models.
            if(surfacesDue.Count>0)
            {
                do
                {
                    PrepareSurfaces(jobs[surfacesDue.Dequeue()]);
                    completed++;
                }while(surfacesDue.Count>0 && PerfStats.ToMs(PerfStats.Now()-start)<3);
            }
            if(preview!=null && !skipScene)
            {
                try
                {
                    if(preview.IsFaulted)throw preview.Exception.GetBaseException();
                    AdvancePortrait(dt);
                }
                catch(Exception error)
                {
                    // A preview failure must never drop the completed pulse.
                    Debug.LogException(error);
                    skipScene=true;
                }
            }
            if(completed==jobs.Count && (featured==null || skipScene && preview?.IsCompleted!=false ||
                queuedStages && showing>=featured.shot.Duration))
            {
                world?.sound?.StopGrowthCues();
                Publish();
            }
        }
        if(!Processing)EndGrowth();
    }

    void Publish()
    {
        if(featured!=null && showing>0)featured.actor.shows++;
        // У сцены показа свой синхронный импульс. Не повторяем его при возврате в мир.
        else world?.sound?.Cue("Pulse",.91f,.72f);
        var random=new SimRandom((uint)village.Seed);
        foreach(var j in jobs)
        {
            var c=j.actor;var e=j.signal;
            if(c.saved!=null)ReleaseLook(c);
            c.humanity=e.after;c.cycle=e.cycle;
            if(j.rebirth!=null)
            {
                foreach(var change in j.rebirth)
                {
                    RecordGrowth(c,change,Trait(change.Rule));
                    if(GrowthEffects.IsEmitter(change.recipe))ConnectGland(c,change.recipe);
                }
                c.Mark("Возвращение из земли · человечность обнулена · 3 лёгких и 3 тяжёлых мутации");
                c.returnCycle=-1;
                refresh=0;
            }
            else RecordGrowth(c,e,j.trait);
            if(j.checkpoint!=null){c.checkpoint=j.checkpoint;c.checkpointAt=c.history.Count;}
            PublishExchange(j);
            if(j.result?.detached!=null)
            {
                QueueFragment(c,j.result.detached,e.recipe,c.position+Vector3.up*vs);
                j.result.detached=null;
            }
            c.exposure=null;c.cuts.Clear();
            if(!e.failed && j.movedScars!=null)c.scars=j.movedScars;
            if(j.result!=null)
            {
                if(!j.unchanged)c.Attach(j.result,vs,j.baked);
                c.Remember();
            }
            if(j.rebirth==null && !e.failed && j.trait==Mutation.Emitter)
            {
                random.Seed(c.cycle*2,c.id);
                SetEmitter(c,random);
                if(GrowthEffects.IsEmitter(e.recipe))ConnectGland(c,e.recipe);
            }
            if(c.body!=null && !c.CanGrip && (c.rifle!=null || c.tool!=null))ReleaseGrip(c);
            Stats(c);
            if(!e.failed && e.Rule.kind==K.Repair)
            {
                if(c.Wounded || c.scars?.Coated==true)c.scars.Repair(e.part);
                else c.life.Heal(c.life.Max*.12f);
            }
            if(!e.failed && e.Rule.kind==K.Regrow)c.scars?.Repair(e.part);
            if(c.body!=null && (!e.failed || j.split)) world?.sound?.MutationAt(c.position,j.split);
            if(j.split)dividing.Add((c,j));
            else if(c.body!=null)
            {
                if(!j.unchanged)
                {
                    if(j.retained!=null && c.body.Actor)
                        foreach(int part in j.retained)c.body.Actor.TransferSurface(part,j.ready);
                    ChangeModel(c,j.ready);j.ready=null;
                }
            }
            else c.UnloadGrowth();
            debug?.Log(c,$"{e.Rule.title} • H {e.before} → {e.after}");
        }
        Divide();
        foreach(var j in jobs)if(j.split)j.actor.UnloadGrowth();
        ClearStage();
    }

    void ClearStage()
    {
        world?.sound?.StopGrowthCues();
        ResidentModel.Free(growthBackdrop);growthBackdrop=null;
        runningJobs.Clear();surfacesDue.Clear();warmIndex=0;
        if(featured!=null)featured.cancelled=true;
        featured=null;preview=null;
        portraits?.Dispose();portraits=null;
        queuedStages=skipScene=false;held=0;
        growthTemplates.Clear();templateBytes=0;warmFull=false;warming=null;
        if(jobs!=null)foreach(var j in jobs)
            if(j.ready!=null)foreach(var mesh in j.ready.Values)ResidentModel.Free(mesh);
        stage?.Dispose();stage=null;second?.Dispose();second=null;ResidentModel.Release(example);example=null;jobs=null;
    }
    internal void EndGrowth()
    {
        if(froze)Time.timeScale=preScale;
        froze=false;pulses.Clear();ClearStage();
    }

    GUIStyle growthTitle;
    Texture2D growthBackdrop;
    internal void DrawGrowth()
    {
        if(Event.current.type!=EventType.Repaint || !ShowingGrowth)return;
        var old=GUI.color;
        float w=Screen.width,h=Screen.height;
        float unit=Mathf.Clamp(Mathf.Min(w/1120,h/670),.62f,2);
        float bar=Mathf.Min(h*.16f,72*unit);
        var ink=new Color(.025f,.021f,.029f);
        var paper=new Color(.93f,.88f,.76f);
        var muted=new Color(.72f,.68f,.63f);
        var red=new Color(.98f,.30f,.19f);
        var title=growthTitle??=new GUIStyle(GUI.skin.label){clipping=TextClipping.Clip};
        void Label(Rect area,string content,float size,Color color,TextAnchor anchor=TextAnchor.MiddleLeft)
        {
            GUI.color=Color.white;
            title.normal.textColor=color;title.fontSize=Mathf.RoundToInt(size*unit);
            title.alignment=anchor;
            GUI.Label(area,content,title);
        }
        void Box(Rect area,Color color)
        {
            GUI.color=color;
            GUI.DrawTexture(area,Texture2D.whiteTexture);
        }
        Box(new Rect(0,0,w,h),ink);
        if(skipScene || showing<=0)
        {
            Label(new Rect(0,h*.5f-22,w,44),"ЦИКЛ  "+jobs[0].signal.cycle+"    /    ПЕРЕСТРОЙКА ТКАНЕЙ",17,muted,TextAnchor.MiddleCenter);
            Box(new Rect(w*.35f,h*.5f+30,.3f*w*completed/jobs.Count,2),red);
            GUI.color=old;
            return;
        }
        var job=featured;var e=job.signal;var shot=job.shot;
        bool twin=job.split && showing>=GrowthScene.Separate;
        var field=new Rect(0,bar,w,Mathf.Max(1,h-2*bar));
        if(!growthBackdrop)
        {
            growthBackdrop=new Texture2D(192,96,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[192*96];
            for(int i=0;i<pixels.Length;i++)
            {
                float dx=(i%192-94)/96f,dy=(i/192-53)/57f;
                pixels[i]=Color.Lerp(new Color(.15f,.166f,.16f),ink,Mathf.SmoothStep(0,1,dx*dx+dy*dy*.77f));
            }
            growthBackdrop.SetPixels32(pixels);growthBackdrop.Apply(false,true);
        }
        GUI.color=Color.white;
        GUI.DrawTexture(field,growthBackdrop);
        int width=Mathf.Max(1,(int)field.width),height=Mathf.Max(1,(int)field.height);
        var image=twin?stage.Twins(second,width,height,portraits,job.left,job.right,shot):
            stage.Portrait(width,height,portraits,job.frames[visibleFrame],shot);
        if(image)GUI.DrawTexture(field,image);

        float pad=28*unit;
        float inset=pad+10*unit;
        Box(new Rect(pad,bar*.28f,3*unit,bar*.44f),red);
        string program=job.rebirth!=null?"ВОЗВРАЩЕНИЕ  ·  3 + 3":e.Rule.title.ToUpperInvariant();
        Label(new Rect(inset,0,w*.64f-inset,bar),$"ЦИКЛ  {e.cycle:00}    /    {program}",21,paper);
        Label(new Rect(w*.64f,0,w*.36f-pad,bar),$"#{e.actor}    {job.actor.name}    /    G{job.actor.generation}",16,muted,TextAnchor.MiddleRight);
        Box(new Rect(0,field.yMax,w,2*unit),new Color(.22f,.13f,.12f));
        Box(new Rect(0,field.yMax,w*showing/shot.Duration,2*unit),red);
        int before=job.rebirth!=null?job.actor.humanity:e.before;
        Label(new Rect(pad,h-bar,w*.37f,bar),$"ЧЕЛОВЕЧНОСТЬ    {before}  →  {e.after}",17,paper);
        Label(new Rect(.31f*w,h-bar,.38f*w,bar),twin?shot.DivisionLabel:$"{e.minute:0.0} МИН    /    НОСИТЕЛЕЙ  {humanJobs+births}    /    ДЕЛЕНИЙ  {births}",14,twin?red:muted,TextAnchor.MiddleCenter);
        Label(new Rect(.69f*w,h-bar,w*.31f-pad,bar),"ПРОБЕЛ    /    ПРОПУСТИТЬ",14,muted,TextAnchor.MiddleRight);
        GUI.color=old;
    }
}
