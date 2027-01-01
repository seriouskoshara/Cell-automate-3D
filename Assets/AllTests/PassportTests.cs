using System;
using System.Linq;
using UnityEngine;

public static class PassportTests
{
    internal static void Require(bool ok,string detail)
    {
        if(!ok) throw new InvalidOperationException(detail);
    }
    internal static void Catalog()
    {
        var c=new VillageCatalog();
        var copy=c.Snapshot();
        c.weapons[2].damage=100;
        Require(copy.Weapon(ToolKind.Knife).damage==40,"С06 изменился снимок");
        c.activities[0].requires="place.missing";
        try { c.Snapshot(); } catch(ArgumentException) { return; }
        throw new InvalidOperationException("С06 пропущена ссылка");
    }

    static void CheckWalks(VillagePlan plan,VillagePopulation pop,MaterialRegistry reg)
    {
        // Один буфер на все маршруты, в том числе длинный спуск к воде.
        var cells=new System.Collections.Generic.List<(Vector3Int point,int lot,string purpose)>();
        int routes=0;
        foreach(var group in pop.groups)
        foreach(int id in group.members)
        {
            var r=pop.residents[id];
            var walk=group.routes[id];
            Require(walk.Open && walk.Cells().Contains(plan.yards[r.lot].gate) &&
                walk.points.Last()==group.place.seats[group.seats[id]]-Vector3Int.up,"С06а путь "+r.fullName);
            foreach(var p in walk.Cells()) cells.Add((p,r.lot,group.title));
            routes++;
        }
        var col=new WorldColumn(16);
        int columns=0;
        foreach(var points in cells.GroupBy(p=>new Vector2Int(p.point.x>>4,p.point.z>>4)))
        {
            col.Reset(points.Key.x,points.Key.y);
            Array.Clear(col.ids,0,col.ids.Length);
            Array.Clear(col.state,0,col.state.Length);
            Array.Clear(col.mass,0,col.mass.Length);
            plan.Fill(col);
            columns++;
            foreach(var item in points)
            {
                var p=item.point;
                int at=(p.x&15)+(p.z&15)*16+p.y*256;
                bool floor=false;
                for(int h=-1;h<=1;h++) floor|=reg.Walkable(col.ids[at+h*256]);
                if(!floor) throw new InvalidOperationException($"С06а провал {p} • №{item.lot} → {item.purpose}");
                for(int h=2;h<=ResidentLook.Clearance;h++)
                    if(reg.BlocksActor(col.ids[at+h*256],col.state[at+h*256]))
                        throw new InvalidOperationException($"С06а на пути {p} +{h} • №{item.lot} → {item.purpose}, {col.ids[at+h*256]}");
            }
        }
        Debug.Log($"PASS С06а маршрутов {routes}, позиций {cells.Count}, колонок {columns}");
    }

