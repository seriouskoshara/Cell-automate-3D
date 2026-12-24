using System;
using UnityEngine;

// Не читает сцену и реестр в рабочем потоке. Координаты корня определяют всю форму дерева.
// Каждая колонка рассматривает и те корни за границей, чьи ветки могут в неё попасть.
internal sealed class ColumnGenerator
{
    internal const int Version = 1;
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
        bool Inside(int x,int z) => (uint)(x-x0)<16 && (uint)(z-z0)<16;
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
        if (wood == 0 || s.treeCount <= 0) return;
        int r = Mathf.Clamp(s.crownRadius,0,5), length = Mathf.Clamp(s.branchLength,1,4);
        int reach = r+length;
        // Плотность деревьев задаётся на квадрат 256×256, независимо от размеров окна.
        var rnd = new SimRandom((uint)seed);
        for (int tz=Math.Max(0,z0-reach)>>8; tz<=Math.Min(8191,z0+15+reach)>>8; tz++)
        for (int tx=Math.Max(0,x0-reach)>>8; tx<=Math.Min(8191,x0+15+reach)>>8; tx++)
        {
            rnd.Seed(tx,tz);
            for (int tree=0; tree<s.treeCount; tree++)
            {
                int x = tx*256 + rnd.Ri(256), z = tz*256 + rnd.Ri(256);
                int roll = rnd.Ri(65536);
                if (x<x0-reach || x>=x0+16+reach || z<z0-reach || z>=z0+16+reach) continue;
                int h=Height(x,z), room=top-h-1, min=Math.Max(1,s.treeMinHeight);
                if (h<=waterLevel+1 || room<min) continue;
                int max=Math.Max(min,Math.Min(s.treeMaxHeight,room-r));
                int th=min+roll%(max-min+1);
                void Branch(int bx,int by,int bz)
                {
                    if (Inside(bx,bz)) Set(Index(bx,by,bz),wood);
                }
                for (int y=h+1; y<=h+th; y++) Branch(x,y,z);
                if (r==0) continue;
                void Crown(int bx,int by,int bz,int radius)
                {
                    if (leaves==0) return;
                    for (int dz=-radius; dz<=radius; dz++)
                    for (int dx=-radius; dx<=radius; dx++)
                    {
                        int xx=bx+dx, zz=bz+dz;
                        if (!Inside(xx,zz)) continue;
                        for (int dy=1-radius; dy<=radius; dy++)
                        {
                            int yy=by+dy;
                            if (yy>=top || yy<=h+1) continue;
                            int i=Index(xx,yy,zz);
                            if (column.ids[i]!=0 && column.ids[i]!=grass) continue;
                            float d=dx*dx+dz*dz+(dy-.25f)*(dy-.25f)*1.25f;
                            if (d<=radius*radius+.8f+VoxelRenderer.Hash(xx,yy+seed,zz)) Set(i,leaves);
                        }
                    }
                }
                int start=(int)(VoxelRenderer.Hash(x,seed,z)*4);
                for (int b=0; b<Mathf.Clamp(s.branchCount,0,4) && th>=3; b++)
                {
                    int dir=(start+b)%4, bx=x, bz=z, by=h+Math.Max(2,th-1-b%2);
                    for (int k=0; k<length; k++)
                    {
                        int xx=bx+Dirs.DX[dir], zz=bz+Dirs.DZ[dir];
                        if ((uint)xx>=8192 || (uint)zz>=8192 || by<=Math.Max(waterLevel,Height(xx,zz)+1)) break;
                        bx=xx; bz=zz;
                        Branch(bx,by,bz);
                        if (k==0 && length>1 && by+1<top && b%2==0) Branch(bx,++by,bz);
                    }
                    if (bx!=x || bz!=z) Crown(bx,by,bz,Math.Max(1,r-1));
                }
                Crown(x,h+th,z,r);
            }
        }
    }
}
