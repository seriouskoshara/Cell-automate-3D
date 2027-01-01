using System;
using System.Collections.Generic;
using UnityEngine;

// Дорожное покрытие, мост и хозяйственный двор.
internal sealed partial class VillagePlan
{
    internal const int HighwayY=Ground+3;
    int RoadDeck(int x,int z) => GroundAt(x,z)+(HighwayY-Ground);

    // За четырьмя клетками обочины насыпи даём восемь клеток на спуск.
    // Складываем два уклона до округления, в том числе на изгибах трассы.
    static float RoadLift(int edge) => edge<=4 ? HighwayY-Ground : Math.Max(0,12-edge)*.375f;
    static int Flare(int distance,int radius) => distance>=radius ? 0 :
        radius-Mathf.RoundToInt(Mathf.Sqrt(distance*(2*radius-distance)));

    // Длина по дробной оси и проекция на касательную. Наискосок штрихи
    // остаются той же длины и заканчиваются поперёк направления движения.
    struct HighwaySection
    {
        internal float center, distance, cos, sin;
        internal bool protectedZone;
        internal float Along(int x) => distance+(x-center)*sin;
    }
    readonly HighwaySection[] highwaySections=new HighwaySection[Size];
    readonly HashSet<int> omittedDashes=new();

    void MeasureHighway(Func<int,float> curve,int crossing)
    {
        for (int z=0;z<Size;z++)
        {
            ref var row=ref highwaySections[z];
            row.center=curve(z);
            float slope=(curve(z+2)-curve(z-2))*.25f;
            row.cos=1/Mathf.Sqrt(1+slope*slope);
            row.sin=slope*row.cos;
        }
        highwaySections[crossing].distance=crossing;
        for (int step=-1;step<=1;step+=2)
        for (int z=crossing+step;(uint)z<Size;z+=step)
        {
            ref var row=ref highwaySections[z];
            ref readonly var prev=ref highwaySections[z-step];
            float dx=row.center-prev.center;
            row.distance=prev.distance+step*Mathf.Sqrt(1+dx*dx);
        }
    }

    void ProtectApproaches()
    {
        int Distance(int x,int z)
        {
            int edge=int.MaxValue;
            foreach (var j in junctions)
                if (j.parent==0) edge=Math.Min(edge,lanes[j.child].Edge(x,z));
            return edge;
        }
        for (int z=0;z<Size;z++)
        {
            int x=MainX(z);
            int half=lanes[0].half[z];
            if (Math.Abs(z-bridgeZ)<=BridgeHalfLength+28 || Distance(x,z)<=half+28)
                highwaySections[z].protectedZone=true;
            // Если конец штриха заходит на перекрёсток, убираем штрих
            // целиком, иначе на повороте останется одна белая клетка.
            int side=laneCount==4 ? 1 : 0;
            for (int i=-side;i<=side;i+=2)
            {
                int line=x+i*(half/2);
                float d=highwaySections[z].Along(line);
                if (Mathf.Repeat(d,40)<10 && Distance(line,z)<=6)
                    omittedDashes.Add(3*Mathf.FloorToInt(d/40)+i);
            }
        }
        foreach (var plot in plots)
            if (plot.lane==lanes[0])
                for (int z=plot.Entrance-22;z<=plot.Entrance+22;z++)
                    highwaySections[z].protectedZone=true;
    }

    enum Wear { Clean, Wheel, Patch, Seam, Hole }

    Wear AsphaltWear(int x,int z,bool finish=true)
    {
        ref readonly var row=ref highwaySections[z];
        float along=row.Along(x);
        float lateral=(x-row.center)*row.cos;
        int lane=Mathf.FloorToInt(lateral/laneWidth);
        if (lane< -laneCount/2 || lane>=laneCount/2) return Wear.Clean;
        float offset=lateral-(lane+.5f)*laneWidth;
        float tire=playerWidth*.85f;
        if (!row.protectedZone)
        {
            // Своя фаза и сторона колеса у каждой полосы. Кромка выбоины
            // дробится, а вырезанная под заплату карта остаётся прямоугольной.
            float station=along+31*lane;
            int n=Mathf.FloorToInt(station/96);
            float kind=VoxelRenderer.Hash(lane+3,seed+109,n);
            if (kind<.46f)
            {
                float a=VoxelRenderer.Hash(lane+3,seed+67,n);
                float b=VoxelRenderer.Hash(lane+3,seed+83,n);
                float d=station-96*n-20-56*a;
                float u=offset-(b<.5f ? -tire : tire);
                if (kind<.15f)
                {
                    float radius=1.25f+1.05f*b;
                    float r=(u*u+d*d*.58f)/(radius*radius);
                    if (r<2.6f)
                    {
                        r+=.55f*(VoxelRenderer.Hash(x,seed+37,z)-.5f);
                        if (r<.84f) return Wear.Hole;
                        if (r<1.85f) return Wear.Seam;
                    }
                }
                else if (finish)
                {
                    float side=kind<.32f ? Math.Abs(u)-laneWidth*.18f : Math.Abs(offset)-laneWidth*.39f;
                    float edge=Math.Max(side,Math.Abs(d)-4-9*b);
                    if (edge<0) return edge>-.72f ? Wear.Seam : Wear.Patch;
                }
            }
        }
        if (!finish) return Wear.Clean;
        float polish=Mathf.PerlinNoise(noise+lane*7,along*.024f);
        return Math.Abs(Math.Abs(offset)-tire)<.25f+1.2f*polish ? Wear.Wheel : Wear.Clean;
    }

