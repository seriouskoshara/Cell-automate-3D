using System;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePlan
{
    internal int Address(Vector3Int point,out bool street)
    {
        int near=int.MaxValue;
        var p=FindPlot(point.x,point.z,ref near,out int distance);
        street=p!=null && distance<p.lane.front;
        return p?.farm.lot??-1;
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        internal Vector2? mapPoint;
        internal string mapTitle;
        int yard,period;
        static readonly string[] periods={"До встречи","Падение","Сейчас"};
        static readonly string[] shelters={"Конура","Курятник","Птичник","Крольчатник","Свинарник",
            "Загон для коз","Овчарня","Коровник","Загон для быка","Конюшня"};
        bool street,outline=true,positions=true,buildings=true,requests=true;
        VillagePlan.Walk selectedRoute;
        VillagePlan.SiteOption selectedOption;
        Resident network;
        int filter;
        static readonly string[] filters={"Все","Жилые","Пустуют","Животные","Встречи","Отказы","Есть места","Летние"};
        string address="";
        void VisitYard(int id,bool common)
        {
            yard=id;street=common;tab=Page.Yard;scroll=default;
            selectedRoute=null;selectedOption=null;
        }
        internal bool ChooseYard(Vector3Int point)
        {
            int id=pop.village.Address(point,out bool common);
            if(id<0) return false;
            VisitYard(id,common);
            return true;
        }

        void Locate(Vector3Int p,string title)
        {
            mapPoint=new Vector2(p.x,p.z);
            mapTitle=title;
        }

        void ShowNetwork(Resident person)
        {
            network=person;
            Locate(pop.village.yards[person.lot].gate,person.fullName);
        }

        internal void ApplyMapSelection(WorldMapView map)
        {
            var c=mapTarget;
            map.resident=mapPoint??new Vector2(c.position.x,c.position.z)/pop.vs;
            map.residentName=c==null?mapTitle:Title(c);
            MapLayers(map);
            mapPoint=null;
            mapTarget=null;
        }

        void Layers(Action<Vector3Int,Vector3Int,Color> line)
        {
            var y=pop.village.yards[yard];
            void Cross(Vector3Int p,int radius,Color tint)
            {
                var a=Vector3Int.right*radius;
                var b=Vector3Int.forward*radius;
                line(p-a,p+a,tint);line(p-b,p+b,tint);
            }
            if(outline)
            {
                for(int i=0;i<4;i++) line(y.border[i],y.border[(i+1)%4],Color.yellow);
                Cross(y.gate,HouseFurniture.WicketWidth/2,Color.green);
            }
            if(buildings)
            {
                foreach(var section in pop.village.farms[y.lot].pens)
                {
                    Cross(section.Gate,4,Color.green);
                    for(int i=0;i<section.group.Length;i++) Cross(section.Place(i),2,Color.white);
                }
                foreach(var bed in y.bedding) line(bed.start,bed.end,Color.magenta);
                Cross(pop.village.houses[yard].entry,3,Color.green);
            }
            if(positions && y.place!=null)
                foreach(var p in y.place.seats) line(p,y.place.Top,Color.cyan);
            if(requests)
                foreach(var option in y.options) Cross(option.point,3,option.Accepted?Color.green:Color.red);
            if(selectedOption!=null) Cross(selectedOption.point,8,selectedOption.Accepted?Color.cyan:Color.red);
            if(selectedRoute!=null)
            {
                var points=selectedRoute.points;
                for(int i=1;i<points.Count;i++) line(points[i-1],points[i],Color.cyan);
                if(!selectedRoute.Open) Cross(selectedRoute.stop,8,Color.red);
            }
        }

        internal void MapLayers(WorldMapView map)
        {
            if(network!=null)
            {
                var r=network;network=null;
                var from=pop.village.yards[r.lot].gate;
                tree??=new ResidentGraph(pop);
                var person=tree.nodes[r.id];
                var links=person.edges.Where(e=>tab!=Page.Tree || Visible(e)).GroupBy(e=>e.Other(person).person.lot);
                foreach(var address in links)
                {
                    if(address.Key<0 || address.Key==r.lot) continue;
                    var to=pop.village.yards[address.Key].gate;
                    var tint=address.Any(e=>e.conflict)?dispute:address.Any(e=>e.Family) && (tab!=Page.Tree || showKin)?
                        GunPaint.Gold:GunPaint.Mint;
                    map.traces.Add((from,to,tint));
                    map.labels.Add((to,"№"+address.Key+" • "+string.Join(", ",address.Select(e=>e.Other(person).person.fullName)),tint));
                }
                foreach(var group in pop.groups.Where(g=>g.members.Contains(r.id) && (tab!=Page.Tree || showSocial)))
                {
                    var p=group.initial.center;
                    map.labels.Add((p,group.title,GunPaint.Mint));
                    var route=group.routes[r.id].points;
                    for(int i=1;i<route.Count;i++) map.traces.Add((route[i-1],route[i],Color.cyan));
                }
                map.fitRoutes=true;
            }
            else if(tab==Page.Yard)
            {
                Layers((a,b,c)=>map.traces.Add((a,b,c)));
                map.fitRoutes=selectedRoute!=null;
            }
        }

        void Occupants(VillagePlan.YardPlan y)
        {
            period=Grid(period,periods,3);
            int present=0;
            bool Here(Vector3 point)
            {
                var cell=Vector3Int.FloorToInt(point/pop.vs);
                if(street && y.place!=null) return y.place.Covers(cell);
                return pop.village.Address(cell,out bool common)==y.lot && common==street;
            }
            if(period<2)
            {
                foreach(var person in pop.residents.Values)
                {
                    if(!person.present) continue;
                    bool here=!street && person.lot==y.lot;
                    if(period==1 && person.id!=0)
                    {
                        var visit=pop.groups.Find(g=>g.Scheduled(pop.village.data.hour) &&
                            g.members.Contains(person.id));
                        if(visit!=null) here=street && visit.initial==y.place;
                    }
                    if(!here) continue;
                    present++;
                    Row(person.fullName);
                }
                Row($"Присутствуют по плану • {present}");
                return;
            }
            int distant=0;
            if(pop.hero!=null && Here(pop.hero.pos)) { present++; Row("Герой"); }
            foreach(var a in pop.all)
            {
                if(!a.Person || !a.Alive || !Here(a.position)) continue;
                if(a.body==null) distant++;
                present++;
                Jump(a.id,this);
            }
            Row($"Сейчас живых тел людей {present} • по последней позиции {distant}");
        }

        void YardPage()
        {
            var v=pop.village;
            var y=v.yards[yard];
            var site=y.place;
            var nav=Take(34);
            if(Key(new Rect(0,nav.y,48,34),"‹",false,20)) VisitYard((yard+v.yards.Count-1)%v.yards.Count,street);
            if(Key(new Rect(52,nav.y,Column-104,34),street?$"Улица {y.street} • у №{y.lot}":$"Двор №{y.lot}",street))street=!street;
            if(Key(new Rect(Column-48,nav.y,48,34),"›",false,20)) VisitYard((yard+1)%v.yards.Count,street);
            Row(street?"Общая полоса • доступ с дороги":$"{y.history} • без жильцов {Years(y.years)} • {y.use}");
            Heading("Кто здесь");
            Occupants(y);
            if(street)
            {
                var row=v.yards.Where(a=>a.street==y.street).ToArray();
                Row($"Адресов {row.Length} • постоянных {row.Count(a=>a.people>0 && a.history!="Летом")} • летних {row.Count(a=>a.history=="Летом")} • пустых {row.Count(a=>a.people==0)}");
            }
            requests=Toggle(requests,"Заявки и варианты • зелёный принят, красный отклонён");
            if(requests) foreach(var option in y.options)
            {
                if(!Button(option.title+" • "+(option.reason??"на месте"))) continue;
                selectedOption=option;selectedRoute=null;
                Locate(option.point,option.reason??option.title);
            }
            if(!street)
            {
                Row($"Жильцы {y.people} • животные {y.animals} • секции {v.farms[y.lot].pens.Count}");
                Row($"Спальных мест {y.beds} • подстилки на ночь {y.bedding.Count}");
                foreach(var bed in y.bedding) Row($"Свободный пол {bed.start} — {bed.end}");
                foreach(var reason in v.refusals.Where(r=>r.StartsWith($"Двор {y.lot},"))) Row(reason);
                foreach(var pen in v.farms[y.lot].pens)
                    Row($"{shelters[(int)pen.kind]} • {pen.group.Length} из {pen.capacity} • {(pen.Disused?"пустует":"используют")}");
                Row($"Калитка {y.gate} • дом {v.houses[y.lot].center}");
                if(v.houses[y.lot].condition!=HousePlan.Condition.Vacant)
                    Row($"Сарай {y.shed} • колодец {y.well} • дрова {y.woodpile}");
                foreach(var r in pop.residents.Values.Where(a=>a.lot==y.lot))
                {
                    Row($"{r.fullName} • {(r.present?"живёт здесь":r.origin)}");
                    Jump(r.id,this);
                }
                foreach(var item in pop.tools.Where(a=>a.lot==y.lot))
                {
                    Row($"№{item.id} • {v.data.Weapon(item.kind).title} • "+
                        (item.holder==0?$"лежит {item.position}":item.holder<0?"за оболочкой":$"у #{item.holder}"));
                    if(item.holder>0) Jump(item.holder,this);
                }
            }
            if(y.rejection!=null && site!=null) Row(y.rejection);
            if(site!=null)
            {
                Row($"№{site.id} • {site.Title} • позиций {site.seats.Count}\n{v.data.tableAccess} • {v.data.tableSigns}");
                Row($"Стол {VillagePlan.StreetPlace.Length} × {VillagePlan.StreetPlace.Width} • высота {VillagePlan.StreetPlace.Height} кл.");
                Row($"Скамьи • высота {VillagePlan.StreetPlace.BenchHeight} кл.");
                Row($"Столешница {site.Top} • подход {site.approach}");
                foreach(var rejected in pop.deniedWalks.Where(a=>a.Key.site==site.id))
                    if(Button(pop.residents[rejected.Key.root].fullName+" • "+rejected.Value.denied))
                    {
                        selectedRoute=rejected.Value;
                        Locate(selectedRoute.stop,selectedRoute.denied);
                    }
                foreach(var g in pop.groups.Where(g=>g.initial==site || g.place==site))
                {
                    if(g.initial!=g.place) Row($"При падении №{g.initial.near} → теперь №{g.place.near}");
                    Row($"{g.title} • {g.from}–{g.to} • {(g.cancelled?"отменена":g.Active(v.data.hour)?"сейчас":"другое время")}");
                    Row(g.choice+" • "+(g.confirmed<0?"нет подтверждения":$"проверено {g.confirmed:0.0} с"));
                    if(g.alternatives.Count!=0) Row("Другие площадки • "+string.Join(", ",g.alternatives));
                    if(g.domino) Row("Набор принёс "+pop.residents[g.broughtSet].fullName);
                    if(g.maintainer!=0) Row("Следит за столом "+pop.residents[g.maintainer].fullName);
                    if(g.tea || g.bottle) Row((g.tea?"Чай  ":"")+(g.bottle?"Бутылка и стопки":""));
                    foreach(int id in g.members)
                    {
                        Row(g.roles[id]);
                        Jump(id,this);
                        int home=pop.residents[id].lot;
                        if(Button($"Путь от №{home} на карте"))
                        {
                            selectedRoute=site==g.initial?g.routes[id]:v.WalkTo(home,site,g.seats[id]);
                            selectedOption=null;
                            Locate(selectedRoute.Open?site.center:selectedRoute.stop,
                                selectedRoute.denied??$"№{home} → {site.Title} • {selectedRoute.steps} шагов сетки");
                        }
                    }
                }
                if(Button("Общая площадка")) street=true;
            }
            else Row("Общий стол отсутствует • "+(y.rejection??"нет следов встреч"));
            if(Button("На карту • ПКМ выбирает двор или улицу"))
            {
                var cell=street && site!=null?site.center:y.gate;
                mapPoint=new Vector2(cell.x,cell.z);
                mapTitle=street?$"Улица {y.street} • у №{yard}":$"Двор №{yard}";
            }
            Heading("Метки хозяйства");
            outline=Toggle(outline,"Границы, въезд и калитка");
            buildings=Toggle(buildings,"Хозяйство");
            positions=Toggle(positions,"Места и направление взгляда");
            Heading("Поиск по адресу, улице, состоянию и месту");
            address=Search(address);
            filter=Grid(filter,filters,4);
            foreach(var a in v.yards)
            {
                bool show=filter switch
                {
                    1=>a.people>0, 2=>a.people==0, 3=>a.animals>0, 4=>a.place!=null,
                    5=>a.options.Any(o=>!o.Accepted), 6=>a.beds+a.bedding.Count>a.people,
                    7=>a.history=="Летом", _=>true
                };
                if(!show) continue;
                string key=$"№{a.lot} • ул. {a.street} • {a.history} • {a.place?.Title??a.rejection??a.use}";
                if(key.IndexOf(address,StringComparison.OrdinalIgnoreCase)<0 &&
                    !pop.residents.Values.Any(r=>r.lot==a.lot && r.fullName.IndexOf(address,StringComparison.OrdinalIgnoreCase)>=0) &&
                    !pop.groups.Any(g=>g.place==a.place && g.title.IndexOf(address,StringComparison.OrdinalIgnoreCase)>=0) &&
                    !(a.place!=null && a.place.id.ToString()==address)) continue;
                if(Button(key)) VisitYard(a.lot,false);
            }
        }

        void YardOverlay(Camera cam)
        {
            if(Event.current.type!=EventType.Repaint) return;
            var y=pop.village.yards[yard];
            var color=GUI.color;
            var matrix=GUI.matrix;
            Vector2 Point(Vector3Int p)=>ScreenPoint(cam,(Vector3)p*pop.vs);
            void Trace(Vector3Int a,Vector3Int b,Color tint)
            {
                var start=Point(a);
                var d=Point(b)-start;
                GUI.color=tint;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,start);
                GUI.DrawTexture(new Rect(start.x,start.y,d.magnitude,2),Texture2D.whiteTexture);
                GUI.matrix=matrix;
            }
            void Pin(Vector3Int a,string name)
            {
                GUI.color=Color.white;
                var point=Point(a);
                XenoMenu.Banner(new Rect(point.x-45,point.y-10,90,22),name,GunPaint.Gold,12);
            }
            Layers(Trace);
            if(outline) Pin(y.gate,"№"+yard);
            if(buildings && pop.village.houses[yard].condition!=HousePlan.Condition.Vacant)
            {
                Pin(y.shed,"Сарай"); Pin(y.well,"Колодец"); Pin(y.woodpile,"Дрова");
                foreach(var section in pop.village.farms[y.lot].pens)
                    foreach(var number in Enumerable.Range(0,section.group.Length))
                        Pin(section.Place(number),species[(int)section.group[number]]);
            }
            if(positions && y.place!=null)
            {
                var p=y.place;
                Trace(p.approach,p.seats[1],Color.green);
                Pin(p.Top,"Стол");
            }
            GUI.color=color;
        }
    }
}
