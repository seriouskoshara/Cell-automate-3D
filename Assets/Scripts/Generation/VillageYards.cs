using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Condition=HousePlan.Condition;

internal sealed partial class VillagePlan
{
    sealed partial class Plot
    {
        internal bool waterPath,blocked,workshop;
        internal int yearsIdle;
        internal bool unusedPath=>yearsIdle>=6;
    }
    internal sealed class SiteOption
    {
        internal Vector3Int point;
        internal string title,reason;
        internal bool Accepted=>reason==null;
    }
    internal sealed class YardPlan
    {
        internal int lot,street,years,people,animals,beds;
        internal string history,use,rejection;
        internal readonly List<(Vector3Int start,Vector3Int end)> bedding=new();
        internal Vector3Int gate,well,woodpile,shed;
        internal Vector3Int[] border;
        internal StreetPlace place;
        internal readonly List<SiteOption> options=new();
        internal void Option(Vector3Int at,string title,string why=null)=>
            options.Add(new SiteOption {point=at,title=title,reason=why});
    }

    internal sealed class StreetPlace
    {
        internal int id,near,street;
        internal bool alcove,pier,garage;
        internal Vector3Int center,along,inward,approach;
        internal readonly List<Vector3Int> seats=new();
        internal Vector3Int Point(int x,int y,int z)=>center+along*x+Vector3Int.up*y+inward*z;
        // Длинная сторона стола идёт от дороги к ограде. Места и мебель
        // используют тот же масштаб, что и обеденный стол и табурет в доме.
        static readonly Vector3Int table=HouseFurniture.TableSize(0);
        internal static readonly int Length=HouseLayout.Size(table.x), Width=HouseLayout.Size(table.z),
            Height=HouseLayout.Size(table.y), BenchHeight=HouseLayout.Size(HouseFurniture.StoolSize.y);
        internal static readonly int Left=-Width/2, Right=Left+Width-1, End=Length/2;
        internal const int HalfStrip=7, BodyRadius=3, SeatOffset=4;
        internal static readonly int LeftSeat=Left-BodyRadius-1, RightSeat=Right+BodyRadius+1;
        internal Vector3Int Top=>pier?center:Point(0,Height,0);
        internal Vector3 Surface=>
            (Vector3)Top+new Vector3(.5f,1,.5f)+(Vector3)along*((Left+Right)*.5f);

        internal void PlaceSeats()
        {
            // Сначала пара напротив друг друга, затем вторая пара. Зритель стоит сбоку.
            foreach(int z in new[]{-SeatOffset,SeatOffset})
            {
                seats.Add(Point(LeftSeat,1,z));
                seats.Add(Point(RightSeat,1,z));
            }
            if(!garage) seats.Add(Point(18,1,0));
            approach=Point(RightSeat,0,-HalfStrip);
        }
        internal static bool Bench(int a)
        {
            int behind=a<0 ? LeftSeat-a : a-RightSeat;
            return behind>BodyRadius && behind<=BodyRadius+3;
        }

        internal Finish FurnitureFinishAt(int x,int y,int z)
        {
            int a=(x-center.x)*along.x+(z-center.z)*along.z;
            int b=(x-center.x)*inward.x+(z-center.z)*inward.z;
            if(a< -19 || a>22 || Math.Abs(b)>HalfStrip || pier)return Finish.Raw;
            if(y==center.y)return (a+19)/6%2==0?Finish.Paver:Finish.PaverLight;
            if(alcove && a==-16 && Math.Abs(b)<=5 && y>center.y && y<=center.y+HouseFurniture.WicketHeight)
                return b%4==0?Finish.Umber:Finish.Ash;
            if(Math.Abs(b)>End) return Finish.Raw;
            if(y>center.y && y<center.y+Height && a>=Left && a<=Right &&
                (y==center.y+Height-1 || (a==Left+1||a==Right-1)&&Math.Abs(b)==End-1))return Finish.Walnut;
            if(y>center.y && y<center.y+BenchHeight && Bench(a) && Math.Abs(b)==End-1)return Finish.Umber;
            if(y==center.y+Height && a>=Left && a<=Right)
                return ((a-Left)/2) switch {0=>Finish.Teal,1=>Finish.Dado,2=>Finish.Teal,_=>Finish.Boards};
            if(y==center.y+BenchHeight && Bench(a)) return a<0?Finish.Boards:Finish.Oak;
            return Finish.Raw;
        }

