using System;
using System.Buffers;
using System.Collections.Generic;
using UnityEngine;
using Block=BlockModel.Block;
using Cell=UnityEngine.Vector3Int;

// Sparse pages in sixteenths of a model unit. Read the old lattice until all
// writers at this time have bid. Ordering is independent of task scheduling.
internal sealed class TissueField : IDisposable
{
    internal const int Limit=58000, MaxTicks=240;
    internal readonly struct Voxel
    {
        internal readonly int part,mat,priority,source;
        internal Voxel(int p,int m,int rank=0,int src=0){part=p;mat=m;priority=rank;source=src;}
    }
    readonly Dictionary<Cell,Voxel> edits=new(), bids=new();
    // Zero denotes an empty cell, otherwise the value is the first covering
    // block index plus one. The input list is stable until Bake replaces it.
    readonly Dictionary<Cell,int[]> pages=new();
    readonly List<Cell> order=new();
    readonly List<(Cell c,Voxel v)> accepted=new();
    readonly HashSet<Cell> reserved=new();
    static readonly IComparer<Cell> cellOrder=Comparer<Cell>.Create(Order);
    readonly HashSet<Cell> touched=new();
    readonly HashSet<Cell> protectedEyes=new();
    readonly GrowthBody body;
    internal int rejected,ruptures,shifted;
    internal bool Full=>edits.Count>=Limit;
    internal bool truncated;
    internal int Count=>edits.Count;
    static Cell Page(Cell c)=>new(c.x>>3,c.y>>3,c.z>>3);
    static Cell Min(Block b)=>Cell.RoundToInt(b.min*16);
    readonly int eyeRoot;
    internal TissueField(GrowthBody body,Bounds region,int eyeRoot=0)
    {
        this.body=body;
        this.eyeRoot=eyeRoot;
        var min=region.min;var max=region.max;
        for(int iBlock=0;iBlock<body.blocks.Count;iBlock++)
        {
            var b=body.blocks[iBlock];
            var point=b.min*16;
            int width=16/b.divisions;
            if(point.x>max.x+4 || point.y>max.y+4 || point.z>max.z+4 ||
                point.x+width<min.x-4 || point.y+width<min.y-4 || point.z+width<min.z-4)continue;
            var a=Cell.RoundToInt(point);
            if(b.partId!=eyeRoot && body.EyeCell(b.partId,b.materialId))
            {
                var axis=body.nodes[b.partId].axis;
                var gaze=axis==Vector3.zero?Vector3.forward:axis;
                for(int y=0;y<width;y++)for(int z=0;z<width;z++)for(int x=0;x<width;x++)
                {
                    var c=a+new Cell(x,y,z);
                    protectedEyes.Add(c);
                    foreach(var d in offsets)protectedEyes.Add(c+d);
                    for(int i=2;i<=4;i++)protectedEyes.Add(c+Cell.RoundToInt(gaze*i));
                }
            }
            var u=Page(a);
            var v=Page(a+Cell.one*(16/b.divisions-1));
            for(int y=u.y;y<=v.y;y++)for(int z=u.z;z<=v.z;z++)for(int x=u.x;x<=v.x;x++)
            {
                var key=new Cell(x,y,z);
                if(!pages.TryGetValue(key,out var page))
                {
                    page=ArrayPool<int>.Shared.Rent(512);
                    Array.Clear(page,0,512);
                    pages.Add(key,page);
                }
                // Clamp the local extent for coarse blocks spanning multiple pages.
                int ox=a.x-(x<<3),oy=a.y-(y<<3),oz=a.z-(z<<3);
                int ex=Math.Min(8,ox+width),ey=Math.Min(8,oy+width),ez=Math.Min(8,oz+width);
                for(int dy=Math.Max(0,oy);dy<ey;dy++)
                for(int dz=Math.Max(0,oz);dz<ez;dz++)
                for(int dx=Math.Max(0,ox);dx<ex;dx++)
                {
                    int slot=(dy<<6)|(dz<<3)|dx;
                    if(page[slot]==0)page[slot]=iBlock+1;
                }
            }
        }
    }

    internal Voxel Read(Cell c)
    {
        if(edits.TryGetValue(c,out var v))return v;
        return Original(c);
    }

    Voxel Original(Cell c)
    {
        if(!pages.TryGetValue(Page(c),out var page))return default;
        int index=page[((c.y&7)<<6)|((c.z&7)<<3)|(c.x&7)];
        if(index==0)return default;
        var block=body.blocks[index-1];
        return new Voxel(block.partId,block.materialId);
    }

