using System.Collections.Generic;
using UnityEngine;

// A regular sixteenth grid needs only local neighbour tests. The generic polygon
// clipper remains the fallback for wedges, other grids and arbitrary edits.
internal sealed partial class ResidentSurface
{
    static readonly ResidentSurface main=new();
    byte[] filled=System.Array.Empty<byte>();
    readonly List<Vector3> vertices=new(), normals=new();
    readonly List<Color32> colors=new();
    readonly List<int> indices=new();
    readonly Color32[] palette=new Color32[256];
    // У непрозрачной оболочки альфа хранит рельеф среза. Этот же байт
    // переживает Keep и передачу массива SkinFace фоновому сборщику.
    const byte CutFace=0, CutLip=128, Intact=255;

    // Snapshot everything that needs a Unity object before a worker runs.
    internal readonly struct PartInput
    {
        internal readonly int part;
        internal readonly bool shell,shirt,animal,bird,game;
        internal readonly BlockModel.Part self,parent,child;

        internal PartInput(BlockModel source,int id,bool game=false)
        {
            part=id;shell=source.anatomyShell;shirt=source.checkShirt;this.game=game && shell && GameEnabled;
            animal=source.rig?.Animal==true;
            bird=animal && AnimalModel.Bird(source.rig.animal);
            self=parent=child=null;
            if(!shell)return;
            Neighbours(source,id,out var before,out var after);
            self=source.GetPart(id);parent=before;child=after;
        }
    }

    internal void SetPalette(BlockModel source)
    {
        for(int i=0;i<256;i++)palette[i]=Color.magenta;
        if(source.library)foreach(var m in source.library.materials)
            if(m!=null&&(uint)m.id<256)palette[m.id]=m.color;
    }

    // При создании всего скелета распределяем блоки за один обход. Как
    // буфер вершин, эти списки нужны только до сборки следующей модели.
    static List<BlockModel.Block>[] groups=new List<BlockModel.Block>[17];
    internal static List<BlockModel.Block>[] Group(BlockModel source)
    {
        foreach(var part in source.parts)
            if(part.id>=groups.Length && part.id<512)System.Array.Resize(ref groups,part.id+1);
        for(int i=0;i<groups.Length;i++) (groups[i]??=new List<BlockModel.Block>()).Clear();
        foreach(var b in source.blocks)
        {
            if((uint)b.partId>=groups.Length) return null;
            groups[b.partId].Add(b);
        }
        return groups;
    }

    internal static bool TryBuild(BlockModel source,int part,out Mesh mesh,out int original,ActorMaterials substances=null,
        List<BlockModel.Block> group=null,bool game=false,BodyScars marks=null)
    {
        main.SetPalette(source);
        var input=new PartInput(source,part,game);
        bool built=main.Prepare(input,group??source.blocks,out original,substances,marks);
        mesh=built && original!=0?main.Upload(source.name,part):null;
        return built;
    }

    internal bool Prepare(PartInput input,List<BlockModel.Block> blocks,out int original,ActorMaterials substances=null,
        BodyScars marks=null)
    {
        ClearOutput();
        compact=input.game;
        original=0;
        int part=input.part;
        var min=Vector3Int.one*100000;
        var max=-min;
        foreach(var b in blocks)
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
        if(compact)sourceBounds.SetMinMax((Vector3)min/16,(Vector3)max/16);
        min-=Vector3Int.one;
        var size=max-min+Vector3Int.one;
        if(size.x>256 || size.y>512 || size.z>256)return false;
        int slice=size.x*size.y, length=slice*size.z;
        if(filled.Length<length)filled=new byte[length];
        else System.Array.Clear(filled,0,length);
        int Address(Vector3Int p)=>p.x+size.x*p.y+slice*p.z;
        foreach(var b in blocks)
        {
            if(b.partId!=part)continue;
            int first=Address(Vector3Int.RoundToInt(b.min*16)-min),d=16/b.divisions;
            for(int z=0;z<d;z++)
            for(int y=0;y<d;y++)
            for(int x=0;x<d;x++)filled[first+x+y*size.x+z*slice]=1;
        }
        Draw(blocks,part,substances,min,size,slice,input.shell,input.shirt,marks);
        Finish(input);
        return true;
    }

    void Draw(List<BlockModel.Block> blocks,int part,ActorMaterials substances,Vector3Int min,Vector3Int size,int slice,bool shell,bool shirt,
        BodyScars marks=null)
    {
        int Address(Vector3Int p)=>p.x+size.x*p.y+slice*p.z;
        var cut=marks?.Count>0?marks:null;
        foreach(var b in blocks)
        {
            if(b.partId!=part)continue;
            int first=Address(Vector3Int.RoundToInt(b.min*16)-min),d=16/b.divisions;
            Color32 tint=palette[b.materialId];
            // A continuous woven pattern replaces the per-cell check colours.
            if(shell && shirt && b.materialId is 19 or 21 or 22 or 24)tint=palette[22];
            if(substances!=null) tint=substances.Tint(b,tint);
            if(marks?.Coated==true && marks.coatings.TryGetValue((part,TissueBody.Tile(Vector3Int.RoundToInt(b.min*16))),out var coat))
                tint=coat.Tint(tint);
            if(shell)tint.a=Intact;
            for(int axis=0;axis<3;axis++)
            {
                int step=axis==0?1:axis==1?size.x:slice;
                int u=axis==0?size.x:axis==1?slice:1;
                int v=axis==0?slice:axis==1?1:size.x;
                int label=shell?b.materialId:-1;
                Face(first-step,u,v,b.min,axis,-1,d,tint,label,cut,part);
                var far=b.min; far[axis]+=d/16f;
                Face(first+d*step,u,v,far,axis,1,d,tint,label,cut,part);
            }
        }
    }

