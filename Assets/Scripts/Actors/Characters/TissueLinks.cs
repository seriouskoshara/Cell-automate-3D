using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

// The complete scan runs only for ambiguous or large cuts. Labels include a
// one-cell empty border, so every enqueued cell has six valid array neighbours.
[BurstCompile]
internal struct TissueFlood : IJob
{
    internal struct Socket
    {
        internal Vector3 position;
        internal float limit;
        internal int id,linked;
    }

    [ReadOnly] internal NativeArray<byte> pages;
    internal NativeArray<byte> labels;
    internal NativeArray<int> queue;
    internal NativeArray<Socket> sockets;
    internal NativeArray<int> result;
    internal int nx,nz,width,slice;
    internal bool human,bone;
    internal Vector3 origin;
    internal float limit;

#if ENABLE_MONO
    internal static void WarmUp()
    {
        // Run the same synchronous job on one isolated cell. It owns no
        // game data and does not modify any character or perf counters.
        using var pages=new NativeArray<byte>(512,Allocator.TempJob);
        using var labels=new NativeArray<byte>(1000,Allocator.TempJob);
        using var queue=new NativeArray<int>(1000,Allocator.TempJob);
        using var result=new NativeArray<int>(2,Allocator.TempJob);
        using var sockets=new NativeArray<Socket>(0,Allocator.TempJob);
        var job=new TissueFlood{pages=pages,labels=labels,queue=queue,result=result,sockets=sockets,
            nx=1,nz=1,width=10,slice=100,origin=Vector3.one};
        job.pages[0]=1;
        job.Run();
    }
#endif

    public void Execute()
    {
        int seed=-1,total=0;
        float best=float.PositiveInfinity;
        // The queue is unused until the seed is found. Its prefix holds
        // original page indices, in the same order as the uncompressed grid.
        for(int slot=0;slot<pages.Length/512;slot++)
        {
            int page=queue[slot];
            int ox=(page%nx)*8+1,oy=(page/(nx*nz))*8+1,oz=(page/nx%nz)*8+1;
            for(int j=0;j<512;j++)
            {
                int m=pages[slot*512+j];
                if(m==0)continue;
                int x=ox+(j&7),y=oy+(j>>6),z=oz+((j>>3)&7);
                int k=x+z*width+y*slice;
                if(bone?m!=56 && m!=64 && m!=65 && m!=82:human && m>11 && m<55)
                {
                    if(!bone)labels[k]=3;
                    continue;
                }
                labels[k]=1;total++;
                float dx=x-origin.x,dy=y-origin.y,dz=z-origin.z;
                float d=dx*dx+dy*dy+dz*dz;
                if(d<best){best=d;seed=k;}
            }
        }
        result[0]=0;result[1]=0;
        if(seed<0 || best>limit)return;
        result[0]=1;
        queue[0]=seed;labels[seed]=2;
        int end=1;
        Spread(ref end,1);
        for(int j=0;j<sockets.Length;j++)
        {
            var a=sockets[j];
            if(Connected(a))a.linked=1;
            sockets[j]=a;
        }
        if(bone || end==total)return;
        // Clothing inherits the nearest component, but can't bridge a gap.
        end=0;
        for(int i=0;i<labels.Length;i++)if(labels[i]==1 || labels[i]==2)queue[end++]=i;
        Spread(ref end,3);
        int lost=0;
        for(int i=0;i<end;i++)if(labels[queue[i]]==1)queue[lost++]=queue[i];
        result[1]=lost;
    }

    // Only the connected component has label 2 at this point. Look near
    // the joint instead of converting every visited index back to XYZ.
    // Round outwards, then use the original squared-distance test.
    bool Connected(Socket a)
    {
        float r=Mathf.Sqrt(a.limit);
        var p=a.position;
        int x0=Mathf.FloorToInt(Mathf.Max(1,p.x-r)),x1=Mathf.CeilToInt(Mathf.Min(width-2,p.x+r));
        int y0=Mathf.FloorToInt(Mathf.Max(1,p.y-r)),y1=Mathf.CeilToInt(Mathf.Min(labels.Length/slice-2,p.y+r));
        int z0=Mathf.FloorToInt(Mathf.Max(1,p.z-r)),z1=Mathf.CeilToInt(Mathf.Min(slice/width-2,p.z+r));
        for(int y=y0;y<=y1;y++)
        for(int z=z0;z<=z1;z++)
        {
            int row=y*slice+z*width;
            for(int x=x0;x<=x1;x++)
            {
                if(labels[row+x]!=2)continue;
                float dx=x-p.x,dy=y-p.y,dz=z-p.z;
                if(dx*dx+dy*dy+dz*dz<=a.limit)return true;
            }
        }
        return false;
    }