    byte HighwaySurface(int x,int z,int junction)
    {
        byte id=Pavement(x,z,junction);
        // Скол только верхнего слоя. Щебень остаётся опорой на клетку ниже.
        return id==asphalt && AsphaltWear(x,z,false)==Wear.Hole ? (byte)0 : id;
    }

    void RoadBed(byte[] ids,int top,int x,int z,int junction)
    {
        ids[top]=HighwaySurface(x,z,junction);
        ids[top-256]=gravel;
        ids[top-512]=ids[top-768]=sand;
    }

    byte Pavement(int x,int z,int junction=int.MaxValue)
    {
        int center=MainX(z),dx=Math.Abs(x-center),side=Math.Sign(x-center);
        int half=lanes[0].half[z];
        // У съездов прерываем краевую линию, на перекрёстках оставляем
        // площадку для поворота. Бордюр моста сам обозначает край.
        if (junction<=1) return asphalt;
        // На диагонали соединяем белые клетки гранью. Краевую линию
        // расширяем внутрь, двойную наружу, сохраняя просвет по оси.
        if (dx>=half-3 && dx<half && junction>12 && Math.Abs(z-bridgeZ)>BridgeHalfLength)
        {
            int EdgeAt(int row) => side*(MainX(row)-center)+lanes[0].half[row]-1;
            if (dx==half-1 || z>0 && dx>=EdgeAt(z-1) || z+1<Size && dx>=EdgeAt(z+1))
                return paint;
        }
        if (laneCount==4 && (dx==1 || dx==2 &&
            (z>0 && side*(MainX(z-1)-center)>0 || z+1<Size && side*(MainX(z+1)-center)>0)))
            return paint;
        if (dx!=(laneCount==4 ? half/2 : 0)) return asphalt;
        float d=highwaySections[z].Along(x);
        return Mathf.Repeat(d,40)<10 && !omittedDashes.Contains(3*Mathf.FloorToInt(d/40)+side)
            ? paint : asphalt;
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

    internal bool CrossesWall(Vector3Int a,Vector3Int b)
    {
        if (!after) return false;
        int steps=Math.Max(Math.Abs(a.x-b.x),Math.Abs(a.z-b.z))*2;
        for (int i=0;i<=steps;i++)
        {
            var p=Vector3Int.RoundToInt(Vector3.Lerp(a,b,(float)i/steps))-impact;
            float radius=Mathf.Sqrt(p.x*p.x+p.z*p.z);
            if (Shell(radius)) return true;
        }
        return false;
    }

    // Координаты относительно начала хозяйственного проезда.
    static bool StopAt(int x,int z) => x>=44 && x<=64 && z>=47 && z<=72;
    static bool BarnAt(int x,int z) => x>=104 && x<=242 && z>=98 && z<=516 && (z-98)%150<=118;

    // У каждого корпуса своё основание. Проезд и съезды между ними
    // следуют склону, как и примыкающая к ним грунтовка.
    void LevelInfrastructure()
    {
        void FarmPad(int x,int z,int width,int depth)
        {
            var r=new RectInt(FarmX+x,FarmZ+z,width,depth);
            LevelPad(r,GroundAt(r.x+width/2,r.y+depth/2));
        }
        FarmPad(44,47,21,26);
        for(int i=0;i<3;i++) FarmPad(104,98+i*150,139,119);
        if(lines.enabled) FarmPad(67,86,23,29);
        foreach(var place in commons) LevelCommon(place);
    }

    // Съезд начинается на самой кромке проезда. Оставляем запас
    // для поворота и не ставим здесь придорожные кусты и валуны.
    static int FarmAccess(int dz)
    {
        int stop=Math.Abs(dz-60)-11;
        int gate=157+150*Math.Clamp((dz-82)/150,0,2);
        return Math.Min(stop,Math.Abs(dz-gate)-17);
    }

    bool FarmDrive(int dx,int dz)
    {
        int from=dx-32-FarmLane.radius;
        if (from<0 || dz<47 || dz>516 || dx>=(dz<=72 ? 44 : 104)) return false;
        return FarmAccess(dz)<=Flare(from,dz<=72 ? 4 : 10);
    }

    void Infrastructure(WorldColumn c)
    {
        int x0=c.x*16,z0=c.z*16;
        int end=FarmX;
        int edge=32+FarmLane.radius;
        if (x0+15<end+edge || x0>end+242 || z0+15<FarmZ+47 || z0>FarmZ+516) return;
        for (int at=0;at<256;at++)
        {
            int dx=x0+(at&15)-end,dz=z0+(at>>4)-FarmZ;
            if (dx<edge || dx>242 || dz<47 || dz>516) continue;
            int floor=at+(GroundAt(FarmX+dx,FarmZ+dz)<<8);
            void Put(int y,byte id) => c.ids[floor+(y<<8)]=id;
            if (dx<(dz<=72 ? 44 : 104))
            {
                if (FarmDrive(dx,dz))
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
