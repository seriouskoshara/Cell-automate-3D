using System;
using System.Collections.Generic;
using UnityEngine;
using Random=System.Random;
using V=UnityEngine.Vector3;
using Cell=UnityEngine.Vector3Int;
using Node=GrowthBody.Node;
using K=GrowthKind;

// Growth programs emit advancing sections. No limb meshes are stored here.
// A run can stop at an exact tick. Replaying a prefix uses exactly the same random choices.
internal sealed partial class GrowthRun
{
    readonly GrowthBody body;
    readonly GrowthEvent ev;
    readonly GrowthRecipe recipe;
    readonly string id;
    Random rng;
    readonly int until;
    readonly List<Tip> tips=new();
    Node target;
    V origin,outward;
    float size;
    int tick;
    bool stopped;
    const int MaxBranches=96;
    sealed class Tip
    {
        internal int part,start,steps,surface,core,ordinal;
        internal V from,to,bend;
        internal float width,end,depth,bulge;
        internal bool hollow;
        internal HumanSection.Segment? segment;
        internal V front;
        internal float girth;
        internal List<(Cell cell,int mat)>[] profile;
        internal V At(float t)=>V.LerpUnclamped(from,to,t)+bend*(4*t*(1-t));
    }

    Action<HashSet<int>,HashSet<int>,int,int> moveScars;
    internal static GrowthBody Apply(GrowthBody input,GrowthEvent signal,int ticks=int.MaxValue,
        Action<HashSet<int>,HashSet<int>,int,int> moveScars=null)
    {
        // A crowded branch can block one direction entirely. Retry on the
        // same host and store the chosen probe stream for previews and saves.
        bool probe=signal.freeSite && signal.siteAttempt==0 && signal.direction==0 &&
            signal.offsetX==0 && signal.offsetY==0 && signal.angle==0;
        for(;;)
        {
            var run=new GrowthRun(input,signal,ticks){moveScars=moveScars};
            run.Execute();
            run.body.EditBlocks();
            if(ticks!=int.MaxValue || run.body.tick<=0 || run.body.next<=input.next ||
                run.body.detached!=null || run.recipe.kind is K.Joint or K.Regrow)return run.body;
            bool needHead=signal.freeSite && run.recipe.kind==K.Head && signal.error!=GrowthError.EarlyStop;
            foreach(var n in run.body.nodes.Values)
                if(n.id>=input.next && n.present && n.volume>0 && (!needHead || n.kind==K.Head))
                    return run.body;
            if(probe && signal.siteAttempt<7 && !run.stopped && run.tips.Count>0)
            {
                signal.siteAttempt++;
                continue;
            }
            // A failed attachment must not consume humanity, part IDs, a
            // displaced organ, or the right to try the same place again.
            var rejected=input.Copy();
            rejected.status="Не удалось закрепить нарост · "+run.recipe.title;
            return rejected;
        }
    }

    GrowthRun(GrowthBody input,GrowthEvent signal,int ticks)
    {
        body=input.ForkForRun();ev=signal;until=ticks;recipe=ev.Rule;id=recipe.id;
        rng=new Random(GrowthCatalog.Seed(ev.seed,ev.actor,ev.cycle,3));
    }

