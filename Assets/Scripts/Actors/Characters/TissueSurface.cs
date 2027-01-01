using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Block=BlockModel.Block;

// Sample changed pages and upload meshes on the main thread. A worker can
// rebuild the shell from those pages and the unchanged face snapshot.
internal sealed partial class ResidentSurface
{
    static readonly List<Vector3> oldVertices=new(),oldNormals=new();
    static readonly List<Color32> oldColors=new();
    static readonly List<Block> pageBlocks=new();
    static readonly ushort[] tile=new ushort[512];

    internal static void EmitPage(TissueBody.Grid grid,int key,List<Block> output)
    {
        var data=grid.pages[key];
        if(data==null)return;
        for(int i=0;i<512;i++)tile[i]=data[i];
        int begin=output.Count;
        ResidentModel.Cube(output,tile,8,8,0,0,0,8);
        var shift=((Vector3)grid.Origin(key)+new Vector3(4,0,4))/16;
        for(int i=begin;i<output.Count;i++)
        {
            var b=output[i];b.partId=grid.id;b.min+=shift;output[i]=b;
        }
    }

    void ClearOutput()
    {
        vertices.Clear();normals.Clear();colors.Clear();indices.Clear();faceLabels.Clear();
        faces.Clear();compact=coarse=false;
    }

    void PreparePages(BlockModel model)
    {
        for(int i=0;i<256;i++)palette[i]=Color.magenta;
        if(model.library)foreach(var m in model.library.materials)
            if(m!=null && (uint)m.id<256)palette[m.id]=m.color;
        if(filled.Length<1000)filled=new byte[1000];
    }

    void Page(TissueBody.Grid g,int key,ActorMaterials substances,BlockModel model)
    {
        pageBlocks.Clear();
        EmitPage(g,key,pageBlocks);
        if(pageBlocks.Count==0)return;
        // A uniform 8³ block can span eight different wet/burnt sites.
        if(g.marks?.Coated==true && pageBlocks.Count==1 && pageBlocks[0].divisions==2)
        {
            var whole=pageBlocks[0];
            pageBlocks.Clear();
            for(int i=0;i<8;i++)
            {
                var b=whole;b.divisions=4;
                b.min+=new Vector3(i&1,(i>>1)&1,(i>>2)&1)*.25f;
                pageBlocks.Add(b);
            }
        }
        var min=g.Origin(key)-Vector3Int.one;
        int index=0;
        for(int z=0;z<10;z++)for(int y=0;y<10;y++)for(int x=0;x<10;x++)
            filled[index++]=(byte)(g.Get(min+new Vector3Int(x,y,z))!=0?1:0);
        Draw(pageBlocks,g.id,substances,min,Vector3Int.one*10,100,model.anatomyShell,model.checkShirt,g.marks);
    }

    void Keep(TissueBody.Grid g,Mesh old,HashSet<int> changed)
    {
        if(sources.TryGetValue(old,out var raw))
        {
            compact=true;
            sourceBounds=g.bounds;
            foreach(var face in raw)if(!changed.Contains(g.Index(face.Cell)))faces.Add(face);
            return;
        }
        old.GetVertices(oldVertices);old.GetNormals(oldNormals);old.GetColors(oldColors);
        bool shell=RestoreLattice(old);
        for(int i=0;i<oldVertices.Count;i+=4)
        {
            var normal=oldNormals[i];
            var center=(oldVertices[i]+oldVertices[i+2])*8-normal*.25f;
            int key=g.Index(Vector3Int.FloorToInt(center));
            if(changed.Contains(key))continue;
            if(shell)faceLabels.Add(Mathf.Abs((int)oldLattice[i].w)%256);
            int k=vertices.Count;
            for(int j=i;j<i+4;j++){vertices.Add(oldVertices[j]);normals.Add(normal);colors.Add(oldColors[j]);}
            int sign=normal.x+normal.y+normal.z>0?1:-1;
            indices.Add(k);indices.Add(k+2-sign);indices.Add(k+2);
            indices.Add(k);indices.Add(k+2);indices.Add(k+2+sign);
        }
    }

    internal static Mesh Patch(BlockModel model,TissueBody.Grid g,Mesh old,ActorMaterials substances)
    {
        main.ClearOutput();main.PreparePages(model);
        main.Keep(g,old,g.dirty);
        foreach(int key in g.dirty)main.Page(g,key,substances,model);
        g.dirty.Clear();
        return main.Surface(model,g.id);
    }

    // One staging buffer for the whole queue. Keep the old surface visible
    // until the replacement is complete. A second hit can queue another pass.
    internal sealed class PatchWork
    {
        readonly List<Vector3> position=new(),normal=new();
        readonly List<Color32> color=new();
        readonly List<int> triangles=new(),pages=new();
        readonly List<int> labels=new();
        readonly List<SkinFace> patchFaces=new();
        readonly HashSet<int> changed=new();
        int next,revision;
        Mesh basis;
        readonly TaskFactory workers;
        Task<ResidentSurface> pending;
        ResidentSurface spare;

        internal PatchWork(TaskFactory workers)=>this.workers=workers;

        internal void Reset(){basis=null;next=0;pending=null;}

