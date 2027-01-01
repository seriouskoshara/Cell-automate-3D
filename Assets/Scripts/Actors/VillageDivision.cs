using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int side;
        internal int originalSides=3;
        internal float growing;
        internal int growthStage;
        internal Vector3 birth;
        internal BlockModel altered;
        internal readonly List<int> ancestors=new();
    }

    readonly List<(Creature parent,GrowthJob growth)> dividing=new();

    // The mutation and the split may be part of the very same pulse.
    // Assess the result before the new half loses control of its joints.
    static bool GraftedOnLeft(GrowthBody result,int graftHand=0,GrowthMotor baked=null)
    {
        if(result.Function("ToolGraft")<=0)return false;
        var motor=baked??GrowthMotor.Assess(result,graftHand:graftHand);
        return motor.graftGrip && result.nodes[motor.hand].side<0;
    }

    static void InheritTool(Creature parent,Creature child,GrowthJob growth)
    {
        if(parent.tool==null || child.side!=(growth?.leftTool==true?-1:1))return;
        child.tool=parent.tool;
        child.tool.holder=child.id;
        child.tool.position=child.position;
        parent.tool=null;
    }

    internal float Chance(Creature c,List<StatStep> steps=null) =>
        StatValue.Start(Stat.Division,config.division,steps,StatSource.Run)
            .Trait(Mutation.Proliferation,c.Level(Mutation.Proliferation),config.perLevel,StatOp.Add)
            .AtLeast(0).value;

    void Divide()
    {
        dividing.Sort((a,b)=>a.parent.id.CompareTo(b.parent.id));
        foreach(var (c,growth) in dividing)
        {
            c.retired=true;
            archive.Add(c);
            // Записи получают разные ID, но связанные люди помнят исходную родословную.
            for(int side=-1;side<=1;side+=2)
            {
                var child=new Creature
                {
                    id=++serial,parent=c.id,root=c.root,side=side,generation=c.generation+1,
                    missing=c.missing,originalSides=c.originalSides & (side<0?1:2),
                    birth=c.position,position=c.position+Vector3.right*(side*.55f*c.diameter*vs),spawn=c.spawn,
                    pack=c.pack,lot=c.lot,pen=c.pen,kind=c.kind,skill=c.skill,
                    spouse=c.spouse,company=c.company,owner=c.owner,visiting=c.visiting,cycle=c.cycle,
                    name=c.name,resident=c.resident,activity=c.activity,meeting=c.meeting,seat=c.seat,
                    alcohol=c.alcohol,soberIn=c.soberIn,lastSoberCheck=c.lastSoberCheck,asleepSince=c.asleepSince,
                    heard=c.heard,heardAt=c.heardAt,caller=c.caller,callOrigin=c.callOrigin,callReason=c.callReason,
                    lastSeen=c.lastSeen,memory=c.memory,anger=c.anger,furious=c.furious,
                    substance=c.substance,emission=c.emission,reserve=c.reserve*.5f,
                    growing=c.body==null ? 0 : 1.25f,cooldown=c.cooldown
                };
                child.ancestors.AddRange(c.ancestors);
                child.ancestors.Add(c.id);
                child.traits.AddRange(c.traits);
                ChildGrowth(c,child,growth);
                child.rights.AddRange(c.rights);
                child.waypoint=child.position;
                // Сначала передать физический предмет, затем рассчитать характеристики с ним.
                if(side==1)
                {
                    if(c.carriedFind!=null)
                    {
                        child.carriedFind=c.carriedFind;
                        child.carriedFind.carrier=child.id;
                        c.carriedFind=null;
                    }
                    if(c.rifle!=null)
                    {
                        child.rifle=c.rifle;
                        child.rifle.holder=child.id;
                        child.rifle.position=child.position;
                        c.rifle=null;
                    }
                }
                InheritTool(c,child,growth);
                child.scars=c.scars?.Copy();
                child.storedPace=c.storedPace;child.gripHand=c.gripHand;
                Size(child,c.life.UsesTissue?1:c.life.HP/c.life.Max);
                if(!child.HasGrowth)UpdateShape(child);
                child.life.breath=c.life.breath;
                for(int i=1;i<256;i++)
                    if(c.life.surface[i]>0) child.life.surface.Coat((byte)i,c.life.surface[i]);
                Observe(child);
                all.Add(child);
                debug?.Log(c,$"Митоз • потомок #{child.id}");
            }
        }
        if(dividing.Count==0) return;
        for(int i=active.Count-1;i>=0;i--)
            if(active[i].retired) Sleep(i);
        all.RemoveAll(c=>c.retired);
        dividing.Clear();
        refresh=0;
    }

    BlockModel Appearance(Creature c)
    {
        var original=FacingModel(c);
        if(c.HasGrowth && original)return GrownModel(c,original);
        if(c.side==0 || !original) return original;
        // Копируем только для активной модели. Исходный ассет не меняется.
        var model=c.altered=UnityEngine.Object.Instantiate(original);
        Regrow(c,original);
        return model;
    }

    void Regrow(Creature c,BlockModel original)
    {
        var model=c.altered;
        var bounds=BlockModelActor.ModelBounds(original);
        float plane=bounds.center.x;
        c.growthStage=Mathf.FloorToInt(4*(1-c.growing/1.25f));
        TissueBody.Invalidate(model);
        model.blocks.Clear();
        if(original.residentGrid)
        {
            // The sixteenth grid is aligned around x=0, including all merged
            // cubes. Regrow each organ in its own place, without mirroring clothes.
            float reach=bounds.extents.x*c.growthStage/4f;
            foreach(var initial in original.blocks)
            {
                var b=initial;
                bool left=b.Box.center.x<0;
                if(c.growthStage<4 && left!=(c.side<0) && Mathf.Abs(b.Box.center.x)>reach)continue;
                if((c.originalSides & (left?1:2))==0 && !ResidentModel.OriginalTissue(b.materialId))
                    b.materialId=66;
                model.blocks.Add(b);
            }
            return;
        }
        var random=new SimRandom((uint)village.Seed);
        random.Seed(c.id,c.generation);
        foreach(var block in original.blocks)
        {
            if((block.Box.center.x-plane)*c.side<0) continue;
            model.blocks.Add(block);
            var other=block.Reflected(0,plane);
            if(block.SameVolume(other) || Mathf.Abs(block.Box.center.x-plane)>bounds.extents.x*c.growthStage/4f) continue;
            var part=model.GetPart(block.partId);
            if(part!=null && part.mirrorId!=0) other.partId=part.mirrorId;
            other.materialId=random.Ri(6)==0 ? 14 : 26;
            if(random.Ri(10)==0) other.min.x-=c.side*block.Size*.45f;
            model.blocks.Add(other);
        }
    }
}
