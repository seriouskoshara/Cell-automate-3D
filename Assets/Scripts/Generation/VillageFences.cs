using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    const int BorderLength=5, BorderRadius=3;
    static int BorderReach(int height) => height>12 ? TreeGenerator.Reach(BorderLength,BorderRadius) : 5;

    sealed partial class Plot
    {
        internal readonly List<(Vector3Int root,int height)> border=new();
        internal bool wireFront,wireSide;
        internal readonly HashSet<Vector3Int> netPosts=new();

        // Планируем один раз для всего участка. Не расходуем случайные числа
        // разметки улиц и домов. Соседние колонки получают одни и те же корни.
        internal void PlanBorder(Lane highway)
        {
            var random=new SimRandom((uint)house.seed);
            random.Seed(18,start);
            wireFront=random.Ri(10)<4;
            wireSide=wireFront || random.Ri(10)<7;
            bool wild=house.condition>=HousePlan.Condition.Abandoned;
            int width=end-start;

            void Plant(int u,int v,int height)
            {
                bool tree=height>12;
                int reach=BorderReach(height);
                int s=start+u;
                if (u<reach || u>=width-reach || Walk(s,v,reach) || WellWalk(s,v,reach) ||
                    u>LeftPost-reach && u<RightPost+reach && v+Offset(s)<shed.yMin+reach) return;
                var p=lane.Point(s,lane.axis[s]+side*(lane.front+v));
                if (lane==highway) p.y+=RoadLift(highway.Edge(p.x,p.z));
                if (house.condition!=HousePlan.Condition.Vacant &&
                    Math.Abs(p.x-house.center.x)<=house.halfX+reach &&
                    Math.Abs(p.z-house.center.z)<=house.halfZ+reach) return;
                foreach (var other in border)
                {
                    int gap=tree && other.height>12 ? 18 : tree || other.height>12 ? 8 : 5;
                    if ((p-other.root).sqrMagnitude<gap*gap) return;
                }
                border.Add((p,height));
            }

            // Деревья с внутренней стороны, подальше от воздушной линии.
            if (random.Ri(5)!=0) Plant(width-17-random.Ri(3),wild ? 15+random.Ri(6) : 39+random.Ri(6),24+random.Ri(10));
            if (random.Ri(3)==0) Plant(53+random.Ri(13),15+random.Ri(6),22+random.Ri(9));

            // Кусты группами по обе стороны палисадника, с пропусками между ними.
            for (int u=29;u<width-6;u+=wild ? 15 : 22)
            {
                if (!wild && random.Ri(5)==0) continue;
                int v=random.Ri(2)==0 ? -4 : 5;
                int count=1+random.Ri(wild ? 4 : 3);
                for (int i=0;i<count;i++)
                    Plant(u+6*i+random.Ri(3),v+random.Ri(2),5+random.Ri(wild ? 7 : 5));
            }
            // Вдоль боковой межи оставляем поленницу, колодец и проезд к сараю.
            for (int v=17;v<Back(end-6)-12;v+=8+random.Ri(6))
            {
                int d=v+Offset(end-6);
                if (d>=pile.yMin-8 && d<pile.yMax+8 || Math.Abs(d-well.y)<=17) continue;
                if (random.Ri(10)<(wild ? 8 : 4)) Plant(width-6,v,5+random.Ri(6));
            }
        }
    }

    void BorderPlants(WorldColumn c,TreeGenerator trees)
    {
        int x=c.x*16,z=c.z*16;
        var list=nearby[x/Bin+z/Bin*Stride];
        if (list==null) return;
        foreach (var plot in list)
        foreach (var (root,height) in plot.border)
        {
            int reach=BorderReach(height);
            if (root.x<x-reach || root.x>x+15+reach || root.z<z-reach || root.z>z+15+reach) continue;
            if (height>12) trees.Grow(root,TreeGenerator.Kind.Orchard,height,BorderRadius,6,BorderLength);
            else trees.Shrub(root,height);
        }
    }

    internal readonly List<(Vector3Int a,Vector3Int b)> nets=new();
    // Створка идёт по хорде между настоящими столбами, даже на повороте.
    internal readonly struct Wicket
    {
        internal readonly Vector3Int anchor,strike;
        internal readonly Vector3 center,across;
        internal readonly float width,swing;
        internal Vector3 Pivot => center-across*(width*.5f);

        internal Wicket(Vector3Int anchor,Vector3Int strike,bool vertical)
        {
            this.anchor=anchor;
            this.strike=strike;
            Vector3 span=strike-anchor;
            across=span.normalized;
            // При открывании в сторону прохода нужен дополнительный ход
            // до края тропы, иначе свободный конец останется поперёк неё.
            swing=Vector3.SignedAngle(across,vertical ? Vector3.forward : Vector3.right,Vector3.up);
            // Вычитаем проекции двух половинок квадратных столбов.
            width=span.magnitude-Math.Abs(across.x)-Math.Abs(across.z);
            center=(Vector3)anchor+span*.5f+new Vector3(.5f,HouseFurniture.WicketHeight*.5f,.5f);
        }
    }

    internal readonly List<Wicket> wickets=new();

    // Одинаковые точки задают и деревянные стойки, и границы полотен.
    void PlanFences()
    {
        foreach (var plot in plots)
        {
            var lane=plot.lane;
            int last=plot.end-1;
            Vector3Int Point(int s,int v) => lane.Point(s,lane.axis[s]+plot.side*(lane.front+v));
            void Row(int from,int to,Func<int,Vector3Int> point,bool front=false)
            {
                Vector3Int? previous=null;
                for (int i=from;i<=to;i++)
                {
                    if (front && plot.Opening(i)) { previous=null; continue; }
                    if (i!=from && i!=to && (i-from)%14!=0 && !(front && plot.Jamb(i))) continue;
                    var p=point(i);
                    plot.netPosts.Add(p);
                    if (previous is Vector3Int a && (p-a).sqrMagnitude>=4 &&
                        (!after || !CrossesWall(a,p)))
                        nets.Add((a,p));
                    previous=p;
                }
            }
            var left=plot.Front(plot.start+Plot.LeftPost)+Vector3Int.up;
            var right=plot.Front(plot.start+Plot.RightPost)+Vector3Int.up;
            if (!after || !CrossesWall(left,right))
                wickets.Add(new Wicket(left,right,lane.vertical));
            if (plot.wireFront) Row(plot.start,last,plot.Front,true);
            if (!plot.wireSide) continue;
            Row(plot.start,last,s=>Point(s,plot.Back(s)));
            Row(0,plot.Back(plot.start),v=>Point(plot.start,v));
            Row(Math.Max(0,plot.sharedDepth+1),plot.Back(last),v=>Point(last,v));
        }
    }

    bool Fence(WorldColumn c,int at,Plot plot,int s,int v)
    {
        int u=s-plot.start;
        int depth=plot.Back(s),index=at+(Ground<<8);
        bool front=v==0,back=v==depth;
        bool edge=u==0 || s==plot.end-1 && v>plot.sharedDepth;
        bool worn=plot.house.condition>=HousePlan.Condition.Abandoned;
        if (v<=2 && plot.Opening(s)) return false;
        if (!front && !back && !edge)
        {
            // На поворотах продлеваем обе жерди внутрь двора до соседней доски.
            bool rear=v>=depth-2;
            if (v>2 && !rear || (rear ? plot.wireSide : plot.wireFront) || worn) return false;
            bool Join(int d)
            {
                int next=s+d;
                if (next<plot.start || next>=plot.end) return false;
                int offset=plot.side*(plot.lane.axis[next]-plot.lane.axis[s]);
                if (rear) return plot.Back(next)+offset<=v;
                return offset>=v && !plot.Opening(next);
            }
            if (!Join(-1) && !Join(1)) return false;
            c.ids[index+3*256]=c.ids[index+9*256]=wood;
            return true;
        }
        bool mesh=front ? plot.wireFront : plot.wireSide;
        var p=plot.lane.Point(s,plot.lane.axis[s]+plot.side*(plot.lane.front+v));
        if (front && plot.Jamb(s) || plot.netPosts.Contains(p))
        {
            for (int y=1;y<=ChainLink.Height+1;y++) c.ids[index+(y<<8)]=wood;
            return true;
        }
        if (mesh) return true;
        int along=edge ? v : u;
        bool post=along%14==0 || edge && (front || back);
        int height=11+(plot.house.seed&1);
        if (post)
        {
            for (int y=1;y<=height+1;y++) c.ids[index+(y<<8)]=wood;
            return true;
        }
        bool picket=(along&1)==0 && (!worn || VoxelRenderer.Hash(along/5,plot.house.seed,edge ? 1 : 0)>=.31f);
        if (worn && picket) height-=Mathf.RoundToInt(3*VoxelRenderer.Hash(along,plot.house.seed,2));
        for (int y=1;y<=height;y++)
            if (picket || y==3 || y==9) c.ids[index+(y<<8)]=wood;
        return true;
    }
}
