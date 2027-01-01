#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;

public partial class BodyManager
{
    internal void TestBreakFurniture(Transform tr)
    {
        var b=bodies.First(x=>x.go && x.go.transform==tr);
        Array.Clear(b.vox,0,b.vox.Length);
        Reshape(b);
        RefreshFixtureCells();
    }
}

// Для полного маршрута используем только оружие и коллекцию текущей попытки.
internal sealed partial class VillagePopulation
{
    internal void TestPeak(ref int peak,ref int markers)
    {
        peak=Math.Max(peak,shooter.Shots.Effects.cellCount);
        markers=Math.Max(markers,drops.Count(d=>Locate(d,false) && (d.position-hero.pos).sqrMagnitude<=225 &&
            Clear(hero.Bounds.center,d.position)));
    }

    // Сравнение ценности источников при одинаковой деревне. Здесь проверяется
    // состав выдачи. Переходы между дворами и бой не входят в этот замер.
    internal void TestBalance()
    {
        Debug.Log(LootReport());
        foreach(string mode in new[]{"улица","дома","охота"})
        {
            using var p=new VillagePopulation(village,vs);
            p.registry=registry;
            p.library=library;
            p.Configure(config);
            var start=hero.pos;
            var gun=new Shotgun(library,registry);
            int visits=0,dead=0;
            if(mode=="дома")
            {
                var houses=p.assignments.Where(d=>d.furniture.HasValue)
                    .GroupBy(d=>d.lot).OrderBy(g=>g.Min(d=>(d.position-start).sqrMagnitude)).Take(3);
                foreach(var house in houses)
                {
                    foreach(var item in house)p.Apply(item);
                    visits++;
                }
            }
            if(mode=="охота")
            {
                foreach(int minute in new[]{1,3,7,15})
                {
                    p.TimeStep((float)p.clock.Remaining+.01f);
                    var target=p.all.Where(c=>c.Alive).OrderBy(c=>(c.position-start).sqrMagnitude).Take(3).ToList();
                    foreach(var c in target)
                    {
                        int before=p.drops.Count;
                        c.life.Hit(new ActorHit(100000,DamageType.Physical,"Стенд добычи"));
                        if(!c.life.Dead || !p.AwardShard(c.id) || p.AwardShard(c.id))
                            throw new InvalidOperationException($"Начисление за #{c.id}");
                        p.Loot(c);
                        int after=p.drops.Count;
                        p.Loot(c);
                        if(after!=p.drops.Count)throw new InvalidOperationException("Повтор смерти");
                        for(int i=before;i<after;i++)p.Apply(p.drops[i]);
                        dead++;
                    }
                    Debug.Log($"Лут · {minute} мин · живы {p.all.Count(c=>c.Alive)} · осколков {p.RunShards}, пластин {p.RunArtifacts}");
                }
                if(p.clock.cycle!=4 || dead!=12)throw new InvalidOperationException("Циклы охоты");
            }
            int extra=p.RunArtifacts,modules=p.parts.owned.Count,materials=p.parts.bodies.Count-4;
            foreach(var d in p.assignments.Where(d=>d.essential))
            {
                p.Apply(d);
                if(p.parts.CanBreach)break;
            }
            p.Assemble(gun);
            var energy=gun.ContactPreview(1).energy;
            if(energy<=100)throw new InvalidOperationException("Нет проходной сборки");
            var rack=p.loadout.rack;
            int mounted=Enumerable.Range(0,p.RunArtifacts).Count(rack.Mounted);
            for(int side=0;side<2;side++)for(int slot=0;slot<ArtifactRack.Slots;slot++)
                foreach(var node in new[]{GunNode.Receiver,GunNode.Barrel})if(rack.At(node,side,slot)>=0)mounted++;
            Debug.Log($"PASS Л14 · {mode}, дворов {visits}, смертей {dead}, дополнительно пластин {extra}, деталей {modules}, основ {materials}, осколков {p.RunShards}, установлено {mounted}/{p.RunArtifacts}, энергия {energy}");
        }
    }

    Relic loose,extracted;

