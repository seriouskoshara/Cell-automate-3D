using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

// Сечение и оставшаяся энергия нужны только во время Hit. Ссылки на массивы
// летящего снаряда не попадают в ActorLife.Last и отложенные события залпа.
internal readonly struct TissueShot
{
    internal readonly Vector3 center,axis;
    internal readonly Quaternion rotation;
    internal readonly float unit,multiplier;
    internal readonly BarrelProgram.Lane[] lanes;
    internal readonly bool sphere;
    internal readonly float[] energy;
    internal bool Defined=>lanes!=null;

    internal static TissueShot Cube(Vector3 center,Quaternion rotation,Vector3 axis,float unit,
        float side,float power,float multiplier=1)=>
        new(center,rotation,axis,unit,new[]{new BarrelProgram.Lane(0,0,side,side)},false,new[]{power},multiplier);

    internal TissueShot(Vector3 center,Quaternion rotation,Vector3 axis,float unit,
        BarrelProgram.Lane[] lanes,bool sphere,float[] energy,float multiplier=1)
    {
        this.center=center*unit;this.rotation=rotation;this.axis=axis;this.unit=unit;
        this.lanes=lanes;this.sphere=sphere;this.energy=energy;this.multiplier=multiplier;
    }
}

internal sealed partial class TissueBody
{
    // Упорядочиваем все пересечения по продвижению снаряда. Один слой
    // занимает 1/16 клетки мира. Смена сустава не восстанавливает энергию.
    [BurstCompile]
    internal struct ShotLayers : IJob
    {
        internal struct Page
        {
            internal ActorSweep sweep;
            internal int volume;
            internal Vector3Int origin;
            internal float length;
        }
        internal struct Cell
        {
            internal int volume,next;
            internal Vector3Int at;
        }
        [ReadOnly] internal NativeList<Page> pages;
        [ReadOnly] internal NativeList<byte> materials;
        internal NativeList<int> heads;
        internal NativeList<Cell> cells;
        internal float length;
        internal void Clear()
        {
            pages.Clear();materials.Clear();heads.Clear();cells.Clear();
        }
        internal void AddPage(in ActorSweep sweep,int volume,Vector3Int origin,byte[] page)
        {
            int offset=materials.Length;
            materials.ResizeUninitialized(offset+512);
            NativeArray<byte>.Copy(page,0,materials.AsArray(),offset,512);
            pages.Add(new Page{sweep=sweep,volume=volume,origin=origin,length=length});
        }
        public void Execute()
        {
            for(int i=0;i<pages.Length;i++)
            {
                var p=pages[i];
                ShapeSweep.CellAxes axes=default;
                p.sweep.PrepareCells(ref axes);
                for(int j=0;j<512;j++)
                {
                    if(materials[i*512+j]==0)continue;
                    var at=p.origin+Grid.Position(j);
                    if(!p.sweep.TouchCell(((Vector3)at+Vector3.one*.5f)/16,ref axes,out float time))continue;
                    int layer=Mathf.FloorToInt(time*p.length);
                    while(heads.Length<=layer)heads.Add(-1);
                    cells.Add(new Cell{volume=p.volume,at=at,next=heads[layer]});
                    heads[layer]=cells.Length-1;
                }
            }
        }
    }

    // Энергия программы указана на единицу сечения. На одну клетку пути
    // в сплошной мягкой ткани уходит две единицы. Расход пропорционален
    // объёму выбитых ячеек и прочности их материалов. Воздух бесплатен.
    const float SoftTissueCost=2;
    // Узор излома закреплён в координатах сустава. Выбор прожилок
    // не зависит от порядка кадров и не расходует генератор симуляции.
    static uint Fracture(int part,Vector3Int p)
    {
        unchecked
        {
            uint x=(uint)(p.x*73856093 ^ p.y*19349663 ^ p.z*83492791 ^ part*26544357);
            x=(x^(x>>16))*0x7feb352du;
            return x^(x>>15);
        }
    }

