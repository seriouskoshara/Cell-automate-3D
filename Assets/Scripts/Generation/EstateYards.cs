using System;
using System.Collections.Generic;
using UnityEngine;
using Condition=HousePlan.Condition;

internal sealed partial class VillagePlan
{
    internal enum ServiceKind { Barn, Garage, Greenhouse, Privy, Hay, SummerKitchen, Canopy, Shower, Hives,
        Frame, Shed, Compost, Gazebo, Pump, Workshop, Box, Coop, BreadOven, Tank, Fuel, Cellar }
    internal static readonly string[] ServiceNames={"Амбар","Гараж","Теплица","Уборная","Сеновал","Летняя кухня",
        "Навес","Душ","Ульи","Остов теплицы","Дровник","Компост","Беседка","Насосная","Мастерская",
        "Ящики","Старый курятник","Летняя печь","Дождевая бочка","Бак с маслом","Погреб с погребицей"};
    internal readonly struct ServiceLot
    {
        internal readonly ServiceKind kind;
        internal readonly RectInt rect;
        internal string title=>ServiceNames[(int)kind];
        internal Vector2Int threshold=>new(rect.x+rect.width/2,rect.y+1);
        internal ServiceLot(ServiceKind kind,RectInt rect){this.kind=kind;this.rect=rect;}
    }
    sealed partial class Plot
    {
        internal readonly List<ServiceLot> buildings=new();
        internal bool hasHay;
        internal readonly List<(Vector2Int a,Vector2Int b)> walks=new();
        internal bool shareLeft,shareRight,mirror;
        internal RectInt footprint;
        internal int landWidth=>end-start;
        internal int across(int u)=>mirror?landWidth-u-1:u;
        internal int pick(int slot,int count)=>EstatePlan.Roll(house.estate?.yard??house.seed,slot,count);
        internal Vector3Int Position(EstatePlan p,bool hero)
        {
            int W=landWidth;
            int R(int slot,int count)=>EstatePlan.Roll(p.yard,slot,count);
            mirror=!hero && p.address!=11 && p.address!=9 && p.years<=5 && R(10,2)!=0;
            int max=(W-p.width)/2-8;
            int curb=Math.Min(25+R(11,12),max);
            EntranceOffset=across(curb);
            int half=p.width/2;
            int mid=Math.Clamp(W/2+R(12,21)-10,curb+half+12,W-1-half-27);
            int s=start+across(mid);
            // Выбираем самое близкое к улице сухое пятно по всей ширине постройки.
            int face=int.MinValue;
            for(int j=s-half-2;j<=s+half+2;j++)face=Math.Max(face,side*lane.axis[j]);
            int near=face+lane.front+p.depth/2;
            int setback=p.pattern is 3 or 10 ? 25 : 23+R(13,20);
            return lane.Point(s,hero?Math.Max(Middle,near+24):side*(near+setback));
        }
        internal void Arrange()
        {
            var ctr=Local(house.center.x,house.center.z);
            houseRear=ctr.y+house.Z;
            footprint=new RectInt(ctr.x-house.X,ctr.y-house.Z,2*house.X+1,2*house.Z+1);
            foundation=footprint;
            int g=EntranceOffset;
            int shedFront=Math.Max(houseRear+20,146+pick(14,30));
            int w=workshop?41:35;
            shed=new RectInt(g-w/2,shedFront,w,workshop?54:43);
            // Напротив хозяйственного проезда, по другую сторону дома.
            int edge=across(landWidth-17);
            well=new Vector2Int(edge,Math.Max(Offset(start+edge)+118+pick(15,35),houseRear+25));
            int rear=well.y+24;
            int front=Offset(start+edge)+40;
            int gap=mirror?footprint.xMin:landWidth-footprint.xMax;
            int length=34+pick(17,12);
            pile=new RectInt(edge-9,rear,18,length);
            if(gap>=44&&pick(16,2)==0||!FitsLand(pile,5))pile.y=front;
            if(house.household==HousePlan.Household.Couple || pick(18,3)==0){
                int z=shed.yMax+21;
                var proposed=new RectInt(g-17,z,35,47);
                if(FitsLand(proposed,5))bath=proposed;
            }
        }
        internal bool FitsLand(RectInt r,int gap)
        {
            if(r.xMin<gap||r.xMax>landWidth-gap)return false;
            for(int s=start+r.xMin;s<start+r.xMax;s++)
                if(r.y<Offset(s)+gap||r.yMax+gap>Offset(s)+Back(s))return false;
            return true;
        }
        internal bool Gap(int u,int v)=>v>=267&&v<282&&(u==0&&shareLeft||u==landWidth-1&&shareRight);
        internal bool ServiceNear(int x,int z,int reach)
        {
            foreach(var b in buildings){
                var r=b.rect;
                if(x>=r.x-reach && x<r.xMax+reach && z>=r.y-reach && z<r.yMax+reach)return true;
            }
            return false;
        }
        internal void PlanOutbuildings(bool control)
        {
            var e=house.estate;
            if(house.condition==Condition.Vacant)return;
            // Опоры мотоцикла и двух снятых с колёс кузовов из ControlDetail.
            if(control && farm.lot==3)lane.plan.LevelLot(this,new RectInt(7,36,5,15));
            if(control && farm.lot==11)
            {
                lane.plan.LevelLot(this,new RectInt(4,41,11,25));
                lane.plan.LevelLot(this,new RectInt(4,76,11,25));
            }
            int mid=footprint.x+house.X;
            // Жёсткие ограничения проверяем на реальной кривой границе. Сравниваем
            // допустимые варианты по длине пути и предпочтению ближней/дальней зоны.
            bool Place(ServiceKind kind,int w,int d,bool close)
            {
                RectInt best=default;
                int score=int.MaxValue;
                bool privy=kind==ServiceKind.Privy,cellar=kind==ServiceKind.Cellar;
                int first=cellar?houseRear+19:close?houseRear+12:235;
                int preferred=privy?Math.Min(depth-d-19,238+pick(5001,102)):first;
                int sideGoal=across(25+pick(5002,25));
                void Consider(int x,int z,int gap,int approach)
                {
                    var r=new RectInt(x,z,w,d);
                    var pad=new RectInt(x-gap,z-approach,w+gap*2,d+gap+approach);
                    if(!FitsLand(r,10)||pad.Overlaps(shed)||bath.width>0&&pad.Overlaps(bath)||
                       pad.Overlaps(pile)||pad.Overlaps(new RectInt(well.x-9,well.y-9,19,19))||
                       pad.Overlaps(new RectInt(mid-10,houseRear,21,14))||
                       pad.Overlaps(footprint)||pad.Overlaps(new RectInt(EntranceOffset-7,0,15,shed.y))||
                       (shareLeft&&pad.xMin<=74||shareRight&&pad.xMax>=landWidth-16)&&pad.yMin<=292&&pad.yMax>=255||
                       farm.pens.Exists(p=>pad.Overlaps(p.bounds))||buildings.Exists(b=>pad.Overlaps(b.rect)))return;
                    int cost=Math.Abs(x+w/2-mid)+Math.Abs(z-preferred)*2;
                    if(privy){
                        // Ищем тихий край за хозяйственными постройками, с другой
                        // стороны от колодца. В тесном дворе отступаем от межи.
                        int distance=Math.Abs(x+w/2-well.x)+Math.Abs(z+d/2-well.y);
                        cost=Math.Abs(x+w/2-sideGoal)+Math.Abs(z-preferred)+4*Math.Max(0,164-distance);
                    }
                    if(cellar)cost+=Math.Max(0,33-Math.Abs(x+w/2-mid))*2;
                    if(cost<score){score=cost;best=r;}
                }
                for(int i=0;i<(privy||cellar?144:80);i++){
                    int x=18+pick(200+(int)kind*200+i,landWidth-w-29);
                    int z=privy?houseRear+52+pick(5200+i,Math.Max(1,depth-houseRear-52-d-8)):
                        first+pick(300+(int)kind*200+i,cellar?113:close?98:Math.Max(30,depth-first-d));
                    Consider(x,z,15,18);
                }
                // На коротком дворе со скотником и баней полоса за домом
                // бывает узкой. Проверяем каждую позицию, оставляя проход
                // по бокам и место для открывания двери наружу.
                if(best.width==0&&(privy||cellar&&e?.cause==EstatePlan.Loss.Flood)){
                    // На покинутых участках первые 16 клеток вдоль межи могут
                    // понадобиться тропе через пролом к воде.
                    int left=house.condition==Condition.InUse?10:16;
                    for(int z=houseRear+16;z<=depth+Math.Abs(skew)-d;z++)
                        for(int x=left;x<=landWidth-w-10;x++)Consider(x,z,10,15);
                }
                if(best.width==0)return false;
                buildings.Add(new ServiceLot(kind,best));
                hasHay|=kind==ServiceKind.Hay;
                return true;
            }
            // Сначала размещаем необходимые дворовые постройки. Уборная не
            // участвует в лотерее малых построек и не появляется дважды.
            if(house.condition<=Condition.Empty||house.condition==Condition.Abandoned&&pick(151,3)!=0){
                if(!Place(ServiceKind.Privy,15,18,false)&&house.condition==Condition.InUse)
                    e?.issues.Add("Нет места для уборной");
            }
            bool flooded=e?.cause==EstatePlan.Loss.Flood&&house.condition==Condition.Abandoned;
            if(flooded||control&&farm.lot is 0 or 4||pick(5003,100)<(e?.vocation=="role.farmer"?55:31)){
                if(!Place(ServiceKind.Cellar,25,49,true)&&flooded){
                    int index=e.events.FindIndex(ev=>ev.change==EstatePlan.Causes[(int)e.cause]);
                    if(index>=0)e.events[index]=(4,"Весной вода стояла во дворе");
                }
            }
            if(e==null)return;
            ServiceKind primary=e.pattern switch{
                0=>ServiceKind.Greenhouse,1=>ServiceKind.Shower,2=>ServiceKind.Coop,3=>ServiceKind.Garage,
                4=>ServiceKind.SummerKitchen,5=>ServiceKind.Gazebo,6=>ServiceKind.Hives,7=>ServiceKind.Barn,
                8=>ServiceKind.Shed,9=>ServiceKind.Pump,10=>ServiceKind.Workshop,11=>ServiceKind.Greenhouse,
                12=>ServiceKind.Frame,_=>ServiceKind.Hay};
            if(house.condition>=Condition.Abandoned)primary=pick(150,2)==0?ServiceKind.Frame:ServiceKind.Shed;
            if(e.occupied)Place(workshop?ServiceKind.Fuel:ServiceKind.Tank,9,9,true);
            if(!workshop){
                int w=primary is ServiceKind.Hives or ServiceKind.Pump or ServiceKind.Shower?17:31;
                Place(primary,w,primary==ServiceKind.Greenhouse?47:w+6,false);
            }
            if(pick(152,2)==0){
                var extra=(ServiceKind)pick(153,18);
                if(extra!=ServiceKind.Privy)Place(extra,25,28,false);
            }
        }
    }
    void ShareGardens()
    {
        foreach(var p in plots){
            if(!p.house.estate.occupied||p.house.estate.repair<1||p.house.estate.era<4)continue;
            var neighbor=Array.Find(plots,q=>q.lane==p.lane&&q.side==p.side&&q.start==p.end);
            if(neighbor==null||neighbor.house.condition is not (Condition.Empty or Condition.Abandoned) ||
                neighbor.house.estate.years<2||p.pick(90,3)==0)continue;
            bool Free(Plot q){
                foreach(var pen in q.farm.pens)if(pen.bounds.yMax>=255)return false;
                return q.bath.yMax<255;
            }
            if(!Free(p)||!Free(neighbor))continue;
            p.shareRight=true;neighbor.shareLeft=true;
            neighbor.house.estate.usedGarden=true;
            neighbor.house.estate.events.Add((4,$"Огородом пользуется двор №{p.farm.lot}"));
        }
    }
    // Снимок для редактора. Координаты передней ограды остаются мировыми.
    internal PlotView InspectEstate(int lot)
    {
        var p=plots[lot];
        int[] front=new int[p.landWidth];
        for(int i=0;i<front.Length;i++)front[i]=p.Offset(p.start+i);
        return new PlotView{width=p.landWidth,depth=p.depth,skew=p.skew,gate=p.Entrance-p.start,
            home=p.footprint,well=p.well,wood=p.pile,shed=p.shed,bath=p.bath,buildings=p.buildings,
            paths=p.walks,pens=p.farm.pens,front=front};
    }
    internal sealed class PlotView
    {
        internal int width,depth,skew,gate;
        internal int[] front;
        internal RectInt home,wood,shed,bath;
        internal Vector2Int well;
        internal List<ServiceLot> buildings;
        internal List<(Vector2Int a,Vector2Int b)> paths;
        internal List<Pen> pens;
    }
}