    void Execute()
    {
        if(until<=0)return;
        if(ev.revision!=GrowthCatalog.Version)throw new InvalidOperationException("Другая версия программы");
        if(!recipe.Allowed(body.human,ev.before)){body.status="Недоступно этому виду";return;}
        int part=Choose();
        if(part<=0 || !body.nodes.TryGetValue(part,out target))
        {
            body.status=Rejection(body,recipe,ev.part,ev.before);
            return;
        }
        ev.part=part;
        if(!string.IsNullOrEmpty(ev.intent))body.log.Add(ev.intent);
        // Uniform growth changes the physical unit of every voxel, including
        // future grafts. It consumes no part IDs and can be repeated.
        if(id=="Giant")
        {
            body.tick=Math.Min(until,16);
            body.scale*=1+body.tick/16f;
            body.status=recipe.title;
            return;
        }
        if(ev.heritable && ev.digits>0 && recipe.kind is K.Hand or K.Arm or K.Forearm)
            body.fingers=Mathf.Clamp(ev.digits,1,8);
        // A replay already knows the attachment. Never consume shape randomness during targeting.
        rng=new Random(GrowthCatalog.Seed(ev.seed,ev.actor,ev.cycle,4));
        if(id is "Merge" or "Graft"){Exchange();return;}
        if(recipe.kind==K.Regrow)
        {
            Regenerate();
            if(tips.Count==0){body.Measure();return;}
        }
        else
        {
            if(!target.present){body.status="Часть отсутствует";return;}
            if(recipe.kind==K.Extend && (id!="Spine" || Role(body,target)==K.Torso)){Extend();return;}
            if(recipe.kind==K.Repair)
            {
                target.injury=Mathf.Max(0,target.injury-(id=="Heal"?.35f:1));
                body.status="Заживление · "+target.title;body.tick=1;return;
            }
            if(recipe.kind==K.Divide){body.status="Митоз";body.tick=1;return;}
            Locate();
            Plan();
            int count=CanBranch(id)?Mathf.Clamp(ev.branches,1,3):1;
            if(CanBranch(id) && ev.error is GrowthError.Repeat or GrowthError.Branch)count=Math.Max(count,2);
            for(int i=1;i<count;i++)
            {
                outward=Quaternion.AngleAxis(i==1?24:-48,V.up)*outward;
                origin=Socket(origin+V.up*(i==1?5:-10));
                Plan();
            }
        }
        if(tips.Count>0)Simulate();
        body.Measure();
        // Keep only segments that have actually formed at this tick.
        var empty=new List<int>();
        foreach(var n in body.nodes.Values)if(n.id>=32 && n.present && n.volume==0)empty.Add(n.id);
        foreach(var key in empty)
        {
            foreach(var n in body.nodes.Values)if(n.parent==key)n.parent=body.nodes[key].parent;
            body.nodes.Remove(key);
        }
        if(id is "Blob" or "Fragment" or "Bud" or "Embryo")
        {
            foreach(var n in body.nodes.Values)if(n.program==id && n.parent==target.id && n.mature && n.present)
            {
                body.detached=Branch(body,n.id);
                body.Sever(n.id);body.lost.Remove(n.id);body.nodes.Remove(n.id);
                body.status=recipe.title+" • отделение";
                break;
            }
        }
        body.tick=Math.Max(1,body.tick);
        if(string.IsNullOrEmpty(body.status))body.status=recipe.title+" · "+target.title;
    }

    Node New(int parent,V at,string name,K kind)
    {
        if(body.next>=512 || tips.Count>=MaxBranches)
        {
            stopped=true;
            // Do not turn the parent into a functional hand if a child could not form.
            return new Node{id=parent};
        }
        var n=new Node{id=body.next++,parent=parent,title=name,program=id,pivot=at/16,side=Math.Sign(at.x),
            low=new V(-90,-60,-55),high=new V(90,60,55),kind=kind,
            control=ev.control>=0?Mathf.Clamp01(ev.control*.01f):ev.error==GrowthError.Weak?.05f:ev.error==GrowthError.Reflex?.1f:.22f};
        body.nodes.Add(n.id,n);
        return n;
    }

    int Tube(int part,V a,V b,float r,float end,int mat=81,int core=82,int start=0,
        float depth=1,V bend=default,bool hollow=false,float bulge=0,
        HumanSection.Segment? segment=null,float girth=1,V front=default)
    {
        if(stopped || tips.Count>=MaxBranches){stopped=true;return start;}
        if(ev.error==GrowthError.Curve)bend+=V.right*3;
        if(id=="Ribs" && ev.error==GrowthError.Substitute && Role(body,target)==K.Torso)
            mat=core=ev.ForeignTissues?GrowthBody.Chitin:GrowthBody.Horn;
        if(ev.length>0 && recipe.kind is K.Spike or K.Tongue or K.Finger && start==0)
            b=a+(b-a).normalized*Mathf.Clamp(ev.length,1,96);
        if(ev.error==GrowthError.Overrun && !LimbPart(recipe.kind) && recipe.kind!=K.Regrow)b+=(b-a)*.35f;
        body.roots.Add(a/16);
        int steps=Mathf.Max(1,Mathf.CeilToInt((b-a).magnitude+bend.magnitude));
        tips.Add(new Tip{part=part,from=a,to=b,width=r,end=end,surface=mat,core=core,
            segment=segment,girth=girth,front=front,
            start=start,depth=depth,bend=bend,steps=steps,ordinal=tips.Count+1,hollow=hollow,bulge=bulge});
        return start+steps;
    }