    void Tear(Grid g,Vector3Int at,int material,ref float budget)
    {
        bool cloth=human && ResidentModel.Garment(material);
        bool chip=Bone(material) || material is 93 or 97 or 98;
        uint hash=Fracture(g.id,at);
        if((hash&(cloth?3u:chip?7u:15u))!=0)return;
        // Разрыв идёт непрерывно по одной нити. Пустота и смена
        // слоя останавливают его, а сколы имеют короткую кромку.
        var dir=axes[(int)((hash>>5)%6)];
        int length=cloth?2+(int)((hash>>10)&3):chip?2:1;
        for(int i=0;i<length;i++)
        {
            at+=dir;
            int m=g.Get(at);
            if(m==0 || (cloth?!ResidentModel.Garment(m):m!=material) || Cost(m)>budget)return;
            if(Remove(g,at,true,out float cost)==0)return;
            budget-=cost;
        }
    }

    // У мелкой дроби часть работы уходит в сжатие ткани вокруг
    // канала. Импульс накапливается отдельно для каждого сустава,
    // только за новые разрушенные клетки и только внутри покровов.
    struct Pulse
    {
        internal int begin,end;
        internal float work;
        internal void Add(int depth,float cost)
        {
            if(work==0)begin=depth;
            end=depth;
            work+=cost;
        }
    }

    void Rupture(in HitVolume v,in TissueShot shot,in Pulse pulse,float share)
    {
        var g=v.grid;
        float budget=pulse.work*share;
        if(budget<1 || g.organPages==null)return;
        // Локальное смятие нежных органов. Кожа, одежда и опора
        // остаются вне непрямого урона. Расстояния в шагах анатомии.
        float r=Mathf.Min(12,Mathf.Pow(budget,1f/3));
        float width=shot.lanes[0].size.x*.5f;
        var a=v.joint.InverseTransformPoint(shot.center+shot.axis*((pulse.begin/16f+width)*shot.unit))*16;
        var b=v.joint.InverseTransformPoint(shot.center+shot.axis*((pulse.end/16f+width)*shot.unit))*16;
        var axis=b-a;
        float length=axis.magnitude;
        if(length>0)axis/=length;
        var lo=Vector3Int.Max(g.low,Vector3Int.FloorToInt(Vector3.Min(a,b)-Vector3.one*r));
        var hi=Vector3Int.Min(g.high,Vector3Int.CeilToInt(Vector3.Max(a,b)+Vector3.one*r));
        for(int y=lo.y&~7;y<hi.y;y+=8)
        for(int z=lo.z&~7;z<hi.z;z+=8)
        for(int x=lo.x&~7;x<hi.x;x+=8)
        {
            var origin=new Vector3Int(x,y,z);
            int slot=g.Index(origin);
            if(slot<0 || !g.organPages[slot])continue;
            var page=g.pages[slot];
            for(int j=0;j<512;j++)
            {
                int m=page[j];
                if(!ResidentModel.Organ(m))continue;
                var p=origin+Grid.Position(j);
                var q=(Vector3)p+Vector3.one*.5f-a;
                q-=axis*Mathf.Clamp(Vector3.Dot(q,axis),0,length);
                float d=q.sqrMagnitude;
                if(d>r*r || d>r*r*(.65f+.35f*(Fracture(g.id,p)&255)/255) || Cost(m)>budget)continue;
                Remove(g,p,true,out float cost);
                budget-=cost;
                if(budget<.01f)return;
            }
        }
    }