        internal bool Covers(Vector3Int p)
        {
            var d=p-center;
            int a=d.x*along.x+d.z*along.z;
            int b=d.x*inward.x+d.z*inward.z;
            return a>=-19 && a<=22 && Math.Abs(b)<=HalfStrip;
        }
        internal bool Fits(int count,bool needTable,bool usable) =>
            count<=seats.Count && (!needTable || usable);
        internal string Title=>pier?"Мостки":garage?"Закуток у гаража":alcove?"Закуток у ограды":"Стол под липой";
    }
    internal readonly List<YardPlan> yards=new();
    internal readonly List<StreetPlace> places=new();
    readonly Dictionary<Vector2Int,List<StreetPlace>> placeColumns=new();

    internal bool garageTrial;

    void OrderControlStreet()
    {
        var row=plots.Where(p=>p.lane==lanes[1] && p.side<0).OrderBy(p=>p.start).Take(12).ToArray();
        if(row.Length!=12) throw new InvalidOperationException("Для стенда нужны двенадцать адресов на старой улице");
        for(int i=1;i<=12;i++)
        {
            int other=Array.IndexOf(plots,row[i-1]);
            (plots[i],plots[other])=(plots[other],plots[i]);
        }
        var opposite=plots.Where(p=>p!=plots[0] && p.lane==lanes[1] && p.side>0)
            .OrderBy(p=>p.start).Take(4).ToArray();
        for(int j=0;j<opposite.Length;j++)
        {
            int k=Array.IndexOf(plots,opposite[j]);
            (plots[14+j],plots[k])=(plots[k],plots[14+j]);
        }
    }

    static Condition ControlState(int lot)=>lot switch
    {
        2=>Condition.Empty,4 or 12=>Condition.Ruin,7 or 9=>Condition.Abandoned,10=>Condition.Vacant,
        _=>Condition.InUse
    };

    void SetControlHomes(bool[] used,int[] order)
    {
        int wanted=used.Count(v=>v);
        Array.Clear(used,0,used.Length);
        for(int i=0;i<=12;i++)
            if(ControlState(i)==Condition.InUse) { used[i]=true; wanted--; }
        garageTrial=wanted>=4;
        if(garageTrial)
        {
            for(int i=14;i<=17;i++) used[i]=true;
            wanted-=4;
        }
        foreach(int i in order) if(i>12 && !used[i] && wanted>0) { used[i]=true; wanted--; }
    }

    static Vector3Int YardPoint(Plot p,Vector2Int local) =>
        p.lane.Point(p.start+local.x,p.lane.axis[p.Entrance]+p.side*(p.lane.front+local.y));

    // Углы включены в прямоугольник, направление осей зависит от стороны улицы.
    static RectInt GroundBounds(Vector3Int a,Vector3Int b) =>
        new(Math.Min(a.x,b.x),Math.Min(a.z,b.z),Math.Abs(a.x-b.x)+1,Math.Abs(a.z-b.z)+1);

    internal Vector3Int ToolCell(int lot,ToolKind kind)
    {
        var p=plots[lot];
        if(kind==ToolKind.Knife) return p.farm.homeCells[0];
        // У поленницы оставлен подход к колодцу. Сарай открывается на проезд.
        if(kind==ToolKind.Axe)
        {
            var pile=p.pile;
            return YardPoint(p,pile.yMin<p.well.y ? new Vector2Int(p.mirror?pile.xMax+6:pile.xMin-6,pile.yMin+6) :
                new Vector2Int(p.well.x,pile.yMin-7))+Vector3Int.up;
        }
        int depth=kind switch
        {
            ToolKind.Fork=>p.shed.yMin-7,ToolKind.Shovel=>23,ToolKind.Scythe=>39,_=>55
        };
        return YardPoint(p,new Vector2Int(p.Entrance-p.start,depth))+Vector3Int.up;
    }

