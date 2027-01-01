using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// Кратковременные метки порций, уже попавших в сетку. Не участвуют в выборе
// реакции, переносе массы или генераторе случайных чисел симуляции.
internal sealed class WeaponResidue
{
    const int Limit=128;
    internal struct Tag
    {
        internal byte substance;
        internal Color32 color;
        internal float time;
    }

    readonly VoxelWorld world;
    readonly Dictionary<int,Tag> tags=new(Limit);
    readonly int[] chunks;
    readonly int[] keys=new int[Limit];
    readonly (Vector3 pos,Color32 tint)[] pending=new (Vector3,Color32)[64];
    int events;
    internal int Count => tags.Count;

    internal WeaponResidue(VoxelWorld w)
    {
        world=w;
        chunks=new int[w.chunkCount];
    }

    // Вне затронутых чанков не берём блокировку на горячем пути потока.
    bool Active(int i) => i>=0 && Volatile.Read(ref chunks[i>>VoxelWorld.ChunkShift])!=0;

    void Set(int i,Tag tag)
    {
        if(tag.substance==0)
        {
            if(tags.Remove(i)) Interlocked.Decrement(ref chunks[i>>VoxelWorld.ChunkShift]);
            return;
        }
        if(!tags.ContainsKey(i))
        {
            if(tags.Count>=Limit)return;
            Interlocked.Increment(ref chunks[i>>VoxelWorld.ChunkShift]);
        }
        tags[i]=tag;
    }
    internal void Track(int i,byte material,Color32 color)
    {
        if(material==0 || color.a==0)return;
        lock(tags) Set(i,new Tag {substance=material,color=color,time=1.6f});
    }
    internal void Forget(int i)
    {
        if(Active(i))lock(tags)Set(i,default);
    }
    internal void Swap(int i,int j)
    {
        if(!Active(i) && !Active(j))return;
        lock(tags)
        {
            tags.TryGetValue(i,out var a);
            tags.TryGetValue(j,out var b);
            Set(i,default); Set(j,a); Set(i,b);
        }
    }
    internal void Flow(int i,int j,float remaining)
    {
        if(!Active(i))return;
        lock(tags)
        {
            if(!tags.TryGetValue(i,out var tag))return;
            if(remaining<=.00001f)Set(i,default);
            // Сохраняем одну метку на клетку. При смешивании разных источников
            // не присваиваем всей смеси новый цвет.
            if(!tags.ContainsKey(j))Set(j,tag);
        }
    }
    internal Tag Match(int x,byte mx,int y,byte my)
    {
        if(!Active(x) && !Active(y))return default;
        lock(tags)
        {
            if(tags.TryGetValue(x,out var a) && a.substance==mx)return a;
            return y>=0 && tags.TryGetValue(y,out var b) && b.substance==my ? b : default;
        }
    }
    internal void React(int i,Tag tag)
    {
        lock(tags)
        {
            if(events==pending.Length)return;
            world.Coords(i,out int x,out int y,out int z);
            pending[events++]=(new Vector3(x+.5f,y+.5f,z+.5f),tag.color);
        }
    }

    // Только между тиками, когда все воркеры завершены.
    internal void Drain(ShotEffects fx,float dt)
    {
        for(int i=0;i<events;i++)
        {
            var (pos,tint)=pending[i];
            using var impact=fx.waves?.Begin(Vector3Int.FloorToInt(pos),Vector3Int.up);
            fx.Cell(pos,tint,.19f,1.05f);
        }
        events=0;
        int n=0;
        foreach(int key in tags.Keys)keys[n++]=key;
        for(int k=0;k<n;k++)
        {
            int i=keys[k];
            Tag tag=tags[i];
            tag.time-=dt;
            if(tag.time<=0 || !world.chunkLoaded[world.ChunkOf(i)] ||
                (world.g[i]!=tag.substance && (!world.IsMixed(i)||world.Mixture(i).Amount(tag.substance)<=0)))
                Set(i,default);
            else tags[i]=tag;
        }
    }
    internal void Recycle(int ch)
    {
        if(chunks[ch]==0)return;
        int n=0;
        foreach(int key in tags.Keys) if(world.ChunkOf(key)==ch) keys[n++]=key;
        for(int k=0;k<n;k++)Set(keys[k],default);
    }
}
