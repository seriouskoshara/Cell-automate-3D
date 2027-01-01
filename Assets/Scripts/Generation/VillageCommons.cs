using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    enum CommonKind { Church, Shop, Playground }
    enum Design { Parish, Timber, FiveDomes, Grocery, Kiosk, Cooperative, Swings, Fort, Court }
    static readonly Design[,] designs={
        {Design.Parish,Design.Timber,Design.FiveDomes},
        {Design.Grocery,Design.Kiosk,Design.Cooperative},
        {Design.Swings,Design.Fort,Design.Court}
    };

    // Ось u идёт вдоль дороги, v — от неё. Ограда и стены прямые даже
    // на изгибе улицы, до кромки полотна доводим только входную дорожку.
    sealed class Common
    {
        internal readonly CommonKind kind;
        internal readonly Design design;
        internal readonly bool abandoned;
        internal readonly int wearSide;
        internal int Right => plot.side*(plot.lane.vertical ? -1 : 1);
        internal int ShopFront => design==Design.Kiosk ? 39 : design==Design.Cooperative ? 23 : 28;
        internal int WindowStart => design==Design.Kiosk ? 11 : 14;
        internal int WindowHalf => design==Design.Kiosk ? 8 : 13;
        internal readonly Plot plot;
        internal readonly int s,front,depth;
        internal string Title => design switch
        {
            Design.Parish=>abandoned ? "Заброшенная церковь" : "Церковь",
            Design.Timber=>abandoned ? "Заброшенная деревянная церковь" : "Деревянная церковь",
            Design.FiveDomes=>abandoned ? "Заброшенная пятиглавая церковь" : "Пятиглавая церковь",
            Design.Grocery=>abandoned ? "Заброшенный магазин" : "Магазин «Продукты»",
            Design.Kiosk=>abandoned ? "Заброшенная лавка" : "Лавка",
            Design.Cooperative=>abandoned ? "Заброшенное сельпо" : "Сельпо",
            Design.Fort=>abandoned ? "Заброшенный игровой городок" : "Игровой городок",
            Design.Court=>abandoned ? "Заброшенная спортплощадка" : "Спортплощадка",
            _=>abandoned ? "Заброшенная детская площадка" : "Детская площадка"
        };
        internal Common(CommonKind kind,Lane road,int s,int side,int half,int depth,
            Design design,bool abandoned,int wearSide)
        {
            this.kind=kind;
            this.design=design;
            this.abandoned=abandoned;
            this.wearSide=wearSide;
            this.s=s;
            this.depth=depth;
            int lo=int.MaxValue,hi=int.MinValue;
            for (int i=s-half;i<=s+half;i++)
            {
                lo=Math.Min(lo,side*road.axis[i]);
                hi=Math.Max(hi,side*road.axis[i]);
            }
            front=hi+road.front+8;
            plot=new Plot(road,s-half,2*half+1,side,depth+hi-lo+16,0);
        }

        internal Vector3Int Point(int u,int v,int height=0) =>
            plot.lane.Point(s+u,plot.side*(front+v))+Vector3Int.up*height;
        internal Vector2Int Local(int x,int z) =>
            new(plot.lane.S(x,z)-s,plot.side*plot.lane.T(x,z)-front);
        internal Vector3Int Center => Point(0,depth/2);
    }

    readonly List<Common> commons=new(3);

    // Внешние границы заданы в тех же координатах, что у CommonColumn.
    // Сохраняем склон на дорожках между церковью, звонницей и оградой.
    void LevelCommon(Common place)
    {
        void Pad(int left,int right,int front,int back)
        {
            var a=place.Point(left,front);
            var b=place.Point(right,back);
            var bounds=GroundBounds(a,b);
            LevelPad(bounds,GroundAt((a.x+b.x)/2,(a.z+b.z)/2));
        }
        if(place.kind==CommonKind.Shop)
        {
            bool kiosk=place.design==Design.Kiosk,coop=place.design==Design.Cooperative;
            int width=kiosk ? 36 : coop ? 61 : 52;
            int depth=kiosk ? 46 : coop ? 72 : 64;
            Pad(-width-13,width+13,place.ShopFront-15,place.ShopFront+depth+3);
        }
        else if(place.kind==CommonKind.Church)
        {
            Pad(-40,40,43,168);
            if(place.design==Design.Timber)
            {
                int bell=-76*place.wearSide;
                Pad(bell-16,bell+16,80,112);
            }
            for(int side=-1;side<=1;side+=2) Pad(side*51-13,side*51+13,40,46);
        }
        else if(place.design==Design.Court)
        {
            Pad(-61,61,25,95);
            for(int side=-1;side<=1;side+=2)
                if(!place.abandoned || side<0) Pad((26*side-13)*place.wearSide,(26*side+13)*place.wearSide,102,108);
        }
        else
        {
            // Повторяем отражение локальной оси в Playground. Дорожки
            // между снарядами и ограда остаются на естественном склоне.
            int sign=place.wearSide;
            Pad(-50*sign,-20*sign,12,42);
            if(!place.abandoned) Pad(-13,13,104,110);
            if(place.design==Design.Fort)
            {
                Pad(-55,55,63,93);
                Pad(14*sign,56*sign,21,31);
            }
            else
            {
                Pad(-59*sign,-9*sign,67,93);
                Pad(27*sign,43*sign,49,99);
                Pad(17*sign,54*sign,19,32);
            }
        }
    }

    internal IEnumerable<(Vector3Int point,string title)> Landmarks()
    {
        foreach (var place in commons) yield return (place.Center,place.Title);
    }

    void PlanCommons(int occupied)
    {
        var old=lanes[1];
        var homeLot=new List<Plot>{new Plot(old,Middle-90,180,1,309,21)};
        var rnd=new SimRandom((uint)seed);
        rnd.Seed(104,0);
        var appearance=rnd.Fork();
        void Place(CommonKind kind,int half,int depth,int distance,Lane preferred)
        {
            // Облик не зависит от числа попыток при поиске места. При оттоке
            // жителей в первую очередь перестают ухаживать за площадкой.
            appearance.Seed(105,(int)kind);
            var design=designs[(int)kind,appearance.Ri(designs.GetLength(1))];
            int risk=kind switch { CommonKind.Church=>10, CommonKind.Shop=>16, _=>24 };
            bool abandoned=appearance.Ri(100)<risk+(100-Math.Clamp(occupied,15,85))*3/5;
            int wearSide=2*appearance.Ri(2)-1;
            Common best=null;
            float bestScore=float.MaxValue;
            for (int i=0;i<RoadCount;i++)
            {
                var lane=lanes[i];
                if (lane==FarmLane) continue;
                for (int s=lane.start+half+48+rnd.Ri(80);s<lane.end-half-48;s+=96)
                for (int side=-1;side<=1;side+=2)
                {
                    var p=lane.Point(s,lane.axis[s]+side*(lane.front+depth/2));
                    int dx=p.x-Middle,dz=p.z-Middle;
                    if (dx*dx+dz*dz>3180*3180 || !BothBanks && (p.z-channel[p.x])*riverSide>0) continue;
                    float score=Math.Abs(Mathf.Sqrt(dx*dx+dz*dz)-distance)+rnd.Ri(700);
                    if (lane!=preferred) score+=kind==CommonKind.Shop ? 3000 : 550;
                    if (score>=bestScore) continue;
                    var candidate=new Common(kind,lane,s,side,half,depth,design,abandoned,wearSide);
                    if (!Fits(candidate.plot,homeLot)) continue;
                    best=candidate;
                    bestScore=score;
                }
            }
            if (best==null) throw new InvalidOperationException($"Нет места для {kind}, семя {seed}");
            commons.Add(best);
        }
        Place(CommonKind.Shop,84,108,500+rnd.Ri(700),lanes[0]);
        Place(CommonKind.Church,116,216,1200+rnd.Ri(1300),old);
        Place(CommonKind.Playground,77,124,310+rnd.Ri(700),old);
    }

    Common CommonAt(int x,int z,ref int clearance)
    {
        foreach (var place in commons)
        {
            var b=place.plot.bounds;
            int edge=Math.Max(Math.Max(b.xMin-x,x-b.xMax+1),Math.Max(b.yMin-z,z-b.yMax+1));
            clearance=Math.Min(clearance,edge);
            if (edge>0) continue;
            var p=place.plot;
            int s=p.lane.S(x,z);
            if (p.side*(p.lane.T(x,z)-p.lane.axis[s])>p.lane.half[s]) return place;
        }
        return null;
    }

    // Одинаковая геометрия для записи клеток и для отделки уцелевших граней.
    void CommonColumn(Common place,int x,int z,ref YardColumn c)
    {
        var local=place.Local(x,z);
        int u=local.x,v=local.y,a=Math.Abs(u);
        if (v<0)
        {
            if (a<=(place.abandoned ? 4 : 8) && lanes[0].Edge(x,z)>12) c.Put(0,gravel,Finish.Trodden);
            return;
        }
        if (v>place.depth) return;
        if (place.kind==CommonKind.Shop)
        {
            // Вывеска читается со стороны дороги при любом повороте фасада.
            Shop(place,place.Right*u,v,ref c);
        }
        else if (place.kind==CommonKind.Church) Church(place,u,v,ref c);
        else Playground(place,u*place.wearSide,v,ref c);
    }

    void Bench(int u,int v,ref YardColumn c)
    {
        if (Math.Abs(u)>13 || v<0 || v>6) return;
        if (Math.Abs(u)==10 && (v==1 || v==5)) c.Stack(1,5,steel,Finish.Oxide);
        if (v<6) c.Put(5,wood,Finish.Oak);
        else
        {
            if (Math.Abs(u)==10) c.Stack(5,12,steel,Finish.Oxide);
            c.Stack(8,11,wood,Finish.Sage);
        }
    }
}