    public void Dispose()
    {
        foreach(var page in pages.Values)ArrayPool<int>.Shared.Return(page);
        pages.Clear();
    }

    internal void Bid(Cell c,int part,int mat,int priority,int source)
    {
        if(protectedEyes.Contains(c)){rejected++;return;}
        if(bids.TryGetValue(c,out var old) && (old.priority>priority ||
            old.priority==priority && old.source<=source))return;
        bids[c]=new Voxel(part,mat,priority,source);
    }
    static readonly Cell[] offsets={Cell.right,Cell.left,Cell.forward,Cell.back,Cell.up,Cell.down};
    static int Order(Cell a,Cell b)
    {
        int d=a.y.CompareTo(b.y);if(d!=0)return d;
        d=a.z.CompareTo(b.z);return d!=0?d:a.x.CompareTo(b.x);
    }

    internal void Commit(int owner,bool merge)
    {
        if(bids.Count==0)return;
        order.Clear();
        order.AddRange(bids.Keys);
        order.Sort(cellOrder);
        accepted.Clear();
        reserved.Clear();
        foreach(var c in order)
        {
            if(edits.Count+accepted.Count+2>Limit){truncated=true;break;}
            var old=Read(c);
            var v=bids[c];
            if(old.mat!=0 && old.part!=v.part)
            {
                if(old.part!=owner && !merge || old.priority>0 && old.source!=v.source && !merge)
                {
                    if(body.conflict==null)body.conflict=$"Конфликт #{old.part} · {c.x}, {c.y}, {c.z}";
                    rejected++;continue;
                }
                if(GrowthBody.IsBone(old.mat) && v.priority<3 && !merge){rejected++; continue;}
            }
            if(old.priority>v.priority && old.source!=v.source){rejected++;continue;}
            if(old.mat!=0 && old.mat!=v.mat && v.priority>=2)
            {
                bool moved=false;
                if(ResidentModel.Soft(old.mat) || old.mat<=8 || ResidentModel.Garment(old.mat))
                foreach(var d in offsets)
                {
                    var q=c+d;
                    if(protectedEyes.Contains(q) || bids.ContainsKey(q) || Read(q).mat!=0 || !reserved.Add(q))continue;
                    accepted.Add((q,old));
                    body.displaced.Add(new Block{min=(Vector3)q/16,materialId=87,partId=old.part,divisions=16});
                    moved=true;shifted++;break;
                }
                if(!moved && ResidentModel.Garment(old.mat))ruptures++;
            }
            accepted.Add((c,v));
        }
        foreach(var change in accepted){edits[change.c]=change.v;touched.Add(Page(change.c));}
        bids.Clear();
    }

    // Flood through solid proposals only. A cavity or a rejected cross-section
    // must not support a disconnected tip on the far side of the gap.
    void Prune(int owner)
    {
        var visited=new HashSet<Cell>();
        var island=new List<Cell>();
        var discard=new List<Cell>();
        foreach(var entry in edits)
        {
            if(entry.Value.mat==0 || !visited.Add(entry.Key))continue;
            island.Clear();island.Add(entry.Key);
            bool attached=false;
            for(int i=0;i<island.Count;i++)
            {
                var cell=island[i];
                foreach(var delta in offsets)
                {
                    var q=cell+delta;
                    if(edits.TryGetValue(q,out var next))
                    {
                        if(next.mat>0 && visited.Add(q))island.Add(q);
                    }
                    else if(!attached)
                    {
                        var support=Original(q);
                        attached=support.mat>0 && (owner==0 || support.part==owner) &&
                            (support.part==eyeRoot || !body.EyeCell(support.part,support.mat));
                    }
                }
            }
            if(!attached)discard.AddRange(island);
        }
        if(discard.Count==0)return;
        foreach(var cell in discard)edits.Remove(cell);
        rejected+=discard.Count;
        body.log.Add("Без связи с телом · "+discard.Count);
    }

