using System;
using System.Collections.Generic;
using UnityEngine;

// Пока выполняется Build, буферами владеет рабочий поток. После Upload
// данные уже на GPU и те же списки можно передать следующей задаче.
internal sealed class DistantSkin
{
    static int[] indices=Array.Empty<int>();

    internal Mesh Upload()
    {
        int count=points.Count;
        if(indices.Length<count)
        {
            indices=new int[Mathf.NextPowerOfTwo(count)];
            for(int i=0;i<indices.Length;i++)indices[i]=i;
        }
        var mesh=new Mesh {name="Village skin",hideFlags=HideFlags.HideAndDontSave};
        if(count>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(points);
        mesh.SetNormals(axes);
        mesh.SetColors(tints);
        mesh.SetUVs(0,joints);
        mesh.SetIndices(indices,0,count,MeshTopology.Quads,0);
        mesh.UploadMeshData(true);
        return mesh;
    }

    readonly ushort[] cells=new ushort[ResidentModel.Layer*ResidentModel.MaxHeight];
    readonly ushort[] features=new ushort[96*96*208];
    ushort[] coarse=Array.Empty<ushort>();
    readonly List<Vector3> points=new(),axes=new();
    readonly List<Vector2> joints=new();
    readonly List<Color32> tints=new();

    internal DistantSkin Build(Species kind,ResidentLook look,ResidentMorph morph,int missing,ResidentKit kit)
    {
        if(kind!=Species.Human)
        {
            var colors=AnimalModel.Surface(kind,cells);
            return Shell(AnimalModel.Width,AnimalModel.Depth,AnimalModel.Height,2,colors,missing,false);
        }
        var fit=new ResidentModel.Fit(look,morph);
        kit.Head(look,features);
        new ResidentAnatomy(look,morph,fit,kit,cells).Build(features);
        return Shell(ResidentModel.Width,ResidentModel.Depth,fit.top,5,kit.SurfaceColors(look),missing,true);
    }

    DistantSkin Shell(int width,int depth,int height,int step,Color32[] palette,int missing,bool human)
    {
        int nx=(width+step-1)/step,nz=(depth+step-1)/step,ny=(height+step-1)/step;
        // Пустой бортик позволяет проверять шесть соседей без перехода
        // через границу ряда. Сетка симметрична относительно оси тела.
        int row=nx+2,layer=row*(nz+2),size=layer*(ny+2);
        if(coarse.Length<size)coarse=new ushort[size];
        else Array.Clear(coarse,0,size);
        int Index(int x,int y,int z)=>(y+1)*layer+(z+1)*row+x+1;
        int xPad=(nx*step-width)/2,zPad=(nz*step-depth)/2;
        int minimum=Math.Max(1,step*step*step/5);
        var min=new Vector3(nx,ny,nz);
        var max=Vector3.zero;
        for(int y=0;y<ny;y++)
        for(int z=0;z<nz;z++)
        for(int x=0;x<nx;x++)
        {
            int x0=x*step-xPad,z0=z*step-zPad,y0=y*step;
            int x1=Math.Min(x0+step,width),z1=Math.Min(z0+step,depth),y1=Math.Min(y0+step,height);
            int filled=0,best=-1;
            ushort label=0;
            for(int v=y0;v<y1;v++)
            for(int w=Math.Max(0,z0);w<z1;w++)
            {
                int start=(v*depth+w)*width;
                for(int u=Math.Max(0,x0);u<x1;u++)
                {
                    ushort sample=cells[start+u];
                    if(sample==0)continue;
                    filled++;
                    // Снаружи берём одежду поверх кожи. Ткани органов
                    // заполняют объём, но никогда не красят поверхность.
                    int id=sample&255;
                    int rank=id>=55 ? 0 : human && id<=8 ? 1 : 2;
                    if(rank<=best)continue;
                    best=rank;label=sample;
                }
            }
            if(filled<minimum)continue;
            // Габариты измеряем до отсечения конечностей, иначе после
            // потери крыла оставшаяся часть растянется до полного размаха.
            if((missing&(1<<(label>>8)))==0)coarse[Index(x,y,z)]=label;
            var p=new Vector3(x,y,z);
            min=Vector3.Min(min,p);
            max=Vector3.Max(max,p+Vector3.one);
        }
        // Утрата руки или головы не меняет рост и положение остальных
        // частей жителя. Животных масштабируем по габаритам каждого вида.
        var extent=max-min;
        var origin=human ? new Vector3(nx*.5f,0,nz*.5f) :
            new Vector3(min.x+extent.x*.5f,min.y,min.z+extent.z*.5f);
        float stature=(missing&(1<<(int)ResidentLimbs.Joint.Head))!=0 ? ny : max.y;
        var scale=human ? Vector3.one/stature : new Vector3(1/extent.x,1/extent.y,1/extent.z);
        var dx=Vector3.right*scale.x;
        var dy=Vector3.up*scale.y;
        var dz=Vector3.forward*scale.z;
        points.Clear();axes.Clear();joints.Clear();tints.Clear();
        for(int y=(int)min.y;y<max.y;y++)
        for(int z=(int)min.z;z<max.z;z++)
        for(int x=(int)min.x;x<max.x;x++)
        {
            int i=Index(x,y,z);
            int code=coarse[i];
            if(code==0)continue;
            int id=code&255,part=code>>8;
            var color=palette[id>=55 ? 1 : id];
            var corner=Vector3.Scale(new Vector3(x,y,z)-origin,scale);
            if(coarse[i-1]==0)Face(corner,dz,dy,Vector3.left,color,part);
            if(coarse[i+1]==0)Face(corner+dx,dy,dz,Vector3.right,color,part);
            if(coarse[i-row]==0)Face(corner,dy,dx,Vector3.back,color,part);
            if(coarse[i+row]==0)Face(corner+dz,dx,dy,Vector3.forward,color,part);
            if(coarse[i-layer]==0)Face(corner,dx,dz,Vector3.down,color,part);
            if(coarse[i+layer]==0)Face(corner+dy,dz,dx,Vector3.up,color,part);
        }
        return this;
    }

    void Face(Vector3 p,Vector3 a,Vector3 b,Vector3 normal,Color32 color,int part)
    {
        points.Add(p);points.Add(p+a);points.Add(p+a+b);points.Add(p+b);
        for(int i=0;i<4;i++)
        {
            axes.Add(normal);
            joints.Add(new Vector2(part,0));
            tints.Add(color);
        }
    }
}
