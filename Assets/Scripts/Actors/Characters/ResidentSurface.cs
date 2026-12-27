using System.Collections.Generic;
using UnityEngine;

// A regular sixteenth grid needs only local neighbour tests. The generic polygon
// clipper remains the fallback for wedges, other grids and arbitrary edits.
internal static class ResidentSurface
{
    static byte[] filled=System.Array.Empty<byte>();
    static readonly List<Vector3> vertices=new(), normals=new();
    static readonly List<Color32> colors=new();
    static readonly List<int> indices=new();
    static readonly Color32[] palette=new Color32[256];

    internal static bool TryBuild(BlockModel source,int part,out Mesh mesh,out int original,ActorMaterials substances=null)
    {
        mesh=null;
        original=0;
        var min=Vector3Int.one*100000;
        var max=-min;
        foreach(var b in source.blocks)
        {
            if(b.partId!=part)continue;
            if(b.IsWedge || b.divisions<=0 || 16%b.divisions!=0 || (uint)b.materialId>255)return false;
            var at=Vector3Int.RoundToInt(b.min*16);
            if((b.min*16-(Vector3)at).sqrMagnitude>1e-8f)return false;
            min=Vector3Int.Min(min,at);
            max=Vector3Int.Max(max,at+Vector3Int.one*(16/b.divisions));
            original+=12;
        }
        if(original==0)return true;
        min-=Vector3Int.one;
        var size=max-min+Vector3Int.one;
        if(size.x>256 || size.y>512 || size.z>256)return false;
        int slice=size.x*size.y, length=slice*size.z;
        if(filled.Length<length)filled=new byte[length];
        else System.Array.Clear(filled,0,length);
        for(int i=0;i<256;i++)palette[i]=Color.magenta;
        if(source.library)foreach(var m in source.library.materials)
            if(m!=null&&(uint)m.id<256)palette[m.id]=m.color;
        int Address(Vector3Int p)=>p.x+size.x*p.y+slice*p.z;
        foreach(var b in source.blocks)
        {
            if(b.partId!=part)continue;
            int first=Address(Vector3Int.RoundToInt(b.min*16)-min),d=16/b.divisions;
            for(int z=0;z<d;z++)
            for(int y=0;y<d;y++)
            for(int x=0;x<d;x++)filled[first+x+y*size.x+z*slice]=1;
        }
        vertices.Clear(); normals.Clear(); colors.Clear(); indices.Clear();
        foreach(var b in source.blocks)
        {
            if(b.partId!=part)continue;
            int first=Address(Vector3Int.RoundToInt(b.min*16)-min),d=16/b.divisions;
            Color32 tint=palette[b.materialId];
            if(substances!=null) tint=substances.Tint(b,tint);
            for(int axis=0;axis<3;axis++)
            {
                int step=axis==0?1:axis==1?size.x:slice;
                int u=axis==0?size.x:axis==1?slice:1;
                int v=axis==0?slice:axis==1?1:size.x;
                Face(first-step,u,v,b.min,axis,-1,d,tint);
                var far=b.min; far[axis]+=d/16f;
                Face(first+d*step,u,v,far,axis,1,d,tint);
            }
        }
        mesh=new Mesh {name=source.name+" #"+part};
        if(vertices.Count>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetColors(colors);
        mesh.SetTriangles(indices,0);
        return true;
    }

    static void Face(int origin,int u,int v,Vector3 start,int axis,int sign,int d,Color32 tint)
    {
        int count=0;
        for(int i=0;i<d;i++)for(int j=0;j<d;j++)count+=filled[origin+i*u+j*v];
        if(count==d*d)return;
        var du=Vector3.zero;du[(axis+1)%3]=d/16f;
        var dv=Vector3.zero;dv[(axis+2)%3]=d/16f;
        if(count>0)
        {
            int half=d/2;
            for(int i=0;i<4;i++)Face(origin+half*((i&1)*u+(i>>1)*v),u,v,
                start+((i&1)*du+(i>>1)*dv)*.5f,axis,sign,half,tint);
            return;
        }
        int k=vertices.Count;
        var normal=Vector3.zero;normal[axis]=sign;
        vertices.Add(start);vertices.Add(start+du);vertices.Add(start+du+dv);vertices.Add(start+dv);
        // Three neighbouring cells occlude each corner. Sample on the outside
        // of the face so that adjacent flat cubes do not produce seams.
        for(int i=0;i<4;i++)
        {
            bool right=i==1 || i==2, up=i>=2;
            int edge=origin+(right?(d-1)*u:0)+(up?(d-1)*v:0);
            int a=right?u:-u,b=up?v:-v;
            int sides=filled[edge+a]+filled[edge+b];
            int shade=sides==2?3:sides+filled[edge+a+b];
            int light=256-32*shade;
            normals.Add(normal);
            colors.Add(new Color32((byte)(tint.r*light>>8),(byte)(tint.g*light>>8),
                (byte)(tint.b*light>>8),tint.a));
        }
        indices.Add(k);indices.Add(k+2-sign);indices.Add(k+2);
        indices.Add(k);indices.Add(k+2);indices.Add(k+2+sign);
    }
}
