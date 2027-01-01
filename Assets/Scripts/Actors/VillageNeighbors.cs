using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Only during Tick. Keep the order of active, including ties in formation,
    // collision responses and target selection. Move each entry after its turn.
    readonly Neighbors neighbors=new();
    internal sealed class Neighbors
    {
        const float Side=4;
        readonly Dictionary<Vector2Int,List<int>> cells=new();
        readonly Stack<List<int>> pool=new();
        readonly List<Creature> found=new();
        uint[] bits=Array.Empty<uint>();
        Vector2Int[] keys=Array.Empty<Vector2Int>();
        int count;
        internal float widest;
        internal bool enabled;
        static Vector2Int Key(Vector3 p)=>new(Mathf.FloorToInt(p.x/Side),Mathf.FloorToInt(p.z/Side));

        internal void Begin(List<Creature> actors)
        {
            enabled=actors.Count>=16;
            if(!enabled)return;
            foreach(var list in cells.Values){list.Clear();pool.Push(list);}
            cells.Clear();
            count=0;widest=0;
            foreach(var a in actors)Add(a);
        }

        void Insert(Vector2Int key,int index)
        {
            if(!cells.TryGetValue(key,out var list))cells.Add(key,list=pool.Count>0?pool.Pop():new());
            list.Add(index);
        }

        internal void Add(Creature a)
        {
            if(!enabled)return;
            if(count==keys.Length)
            {
                Array.Resize(ref keys,Math.Max(32,count*2));
                bits=new uint[keys.Length/32];
            }
            widest=Math.Max(widest,a.body.radius);
            Insert(keys[count]=Key(a.position),count);
            count++;
        }

        internal void Move(Creature a,int index)
        {
            if(!enabled)return;
            widest=Math.Max(widest,a.body.radius);
            var next=Key(a.position);
            if(next==keys[index])return;
            cells[keys[index]].Remove(index);
            Insert(keys[index]=next,index);
        }

        // Scratch result consumed before the next query. Exact distance and
        // vertical checks stay with the caller. Large queries use the flat list.
        internal List<Creature> Query(List<Creature> actors,Vector3 at,float radius)
        {
            if(!enabled || actors.Count!=count)return actors;
            var delta=new Vector3(radius,0,radius);
            var lo=Key(at-delta);var hi=Key(at+delta);
            if((hi.x-lo.x+1)*(hi.y-lo.y+1)>=count)return actors;
            int words=(count+31)>>5;
            Array.Clear(bits,0,words);
            for(int z=lo.y;z<=hi.y;z++)
            for(int x=lo.x;x<=hi.x;x++)
                if(cells.TryGetValue(new Vector2Int(x,z),out var list))
                    foreach(int i in list)bits[i>>5]|=1u<<(i&31);
            found.Clear();
            for(int j=0;j<words;j++)
            {
                uint mask=bits[j];
                while(mask!=0)found.Add(actors[(j<<5)+CellOperations.PopFirst(ref mask)]);
            }
            return found;
        }
    }

    List<Creature> Near(Vector3 at,float distance)=>neighbors.Query(active,at,distance);
}
