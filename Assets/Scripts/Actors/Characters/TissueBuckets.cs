using System.Collections.Generic;
using UnityEngine;
using Creature=VillagePopulation.Creature;

// Transient world-space broad phase for a projectile step. The small segments
// inside a chunk share one candidate list. Long intervals use the full list.
internal sealed class TissueBuckets
{
    readonly Dictionary<Vector2Int,List<Creature>> byChunk=new();
    readonly Stack<List<Creature>> pool=new();
    readonly List<Creature> empty=new();
    bool ready;

    static Vector2Int Key(Vector3 p)=>new(Mathf.FloorToInt(p.x/VoxelWorld.ChunkSize),
        Mathf.FloorToInt(p.z/VoxelWorld.ChunkSize));
    internal void Reset()
    {
        foreach(var list in byChunk.Values){list.Clear();pool.Push(list);}
        byChunk.Clear();ready=false;
    }

    internal List<Creature> Query(List<Creature> active,Vector3 from,Vector3 to,float vs)
    {
        var key=Key(from);
        if(active.Count<8 || key!=Key(to))return active;
        if(!ready)
        {
            foreach(var c in active)
            {
                if(!c.Alive || c.body==null)continue;
                var b=c.life.tissue?.Outside??(c.body.Actor && c.body.Actor.grown!=null?
                    c.body.Actor.grown.Outside:c.body.Bounds);
                var a=Key(b.min/vs);var z=Key(b.max/vs);
                for(int y=a.y;y<=z.y;y++)for(int x=a.x;x<=z.x;x++)
                {
                    var k=new Vector2Int(x,y);
                    if(!byChunk.TryGetValue(k,out var list))byChunk[k]=list=pool.Count>0?pool.Pop():new();
                    list.Add(c);
                }
            }
            ready=true;
        }
        return byChunk.TryGetValue(key,out var found)?found:empty;
    }
}
