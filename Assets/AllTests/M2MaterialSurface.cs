#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Cell=UnityEngine.Vector3Int;
using V=UnityEngine.Vector3;
using M=GrowthBody;

// Display mesh for the four-legged M2 study. All sampling is in rest space.
// The block model, joint frames and hit volumes are never edited.
internal static class M2MaterialSurface
{
    internal const string ShaderPath="Assets/Editor/M2Material.shader";

    // Values also used by M2Material.shader.
    enum Surface { Skin, Muscle, Tendon, Bone, Hair, Plaid, Cloth, Leather, Detail }

    static Surface Kind(int id)
    {
        if(M.IsBone(id))return Surface.Bone;
        return id switch {
            >=1 and <=8 or M.Skin => Surface.Skin,
            M.Muscle or M.Clot or M.Blood or M.Raw or 55 or >=57 and <=63 => Surface.Muscle,
            M.Tendon => Surface.Tendon,
            >=12 and <=18 => Surface.Hair,
            19 or 21 or 22 or 24 => Surface.Plaid,
            20 or 23 or 25 or >=26 and <=38 or >=46 and <=49 => Surface.Cloth,
            >=39 and <=45 => Surface.Leather,
            _ => Surface.Detail
        };
    }

    // Neighbour influence and fraction of the flat face normal to retain.
    static (float relax,float facet) Response(Surface s,int part) => s switch {
        Surface.Skin when part is 5 or 12 or 13 || part>=32 && part%8>=2 => (.51f,.28f),
        Surface.Skin or Surface.Muscle or Surface.Tendon => (.93f,.065f),
        Surface.Plaid or Surface.Cloth => (.67f,.14f),
        Surface.Hair => (.43f,.48f),
        Surface.Leather => (.37f,.32f),
        _ => (.16f,.74f)
    };

    // The hard-edged comparison draws the same ResidentSurface mesh twice.
    // Only the new shader reads these extra UV channels. Every four vertices
    // form a quad on one block, even where an adjacent block splits a face.
    internal static void TagCubes(BlockModel model,Dictionary<int,Mesh> meshes)
    {
        var groups=ResidentSurface.Group(model);
        var materials=new Dictionary<Cell,int>();
        foreach(var pair in meshes)
        {
            materials.Clear();
            foreach(var b in groups[pair.Key])
            {
                var p=Cell.RoundToInt(b.min*16);
                int d=16/b.divisions;
                for(int z=0;z<d;z++)for(int y=0;y<d;y++)for(int x=0;x<d;x++)
                    materials.Add(p+new Cell(x,y,z),b.materialId);
            }
            var mesh=pair.Value;
            var v=mesh.vertices;
            var n=mesh.normals;
            var tags=new Vector2[v.Length];
            for(int i=0;i<v.Length;i+=4)
            {
                var cell=Cell.FloorToInt((v[i]+v[i+2])*8-.25f*n[i]);
                var tag=new Vector2((float)Kind(materials[cell]),pair.Key);
                for(int j=i;j<i+4;j++){tags[j]=tag;v[j]*=16;}
            }
            mesh.uv=tags;
            mesh.SetUVs(1,v);
        }
    }

    // Keep distinct limbs apart even when they touch in the rest pose.
    // Within a limb one skin spans the joints and all five toe bones.
    static int Shell(int part) => part switch {
        >=32 => part/8*8,
        3 or 10 or 12 => 3,
        4 or 11 or 13 => 4,
        5 => 5,
        _ => 14
    };

