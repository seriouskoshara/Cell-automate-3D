using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Block=BlockModel.Block;

// Only changed cells survive unloading. Coordinate space is the rest pose of a joint.
// The first seven organs receive separate joints when GrowthBody is introduced.
internal sealed class BodyScars
{
    internal Dictionary<(int part,Vector3Int at),TissueBody.Coat> coatings;
    internal bool Coated=>coatings?.Count>0;
    // One bit per removed cell. A complete page costs 64 bytes.
    readonly Dictionary<(int part,Vector3Int page),ulong[]> masks=new();
    internal bool Missing(int part,Vector3Int cell)
    {
        var page=new Vector3Int(cell.x&~7,cell.y&~7,cell.z&~7);
        return masks.TryGetValue((part,page),out var bits) &&
            (bits[cell.y&7]&(1UL<<((cell.x&7)+8*(cell.z&7))))!=0;
    }
    int lastPart;
    Vector3Int lastOrigin;
    ulong[] lastPage;
    internal int Count {get;private set;}
    internal IEnumerable<(int part,Vector3Int at)> Cells
    {
        get
        {
            foreach(var pair in masks)
                for(int word=0;word<8;word++)
                {
                    ulong bits=pair.Value[word];
                    for(int i=0;bits!=0;i++,bits>>=1)
                        if((bits&1)!=0)yield return (pair.Key.part,pair.Key.page+TissueBody.Grid.Position(word*64+i));
                }
        }
    }
    internal void Remember(int part,Vector3Int p,int material=0)
    {
        if(part is 5 or 14 && material is >=57 and <=63)part=material-40;
        var origin=new Vector3Int(p.x&~7,p.y&~7,p.z&~7);
        if(lastPage==null || lastPart!=part || lastOrigin!=origin)
        {
            lastPart=part;lastOrigin=origin;
            if(!masks.TryGetValue((part,origin),out lastPage))masks.Add((part,origin),lastPage=new ulong[8]);
        }
        var page=lastPage;
        int w=p.y&7;
        ulong bit=1UL<<((p.x&7)+8*(p.z&7));
        if((page[w]&bit)==0){page[w]|=bit;Count++;}
    }
    internal BodyScars Copy()
    {
        var other=new BodyScars{Count=Count};
        if(Coated)other.coatings=new(coatings);
        foreach(var entry in masks)other.masks.Add(entry.Key,(ulong[])entry.Value.Clone());
        return other;
    }
    // Called on the detached copy once per successful pulse. Ignore surface
    // coatings and holes on branches that are no longer attached.
    internal int LargestWound(GrowthBody body)
    {
        if(Count==0)return 0;
        var counts=new Dictionary<int,int>();
        int best=0,largest=0;
        foreach(var page in masks)
        {
            int part=page.Key.part;
            if(part<=0 || !body.nodes.TryGetValue(part,out var node) || !node.present || node.volume<=0)continue;
            counts.TryGetValue(part,out int size);
            foreach(ulong word in page.Value)
                for(ulong bits=word;bits!=0;bits&=bits-1)size++;
            counts[part]=size;
            if(size>largest || size==largest && part<best){best=part;largest=size;}
        }
        return best;
    }
    internal void Repair(int part)
    {
        if(Coated)
            foreach(var key in new List<(int part,Vector3Int at)>(coatings.Keys))
                if(key.part==part)coatings.Remove(key);
        lastPage=null;
        var keys=new List<(int part,Vector3Int page)>();
        foreach(var key in masks.Keys)if(key.part==part)keys.Add(key);
        foreach(var key in keys)
        {
            foreach(var word in masks[key])for(ulong bits=word;bits!=0;bits&=bits-1)Count--;
            masks.Remove(key);
        }
    }
    internal BodyScars Extend(HashSet<int> moved,HashSet<int> section,int plane,int dy)
    {
        var result=new BodyScars();
        if(Coated)
        {
            result.coatings=new();
            foreach(var pair in coatings)
            {
                var (part,p)=pair.Key;
                if(moved.Contains(part) || section.Contains(part) && (dy>0?p.y>=plane:p.y<plane))p.y+=dy;
                result.coatings[(part,TissueBody.Tile(p))]=pair.Value;
            }
        }
        foreach(var cell in Cells)
        {
            var p=cell.at;
            if(moved.Contains(cell.part) || section.Contains(cell.part) && (dy>0?p.y>=plane:p.y<plane))p.y+=dy;
            result.Remember(cell.part,p);
        }
        return result;
    }
}

