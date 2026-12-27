using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Проём открыт. Тела и кормушки проверяются по клеткам самой процедуры застройки.
    internal void CheckPaths(VillagePopulation registry)
    {
        var cells=new byte[256*80];
        var seen=new HashSet<(Shelter,Species,int,int,bool,bool)>();
        foreach(var c in registry.all)
        {
            var pen=c.pen;
            if(pen==null) continue;
            int width=(int)c.diameter,height=(int)c.height;
            if(!seen.Add((pen.kind,c.kind,width,height,pen.PrivatelyTethered,pen.across.x+pen.across.z<0))) continue;
            int half=width/2;
            var p=plots[c.lot];
            var r=pen.bounds;
            bool Free(int x,int z)
            {
                for(int dz=-half;dz<=half;dz++)
                for(int dx=-half;dx<=half;dx++)
                {
                    if(z+dz<0) continue;
                    for(int y=1;y<=height;y++) cells[(Ground+y)*256]=0;
                    var point=pen.Point(x+dx,z+dz);
                    if(!StockYard(p,p.Local(point.x,point.z),cells,0)) return false;
                    for(int y=1;y<=height;y++) if(cells[(Ground+y)*256]!=0) return false;
                }
                return true;
            }
            if(width>HouseFurniture.WicketWidth || height>HouseFurniture.WicketHeight)
                throw new InvalidOperationException("Размер створки "+c.kind);
            for(int z=0;z<=r.height-pen.roofDepth+1;z++)
                if(!Free(pen.Half,z)) throw new InvalidOperationException($"Нет прогона {pen.kind}, глубина {z}, ширина {width}");
            for(int j=0;j<pen.group.Length;j++)
            {
                if(pen.group[j]!=c.kind) continue;
                var diff=pen.Place(j)-pen.origin;
                int x=(int)Vector3.Dot(diff,pen.across),z=(int)Vector3.Dot(diff,pen.inward);
                for(int u=Math.Min(x,pen.Half);u<=Math.Max(x,pen.Half);u++)
                    if(!Free(u,z)) throw new InvalidOperationException($"Перекрыто место {pen.kind} {j} в {u}/{z}");
            }
        }
    }

    internal int CheckStock()
    {
        int count=0, gates=0;
        var places=new HashSet<Vector3Int>();
        foreach(var p in plots)
        {
            var farm=p.farm;
            if((farm.people>0)!=(p.house.condition==HousePlan.Condition.InUse) || farm.people>2)
                throw new InvalidOperationException("Состав двора "+farm.lot);
            foreach(var pen in farm.pens)
            {
                if(!pen.Disused) gates++;
                if(!pen.Disused && farm.people==0 || pen.group.Length>pen.capacity)
                    throw new InvalidOperationException("Вместимость "+farm.lot);
                var r=pen.bounds;
                foreach(var other in farm.pens)
                    if(other!=pen && other.bounds.Overlaps(r)) throw new InvalidOperationException("Пересечение");
                for(int s=p.start+r.xMin;s<p.start+r.xMax;s++)
                    if(r.yMax>=p.Offset(s)+p.Back(s)) throw new InvalidOperationException("Межа");
                for(int j=0;j<pen.group.Length;j++)
                {
                    var q=pen.Place(j);
                    if(!places.Add(q) || !r.Contains(p.Local(q.x,q.z)))
                        throw new InvalidOperationException("Повторное место");
                    count++;
                }
            }
        }
        if(!after && stockGates.Count!=gates) throw new InvalidOperationException("Калитки загона");
        if(count>requested || count<requested && refusals.Count==0)
            throw new InvalidOperationException("Заявки хозяйств");
        return count;
    }
}

public static class StockTests
{
    // Отдельный долгий прогон без генерации всех колонок.
    public static void Batch()
    {
#if UNITY_EDITOR
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var sample=new VillagePlan(catalog,lib,777,true,55);
        var report=new System.Text.StringBuilder();
        RunTests.CheckRun(sample,lib,report);
        Debug.Log(report.ToString());
        foreach(float chance in new[]{.05f,.20f})
        foreach(float growth in new[]{0f,.05f})
        {
            using var pop=new VillagePopulation(sample,.25f);
            pop.Configure(new EvolutionSettings {division=chance, perLevel=growth});
            double peak=0;
            int first=pop.all.Count;
            foreach(int minutes in new[]{63,127})
            {
                pop.clock.Advance(60*minutes-pop.clock.elapsed,n=>
                {
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    pop.Mutate(n);
                    peak=Math.Max(peak,timer.Elapsed.TotalMilliseconds);
                });
                int generation=0;
                foreach(var c in pop.all) generation=Math.Max(generation,c.generation);
                Debug.Log($"LONG {minutes} min, p={chance}, add={growth}, {pop.clock.cycle} cycles, {first} → {pop.all.Count}, generation={generation}, peak={peak:F2} ms, heap={GC.GetTotalMemory(false)/1048576} MiB");
            }
        }
        foreach(int percent in new[]{15,55,85})
        {
            int wanted=0,placed=0,people=0,dogs=0,total=0,outside=0;
            for(int seed=777;seed<877;seed++)
            {
                var village=new VillagePlan(catalog,lib,seed,false,percent);
                placed+=village.CheckStock();
                wanted+=village.requested;
                people+=village.residents;
                using var population=new VillagePopulation(village,.25f);
                RunTests.Census(village,population);
                village.CheckPaths(population);
                var after=new VillagePlan(catalog,lib,seed,true,percent);
                using var game=new VillagePopulation(after,.25f);
                RunTests.Census(after,game);
                foreach(var c in population.all)
                {
                    bool inside=after.InZone(c.position/.25f);
                    if(!inside) outside++;
                    var actual=game.all.Find(a=>a.id==c.id);
                    if(inside!=(actual!=null) || inside && (actual.position!=c.position || actual.kind!=c.kind ||
                       actual.spouse!=c.spouse || actual.owner!=c.owner || actual.lot!=c.lot))
                        throw new InvalidOperationException($"Отбор на границе {seed}, ID {c.id}");
                }
                total+=game.all.Count;
                dogs+=game.all.FindAll(c=>c.kind==Species.Dog).Count;
                if(seed==777) Debug.Log($"SEED {percent}%, people={after.residents}, enemies={game.all.Count}, dogs={dogs}, rifles={game.rifles.Count}, radius={after.outerRadius}");
            }
            Debug.Log($"STOCK 100 × {percent}%: жителей {people}, размещено {placed}/{wanted}, собак {dogs}, врагов {total}, за стеной {outside}");
        }
#endif
    }
}
