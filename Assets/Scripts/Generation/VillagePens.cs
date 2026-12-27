using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    internal sealed class Pen
    {
        internal readonly Shelter kind;
        internal readonly Species[] group;
        internal readonly RectInt bounds;
        internal readonly Vector3Int origin,across,inward;
        internal readonly int roofDepth,capacity,height,rail;
        internal bool Disused => group.Length==0;
        internal int Half => bounds.width/2;
        internal bool PrivatelyTethered => kind==Shelter.Kennel && (origin.x+origin.z)%3==0;
        internal Vector3Int Point(int x,int z) => origin+x*across+z*inward;
        internal Vector3Int Gate => Point(Half,0);
        internal Vector3Int Tether => Point(5,9);
        internal Vector3Int Place(int n)
        {
            if(n<0 || n>=group.Length) throw new ArgumentOutOfRangeException(nameof(n));
            int cols=kind switch { Shelter.Coop=>5,Shelter.Hutch=>4,Shelter.Cows=>3,_=>2 };
            int x=group.Length==1 ? Half : (n%cols+1)*bounds.width/(cols+1);
            return Point(x,kind==Shelter.Hutch ? 7+n/cols*5 : 10+n/cols*7);
        }

        internal static (int width,int depth,int roof,int capacity,int height,int rail) Profile(Shelter type) =>
            type switch
            {
                Shelter.Kennel => (27,33,12,1,8,7),
                Shelter.Coop => (35,46,16,15,14,7),
                Shelter.Birds => (35,47,17,6,14,7),
                Shelter.Hutch => (27,29,11,8,10,6),
                Shelter.Sty => (35,44,19,4,15,9),
                Shelter.Goats => (39,51,21,6,16,12),
                Shelter.Sheep => (39,51,21,6,16,10),
                Shelter.Cows => (55,62,27,6,21,12),
                Shelter.Bull => (39,55,24,1,21,13),
                Shelter.Stable => (41,57,25,1,22,12),
                _ => throw new ArgumentOutOfRangeException()
            };

        internal Pen(Shelter kind,Species[] group,RectInt bounds,Vector3Int origin,Vector3Int across,Vector3Int inward)
        {
            this.kind=kind;this.group=group;this.bounds=bounds;
            this.origin=origin;this.across=across;this.inward=inward;
            (_,_,roofDepth,capacity,height,rail)=Profile(kind);
            if(group.Length>capacity) throw new ArgumentException("Группа больше загона");
        }
    }
}

internal sealed partial class VillagePlan
{
    bool Allocate(Shelter role,Species[] group,List<int> occupied,int offset)
    {
        for(int i=0;i<occupied.Count;i++)
        {
            var p=plots[occupied[(offset+i)%occupied.Count]];
            if(p.farm.pens.Exists(pen=>pen.kind==role)) continue;
            if(role==Shelter.Bull && !p.farm.pens.Exists(pen=>pen.kind==Shelter.Cows)) continue;
            if(TryPen(p,role,group)) return true;
        }
        return false;
    }

    static bool TryPen(Plot p,Shelter role,Species[] group)
    {
        var specs=Pen.Profile(role);
        // Площадка за домом, перед ней поперечная дорожка. Слева — проход вдоль сарая.
        int front=Math.Max(196,p.houseRear+59);
        int right=p.end-p.start-9;
        var lane=p.lane;
        Vector3Int along=lane.vertical ? Vector3Int.forward : Vector3Int.right;
        Vector3Int inward=(lane.vertical ? Vector3Int.right : Vector3Int.forward)*p.side;
        var start=lane.Point(p.start,lane.axis[p.Entrance]+lane.front*p.side)+Vector3Int.up;
        for(int pass=0;pass<2;pass++)
        for(int x=61;x+specs.width<=right;x+=4)
        {
            var r=new RectInt(x,front,specs.width,specs.depth);
            var pad=new RectInt(x-5,front-10,r.width+10,r.height+15);
            if(pad.Overlaps(p.pile) || pad.Overlaps(p.bath) || pad.Overlaps(p.shed) ||
                p.farm.pens.Exists(other=>pad.Overlaps(other.bounds))) continue;
            bool fits=true;
            for(int s=p.start+x;s<p.start+r.xMax;s++)
                if(r.yMax+9>p.Back(s)+p.Offset(s)) { fits=false; break; }
            if(!fits) continue;
            bool flip=pass==1;
            var origin=start+along*(flip?r.xMax-1:x)+inward*front;
            if(role==Shelter.Kennel && pass==0 && (p.house.seed&1)==0) continue;
            p.farm.pens.Add(new Pen(role,group,r,origin,flip?-along:along,inward));
            return true;
        }
        return false;
    }