// One grid per rotating part. Immutable pages can be shared by all instances of a
// species. A change copies only a single 8³ page. The source BlockModel is read-only.
internal sealed partial class TissueBody
{
    internal sealed class Grid
    {
        internal readonly int id,parent;
        internal BodyScars marks;
        internal SurfaceCell[][] layers;
        internal readonly Vector3 pivot;
        internal readonly Bounds bounds;
        internal readonly Vector3Int low,high,span;
        internal readonly byte[][] pages;
        // Маска шаблона общая для всех экземпляров. После разрушения
        // страницы могут опустеть, но новых органов в них не возникает.
        internal readonly bool[] organPages;
        // Borrowed from ResidentSurface.Group during template preparation only.
        internal List<Block> original;
        internal readonly HashSet<int> dirty=new();
        internal readonly bool[] owned;
        internal readonly List<(Vector3Int at,byte material)> changed=new();
        internal int tissueCuts,boneCuts;
        internal readonly int[] counts=new int[256];
        internal bool load=true,attached=true,hasBone,localSites;
        internal int count,roles;
        internal long removedMass;
        internal bool Available=>attached && count>0;

        internal Grid(BlockModel.Part part,List<Block> blocks,bool human)
        {
            id=part.id;
            // Thighs rotate about the scene root, but attach to the pelvis.
            parent=human && id is 1 or 2 && part.parentId==0?14:part.parentId;
            pivot=part.pivot*16;
            var box=blocks[0].Box;
            foreach(var b in blocks)box.Encapsulate(b.Box);
            bounds=box;
            low=Align(Vector3Int.RoundToInt(box.min*16));
            high=Align(Vector3Int.RoundToInt(box.max*16)+Vector3Int.one*7);
            span=(high-low)/8;
            pages=new byte[span.x*span.y*span.z][];
            owned=new bool[pages.Length];
            original=blocks;
            foreach(var b in blocks)
            {
                var min=Vector3Int.RoundToInt(b.min*16);
                int d=16/b.divisions;
                bool organ=human && ResidentModel.Organ(b.materialId);
                if(organ)organPages??=new bool[pages.Length];
                if(d<=8 && (min.x&7)+d<=8 && (min.y&7)+d<=8 && (min.z&7)+d<=8)
                {
                    int slot=Index(min);
                    if(organ)organPages[slot]=true;
                    var page=pages[slot]??=new byte[512];
                    int first=Offset(min);
                    for(int y=0;y<d;y++)for(int z=0;z<d;z++)
                    {
                        int start=first+64*y+8*z;
                        for(int x=start;x<start+d;x++)
                        {
                            if(page[x]!=0)counts[page[x]]--;else count++;
                            page[x]=(byte)b.materialId;
                        }
                    }
                    counts[b.materialId]+=d*d*d;
                    continue;
                }
                for(int y=0;y<d;y++)for(int z=0;z<d;z++)for(int x=0;x<d;x++)
                {
                    var p=min+new Vector3Int(x,y,z);
                    int slot=Index(p);
                    if(organ)organPages[slot]=true;
                    var page=pages[slot]??=new byte[512];
                    int j=Offset(p);
                    if(page[j]!=0)counts[page[j]]--;
                    else count++;
                    page[j]=(byte)b.materialId;
                    counts[b.materialId]++;
                }
            }
            hasBone=counts[56]+counts[64]+counts[65]+counts[82]>0;
            for(int i=0;i<pages.Length;i++)if(pages[i]!=null)pages[i]=Share(pages[i]);
        }

