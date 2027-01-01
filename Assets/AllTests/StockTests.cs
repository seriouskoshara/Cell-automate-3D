using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Проём открыт. Тела и кормушки проверяются по клеткам самой процедуры застройки.
    internal void CheckPaths(VillagePopulation registry)
    {
        var cells=new byte[256*VoxelWorld.MapHeight];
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
            int floor=pen.origin.y-1;
            bool Free(int x,int z)
            {
                for(int dz=-half;dz<=half;dz++)
                for(int dx=-half;dx<=half;dx++)
                {
                    if(z+dz<0) continue;
                    for(int y=1;y<=height;y++) cells[(floor+y)*256]=0;
                    var point=pen.Point(x+dx,z+dz);
                    if(!StockYard(p,p.Local(point.x,point.z),cells,floor<<8)) return false;
                    for(int y=1;y<=height;y++) if(cells[(floor+y)*256]!=0) return false;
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
            if((farm.people>0)!=(p.house.condition==HousePlan.Condition.InUse))
                throw new InvalidOperationException("Состав двора "+farm.lot);
            for(int i=0;i<farm.people;i++)
            {
                var cell=farm.homeCells[i];
                var local=p.house.Local(cell);
                if(local.y!=1 || !p.house.FitsResident(local.x,local.z))
                    throw new InvalidOperationException("Недоступное место жильца "+farm.lot);
                for(int j=0;j<i;j++)
                {
                    var delta=cell-farm.homeCells[j];
                    if(Math.Abs(delta.x)<7 && Math.Abs(delta.z)<7)
                        throw new InvalidOperationException("Пересечение мест жильцов "+farm.lot);
                }
            }
            foreach(var pen in farm.pens)
            {
                if(!pen.Disused) gates++;
                if(!pen.Disused && farm.people==0 || pen.group.Length>pen.capacity)
                    throw new InvalidOperationException("Вместимость "+farm.lot);
                var r=pen.bounds;
                foreach(var q in new[]{pen.origin,pen.Gate,pen.Point(r.width-1,0),
                    pen.Point(0,r.height-1),pen.Point(r.width-1,r.height-1)})
                    if(GroundAt(q.x,q.z)+1!=q.y)
                        throw new InvalidOperationException($"Перепад пола загона {farm.lot} {q}");
                foreach(var other in farm.pens)
                    if(other!=pen && other.bounds.Overlaps(r)) throw new InvalidOperationException("Пересечение");
                for(int s=p.start+r.xMin;s<p.start+r.xMax;s++)
                    if(r.yMax>=p.Offset(s)+p.Back(s)) throw new InvalidOperationException("Межа");
                for(int j=0;j<pen.group.Length;j++)
                {
                    var q=pen.Place(j);
                    if(GroundAt(q.x,q.z)+1!=q.y)
                        throw new InvalidOperationException($"Нет опоры под животным {farm.lot} {q}");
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
            pop.Configure(new EvolutionSettings {mutationChance=1,division=chance, perLevel=growth});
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
                var panel=new VillagePopulation.Inspector(pop,false,false);
                var steps=new List<StatStep>();
                var watch=new System.Diagnostics.Stopwatch();
                var timings=new double[100];
                var listTimes=new double[100];
                for(int i=-1;i<timings.Length;i++)
                {
                    watch.Restart();
                    pop.Explain(pop.all[Math.Max(i,0)%pop.all.Count],steps);
                    if(i>=0) timings[i]=watch.Elapsed.TotalMilliseconds;
                    watch.Restart();
                    panel.Refresh("",0);
                    if(i>=0) listTimes[i]=watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(timings);Array.Sort(listTimes);
                Debug.Log($"PROFILE p95 {minutes} min, p={chance}, add={growth}, record={timings[94]:F4} ms, list={listTimes[94]:F3} ms, active={pop.active.Count}, archived={pop.archive.Count}");
                Debug.Log($"LONG {minutes} min, p={chance}, add={growth}, {pop.clock.cycle} cycles, {first} → {pop.all.Count}, generation={generation}, peak={peak:F2} ms, heap={GC.GetTotalMemory(false)/1048576} MiB");
            }
        }
        foreach(int percent in new[]{15,55,85})
        {
            int wanted=0,placed=0,people=0,dogs=0,total=0,outside=0,large=0,largest=0;
            int bedding=0,missing=0,parents=0;
            for(int seed=777;seed<877;seed++)
            {
                var village=new VillagePlan(catalog,lib,seed,false,percent);
                placed+=village.CheckStock();
                wanted+=village.requested;
                people+=village.residents;
                foreach(var farm in village.farms)
                {
                    if(farm.people>2) large++;
                    if(farm.people>1 && !farm.pair) parents++;
                    var home=village.yards[farm.lot];
                    bedding+=home.bedding.Count;
                    missing+=Math.Max(0,home.people-home.beds-home.bedding.Count);
                    largest=Math.Max(largest,farm.people);
                }
                using var population=new VillagePopulation(village,.25f);
                RunTests.Census(village,population);
                village.CheckPaths(population);
                var after=new VillagePlan(catalog,lib,seed,true,percent);
                using var game=new VillagePopulation(after,.25f);
                RunTests.Census(after,game);
                if(village.yards.Count!=after.yards.Count || population.groups.Count!=game.groups.Count ||
                    population.tools.Count!=game.tools.Count || population.ties.Count!=game.ties.Count)
                    throw new InvalidOperationException($"Разные планы {seed}/{percent}");
                foreach(var yard in village.yards)
                {
                    var other=after.yards[yard.lot];
                    if(yard.gate!=other.gate || yard.history!=other.history || yard.place?.Top!=other.place?.Top)
                        throw new InvalidOperationException($"Изменился двор {seed}/{percent}/{yard.lot}");
                }
                var ids=new HashSet<int>();
                foreach(var item in population.tools)
                    if(!ids.Add(item.id) || !game.tools.Exists(a=>a.id==item.id && a.origin==item.origin))
                        throw new InvalidOperationException($"Предмет {item.id} в {seed}/{percent}");
                ids.Clear();
                foreach(var c in population.all)
                {
                    if(!ids.Add(c.id)) throw new InvalidOperationException($"Повтор тела {c.id} в {seed}/{percent}");
                    bool inside=after.InZone(c.position/.25f);
                    if(!inside) outside++;
                    var actual=game.all.Find(a=>a.id==c.id);
                    if(inside!=(actual!=null) || inside && (actual.position!=c.position || actual.kind!=c.kind ||
                       actual.spouse!=c.spouse || actual.owner!=c.owner || actual.lot!=c.lot ||
                       actual.name!=c.name || actual.tool?.id!=c.tool?.id || actual.activity!=c.activity ||
                       actual.resident?.role!=c.resident?.role || actual.alcohol!=c.alcohol ||
                       actual.company!=c.company || actual.visiting!=c.visiting))
                        throw new InvalidOperationException($"Отбор на границе {seed}, ID {c.id}");
                }
                total+=game.all.Count;
                dogs+=game.all.FindAll(c=>c.kind==Species.Dog).Count;
                if(seed==777) Debug.Log($"SEED {percent}%, people={after.residents}, enemies={game.all.Count}, dogs={dogs}, rifles={game.rifles.Count}, radius={after.outerRadius}");
            }
            if(large==0) throw new InvalidOperationException("Нет дворов с тремя и более жильцами");
            Debug.Log($"STOCK 100 × {percent}%: жителей {people}, дворов 3+ {large}, максимум {largest}, размещено {placed}/{wanted}, собак {dogs}, врагов {total}, за стеной {outside}");
            Debug.Log($"YARDS {percent}%: два поколения без пары {parents}, ночных мест на полу {bedding}, не хватило {missing}");
        }
#endif
    }
}
