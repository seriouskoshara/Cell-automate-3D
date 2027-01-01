using System;
using System.Linq;
using UnityEngine;

internal static class LootTests
{
    internal static void Catalog()
    {
        var catalog=new LootCatalog();
        var copy=catalog.Snapshot();
        catalog.plates[0].properties[0].value=3;
        if(copy.plates[0].properties[0].value!=1)throw new InvalidOperationException("Снимок каталога изменился");
        void Invalid(Action<LootCatalog> change)
        {
            var bad=new LootCatalog();
            change(bad);
            try{bad.Snapshot(64);}
            catch(ArgumentException){return;}
            throw new InvalidOperationException("Ошибочная запись принята");
        }
        Invalid(c=>c.items[1]=c.items[0]);
        Invalid(c=>c.plates=new[]{c.plates[0],c.plates[0]});
        Invalid(c=>c.plates[0].properties[0].action=GunOp.Speed);
        Invalid(c=>c.plates[0].properties[0]=new LootCatalog.Property{action=GunOp.Trail,value=64});
        Invalid(c=>c.items[0].chance=101);
    }

    internal static void Distribution(VillagePlan plan,VillagePopulation p)
    {
        void Check(bool ok,string what)
        {
            if(!ok)throw new InvalidOperationException($"Лут · {plan.Seed} · {what}");
        }
        var entries=p.assignments;
        Check(entries.All(d=>plan.InZone(d.position/.25f)),"вне оболочки");
        Check(entries.Select(d=>d.id).Distinct().Count()==entries.Count,"повтор ID");
        Check(entries.Count(d=>d.slot)==1 && entries.Count(d=>d.essential && d.Part==GunPart.Power)==3,"программа");
        Check(entries.All(d=>d.carrier==0?p.drops.Contains(d):
            !p.drops.Contains(d)&&p.all.Count(c=>c.carriedFind==d && c.id==d.carrier)==1),"положение");
        foreach(var rule in plan.data.loot.items)
        {
            var rng=new SimRandom((uint)plan.Seed);
            rng.Seed(4821,(int)rule.part);
            bool exists=rng.Ri(100)<rule.chance;
            Check(entries.Count(d=>d.Part==rule.part)==(exists?1:0),rule.part.ToString());
        }
        foreach(var rule in plan.data.loot.plates)
        {
            var rng=new SimRandom((uint)plan.Seed);
            rng.Seed(4825,rule.id);
            Check(entries.Count(d=>d.artifact?.catalogId==rule.id)==(rng.Ri(100)<rule.chance?1:0),rule.title);
        }
        foreach(var d in entries.Where(d=>d.essential))
        {
            int x=Mathf.FloorToInt(d.position.x/.25f);
            int z=plan.RouteZ(x);
            var point=new Vector3(x+.5f,plan.WalkHeight(x,z)+1,z+.5f)*.25f;
            Check((point-d.position).sqrMagnitude<9,"нет подхода к "+d.Title);
        }
    }

    internal static string Fingerprint(VillagePopulation p)=>string.Join("|",p.assignments.Select(d=>
        $"{d.id}/{d.Part}/{d.lot}/{d.furniture}/{d.carrier}/{d.position:F3}/{d.artifact?.Read(0,false).op}"));
}