        internal Grid(Grid basis)
        {
            id=basis.id;parent=basis.parent;pivot=basis.pivot;bounds=basis.bounds;
            low=basis.low;high=basis.high;span=basis.span;count=basis.count;hasBone=basis.hasBone;
            localSites=basis.localSites;organPages=basis.organPages;
            pages=(byte[][])basis.pages.Clone();
            owned=new bool[pages.Length];
            basis.counts.CopyTo(counts,0);
        }

        static Vector3Int Align(Vector3Int p)=>new(p.x&~7,p.y&~7,p.z&~7);
        internal int Index(Vector3Int p)
        {
            p-=low;
            int x=p.x>>3,y=p.y>>3,z=p.z>>3;
            if((uint)x>=span.x || (uint)y>=span.y || (uint)z>=span.z)return -1;
            return x+span.x*(z+span.z*y);
        }
        internal Vector3Int Origin(int key)=>low+new Vector3Int(key%span.x,key/(span.x*span.z),key/span.x%span.z)*8;
        internal static Vector3Int Position(int i)=>new(i&7,i>>6,(i>>3)&7);
        static int Offset(Vector3Int p)=>(p.x&7)+8*(p.z&7)+64*(p.y&7);
        internal byte Get(Vector3Int p)
        {
            int k=Index(p);
            return k<0 || pages[k]==null?(byte)0:pages[k][Offset(p)];
        }
        internal byte Erase(Vector3Int p)
        {
            int key=Index(p);
            if(key<0 || pages[key]==null)return 0;
            int i=Offset(p);
            byte old=pages[key][i];
            if(old==0)return 0;
            if(!owned[key]){pages[key]=(byte[])pages[key].Clone();owned[key]=true;}
            pages[key][i]=0;count--;counts[old]--;
            // Include the one-cell halo read by face culling and corner shading.
            int px=p.x-low.x,py=p.y-low.y,pz=p.z-low.z;
            int x0=Mathf.Max(0,(px-1)>>3),x1=Mathf.Min(span.x-1,(px+1)>>3);
            int y0=Mathf.Max(0,(py-1)>>3),y1=Mathf.Min(span.y-1,(py+1)>>3);
            int z0=Mathf.Max(0,(pz-1)>>3),z1=Mathf.Min(span.z-1,(pz+1)>>3);
            for(int y=y0;y<=y1;y++)for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
            {
                int k=x+span.x*(z+span.z*y);
                if(pages[k]!=null)
                {
                    dirty.Add(k);
                    if(layers!=null)layers[k]=null;
                }
            }
            return old;
        }

        // Distances are local model units. All axes tied at an edge advance together.
        static void Axis(float origin,float dir,int cell,out int step,out float next,out float delta)
        {
            step=dir>0?1:-1;
            next=dir==0?float.PositiveInfinity:(cell+(step>0?1:0)-origin)/dir;
            delta=dir==0?float.PositiveInfinity:Mathf.Abs(1/dir);
        }

        internal bool Raycast(Ray ray,float limit,out float distance,out Vector3Int at)
        {
            distance=0;at=default;
            if(!Available || ray.direction==Vector3.zero)return false;
            if(!bounds.Contains(ray.origin) && !bounds.IntersectRay(ray,out distance))return false;
            if(distance>limit)return false;
            var start=ray.origin*16;var dir=ray.direction*16;
            at=Vector3Int.FloorToInt(start+dir*(distance+.000001f));
            Axis(start.x,dir.x,at.x,out int sx,out float nx,out float dx);
            Axis(start.y,dir.y,at.y,out int sy,out float ny,out float dy);
            Axis(start.z,dir.z,at.z,out int sz,out float nz,out float dz);
            while(distance<=limit)
            {
                int index=Index(at);
                if(index<0)break;
                var page=pages[index];
                if(page!=null && page[Offset(at)]!=0)return true;
                distance=Mathf.Min(nx,Mathf.Min(ny,nz));
                if(nx<=distance){at.x+=sx;nx+=dx;}
                if(ny<=distance){at.y+=sy;ny+=dy;}
                if(nz<=distance){at.z+=sz;nz+=dz;}
            }
            return false;
        }
    }