    // Trace only the exposed edge where the accepted growth meets its host.
    // Never paint through another limb or use the tip's material for the wound.
    void Tear(int owner)
    {
        var skin=new HashSet<Cell>();
        var edge=new List<Cell>();
        var box=body.nodes[owner].bounds;
        box.Expand(.25f);
        foreach(var p in edits)
        {
            if(p.Value.part==owner || p.Value.mat==0 || !box.Contains((Vector3)p.Key/16))continue;
            foreach(var delta in offsets)
            {
                Cell q=p.Key+delta;
                if(edits.TryGetValue(q,out var next) && next.part!=owner)continue;
                if(skin.Add(q) && Surface(q,out _))edge.Add(q);
            }
        }
        if(edge.Count==0)return;
        edge.Sort(cellOrder);
        int budget=Math.Min(2400,Limit-edits.Count),start=0;
        for(int ring=0;ring<4;ring++)
        {
            int end=edge.Count;
            for(;start<end;start++)
            {
                if(budget<3)return;
                var c=edge[start];
                int variation=GrowthCatalog.Seed(c.x>>1,c.y>>1,c.z>>1,owner);
                if(ring>1 && variation%4<ring-1 || !Surface(c,out var normal))continue;
                int mat=ring==0?GrowthBody.Clot:ring==1?GrowthBody.Blood:
                    variation%3==0?GrowthBody.Muscle:GrowthBody.Raw;
                if(ResidentModel.Garment(Read(c).mat))ruptures++;
                Paint(c,mat);
                if(ring==1 && variation%3!=0)Paint(c+normal,variation%2==0?GrowthBody.Raw:GrowthBody.Muscle);
                if(ring==3)continue;
                foreach(var delta in offsets)
                {
                    var q=c+delta;
                    if(skin.Add(q) && Surface(q,out _))edge.Add(q);
                }
            }
        }
        bool Surface(Cell c,out Cell normal)
        {
            normal=Cell.zero;
            var v=Read(c);
            if(v.part!=owner || v.mat==0 || GrowthBody.IsBone(v.mat) || ResidentModel.Organ(v.mat) ||
                v.mat is GrowthBody.Chitin or GrowthBody.Horn || protectedEyes.Contains(c))return false;
            foreach(var d in offsets)
                if(Read(c+d).mat==0){normal=d;return true;}
            return false;
        }
        void Paint(Cell c,int mat)
        {
            if(protectedEyes.Contains(c))return;
            edits[c]=new Voxel(owner,mat);touched.Add(Page(c));budget--;
        }
    }

    // Seal only newly generated tissue. Existing wounds and other branches
    // are not regenerated. Raw muscle next to the socket stays visible.
    internal void SealLimb(int part)
    {
        var skin=new List<Cell>();
        foreach(var pair in edits)
        {
            var v=pair.Value;
            if(v.part!=part || v.mat is not (GrowthBody.Fat or GrowthBody.Tendon or GrowthBody.Bone))continue;
            foreach(var dir in offsets)
            {
                var q=pair.Key+dir;
                if(protectedEyes.Contains(q) || Read(q).mat!=0)continue;
                if(v.mat==GrowthBody.Bone)skin.Add(q);
                else {skin.Add(pair.Key);break;}
            }
        }
        foreach(var q in skin)
        {
            if(edits.Count>=Limit){truncated=true;break;}
            edits[q]=new Voxel(part,GrowthBody.Skin);touched.Add(Page(q));
        }
    }

    internal void Bake(int wound=0,bool foreign=false)
    {
        Prune(wound);
        if(edits.Count==0)return;
        if(wound!=0)Tear(wound);
        // A touched page expands its coarse blocks to individual cells.
        // Include that expansion before writing the preserved prefix, so one
        // extra cell cannot double a multi-megabyte backing array.
        int capacity=body.blocks.Count+edits.Count;
        foreach(var b in body.blocks)
        {
            if(b.divisions==16)continue;
            int side=16/b.divisions;
            var p=Min(b);
            var first=Page(p);
            if(touched.Contains(first) || first!=Page(p+Cell.one*(side-1)))
                capacity+=side*side*side-1;
        }
        var result=new List<Block>(capacity);
        foreach(var b in body.blocks)Preserve(b);
        order.Clear();
        order.AddRange(edits.Keys);
        order.Sort(cellOrder);
        foreach(var c in order)
        {
            var v=edits[c];
            if(v.mat==0)continue;
            result.Add(new Block{min=(Vector3)c/16,materialId=body.HostTissue(v.mat,foreign),partId=v.part,divisions=16});
        }
        body.added+=edits.Count;
        body.ReplaceBlocks(result);
        void Preserve(Block b)
        {
            var p=Min(b);
            int side=16/b.divisions;
            var a=Page(p);
            if(!touched.Contains(a) && a==Page(p+Cell.one*(side-1))){result.Add(b);return;}
            if(side==1)
            {
                if(!edits.ContainsKey(p))result.Add(b);
                else
                {
                    body.removed++;
                    b.materialId=89;body.erased.Add(b);
                }
                return;
            }
            b.divisions*=2;
            for(int i=0;i<8;i++)
            {
                var child=b;
                child.min+=new Vector3(i&1,i>>1&1,i>>2&1)*child.Size;
                Preserve(child);
            }
        }
    }
}