    // Sample a swept cross-section at most one cell apart, including the caps.
    void Propose(TissueField f,Tip tip,int step,bool coating)
    {
        if(tip.profile!=null)
        {
            if(tip.profile[step]==null)return;
            foreach(var (pos,mat) in tip.profile[step])
            {
                bool hard=GrowthBody.IsBone(mat);
                if(hard!=coating)f.Bid(pos,tip.part,mat,hard?3:mat>=55?2:1,tip.ordinal);
            }
            return;
        }
        float t=step/(float)tip.steps;
        V center=tip.At(t), tangent=(tip.At(t+.001f)-tip.At(t-.001f)).normalized;
        if(tip.segment.HasValue)
        {
            ProposeSection(f,tip,step,coating,t,center,tangent);
            return;
        }
        V u=V.Cross(tangent,Math.Abs(tangent.y)>.9f?V.forward:V.up).normalized;
        V v=V.Cross(tangent,u);
        float radius=Math.Max(.7f,Mathf.Lerp(tip.width,tip.end,t)+tip.bulge*(4*t*(1-t)));
        bool baseSkin=tip.surface==GrowthBody.Skin && tip.width>=3 && tip.part!=target.id &&
            body.nodes[tip.part].parent==target.id && LimbPart(body.nodes[tip.part].kind);
        int d=Mathf.CeilToInt(radius)+1;
        var cell=Cell.FloorToInt(center);
        float coreRadius=Math.Max(.65f,radius*.32f);
        if(!coating && tip.core>0)d=Math.Min(d,Mathf.CeilToInt(coreRadius)+1);
        for(int x=-d;x<=d;x++)for(int y=-d;y<=d;y++)for(int z=-d;z<=d;z++)
        {
            var c=cell+new Cell(x,y,z);
            V q=(V)c+V.one*.5f-center;
            float axial=V.Dot(q,tangent);
            if(Math.Abs(axial)>1.05f)continue;
            float a=V.Dot(q,u),b=V.Dot(q,v)/Mathf.Max(tip.depth,.72f/radius);
            float dist=a*a+b*b;
            if(dist>radius*radius+.25f)continue;
            bool bone=tip.core>0 && dist<coreRadius*coreRadius;
            if(tip.surface==GrowthBody.Skin && step>=tip.steps-1)bone=false;
            if(!coating && !bone || coating && bone)continue;
            bool interior=dist<(radius-1)*(radius-1) && step>0 && step<tip.steps;
            // У жирового нароста под кожей жировая ткань. Обычная трубка
            // конечности заполняется мышцей вокруг узкой сердцевины.
            int fill=tip.core==GrowthBody.Fat?GrowthBody.Fat:GrowthBody.Muscle;
            int m=bone?tip.core:tip.hollow && interior?0:interior && tip.surface==GrowthBody.Skin?fill:tip.surface;
            if(baseSkin && m==GrowthBody.Skin)
            {
                float strand=Mathf.Sin(6*Mathf.Atan2(a,b)+t*3);
                if(step<tip.width*(1.15f+.72f*strand))m=strand>.72f?GrowthBody.Raw:GrowthBody.Muscle;
            }
            f.Bid(c,tip.part,m,bone?3:interior?2:1,tip.ordinal);
        }
    }

