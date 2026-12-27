using System.Collections.Generic;
using UnityEngine;

// Один лист между переплётами. Границы в мировых клетках, верхняя граница
// исключена. В массиве материалов и в архиве колонок проём пуст.
internal sealed class WindowPanes
{
    internal sealed class Pane
    {
        internal readonly BoundsInt area;
        internal bool broken;
        internal Pane(BoundsInt area) => this.area=area;
    }

    readonly VoxelWorld world;
    readonly List<Pane> all=new();
    readonly List<Pane>[] chunks;
    readonly int[] revisions;
    internal readonly List<Pane> active=new();
    internal int Revision(int chunk) => chunks[chunk]?.Count>0 ? revisions[chunk] : 0;

    internal static BoundsInt Rect(Vector3Int a,Vector3Int b) =>
        new(Vector3Int.Min(a,b),Vector3Int.Max(a,b)-Vector3Int.Min(a,b)+Vector3Int.one);

    internal WindowPanes(VoxelWorld w,IEnumerable<BoundsInt> layout)
    {
        world=w;
        chunks=new List<Pane>[w.chunkCount];
        revisions=new int[w.chunkCount];
        foreach(var area in layout) all.Add(new Pane(area));
    }

    // Слоты кольца могут поменять владельца. Состояние листа остаётся
    // общим для всех пересечённых чанков до конца забега.
    internal void Refresh()
    {
        foreach(var list in chunks) list?.Clear();
        active.Clear();
        foreach(var pane in all)
        {
            if(pane.broken) continue;
            var a=pane.area.min;
            var b=pane.area.max-Vector3Int.one;
            if(!world.In(a.x,a.y,a.z) || !world.In(b.x,b.y,b.z)) continue;
            active.Add(pane);
            UpdateChunks(pane);
        }
    }

    // Потеря листа меняет коллайдеры только в пересечённых им чанках.
    void UpdateChunks(Pane pane)
    {
        var a=pane.area.min;
        var b=pane.area.max-Vector3Int.one;
        const int bits=VoxelWorld.ChunkBits;
        for(int y=a.y>>bits;y<=b.y>>bits;y++)
        for(int z=a.z>>bits;z<=b.z>>bits;z++)
        for(int x=a.x>>bits;x<=b.x>>bits;x++)
        {
            int ch=world.Slot(x,y,z);
            revisions[ch]++;
            if(!pane.broken) (chunks[ch]??=new List<Pane>()).Add(pane);
        }
    }

    internal Pane At(int cell)
    {
        var list=chunks[world.ChunkOf(cell)];
        if(list==null || list.Count==0) return null;
        world.Coords(cell,out int x,out int y,out int z);
        var point=new Vector3Int(x,y,z);
        foreach(var pane in list)
            if(!pane.broken && pane.area.Contains(point)) return pane;
        return null;
    }

    internal void Break(Pane pane,FreeParticles particles,Vector3 velocity)
    {
        if(pane.broken) return;
        pane.broken=true;
        UpdateChunks(pane);
        var area=pane.area;
        particles?.Shards(area,velocity);
        // Жидкость и песок за стеклом могли заснуть.
        foreach(var p in area.allPositionsWithin) world.MarkDirty(world.Idx(p.x,p.y,p.z));
    }

    internal int Blast(Vector3Int center,float radius,Vector3 velocity,FreeParticles particles)
    {
        int before=particles.count;
        foreach(var pane in active)
        {
            if(pane.broken) continue;
            var area=pane.area;
            var hit=Vector3Int.Max(area.min,Vector3Int.Min(center,area.max-Vector3Int.one));
            if(hit==center || (hit-center).sqrMagnitude<radius*radius)
                Break(pane,particles,velocity);
        }
        return particles.count-before;
    }

    internal void CheckFrames(MaterialRegistry reg,FreeParticles particles)
    {
        bool Solid(Vector3Int p) => !world.In(p.x,p.y,p.z) ||
            reg.kind[world.g[world.Idx(p.x,p.y,p.z)]]==MatKind.Solid;
        foreach(var pane in active)
        {
            if(pane.broken) continue;
            var r=pane.area;
            var side=r.size.x>1 ? Vector3Int.right : Vector3Int.forward;
            var mid=Vector3Int.FloorToInt(r.center);
            var low=r.min+side*(Mathf.Max(r.size.x,r.size.z)/2);
            var left=r.min+Vector3Int.up*(mid.y-r.yMin);
            if(!Solid(low-Vector3Int.up) && !Solid(low+Vector3Int.up*r.size.y) &&
                !Solid(left-side) && !Solid(left+side*Mathf.Max(r.size.x,r.size.z)))
                Break(pane,particles,default);
        }
    }
}

internal sealed partial class VillagePlan
{
    internal readonly List<BoundsInt> panes=new();

    void PlanWindows()
    {
        void Add(BoundsInt r)
        {
            if(!CrossesWall(r.min,r.max-Vector3Int.one)) panes.Add(r);
        }
        foreach(var plot in plots)
        {
            foreach(var pane in plot.house.panes) Add(pane);
            var bath=plot.bath;
            if(bath.width==0 || plot.house.condition>=HousePlan.Condition.Abandoned) continue;
            Vector3Int Edge(int along,int y) => plot.lane.Point(plot.start+bath.xMin,
                plot.lane.axis[plot.Entrance]+plot.side*(plot.lane.front+bath.yMin+along))+Vector3Int.up*y;
            Add(WindowPanes.Rect(Edge(14,17),Edge(22,19)));
        }
        // В мастерской два ряда над верстаками, на складе только верхний.
        for(int building=0;building<2;building++)
        for(int wall=0;wall<=118;wall+=118)
        for(int bay=104;bay<242;bay+=23)
        for(int half=4;half<=12;half+=8)
        {
            int z=FarmZ+98+150*building+wall;
            int x=FarmX+bay+half;
            void Row(int y,int height) => Add(new BoundsInt(x,Ground+y,z,7,height,1));
            if(building==0) Row(12,8);
            Row(21,6);
        }
    }
}
