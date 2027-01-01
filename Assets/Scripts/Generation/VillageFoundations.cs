using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Вне построек интерполируем один и тот же склон на улице и во дворе.
    // На шоссе поперечник следует продольному профилю по оси дороги.
    float TerrainRise(int x,int z)
    {
        int axis=MainX(z);
        int edge=Math.Abs(x-axis)-lanes[0].half[z];
        if (edge<=12) return RegionalRise(axis,z);
        float rise=RegionalRise(x,z);
        if (edge<76)
            rise=Mathf.Lerp(RegionalRise(axis,z),rise,Mathf.SmoothStep(0,1,(edge-12)/64f));
        float radius=PondRadiusSquared(x,z);
        if (radius<9) rise*=Mathf.SmoothStep(0,1,(Mathf.Sqrt(radius)-1)*.5f);
        return rise;
    }

    // Границы включительные. Вокруг основания срезаем или подсыпаем
    // землю лишь там, где иначе возникла бы слишком высокая ступень.
    readonly struct Pad
    {
        internal readonly int left,right,near,far,y;
        internal Pad(RectInt box,int height)
        {
            left=box.xMin; right=box.xMax-1;
            near=box.yMin; far=box.yMax-1;
            y=height;
        }
        internal int Gap(int x0,int z0,int x1,int z1) =>
            Math.Max(Math.Max(left-x1,x0-right),Math.Max(near-z1,z0-far));
    }

    const int PadBin=64, PadStride=Size/PadBin, PadMargin=64;
    readonly List<Pad>[] pads=new List<Pad>[PadStride*PadStride];

    // У основания стремимся к уклону 1:3. При нехватке места между
    // постройками делим перепад между склонами. Жёсткая граница 1:1
    // оставляет опору и у стены, и на последней клетке склона.
    struct GradeLimits
    {
        int low,high,minimum,maximum;

        internal GradeLimits(int floor)
        {
            low=minimum=floor;
            high=maximum=VoxelWorld.MapHeight-1;
        }

        internal void Include(int y,int gap)
        {
            int step=Math.Max((gap+1)/3,gap-16);
            low=Math.Max(low,y-step);
            high=Math.Min(high,y+step);
            minimum=Math.Max(minimum,y-gap);
            maximum=Math.Min(maximum,y+gap);
        }

        internal float Fit(float natural)
        {
            if (low<=high) return Mathf.Clamp(natural,low,high);
            // Целая середина избегает чередования округления .5 к чётному
            // на последовательных ступенях одного и того же откоса.
            return Mathf.Clamp((low+high)/2,minimum,maximum);
        }
    }

    // Абсолютный Y почвы до подсыпки шоссе, колей и выемки русла.
    // Не зависит от того, какие колонки сейчас загружены.
    internal int GroundAt(int x,int z) => Mathf.RoundToInt(GroundProfile(x,z));

    float GroundProfile(int x,int z)
    {
        if ((uint)x>=Size || (uint)z>=Size) return Ground;
        var nearby=pads[x/PadBin+z/PadBin*PadStride];
        if (nearby==null) return Ground+TerrainRise(x,z);
        var limits=new GradeLimits(0);
        for (int i=0;i<nearby.Count;i++)
        {
            var pad=nearby[i];
            int gap=pad.Gap(x,z,x,z);
            if (gap<=0) return pad.y;
            if (gap<=PadMargin) limits.Include(pad.y,gap);
        }
        return limits.Fit(Ground+TerrainRise(x,z));
    }

    // Вызывается только в конструкторе плана. При тесном соседстве
    // согласуем отметку нового основания с уже закреплёнными постройками.
    int LevelPad(RectInt box,int height)
    {
        int left=Math.Max(0,box.xMin-PadMargin)/PadBin;
        int right=Math.Min(Size-1,box.xMax-1+PadMargin)/PadBin;
        int near=Math.Max(0,box.yMin-PadMargin)/PadBin;
        int far=Math.Min(Size-1,box.yMax-1+PadMargin)/PadBin;
        var limits=new GradeLimits(CellarDepth+2);
        for (int j=near;j<=far;j++)
        for (int i=left;i<=right;i++)
        {
            var list=pads[i+j*PadStride];
            if (list==null) continue;
            foreach (var other in list)
            {
                int gap=other.Gap(box.xMin,box.yMin,box.xMax-1,box.yMax-1);
                if (gap<=PadMargin) limits.Include(other.y,Math.Max(0,gap));
            }
        }
        int y=Mathf.RoundToInt(limits.Fit(height));
        var pad=new Pad(box,y);
        for (int j=near;j<=far;j++)
        for (int i=left;i<=right;i++)
            (pads[i+j*PadStride]??=new List<Pad>()).Add(pad);
        return y;
    }

    Vector3Int HouseBase(Vector3Int center,int turns,int halfWidth,int halfDepth)
    {
        int dx=((turns&1)==0?halfWidth:halfDepth)+1;
        int dz=((turns&1)==0?halfDepth:halfWidth)+1;
        center.y=LevelPad(new RectInt(center.x-dx,center.z-dz,2*dx+1,2*dz+1),center.y);
        return center;
    }

    void LevelPorches(HousePlan house)
    {
        void Landing(int x,int z,int reach)
        {
            var a=house.World(x-11,0,z);
            var b=house.World(x+11,0,z+Math.Sign(z)*reach);
            LevelPad(GroundBounds(a,b),house.center.y);
        }
        Landing(house.Local(house.entry).x,-house.Z,HousePlan.EntryDistance);
        if (house.estate==null) return;
        foreach (var door in house.estate.openings)
            if (!door.window && door.b==null && !door.boarded && door.normal.y>0)
                Landing(door.at.x-house.X,house.Z,12);
    }

    int LevelLot(Plot plot,RectInt local)
    {
        if (local.width<=0 || local.height<=0) return Ground;
        var box=GroundBounds(YardPoint(plot,local.min),YardPoint(plot,local.max-Vector2Int.one));
        return LevelPad(box,GroundAt(box.x+box.width/2,box.y+box.height/2));
    }

    void LevelYardBuildings(Plot plot)
    {
        var a=plot.Front(plot.start+plot.Left);
        var b=plot.Front(plot.start+plot.Right);
        var gate=GroundBounds(a,b);
        LevelPad(new RectInt(gate.x-2,gate.y-2,gate.width+4,gate.height+4),plot.Front(plot.Entrance).y);
        if (plot.house.condition==HousePlan.Condition.Vacant)
        {
            // У хозяйства остатки фундамента уже совпадают с основанием дома.
            if (plot.house.estate==null) LevelLot(plot,plot.foundation);
            return;
        }
        LevelLot(plot,plot.shed);
        LevelLot(plot,plot.bath);
        LevelLot(plot,plot.pile);
        LevelLot(plot,new RectInt(plot.well.x-8,plot.well.y-8,17,17));
    }
}
