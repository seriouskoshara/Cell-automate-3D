using System.Collections.Generic;
using UnityEngine;

// У моделей собственные палитры и более мелкая сетка. Замены относятся к месту
// на конкретной детали, поэтому поворот сустава не сдвигает вещество по телу.
internal sealed class ActorMaterials
{
    readonly Dictionary<(int,Vector3,float),byte> cells=new();
    MaterialLibrary library;
    internal bool Empty=>cells.Count==0;
    internal void Clear() { cells.Clear();library=null; }
    internal byte At(BlockModel.Block b)=>cells.TryGetValue((b.partId,b.min,b.Size),out byte id) ? id : (byte)0;
    internal Color Tint(BlockModel.Block b,Color original)
    {
        if(Empty || !library) return original;
        byte id=At(b);
        return id!=0 && id<library.materials.Count ? library.materials[id].color : original;
    }

    internal void Convert(BlockModelActor actor,Vector3 center,float radius,byte id,MaterialLibrary lib)
    {
        if(!actor || !actor.model || !lib || id==0 || id>=lib.materials.Count) return;
        library=lib;
        var changed=new HashSet<int>();
        // Положение центра переводим из мировых координат в сетку каждой кости.
        var poses=new Dictionary<int,(Vector3 center,Vector3 scale)>();
        foreach(var entry in actor.Surfaces)
        {
            var filter=entry.Value;
            if(!filter || !filter.sharedMesh) continue;
            var t=filter.transform;
            poses.Add(entry.Key,(t.InverseTransformPoint(center),t.lossyScale));
        }
        foreach(var b in actor.model.blocks)
        {
            if(!poses.TryGetValue(b.partId,out var pose)) continue;
            var delta=Vector3.Scale(b.Centroid-pose.center,pose.scale);
            if(delta.sqrMagnitude>radius*radius || At(b)==id) continue;
            cells[(b.partId,b.min,b.Size)]=id;
            changed.Add(b.partId);
        }
        foreach(int part in changed) actor.RefreshMaterial(part);
    }
}
