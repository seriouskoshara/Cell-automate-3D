using System;
using UnityEngine;

// Не читает сцену и реестр в рабочем потоке. Координаты корня определяют всю форму дерева.
// Каждая колонка рассматривает и те корни за границей, чьи ветки могут в неё попасть.
internal sealed class ColumnGenerator
{
    internal const int Version = 2;
    readonly VillagePlan village;
    readonly GenSettings s;
    readonly int seed, top, waterLevel;
    readonly float scale, offset;
    readonly byte rock, dirt, sand, water, wood, leaves, grass;
    readonly bool[] liquid = new bool[256];

    internal ColumnGenerator(int seed, int height, GenSettings settings, MaterialLibrary library, VillagePlan village=null)
    {
        this.village = village;
        this.seed = seed;
        s = JsonUtility.FromJson<GenSettings>(JsonUtility.ToJson(settings));
        top = Mathf.Clamp(s.genHeight,10,height);
        waterLevel = Mathf.Clamp(s.waterLevel,0,top-1);
        scale = Mathf.Max(.001f,s.scale);
        var rnd = new SimRandom((uint)seed * 2654435761u + 0x9E3779B9u);
        for (int i=0; i<8; i++) rnd.Rf();
        offset = rnd.Rf()*100f;
        byte Id(string name) => (byte)Math.Max(0,library.materials.FindIndex(m => m.name == name));
        rock = Id("Stone"); dirt = Id("Dirt"); sand = Id("Sand"); water = Id("Water");
        wood = Id("Wood"); leaves = Id("Leaves"); grass = Id("Grass");
        for (int i=1; i<library.materials.Count && i<256; i++)
            liquid[i] = library.materials[i].kind == MatKind.Liquid;
    }

    internal int WaterLevel => waterLevel;
    internal float Relief(int height) => Mathf.InverseLerp(s.baseHeight,
        Mathf.Max(s.baseHeight+1,Mathf.Min(top-8,s.baseHeight+s.amplitude+s.detail)), height);
    internal VillagePlan Village => village;

    internal int Height(int x, int z)
    {
        float h = s.baseHeight + Mathf.PerlinNoise(x*scale+offset,z*scale+offset)*s.amplitude
            + Mathf.PerlinNoise(x*scale*3+offset,z*scale*3+offset)*s.detail;
        return Mathf.Clamp((int)h,1,top-8);
    }

    internal void Fill(WorldColumn column)
    {
        Array.Clear(column.ids,0,column.ids.Length);
        Array.Clear(column.mass,0,column.mass.Length);
        Array.Clear(column.state,0,column.state.Length);
        if (village!=null) { village.Fill(column); return; }
        int x0 = column.x*16, z0 = column.z*16;
        int Index(int x,int y,int z) => (y<<8) | ((z-z0)<<4) | (x-x0);
        void Set(int i,byte id)
        {
            column.ids[i] = id;
            column.mass[i] = liquid[id] ? 1f : 0f;
        }
        for (int z=z0; z<z0+16; z++)
        for (int x=x0; x<x0+16; x++)
        {
            int h = Height(x,z);
            byte soil = h <= waterLevel+1 ? sand : dirt;
            for (int y=0; y<=h; y++) Set(Index(x,y,z), y>0 && y>=h-2 ? soil : rock);
            for (int y=h+1; y<=waterLevel; y++) Set(Index(x,y,z),water);
            if (soil == dirt && grass != 0 && s.grassDensity>0 &&
                .45f*Mathf.PerlinNoise(offset+x*.14f,z*.14f)+.55f*VoxelRenderer.Hash(x,seed,z)<s.grassDensity)
                Set(Index(x,h+1,z),grass);
        }
        var trees = new TreeGenerator(seed,wood,leaves,grass,column);
        trees.Terrain(s,top,waterLevel,Height);
    }
}
