using System;
using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;

internal sealed partial class VillagePopulation
{
    // План существует и для выгруженных колонок. Источник не меняется вместе с Transform.
    internal readonly List<Relic> assignments=new();
    int nextDrop;
    readonly Dictionary<Vector3Int,Relic> fixtures=new();
    readonly HashSet<int> lootDeaths=new();

    internal sealed partial class Creature
    {
        internal Relic carriedFind;
    }

    sealed class Site
    {
        internal int lot;
        internal Role role;
        internal HousePlan.Room room;
        internal bool hunter,workshop,used;
        internal Vector3 position;
        internal Vector3Int? furniture;
        internal Vector3 size;
        internal int Weight(LootCatalog.Unique rule,LootCatalog catalog)
        {
            if(used)return 0;
            int w=furniture.HasValue?3:1;
            if(role!=Role.None && rule.prefer==role)w+=rule.weight;
            if(rule.part is GunPart.Scope or GunPart.LongScope)
            {
                if(hunter)w+=catalog.hunterWeight;
                if(room==HousePlan.Room.Bedroom)w+=2;
            }
            if(workshop && rule.part is GunPart.Stock or GunPart.Damper)w+=catalog.workshopWeight;
            return w;
        }
    }

    static bool ReachableRoom(HousePlan h,HousePlan.Item item)
    {
        var estate=h.estate;
        if(estate==null)return true;
        var local=h.Local(Vector3Int.FloorToInt(item.bounds.center));
        int floor=local.y/EstatePlan.Storey;
        if(floor>0 && (!estate.Double || estate.stairs.width==0))return false;
        var room=estate.At(local.x+h.X,local.z+h.Z,floor);
        if(room==null)return false;
        var rooms=new HashSet<EstatePlan.Space>{room};
        bool changed;
        do
        {
            changed=false;
            foreach(var op in estate.openings)
            {
                if(op.window || op.boarded)continue;
                if(op.b==null){if(rooms.Contains(op.a))return true;continue;}
                if(rooms.Contains(op.a))changed|=rooms.Add(op.b);
                if(rooms.Contains(op.b))changed|=rooms.Add(op.a);
            }
        }while(changed);
        if(floor==0)return false;
        foreach(var r in rooms)if(r.rect.Overlaps(estate.stairs))return true;
        return false;
    }

    internal string LootReport()
    {
        var counts=new Dictionary<string,int>();
        var sites=FindSites(reason=>counts[reason]=counts.GetValueOrDefault(reason)+1);
        var log=new System.Text.StringBuilder($"Лут · {village.Seed}, кандидатов {sites.Count}\n");
        foreach(var pair in counts)log.AppendLine($"{pair.Key} · {pair.Value}");
        foreach(var d in assignments)
            log.AppendLine($"#{d.id} {d.Title} · двор {d.lot} · "+(d.carrier!=0 ? $"носитель #{d.carrier}" :
                d.furniture.HasValue ? $"мебель {d.furniture}" : $"точка {d.position/vs}"));
        return log.ToString();
    }

    List<Site> FindSites(Action<string> skip=null)
    {
        var sites=new List<Site>();
        var hunters=new HashSet<int>();
        foreach(var c in all)if(c.Person && c.resident?.role=="role.hunter")hunters.Add(c.lot);
        for(int i=1;i<village.houses.Length;i++)
        {
            var h=village.houses[i];
            if(Array.IndexOf(village.data.closedGates,i)>=0 || !village.InZone(h.entry))
            {skip?.Invoke("Закрытая калитка или двор вне зоны");continue;}
            bool shop=h.household==HousePlan.Household.Workshop || h.estate?.pattern==3;
            var street=village.StreetPoint(h);
            if(village.InZone(street))sites.Add(new Site{lot=i,position=(street+new Vector3(.5f,2.5f,.5f))*vs});
            if(!h.HasRoof){skip?.Invoke("Нет крыши");continue;}
            void Add(List<HousePlan.Item> items,bool shed)
            {
                foreach(var it in items)
                {
                    if(it.role is not (Role.Clock or Role.Cupboard or Role.Crate or Role.Tools or Role.Stand or
                        Role.Radio or Role.Chest or Role.Vice or Role.Grinder or Role.Tackle or Role.Sewing or
                        Role.TV or Role.ToolShelf or Role.Phone or Role.Kettle or Role.Fridge or Role.Stove))continue;
                    if(!village.InZone(it.bounds.min)||!village.InZone(it.bounds.max) ||
                        !shed && !ReachableRoom(h,it)){skip?.Invoke("За оболочкой или нет прохода");continue;}
                    // Вещи на столе не требуют свободной клетки под самой столешницей.
                    var top=it.bounds.center+Vector3.up*(it.bounds.size.y*.5f+.75f);
                    var local=h.Local(Vector3Int.FloorToInt(top));
                    if(!shed && (Math.Abs(local.x)>h.X || Math.Abs(local.z)>h.Z ||
                        (uint)local.y>=h.Layers || h.Occupied(local.x,local.y,local.z)))
                    {skip?.Invoke("Занята точка над предметом");continue;}
                    sites.Add(new Site{lot=i,role=it.role,room=it.room,hunter=hunters.Contains(i),
                        workshop=shop,furniture=it.origin,position=top*vs,size=it.bounds.size});
                }
            }
            Add(h.items,false);
            Add(h.shedItems,true);
        }
        // Стабильный порядок даже при другой очередности установки объектов.
        sites.Sort((a,b)=>{
            int n=a.lot.CompareTo(b.lot);if(n!=0)return n;
            n=a.position.x.CompareTo(b.position.x);if(n!=0)return n;
            n=a.position.z.CompareTo(b.position.z);if(n!=0)return n;
            return a.position.y.CompareTo(b.position.y);
        });
        return sites;
    }

