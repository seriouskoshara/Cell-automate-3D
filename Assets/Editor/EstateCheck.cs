using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using Debug=UnityEngine.Debug;
using C=HousePlan.Condition;

public static class EstateCheck
{
    [MenuItem("Tools/Cell Automate 3D/Проверить хозяйства")]
    public static void Batch()=>Run(120,3);
    public static void Sweep()=>Run(10000,300);
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Run(int houses,int villages)
    {
        var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var settings=new EstateSettings();
        var report=new System.Text.StringBuilder();
        EstateTests.Run(report,lib);
        Debug.Log(report.ToString());
        var tall=new EstateSettings{architecture=EstateType.Tower};
        Check(HouseWorld.StandError(128,64,128,tall)!=null&&
              HouseWorld.StandError(128,82,128,tall)==null&&
              HouseWorld.StandError(128,64,128,settings)==null,"ГХ высота стенда");
        var timer=Stopwatch.StartNew();
        var signatures=new HashSet<string>();
        var props=new HashSet<(BlockModel.HouseRole,int)>();
        var library=HouseFurniture.Utensils();
        var recipes=library.Where(m=>m.houseRole>=BlockModel.HouseRole.TeaThings&&m.houseRole<BlockModel.HouseRole.BedroomStorage)
            .GroupBy(m=>m.furnishing.purpose).ToDictionary(g=>g.Key,g=>g.ToArray());
        var observed=new HashSet<string>();
        var shapes=new HashSet<string>();
        var painted=new HashSet<string>();
        foreach(var m in library){
            var voxels=m.blocks.OrderBy(b=>b.min.x).ThenBy(b=>b.min.y).ThenBy(b=>b.min.z);
            string coords=string.Join(",",voxels.Select(b=>(int)b.min.x+32*(int)b.min.y+1024*(int)b.min.z));
            shapes.Add(coords);
            painted.Add(coords+"|"+string.Join(",",voxels.Select(b=>b.houseFinish+64*b.materialId)));
        }
        Debug.Log($"ГХ каталог · {library.Length} моделей, {shapes.Count} форм, {painted.Count} с учётом отделки, {recipes.Count} комплектов");
        Check(painted.Count==library.Length,"Одинаковые модели в каталоге");
        int warnings=0,beds=0,scenes=0,failed=0,privies=0,cellars=0,occupied=0;
        for(int i=0;i<houses;i++){
            int seed=777+i;
            settings.architecture=(EstateType)(1+i%12);
            settings.era=i%7==0?i%5:4;
            try{
            var p=new EstatePlan(seed,i,settings,C.InUse,(HousePlan.Household)(i%5));
            signatures.Add(p.type+" "+p.width+" "+p.depth+" "+p.roof+" "+p.rooms.Count);
            if(i>=houses/2 && houses>1000)continue;
            var h=new HousePlan(catalog,p,new Vector3Int(300,32,300),i/12%4);
            var point=h.layout.Target(HousePlan.Room.Bedroom);
            Check(h.FitsResident(point.x,point.y),$"ГХ спальня {seed} {p.Title} {point}");
            Check(h.bed!=default,$"ГХ кровать {seed} {p.Title}");
            Check(h.items.Any(t=>t.role==BlockModel.HouseRole.Table),$"ГХ стол {seed}");
            Check(h.anchor+h.across*7==h.World(p.Front.at.x-h.X,1,-h.Z),"Косяк");
            Check(h.otherDoors.Count==p.openings.Count(o=>o.leaf)-1,"Двери");
            Check(p.rooms.All(r=>r.Area>0)&&h.layout.insideArea>0,"Метраж");
            foreach(var item in h.items){
                if(item.model.furnishing.since>p.era)
                    throw new InvalidOperationException($"ГХ период {seed} · {item.model.name}");
                if(item.model.furnishing.support!=BlockModel.Furnishing.Support.Surface)continue;
                foreach(var block in item.model.blocks){
                    if(block.min.y!=0)continue;
                    var contact=h.Local(item.World(Vector3Int.RoundToInt(block.min)))-Vector3Int.up;
                    if(!h.Occupied(contact.x,contact.y,contact.z))
                        throw new InvalidOperationException($"Нет опоры · {seed} {item.model.name} {contact}");
                }
            }
            CheckWalk(h,0);
            if(p.Double)CheckWalk(h,1);
            beds+=h.items.Count(t=>t.role==BlockModel.HouseRole.Bed);scenes+=h.scenes.Count;
            }catch(Exception e){if(++failed<=8)Debug.LogWarning("ГХ тест "+seed+" "+e);}
            if(i%1000==999)Debug.Log($"ГХ собрано {i+1} домов, {timer.ElapsedMilliseconds} мс");
        }
        Debug.Log($"ГХ планы {houses}, вариантов {signatures.Count}, кроватей {beds}, композиций {scenes}, {timer.ElapsedMilliseconds} мс");
        settings.architecture=EstateType.Auto;settings.era=4;
        long worst=0;
        for(int i=0;i<villages;i++){
            int seed=777+i/3,percent=new[]{55,15,85}[i%3];
            var cfg=new VillageCatalog{controlStreet=i==0};
            long t=timer.ElapsedMilliseconds;
            var v=new VillagePlan(catalog,lib,seed,i%2==0,percent,6,null,cfg,settings);
            worst=Math.Max(worst,timer.ElapsedMilliseconds-t);
            Check(v.home.bed!=default&&v.impact==v.home.bed&&v.houses.Length==60,"Старт");
            foreach(var h in v.houses){
                var p=h.estate;
                foreach(var item in h.items.Concat(h.shedItems))
                    if(item.role>=BlockModel.HouseRole.Cup)props.Add((item.role,item.variant));
                foreach(var scene in h.scenes){
                    if(!recipes.TryGetValue(scene.title,out var recipe))continue;
                    observed.Add(scene.title);
                    foreach(var part in recipe)
                        Check(h.items.Any(it=>it.model==part),$"Неполная композиция {scene.title} · {part.name}");
                }
                Check(p.people==v.farms[p.address].people,$"Перепись {seed} {p.address} {p.people}");
                if(h.condition!=C.Vacant){
                    var lot=v.InspectEstate(p.address);
                    if(p.occupied){
                        occupied++;
                        int n=lot.buildings.Count(b=>b.kind==VillagePlan.ServiceKind.Privy);
                        if(n!=1)p.issues.Add($"Уборных {n}");
                        privies+=n;
                        cellars+=lot.buildings.Count(b=>b.kind==VillagePlan.ServiceKind.Cellar);
                    }
                    var areas=new List<RectInt>{lot.home,lot.shed,lot.wood,new RectInt(lot.well.x-8,lot.well.y-8,17,17)};
                    if(lot.bath.width>0)areas.Add(lot.bath);
                    areas.AddRange(lot.buildings.Select(b=>b.rect));
                    areas.AddRange(lot.pens.Select(b=>b.bounds));
                    for(int j=1;j<areas.Count;j++)for(int k=0;k<j;k++)
                        if(areas[j].Overlaps(areas[k]))p.issues.Add($"Наложение {j}/{k} {areas[j]} {areas[k]}");
                }
                if(p.issues.Count!=0){
                    if(warnings<32)Debug.LogWarning($"ГХ {seed} {p.address}: {string.Join(", ",p.issues)}");
                    warnings++;
                }
                if(p.occupied)Check(h.bed!=default,$"Жильё {seed} {p.address}");
            }
            if(i==0){
                foreach(int lot in new[]{1,8,11})foreach(int mode in new[]{0,1,4,5}){
                    var tex=EstatePreview.Draw(v,lot,mode,true,28);
                    File.WriteAllBytes($"Library/GH-{lot}-{mode}.png",tex.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            if(i<3||i%30==0){
                var pop=new VillagePopulation(v,.25f);
                RunTests.Census(v,pop);
                var g=new ColumnGenerator(seed,256,new GenSettings(),lib,v);
                if(i==0)VillageTests.CheckYardBuildings(lib,v,g);
                var c=new WorldColumn(16);
                foreach(var h in v.houses){
                    c.Reset(h.center.x>>4,h.center.z>>4);g.Fill(c);
                    byte[] copy=(byte[])c.ids.Clone();g.Fill(c);
                    Check(copy.SequenceEqual(c.ids),"Порядок колонок");
                    if(h.shedItems.Count>0){
                        var used=new HashSet<Vector3Int>();
                        foreach(var item in h.shedItems)foreach(var block in item.model.blocks){
                            var at=item.World(Vector3Int.RoundToInt(block.min));
                            Check(used.Add(at),$"Сарай {h.estate.address} · предметы пересекаются {at}");
                            if(c.x!=at.x>>4||c.z!=at.z>>4){
                                c.Reset(at.x>>4,at.z>>4);g.Fill(c);
                            }
                            int k=(at.y<<8)+16*(at.z&15)+(at.x&15);
                            if(item.bounds.yMin<VillagePlan.Ground&&block.min.y==0&&c.ids[k-256]==0)
                                throw new InvalidOperationException($"Погреб {h.estate.address} · нет опоры под {item.model.name} {at}");
                            if(c.ids[k]!=0)throw new InvalidOperationException(
                                $"Сарай {h.estate.address} · {item.model.name} в {lib.materials[c.ids[k]].name} {at}, границы {item.bounds}");
                        }
                    }
                }
            }
            if((i+1)%10==0)Debug.Log($"ГХ деревень {i+1}, {timer.ElapsedMilliseconds} мс");
        }
        Debug.Log($"ГХ дворы · жилых {occupied}, уборных {privies}, погребов {cellars}");
        Debug.Log($"ГХ комплекты · размещено {observed.Count}/{recipes.Count}");
        if(villages>=300)Check(observed.Count==recipes.Count,"Не встречались "+string.Join(", ",recipes.Keys.Except(observed)));
        var missed=library.Where(m=>!props.Contains((m.houseRole,m.houseVariant))).Select(m=>m.name);
        Debug.Log($"ГХ утварь · размещено {props.Count}/{library.Length} вариантов. Пропущены {string.Join(", ",missed.Take(24))}");
        if(villages>=300)Check(!missed.Any(),"Есть невостребованные модели");
        Check(failed==0&&warnings==0,$"ГХ отказов {failed}, предупреждений {warnings}");
        Debug.Log($"ГХ OK. Деревень {villages}, предупреждений {warnings}, максимум {worst} мс, всего {timer.ElapsedMilliseconds} мс");
    }
    static void CheckWalk(HousePlan h,int floor)
    {
        var p=h.estate;
        int w=p.width,d=p.depth,level=floor*EstatePlan.Storey;
        var seen=new bool[w*d];var blocked=new int[w*d];
        for(int z=0;z<d;z++)
        for(int x=0;x<w;x++){
            bool solid=h.At(x-h.X,level,z-h.Z)==0;
            for(int y=1;!solid&&y<=16;y++)solid=h.Occupied(x-h.X,level+y,z-h.Z);
            if(solid)for(int a=Math.Max(0,x-3);a<=Math.Min(w-1,x+3);a++)
                for(int b=Math.Max(0,z-3);b<=Math.Min(d-1,z+3);b++)blocked[b*w+a]=1;
        }
        var q=new Queue<int>();
        void Visit(int index){
            if(index<0||index>=seen.Length||seen[index]||blocked[index]!=0)return;
            seen[index]=true;q.Enqueue(index);
        }
        int stair=(floor==0?p.stairs.y-5:p.stairs.yMax+4)*w+p.stairs.x+5;
        if(floor==0){
            foreach(var op in p.openings)
                if(op.b==null&&op.leaf)Visit(op.at.y*w+op.at.x);
        }else Visit(stair);
        while(q.Count>0){
            int k=q.Dequeue();
            if(k%w!=0)Visit(k-1);
            if(k%w!=w-1)Visit(k+1);
            Visit(k-w);Visit(k+w);
        }
        if(p.Double)Check(seen[stair],$"Лестница {h.seed} {floor}");
        foreach(var r in p.rooms)if(r.floor==floor)
            Check(seen[r.target.x+w*r.target.y],$"Проход {h.seed} {p.Title} {r.title} {r.target}");
    }
}