        void StartSkin(BlockModel model,TissueBody.Grid g,SkinFace[] raw)
        {
            // Patch pages were sampled during the game step. The worker only
            // reads face data and fixed page coordinates. No live cells, actor
            // transforms, materials or Unity meshes are passed to it.
            var input=new PartInput(model,g.id,game:true);
            var skip=new HashSet<int>(changed);
            var builder=spare??new ResidentSurface();
            spare=null;
            builder.ClearOutput();
            builder.compact=true;
            builder.sourceBounds=g.bounds;
            builder.faces.AddRange(patchFaces);
            pending=workers.StartNew(()=>
            {
                foreach(var face in raw)if(!skip.Contains(g.Index(face.Cell)))builder.faces.Add(face);
                builder.Finish(input);
                return builder;
            });
        }
        internal bool Advance(BlockModelActor actor,TissueBody.Grid g,long until)
        {
            if(!g.Available || g.dirty.Count==0 || !actor.Surfaces.TryGetValue(g.id,out var surface) ||
                !surface || !surface.sharedMesh)return true;
            if(basis!=surface.sharedMesh)
            {
                pending=null;
                basis=surface.sharedMesh;
                position.Clear();normal.Clear();color.Clear();triangles.Clear();
                labels.Clear();patchFaces.Clear();
                pages.Clear();pages.AddRange(g.dirty);
                changed.Clear();changed.UnionWith(g.dirty);
                next=0;revision=actor.tissue.Revision;
            }
            if(pending!=null)
            {
                if(!pending.IsCompleted)return false;
                if(pending.IsFaulted)
                {
                    Debug.LogException(pending.Exception);
                    actor.RefreshWound(g);
                    return true;
                }
                spare=pending.GetAwaiter().GetResult();
                actor.ReplaceMesh(g.id,surface,spare.Upload(actor.model.name,g.id));
                if(actor.tissue.Revision==revision)g.dirty.Clear();
                return true;
            }
            main.ClearOutput();main.PreparePages(actor.model);
            main.compact=sources.TryGetValue(basis,out var raw);
            while(next<pages.Count)
            {
                main.Page(g,pages[next++],actor.substances,actor.model);
                if(System.Diagnostics.Stopwatch.GetTimestamp()>=until)break;
            }
            int offset=position.Count;
            position.AddRange(main.vertices);normal.AddRange(main.normals);color.AddRange(main.colors);
            labels.AddRange(main.faceLabels);patchFaces.AddRange(main.faces);
            foreach(int i in main.indices)triangles.Add(i+offset);
            if(next<pages.Count || System.Diagnostics.Stopwatch.GetTimestamp()>=until)return false;
            if(workers!=null && raw!=null && raw.Length>=1200)
            {
                StartSkin(actor.model,g,raw);
                return false;
            }
            main.ClearOutput();
            main.vertices.AddRange(position);main.normals.AddRange(normal);main.colors.AddRange(color);main.indices.AddRange(triangles);
            main.faceLabels.AddRange(labels);main.faces.AddRange(patchFaces);
            main.Keep(g,basis,changed);
            actor.ReplaceMesh(g.id,surface,main.Surface(actor.model,g.id));
            if(actor.tissue.Revision==revision)g.dirty.Clear();
            return true;
        }
    }
}

internal sealed partial class TissueBody
{
    internal bool pendingVisual;
    internal void RefreshAll()
    {
        pendingVisual=false;
        if(!actor || actor.tissue!=this)return;
        foreach(var g in parts.Values)actor.RefreshWound(g);
    }

    // One entry per part even when dozens of pellets hit before the next frame.
    internal sealed class Visuals
    {
        readonly Queue<(TissueBody body,Grid part)> queue=new();
        readonly HashSet<Grid> queued=new();
        readonly ResidentSurface.PatchWork work;
        internal Visuals(TaskFactory workers=null)=>work=new ResidentSurface.PatchWork(workers);
        internal int Count=>queue.Count;
        internal void Schedule(TissueBody body,bool show=false)
        {
            // Lost limbs leave the scene immediately. Hidden cuts change the
            // collision grid immediately too, but share one remesh on reveal.
            bool hidden=!show && body.actor.GeometryHidden;
            body.pendingVisual=false;
            foreach(var g in body.parts.Values)
            {
                if(!g.Available)body.actor.RefreshWound(g);
                else if(g.dirty.Count>0)
                {
                    if(hidden)body.pendingVisual=true;
                    else if(queued.Add(g))queue.Enqueue((body,g));
                }
            }
        }
        internal void Draw(double budgetMs)
        {
            long until=System.Diagnostics.Stopwatch.GetTimestamp()+
                (long)(budgetMs*.001*System.Diagnostics.Stopwatch.Frequency);
            while(queue.Count>0)
            {
                var (body,part)=queue.Peek();
                bool active=body.actor && body.actor.tissue==body && part.Available;
                if(active && !work.Advance(body.actor,part,until))return;
                work.Reset();queue.Dequeue();
                if(active && part.dirty.Count>0)queue.Enqueue((body,part));
                else queued.Remove(part);
                if(System.Diagnostics.Stopwatch.GetTimestamp()>=until)return;
            }
        }
    }
}