    // Bounded interning also shares identical interior pages between residents
    // with different clothes. Collisions evict a slot, never substitute tissue.
    static readonly byte[][] common=new byte[4096][];
    static byte[] Share(byte[] data)
    {
        int hash=17;
        unchecked{foreach(byte m in data)hash=hash*31+m;}
        int slot=(hash^(hash>>16))&(common.Length-1);
        var other=System.Threading.Volatile.Read(ref common[slot]);
        if(other!=null && data.AsSpan().SequenceEqual(other))return other;
        System.Threading.Volatile.Write(ref common[slot],data);
        return data;
    }
    static readonly ConditionalWeakTable<BlockModel,TissueBody> templates=new();
    internal static void Invalidate(BlockModel model)=>templates.Remove(model);

    // Храним только неизменяемую основу. Экземпляр с ранами, событием
    // onResolved и ссылкой на старого актёра не покидает активное окно.
    internal static TissueBody TemplateFor(BlockModel model) =>
        model && templates.TryGetValue(model,out var basis) ? basis : null;

    long templateBytes;
    internal long TemplateBytes()
    {
        if(templateBytes!=0)return templateBytes;
        long bytes=4096;
        foreach(var grid in parts.Values)
        {
            // Оценка сверху: одинаковые страницы могут быть общими у нескольких тел.
            bytes+=2048L+grid.pages.Length*(System.IntPtr.Size+1L);
            foreach(var page in grid.pages)if(page!=null)bytes+=page.Length+32;
        }
        return templateBytes=bytes;
    }
    internal readonly Dictionary<int,Grid> parts=new();
    internal readonly BodyScars scars;
    internal readonly bool human;
    internal readonly BlockModelActor actor;
    readonly GrowthBody growth;
    readonly BodyMaterials materials;
    internal float Mass(Grid grid)
    {
        long sum=0;
        for(int i=1;i<grid.counts.Length;i++)
            if(grid.counts[i]>0)sum+=(long)grid.counts[i]*materials.Get(i,human).mass;
        return sum/(4096f*1000);
    }
    internal float Remaining(GrowthBody body,GrowthBody.Node node)
    {
        if(growth!=body || Assembling || !parts.TryGetValue(node.id,out var grid))return 1;
        if(!grid.attached || node.mass==0)return 0;
        return Mathf.Clamp01(1-grid.removedMass/(float)node.mass);
    }
    // Удалённые ячейки хранятся отдельно от геометрии роста. Не вычитаем
    // рану второй раз, если её ветвь уже целиком отделилась от тела.
    internal float MassRatio(GrowthBody body)
    {
        if(growth!=body || Assembling)return body.MassRatio;
        long total=0;
        foreach(var n in body.nodes.Values)if(n.present)
        {
            if(!parts.TryGetValue(n.id,out var grid))total+=n.mass;
            else if(grid.attached)total+=Math.Max(0,n.mass-grid.removedMass);
        }
        return total/(float)Math.Max(1,body.baseMass);
    }
    internal readonly int root;
    internal int LastPart {get;private set;}
    internal bool Alive {get;private set;}=true;
    internal int Hands {get;private set;}
    internal int Feet {get;private set;}
    internal int Pulls {get;private set;}
    internal int Hand {get;private set;}
    internal bool CanAttack {get;private set;}
    internal int Revision {get;private set;}
    internal bool CanWalk=>Feet>=(human?2:1);
    internal float Pace=>CanWalk?(Feet>=2?1:.53f):Pulls>0?.18f:0;

