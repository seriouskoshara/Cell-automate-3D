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

        // Один и тот же тонкий лист для отрисовки и прицела, в клетках.
        internal Bounds VisibleBounds(int limit)
        {
            var size=(Vector3)area.size;
            size.y=Mathf.Min(size.y,limit-area.yMin);
            var center=area.center;
            center.y=area.yMin+size.y*.5f;
            if(size.x==1) size.x=.14f;
            else size.z=.14f;
            return new Bounds(center,size);
        }
    }

    readonly VoxelWorld world;
    readonly List<Pane> all=new();
    readonly Dictionary<Vector2Int,List<Pane>> byColumn=new();
    internal bool DistantPane(Vector3Int p)
    {
        if(!byColumn.TryGetValue(new Vector2Int(p.x>>4,p.z>>4),out var panes))return false;
        foreach(var pane in panes)if(!pane.broken && pane.area.Contains(p))return true;
        return false;
    }
    readonly List<Pane>[] chunks;
    readonly int[] revisions, written;
    internal readonly List<Pane> active=new();
    internal int Revision(int chunk) => chunks[chunk]?.Count>0 ? revisions[chunk] : 0;

    internal static BoundsInt Rect(Vector3Int a,Vector3Int b) =>
        new(Vector3Int.Min(a,b),Vector3Int.Max(a,b)-Vector3Int.Min(a,b)+Vector3Int.one);

    internal WindowPanes(VoxelWorld w,IEnumerable<BoundsInt> layout)
    {
        world=w;
        chunks=new List<Pane>[w.chunkCount];
        revisions=new int[w.chunkCount];
        written=new int[w.chunkCount];
        foreach(var area in layout)
        {
            var pane=new Pane(area);
            all.Add(pane);
            for(int z=area.zMin>>4;z<=(area.zMax-1)>>4;z++)
            for(int x=area.xMin>>4;x<=(area.xMax-1)>>4;x++)
            {
                var key=new Vector2Int(x,z);
                if(!byColumn.TryGetValue(key,out var list))byColumn.Add(key,list=new());
                list.Add(pane);
            }
        }
    }

    // Слоты кольца могут поменять владельца. Состояние листа остаётся
    // общим для всех пересечённых чанков до конца забега.
    internal void Refresh()
    {
        // Слоты в пересечении окон не меняются. Сверяем списки в порядке
        // раскладки, чтобы не пересобирать коллайдеры нетронутых окон.
        System.Array.Clear(written,0,written.Length);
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
        for(int ch=0;ch<chunks.Length;ch++)
        {
            var list=chunks[ch];
            if(list==null || list.Count==written[ch]) continue;
            list.RemoveRange(written[ch],list.Count-written[ch]);
            revisions[ch]++;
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
            if(pane.broken) { revisions[ch]++; continue; }
            var list=chunks[ch]??=new List<Pane>();
            int i=written[ch]++;
            if(i==list.Count) list.Add(pane);
            else if(list[i]!=pane) list[i]=pane;
            else continue;
            revisions[ch]++;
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
        foreach (var place in commons)
            if (place.kind==CommonKind.Shop && !place.abandoned)
                for (int side=-1;side<=1;side+=2)
                for (int i=0;i<2;i++)
                {
                    int start=place.WindowStart+i*(place.WindowHalf+2);
                    Add(WindowPanes.Rect(place.Point(side*start,place.ShopFront,9),
                        place.Point(side*(start+place.WindowHalf-1),place.ShopFront,20)));
                }
        // В мастерской два ряда над верстаками, на складе только верхний.
        for(int building=0;building<2;building++)
        for(int wall=0;wall<=118;wall+=118)
        for(int bay=104;bay<242;bay+=23)
        for(int half=4;half<=12;half+=8)
        {
            int z=FarmZ+98+150*building+wall;
            int x=FarmX+bay+half;
            int floor=GroundAt(x,z);
            void Row(int y,int height) => Add(new BoundsInt(x,floor+y,z,7,height,1));
            if(building==0) Row(12,8);
            Row(21,6);
        }
    }
}