    bool Carve(in TissueShot shot,float protection)
    {
        if(!Alive || !actor || shot.axis==default || !(protection>0))return false;
        var box=Outside;
        float reach=Vector3.Dot(box.center-shot.center,shot.axis)+box.extents.magnitude;
        float side=actor.ModelUnit/(16*shot.unit);
        float volume=side*side*side*Mathf.Abs(actor.transform.localToWorldMatrix.determinant);
        if(!(volume>0))return false;
        float work=protection*shot.multiplier/(SoftTissueCost*volume);
        using var pages=new NativeList<ShotLayers.Page>(64,Allocator.TempJob);
        using var materials=new NativeList<byte>(64*512,Allocator.TempJob);
        using var heads=new NativeList<int>(128,Allocator.TempJob);
        using var cells=new NativeList<ShotLayers.Cell>(4096,Allocator.TempJob);
        var layers=new ShotLayers{pages=pages,materials=materials,heads=heads,cells=cells};
        int before=Removed,first=0;
        float nearest=float.PositiveInfinity,farthest=float.NegativeInfinity;
        var trace=new Channel{axis=shot.axis};
        bool pellet=shot.sphere && shot.lanes.Length==1 && shot.lanes[0].size.x<1;
        Span<Pulse> pulses=pellet && human ? stackalloc Pulse[volumes.Length] : default;
        pulses.Clear();
        for(int i=0;i<shot.lanes.Length;)
        {
            var lane=shot.lanes[i];
            int end=i+1;
            // У полой фигуры передняя и задняя стенки одного сечения
            // расходуют общий запас, как при проходе сквозь материал мира.
            if(lane.section>=0)
                while(end<shot.lanes.Length && shot.lanes[end].section==lane.section)end++;
            int start=i;
            float capacity=work*lane.size.x*lane.size.y*(shot.sphere?Mathf.PI*.25f:1);
            float direct=pellet?Mathf.Lerp(lane.size.x*lane.size.x,1,.15f):1;
            capacity*=direct;
            float budget=shot.energy[i]*capacity;
            layers.Clear();
            for(;i<end;i++)
            {
                if(budget<=0)continue;
                var part=shot.lanes[i];
                var offset=shot.rotation*part.offset*shot.unit;
                float travel=reach-Vector3.Dot(offset,shot.axis)+part.size.magnitude*shot.unit;
                if(travel<=0)continue;
                var sweep=new ActorSweep(shot.center+offset,shot.axis*travel,part.size*shot.unit,shot.rotation,shot.sphere);
                var limit=new ActorSweep.Hit{time=float.PositiveInfinity};
                layers.length=travel*16/shot.unit;
                Sweep(sweep,ref limit,layers);
            }
            if(pages.IsEmpty)continue;
            layers.Run();
            var hits=cells.AsArray();
            int last=-1;
            for(int depth=0;depth<heads.Length && budget>0;depth++)
            {
                for(int index=heads[depth],next;index>=0;index=next)
                {
                    var cell=hits[index];
                    next=cell.next;
                    ref readonly var v=ref volumes[cell.volume];
                    byte material=Remove(v.grid,cell.at,true,out float cost);
                    if(material==0)continue;
                    budget-=cost;
                    if(!pulses.IsEmpty && (Bone(material) || ResidentModel.Organ(material) || ResidentModel.Soft(material)))
                        pulses[cell.volume].Add(depth,cost);
                    trace.bone|=Bone(material);
                    // Сложные пользовательские сечения оставляем точными.
                    // На разрыв ткани расходуется тот же запас, что и на канал.
                    if(budget>0 && (shot.sphere || human && ResidentModel.Garment(material)))
                        Tear(v.grid,cell.at,material,ref budget);
                    last=index;
                    if(depth>=nearest)continue;
                    nearest=depth;first=v.grid.id;
                    trace.entry=v.joint.TransformPoint(((Vector3)cell.at+Vector3.one*.5f)/16);
                    trace.outer=material;
                }
            }
            if(last<0)continue;
            for(int k=0;k<pulses.Length;k++)
                if(pulses[k].work>0)Rupture(volumes[k],shot,pulses[k],(1-direct)/direct);
            float left=Mathf.Max(0,budget/capacity);
            for(int j=start;j<end;j++)shot.energy[j]=left;
            if(left>0 && heads.Length>farthest)
            {
                var cell=hits[last];
                farthest=heads.Length;
                trace.exit=volumes[cell.volume].joint.TransformPoint(((Vector3)cell.at+Vector3.one*.5f)/16);
                trace.through=true;
            }
        }
        if(Removed==before)return false;
        LastPart=first;Pending=true;
        trace.cells=Removed-before;
        RememberChannel(trace);
        return true;
    }
}