    internal static List<Mesh>[] Build(BlockModel model,Dictionary<int,Matrix4x4>[] poses)
    {
        var groups=new Dictionary<int,List<BlockModel.Block>>();
        foreach(var b in model.blocks)
        {
            int shell=Shell(b.partId);
            if(!groups.TryGetValue(shell,out var group))groups[shell]=group=new();
            group.Add(b);
        }
        var palette=new Color32[256];
        foreach(var m in model.library.materials)
            if(m!=null&&(uint)m.id<256)palette[m.id]=m.color;
        var result=new List<Mesh>[poses.Length];
        for(int i=0;i<result.Length;i++)result[i]=new List<Mesh>();
        foreach(var group in groups)BuildPart(group.Key,group.Value,palette,poses,result);
        foreach(var set in result)ShadeContacts(set);
        return result;
    }

    struct Corner
    {
        public V start,position,sum,normal;
        public Color skin;
        public float relax,weight,neighbours;
        public int count,skinCount;
    }

    readonly struct Face
    {
        public readonly int a,b,c,d,material,part;
        public Face(int a,int b,int c,int d,int m,int part)
        {this.a=a;this.b=b;this.c=c;this.d=d;material=m;this.part=part;}
    }

    static void BuildPart(int shell,List<BlockModel.Block> blocks,Color32[] palette,
        Dictionary<int,Matrix4x4>[] poses,List<Mesh>[] result)
    {
        var min=Cell.one*10000;
        var max=-min;
        foreach(var b in blocks)
        {
            var p=Cell.RoundToInt(b.min*16);
            min=Cell.Min(min,p);
            max=Cell.Max(max,p+Cell.one*(16/b.divisions));
        }
        min-=Cell.one;
        var size=max-min+Cell.one;
        int row=size.x,plane=row*size.y;
        int Index(Cell p)=>p.x+row*p.y+plane*p.z;
        var cells=new ushort[plane*size.z];
        foreach(var b in blocks)
        {
            int first=Index(Cell.RoundToInt(b.min*16)-min),d=16/b.divisions;
            for(int z=0;z<d;z++)for(int y=0;y<d;y++)for(int x=0;x<d;x++)
                cells[first+x+y*row+z*plane]=(ushort)(b.partId<<8|b.materialId);
        }

        // A single vertex per lattice corner, including boundaries between
        // substances. Duplicate only on output for sharp material transitions.
        var addresses=new int[cells.Length];
        var points=new List<V>();
        int CornerIndex(int i)
        {
            if(addresses[i]==0)
            {
                points.Add(min+new Cell(i%row,i/row%size.y,i/plane));
                addresses[i]=points.Count;
            }
            return addresses[i]-1;
        }
        var stride=new[]{1,row,plane};
        var faces=new List<Face>();
        for(int i=0;i<cells.Length;i++)
        {
            int m=cells[i];
            if(m==0)continue;
            for(int axis=0;axis<3;axis++)
            {
                int step=stride[axis],u=stride[(axis+1)%3],v=stride[(axis+2)%3];
                if(cells[i-step]==0)AddFace(i,v,u,m);
                if(cells[i+step]==0)AddFace(i+step,u,v,m);
            }
        }
        void AddFace(int k,int u,int v,int material)=>faces.Add(new Face(
            CornerIndex(k),CornerIndex(k+u),CornerIndex(k+u+v),CornerIndex(k+v),material&255,material>>8));

        var corners=new Corner[points.Count];
        for(int k=0;k<corners.Length;k++)corners[k].start=corners[k].position=points[k];
        foreach(var f in faces)
        {
            var kind=Kind(f.material);
            float weight=Response(kind,f.part).relax;
            void Accumulate(int k)
            {
                ref var c=ref corners[k];
                c.count++;
                c.relax+=weight;
                if(kind is Surface.Skin or Surface.Muscle or Surface.Tendon)
                {c.skin+=palette[f.material];c.skinCount++;}
            }
            Accumulate(f.a);Accumulate(f.b);Accumulate(f.c);Accumulate(f.d);
        }

        // Move towards the centroids of incident faces. Bound drift in units
        // of a cell so that toes, eyelids and creases keep their thickness.
        for(int pass=0;pass<8;pass++)
        {
            foreach(var f in faces)
            {
                V centre=.25f*(corners[f.a].position+corners[f.b].position+
                               corners[f.c].position+corners[f.d].position);
                corners[f.a].sum+=centre;corners[f.b].sum+=centre;
                corners[f.c].sum+=centre;corners[f.d].sum+=centre;
            }
            for(int k=0;k<corners.Length;k++)
            {
                ref var c=ref corners[k];
                float t=c.relax/c.count;
                V p=V.Lerp(c.position,c.sum/c.count,t);
                c.position=c.start+V.ClampMagnitude(p-c.start,.88f*t);
                c.sum=V.zero;
            }
        }
        var posed=Skin(corners,faces,poses);
        for(int i=0;i<poses.Length;i++)result[i].Add(EmitMesh(shell,corners,faces,posed[i],palette));
    }