    // После выхода на улицу стенд ставит героя в свободное место внутри
    // загруженной комнаты. Проверяем доступность назначений, без выдачи через Apply.
    internal void TestNearby()
    {
        var manager=BodyManager.Instance;
        var street=hero.pos;
        bool Approach(Relic item,Vector3 position)
        {
            var c=Vector3Int.FloorToInt(position/vs);
            for(int r=14;r>=0;r--)for(int k=-r;k<=r;k++)
            for(int side=0;side<4;side++)
            {
                int x=c.x+(side<2?k:side==2?r:-r),z=c.z+(side>=2?k:side==0?r:-r);
                var test=new Vector3(x+.5f,item.furniture.HasValue?village.GroundAt(x,z)+1:c.y-1,z+.5f)*vs;
                if(!hero.Fits(test,vs))continue;
                hero.pos=test;
                if(!CanCollect(item))continue;
                Collect(.01f);
                if(item.collected)return true;
            }
            return false;
        }
        bool seen=false;
        foreach(var item in assignments.Where(a=>a.furniture.HasValue).OrderBy(a=>(a.position-street).sqrMagnitude))
        {
            if(!manager.FindFurniture(item.furniture.Value,out var tr) || !tr || !tr.gameObject.activeInHierarchy ||
                !Approach(item,tr.position))continue;
            Debug.Log($"PASS Л14 · двор {item.lot}, {tr.name}, #{item.id} {item.Title}, дальность {Vector3.Distance(hero.pos,item.position):F2} м");
            seen=true;
            break;
        }
        if(!seen)throw new InvalidOperationException("Не найден доступный источник у улицы");
        hero.pos=street;
        // This fixture requires a mutated carrier to test a single shard award.
        float chance=config.mutationChance;
        try{config.mutationChance=1;TimeStep((float)clock.Remaining+.01f);}
        finally{config.mutationChance=chance;}
        // Переносим назначенного носителя на загруженную улицу для контролируемого
        // столкновения. В этом окне у дома на семени 777 может не быть врагов.
        var c=all.Single(x=>x.Alive && x.carriedFind?.Part==GunPart.Mark);
        var mark=c.carriedFind;
        if(c.body==null)
        {
            c.position=street+Vector3.right*7;
            Wake(c);
        }
        if(c.body==null || c.traits.Count==0)throw new InvalidOperationException("Нет носителя после импульса");
        int before=RunShards;
        c.life.Hit(new ActorHit(100000,DamageType.Physical,"Контрольная охота"));
        if(!c.life.Dead)throw new InvalidOperationException("Носитель выжил");
        Death(c);
        if(RunShards!=before+1 || AwardShard(c.id))throw new InvalidOperationException("Повтор осколка");
        if(mark.carrier!=0 || !drops.Contains(mark) || !Approach(mark,mark.position) || !parts.Has(GunPart.Mark))
            throw new InvalidOperationException($"Зарубка · {mark.position} · {hero.pos}");
        Loot(c);
        if(drops.Contains(mark) || Apply(mark))throw new InvalidOperationException("Дубль зарубки");
        Debug.Log($"PASS Л14 · мутация {c.traits[0]}, носитель #{c.id}, {mark.Title}, дальность {Vector3.Distance(hero.pos,mark.position):F2} м, осколков {RunShards}");
    }

