using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Block=BlockModel.Block;
using Input=ResidentSurface.PartInput;

// One owner for all shots, including both branches of a division. The workers
// see only managed cell lists and joint snapshots. Upload and release stay on
// the main thread, independently of the IMGUI repaint rate.
internal sealed class GrowthFrames : IDisposable
{
    sealed class Piece
    {
        internal Input input;
        internal List<Block> cells;
        internal Mesh mesh;
    }

    sealed class Stage
    {
        internal GrowthBody body;
        internal Piece[] parts;
        internal readonly Dictionary<int,Mesh> meshes=new();
    }

    sealed class Lane
    {
        internal readonly ResidentSurface builder=new();
        internal Piece piece;
        internal Task<bool> task;
        internal void Start(Piece next,TaskFactory workers)
        {
            piece=next;
            task=workers.StartNew(()=>builder.Prepare(next.input,next.cells,out _));
        }
    }

    readonly TaskFactory workers;
    readonly BlockModel source;
    readonly Lane[] lanes={new(),new(),new()};
    readonly List<Stage> stages=new();
    readonly Dictionary<GrowthBody,Stage> ready=new();
    readonly Queue<Piece> pending=new();
    readonly List<Mesh> owned=new();
    Task<Piece[]> plan;
    Piece[] previous;
    int planned;
    internal bool Ready(GrowthBody body)=>ready.ContainsKey(body);
    internal bool Complete=>ready.Count==stages.Count;
    internal Dictionary<int,Mesh> this[GrowthBody body]=>ready[body].meshes;

    internal GrowthFrames(BlockModel source,TaskFactory workers)
    {
        this.source=source;
        this.workers=workers;
        foreach(var lane in lanes)lane.builder.SetPalette(source);
    }

    internal void Add(GrowthBody body)=>stages.Add(new Stage{body=body});

    static bool Same(BlockModel.Part a,BlockModel.Part b)=>a==null?b==null:
        b!=null && a.id==b.id && a.pivot.Equals(b.pivot);

    // Check the full cell stream, not just volume. An unchanged part can also
    // need different skin weights if a neighbouring joint moved.
    static Piece[] Group(Input[] inputs,List<Block> blocks,Piece[] prior)
    {
        var parts=new Piece[inputs.Length];
        var counts=new int[inputs.Length];
        for(int id=0;id<inputs.Length;id++)
        {
            var input=inputs[id];
            if(input.self==null)continue;
            var old=prior!=null && id<prior.Length?prior[id]:null;
            if(old!=null && Same(old.input.self,input.self) && Same(old.input.parent,input.parent)
                && Same(old.input.child,input.child))parts[id]=old;
        }
        foreach(var b in blocks)
        {
            int id=b.partId,i=counts[id]++;
            var list=parts[id]?.cells;
            if(list==null)continue;
            if(i>=list.Count){parts[id]=null;continue;}
            var a=list[i];
            if(!a.min.Equals(b.min) || a.materialId!=b.materialId || a.divisions!=b.divisions ||
                a.slope!=b.slope || a.clothPin!=b.clothPin || a.houseFinish!=b.houseFinish)parts[id]=null;
        }
        for(int id=0;id<inputs.Length;id++)
        {
            if(inputs[id].self==null)continue;
            if(parts[id]?.cells.Count==counts[id]){counts[id]=0;continue;}
            parts[id]=new Piece{input=inputs[id],cells=new List<Block>(counts[id])};
        }
        foreach(var b in blocks)if(counts[b.partId]>0)parts[b.partId]?.cells.Add(b);
        return parts;
    }

    void Schedule(Stage stage)
    {
        var body=stage.body;
        var inputs=new Input[body.next];
        // Clone the small rig, never the voxel array. PartInput retains the
        // detached Part records after the temporary Unity object is released.
        var rig=source.CloneRig();
        try
        {
            body.FitParts(rig);
            foreach(var n in body.nodes.Values)
                if(n.present && n.volume>0)inputs[n.id]=new Input(rig,n.id);
        }
        finally{ResidentModel.Free(rig);}
        var prior=previous;
        var cells=body.blocks;
        plan=workers.StartNew(()=>Group(inputs,cells,prior));
    }

    internal void Pump()
    {
        if(Complete)return;
        long start=PerfStats.Now();
        if(plan?.IsCompleted==true)
        {
            var parts=stages[planned++].parts=plan.GetAwaiter().GetResult();
            plan=null;
            for(int i=0;i<parts.Length;i++)
                if(parts[i]!=null && (previous==null || i>=previous.Length || previous[i]!=parts[i]))
                    pending.Enqueue(parts[i]);
            previous=parts;
        }
        // Limit queued scratch memory even with two full sets of twin stages.
        if(plan==null && planned<stages.Count && planned-ready.Count<3)Schedule(stages[planned]);
        foreach(var lane in lanes)
        {
            if(lane.task!=null)
            {
                if(!lane.task.IsCompleted)continue;
                if(!lane.task.GetAwaiter().GetResult())throw new InvalidOperationException("Сетка показа мутации");
                var piece=lane.piece;
                var mesh=lane.builder.Upload("Мутация",piece.input.part);
                owned.Add(mesh);
                mesh.hideFlags=HideFlags.HideAndDontSave;
                mesh.UploadMeshData(true);
                piece.mesh=mesh;
                lane.task=null;lane.piece=null;
            }
            if(pending.Count>0)lane.Start(pending.Dequeue(),workers);
            if(PerfStats.ToMs(PerfStats.Now()-start)>=2)break;
        }
        while(ready.Count<planned)
        {
            var stage=stages[ready.Count];
            foreach(var p in stage.parts)if(p!=null && !p.mesh)return;
            foreach(var p in stage.parts)if(p!=null)stage.meshes.Add(p.input.part,p.mesh);
            ready.Add(stage.body,stage);
            stage.parts=null;
        }
    }

    public void Dispose()
    {
        // Skipping never waits on workers. Their private arrays can expire as
        // soon as the current part finishes, without touching a released Mesh.
        foreach(var mesh in owned)ResidentModel.Free(mesh);
        owned.Clear();
        pending.Clear();ready.Clear();stages.Clear();previous=null;
    }
}
