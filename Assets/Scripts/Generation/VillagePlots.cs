using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    const int Bin=128, Stride=Size/Bin;
    readonly List<Plot>[] nearby=new List<Plot>[Stride*Stride];
    readonly Plot[] plots;

    // Межи остаются прямыми, фасад повторяет улицу. Дальний край огорода
    // срезан под своим углом. Дом и его погреб сохраняют прямые углы.
    sealed class Plot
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
                int near=lane.axis[s]+side*16;
                int far=lane.axis[s]+side*(Front+Back(s));
                lo=Math.Min(lo,Math.Min(near,far));
                hi=Math.Max(hi,Math.Max(near,far));
            }
            bounds=lane.vertical ? new RectInt(lo,start,hi-lo+1,width) : new RectInt(start,lo,width,hi-lo+1);
        }

        internal int Back(int s) => depth+skew*(s-start)/(end-start);
        // Полоса сада за постройками и вдоль межи. В заброшенном дворе
        // молодая поросль занимает и бывшие грядки.
        internal bool Garden(int s,int v)
        {
            int u=s-start,back=Back(s);
            if (v<156 || v>=back-7 || u<8 || u>=end-start-8) return false;
            if (u<=36 && house.household==HousePlan.Household.Couple && v<203) return false;
            if (house.condition>=HousePlan.Condition.Abandoned) return true;
            return v>=back-36-(house.seed%40) || u<34;
        }

        internal Vector3Int Center(SimRandom rnd)
        {
            int s=(start+end)/2+rnd.Ri(13)-6;
            int face=int.MinValue;
            for (int i=s-HousePlan.X;i<=s+HousePlan.X;i++) face=Math.Max(face,side*lane.axis[i]);
            return lane.Point(s,side*(face+Front+36+rnd.Ri(25)));
        }
    }

    bool Fits(Plot p,List<Plot> existing)
    {
        var b=p.bounds;
        if (b.Overlaps(new RectInt(FarmX,FarmZ,195,376)) ||
            b.Overlaps(new RectInt(pondX-200,pondZ-130,401,261))) return false;
        for (int x=b.xMin;x<b.xMax;x++)
            if (b.yMax>channel[x]-banks[x]-32) return false;
        foreach (var other in existing)
            if (other.lane!=p.lane && b.Overlaps(other.bounds)) return false;
        foreach (var road in lanes)
        {
            if (road==p.lane) continue;
            int lo=road.S(b.xMin,b.yMin),hi=road.S(b.xMax,b.yMax);
            int min=road.T(b.xMin,b.yMin),max=road.T(b.xMax,b.yMax);
            for (int i=Math.Max(road.start,lo-22);i<=Math.Min(road.end,hi+22);i++)
                if (road.axis[i]>=min-22 && road.axis[i]<=max+22) return false;
        }
        return true;
    }

    Plot[] Subdivide(SimRandom rnd)
    {
        var all=new List<Plot>(60);
        var old=lanes[1];
        all.Add(new Plot(old,Middle-60,120,1,206,14));
        // Два ряда растут от разных точек. В узких местах сначала укорачиваем
        // огород, затем оставляем просвет и продолжаем за перекрёстком.
        void Row(Lane lane,int side,int s,int direction,int limit,int goal)
        {
            while (all.Count<goal && direction*(limit-s)>=116)
            {
                int width=Math.Min(116+rnd.Ri(44),Math.Abs(limit-s));
                int start=direction>0 ? s : s-width;
                int depth=220+rnd.Ri(151),skew=rnd.Ri(37)-18;
                var plot=new Plot(lane,start,width,side,depth,skew);
                if (!Fits(plot,all))
                {
                    plot=new Plot(lane,start,width,side,202,0);
                    if (!Fits(plot,all)) { s+=direction*30; continue; }
                }
                all.Add(plot);
                s+=direction*(width+(rnd.Ri(8)==0 ? 34+rnd.Ri(66) : 0));
            }
        }
        var highway=lanes[0];
        var lower=lanes[2];
        var link=lanes[3];
        var field=lanes[4];
        int cut=Middle-35-rnd.Ri(110);
        Row(old,1,Middle+60,1,old.end,7+rnd.Ri(5));
        Row(old,1,Middle-60,-1,old.start,16);
        Row(old,-1,cut,-1,old.start,22);
        Row(old,-1,cut,1,old.end,28);
        Row(highway,-1,Road+275,-1,Road-1930,35);
        Row(highway,1,Road+260,-1,Road-1930,41);
        int join=branchSide>0 ? lower.start : lower.end,turn=branchSide>0 ? lower.end : lower.start;
        Row(lower,-1,join,branchSide,turn,48);
        Row(lower,1,join,branchSide,turn,52);
        Row(link,1,link.end,-1,link.start,55);
        Row(link,-1,link.end,-1,link.start,56);
        int fork=branchSide>0 ? field.end : field.start,far=branchSide>0 ? field.start : field.end;
        Row(field,1,fork,-branchSide,far,59);
        Row(field,-1,fork,-branchSide,far,60);
        // Южный выезд остаётся свободен от поймы и поперечных проездов.
        for (int side=-1;side<=1;side+=2)
            Row(highway,side,Road-1930,-1,Road-3550,60);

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

    Plot FindPlot(int x,int z,ref int clearance,out int street)
    {
        street=0;
        var list=nearby[x/Bin+z/Bin*Stride];
        if (list==null) return null;
        foreach (var p in list)
        {
            int s=p.lane.S(x,z),i=Math.Clamp(s,p.start,p.end-1);
            int d=p.side*(p.lane.T(x,z)-p.lane.axis[i]);
            int edge=Math.Max(Math.Abs(s-i),Math.Max(16-d,d-Front-p.Back(i)));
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
        return d>=Front ? p.house : null;
    }

    internal Vector3Int StreetPoint(HousePlan h)
    {
        var lane=Array.Find(plots,p=>p.house==h).lane;
        int s=lane.S(h.entry.x,h.entry.z);
        return lane.Point(s,lane.axis[s]);
    }
}