    sealed partial class Plot
    {
        internal bool StockClear(int u,int d,int padding=0)
        {
            if(farm==null) return false;
            foreach(var pen in farm.pens)
            {
                var r=pen.bounds;
                if(u>=r.xMin-padding && u<r.xMax+padding && d>=r.yMin-padding && d<r.yMax+padding) return true;
            }
            return false;
        }
        internal bool StockPath(int u,int d)
        {
            if(farm==null || farm.pens.Count==0) return false;
            int front=farm.pens[0].bounds.yMin;
            if(u>=52 && u<=60 && d>=houseRear-1 && d<front) return true;
            foreach(var pen in farm.pens)
                if(u>=52 && u<=pen.bounds.xMin+pen.Half+4 && d>=front-9 && d<front) return true;
            return false;
        }
    }
}

internal sealed partial class VillagePlan
{
    // Координаты внутри постройки считаются от левого края створки со стороны двора.
    bool StockYard(Plot plot,Vector2Int local,byte[] cells,int at)
    {
        foreach(var pen in plot.farm.pens)
        {
            var r=pen.bounds;
            if(!r.Contains(local)) continue;
            int x=local.x-r.xMin,z=local.y-r.yMin;
            if(pen.across.x+pen.across.z<0) x=r.width-1-x;
            int side=Math.Abs(x-pen.Half), back=r.height-1-z;
            void Put(int y,byte id) => cells[at+((Ground+y)<<8)]=id;
            void Wall(int h) { for(int y=1;y<=h;y++) Put(y,wood); }
            bool ruin=pen.Disused && plot.house.condition>=HousePlan.Condition.Abandoned;
            Put(0,dirt);
            if(back<pen.roofDepth)
            {
                int top=pen.height+1+(pen.Half-side)/3;
                int door=pen.kind==Shelter.Kennel ? 3 : pen.kind==Shelter.Coop ? 4 : 7;
                if(back==0 || side==pen.Half || back==pen.roofDepth-1 && side>door)
                    Wall(ruin && x<pen.Half ? 4 : top-1);
                else if(back==pen.roofDepth-1)
                    for(int y=pen.height;y<top;y++) Put(y,wood);
                else if(back==3 && x>3 && x<r.width-4)
                {
                    // Насесты, ясли, перегородки стойл.
                    if(pen.kind==Shelter.Coop) { Put(4,wood); if(x%6==0) Wall(4); }
                    else if(pen.kind!=Shelter.Kennel) Wall(2);
                }
                else if(pen.kind==Shelter.Cows && x%18==0 && back<13) Wall(7);
                if(!ruin || x>pen.Half) Put(top,pen.kind==Shelter.Kennel ? wood : rock);
                return true;
            }
            if(z==0 && side==7) Wall(HouseFurniture.WicketHeight+1);
            else if(z==0 && side>7 || side==pen.Half)
            {
                if(!ruin || (x+z)%8>2) Wall(pen.rail);
            }
            else if(x==5 && z==9 && pen.PrivatelyTethered) Wall(5);
            else if(x>=2 && x<=6 && z>=3 && z<=6 && pen.kind!=Shelter.Hutch)
            {
                if(x==2 || x==6 || z==3 || z==6) Wall(2);
                else Put(1,pen.kind==Shelter.Birds && !pen.Disused ? water : wood);
            }
            return true;
        }
        return false;
    }
}