    internal void TestFurniture()
    {
        var manager=BodyManager.Instance;
        var original=hero.pos;
        foreach(var f in village.home.items)
        {
            if(!manager.FindFurniture(f.origin,out var tr) || !tr || HasFind(f.origin))continue;
            var item=new Relic{fixedPart=GunPart.Artifact,
                artifact=new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Return)),
                size=f.bounds.size,furniture=f.origin};
            // Ищем позицию игрока, с которой виден настоящий предмет стартового дома.
            var floor=original.y/vs;
            var c=Vector3Int.FloorToInt(tr.position/vs);
            bool found=false;
            for(int x=-14;x<=14 && !found;x++)for(int z=-14;z<=14;z++)
            {
                var test=new Vector3(c.x+x+.5f,floor,c.z+z+.5f)*vs;
                if(!hero.Fits(test,vs))continue;
                hero.pos=test;
                if(CanCollect(item)){found=true;break;}
            }
            if(!found)continue;
            PlaceDrop(item,new Site{lot=0,position=item.position,furniture=f.origin,size=f.bounds.size});
            var previous=tr.position;
            var point=item.position;
            tr.position+=Vector3.up*vs*(item.size.y+4);
            if(!Locate(item) || item.position==point)throw new InvalidOperationException("Сдвиг мебели");
            tr.position=previous;
            for(int i=0;i<2;i++)
            {
                tr.gameObject.SetActive(false);
                if(Locate(item))throw new InvalidOperationException("Выгруженное тело");
                tr.gameObject.SetActive(true);
                if(!CanCollect(item))throw new InvalidOperationException("Возврат источника");
            }
            if(extracted==null)
            {
                Collect(.01f);
                if(!item.collected || HasFind(f.origin))throw new InvalidOperationException("Извлечение");
                extracted=item;
            }
            else loose=item;
            manager.TestBreakFurniture(tr);
            if(loose!=null)return;
        }
        hero.pos=original;
        throw new InvalidOperationException("Не нашлись два доступных предмета");
    }

    internal void TestSources()
    {
        Collect(.01f);
        if(!loose.collected || loose.furniture.HasValue || drops.Contains(loose) || drops.Contains(extracted) ||
            Apply(loose) || Apply(extracted) || loadout.rack.items.Count(a=>a==loose.artifact || a==extracted.artifact)!=2)
            throw new InvalidOperationException($"Разрушение · {loose.id} · {loose.position} · {hero.pos}");
        Debug.Log($"PASS Л09 · физическая мебель, перемещение, два сна, разрушение до и после подбора · #{extracted.id}, #{loose.id}");
        var before=RunArtifacts;
        var gun=shooter.RunGun;
        if(!gun.FireBarrels(3,out _,out _))throw new InvalidOperationException("Дуплет");
        for(int i=0;i<160;i++)drops.Add(new Relic{id=++nextDrop,position=hero.Bounds.center,fixedPart=GunPart.Reload});
        Collect(.01f);
        var fx=shooter.Shots.Effects;
        if(RunArtifacts-before!=160 || fx.cellCount!=fx.cells.Length)throw new InvalidOperationException("Переполнение эффектов");
        Debug.Log($"PASS Л05 · 160 подборов при дуплете · занято {fx.cellCount}/{fx.cells.Length}");
    }

    internal void TestOpenBreach(Vector3 direction,ref int count)
    {
        direction.y=0;
        direction.Normalize();
        var gun=shooter.RunGun;
        var start=hero.Bounds.center/vs;
        var fp=world;
        if(gun.nodes is NodeWeapon nodes)
        {
            var launch=nodes.launch;
            try
            {
                var origin=start;
                nodes.launch=p=>shooter.Shots.LaunchGraph(nodes,p,origin,origin+direction*15);
                foreach(int dy in new[]{-2,4})
                {
                    origin=start+Vector3.up*dy;
                    for(int i=0;i<16;i++)
                    {
                        if(!nodes.Pull())throw new InvalidOperationException("Ствол не готов");
                        for(int j=0;j<12;j++)shooter.Shots.Step(.02f);
                        count++;
                        nodes.Reload();nodes.Step(nodes.Remaining+.01f);
                    }
                }
            }
            finally{nodes.launch=launch;}
            return;
        }
        int depth=0;
        for(int i=0;i<16;i++)
        {
            depth=0;
            for(int t=0;t<42;t++)
            {
                var cell=Vector3Int.FloorToInt(start+direction*t);
                if(fp.g[fp.Idx(cell.x,cell.y,cell.z)]!=0)depth++;
            }
            if(depth==0 && count>0)return;
            gun.Tick(2);
            if(!gun.FireBarrels(2,out _,out var shot))
            {
                gun.Reload();gun.Tick(2);
                if(!gun.FireBarrels(2,out _,out shot))throw new InvalidOperationException("Правый ствол не готов");
            }
            var bullet=shot.round;
            shooter.Shots.Spawn(start,direction*bullet.speed,start+direction*15,bullet);
            for(int n=0;n<12;n++)shooter.Shots.Step(.02f);
            count++;
        }
        throw new InvalidOperationException($"Прорыв · {start}, {direction}, осталось клеток {depth}");
    }
}

public partial class WorldController
{
    // Только для снимка интерфейса. Этот путь не используется в Journey.
    internal void TestLootBench()
    {
        var p=Population;
        foreach(var item in p.assignments) p.Apply(item);
        p.Apply(new VillagePopulation.Relic{fixedPart=GunPart.Reload});
        p.Apply(new VillagePopulation.Relic{fixedPart=GunPart.Shield});
        var acid=library.materials.FindIndex(m=>m.name=="Acid");
        var plate=new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Trail,acid),new GunStep(GunOp.Split,4));
        p.Apply(new VillagePopulation.Relic{fixedPart=GunPart.Artifact,artifact=plate});
        SwitchMenu(MenuPage.Workshop);
        fieldWorkshop.TestInventory();
    }
}

internal sealed partial class FieldWorkshop
{
    internal void CheckBenchInput(int side,int group,bool calculation=false)
    {
        if(index!=side || filter!=group || report!=calculation)
            throw new InvalidOperationException($"Верстак · ствол {index}, группа {filter}, расчёт {report}");
    }

    internal void TestInventory()
    {
        Browse(2);
        selection=Rack.items.Count-1;
        Use(Selected);
        Flip(Selected);
        if(!Rack.Reversed(selection) || Rack.At(GunNode.Barrel,index,0)!=selection ||
            Rack.Step(selection,0).op!=GunOp.Split)throw new InvalidOperationException("Пластина");
        int plate=selection;
        Browse(0);
        Select(entries.Find(e=>e.key==plate));
        Debug.Log($"PASS Л04 · сетка {entries.Count}, установка и переворот");
    }
}
#endif