    void Spread(ref int end,byte from)
    {
        for(int i=0;i<end;i++)
        {
            int k=queue[i];
            byte to=labels[k];
            Visit(k-1,ref end,from,to);Visit(k+1,ref end,from,to);
            Visit(k-width,ref end,from,to);Visit(k+width,ref end,from,to);
            Visit(k-slice,ref end,from,to);Visit(k+slice,ref end,from,to);
        }
    }

    void Visit(int k,ref int end,byte from,byte to)
    {
        if(labels[k]!=from)return;
        labels[k]=to;queue[end++]=k;
    }
}

internal sealed partial class TissueBody
{
    static readonly Vector3Int[] axes={Vector3Int.left,Vector3Int.right,Vector3Int.up,Vector3Int.down,
        new(0,0,-1),new(0,0,1)};
    readonly List<Vector3Int> work=new();
    readonly HashSet<Vector3Int> visited=new(),border=new();
    internal int FullSearches {get;private set;}
    internal static bool Bone(int m)=>m is 56 or 64 or 65 or 82;
    bool Holds(int m,bool bone)=>bone?Bone(m):m>0 && (!human || m<=11 || m>=55);
    const int LocalLimit=96;
    // У крупной раны связность проверяется по всей сетке. Для кости
    // порог независим: её могли задеть только в самом конце канала.
    void RecordCut(Grid g,Vector3Int p,byte material)
    {
        bool tissue=Holds(material,false),bone=Bone(material);
        if(tissue)g.tissueCuts++;
        if(bone)g.boneCuts++;
        // Первая запись нужна и при удалении последней клетки одежды.
        if(g.changed.Count==0 || tissue && g.tissueCuts<=LocalLimit || bone && g.boneCuts<=LocalLimit)
            g.changed.Add((p,material));
    }

    // All surviving neighbours of the deleted set are still connected. This is
    // sufficient to rule out a split. Failure here only requests a wider test.
    bool Local(Grid g,bool bone)
    {
        border.Clear();visited.Clear();work.Clear();
        var lo=g.high;var hi=g.low;
        foreach(var e in g.changed)
        {
            if(!Holds(e.material,bone))continue;
            lo=Vector3Int.Min(lo,e.at);hi=Vector3Int.Max(hi,e.at);
            foreach(var axis in axes)
            {
                var p=e.at+axis;
                if(Holds(g.Get(p),bone))border.Add(p);
            }
        }
        if(border.Count<2)return true;
        foreach(var p in border){work.Add(p);visited.Add(p);break;}
        border.Remove(work[0]);
        lo-=Vector3Int.one*2;hi+=Vector3Int.one*2;
        for(int i=0;i<work.Count && i<4096;i++)
            foreach(var axis in axes)
            {
                var p=work[i]+axis;
                if(p.x<lo.x || p.x>hi.x || p.y<lo.y || p.y>hi.y || p.z<lo.z || p.z>hi.z ||
                    !Holds(g.Get(p),bone) || !visited.Add(p))continue;
                if(border.Remove(p) && border.Count==0)return true;
                work.Add(p);
            }
        return false;
    }

    // Anchors on each side of a joint are chosen on the intact model. Comparing
    // to the original distance keeps an empty stump from becoming a new joint.
    sealed class Anchor
    {
        internal Vector3 position;
        internal float limit;
        internal bool reached=true;
        internal Anchor Copy()=>(Anchor)MemberwiseClone();
        internal Anchor(Grid g,Vector3 position,bool bone,TissueBody owner)
        {
            this.position=position;
            float best=float.PositiveInfinity;
            foreach(var b in g.original)if(owner.Holds(b.materialId,bone))
                    best=Mathf.Min(best,b.Box.SqrDistance(position/16)*256);
            float radius=Mathf.Sqrt(best)+(bone?2.5f:3.5f);
            limit=radius*radius;
        }
    }
    readonly Dictionary<int,Anchor> start=new(),end=new(),endsBone=new(),startsBone=new();
    internal readonly Dictionary<int,List<BlockModel.Block>> fragments=new();
    internal readonly List<int> lostParts=new();

    void Anchors(Grid g)
    {
        if(g.id==root)return;
        start[g.id]=new Anchor(g,g.pivot,false,this);
        if(g.hasBone)startsBone[g.id]=new Anchor(g,g.pivot,true,this);
        if(!parts.TryGetValue(g.parent,out var parent))return;
        end[g.id]=new Anchor(parent,g.pivot,false,this);
        if(parent.hasBone && parent.id!=root)endsBone[g.id]=new Anchor(parent,g.pivot,true,this);
    }

