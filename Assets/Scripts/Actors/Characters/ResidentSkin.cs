using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

// The actor still owns all tissue cells. Only the visible surface goes through
// this path. Wound patches retain the source faces on the CPU, independently
// of vertex sharing and the triangulation used for drawing.
internal sealed partial class ResidentSurface
{
    readonly struct SkinFace
    {
        internal readonly short x,y,z,code;
        internal readonly Color32 tint;
        internal SkinFace(Vector3 corner,int axis,int sign,int material,Color32 tint)
        {
            x=(short)Mathf.RoundToInt(corner.x*16);
            y=(short)Mathf.RoundToInt(corner.y*16);
            z=(short)Mathf.RoundToInt(corner.z*16);
            code=(short)(sign*(256*(axis+1)+material));
            this.tint=tint;
        }
        internal int Axis=>Mathf.Abs(code)/256-1;
        internal Vector3Int Cell
        {
            get
            {
                var cell=new Vector3Int(x,y,z);
                if(code>0)cell[Axis]--;
                return cell;
            }
        }
        // Only quads spanning a boundary on BOTH tangents survive when
        // neighbouring lattice points collapse. This also works below zero.
        internal bool Spans(int axis)=>axis switch
        {
            0=>(y&z&1)!=0,
            1=>(x&z&1)!=0,
            _=>(x&y&1)!=0
        };
    }

#if UNITY_EDITOR
    // Reproducible A/B tests in the same shader cache. No changes to the scene.
    internal static readonly bool GameEnabled=System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-fullSkin")<0;
#else
    internal const bool GameEnabled=true;
#endif

    static readonly ConditionalWeakTable<Mesh,SkinFace[]> sources=new();
    readonly List<SkinFace> faces=new();
    readonly List<Vector2> gameTags=new();
    readonly Queue<int> openings=new();
    Vector3Int airOrigin;
    int airWidth,airSlice;

    // У кромки сохраняем исходный шаг. Решение принимается для всей
    // группы углов 2³, включая углы неповреждённых соседних граней.
    // Вне кромки остаётся прежняя сетка, без щели на переходе.
    bool refined;
    bool[] fine=System.Array.Empty<bool>();
    Vector3Int fineOrigin;
    int fineWidth, fineSlice;

    int FineIndex(int x,int y,int z)=>
        (x>>1)-fineOrigin.x+((y>>1)-fineOrigin.y)*fineWidth+((z>>1)-fineOrigin.z)*fineSlice;

    bool TouchesLip(SkinFace face,int axis,bool mark)
    {
        int i=FineIndex(face.x,face.y,face.z);
        int dx=axis==0?0:face.x&1;
        int dy=axis==1?0:(face.y&1)*fineWidth;
        int dz=axis==2?0:(face.z&1)*fineSlice;
        int a=axis==0?dy:dx,b=axis==2?dy:dz;
        if(mark)fine[i]=fine[i+a]=fine[i+b]=fine[i+a+b]=true;
        return fine[i] || fine[i+a] || fine[i+b] || fine[i+a+b];
    }

    // A cut can expose previously sealed material. Keep all faces in the CPU
    // snapshot and find the exterior again after each patch. Each part is
    // independent, so moving a limb cannot reveal a hole left by its neighbour.
    bool MarkExterior(Vector3Int span)
    {
        if(faces.Count<1200)return false;
        int w=span.x+2,h=span.y+2,depth=span.z+2;
        int slice=w*h,length=slice*depth;
        // Very sparse growths are cheaper to submit than to flood.
        if(length>faces.Count*32 || length>1000000)return false;
        if(filled.Length<length)filled=new byte[length];
        else System.Array.Clear(filled,0,length);
        var origin=airOrigin=Vector3Int.RoundToInt(sourceBounds.min*16)-Vector3Int.one;
        airWidth=w;airSlice=slice;
        // Boundary cells alone form a closed barrier. This works even for
        // patched meshes, when the original occupancy array is no longer live.
        foreach(var f in faces)
        {
            var c=f.Cell-origin;
            filled[c.x+c.y*w+c.z*slice]=1;
            if(f.tint.a!=CutLip)continue;
            if(!refined)
            {
                refined=true;
                var lo=origin+Vector3Int.one;
                var hi=lo+span;
                fineOrigin=new Vector3Int(lo.x>>1,lo.y>>1,lo.z>>1);
                fineWidth=(hi.x>>1)-fineOrigin.x+1;
                fineSlice=fineWidth*((hi.y>>1)-fineOrigin.y+1);
                int n=fineSlice*((hi.z>>1)-fineOrigin.z+1);
                if(fine.Length<n)fine=new bool[n];
                else System.Array.Clear(fine,0,n);
            }
            TouchesLip(f,f.Axis,true);
        }
        // Scan whole rows of exterior air. Queue one seed per open run.
        openings.Enqueue(0);
        while(openings.Count>0)
        {
            int seed=openings.Dequeue();
            if(filled[seed]!=0)continue;
            int x=seed%w,y=seed/w%h;
            int lo=seed,hi=seed;
            while(lo>seed-x && filled[lo-1]==0)lo--;
            while(hi<seed-x+w-1 && filled[hi+1]==0)hi++;
            for(int i=lo;i<=hi;i++)filled[i]=2;
            if(y>0)Scan(lo-w,hi-w);
            if(y<h-1)Scan(lo+w,hi+w);
            if(seed>=slice)Scan(lo-slice,hi-slice);
            if(seed<length-slice)Scan(lo+slice,hi+slice);
        }
        return true;
    }

    void Scan(int lo,int hi)
    {
        while(lo<=hi)
        {
            if(filled[lo++]!=0)continue;
            openings.Enqueue(lo-1);
            while(lo<=hi && filled[lo]==0)lo++;
        }
    }

