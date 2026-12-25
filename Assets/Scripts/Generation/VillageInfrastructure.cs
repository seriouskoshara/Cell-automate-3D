using System;
using System.Collections.Generic;
using UnityEngine;

// Дорожное покрытие, мост, линии электропередачи и хозяйственный двор.
internal sealed partial class VillagePlan
{
    internal const int HighwayY=Ground+3;

    // У асфальта четыре клетки ровной обочины. Затем на каждые три
    // клетки ширины приходится одна клетка спуска к исходному грунту.
    static int RoadLift(int edge) => edge<=4 ? HighwayY-Ground : Math.Max(0,(13-edge)/3);

    void RoadBed(byte[] ids,int top,int x,int z,int junction)
    {
        ids[top]=Pavement(x,z,junction);
        ids[top-256]=gravel;
        ids[top-512]=ids[top-768]=sand;
    }

    byte Pavement(int x,int z,int junction=int.MaxValue)
    {
        int dx=Math.Abs(x-MainX(z));
        int half=lanes[0].half[z];
        // У съездов прерываем краевую линию, на перекрёстках оставляем
        // площадку для поворота. Бордюр моста сам обозначает край.
        if (junction<=1) return asphalt;
        if (dx==half-1 && junction>6 && Math.Abs(z-bridgeZ)>BridgeHalfLength)
            return paint;
        bool dash=z%40<14;
        bool middle=laneCount==4 ? dx==1 : dx==0 && dash;
        bool divider=laneCount==4 && dx==half/2 && dash;
        return middle || divider ? paint : asphalt;
    }

    bool OnBridge(int x,int z) => Math.Abs(z-bridgeZ)<=BridgeHalfLength && Math.Abs(x-MainX(bridgeZ))<=BridgeHalfWidth;

    void Bridge(byte[] ids,int at,int x,int z,int bed)
    {
        int dx=Math.Abs(x-MainX(bridgeZ)),dz=Math.Abs(z-bridgeZ);
        int edge=BridgeHalfWidth-dx;
        void Put(int y,byte id) => ids[at+((HighwayY+y)<<8)]=id;
        // Тротуары и парапет за пределами всех полос. Сквозные перила
        // соединены со стойками и бордюром, в том числе на стыках чанков.
        Put(0,dx<=lanes[0].radius ? Pavement(x,z) : rock);
        Put(-1,rock);
        if (edge<=playerWidth+1) Put(1,rock);
        if (edge==0)
        {
            bool post=dz%8==0 || dz==BridgeHalfLength;
            for (int y=2;y<=6;y++)
                if (post || y==4 || y==6) Put(y,wood);
        }
        // Устои на сухом берегу и две поперечные опоры с отдельными
        // стойками у краёв русла. В середине сохраняется свободное течение.
        int bank=dz-RiverHalfWidth;
        if (bank>=6)
        {
            // За стенкой устоя — подсыпка. По бокам её держат крылья.
            bool wall=bank<=9 || edge<=1;
            for (int y=bed-HighwayY;y<=-2;y++) Put(y,wall ? rock : gravel);
            return;
        }
        bool bent=Math.Abs(dz-RiverHalfWidth*2/3)<=2;
        bool beam=edge==2 || dx%laneWidth<=1;
        if (beam || bent) Put(-2,rock);
        if (bent && (edge>=2 && edge<=5 || dx%laneWidth<=2))
            for (int y=bed-HighwayY;y<=-3;y++) Put(y,rock);
    }

    readonly PowerLineSettings lines;
    internal int WireId => lines.wireId;
    internal readonly List<(Vector3Int a,Vector3Int b,float sag)> cables=new();

    sealed partial class Plot
    {
        internal readonly List<Vector3Int> poles=new();
    }

    static Vector3Int Pole(Plot plot,int s) => plot.lane.Point(s,plot.lane.axis[s]+plot.lane.front-5);
    static Vector3Int Arm(Plot plot) => plot.lane.vertical ? Vector3Int.right : Vector3Int.forward;
    int WireOffset(int index) => index*lines.spacing-(lines.count-1)*lines.spacing/2;

