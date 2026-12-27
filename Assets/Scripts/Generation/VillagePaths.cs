using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    enum YardPath : byte { None, Drive, Porch, Well, Pens, Shore, Bath, Cellar }
    enum Footing : byte { Grass, Brushed, Pressed, Trodden, Board, Slab }

    struct PathCell
    {
        internal YardPath route;
        internal byte wear;
    }

    sealed partial class Plot
    {
        // Проход резервируется на ширину персонажа. Внутри него остаётся
        // более узкий след ног. Глубина v считается от забора, d — от калитки.
        PathCell[] paths;
        internal int firstBoard;
        internal readonly HashSet<Vector2Int> sill=new();
        internal bool AtSill(int x,int z) => Opening(lane.S(x,z)) && sill.Contains(new Vector2Int(x,z));
        internal readonly List<Vector3Int> porchRoute=new();
        internal YardPath PathAt(int u,int v)
        {
            int width=end-start;
            if ((uint)u>=width || v<0 || v*width+u>=paths.Length) return YardPath.None;
            return paths[v*width+u].route;
        }

        bool NearPath(int u,int v,int reach)
        {
            int d=v+Offset(start+u);
            for (int i=Math.Max(0,u-reach);i<=Math.Min(end-start-1,u+reach);i++)
            {
                int center=d-Offset(start+i);
                for (int j=center-reach;j<=center+reach;j++)
                    if (PathAt(i,j)!=YardPath.None) return true;
            }
            return false;
        }

        float Roll(int n) => VoxelRenderer.Hash(start,house.seed,n);
        bool WheelTracks => house.household==HousePlan.Household.Workshop || workshop;
        // Потеря интенсивности на клетку поперёк следа. При частом проходе
        // примятая середина занимает около 9 клеток, вместе с краями около 13.
        const float Falloff=10.5f;

        // У порога топчутся, ждут и расходятся в стороны. Сильнее всего
        // вытаптывают место в паре шагов от двери, дальше проход сужается.
        static float Threshold(float across,float depth)
        {
            float along=(depth-3)*1.22f;
            return 157-Falloff*Mathf.Sqrt(across*across+along*along);
        }

        void Landing(int center,int door,YardPath path,int shift=0,int direction=-1)
        {
            for (int step=1;step<=11;step++)
            for (int x=-11;x<=11;x++)
            {
                float pressure=Threshold(x,step);
                if (pressure>0) Mark(center+shift+x,door+direction*step,path,pressure);
            }
        }

        internal Footing SurfaceAt(int u,int v)
        {
            int s=start+u;
            int across=Math.Abs(u-EntranceOffset);
            bool shore=waterPath && (v<0 ? Math.Abs(u-10)<=6 : PathAt(u,v)==YardPath.Shore);
            if (!shore && (!house.HasRoof || blocked && v<=5)) return Footing.Grass;
            float wear;
            if (v<0)
            {
                // С обочины подходят к калитке с той стороны, откуда чаще идут.
                if (!shore && across>21) return Footing.Grass;
                float edge=lane.half[s];
                if (lane.tracks!=null)
                {
                    ref readonly var section=ref lane.tracks[s-lane.start];
                    edge=section.wheel+side*(section.center-lane.axis[s]);
                }
                float t=Mathf.Clamp01(-v/(lane.front-edge));
                float center=shore ? 10 : EntranceOffset+(Roll(14)-.5f)*12*t;
                // Ноги поворачивают вдоль колеи. Кромки следа расходятся
                // в обе стороны, сильнее в сторону обычного поворота.
                float turn=t*t*t*t;
                float spread=1+turn*(2+Math.Sign(u-center)*(Roll(14)-.5f)*2);
                wear=100-Falloff*Math.Abs(u-center)/spread;
                if (!shore) wear=Math.Max(wear,Threshold(u-center,-v));
                if (!shore && WheelTracks)
                    wear=Math.Max(wear,84-19*Math.Abs(across-4));
            }
            else
            {
                if (PathAt(u,v)==YardPath.None) return Footing.Grass;
                int d=v+Offset(s);
                // Жёсткие детали укладываются целиком поперёк прохода.
                // У колодца на настил ставят ведро. У части калиток — мостки
                // или отдельные плиты с травой в швах.
                if (Math.Abs(u-well.x)<=4 && d>=well.y-13 && d<=well.y-10 &&
                    house.condition<=HousePlan.Condition.Empty)
                    return Footing.Board;
                int row=d-firstBoard;
                if (!blocked && across<=5 && row>=0 && row<8)
                {
                    float type=Roll(16);
                    if (type<.3f && row<6 && Roll(55+row)>yearsIdle*.18f) return Footing.Board;
                    int column=(u-EntranceOffset+5)/4;
                    if (type>.69f && across!=2 && row%3!=2 && Roll(65+row/3+3*column)>yearsIdle*.14f)
                        return Footing.Slab;
                }
                wear=paths[v*(end-start)+u].wear;
            }
            if (wear<=0 || !shore && unusedPath) return Footing.Grass;
            // Сначала зарастают редкие проходы и края. Затем дернина
            // смыкается куртинами поперёк старой тропы. Ход к воде остаётся.
            int age=shore ? 0 : yearsIdle;
            float minimum=age==0 ? wear-36 : 0;
            if (!shore && house.household==HousePlan.Household.Summer) wear*=.84f;
            float patch=Mathf.PerlinNoise(u*.107f+Roll(18)*93,v*.107f)-.5f;
            wear+=(79+age*14)*patch+23*(VoxelRenderer.Hash(s,house.seed,v)-.5f)-age*15;
            wear=Math.Max(minimum,wear);
            return wear>=80 ? Footing.Trodden : wear>=54 ? Footing.Pressed :
                wear>=29 ? Footing.Brushed : Footing.Grass;
        }

        float DriveCenter(int d)
        {
            float t=Mathf.Clamp01((float)d/shed.yMin);
            float drift=(Roll(10)-.5f)*7;
            if (!WheelTracks) drift+=9*(Mathf.PerlinNoise(d*.034f,Roll(11)*91)-.5f);
            return EntranceOffset+drift*Mathf.Sin(t*Mathf.PI);
        }

        void Mark(int u,int d,YardPath path,float wear=0)
        {
            int width=end-start;
            if ((uint)u>=width) return;
            int v=d-Offset(start+u);
            if (v<0 || v>Back(start+u)) return;
            if (path==YardPath.Shore)
            {
                if (u==0 || u>=16) return;
                if ((v<=2 || v>=Back(start+u)-2) && (u<6 || u>14)) return;
            }
            else if (v<=2 && !Opening(start+u)) return;
            ref var cell=ref paths[v*width+u];
            if (path==YardPath.Shore && cell.route!=path) cell.wear=0;
            cell.route=path;
            // На развилке след общего подхода сохраняется.
            if (wear>cell.wear) cell.wear=(byte)wear;
        }

        void Footsteps(Vector2 p,YardPath path)
        {
            int reach=path==YardPath.Porch ? 8 : 6;
            float pressure=path==YardPath.Porch ? 104 : path==YardPath.Shore ? 91 : 83;
            int x=Mathf.RoundToInt(p.x),z=Mathf.RoundToInt(p.y);
            for (int u=x-reach;u<=x+reach;u++)
            for (int d=z-reach;d<=z+reach;d++)
            {
                float sq=(u-p.x)*(u-p.x)+(d-p.y)*(d-p.y);
                if (sq<=reach*reach) Mark(u,d,path,pressure-Falloff*Mathf.Sqrt(sq));
            }
        }

        void Curve(YardPath path,Vector2 a,Vector2 b,Vector2 c,Vector2 e)
        {
            int n=Math.Max(1,Mathf.CeilToInt((a-b).magnitude+(b-c).magnitude+(c-e).magnitude));
            int right=Local(house.center.x,house.center.z).x+house.X;
            int face=houseRear-2*house.Z;
            float phase=Roll(27+(int)path)*87;
            var normal=new Vector2(a.y-e.y,e.x-a.x).normalized;
            for (int i=0;i<=n;i++)
            {
                float t=(float)i/n,f=1-t;
                var p=f*f*f*a+3*f*f*t*b+3*f*t*t*c+t*t*t*e;
                // Поперечный разброс следа на открытой траве затухает у порогов.
                p+=normal*((Mathf.PerlinNoise(phase,i*.041f)-.5f)*24*t*f);
                if (path==YardPath.Well && p.y>face-6)
                {
                    float clear=p.y>=pile.yMin-7 && p.y<=pile.yMax+7 ? pile.xMin-6 : end-start-8;
                    p.x=Mathf.Clamp(p.x,right+6,clear);
                }
                if (path==YardPath.Porch) p.y=Math.Min(p.y,face-8);
                int s=start+Mathf.RoundToInt(p.x);
                p.y=Mathf.Max(p.y,Offset(s)+7);
                if (path==YardPath.Porch)
                {
                    var q=lane.Point(s,lane.axis[Entrance]+side*(lane.front+Mathf.RoundToInt(p.y)));
                    if (porchRoute[^1]!=q) porchRoute.Add(q);
                }
                Footsteps(p,path);
            }
        }

        internal void PlanPaths()
        {
            int width=end-start;
            paths=new PathCell[width*(depth+Math.Max(0,skew)+1)];
            // До сарая обычно ходят пешком. Две узкие колеи нужны у мастерской.
            for (int d=-10;d<shed.yMin;d++)
            {
                float center=DriveCenter(d);
                float use=Mathf.PerlinNoise(Roll(9)*57,d*.064f)-.5f;
                for (int u=LeftPost-7;u<=RightPost+7;u++)
                {
                    float distance=Math.Abs(u-center);
                    if (distance>8) continue;
                    float wear=WheelTracks ? 82+44*use-19*Math.Abs(distance-4) : 74+65*use-Falloff*distance;
                    if (d<=7) wear=Math.Max(wear,103-Falloff*distance);
                    Mark(u,d,YardPath.Drive,wear);
                }
            }

            // Срезаем угол от калитки к крыльцу. У дальней стены обход
            // диктуют положение колодца и зазор между домом и поленницей.
            int door=Door-start,face=houseRear-2*house.Z;
            var gate=new Vector2(EntranceOffset,7);
            var porch=new Vector2(door,face-10);
            var first=gate+new Vector2(6+6*Roll(1),Math.Min(12,.6f*(porch.y-gate.y)+3));
            var last=porch-new Vector2(13+9*Roll(2),6+4*Roll(3));
            porchRoute.Add(Front(Entrance));
            Curve(YardPath.Porch,gate,first,last,porch);
            // Расширение повторяет поворот ограды. Целые плиты и доски
            // начинаются за самым дальним краем створки.
            for (int u=EntranceOffset-10;u<=EntranceOffset+12;u++)
            {
                int offset=Offset(start+u);
                if (Math.Abs(u-EntranceOffset)<=5) firstBoard=Math.Max(firstBoard,offset+1);
                for (int v=0;v<=11;v++)
                    Mark(u,offset+v,YardPath.Porch,Threshold(u-EntranceOffset-1,v));
            }
            Landing(door,face-11,YardPath.Porch,-2);
            Landing(EntranceOffset,shed.yMin,YardPath.Drive);

            if (house.condition<=HousePlan.Condition.Empty)
            {
                // Ответвление от пути к крыльцу огибает угол дома и поленницу.
                int right=Local(house.center.x,house.center.z).x+house.X;
                int left=right+6,limit=pile.yMin<well.y ? pile.xMin-6 : width-9;
                float aisle=Mathf.Lerp(left,limit,.25f+.5f*Roll(5));
                var turn=new Vector2(aisle,Math.Max(face+6,Offset(start+(int)aisle)+19));
                var approach=new Vector2(well.x,well.y-11);
                Curve(YardPath.Well,porch,new Vector2(door+12,face-13),
                    new Vector2(aisle,face-17),turn);
                float mid=Mathf.Lerp(left,limit,Roll(6));
                Curve(YardPath.Well,turn,new Vector2(mid,turn.y+25),
                    new Vector2(Mathf.Lerp(left,limit,Roll(8)),approach.y-12),approach);
                Landing(well.x,well.y-8,YardPath.Well);
            }

            bool cellar=(house.seed&2)!=0;
            if (farm.pens.Count==0 && bath.width==0 && !cellar) return;
            int front=Math.Max(196,houseRear+59);
            int split=Math.Min(houseRear-18,shed.yMin-28);
            var join=new Vector2(54,front-14);
            var branch=new Vector2(DriveCenter(split)+(WheelTracks?4:0),split);
            var corner=new Vector2(shed.xMax+8,shed.yMin-4);
            Curve(YardPath.Drive,branch,branch+new Vector2(13,10),corner-new Vector2(4,11),corner);
            if (bath.width>0)
            {
                int bathDoor=bath.xMin+(bath.width-HouseLayout.DoorWidth)/2+HouseLayout.DoorHalf;
                var bend=new Vector2(corner.x,shed.yMax+6);
                var entry=new Vector2(bathDoor,bath.yMin-1);
                Curve(YardPath.Bath,corner,corner+Vector2.up*12,bend-Vector2.up*12,bend);
                Curve(YardPath.Bath,bend,bend+Vector2.up*6,entry-Vector2.up*6,entry);
                Landing(bathDoor,bath.yMin,YardPath.Bath,2);
            }
            if (farm.pens.Count==0 && !cellar) return;
            Curve(YardPath.Pens,corner,corner+Vector2.up*8,join-Vector2.up*8,join);
            if (cellar)
            {
                int center=Local(house.center.x,house.center.z).x;
                var steps=new Vector2(center,houseRear+51);
                Curve(YardPath.Cellar,join,join+new Vector2(12,5),steps+new Vector2(-14,6),steps);
                Landing(center,houseRear+48,YardPath.Cellar,-2,1);
            }
            foreach (var pen in farm.pens)
            {
                var goal=new Vector2(pen.bounds.xMin+pen.Half,front-1);
                Curve(YardPath.Pens,join,join+new Vector2(12,9),goal-new Vector2(6,15),goal);
                Landing((int)goal.x,front,YardPath.Pens,-1);
            }
        }

        internal void ShorePath()
        {
            int s=start+10;
            for (int u=6;u<=14;u++)
            {
                Mark(u,Offset(start+u),YardPath.Shore);
                Mark(u,Offset(start+u)+Back(start+u),YardPath.Shore);
            }
            for (int v=0;v<=Back(s);v++)
            {
                int d=v+Offset(s);
                float bend=Mathf.SmoothStep(0,1,v/24f)*Mathf.SmoothStep(0,1,(Back(s)-v)/24f);
                float u=10+bend*(6*Mathf.PerlinNoise(.019f*v,Roll(45)*90)-4);
                Footsteps(new Vector2(u,d),YardPath.Shore);
            }
        }
    }
}