    // Diffuse bone weights along the connected surface, never across air.
    // The weights sum to one since every face belongs to exactly one bone.
    static V[][] Skin(Corner[] corners,List<Face> faces,Dictionary<int,Matrix4x4>[] poses)
    {
        var posed=new V[poses.Length][];
        for(int i=0;i<poses.Length;i++)posed[i]=new V[corners.Length];
        var parts=new HashSet<int>();
        foreach(var f in faces)parts.Add(f.part);
        foreach(int part in parts)
        {
            foreach(var f in faces)
            {
                if(f.part!=part)continue;
                corners[f.a].weight++;corners[f.b].weight++;
                corners[f.c].weight++;corners[f.d].weight++;
            }
            for(int k=0;k<corners.Length;k++)corners[k].weight/=corners[k].count;
            for(int pass=0;pass<8 && parts.Count>1;pass++)
            {
                foreach(var f in faces)
                {
                    float w=.25f*(corners[f.a].weight+corners[f.b].weight+corners[f.c].weight+corners[f.d].weight);
                    corners[f.a].neighbours+=w;corners[f.b].neighbours+=w;
                    corners[f.c].neighbours+=w;corners[f.d].neighbours+=w;
                }
                for(int k=0;k<corners.Length;k++)
                {
                    ref var c=ref corners[k];
                    c.weight=c.neighbours/c.count;
                    c.neighbours=0;
                }
            }
            for(int i=0;i<poses.Length;i++)
            {
                var matrix=poses[i][part];
                for(int k=0;k<corners.Length;k++)
                {
                    ref var c=ref corners[k];
                    if(c.weight>0)posed[i][k]+=matrix.MultiplyPoint3x4(c.position/16)*c.weight;
                }
            }
            for(int k=0;k<corners.Length;k++)corners[k].weight=0;
        }
        return posed;
    }

