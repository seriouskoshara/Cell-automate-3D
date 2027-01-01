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
        internal bool wire;
        internal Finish fencePaint;
        internal readonly HashSet<Vector3Int> netPosts=new();

        // Планируем один раз для всего участка. Не расходуем случайные числа
        // разметки улиц и домов. Соседние колонки получают одни и те же корни.
        internal void PlanBorder()
        {
            var random=new SimRandom((uint)house.seed);
            random.Seed(18,house.estate?.yard??start);
            wire=random.Ri(10)<4 && !shareLeft && !shareRight;
            bool wild=house.condition>=HousePlan.Condition.Abandoned;
            fencePaint=wire ? Finish.Zinc : random.Ri(10) switch
            {
                _ when wild=>Finish.Ash,
                <2=>Finish.Blue, <4=>Finish.Sage, <6=>Finish.Oxide,
                <8=>Finish.Dado, 8=>Finish.Cream, _=>Finish.Oak
            };
            int width=end-start;
            if(house.estate!=null)random.Seed(19,house.estate.plants);

            void Plant(int u,int v,int height)
            {
                bool tree=height>12;
                int reach=BorderReach(height);
                int s=start+u;
                if (u<reach || u>=width-reach || NearPath(u,v,reach) ||
                    u>Left-reach && u<Right+reach && v+Offset(s)<shed.yMin+reach) return;
                var p=lane.Point(s,lane.axis[s]+side*(lane.front+v));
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

    internal readonly List<ChainLink.Frame> nets=new();
    readonly Dictionary<Vector2Int,List<(int frame,int step,Vector3Int cell)>> rails=new();
    readonly Dictionary<Vector3Int,int> extendedPosts=new();

    void PlanNet(Vector3Int a, Vector3Int b)
    {
        int index=nets.Count;
        int rise=a.y==b.y && VoxelRenderer.Hash(a.x,seed+81,a.z)<.42f ? 1 : 0;
        var frame=new ChainLink.Frame(a,b,rise);
        // Рама горизонтальна. Низкую стойку доводим до верхней перекладины,
        // учитывая оба пролёта, которые могут сходиться на этой стойке.
        var low=a.y<b.y ? a : b;
        int height=frame.Top-low.y;
        if(height>ChainLink.PostHeight &&
            (!extendedPosts.TryGetValue(low,out int previous) || height>previous))
            extendedPosts[low]=height;
        nets.Add(frame);
        for (int step=1;step<frame.steps;step++)
        {
            var p=frame.Cell(step,frame.bottom);
            var column=new Vector2Int(p.x>>4,p.z>>4);
            if (!rails.TryGetValue(column,out var cells)) rails.Add(column,cells=new());
            cells.Add((index,step,p));
        }
    }

    void WriteRails(WorldColumn column)
    {
        if (!rails.TryGetValue(new Vector2Int(column.x,column.z),out var cells)) return;
        foreach (var (index,step,p) in cells)
        {
            var frame=nets[index];
            int at=((p.z&15)<<4)+(p.x&15);
            column.ids[at+(frame.bottom<<8)]=steel;
            column.ids[at+(frame.Top<<8)]=steel;
            if (step!=1 && step!=frame.steps-1) continue;
            for (int y=frame.bottom+1;y<frame.Top;y++) column.ids[at+(y<<8)]=steel;
        }
    }

    // В сетке каждая часть рамы разрушается отдельно. Внешний профиль
    // следует прямой между опорами, в том числе на изгибах улицы.
    internal bool FrameAt(int x,int y,int z,byte id,out ChainLink.Frame frame,out int step)
    {
        frame=default; step=0;
        if (id!=steel || !rails.TryGetValue(new Vector2Int(x>>4,z>>4),out var cells)) return false;
        foreach (var part in cells)
        {
            if (part.cell.x!=x || part.cell.z!=z) continue;
            frame=nets[part.frame];
            step=part.step;
            if (y==frame.Top || y==frame.bottom ||
                (step==1 || step==frame.steps-1) && y>frame.bottom && y<frame.Top) return true;
        }
        return false;
    }

    // Створка идёт по хорде между настоящими столбами, даже на повороте.
    internal readonly struct Wicket
    {
        internal readonly Vector3Int anchor,strike;
        internal readonly Vector3 center,across;
        internal readonly float width,swing;
        internal readonly Finish finish;
        internal Vector3 Pivot => center-across*(width*.5f);
        internal Vector3Int BaseCell(int i)
        {
            var p=Vector3Int.FloorToInt(center+across*(i+.5f-Mathf.RoundToInt(width)*.5f));
            p.y=anchor.y;
            return p;
        }

        internal Wicket(Vector3Int anchor,Vector3Int strike,bool vertical,Finish finish)
        {
            this.finish=finish;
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
    internal readonly List<Wicket> stockGates=new();

    // Одинаковые точки задают и стальные стойки, и границы полотен.
    void PlanFences()
    {
        foreach (var plot in plots)
        {
            var lane=plot.lane;
            int last=plot.end-1;
            foreach(var pen in plot.farm.pens)
            {
                if(pen.Disused) continue;
                var span=(lane.vertical ? Vector3Int.forward : Vector3Int.right)*7;
                var a=pen.Gate-span;
                var b=pen.Gate+span;
                if(!after || !CrossesWall(a,b))
                    stockGates.Add(new Wicket(a,b,lane.vertical,(plot.house.seed&1)==0?Finish.Oak:Finish.Ash));
            }
            Vector3Int Point(int s,int v) => lane.Point(s,lane.axis[s]+plot.side*(lane.front+v));
            void Row(int from,int to,Func<int,Vector3Int> point,bool front=false,bool back=false)
            {
                // Делим целый отрезок между углами и воротами, чтобы у
                // косяков не оставалось обрезков шириной в одну клетку.
                void Section(int first,int lastPoint)
                {
                    if (lastPoint<first) return;
                    int count=Math.Max(1,Mathf.RoundToInt((lastPoint-first)/14f));
                    var a=point(first);
                    plot.netPosts.Add(a);
                    for (int i=1;i<=count;i++)
                    {
                        var b=point(first+Mathf.RoundToInt((float)(lastPoint-first)*i/count));
                        plot.netPosts.Add(b);
                        if ((b-a).sqrMagnitude>=25 && (!after || !CrossesWall(a,b))) PlanNet(a,b);
                        a=b;
                    }
                }
                if(plot.waterPath && (front || back))
                {
                    Section(from,plot.start+5);
                    if(front)
                    {
                        Section(plot.start+15,plot.start+plot.Left);
                        Section(plot.start+plot.Right,to);
                    }
                    else Section(plot.start+15,to);
                }
                else if (!front) Section(from,to);
                else
                {
                    Section(from,plot.start+plot.Left);
                    Section(plot.start+plot.Right,to);
                }
            }
            var left=plot.Front(plot.start+plot.Left)+Vector3Int.up;
            var right=plot.Front(plot.start+plot.Right)+Vector3Int.up;
            if (!after || !CrossesWall(left,right))
            {
                var gate=new Wicket(left,right,lane.vertical,plot.fencePaint);
                wickets.Add(gate);
                // Хорда на изгибе улицы может выйти за линию ограды.
                for (int i=0;i<Mathf.RoundToInt(gate.width);i++)
                {
                    var p=gate.BaseCell(i);
                    plot.sill.Add(new Vector2Int(p.x,p.z));
                }
            }
            if (!plot.wire) continue;
            Row(plot.start,last,plot.Front,true);
            Row(plot.start,last,s=>Point(s,plot.Back(s)),back:true);
            Row(0,plot.Back(plot.start),v=>Point(plot.start,v));
            Row(Math.Max(0,plot.sharedDepth+1),plot.Back(last),v=>Point(last,v));
        }
    }

    bool Fence(WorldColumn c,int index,Plot plot,int s,int v)
    {
        int u=s-plot.start;
        int depth=plot.Back(s);
        bool front=v==0,back=v==depth;
        bool edge=u==0 || s==plot.end-1 && v>plot.sharedDepth;
        bool worn=plot.house.condition>=HousePlan.Condition.Abandoned;
        if (v<=2 && plot.Opening(s)) return false;
        if(plot.Gap(u,v)) return false;
        if (!front && !back && !edge)
        {
            // На поворотах продлеваем обе жерди внутрь двора до соседней доски.
            bool rear=v>=depth-2;
            if (v>2 && !rear || plot.wire || worn) return false;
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
        var p=plot.lane.Point(s,plot.lane.axis[s]+plot.side*(plot.lane.front+v));
        bool netPost=plot.netPosts.Contains(p);
        if (front && plot.Jamb(s) || netPost)
        {
            int top=netPost && extendedPosts.TryGetValue(p,out int extended) ? extended : ChainLink.PostHeight;
            for (int y=1;y<=top;y++) c.ids[index+(y<<8)]=netPost ? steel : wood;
            return true;
        }
        if (plot.wire) return true;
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