    void Finish(PartInput input)
    {
        if(compact && faces.Count>0)PrepareSkin(input);
        hasShell=input.shell && vertices.Count>0;
        if(!hasShell)return;
        Sculpt(input);
        if(compact)Weld(input);
    }

    Mesh Surface(BlockModel source,int part)
    {
        Finish(new PartInput(source,part));
        return Upload(source.name,part);
    }

    internal Mesh Upload(string name,int part,bool temporary=false)
    {
        var mesh=new Mesh {name=name+" #"+part};
        if(vertices.Count>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetColors(colors);
        if(hasShell)
        {
            if(compact)mesh.SetUVs(0,gameTags);
            else mesh.SetUVs(0,tags);
            mesh.SetUVs(1,lattice);
            if(weights!=null){mesh.bindposes=bindposes;mesh.boneWeights=weights;}
        }
        mesh.SetTriangles(indices,0);
        // Temporary pieces are immediately combined on the CPU. They need
        // readable vertices, but never participate in another wound patch.
        if(compact && hasShell && !temporary)
        {
            sources.Add(mesh,faces.ToArray());
            var bounds=mesh.bounds;
            bounds.Encapsulate(sourceBounds);
            mesh.bounds=bounds;
            // Patches use the compact face snapshot. The uploaded vertex and
            // index streams are immutable and no longer needed for CPU reads.
            if(Application.isPlaying)mesh.UploadMeshData(true);
        }
        return mesh;
    }

    void Face(int origin,int u,int v,Vector3 start,int axis,int sign,int d,Color32 tint,int label,BodyScars cut,int part)
    {
        int count=0;
        for(int i=0;i<d;i++)for(int j=0;j<d;j++)count+=filled[origin+i*u+j*v];
        if(count==d*d)return;
        var du=Vector3.zero;du[(axis+1)%3]=d/16f;
        var dv=Vector3.zero;dv[(axis+2)%3]=d/16f;
        if(count>0 || d>1 && label>=0)
        {
            int half=d/2;
            for(int i=0;i<4;i++)Face(origin+half*((i&1)*u+(i>>1)*v),u,v,
                start+((i&1)*du+(i>>1)*dv)*.5f,axis,sign,half,tint,label,cut,part);
            return;
        }
        // Только открытая грань и кромка в один воксель. Не затемняем
        // исходные швы одежды и зазоры между подвижными частями.
        if(cut!=null && d==1)
        {
            var outside=Vector3Int.RoundToInt(start*16);
            if(sign<0)outside[axis]--;
            var cell=outside;
            cell[axis]-=sign;
            var a=Vector3Int.zero;a[(axis+1)%3]=1;
            var b=Vector3Int.zero;b[(axis+2)%3]=1;
            bool open=cut.Missing(part,outside);
            if(open || cut.Missing(part,cell-a) || cut.Missing(part,cell+a) ||
                    cut.Missing(part,cell-b) || cut.Missing(part,cell+b))
            {
                if(label<0)tint=Color.Lerp(tint,Color.black,open?.39f:.2f);
                else
                {
                    // Сохраняем цвет покрытия. Выступившие щепки кости
                    // светлее, глубина мягких тканей темнее краёв кожи.
                    if(TissueBody.Bone(label) || label is GrowthBody.Enamel or GrowthBody.Horn)
                        tint=Color.Lerp(tint,new Color(.96f,.86f,.68f),open?.34f:.12f);
                    else
                        tint=Color.Lerp(tint,Color.black,open?.43f:.21f);
                    tint.a=open?CutFace:CutLip;
                }
            }
        }
        if(compact)
        {
            faces.Add(new SkinFace(start,axis,sign,label,tint));
            return;
        }
        int k=vertices.Count;
        if(label>=0)faceLabels.Add(label);
        var normal=Vector3.zero;normal[axis]=sign;
        vertices.Add(start);vertices.Add(start+du);vertices.Add(start+du+dv);vertices.Add(start+dv);
        // Three neighbouring cells occlude each corner. Sample on the outside
        // of the face so that adjacent flat cubes do not produce seams.
        for(int i=0;i<4;i++)
        {
            bool right=i==1 || i==2, up=i>=2;
            normals.Add(normal);
            if(label>=0){colors.Add(tint);continue;}
            int edge=origin+(right?(d-1)*u:0)+(up?(d-1)*v:0);
            int a=right?u:-u,b=up?v:-v;
            int sides=filled[edge+a]+filled[edge+b];
            int shade=sides==2?3:sides+filled[edge+a+b];
            int light=256-32*shade;
            colors.Add(new Color32((byte)(tint.r*light>>8),(byte)(tint.g*light>>8),
                (byte)(tint.b*light>>8),tint.a));
        }
        indices.Add(k);indices.Add(k+2-sign);indices.Add(k+2);
        indices.Add(k);indices.Add(k+2);indices.Add(k+2+sign);
    }
}
