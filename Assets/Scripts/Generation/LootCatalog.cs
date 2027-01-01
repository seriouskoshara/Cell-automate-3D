using System;
using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;

// Шанс проверяется один раз на всю деревню. Веса применяются только к выбору места.
[Serializable]
public sealed class LootCatalog
{
    [Serializable]
    public struct Property
    {
        [SerializeField] internal GunOp action;
        public float value;
    }

    [Serializable]
    public struct Plate
    {
        public string title;
        [Min(1)] public int id;
        [Range(0,100)]public int chance;
        public Role prefer;
        [SerializeField] internal GunNode node;
        public Property[] properties;
        internal GunArtifact Build(int materialCount=256)
        {
            if(string.IsNullOrWhiteSpace(title)||chance<0||chance>100||properties==null||properties.Length is <1 or >4)
                throw new ArgumentException("Пластина "+id);
            var steps=new GunStep[properties.Length];
            for(int i=0;i<steps.Length;i++)
            {
                var p=properties[i];
                if(!GunArtifact.Supports(node,p.action)||!float.IsFinite(p.value)||p.value<=0 ||
                    (p.action is GunOp.Split or GunOp.Multiply && (p.value<2||p.value>32||p.value!=(int)p.value)) ||
                    (p.action is GunOp.Trail or GunOp.SideTrail or GunOp.Seek &&
                        (p.value>255||p.value>=materialCount||p.value!=(int)p.value)))
                    throw new ArgumentException($"Пластина {title} · свойство {i+1}");
                steps[i]=new GunStep(p.action,p.value);
            }
            return new GunArtifact(id,title,node,steps);
        }
    }
    [InspectorName("Авторские пластины")]public Plate[] plates={
        new Plate{id=1,title="Бумеранг",node=GunNode.Barrel,prefer=Role.Tackle,chance=100,
            properties=new[]{new Property{action=GunOp.Pierce,value=1},new Property{action=GunOp.Return,value=1}}}
    };
    [Serializable]
    public struct Unique
    {
        [SerializeField] internal GunPart part;
        [Range(0,100)] public int chance;
        public Role prefer;
        [Min(0)] public int weight;
        [SerializeField] internal string name;
        internal Unique(GunPart id,Role role=Role.None,int bonus=30)
        {
            part=id;chance=100;prefer=role;weight=bonus;
            name=id==GunPart.Artifact?"Пластина":new VillagePopulation.Relic{fixedPart=id}.Title;
        }
    }

    [Tooltip("Частота обычных пластин в подходящих хозяйствах, %")]
    [Range(0,100)] public int householdChance=55;
    [Range(0,100)] public int hunterWeight=80, workshopWeight=80;
    [InspectorName("Уникальные вещи")] public Unique[] items={
        new(GunPart.Scope,Role.Cupboard),new(GunPart.LongScope,Role.Chest),
        new(GunPart.Stock,Role.Vice),new(GunPart.Damper,Role.Tools),
        new(GunPart.Blast),new(GunPart.Converter,Role.Radio),new(GunPart.Spray,Role.Kettle),
        new(GunPart.Generator,Role.Fridge),new(GunPart.Displacer,Role.Stove),
        new(GunPart.Absorber,Role.Crate),new(GunPart.Compressor,Role.Vice),
        new(GunPart.Replicator,Role.Sewing),new(GunPart.Reflector,Role.TV),
        new(GunPart.Exchange,Role.Phone),new(GunPart.Sample,Role.Tackle),
        new(GunPart.Mark),new(GunPart.Fork)
    };
    internal LootCatalog Snapshot(int materialCount=256)
    {
        if(items==null || householdChance<0 || householdChance>100 || hunterWeight<0 || workshopWeight<0)
            throw new ArgumentException("Настройки добычи");
        var copy=(LootCatalog)MemberwiseClone();
        copy.plates=(Plate[])(plates??Array.Empty<Plate>()).Clone();
        Array.Sort(copy.plates,(a,b)=>a.id.CompareTo(b.id));
        int last=0;
        for(int i=0;i<copy.plates.Length;i++)
        {
            ref var plate=ref copy.plates[i];
            if(plate.id<=last)throw new ArgumentException("Недопустимый ID пластины "+plate.id);
            last=plate.id;
            plate.Build(materialCount);
            plate.properties=(Property[])plate.properties.Clone();
        }
        copy.items=(Unique[])items.Clone();
        var ids=new HashSet<GunPart>();
        foreach(var rule in items)
        {
            var id=rule.part;
            if(!(id is GunPart.Scope or GunPart.Stock or GunPart.LongScope or GunPart.Damper ||
                 id is >=GunPart.Sample and <=GunPart.Exchange || RunParts.Shell(id)!=GunCard.Empty) ||
                 !ids.Add(id) || rule.chance<0 || rule.chance>100 || rule.weight<0 || rule.weight>10000)
                throw new ArgumentException($"Недопустимый вид, повтор или вес добычи · {id}");
        }
        Array.Sort(copy.items,(a,b)=>a.part.CompareTo(b.part));
        return copy;
    }
}