    internal static TissueBody Create(BlockModel model,bool human,BodyScars scars,BlockModelActor actor=null,
        GrowthBody growth=null,bool assembling=false)
    {
        if(!model || !model.residentGrid)return null;
        if(!templates.TryGetValue(model,out var basis))
        {
            if(model.GetPart(human?14:AnimalModel.Body)==null)return null;
            if(!GridCompatible(model.blocks))return null;
            var groups=ResidentSurface.Group(model);
            if(groups==null)return null;
            basis=new TissueBody(model.parts,groups,human,growth);
            if(basis.parts.Count==0)return null;
            templates.Add(model,basis);
        }
        return new TissueBody(basis,scars,actor,growth,assembling,
            growth?.materials??model.library?.bodyPalette??BodyMaterials.Default);
    }

    static bool GridCompatible(List<Block> blocks)
    {
        foreach(var b in blocks)
            if(b.IsWedge || b.divisions<=0 || 16%b.divisions!=0 || b.materialId<=0 || b.materialId>255 ||
                (b.min*16-(Vector3)Vector3Int.RoundToInt(b.min*16)).sqrMagnitude>1e-8f)return false;
        return true;
    }

    internal static TissueBody PrepareTemplate(List<BlockModel.Part> skeleton,List<Block>[] groups,bool human,GrowthBody growth)
    {
        foreach(var blocks in groups)
            if(blocks!=null && !GridCompatible(blocks))return null;
        return new TissueBody(skeleton,groups,human,growth);
    }

    internal static void RegisterTemplate(BlockModel model,TissueBody basis)
    {
        if(basis!=null && basis.parts.Count!=0 && !templates.TryGetValue(model,out _))templates.Add(model,basis);
    }

    TissueBody(List<BlockModel.Part> skeleton,List<Block>[] groups,bool human,GrowthBody growth)
    {
        this.human=human;this.growth=growth;
        root=human?14:AnimalModel.Body;
        foreach(var p in skeleton)
            if((uint)p.id<groups.Length && groups[p.id].Count!=0)parts.Add(p.id,new Grid(p,groups[p.id],human));
        InitRoles();
        foreach(var part in parts.Values)part.original=null;
        this.growth=null;
    }

    TissueBody(TissueBody basis,BodyScars scars,BlockModelActor actor,GrowthBody growth,bool assembling,BodyMaterials materials)
    {
        this.materials=materials;
        Assembling=assembling;
        this.actor=actor;human=basis.human;this.scars=scars;this.growth=growth;
        root=basis.root;
        foreach(var g in basis.parts.Values)parts.Add(g.id,new Grid(g){marks=scars});
        foreach(var c in basis.cores)cores.Add(new Core{grid=parts[c.grid.id],bit=c.bit,material=c.material,
            center=c.center,cells=c.cells,byVolume=c.byVolume,threshold=c.threshold});
        static void Copy(Dictionary<int,Anchor> source,Dictionary<int,Anchor> to)
        {
            foreach(var pair in source)to.Add(pair.Key,pair.Value.Copy());
        }
        Copy(basis.start,start);Copy(basis.end,end);
        Copy(basis.startsBone,startsBone);Copy(basis.endsBone,endsBone);
        foreach(var entry in scars.Cells)
        {
            int part=entry.part;
            if(human && part is >=17 and <=23 && !parts.ContainsKey(part))part=part==17?5:14;
            if(parts.TryGetValue(part,out var grid))Remove(grid,entry.at,false);
        }
        Resolve();
        RestoreCoatings();
    }