    internal static void Street(VillagePlan plan)
    {
        var lot=plan.yards[4];
        var site=lot.place;
        Require(site!=null && lot.people==0 && site.near==4,"С06а стол у руин • "+lot.rejection);
        Require(plan.yards[7].years==8 && plan.yards[7].use.Contains("заросла") &&
            plan.yards[9].use.Contains("воде"),"С06а тропы");
        var columns=new System.Collections.Generic.Dictionary<Vector2Int,WorldColumn>();
        byte Read(Vector3Int p)
        {
            var key=new Vector2Int(p.x>>4,p.z>>4);
            if(!columns.TryGetValue(key,out var col))
            {
                col=new WorldColumn(16);
                col.Reset(key.x,key.y);
                plan.Fill(col);
                columns.Add(key,col);
            }
            return col.ids[(p.x&15)+(p.z&15)*16+p.y*256];
        }
        // Размеры контрольного образца независимы от констант генератора.
        foreach(var number in new[]{4,17})
        {
            var place=plan.yards[number].place;
            Require(place!=null && place.seats.Count==(number==4?5:4),"С06а стол №"+number);
            int before=columns.Count;
            var timber=Read(place.Top);
            Require(timber!=0 && place.Top.y-place.center.y==8,"С06а высота стола №"+number);
            int top=0,benches=0;
            for(int x=-14;x<=13;x++)
            for(int z=-6;z<=6;z++)
            {
                bool surface=x>=-4 && x<=3 && Math.Abs(z)<=5;
                bool bench=(x<=-12 || x>=11) && Math.Abs(z)<=5;
                var cell=place.Point(x,8,z);
                Require((Read(cell)==timber)==surface,"С06а границы столешницы "+cell);
                if(surface)
                {
                    Require(Read(cell+Vector3Int.up)==0 &&
                        plan.FinishAt(cell.x,cell.y,cell.z,timber)!=0,"С06а доски "+cell);
                    top++;
                }
                if(bench)
                {
                    Require(Read(place.Point(x,5,z))==timber && Read(place.Point(x,6,z))==0,
                        "С06а высота скамьи №"+number);
                    benches++;
                }
            }
            Require(top==11*8 && benches==2*11*3,"С06а масштаб мебели №"+number);
            Require(columns.Count-before>1,"С06а мебель на стыке колонок №"+number);
            Require(Read(place.approach)!=0 && Read(place.approach+Vector3Int.up)==0,
                "С06а подход с дороги №"+number);
            foreach(var seat in place.seats)
            for(int x=-3;x<=3;x++)
            for(int z=-3;z<=3;z++)
            for(int y=-1;y<ResidentLook.Clearance;y++)
                Require((Read(seat+new Vector3Int(x,y,z))==0)==(y>=0),"С06а место "+seat);
            for(int i=0;i<4;i++)
            {
                var seat=place.seats[i];
                float across=Vector3.Dot(seat-place.center,place.along);
                Require(across==(i%2==0?-8:7) && Vector3.Dot(seat-place.center,place.inward)==(i<2?-4:4),
                    "С06а места напротив друг друга №"+number);
                var edge=seat+place.along*(across<0?4:-4)+Vector3Int.up*7;
                Require(Read(edge)==timber,"С06а расстояние до стола "+seat);
            }
        }
        foreach(var entry in columns.Reverse())
        {
            var col=new WorldColumn(16);
            col.Reset(entry.Key.x,entry.Key.y);
            plan.Fill(col);
            Require(col.ids.SequenceEqual(entry.Value.ids),"С06а порядок колонок");
        }
    }
#if UNITY_EDITOR
    public static void Batch()
    {
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        Run(catalog,lib);
    }
#endif
    internal static void Run(HouseCatalog catalog,MaterialLibrary lib)
    {
        Catalog();
        Debug.Log("PASS С06 Снимок каталога, ID и ссылки");
        var plan=new VillagePlan(catalog,lib,777,false,55);
        using var pop=new VillagePopulation(plan,.25f);
        pop.Configure(new EvolutionSettings());
        RunTests.Census(plan,pop);
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        foreach(var implement in pop.tools)
        {
            var cell=Vector3Int.FloorToInt(implement.origin/.25f);
            var col=new WorldColumn(16);
            col.Reset(cell.x>>4,cell.z>>4);
            plan.Fill(col);
            int k=(cell.x&15)+(cell.z&15)*16+cell.y*256;
            Require(!reg.Walkable(col.ids[k]) && !reg.Walkable(col.ids[k+256]),
                $"С12 предмет {implement.id} внутри постройки {cell}");
        }
        var control=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog {controlStreet=true});
        Street(control);
        Require(control.yards[17].options.Any(o=>!o.Accepted && o.reason.Contains("проезд")) &&
            control.yards[17].options.Any(o=>o.Accepted && o.point==control.yards[17].place.center),
            "С06а варианты у ворот");
        Require(control.farms[5].pens.Any(p=>p.group.Contains(Species.Hen)) &&
            control.farms[8].pens.Any(p=>p.group.Contains(Species.Dog)),"С06а куры и будка");
        Debug.Log($"PASS С06а контрольная улица, обычных мест {plan.places.Count}");
        using var sample=new VillagePopulation(control,.25f);
        CheckWalks(control,sample,reg);
        new VillagePopulation.Inspector(sample,false,true).CheckYards();
        foreach(var r in sample.residents.Values)
        {
            Require(r.spouse==0 || sample.residents[r.spouse].spouse==r.id,"С07 супруг");
            Require(r.parents.All(id=>sample.residents[id].age>=r.age+18),"С07 поколения");
            if(!r.present || r.id==0) Require(!sample.all.Any(c=>c.root==r.id),"С07 лишнее тело");
        }
        Require(sample.residents.Values.Single(a=>a.fullName=="Андрей").parents.Any(id=>sample.residents[id].parents.Count==1),"С07 родословная");
        Debug.Log("PASS С07 родство, адреса и присутствие");
        RunTests.Census(control,sample);
        var garage=control.yards[17];
        Require(garage.place?.garage==true && garage.place.seats.Count==4,"С06а закуток №17 • "+garage.rejection);
        var players17=sample.all.Where(a=>a.meeting==garage.place).ToArray();
        Require(players17.Length==4 && players17.Count(a=>a.alcohol>0)==3 &&
            sample.groups.Any(g=>g.place==garage.place && g.Active(7) && g.members.Count==2) &&
            sample.groups.Any(g=>g.place.pier && g.Active(10)),"С09 расписание №17");
        foreach(int hour in new[]{7,10})
        {
            var morning=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog {controlStreet=true,hour=hour});
            using var attendance=new VillagePopulation(morning,.25f);
            RunTests.Census(morning,attendance);
            Require(attendance.all.Count(c=>(hour==7?c.meeting?.garage:c.meeting?.pier)==true)==2,
                "С09 фактическое место рыбаков "+hour);
        }
        Debug.Log("PASS С09 №17 снасти, мостки и вечерняя партия на четверых");
        var players=sample.all.Where(c=>c.meeting?.near==4).ToList();
        Require(players.Count==5 && players.Count(a=>a.activity.StartsWith("Домино"))==4 &&
            players.Count(a=>a.alcohol>0)==2 && players.Single(a=>a.name=="Николай").alcohol==2 &&
            players.All(a=>a.lot!=4),"С09 встреча");
        var evening=sample.groups.Single(g=>g.place.near==4 && g.Active(19));
        Require(evening.domino && evening.bottle && evening.tea &&
            sample.residents[evening.broughtSet].fullName=="Николай" &&
            sample.residents[evening.maintainer].fullName=="Пётр","С09 предметы за столом");
        var other=new VillagePlan.StreetPlace {id=20004,alcove=true,center=evening.place.center};
        other.seats.AddRange(evening.place.seats);
        control.places.Add(other);
        Require(VillagePopulation.Preferred(control).First()==evening.place,"С09 обзор");
        control.data.preferSeclusion=true;
        Require(VillagePopulation.Preferred(control).First(a=>a==other || a==evening.place)==other,"С09 уединение");
        control.data.preferSeclusion=false;
        control.places.Remove(other);
        var hunter=sample.all.Single(a=>a.name=="Василий");
        float aim=VillagePopulation.Spread(hunter);
        hunter.Drink(1);
        Require(hunter.skill==VillagePopulation.Skill.Hunter && hunter.resident.role=="role.hunter" &&
            VillagePopulation.Spread(hunter)>aim,"С08 стрелок");
        Debug.Log("PASS С08 опьянение не меняет профессию или навык");
        foreach(int mode in new[]{0,1,2,3})
        {
            var cfg=new VillageCatalog {controlStreet=true,drinks=mode!=0,dominoSet=mode!=1,observerSpace=mode!=2,usableTables=mode!=3};
            if(mode==2) cfg.closedGates=new[]{4};
            if(mode==0) cfg.bankAccess=false;
            var test=new VillagePlan(catalog,lib,777,false,55,settings:cfg);
            using var changed=new VillagePopulation(test,.25f);
            if(mode==0)
            {
                Require(changed.groups.Any(g=>g.place.garage && g.Active(7)) &&
                    !changed.groups.Any(g=>g.place.pier) &&
                    changed.all.Count(a=>a.meeting?.garage==true && a.alcohol==0)==4,"С09 берег");
            }
            var party=changed.all.Where(c=>c.meeting?.near==4).ToList();
            if(mode==2)
            {
                var match=changed.groups.Single(g=>g.place.near==4 && g.Active(19));
                var reserve=changed.groups.Single(g=>g.place.near==17 && g.Active(19));
                Require(match.routes.Values.All(w=>w.Open) && match.alternatives.Contains(reserve.place.id),
                    "С09 калитка руин не должна закрывать улицу");
                var before=party.Select(a=>a.position).ToArray();
                int links=changed.ties.Count;
                // Только две проверяемые площадки. Другие адреса семени могут иметь свой стол.
                match.alternatives.RemoveAll(id=>id!=reserve.place.id);
                reserve.cancelled=true;
                changed.LostPlace(match);
                Require(!match.cancelled && match.place==reserve.place && match.initial.near==4 &&
                    party.All(a=>a.meeting==reserve.place) && before.SequenceEqual(party.Select(a=>a.position)),
                    "С09 смена стола без телепортации");
                changed.LostPlace(match);
                Require(match.cancelled && party.All(a=>a.meeting==null && a.seat<0) &&
                    changed.ties.Count==links && match.initial.near==4,
                    $"С09 освобождение стола и снимок • отмена {match.cancelled}, у стола {party.Count(a=>a.meeting!=null)}, связей {changed.ties.Count}/{links}, адрес {match.initial.near}");
            }
            Require(party.Count==(mode==3?0:mode==2?4:5) &&
                (mode!=0 || party.All(a=>a.alcohol==0 && !a.activity.Contains("чай"))) &&
                (mode!=1 || party.Count(a=>a.activity=="Разговор за чаем")==4 && party.All(a=>a.alcohol==0)),
                "С09 отмена "+mode);
        }
        var blocked=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog {controlStreet=true,closedGates=new[]{11}});
        using(var absent=new VillagePopulation(blocked,.25f))
        {
            var nick=absent.all.Single(c=>c.name=="Николай");
            var meeting=absent.groups.Single(g=>g.place.near==4 && g.Active(19));
            Require(nick.meeting==null && !meeting.domino && meeting.tea && meeting.broughtSet==0 &&
                absent.deniedWalks.ContainsKey((meeting.place.id,nick.root)) &&
                nick.resident.interests.Contains("activity.domino"),"С09 нет пути у владельца набора");
        }
        Debug.Log("PASS С09 калитки №4 и №11, перенос и отмена, снимок и связи");
        Debug.Log("PASS С09 пять человек, четыре игрока, двое выпивают, независимые отказы");
        foreach(var c in pop.all.Where(a=>a.Person))
        {
            float speed=VillageCatalog.ByBuild(plan.data.pace,c.root);
            speed*=c.Gear.speed;
            Require(c.speed==speed,"С11 скорость");
            float first=VillagePopulation.ResidentMotion(c,Vector3.forward,speed,.02f).magnitude;
            for(int n=0;n<20;n++) VillagePopulation.ResidentMotion(c,Vector3.forward,speed,.02f);
            Require(first>0 && first<1 && Mathf.Abs(c.drive.magnitude-speed)<.001f,"С11 разгон");
            var turn=VillagePopulation.ResidentMotion(c,Vector3.right,speed,.02f);
            Require(turn.z>0 && turn.x>0,"С11 поворот");
            for(int n=0;n<20;n++) VillagePopulation.ResidentMotion(c,Vector3.zero,speed,.02f);
            Require(c.drive==Vector3.zero,"С11 торможение");
        }
        Debug.Log("PASS С11 движение людей");
        var candidates=pop.all.Where(c=>c.Person && c.rifle==null).Take(2).ToArray();
        foreach(var c in candidates) pop.DropTool(c);
        var tool=pop.tools.First(t=>t.holder==0);
        var a=candidates[0]; var b=candidates[1];
        float baseSpeed=a.speed;
        a.position=b.position=tool.position;
        Require(pop.TakeTool(a,tool),"С12 не подобрал");
        Require(!pop.TakeTool(b,tool) && tool.holder==a.id,"С12 два владельца");
        Require(Mathf.Approximately(a.speed,baseSpeed*a.Gear.speed),$"С12 скорость {a.speed} {baseSpeed} {a.Gear.speed}");
        pop.DropTool(a);
        Require(a.speed==baseSpeed && pop.TakeTool(b,tool),"С12 возврат и подбор");
        Debug.Log("PASS С12 захват, смена владельца и снятие модификатора");
        var owner=b.resident;
        int ties=pop.ties.Count;
        pop.all.RemoveAll(c=>c!=b);
        pop.Configure(new EvolutionSettings {mutationChance=1,division=1,perLevel=0});
        b.Drink(1);
        pop.Mutate(1);
        pop.Mutate(2);
        Require(pop.all.Count==4 && pop.all.All(c=>c.resident==owner && c.name==b.name && c.root==b.root &&
            c.company==b.company && c.alcohol==b.alcohol && c.soberIn==b.soberIn) &&
            pop.ties.Count==ties && b.tool==null,"С17 личность и связи");
        var armed=pop.all.Single(c=>c.tool!=null);
        Require(armed.tool==tool && tool.holder==armed.id,"С17 один предмет");
        float equipped=armed.speed;
        pop.DropTool(armed);
        Require(tool.holder==0 && Mathf.Approximately(equipped,armed.speed*plan.data.Weapon(tool.kind).speed),
            "С17 повторный модификатор оружия");
        Debug.Log("PASS С17 4 тела, один человек, один инструмент, один модификатор");
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        internal void CheckYards()
        {
            var yards=pop.village.yards;
            var peter=pop.all.Single(c=>c.name=="Пётр");
            var before=pop.all.Select(c=>c.position).ToArray();
            ChooseYard(pop.village.houses[4].center);
            PassportTests.Require(yard==4 && !street && yards[4].people==0,"С06а руины");
            ChooseYard(yards[4].place.center);
            PassportTests.Require(street && yard==4 && peter.meeting==yards[4].place,"С06а улица");
            Select(peter);
            VisitYard(peter.lot,false);
            PassportTests.Require(yard==5 && Focus==peter && !street,"С06а дом Петра");
            ChooseYard(yards[17].place.center);
            selectedOption=yards[17].options.First(o=>!o.Accepted && o.reason.Contains("проезд"));
            int red=0;
            Layers((a,b,tint)=>{ if(tint==Color.red) red++; });
            PassportTests.Require(yard==17 && street && red>=2 && pop.active.Count==0 &&
                before.SequenceEqual(pop.all.Select(c=>c.position)),"С06а отказ на карте без загрузки тел");
            var nine=yards[9];
            PassportTests.Require(nine.options.Any(o=>o.title.Contains("пролом")) &&
                yards[11].options.Count(o=>o.title.Contains("машина"))==2,"С06а пролом и мастерская");
            Debug.Log("PASS С06а руины → улица → Пётр → дом, отказ у №17 без подгрузки");
        }
    }
}
