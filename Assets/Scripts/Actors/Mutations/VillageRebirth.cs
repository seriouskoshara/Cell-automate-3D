using System;

internal sealed partial class VillagePopulation
{
    // GlobalLevel indexes traits and history in parallel, even for failed signals.
    static void RecordGrowth(Creature c,GrowthEvent signal,Mutation trait)
    {
        c.history.Add(signal);
        c.traits.Add(trait);
        if(!signal.failed || signal.divided)c.rights.Add(signal.reward);
    }

    static readonly string[] lightGrowth={"Firm","Muscle","Skin"};
    static readonly string[] frameGrowth={"Giant","VaultLegs","BoneStilts"};
    static readonly string[] defenseGrowth={"HeartShield","LungShutters","BrainCrown","WatchBloom","Choir","SmokeHood"};
    static readonly string[] attackGrowth={"MawTail","LashArms","RamYoke","SpitFan","PitchMaw"};

    static string RebirthProgram(int slot,int seed,bool graspingGiant)
    {
        if(slot<3)return lightGrowth[slot];
        if(graspingGiant)return slot switch {3=>"Giant",4=>"LashArms",_=>"MawTail"};
        var choices=slot switch {3=>frameGrowth,4=>defenseGrowth,_=>attackGrowth};
        return choices[seed%choices.Length];
    }

    GrowthJob RebirthJob(Creature c,int cycle)
    {
        // Keep the original three-way combination in one roll out of five.
        // Otherwise combine one body plan, one defence/sense and one attack.
        bool graspingGiant=GrowthCatalog.Seed(village.Seed,c.id,cycle,44)%5==0;
        var signals=new GrowthEvent[6];
        for(int i=0;i<signals.Length;i++)
        {
            int seed=GrowthCatalog.Seed(village.Seed,c.id,cycle,20+i);
            var e=signals[i]=GrowthEvent.Signal(RebirthProgram(i,seed,graspingGiant),seed,c.id,cycle,0,forced:GrowthError.None);
            e.control=100;
            e.minute=clock.elapsed/60;
            // Ordinary rewards have a positive actor ID in the upper word.
            e.reward=((long)~c.id<<32)|((uint)cycle*8+(uint)i);
        }
        signals[0].damage=c.missing;
        signals[0].cuts=c.cuts.ToArray();
        return new GrowthJob{actor=c,rebirth=signals,signal=signals[^1]};
    }

    // The six changes share a worker and one publication barrier. Only the
    // last transition needs both its input and its result for the portrait.
    static GrowthBody RebuildBuried(GrowthJob job,GrowthBody body,BodyScars wounds,bool tool,bool rifle,int graftHand)
    {
        for(int i=0;i<job.rebirth.Length;i++)
        {
            var e=job.rebirth[i];
            if(e==job.signal)job.previewInput=body;
            int trunk=body.human?14:AnimalModel.Body;
            if(i==0 && body.nodes[trunk].injury>=1)
            {
                // Damage can disable the root without killing an HP-based
                // actor. Restore the attachment before attempting any limb.
                e.recipe="BoneHeal";e.part=trunk;
            }
            else if(i<3)
            {
                // Give missing legs priority over muscle growth. An amputated
                // thigh includes its descendants in the same regrowth.
                foreach(var n in body.nodes.Values)
                {
                    if(body.human ? n.id is not (1 or 2 or 6 or 7 or 8 or 9) : n.id is <5 or >16)continue;
                    if(n.present || !GrowthRun.HasTarget(body,GrowthCatalog.byId["Regrow"],n.id,0))continue;
                    e.recipe="Regrow";e.part=n.id;
                    break;
                }
                if(e.part==0 && wounds!=null)
                {
                    int hurt=wounds.LargestWound(body);
                    if(hurt>0){e.recipe="Heal";e.part=hurt;}
                }
            }
            if(i>=3 && !GrowthRun.HasTarget(body,e.Rule,0,0))
            {
                var options=i==3?frameGrowth:i==4?defenseGrowth:attackGrowth;
                for(int offset=0;offset<options.Length;offset++)
                {
                    string candidate=options[(e.seed%options.Length+offset)%options.Length];
                    if(!GrowthRun.HasTarget(body,GrowthCatalog.byId[candidate],0,0))continue;
                    e.recipe=candidate;
                    break;
                }
            }
            e.Record(body);
            var result=GrowthRun.Apply(body,e);
            if(result.tick==0)
            {
                // Crowded or exhausted skeletons still admit joint flexibility
                // and whole-body growth without allocating another part ID.
                e.recipe=i>=3?"Giant":GrowthRun.HasTarget(body,GrowthCatalog.byId["Loose"],0,0)?"Loose":"Heal";
                e.part=e.siteAttempt=0;
                result=GrowthRun.Apply(body,e);
            }
            if(result.tick==0)throw new InvalidOperationException(result.status);
            if(e.Rule.kind==GrowthKind.Repair)wounds?.Repair(e.part);
            if(e.recipe=="Regrow" && wounds!=null)
                foreach(var n in result.nodes.Values)
                    if(n.present && !body.nodes[n.id].present)wounds.Repair(n.id);
            e.tick=result.tick;e.result=result.status;
            body=result;
        }
        job.baked=GrowthSeries.Validate(body,tool:tool,rifle:rifle,graftHand:graftHand);
        job.trait=Trait(job.signal.Rule);
        job.movedScars=wounds;
        job.checkpoint=GrowthSnapshot.Pack(body);
        return body;
    }
}