    // Pose-local bounds are independent of root travel and yaw. A projectile
    // step bins the whole population, but only close candidates need a limb
    // transform. Renderer bounds are neither needed nor reliable when hidden.
    struct HitVolume
    {
        internal MeshFilter surface;
        internal Transform joint;
        internal Grid grid;
        internal Bounds box;
    }
    HitVolume[] volumes;
    int frame=-1;
    bool posed;
    Bounds localBox,outside;
    Matrix4x4 toRoot;
    internal void RootMoved()=>frame=-1;
    internal void PoseChanged(){posed=false;RootMoved();}
    internal void ClearVolumes(){volumes=null;PoseChanged();}

    internal static Bounds Enclose(in Matrix4x4 m,Bounds box)
    {
        var e=box.extents;
        var half=new Vector3(
            Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z,
            Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z,
            Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z);
        return new Bounds(m.MultiplyPoint3x4(box.center),half*2);
    }

    void BindVolumes()
    {
        // Preserve the original surface order for overlapping joints.
        volumes=new HitVolume[actor.Surfaces.Count];
        int i=0;
        foreach(var pair in actor.Surfaces)
        {
            if(!pair.Value || !parts.TryGetValue(pair.Key,out var g))continue;
            volumes[i++]=new HitVolume{grid=g,surface=pair.Value,joint=pair.Value.transform};
        }
        if(i!=volumes.Length)System.Array.Resize(ref volumes,i);
    }

    internal Bounds Outside
    {
        get
        {
            if(Time.frameCount==frame)return outside;
            frame=Time.frameCount;
            var rootTransform=actor.transform;
            toRoot=rootTransform.worldToLocalMatrix;
            if(!posed || actor.tissue!=this)
            {
                if(volumes==null)BindVolumes();
                localBox=new Bounds(Vector3.zero,Vector3.zero);
                for(int i=0;i<volumes.Length;i++)
                {
                    ref var v=ref volumes[i];
                    if(!v.grid.Available || !v.joint)continue;
                    var m=toRoot*v.joint.localToWorldMatrix;
                    v.box=Enclose(m,v.grid.bounds);
                    // A tiny margin for root-space roundoff. Final cells are
                    // always tested in the original joint coordinate system.
                    v.box.Expand(.01f);
                    localBox.Encapsulate(v.box);
                }
                posed=true;
            }
            outside=Enclose(rootTransform.localToWorldMatrix,localBox);
            outside.Expand(.03f);
            return outside;
        }
    }

    internal int Part(Vector3 point)
    {
        if(!actor || !Outside.Contains(point))return 0;
        var local=toRoot.MultiplyPoint3x4(point);
        foreach(ref readonly var v in volumes.AsSpan())
        {
            if(!v.grid.Available || !v.box.Contains(local) || !v.surface || !v.surface.gameObject.activeSelf)continue;
            if(v.grid.Get(Vector3Int.FloorToInt(v.joint.InverseTransformPoint(point)*16))!=0)return v.grid.id;
        }
        return 0;
    }

    internal bool Raycast(Ray ray,ref float best,out MeshFilter struck)
    {
        struck=null;
        if(!actor)return false;
        var outside=Outside;
        if(!outside.Contains(ray.origin) && (!outside.IntersectRay(ray,out float entry)||entry>best))return false;
        var local=new Ray(toRoot.MultiplyPoint3x4(ray.origin),toRoot.MultiplyVector(ray.direction));
        foreach(ref readonly var v in volumes.AsSpan())
        {
            var g=v.grid;
            if(!g.Available || !v.box.Contains(local.origin) && !v.box.IntersectRay(local))continue;
            var f=v.surface;
            if(!f || !f.gameObject.activeSelf)continue;
            var inv=v.joint.worldToLocalMatrix;
            var dir=inv.MultiplyVector(ray.direction);
            float scale=dir.magnitude;
            if(scale>0 && g.Raycast(new Ray(inv.MultiplyPoint3x4(ray.origin),dir),best*scale,out float d,out _) && d/scale<=best)
            {best=d/scale;struck=f;}
        }
        return struck;
    }
}
