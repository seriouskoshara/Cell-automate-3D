using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    const int Bin=128, Stride=Size/Bin;
    readonly List<Plot>[] nearby=new List<Plot>[Stride*Stride];
    readonly Plot[] plots;

    // Межи остаются прямыми, фасад повторяет улицу. Дальний край огорода
    // срезан под своим углом. Здания стоят на прямоугольной сетке мира.
    sealed partial class Plot
    {
        internal readonly Lane lane;
        internal readonly int start,end,side,depth,skew;
        internal readonly RectInt bounds;
        internal HousePlan house;
        internal int sharedDepth;

        internal Plot(Lane lane,int start,int width,int side,int depth,int skew)
        {
            this.lane=lane;
            this.start=start;
            this.side=side;
            this.depth=depth;
            this.skew=skew;
            end=start+width;
            int lo=int.MaxValue,hi=int.MinValue;
            for (int s=start;s<end;s++)
            {
                int near=lane.axis[s]+side*(lane.half[s]+1);
                int far=lane.axis[s]+side*(lane.front+Back(s));
                lo=Math.Min(lo,Math.Min(near,far));
                hi=Math.Max(hi,Math.Max(near,far));
            }
            bounds=lane.vertical ? new RectInt(lo,start,hi-lo+1,width) : new RectInt(start,lo,width,hi-lo+1);
        }

        // Начало координат на линии калитки. Улица изгибается, поэтому
        // смещение от её оси берём только в точке привязки каждой постройки.
        internal RectInt shed,bath,pile,foundation;
        internal Vector2Int well;
        internal int houseRear;
        internal int Offset(int s) => side*(lane.axis[s]-lane.axis[Entrance]);
        internal Vector2Int Local(int x,int z) =>
            new(lane.S(x,z)-start,side*(lane.T(x,z)-lane.axis[Entrance])-lane.front);

        internal void PlanBuildings()
        {
            if(house.estate!=null){Arrange();return;}
            int width=end-start;
            int right=Offset(end-17);
            // Между домом и дровами оставляем одиннадцать клеток для подхода к
            // колодцу. В тесном дворе переносим штабель за колодец.
            int gap=width-26-Local(house.center.x,house.center.z).x-house.X-1;
            pile=new RectInt(width-26,right+(gap>=11 ? 54 : 179),20,47);
            well=new Vector2Int(width-17,right+156);
            int face=Math.Max(Offset(start+48),Offset(start+133));
            foundation=new RectInt(48,face+32,86,71);

            var center=Local(house.center.x,house.center.z);
            houseRear=center.y+house.Z;
            footprint=new RectInt(center.x-house.X,center.y-house.Z,2*house.X+1,2*house.Z+1);
            int shedFront=170;
            if (house.household==HousePlan.Household.Couple)
            {
                // На коротком участке учитываем ближайшую точку задней ограды
                // по всей ширине бани. Оставляем проход между ней и сараем.
                const int bathWidth=42,bathDepth=53;
                int front=242;
                for (int s=start+8;s<start+8+bathWidth;s++)
                    front=Math.Min(front,Offset(s)+Back(s)-bathDepth-3);
                // На крутом повороте дальний угол дома может занять часть двора.
                int w=houseRear>=front ? Math.Min(bathWidth,center.x-house.X-9) : bathWidth;
                bath=new RectInt(8,front,w,bathDepth);
                shedFront=Math.Min(shedFront,front-48-12);
            }
            shed=new RectInt(6,shedFront,35,48);
        }

        // Центр калитки совпадает с тропой к дому и сараю.
        int EntranceOffset=22;
        internal const int LeftPost=22-HouseFurniture.WicketWidth/2-1,
            RightPost=LeftPost+HouseFurniture.WicketWidth+1;
        internal int Left=>EntranceOffset-HouseFurniture.WicketWidth/2-1;
        internal int Right=>Left+HouseFurniture.WicketWidth+1;
        internal int Entrance => start+EntranceOffset;
        internal int Door => lane.S(house.entry.x,house.entry.z);
        internal bool Opening(int s) => s>start+Left && s<start+Right;
        internal bool Jamb(int s) => s==start+Left || s==start+Right;
        internal Vector3Int Front(int s) => lane.Point(s,lane.axis[s]+side*lane.front);

        internal int Back(int s) => depth+skew*(s-start)/(end-start);
        // Полоса сада за постройками и вдоль межи. В заброшенном дворе
        // молодая поросль занимает и бывшие грядки.
        internal bool Garden(int s,int v)
        {
            int u=s-start,back=Back(s);
            if (v<234 || v>=back-7 || u<8 || u>=end-start-8) return false;
            int reach=TreeGenerator.Reach(7,4);
            if(ServiceNear(u,v+Offset(s),reach) || house.estate?.usedGarden==true && u>50 && u<103 || StockClear(u,v+Offset(s),reach) || PathAt(u,v)!=YardPath.None) return false;
            if (u>=pile.xMin-reach && v+Offset(s)<pile.yMax+reach) return false;
            if (u<shed.xMax+reach && v+Offset(s)<shed.yMax+reach) return false;
            if (bath.width>0 && u<bath.xMax+reach && v+Offset(s)<bath.yMax+reach) return false;
            if (house.condition>=HousePlan.Condition.Abandoned) return true;
            return v>=back-36-(house.seed%40) || u<51;
        }

        internal Vector3Int Center(SimRandom rnd,Vector2Int extents,bool hero)
        {
            // Оставляем свободными проезд и сарай слева, поленницу и колодец справа.
            int s=hero ? Middle : Math.Clamp((start+end)/2+rnd.Ri(13)-6,
                start+41+extents.x,end-27-extents.x);
            int face=int.MinValue;
            for (int i=s-extents.x;i<=s+extents.x;i++) face=Math.Max(face,side*lane.axis[i]);
            int near=face+lane.front+extents.y;
            return lane.Point(s,hero ? Math.Max(Middle,near+24) : side*(near+Math.Max(22,17+rnd.Ri(29))));
        }
    }

    bool Fits(Plot p,List<Plot> existing)
    {
        var b=p.bounds;
        if (b.xMin<96 || b.yMin<96 || b.xMax>=Size-96 || b.yMax>=Size-96) return false;
        if (b.Overlaps(new RectInt(FarmX,FarmZ,276,560)) ||
            b.Overlaps(new RectInt(pondX-pondWidth*3/2,pondZ-pondDepth*3/2,pondWidth*3+1,pondDepth*3+1))) return false;
        for (int x=b.xMin;x<b.xMax;x++)
            if (b.yMax>channel[x]-banks[x]-32 && b.yMin<=channel[x]+banks[x]+32) return false;
        bool Overlap(Plot other) => other.lane==p.lane
            ? other.side==p.side && p.start<other.end && p.end>other.start
            : b.Overlaps(other.bounds);
        foreach (var other in existing)
            if (Overlap(other)) return false;
        foreach (var place in commons)
            if (Overlap(place.plot)) return false;
        foreach (var road in lanes)
        {
            if (road==p.lane) continue;
            int lo=road.S(b.xMin,b.yMin),hi=road.S(b.xMax,b.yMax);
            int min=road.T(b.xMin,b.yMin),max=road.T(b.xMax,b.yMax);
            int margin=road.maxHalf+10;
            for (int i=Math.Max(road.start,lo-margin);i<=Math.Min(road.end,hi+margin);i++)
                if (road.axis[i]>=min-margin && road.axis[i]<=max+margin) return false;
        }
        return true;
    }

    Plot[] Subdivide(SimRandom rnd)
    {
        var all=new List<Plot>(60);
        var old=lanes[1];
        all.Add(new Plot(old,Middle-90,180,1,309,21));
        // Два ряда растут от разных точек. В узких местах сначала укорачиваем
        // огород, затем оставляем просвет и продолжаем за перекрёстком.
        void Row(Lane lane,int side,int s,int direction,int limit,int goal)
        {
            // 41 клетка для хозяйственного проезда, по 54 от оси
            // самого широкого дома и 27 для правого края двора.
            const int minWidth=41+2*54+27;
            while (all.Count<goal && direction*(limit-s)>=minWidth)
            {
                int width=Math.Clamp(174+rnd.Ri(66),minWidth,Math.Abs(limit-s));
                int start=direction>0 ? s : s-width;
                int depth=330+rnd.Ri(226),skew=rnd.Ri(55)-27;
                var plot=new Plot(lane,start,width,side,depth,skew);
                if (!Fits(plot,all))
                {
                    plot=new Plot(lane,start,width,side,303,0);
                    if (!Fits(plot,all)) { s+=direction*30; continue; }
                }
                all.Add(plot);
                s+=direction*(width+(rnd.Ri(8)==0 ? 34+rnd.Ri(66) : 0));
            }
        }
        var highway=lanes[0];
        int cut=Middle-35-rnd.Ri(110);
        int oldGoal=data.controlStreet ? 28 : 18+rnd.Ri(17);
        int front=oldGoal/2+2;
        Row(old,1,Middle+90,1,old.end,front/2-2+rnd.Ri(5));
        Row(old,1,Middle-90,-1,old.start,front);
        Row(old,-1,cut,-1,old.start,(front+oldGoal)/2);
        Row(old,-1,cut,1,old.end,oldGoal);

        if (BothBanks)
        {
            int start=bridgeZ+riverSide*(BridgeHalfLength+24);
            int limit=Road+riverSide*3050;
            int count=all.Count+4+rnd.Ri(6);
            Row(highway,-1,start,riverSide,limit,count-2);
            Row(highway,1,start,riverSide,limit,count);
        }
        // Часть дворов вдоль шоссе, остальные растут от примыканий.
        for (int side=-1;side<=1;side+=2)
            Row(highway,side,Road+riverSide*260,-riverSide,Road-riverSide*1950,all.Count+3+rnd.Ri(4));

        void Settle(Lane lane,int goal)
        {
            int dir=Math.Sign(lane.to-lane.from),side=2*rnd.Ri(2)-1;
            Row(lane,side,lane.from,dir,lane.to,(all.Count+goal+1)/2);
            Row(lane,-side,lane.from,dir,lane.to,goal);
        }
        // Сначала распределяем дворы между улицами, затем занимаем
        // оставшиеся свободные отрезки. Обход повторно не заселяет тот же адрес.
        for (int i=RoadCount-1;i>=2 && all.Count<60;i--)
        {
            if (lanes[i]==FarmLane) continue;
            Settle(lanes[i],Math.Min(60,all.Count+3+rnd.Ri(6)));
        }
        for (int i=1;i<RoadCount && all.Count<60;i++)
            if (lanes[i]!=FarmLane) Settle(lanes[i],60);
        for (int side=-1;side<=1;side+=2)
            Row(highway,side,Road+riverSide*260,-riverSide,Road-riverSide*3300,60);

        foreach (var plot in all)
        {
            var neighbor=all.Find(p=>p.lane==plot.lane && p.side==plot.side && p.start==plot.end);
            plot.sharedDepth=neighbor==null ? -1 : neighbor.Back(plot.end)
                +plot.side*(plot.lane.axis[plot.end]-plot.lane.axis[plot.end-1]);
            var b=plot.bounds;
            for (int z=(b.yMin-96)/Bin;z<=(b.yMax+96)/Bin;z++)
            for (int x=(b.xMin-96)/Bin;x<=(b.xMax+96)/Bin;x++)
                (nearby[x+z*Stride]??=new List<Plot>()).Add(plot);
        }
        return all.ToArray();
    }

    Plot FindPlot(int x,int z,ref int clearance,out int street,bool includeShoulder=false)
    {
        street=0;
        var list=nearby[x/Bin+z/Bin*Stride];
        if (list==null) return null;
        foreach (var p in list)
        {
            int s=p.lane.S(x,z),i=Math.Clamp(s,p.start,p.end-1);
            int d=p.side*(p.lane.T(x,z)-p.lane.axis[i]);
            // Только для рисунка травы продолжаем подход через условную границу
            // дороги до ближайшего колеса. Центральный гребень остаётся общим.
            if (includeShoulder && s==i && d>0 && d<=p.lane.half[s] && p.lane.tracks!=null)
            {
                ref readonly var section=ref p.lane.tracks[s-p.lane.start];
                if (p.side*(p.lane.T(x,z)-section.center)>section.wheel)
                {
                    street=d;
                    return p;
                }
            }
            int edge=Math.Max(Math.Abs(s-i),Math.Max(p.lane.half[i]+1-d,d-p.lane.front-p.Back(i)));
            clearance=Math.Min(clearance,edge);
            if (edge!=0) continue;
            street=d;
            return p;
        }
        return null;
    }

    internal HousePlan Lot(int x,int z)
    {
        int clearance=int.MaxValue;
        var p=FindPlot(x,z,ref clearance,out int d);
        return p!=null && d>=p.lane.front ? p.house : null;
    }

    internal Vector3Int StreetPoint(HousePlan h)
    {
        var plot=Array.Find(plots,p=>p.house==h);
        var lane=plot.lane;
        int s=plot.Entrance;
        var point=lane.Point(s,lane.axis[s]);
        point.y=WalkHeight(point.x,point.z);
        return point;
    }
}