    void PlaceDrop(Relic item,Site site=null,Creature carrier=null)
    {
        item.id=++nextDrop;
        if(site!=null)
        {
            site.used=true;
            item.lot=site.lot;
            item.position=site.position;
            item.furniture=site.furniture;
            item.size=site.size;
            if(site.furniture.HasValue)fixtures.Add(site.furniture.Value,item);
        }
        if(carrier!=null)
        {
            item.lot=carrier.lot;
            item.position=carrier.position;
            item.carrier=carrier.id;
            carrier.carriedFind=item;
        }
        else drops.Add(item);
        assignments.Add(item);
    }

    internal bool HasFind(Vector3Int origin)=>fixtures.ContainsKey(origin);

    internal void FurnitureMissing(Vector3Int origin)
    {
        if(!fixtures.TryGetValue(origin,out var item))return;
        fixtures.Remove(origin);
        item.furniture=null;
        var street=village.StreetPoint(village.houses[item.lot]);
        item.position=(street+new Vector3(.5f,2.5f,.5f))*vs;
    }

    // Уничтоженный предмет мог оставить обломок на месте находки. Ищем рядом
    // свободную клетку в той же колонке по высоте. Спящие тела сюда не попадают.
    bool ReleaseFurniture(Relic item)
    {
        var cell=Vector3Int.FloorToInt(item.position/vs);
        if(!world.In(cell.x,cell.y,cell.z))return false;
        if(!world.chunkLoaded[world.ChunkOf(world.Idx(cell.x,cell.y,cell.z))])return false;
        for(int dy=0;dy<=6;dy++)
        {
            var p=cell+Vector3Int.up*dy;
            if(!world.In(p.x,p.y,p.z))break;
            int i=world.Idx(p.x,p.y,p.z);
            if(!world.chunkLoaded[world.ChunkOf(i)] || world.PaneAt(i) || registry.Walkable(world.g[i]))break;
            if(BodyManager.IsBodyCell(p.x,p.y,p.z))continue;
            item.position=(p+Vector3.one*.5f)*vs;
            break;
        }
        fixtures.Remove(item.furniture.Value);
        item.furniture=null;
        return true;
    }

    bool Locate(Relic item,bool release=true)
    {
        if(!item.furniture.HasValue)return true;
        var manager=BodyManager.Instance;
        if(!manager || !manager.FindFurniture(item.furniture.Value,out var body))return false;
        if(!body)return release && ReleaseFurniture(item);
        if(!body.gameObject.activeInHierarchy)return false;
        var local=body.InverseTransformPoint(hero.Bounds.center)/vs;
        Vector3 half=item.size*.5f;
        var nearest=Vector3.Min(half,Vector3.Max(local,-half));
        Vector3 direction=(local-nearest).normalized;
        item.position=body.TransformPoint((nearest+direction*Mathf.Min(1.35f,(local-nearest).magnitude))*vs);
        return true;
    }

    void ReleaseFind(Creature c)
    {
        var item=c.carriedFind;
        if(item==null)return;
        c.carriedFind=null;
        if(item.Part==GunPart.Fork)
        {
            Creature survivor=null;
            foreach(var other in all)
                if(other!=c && other.root==c.root && other.Alive &&
                    (survivor==null || survivor.id>other.id))survivor=other;
            if(survivor!=null)
            {
                survivor.carriedFind=item;
                item.carrier=survivor.id;
                return;
            }
        }
        item.carrier=0;
        item.position=c.position+Vector3.up*vs;
        drops.Add(item);
    }