    void PlanYards()
    {
        var random=new SimRandom((uint)seed);
        for(int i=0;i<plots.Length;i++)
        {
            var p=plots[i];
            var h=p.house;
            random.Seed(1210,i);
            bool check=data.controlStreet && i is >=1 and <=12;
            int years=h.condition switch
            {
                Condition.InUse=>0,Condition.Empty=>1+random.Ri(3),
                Condition.Abandoned=>4+random.Ri(12),_=>14+random.Ri(31)
            };
            if(check && i==7) years=8;
            if(h.estate!=null)years=h.estate.years;
            p.yearsIdle=years;
            p.blocked=Array.IndexOf(data.closedGates,i)>=0;
            p.waterPath=check ? i==9 : years>5 && h.condition!=Condition.Vacant &&
                p.lane==lanes[1] && p.side==riverSide && random.Rf()<.17f;
            if(p.waterPath)
            {
                // Сохраняем правый край построек и проход посередине двери.
                // Проём в сетке и свободная земля должны совпадать по всей глубине.
                if(p.shed.xMin<16)p.shed.xMin=16;
                if(p.bath.width>0&&p.bath.xMin<16) p.bath.xMin=16;
                p.ShorePath();
                p.border.RemoveAll(a=>p.lane.S(a.root.x,a.root.z)-p.start<=17);
            }
            int last=p.end-1;
            var inward=p.lane.vertical ? Vector3Int.right*p.side : Vector3Int.forward*p.side;
            var yard=new YardPlan {
                lot=i,street=Array.IndexOf(lanes,p.lane),years=years,people=p.farm.people,
                beds=years>0?0:h.household==HousePlan.Household.Couple?3:2,
                animals=p.farm.pens.Sum(b=>b.group.Length)+(p.farm.cat?1:0),
                gate=p.Front(p.Entrance),well=YardPoint(p,p.well),woodpile=YardPoint(p,p.pile.min),
                shed=YardPoint(p,p.shed.min),history=h.condition switch
                {
                    Condition.InUse=>h.household==HousePlan.Household.Summer?"Летом":"Жилой",
                    Condition.Empty=>"Закрыт",Condition.Abandoned=>"Заброшен",
                    Condition.Ruin=>"Руины",_=>"Фундамент"
                },
                use=p.waterPath?"Пролом и тропа к воде":p.unusedPath?"Тропа заросла":
                    years>0?"Старый проезд":i==0?"Дом героя":"Вход и хозяйственный проезд",
                border=new[]{p.Front(p.start),p.Front(last),
                    YardPoint(p,new Vector2Int(last-p.start,p.Offset(last)+p.Back(last))),
                    YardPoint(p,new Vector2Int(0,p.Offset(p.start)+p.Back(p.start)))}
            };
            if(h.estate!=null){
                yard.use+=" · "+h.estate.Title;
                foreach(var item in h.shedItems)yard.Option(item.origin,item.model.name);
                foreach(var scene in h.scenes){
                    var room=h.estate.rooms[scene.space-1];
                    yard.Option(h.World(room.target.x-h.X,room.floor*EstatePlan.Storey+1,room.target.y-h.Z),scene.title);
                }
                yard.beds=h.items.Count(t=>t.role is BlockModel.HouseRole.Bed or BlockModel.HouseRole.Sofa);
                if(h.estate.usedGarden)yard.use="Сосед ходит через межу к картошке";
                foreach(var e in h.estate.events)yard.Option(h.center,EstatePlan.Periods[e.period]+" · "+e.change);
                foreach(var issue in h.estate.issues)yard.Option(h.center,"Планировка",issue);
            }
            foreach(var b in p.buildings)yard.Option(YardPoint(p,b.threshold),b.title);
            h.ReserveSleepingPlaces(yard.people-yard.beds,yard.bedding);
            if(yard.people>yard.beds+yard.bedding.Count)
                refusals.Add($"Двор {i}, на ночь не хватает мест • {yard.people-yard.beds-yard.bedding.Count}");
            yards.Add(yard);
            if(p.blocked) yard.Option(yard.gate,"Выход из дома","Проход завален со стороны двора");
            if(p.workshop) yard.Option(yard.shed,"Мастерская • верстак, тиски, запчасти");
            if(check && i==3) yard.Option(YardPoint(p,new Vector2Int(9,43)),"Старый мотоцикл");
            if(check && i==4)
            {
                foreach(int d in new[]{44,86})
                {
                    var root=YardPoint(p,new Vector2Int(9,d));
                    p.border.Add((root,19));
                    yard.Option(root,"Старая яблоня");
                }
            }
            if(check && i==11)
                foreach(int d in new[]{53,88}) yard.Option(YardPoint(p,new Vector2Int(9,d)),"Разобранная машина");
            if(check && i==12) yard.Option(h.entry,"Обвал крыльца","Проход к двери завален");
            if(p.waterPath) yard.Option(p.Front(p.start+10),"Проход к воде через пролом");
            if(p.unusedPath) yard.Option(yard.gate,"Старый проезд","Тропа заросла");
            foreach(var section in p.farm.pens)
                yard.Option(section.Gate,$"{section.kind} • {section.group.Length} из {section.capacity}");
            foreach(var bed in yard.bedding) yard.Option(bed.start,"Резерв для ночлега");
            random.Seed(1211,i);
            bool garage=garageTrial && i==17;
            if(!garage && (check ? i!=4 : i==0 || p.lane==lanes[0] || random.Rf()>=data.tableChance)) continue;
            bool alcove=garage || !check && random.Rf()<.4f;
            if(garage)
            {
                var at=yard.gate-inward*(StreetPlace.HalfStrip+1);
                int clear=HouseFurniture.WicketWidth-Math.Min(HouseFurniture.WicketWidth,2*StreetPlace.BodyRadius+StreetPlace.Width);
                yard.Option(at,"Стол перед воротами",$"Занят проезд • нужно {HouseFurniture.WicketWidth} кл., останется {clear}");
            }
            int width=p.end-p.start;
            // Ищем на общей полосе с учётом поворота улицы и столбов. Калитку не используем.
            for(int offset=0;offset<width-95;offset+=4)
            {
                int s=p.start+62+(garage?offset:(offset+width/3)%(width-95));
                int fence=int.MaxValue,road=int.MinValue;
                for(int at=s-19;at<=s+22;at++)
                {
                    int axis=p.side*p.lane.axis[at];
                    fence=Math.Min(fence,axis+p.lane.front);
                    road=Math.Max(road,axis+p.lane.half[at]);
                }
                var center=p.lane.Point(s,p.side*(fence-StreetPlace.HalfStrip-1));
                if(fence-road<2*StreetPlace.HalfStrip+2)
                {
                    yard.rejection=$"Узкая обочина • нужно {2*StreetPlace.HalfStrip+1} кл., есть {fence-road-1}";
                    yard.Option(center,"Стол на обочине",yard.rejection);
                    continue;
                }
                var along=p.lane.vertical?Vector3Int.forward:Vector3Int.right;
                var site=new StreetPlace {id=10000+i,near=i,street=yard.street,center=center,
                    inward=inward,along=along,alcove=alcove,garage=garage};
                if(!Valid(p,site,out yard.rejection))
                {
                    yard.Option(center,site.Title,yard.rejection);
                    continue;
                }
                var lo=site.Point(-19,0,-StreetPlace.HalfStrip);
                var hi=site.Point(22,0,StreetPlace.HalfStrip);
                var pad=GroundBounds(lo,hi);
                site.center.y=LevelPad(pad,site.center.y);
                site.PlaceSeats();
                yard.Option(site.center,site.Title);
                if(garage) yard.rejection="У ворот сидящие занимают проезд. Выбран закуток за выступом стены";
                // Не закладывать куст под площадкой. Старые деревья сохраняем при выборе места.
                p.border.RemoveAll(plant=>plant.height<=12 && site.Covers(plant.root));
                yard.place=site;
                places.Add(site);
                for(int x=pad.xMin>>4;x<=(pad.xMax-1)>>4;x++)
                for(int z=pad.yMin>>4;z<=(pad.yMax-1)>>4;z++)
                {
                    var key=new Vector2Int(x,z);
                    if(!placeColumns.TryGetValue(key,out var list)) placeColumns.Add(key,list=new());
                    list.Add(site);
                }
                break;
            }
        }
        // Площадки столов могут затронуть подходы и посадки соседнего двора.
        // Все адреса уже выбраны, теперь известна окончательная высота грунта.
        foreach(var p in plots)
        {
            for(int i=0;i<p.border.Count;i++)
            {
                var (root,height)=p.border[i];
                root.y=WalkHeight(root.x,root.z);
                p.border[i]=(root,height);
            }
            for(int i=0;i<p.porchRoute.Count;i++)
            {
                var point=p.porchRoute[i];
                point.y=GroundAt(point.x,point.z);
                p.porchRoute[i]=point;
            }
        }
    }

