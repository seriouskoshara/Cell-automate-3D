using System;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Debug=UnityEngine.Debug;

public static class LootCheck
{
    [MenuItem("Tools/Cell Automate 3D/Проверить находки")]
    public static void Quick()=>Run(3);
    public static void Sweep()
    {
        try{Run(300);if(Application.isBatchMode)EditorApplication.Exit(0);}
        catch(Exception e){Debug.LogException(e);if(Application.isBatchMode)EditorApplication.Exit(1);else throw;}
    }
    static void Run(int count)
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var timer=Stopwatch.StartNew();
        int placed=0,objects=0,people=0,optional=0;
        var settings=new EstateSettings();
        for(int i=0;i<count;i++)
        {
            int seed=777+i/3, percent=new[]{55,15,85}[i%3];
            var cfg=new VillageCatalog{controlStreet=i==0};
            var v=new VillagePlan(catalog,lib,seed,true,percent,6,null,cfg,settings);
            using var p=new VillagePopulation(v,.25f);
            if(i==0)Debug.Log(p.LootReport());
            LootTests.Distribution(v,p);
            var fingerprint=LootTests.Fingerprint(p);
            placed+=p.assignments.Count;
            objects+=p.assignments.Count(d=>d.furniture.HasValue);
            people+=p.assignments.Count(d=>d.carrier>0);
            foreach(var h in v.houses){h.items.Reverse();h.shedItems.Reverse();}
            using var copy=new VillagePopulation(v,.25f);
            if(fingerprint!=LootTests.Fingerprint(copy))
                throw new InvalidOperationException($"Порядок обхода · {seed} · {percent}");
            for(int j=0;j<v.data.loot.items.Length;j++)v.data.loot.items[j].chance=0;
            for(int j=0;j<v.data.loot.plates.Length;j++)v.data.loot.plates[j].chance=0;
            using var minimal=new VillagePopulation(v,.25f);
            LootTests.Distribution(v,minimal);
            foreach(var piece in minimal.assignments.Where(d=>d.essential))minimal.Apply(piece);
            var gun=new Shotgun();
            minimal.Assemble(gun);
            if(gun.ContactPreview(0).energy!=108)throw new InvalidOperationException("Прорыв без необязательных находок");
            v.data.loot.items[0].chance=35;
            using var chance=new VillagePopulation(v,.25f);
            LootTests.Distribution(v,chance);
            if(chance.assignments.Any(d=>d.Part==v.data.loot.items[0].part))optional++;
            if(i%30==29)Debug.Log($"Лут {i+1}/{count} · {timer.ElapsedMilliseconds} мс");
        }
        Debug.Log($"PASS Л13 · карт {count}, находок {placed}, мебель {objects}, носители {people}, при 35% {optional}, {timer.ElapsedMilliseconds} мс");
    }
}