    void Components()
    {
        var sites=FindSites();
        var catalog=village.data.loot;
        var rng=new SimRandom((uint)village.Seed);
        var chosen=new List<LootCatalog.Unique>();
        foreach(var rule in catalog.items)
        {
            rng.Seed(4821,(int)rule.part);
            if(rng.Ri(100)<rule.chance)chosen.Add(rule);
        }

        // Резервируем один маршрут вдоль главного проезда. Каждая точка доступна с оси
        // дороги. Не требуется стрелять, ждать митоза или заходить в конкретный двор.
        var start=village.StreetPoint(village.home);
        int next=start.x;
        Site Road(int i)
        {
            rng.Seed(4822,i);
            next+=42+rng.Ri(40);
            int side=(rng.Ri(2)*2-1)*(2+rng.Ri(5));
            int z=village.RouteZ(next)+side;
            var cell=new Vector3(next+.5f,0,z+.5f);
            if(!village.InZone(cell))throw new InvalidOperationException($"Лут · {village.Seed} · путь вне оболочки {cell}");
            cell.y=village.WalkHeight(next,z)+2.5f;
            return new Site{lot=0,position=cell*vs};
        }
        void Required(GunPart part,int i)=>PlaceDrop(new Relic{fixedPart=part,slot=part==GunPart.Slot,
            component=true,essential=true},Road(i));
        Required(GunPart.Slot,0);
        Required(GunPart.Power,1);
        Required(GunPart.Power,2);
        if(chosen.Exists(r=>r.part==GunPart.Blast))Required(GunPart.Blast,3);
        Required(GunPart.Power,4);
        var usedLots=new HashSet<int>();
        var people=all.FindAll(c=>c.Person && c.lot>0);
        people.Sort((a,b)=>a.id.CompareTo(b.id));
        int fallback=5;
        Site DrawSite(LootCatalog.Unique rule)
        {
            // Сначала выбираем среди ещё не занятых хозяйств, затем разрешаем повтор двора.
            int sum=0;
            foreach(var s in sites)if(!usedLots.Contains(s.lot))sum+=s.Weight(rule,catalog);
            bool fresh=sum>0;
            if(!fresh)foreach(var s in sites)sum+=s.Weight(rule,catalog);
            Site target=null;
            if(sum>0)
            {
                int roll=rng.Ri(sum);
                foreach(var s in sites)
                {
                    if(fresh && usedLots.Contains(s.lot))continue;
                    roll-=s.Weight(rule,catalog);
                    if(roll<0){target=s;break;}
                }
            }
            target??=Road(fallback++);
            usedLots.Add(target.lot);
            return target;
        }
        foreach(var rule in chosen)
        {
            if(rule.part==GunPart.Blast)continue;
            rng.Seed(4823,(int)rule.part);
            var item=new Relic{fixedPart=rule.part};
            if(rule.part is GunPart.Mark or GunPart.Fork && people.Count>0)
            {
                int k=rng.Ri(people.Count);
                PlaceDrop(item,null,people[k]);
                people.RemoveAt(k);
                continue;
            }
            PlaceDrop(item,DrawSite(rule));
        }
        foreach(var plate in catalog.plates)
        {
            rng.Seed(4825,plate.id);
            if(rng.Ri(100)>=plate.chance)continue;
            rng.Seed(4826,plate.id);
            PlaceDrop(new Relic{fixedPart=GunPart.Artifact,artifact=plate.Build()},
                DrawSite(new LootCatalog.Unique(GunPart.Artifact,plate.prefer)));
        }
        // Одно независимое испытание на хозяйство. Находка следует за конкретной вещью.
        var byLot=new Dictionary<int,List<Site>>();
        foreach(var site in sites)
        {
            if(site.used || !site.furniture.HasValue)continue;
            if(!byLot.TryGetValue(site.lot,out var group))byLot.Add(site.lot,group=new List<Site>());
            group.Add(site);
        }
        for(int i=1;i<village.houses.Length;i++)
        {
            if(!byLot.TryGetValue(i,out var group))continue;
            rng.Seed(4824,i);
            if(rng.Ri(100)>=catalog.householdChance)continue;
            var site=group[rng.Ri(group.Count)];
            var plate=site.role switch
            {
                Role.Clock=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Timer)),
                Role.Radio or Role.Phone=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Guide)),
                Role.Vice or Role.Grinder or Role.Tools=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Power,1.5f)),
                Role.Tackle=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Return)),
                Role.Sewing=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Rate,1.5f)),
                Role.Kettle or Role.Fridge=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Volume,2)),
                _=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Stability,1.5f))
            };
            PlaceDrop(new Relic{fixedPart=GunPart.Artifact,artifact=plate},site);
        }
    }
}