    bool Valid(Plot p,StreetPlace site,out string reason)
    {
        reason=null;
        foreach(var plant in p.border)
            if(plant.height>12 && site.Covers(plant.root)) { reason="Старое дерево";return false; }
        for(int i=-19;i<=22;i++)
        {
            var a=site.Point(i,0,-StreetPlace.HalfStrip);
            int s=p.lane.S(a.x,a.z);
            int edge=p.side*(p.lane.T(a.x,a.z)-p.lane.axis[s]);
            if(edge<=p.lane.half[s] || edge+2*StreetPlace.HalfStrip>=p.lane.front || Math.Abs(s-p.Entrance)<16)
            { reason="Не хватает ширины обочины или занят проезд";return false; }
            for(int v=0;v<=2*StreetPlace.HalfStrip;v+=3)
            {
                var cell=a+site.inward*v;
                var ground=new Site(this,cell.x,cell.z);
                Elevation(cell.x,cell.z,ground,out int liquid);
                if(ground.plot!=p || ground.asphalt || ground.DirtRoad || liquid!=0)
                { reason="Вода или проезжая часть";return false; }
            }
        }
        return true;
    }

    void WriteStreet(WorldColumn col)
    {
        if(!placeColumns.TryGetValue(new Vector2Int(col.x,col.z),out var list)) return;
        foreach(var place in list)
        {
            void Put(int a,int y,int b,byte material)
            {
                var cell=place.Point(a,y,b);
                if(cell.x>>4!=col.x || cell.z>>4!=col.z) return;
                col.ids[(cell.x&15)+((cell.z&15)<<4)+(cell.y<<8)]=material;
            }
            for(int a=-19;a<=22;a++)
            for(int b=-StreetPlace.HalfStrip;b<=StreetPlace.HalfStrip;b++)
            {
                for(int y=1;y<=ResidentLook.Clearance;y++) Put(a,y,b,0);
                Put(a,0,b,rock);
                if(Math.Abs(b)>StreetPlace.End) continue;
                if(a>=StreetPlace.Left && a<=StreetPlace.Right)
                {
                    bool leg=(a==StreetPlace.Left+1 || a==StreetPlace.Right-1) && Math.Abs(b)==StreetPlace.End-1;
                    for(int y=leg?1:StreetPlace.Height-1;y<=StreetPlace.Height;y++) Put(a,y,b,wood);
                }
                // По скамье за каждой парой. Между скамьёй и кромкой стола
                // свободны семь клеток даже у самого крупного жителя.
                if(StreetPlace.Bench(a))
                {
                    Put(a,StreetPlace.BenchHeight,b,wood);
                    if(Math.Abs(b)==StreetPlace.End-1)
                        for(int y=1;y<StreetPlace.BenchHeight;y++) Put(a,y,b,wood);
                }
            }
            if(place.alcove)
            {
                // Глухая стенка перекрывает взгляд и линию огня сбоку.
                // Со стороны колеи оба прохода между лавками и столом открыты.
                for(int b=-5;b<=5;b++) for(int y=1;y<=HouseFurniture.WicketHeight;y++) Put(-16,y,b,wood);
            }
            else
            {
                for(int y=1;y<=22;y++) Put(-17,y,0,wood);
                for(int y=15;y<=26;y++)
                for(int a=-19;a<=-7;a++)
                for(int b=-StreetPlace.HalfStrip;b<=StreetPlace.HalfStrip;b++)
                    if((a+16)*(a+16)+b*b+(y-20)*(y-20)<42) Put(a,y,b,leaves);
            }
        }
    }
}