    bool AnchorHit(Grid g,bool bone)
    {
        foreach(var e in g.changed)if(Holds(e.material,bone))
        {
            var p=(Vector3)e.at+Vector3.one*.5f;
            if((bone?startsBone:start).TryGetValue(g.id,out var a) && (p-a.position).sqrMagnitude<=a.limit)return true;
            foreach(var endpoint in bone?endsBone:end)
                if(parts[endpoint.Key].parent==g.id && (p-endpoint.Value.position).sqrMagnitude<=endpoint.Value.limit)return true;
        }
        return false;
    }

    // Rebuild only this part. Never infer a severed joint from a search budget.
    void Flood(Grid g,bool bone)
    {
        FullSearches++;
        long time=PerfStats.Now();
        Search(g,bone);
        PerfStats.crowd.searches++;
        PerfStats.crowd.flood+=PerfStats.Now()-time;
    }

    void Search(Grid g,bool bone)
    {
        var low=g.low-Vector3Int.one;var size=g.high-low+Vector3Int.one;
        int width=size.x,slice=width*size.z,n=slice*size.y;
        using var labels=new NativeArray<byte>(n,Allocator.TempJob);
        using var queue=new NativeArray<int>(n,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
        var slots=queue;
        int used=0;
        for(int k=0;k<g.pages.Length;k++)if(g.pages[k]!=null)slots[used++]=k;
        using var pages=new NativeArray<byte>(used*512,Allocator.TempJob,NativeArrayOptions.UninitializedMemory);
        using var result=new NativeArray<int>(2,Allocator.TempJob);
        for(int k=0;k<used;k++)NativeArray<byte>.Copy(g.pages[slots[k]],0,pages,k*512,512);

        (bone?startsBone:start).TryGetValue(g.id,out var anchor);
        var targets=bone?endsBone:end;
        int count=0;
        foreach(var entry in targets)if(parts[entry.Key].parent==g.id)count++;
        using var storage=new NativeArray<TissueFlood.Socket>(count,Allocator.TempJob);
        var sockets=storage;
        var offset=(Vector3)low+Vector3.one*.5f;
        int index=0;
        foreach(var entry in targets)if(parts[entry.Key].parent==g.id)
            sockets[index++]=new TissueFlood.Socket{id=entry.Key,position=entry.Value.position-offset,limit=entry.Value.limit};
        new TissueFlood{
            pages=pages,labels=labels,queue=queue,result=result,sockets=sockets,
            nx=g.span.x,nz=g.span.z,width=width,slice=slice,human=human,bone=bone,
            origin=(anchor?.position??g.bounds.center*16)-offset,limit=anchor?.limit??float.PositiveInfinity
        }.Run();

        foreach(var socket in sockets)targets[socket.id].reached=socket.linked!=0;
        if(bone){g.load=result[0]!=0;return;}
        if(result[0]==0){Detach(g);return;}
        for(int i=0;i<result[1];i++)
        {
            int k=queue[i];
            SeparateCell(g,low+new Vector3Int(k%width,k/slice,k%slice/width));
        }
        foreach(var socket in sockets)if(socket.linked==0)Detach(parts[socket.id]);
    }

    void SeparateCell(Grid g,Vector3Int p)
    {
        byte m=g.Get(p);
        if(m==0)return;
        if(!fragments.TryGetValue(g.id,out var list))fragments.Add(g.id,list=new());
        list.Add(new BlockModel.Block{partId=g.id,divisions=16,materialId=m,min=(Vector3)p/16});
        Remove(g,p,true,false);
    }

    void Detach(Grid g)
    {
        if(!g.attached)return;
        g.attached=false;
        LostVolume+=g.count;
        lostParts.Add(g.id);
        foreach(var child in parts.Values)if(child.parent==g.id)Detach(child);
    }

    internal void Resolve()
    {
        foreach(var g in parts.Values)
        {
            if(!g.attached || g.changed.Count==0)continue;
            int tissue=g.tissueCuts,bones=g.boneCuts;
            if(bones>0)channel.bone=true;
            if(g.count==0){Detach(g);continue;}
            if(tissue>0 && (tissue>LocalLimit || !Local(g,false) || AnchorHit(g,false)))Flood(g,false);
            if(g.attached && g.hasBone && g.id!=root && bones>0 &&
                (bones>LocalLimit || !Local(g,true) || AnchorHit(g,true)))Flood(g,true);
            g.tissueCuts=g.boneCuts=0;
            g.changed.Clear();
        }
        Abilities();
    }
}
