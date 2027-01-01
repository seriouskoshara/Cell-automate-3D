using System;
using System.Collections.Generic;
using UnityEngine;

// Последние выгруженные колонки забега. Один бит на клетку, до 16 МиБ
// при высоте 256. В кэше нет ссылок на слоты, пул или файлы архива.
internal sealed class DistantCover
{
    const int Capacity=2048;
    static readonly byte[] Empty=new byte[VoxelWorld.ChunkVolume];
    readonly byte[] stops=new byte[256];
    readonly Dictionary<int,byte[]> saved=new();
    readonly Queue<(int key,byte[] bits)> order=new();
    readonly List<byte[]> batch=new();
    readonly Stack<byte[]> free=new();

    internal DistantCover(MaterialRegistry registry)
    {
        for(int i=1;i<256;i++)stops[i]=Projectiles.Passable(registry,(byte)i,0)?(byte)0:(byte)1;
    }

    // Размеры буферов и словари меняет только главный поток.
    internal void Begin(int count,int layers)
    {
        for(int i=0;i<count;i++)
            batch.Add(free.Count>0 ? free.Pop() : new byte[layers*VoxelWorld.ChunkVolume/8]);
    }

    // Вызывается тем же работником, который только что снял колонку.
    internal void Capture(int index,WorldColumn column)
    {
        var ids=column.ids;
        var bits=batch[index];
        const int n=VoxelWorld.ChunkVolume;
        for(int layer=0;layer<ids.Length;layer+=n)
        {
            if(ids.AsSpan(layer,n).SequenceEqual(Empty))
            {
                Array.Clear(bits,layer>>3,n>>3);
                continue;
            }
            for(int i=layer;i<layer+n;i+=8)
                bits[i>>3]=(byte)(stops[ids[i]] | stops[ids[i+1]]<<1 | stops[ids[i+2]]<<2 | stops[ids[i+3]]<<3 |
                    stops[ids[i+4]]<<4 | stops[ids[i+5]]<<5 | stops[ids[i+6]]<<6 | stops[ids[i+7]]<<7);
        }
    }

    static int Key(int x,int z)=>(uint)x<VoxelWorld.MapColumns && (uint)z<VoxelWorld.MapColumns ?
        x+z*VoxelWorld.MapColumns : -1;

    internal void Publish(List<WorldColumn> outgoing,List<WorldColumn> incoming)
    {
        foreach(var c in incoming)saved.Remove(Key(c.x,c.z));
        for(int i=0;i<batch.Count;i++)
        {
            var c=outgoing[i];
            int key=Key(c.x,c.z);
            if(order.Count==Capacity)
            {
                var first=order.Dequeue();
                if(saved.TryGetValue(first.key,out var live) && live==first.bits)saved.Remove(first.key);
                free.Push(first.bits);
            }
            order.Enqueue((key,batch[i]));
            saved[key]=batch[i];
        }
        batch.Clear();
    }

    internal bool Known(Vector3 cells)=>saved.ContainsKey(Key(Mathf.FloorToInt(cells.x)>>4,Mathf.FloorToInt(cells.z)>>4));

    // Шаг по границам вокселей в мировых координатах. Неизвестные участки
    // дальше проверяются по тем же треугольникам, что и при отрисовке.
    internal bool Blocks(Vector3 a,Vector3 b,WindowPanes panes)
    {
        if(saved.Count==0)return false;
        Vector3 d=b-a;
        var p=Vector3Int.FloorToInt(a);
        var end=Vector3Int.FloorToInt(b);
        int sx=d.x>0?1:-1,sy=d.y>0?1:-1,sz=d.z>0?1:-1;
        static float Step(float v)=>v==0?float.PositiveInfinity:1/Mathf.Abs(v);
        static float First(float at,int i,float v)=>v==0?float.PositiveInfinity:(i+(v>0?1:0)-at)/v;
        float dx=Step(d.x),dy=Step(d.y),dz=Step(d.z);
        float tx=First(a.x,p.x,d.x),ty=First(a.y,p.y,d.y),tz=First(a.z,p.z,d.z);
        int previous=-1;
        byte[] bits=null;
        while(true)
        {
            int k=Key(p.x>>4,p.z>>4);
            if(k!=previous){saved.TryGetValue(k,out bits);previous=k;}
            if(bits!=null && (uint)p.y<(uint)(bits.Length>>5))
            {
                int i=(p.y<<8)|((p.z&15)<<4)|(p.x&15);
                if((bits[i>>3]&(1<<(i&7)))!=0 || panes?.DistantPane(p)==true)return true;
            }
            if(p==end)return false;
            if(p.x==end.x)tx=float.PositiveInfinity;
            if(p.y==end.y)ty=float.PositiveInfinity;
            if(p.z==end.z)tz=float.PositiveInfinity;
            if(tx<=ty && tx<=tz){p.x+=sx;tx+=dx;}
            else if(ty<=tz){p.y+=sy;ty+=dy;}
            else {p.z+=sz;tz+=dz;}
        }
    }
}