    void Span(Vector3Int first,Vector3Int last,Vector3Int across)
    {
        for (int i=0;i<lines.count;i++)
        {
            var offset=Vector3Int.up*(lines.height+1)+across*WireOffset(i);
            var a=first+offset;
            var b=last+offset;
            if (after && CrossesWall(a,b)) continue;
            float percent=Mathf.Lerp(lines.minSag,lines.maxSag,VoxelRenderer.Hash(a.x,seed,a.z));
            float sag=Mathf.Min(lines.height-1,(b-a).magnitude*percent*.01f);
            cables.Add((a,b,sag));
        }
    }

    void PlanCables()
    {
        foreach (var plot in plots)
        {
            if (plot.side<0) continue;
            bool vacant=plot.house.condition==HousePlan.Condition.Vacant;
            if (lines.followPlots)
            {
                var first=Pole(plot,plot.start);
                var last=Pole(plot,plot.sharedDepth<0 ? plot.end-1 : plot.end);
                plot.poles.Add(first);
                if (plot.sharedDepth<0) plot.poles.Add(last);
                if (!vacant) Span(first,last,Arm(plot));
                continue;
            }
            // В ручном режиме шаг отсчитываем вдоль всего непрерывного ряда.
            // Разрывы улицы и пустующие участки не перекрываем проводами.
            bool SameRow(Plot p) => p.side>0 && p.lane==plot.lane && p.house.condition!=HousePlan.Condition.Vacant;
            if (vacant || Array.Exists(plots,p=>SameRow(p) && p.end==plot.start)) continue;
            var row=new List<Plot> { plot };
            while (Array.Find(plots,p=>SameRow(p) && p.start==row[row.Count-1].end) is Plot next)
                row.Add(next);
            int length=row[row.Count-1].end-1-plot.start;
            int spans=Math.Max(1,Mathf.RoundToInt((float)length/lines.step));
            var previous=Pole(plot,plot.start);
            plot.poles.Add(previous);
            int index=0;
            for (int n=1;n<=spans;n++)
            {
                int s=plot.start+Mathf.RoundToInt((float)n*length/spans);
                while (s>=row[index].end) index++;
                var site=row[index];
                if (site.Opening(s) || site.Jamb(s))
                    s=site.start+(s<=site.Entrance ? Plot.LeftPost-2 : Plot.RightPost+2);
                var current=Pole(site,s);
                site.poles.Add(current);
                Span(previous,current,Arm(site));
                previous=current;
            }
        }
    }

    internal bool CrossesWall(Vector3Int a,Vector3Int b)
    {
        if (!after) return false;
        int steps=Math.Max(Math.Abs(a.x-b.x),Math.Abs(a.z-b.z))*2;
        for (int i=0;i<=steps;i++)
        {
            var p=Vector3Int.RoundToInt(Vector3.Lerp(a,b,(float)i/steps))-impact;
            float radius=Mathf.Sqrt(p.x*p.x+p.z*p.z);
            if (RingDistance(radius)<=8 || Spoke(Math.Abs(Math.Abs(p.x)-Math.Abs(p.z)),radius)) return true;
        }
        return false;
    }

    // Координаты относительно начала хозяйственного проезда.
    static bool StopAt(int x,int z) => x>=44 && x<=64 && z>=47 && z<=72;
    static bool BarnAt(int x,int z) => x>=104 && x<=242 && z>=98 && z<=516 && (z-98)%150<=118;

    // Съезд начинается на самой кромке проезда. Оставляем запас
    // для поворота и не ставим здесь придорожные кусты и валуны.
    static int FarmAccess(int dz)
    {
        int stop=Math.Abs(dz-60)-11;
        int gate=157+150*Math.Clamp((dz-82)/150,0,2);
        return Math.Min(stop,Math.Abs(dz-gate)-17);
    }

