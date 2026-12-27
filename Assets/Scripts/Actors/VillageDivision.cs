using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int side;
        internal float growing;
        internal int growthStage;
        internal Vector3 birth;
        internal BlockModel altered;
        internal readonly List<int> ancestors=new();
    }

    readonly List<Creature> dividing=new();
    internal float Chance(Creature c) =>
        Mathf.Clamp01(config.division+c.Level(Mutation.Proliferation)*config.perLevel);

    void Divide()
    {
        dividing.Sort((a,b)=>a.id.CompareTo(b.id));
        foreach(var c in dividing)
        {
            c.retired=true;
            // Записи получают разные ID, но связанные люди помнят исходную родословную.
            for(int side=-1;side<=1;side+=2)
            {
                var child=new Creature
                {
                    id=++serial,parent=c.id,root=c.root,side=side,generation=c.generation+1,
                    birth=c.position,position=c.position+Vector3.right*(side*.55f*c.diameter*vs),spawn=c.spawn,
                    pack=c.pack,lot=c.lot,pen=c.pen,kind=c.kind,skill=c.skill,
                    spouse=c.spouse,company=c.company,owner=c.owner,visiting=c.visiting,cycle=c.cycle,
                    lastSeen=c.lastSeen,memory=c.memory,anger=c.anger,furious=c.furious,
                    substance=c.substance,emission=c.emission,reserve=c.reserve*.5f,
                    growing=c.body==null ? 0 : 1.25f,cooldown=c.cooldown
                };
                child.ancestors.AddRange(c.ancestors);
                child.ancestors.Add(c.id);
                child.traits.AddRange(c.traits);
                child.rights.AddRange(c.rights);
                child.waypoint=child.position;
                Size(child);
                child.baseHealth=c.baseHealth;
                child.baseMass=c.baseMass;
                child.baseForce=c.baseForce;
                child.baseSpeed=c.baseSpeed;
                child.life.SetFraction(c.life.HP/c.life.Max);
                child.life.breath=c.life.breath;
                for(int i=1;i<256;i++)
                    if(c.life.surface[i]>0) child.life.surface.Coat((byte)i,c.life.surface[i]);
                Stats(child);
                Observe(child);
                if(c.rifle!=null && side==1)
                {
                    child.rifle=c.rifle;
                    child.rifle.holder=child.id;
                    c.rifle=null;
                }
                all.Add(child);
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
        var original=Shape(c.kind);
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
        model.blocks.Clear();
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