    static Mesh EmitMesh(int shell,Corner[] corners,List<Face> faces,V[] posed,Color32[] palette)
    {
        V Normal(Face f)=>V.Cross(posed[f.c]-posed[f.a],posed[f.d]-posed[f.b]);
        for(int k=0;k<corners.Length;k++)corners[k].normal=V.zero;
        foreach(var f in faces)
        {
            V n=Normal(f);
            corners[f.a].normal+=n;corners[f.b].normal+=n;
            corners[f.c].normal+=n;corners[f.d].normal+=n;
        }
        // Filter shading independently of geometry. Sub-cell steps must not
        // appear as a regular dotted pattern on the lit side of a limb.
        for(int pass=0;pass<4;pass++)
        {
            foreach(var f in faces)
            {
                V n=.25f*(corners[f.a].normal+corners[f.b].normal+corners[f.c].normal+corners[f.d].normal);
                corners[f.a].sum+=n;corners[f.b].sum+=n;corners[f.c].sum+=n;corners[f.d].sum+=n;
            }
            for(int k=0;k<corners.Length;k++)
            {
                ref var c=ref corners[k];
                c.normal=c.sum/c.count;
                c.sum=V.zero;
            }
        }
        for(int k=0;k<corners.Length;k++)corners[k].normal.Normalize();

        int count=faces.Count*4;
        var positions=new V[count];
        var normals=new V[count];
        var colors=new Color32[count];
        var tags=new Vector2[count];
        var rest=new List<V>(count);
        var indices=new int[faces.Count*6];
        int vertex=0,tri=0;
        foreach(var f in faces)
        {
            Surface kind=Kind(f.material);
            V normal=Normal(f).normalized;
            float facet=Response(kind,f.part).facet;
            void Emit(int index)
            {
                ref var c=ref corners[index];
                Color color=palette[f.material];
                if(kind is Surface.Skin or Surface.Muscle or Surface.Tendon)
                    color=Color.Lerp(color,c.skin/c.skinCount,.96f);
                colors[vertex]=color;
                positions[vertex]=posed[index];
                rest.Add(c.position);
                normals[vertex]=V.Lerp(c.normal,normal,facet).normalized;
                tags[vertex]=new Vector2((float)kind,f.part);
                vertex++;
            }
            indices[tri++]=vertex;indices[tri++]=vertex+1;indices[tri++]=vertex+2;
            indices[tri++]=vertex;indices[tri++]=vertex+2;indices[tri++]=vertex+3;
            Emit(f.a);Emit(f.b);Emit(f.c);Emit(f.d);
        }
        var mesh=new Mesh{name="М2 · Поверхность "+shell,hideFlags=HideFlags.HideAndDontSave};
        if(count>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices=positions;mesh.normals=normals;mesh.colors32=colors;mesh.uv=tags;mesh.triangles=indices;
        mesh.SetUVs(1,rest);
        return mesh;
    }

    // Sample the area of nearby surfaces in the outward hemisphere after
    // posing. A second limb can shadow the shirt or a bent knee. Sampling
    // a coarser field keeps individual voxel corners out of the shading.
    static void ShadeContacts(List<Mesh> set)
    {
        var bounds=set[0].bounds;
        foreach(var mesh in set)bounds.Encapsulate(mesh.bounds);
        const float scale=4; // four fine cells per sample
        var origin=bounds.min*scale-V.one*3;
        var size=Cell.CeilToInt(bounds.size*scale)+Cell.one*7;
        int row=size.x,plane=row*size.y;
        var area=new float[plane*size.z];
        // Trilinear deposit and lookup use exactly the same kernel.
        float Sample(V p,float deposit=0)
        {
            var cell=Cell.FloorToInt(p);
            p-=(V)cell;
            int i=cell.x+row*cell.y+plane*cell.z;
            float sum=0;
            for(int z=0;z<2;z++)for(int y=0;y<2;y++)for(int x=0;x<2;x++)
            {
                int k=i+x+y*row+z*plane;
                float w=(x==0?1-p.x:p.x)*(y==0?1-p.y:p.y)*(z==0?1-p.z:p.z);
                if(deposit>0)area[k]+=deposit*w;
                else sum+=area[k]*w;
            }
            return sum;
        }
        foreach(var mesh in set)
        {
            var v=mesh.vertices;
            for(int i=0;i<v.Length;i+=4)
            {
                float a=.5f*scale*scale*V.Cross(v[i+2]-v[i],v[i+3]-v[i+1]).magnitude;
                Sample((v[i]+v[i+1]+v[i+2]+v[i+3])*(.25f*scale)-origin,a);
            }
        }
        foreach(var mesh in set)
        {
            var v=mesh.vertices;
            var n=mesh.normals;
            var colors=mesh.colors32;
            for(int i=0;i<v.Length;i++)
            {
                V p=v[i]*scale-origin;
                float mask=.70f*Sample(p+n[i]*1.3f)+.30f*Sample(p+n[i]*2.1f);
                colors[i].a=(byte)Mathf.Lerp(255,111,(mask-.12f)/1.5f);
            }
            mesh.colors32=colors;
        }
    }
}
#endif