    void Infrastructure(WorldColumn c)
    {
        int x0=c.x*16,z0=c.z*16;
        // Поперечина может заходить в соседнюю колонку, обрезаем по клеткам.
        void Post(Vector3Int foot,Vector3Int across)
        {
            for (int k=WireOffset(0);k<=WireOffset(lines.count-1);k++)
            {
                var p=foot+across*k;
                if ((uint)(p.x-x0)>=16 || (uint)(p.z-z0)>=16) continue;
                int at=(p.z-z0)*16+p.x-x0;
                for (int y=k==0 ? 1 : lines.height;y<=lines.height;y++)
                    c.ids[at+((Ground+y)<<8)]=(byte)lines.poleId;
                if ((k-WireOffset(0))%lines.spacing==0)
                    c.ids[at+((Ground+lines.height+1)<<8)]=(byte)lines.insulatorId;
            }
        }
        var list=nearby[x0/Bin+z0/Bin*Stride];
        if (lines.enabled && list!=null)
            foreach (var plot in list)
                foreach (var foot in plot.poles) Post(foot,Arm(plot));
        int end=FarmX;
        int edge=32+FarmLane.radius;
        if (x0+15<end+edge || x0>end+242 || z0+15<FarmZ+47 || z0>FarmZ+516) return;
        for (int at=0;at<256;at++)
        {
            int dx=x0+(at&15)-end,dz=z0+(at>>4)-FarmZ;
            void Put(int y,byte id) => c.ids[at+((Ground+y)<<8)]=id;
            if (dx<edge || dx>242 || dz<47 || dz>516) continue;
            if (dx<(dz<=72 ? 44 : 104))
            {
                if (FarmAccess(dz)<=Math.Max(0,edge+4-dx))
                {
                    Put(1,0);
                    Put(0,dx<44 ? gravel : rock);
                }
                continue;
            }
            // Остановка у поворота, затем мастерская, склад и разобранная ферма.
            if (StopAt(dx,dz))
            {
                Put(1,0);
                Put(0,rock);
                bool endPanel=dz==47 || dz==72;
                if (dx==64 || endPanel)
                {
                    bool upright=endPanel && (dx==44 || dx==64 || dx==54) || dx==64 && dz==60;
                    for (int y=1;y<=23;y++)
                        if (upright || dx>=53 && y>=3 && y<=20) Put(y,upright ? wood : rock);
                }
                else if (dx>=60)
                {
                    if (dx==62 && (dz-52)%8==0) for (int y=1;y<=4;y++) Put(y,wood);
                    Put(5,wood);
                }
                Put(24,rock);
                if (dx==44 && dz>=50 && dz<=69) for (int y=25;y<=27;y++) Put(y,rock);
                continue;
            }
            if (!BarnAt(dx,dz)) continue;
            int building=(dz-98)/150;
            int local=(dz-98)%150;
            Put(1,0);
            Put(0,rock);
            bool doorway=dx<104+HouseLayout.Masonry && Math.Abs(local-59)<=15;
            bool post=(dx-104)%23==0 && local%59==0;
            bool sideWall=local<HouseLayout.Masonry || local>118-HouseLayout.Masonry;
            bool outer=dx<104+HouseLayout.Masonry || dx>242-HouseLayout.Masonry || sideWall;
            if (outer || post)
            {
                int height=building==2 && dx>150 ? 6 : 30;
                // В мастерской свет нужен над верстаками, на складе только
                // под потолком. Простенки совпадают с шагом стропил.
                int bay=(dx-104)%23;
                bool window=sideWall && bay>=4 && bay<=18;
                for (int y=1;y<=height;y++)
                {
                    if (doorway && y<=23) continue;
                    if (window && y>=(building==0 ? 12 : 21) && y<=26)
                    {
                        if (local!=0 && local!=118) continue;
                        if (bay==11 || y==20) Put(y,wood);
                        else if (building!=2) Put(y,glass);
                    }
                    else Put(y,post ? wood : rock);
                }
            }
            else if (local<23 || local>95)
            {
                // Верстаки, штабеля и уцелевшие перегородки стойл.
                if (building==0 && dx%39<27 && (local<=9 || local>=109))
                {
                    if (dx%39==0 || dx%39==26) for (int y=1;y<=5;y++) Put(y,wood);
                    Put(6,wood);
                }
                if (building==1 && dx%24<17)
                    for (int y=1;y<=9+dx/24%4;y++) Put(y,wood);
                if (building==2 && dx%15==0)
                {
                    if (local==1 || local==22 || local==96 || local==117)
                        for (int y=1;y<=8;y++) Put(y,wood);
                    Put(5,wood); Put(8,wood);
                }
            }
            if (building!=2 || dx<=150)
            {
                int ridge=33+(59-Math.Abs(local-59))/(building==0 ? 6 : 4);
                if (dx==104 || dx==242 || building==2 && dx==150)
                    for (int y=31;y<ridge;y++) Put(y,wood);
                if ((dx-104)%23==0) Put(30,wood);
                Put(ridge-1,wood); Put(ridge,rock);
            }
        }
    }
}