    // The normal builder and the growth simulation differ only in frame,
    // timing and surface at the wound. An interrupted signal leaves a real
    // partial skeleton, with the tissue envelope following behind it.
    void ProposeSection(TissueField f,Tip tip,int step,bool coating,float t,V center,V axis)
    {
        var slice=new HumanSection(tip.segment.Value,t,tip.girth,body.tissueScale.z>0?body.tissueScale.z:1);
        V front=V.ProjectOnPlane(tip.front,axis).normalized;
        if(front==V.zero)front=V.Cross(axis,Math.Abs(axis.y)>.9f?V.right:V.up).normalized;
        V lateral=V.Cross(front,axis);
        var node=body.nodes[tip.part];
        if(node.side<0)lateral=-lateral;
        bool root=node.parent==target.id && tip.segment!=HumanSection.Segment.Digit;
        int r=Mathf.CeilToInt(coating?slice.reach:Mathf.Min(slice.reach,5*tip.girth+2));
        var cell=Cell.FloorToInt(center);
        for(int z=-r;z<=r;z++)for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++)
        {
            var p=cell+new Cell(x,y,z);
            V delta=(V)p+V.one*.5f-center;
            if(Math.Abs(V.Dot(delta,axis))>1.02f)continue;
            float u=V.Dot(delta,lateral),v=V.Dot(delta,front);
            int m=slice.Sample(u,v,out _);
            if(m==0)continue;
            bool bone=m==56 && step<tip.steps;
            if(bone==coating)continue;
            if(bone)m=GrowthBody.Bone;
            else if(m==1 || step==tip.steps)
            {
                m=GrowthBody.Skin;
                if(root)
                {
                    float seam=Mathf.Sin(5*Mathf.Atan2(v,u)+step*.21f);
                    if(step<tip.width*(.93f+.5f*seam))m=seam>.5f?GrowthBody.Raw:
                        seam<-.7f?GrowthBody.Clot:GrowthBody.Muscle;
                }
            }
            f.Bid(p,tip.part,m,bone?3:m==GrowthBody.Skin?1:2,tip.ordinal);
        }
    }

    void Simulate()
    {
        var region=new Bounds(tips[0].from,V.zero);
        foreach(var tip in tips)
        {
            var box=new Bounds(tip.from,V.zero);box.Encapsulate(tip.to);
            box.Encapsulate(tip.from+tip.bend);box.Encapsulate(tip.to+tip.bend);
            float reach=tip.segment.HasValue?16*tip.girth+3:Math.Max(tip.width,tip.end)+tip.bulge+6;
            box.Expand(2*reach);region.Encapsulate(box);
        }
        using var f=new TissueField(body,region,AllowEyeRoot?target.id:0);
        int lag=ev.error==GrowthError.Lag?8:2,end=0;
        foreach(var tip in tips)end=Math.Max(end,tip.start+tip.steps+lag+1);
        if(ev.error==GrowthError.EarlyStop)end=Math.Max(1,end/2);
        int stop=Math.Min(Math.Min(end,until),TissueField.MaxTicks);
        for(tick=0;tick<stop;tick++)
        {
            foreach(var tip in tips)
            {
                int s=tick-tip.start;
                if(s>=0 && s<=tip.steps && tip.core>0)Propose(f,tip,s,false);
                if(s>=lag && s<=tip.steps+lag)Propose(f,tip,s-lag,true);
            }
            f.Commit(target.id,ev.error==GrowthError.Merge);
            if(f.truncated){stopped=true;break;}
        }
        bool pierces=recipe.kind is K.Spike or K.Extend or K.Fork or K.Teeth or K.Armor or K.Eye or K.Ear or
            K.Mouth or K.Jaw or K.Tongue or K.Pincer or K.Tentacle or K.Spider or K.Plant or K.Sac or K.Bud or
            K.Wing or K.Neck or K.Head or K.Torso or K.Finger or K.Regrow or K.Muscle || LimbPart(recipe.kind) ||
            id is "Tendon" or "Strap" or "Vein" or "Gill" or "Needles" or "Antenna";
        if(stop>=end && ev.error!=GrowthError.EarlyStop)
            foreach(var tip in tips)if(tip.segment.HasValue)f.SealLimb(tip.part);
        f.Bake(pierces?target.id:0,recipe.foreign);
        body.tick=Math.Min(stop,tick+1);
        foreach(var tip in tips)
        {
            if(tip.part<32 || tip.start+tip.steps+lag<body.tick || !body.nodes.TryGetValue(tip.part,out var n))continue;
            n.mature=false;
            if(n.kind==K.Finger && n.parent!=target.id && body.nodes.TryGetValue(n.parent,out var palm))
                palm.mature=false;
        }
        if(stopped || end>TissueField.MaxTicks)body.status="Предел роста · частичная форма";
        body.log.Add($"Ветвей {tips.Count}   +{f.Count} клеток   сдвигов {f.shifted}");
        body.log.Add($"Отказы {f.rejected}   разрывы {f.ruptures}   такт {body.tick}/{end}");
    }

}
