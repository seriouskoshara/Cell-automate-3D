using System;
using System.Collections.Generic;
using K=GrowthKind;

// Each range owns its settings. Only the resolved event crosses the worker /
// replay boundary. Changing a slider cannot alter an old event or a live run.
internal sealed class GrowthTuning
{
    internal static readonly GrowthTuning Default=new();
    internal int highH=4,lowH=36,position=20,substitution=32,fit=100,thigh=21;
    internal int support=68,grip=60,coordination=65,combo=42,division=1;
}

internal sealed partial class GrowthRun
{
    // Complements affect the draw, never the permission to attach.
    static bool Complements(HashSet<string> traits,string id)=>id switch
    {
        "Air" or "Light" or "Plume" or "BirdLeg"=>traits.Contains("Wing"),
        "Wing" or "Wings"=>traits.Contains("Air") || traits.Contains("Plume"),
        "Fin" or "Membrane" or "Web"=>traits.Contains("Gill"),
        "Gill" or "Ray"=>traits.Contains("Fin") || traits.Contains("Membrane"),
        "Sucker" or "Ink"=>traits.Contains("Tentacle"),
        "Sting"=>traits.Contains("Tail"),
        "Chitin" or "Silk" or "Pincer"=>traits.Contains("Spider") || traits.Contains("Mantis"),
        "Tendon" or "Fast"=>traits.Contains("Leg") || traits.Contains("Jump"),
        "Digit" or "Claw" or "Nails"=>traits.Contains("Arm") || traits.Contains("Hand"),
        "Muscle" or "Strap" or "Firm"=>traits.Contains("Arm") || traits.Contains("Spike"),
        "Head" or "CrossHead"=>traits.Contains("Neck"),
        "Teeth" or "Fang" or "Lick" or "Tongue" or "Acid"=>traits.Contains("Mouth"),
        "Muzzle" or "Clot"=>traits.Contains("Teeth"),
        "Leaf" or "Flower" or "Thorn"=>traits.Contains("Root") || traits.Contains("Shoot"),
        "Fruit" or "Spore"=>traits.Contains("Mycelium") || traits.Contains("Flower"),
        _=>false
    };

    internal static GrowthEvent Draw(GrowthBody b,int seed,int actor,int cycle,int h,
        GrowthTuning tuning,GrowthError? forced=null,bool village=false,bool wounded=false,bool donating=false,
        GrowthMotor baked=null)
    {
        var rng=new Random(GrowthCatalog.Seed(seed,actor,cycle,10));
        var motor=baked?.Matches(b)==true && !baked.tool && !baked.rifle && baked.roles==null
            ?baked:GrowthMotor.Assess(b);
        bool needFoot=(motor.supports<2 || motor.Crawling || motor.margin<-.15f) && rng.Next(100)<tuning.support;
        bool needHand=b.human && (motor.gripQuality<.32f || motor.supportQuality<.42f) && rng.Next(100)<tuning.grip;
        if((needHand || needFoot) && forced!=GrowthError.Substitute)
        {
            bool hand=needHand && (!needFoot || rng.Next(2)==0);
            var remedy=Compensate(hand);
            if(remedy!=null)return remedy;
            if(needHand && needFoot && (remedy=Compensate(!hand))!=null)return remedy;
        }

        GrowthEvent Compensate(bool hand)
        {
            var repair=GrowthCatalog.byId["Regrow"];
            int part=0;
            foreach(var n in b.nodes.Values)
            {
                if(donating || n.present || !LimbPart(Role(b,n)) || hand!=(Role(b,n) is K.Arm or K.Forearm or K.Hand))continue;
                if(CanTarget(b,repair,n,h)){part=n.id;break;}
            }
            var r=part>0?repair:GrowthCatalog.byId[hand?"Arm":"Leg"];
            if(part==0 && !HasTarget(b,r,0,h))return null;
            var e=GrowthEvent.Signal(r.id,seed,actor,cycle,h,part,forced,tuning);
            if(e.error is not (GrowthError.Weak or GrowthError.Reflex))e.control=tuning.coordination;
            e.intent=hand?"Восстановление хвата":"Поиск опоры";
            return e;
        }

        var traits=new HashSet<string>();
        bool injury=false;
        foreach(var n in b.nodes.Values)
        {
            if(n.present && n.injury>0)injury=true;
            if(n.id>=32 && n.program!=null && b.Usable(n.id))
            {
                traits.Add(n.program);
                traits.Add(Slot(n.program));
            }
        }
        var options=new List<GrowthRecipe>();
        var combos=new List<GrowthRecipe>();
        foreach(var r in GrowthCatalog.all)
        {
            // Exchange and division require a population reservation before
            // work starts. The range supplies its own isolated donor.
            if(r.kind==K.Divide || village && r.id is "Graft" or "Merge" or "Bud" or "Rate" or "Recursive")continue;
            if(donating && r.kind==K.Regrow || forced==GrowthError.Substitute && !CanSubstitute(r.id))continue;
            if(!r.Allowed(b.human,h) || !HasTarget(b,r,0,h) || r.kind==K.Repair && !injury && !wounded)continue;
            if(r.id=="Drop" && rng.Next(8)!=0)continue;
            options.Add(r);
            if(Complements(traits,r.id))combos.Add(r);
        }
        if(options.Count==0)return null;
        bool combo=combos.Count>0 && rng.Next(100)<tuning.combo;
        var pool=combo?combos:options;
        var choice=pool[rng.Next(pool.Count)];
        var signal=GrowthEvent.Signal(choice.id,seed,actor,cycle,h,0,forced,tuning);
        if(combo)
        {
            signal.intent="Развитие имеющейся мутации";
            // The combination affects the recipe. Only coordinated growth
            // can favour an existing branch, with equal odds among matches.
            if(h>GrowthRecipe.UnrestrictedH && signal.error!=GrowthError.Position && rng.Next(100)<80)
            {
                int count=0;
                foreach(var n in b.nodes.Values)
                    if(n.id>=32 && CanTarget(b,choice,n,h) && (Matches(b,choice,n) ||
                        choice.id is "Sting" or "Sucker" or "Plume") && rng.Next(++count)==0)
                        signal.part=n.id;
            }
        }
        return signal;
    }

}