    bool Outside(SkinFace face,int axis)
    {
        int i=face.x-airOrigin.x+(face.y-airOrigin.y)*airWidth+(face.z-airOrigin.z)*airSlice;
        if(face.code<0)i-=axis==0?1:axis==1?airWidth:airSlice;
        return filled[i]==2;
    }
    bool compact,coarse;
    Bounds sourceBounds;
    int[] nextCorner=System.Array.Empty<int>();
    int[] seam=System.Array.Empty<int>();

    internal static long SourceBytes(Mesh mesh)=>sources.TryGetValue(mesh,out var raw)?12L*raw.Length:0;

    void PrepareSkin(PartInput input)
    {
        var span=Vector3Int.RoundToInt(sourceBounds.size*16);
        // Keep eyes, faces, fingers and narrow growths at the source resolution.
        // On broad surfaces, combine at most two steps per axis. The new
        // position is the centroid of the original corners, not a voxel centre.
        refined=false;
        bool exterior=MarkExterior(span);
        int id=input.part;
        bool detailed=input.animal?id==AnimalModel.Head:id is 5 or 12 or 13;
        coarse=!detailed && faces.Count>=1200 && span.x>=8 && span.y>=8 && span.z>=8;
        if(coarse)
        {
            int kept=0;
            foreach(var f in faces)
                if(f.Spans(f.Axis) && (!exterior || Outside(f,f.Axis)) && ++kept>=48)break;
            if(kept<48)coarse=false;
        }
        foreach(var face in faces)
        {
            int axis=face.Axis;
            if(coarse && !face.Spans(axis) && (!refined || !TouchesLip(face,axis,false)))continue;
            if(exterior && !Outside(face,axis))continue;
            int sign=face.code>0?1:-1;
            var start=new Vector3(face.x,face.y,face.z)/16;
            Vector3 du=default,dv=default,n=default;
            du[(axis+1)%3]=1f/16;dv[(axis+2)%3]=1f/16;n[axis]=sign;
            int k=vertices.Count;
            faceLabels.Add(Mathf.Abs(face.code)%256);
            vertices.Add(start);vertices.Add(start+du);vertices.Add(start+du+dv);vertices.Add(start+dv);
            for(int j=0;j<4;j++){normals.Add(n);colors.Add(face.tint);}
            indices.Add(k);indices.Add(k+2-sign);indices.Add(k+2);
            indices.Add(k);indices.Add(k+2);indices.Add(k+2+sign);
        }
    }

    // One point can carry different materials or burn colours. Keep those
    // seams and the sharp facets of horns, hair, teeth and eyes. Smooth regions
    // share one vertex, normal, rest position and pair of bone weights.
    static bool SameTint(Color32 a,Color32 b)=>a.r==b.r && a.g==b.g && a.b==b.b && a.a==b.a;

    void Weld(PartInput input)
    {
        int count=vertices.Count;
        if(nextCorner.Length<count)
        {
            nextCorner=new int[Mathf.NextPowerOfTwo(count)];
            seam=new int[nextCorner.Length];
        }
        int used=0;
        int tag=input.animal?-(input.part+(input.bird?512:0)):input.part;
        gameTags.Clear();
        for(int i=0;i<count;i+=4)
        {
            int label=faceLabels[i/4];
            bool sharp=Material(label,input.part,input.animal,input.bird).facet>=.3f;
            int key=sharp?(int)lattice[i].w:label;
            for(int j=i;j<i+4;j++)
            {
                ref var point=ref points[links[j]];
                int k=point.first;
                while(k>=0 && (seam[k]!=key || !SameTint(colors[k],colors[j])))k=nextCorner[k];
                if(k<0)
                {
                    k=used++;
                    nextCorner[k]=point.first;point.first=k;
                    seam[k]=key;
                    vertices[k]=vertices[j];normals[k]=normals[j];
                    colors[k]=colors[j];gameTags.Add(new Vector2(input.shirt?label+.25f:label,tag));
                    // The shader uses w as a shell flag. Wound ownership comes
                    // from the exact CPU face record, never interpolated UVs.
                    var v=point.rest;
                    lattice[k]=new Vector4(v.x,v.y,v.z,256);
                }
                else normals[k]+=normals[j];
                links[j]=k;
            }
        }
        if(coarse && refined)
        {
            // На переходе только два из четырёх углов могут схлопнуться.
            int write=0;
            for(int i=0;i<indices.Count;i+=3)
            {
                int a=links[indices[i]],b=links[indices[i+1]],c=links[indices[i+2]];
                if(a==b || b==c || c==a)continue;
                indices[write++]=a;indices[write++]=b;indices[write++]=c;
            }
            indices.RemoveRange(write,indices.Count-write);
        }
        else for(int i=0;i<indices.Count;i++)indices[i]=links[indices[i]];
        for(int i=0;i<used;i++)
        {
            var n=normals[i];
            normals[i]=n.sqrMagnitude>.00001f?n.normalized:Vector3.up;
        }
        vertices.RemoveRange(used,count-used);normals.RemoveRange(used,count-used);
        colors.RemoveRange(used,count-used);
        lattice.RemoveRange(used,count-used);
        // Allocate only the final skinning array. All material seams at one
        // point share a single pair of influences.
        if(input.parent!=null || input.child!=null)
        {
            weights=new BoneWeight[used];
            for(int i=0;i<address.Count;i++)
            {
                ref var p=ref points[i];
                var w=JointWeights(p);
                for(int k=p.first;k>=0;k=nextCorner[k])weights[k]=w;
            }
        }
    }
}
