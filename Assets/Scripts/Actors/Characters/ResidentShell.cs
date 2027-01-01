using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using M=GrowthBody;

// Shared by the actor, its wound patches, the resident editor and F7.
// Sculpt starts with four vertices per face. Only the detailed path keeps
// that layout after upload. The game path shares corners in Weld.
internal sealed partial class ResidentSurface
{
    readonly List<int> faceLabels=new();
    static readonly List<Vector4> oldLattice=new();
    readonly Dictionary<Vector3Int,int> address=new();
    readonly List<Vector4> lattice=new(),tags=new();
    int[] links=System.Array.Empty<int>();
    Point[] points=System.Array.Empty<Point>();

    struct Point
    {
        internal V rest,position,normal,sum;
        internal float rate,mix;
        internal V radial;
        internal bool upper;
        internal byte edges,cut,damp;
        internal int count,first;
    }

    // Деформируется общая точка, поэтому между слоями не расходятся
    // вершины с разными нормалями и цветами. Амплитуда в долях ячейки.
    static void CutCorner(ref Point p)
    {
        var cell=Vector3Int.RoundToInt(p.rest*16);
        uint hash=unchecked((uint)(cell.x*73856093 ^ cell.y*19349663 ^ cell.z*83492791));
        hash=unchecked((hash^(hash>>16))*0x7feb352du);
        float noise=(hash>>24)/255f;
        float offset;
        if((p.cut&4)!=0)
        {
            // На краю ткани тянутся отдельные вертикальные нити.
            int warp=unchecked(cell.x*31+cell.z*17)&7;
            offset=(warp<2?.36f:.025f)+.23f*noise;
            p.position.y-=(warp<2?.24f:.06f)/16;
        }
        else if((p.cut&2)!=0)offset=.42f*noise-.19f; // скол
        else offset=.19f*noise-.21f;                // мягкая кромка
        p.position+=p.normal*(offset/16);
    }

    static bool RestoreLattice(Mesh mesh)
    {
        mesh.GetUVs(1,oldLattice);
        if(oldLattice.Count==0)return false;
        for(int i=0;i<oldLattice.Count;i++)
        {
            Vector4 v=oldLattice[i];
            V n=V.zero;
            n[Mathf.Abs((int)v.w)/256-1]=Mathf.Sign(v.w);
            oldVertices[i]=v;
            oldNormals[i]=n;
        }
        return true;
    }

    static (float relax,float facet) Material(int m,int part,bool animal,bool bird)
    {
        // Palette indices 1..16 have different meanings on animals.
        if(animal && m<=16)
        {
            if(m is 7 or 10 || bird && m==8 || part==3 && m==6)return (.36f,.25f);
            return bird?(.78f,.135f):(.93f,.07f);
        }
        if(M.IsBone(m) || m is 9 or 10 or 11 or M.Enamel or M.Horn or M.Chitin or M.Pupil or M.Iris)
            return (.14f,.76f);
        if(m is >=12 and <=18 or M.Fur or M.Down or M.GuardHair or M.Undercoat)return (.4f,.48f);
        if(m is >=39 and <=45)return (.41f,.34f);
        if(ResidentModel.Garment(m))return (.68f,.16f);
        if(part is 5 or 12 or 13)return (.54f,.22f);
        return (.96f,.065f);
    }

    // Only adjoining segments of a limb share weights. Two touching arms or
    // adjacent toes must never acquire each other's pose.
    internal static void Neighbours(BlockModel model,int id,out BlockModel.Part parent,out BlockModel.Part child)
    {
        var part=model.GetPart(id);
        // Each thigh is a separate rig root. Anchor its upper surface to
        // the pelvis while keeping the two legs free to move independently.
        // Animals share the trunk between legs, wings and tail. These
        // branches follow the trunk, never the other way round.
        bool root=model.rig?.Animal==true && part?.parentId==AnimalModel.Body && id<32;
        parent=root?model.GetPart(AnimalModel.Body):
            model.anatomyShell && model.rig?.Animal!=true && (id is 1 or 2)?model.GetPart(14):
            part?.flexibleJoint==true?model.GetPart(part.parentId):null;
        child=null;
        foreach(var p in model.parts)if(p.parentId==id && p.flexibleJoint){child=p;break;}
    }

    bool hasShell;
    BoneWeight[] weights;
    Matrix4x4[] bindposes;

    static BoneWeight JointWeights(in Point p)
    {
        int slot=p.upper?1:2;
        return p.mix>.5f
            ?new BoneWeight{boneIndex0=slot,weight0=p.mix,boneIndex1=0,weight1=1-p.mix}
            :new BoneWeight{boneIndex0=0,weight0=1-p.mix,boneIndex1=slot,weight1=p.mix};
    }

    void Sculpt(PartInput input)
    {
        int id=input.part;
        var parent=input.parent;var child=input.child;var self=input.self;
        int count=vertices.Count;
        if(links.Length<count)links=new int[Mathf.NextPowerOfTwo(count)];
        if(points.Length<count)points=new Point[Mathf.NextPowerOfTwo(count)];
        address.Clear();lattice.Clear();tags.Clear();
        var low=sourceBounds.min;
        var high=sourceBounds.max;
        bool stained=false;
        for(int i=0;i<count;i+=4)
        {
            V n=normals[i];
            int code=(n.x!=0?256:n.y!=0?512:768)+faceLabels[i/4];
            if(n.x+n.y+n.z<0)code=-code;
            int material=faceLabels[i/4];
            float rate=Material(material,id,input.animal,input.bird).relax;
            byte cut=0;
            // Значения выше CutLip могут остаться от пропитки прошлого патча.
            if(colors[i].a<=CutLip)
            {
                cut=ResidentModel.Garment(material)?(byte)4:M.IsBone(material)?(byte)2:(byte)1;
                if(cut==4)stained=true;
                rate*=cut==1?.76f:.38f;
            }
            for(int j=i;j<i+4;j++)
            {
                V v=vertices[j];
                lattice.Add(new Vector4(v.x,v.y,v.z,code));
                var key=Vector3Int.RoundToInt(v*16);
                if(coarse && (!refined || !fine[FineIndex(key.x,key.y,key.z)]))
                    key=new Vector3Int(key.x&~1,key.y&~1,key.z&~1);
                if(!address.TryGetValue(key,out int k))
                {
                    k=address.Count;address.Add(key,k);
                    points[k]=new Point{first=-1};
                }
                links[j]=k;
                ref var p=ref points[k];
                if(coarse)
                {
                    if(v.x==low.x)p.edges|=1;else if(v.x==high.x)p.edges|=2;
                    if(v.y==low.y)p.edges|=4;else if(v.y==high.y)p.edges|=8;
                    if(v.z==low.z)p.edges|=16;else if(v.z==high.z)p.edges|=32;
                }
                p.rest+=v;p.rate+=rate;p.count++;p.cut|=cut;
                if(cut==4)p.damp=3;
            }
        }

        int used=address.Count;
        for(int k=0;k<used;k++)
        {
            ref var p=ref points[k];
            p.rate/=p.count;
            p.rest/=p.count;
            // Do not shrink the wrist, collar or ankle away from its joint.
            if(p.edges!=0)
            {
                if((p.edges&1)!=0)p.rest.x=low.x;else if((p.edges&2)!=0)p.rest.x=high.x;
                if((p.edges&4)!=0)p.rest.y=low.y;else if((p.edges&8)!=0)p.rest.y=high.y;
                if((p.edges&16)!=0)p.rest.z=low.z;else if((p.edges&32)!=0)p.rest.z=high.z;
            }
            p.position=p.rest;
        }
        // Relax the lattice first, then filter the normal field separately.
        // Sharp materials damp motion at shared corners without opening seams.
        for(int pass=0;pass<9;pass++)
        {
            bool geometry=pass<6;
            bool spread=stained && pass<2;
            byte wet=(byte)(spread?2-pass:0);
            for(int j=0;j<count;j+=4)
            {
                ref var a=ref points[links[j]];
                ref var b=ref points[links[j+1]];
                ref var c=ref points[links[j+2]];
                ref var d=ref points[links[j+3]];
                // Один шаг за проход, только по связным граням одежды.
                // Новые значения строго меньше порога, порядок граней не влияет.
                if(spread && (a.damp>wet || b.damp>wet || c.damp>wet || d.damp>wet)
                    && ResidentModel.Garment(faceLabels[j/4]))
                {
                    if(a.damp<wet)a.damp=wet;
                    if(b.damp<wet)b.damp=wet;
                    if(c.damp<wet)c.damp=wet;
                    if(d.damp<wet)d.damp=wet;
                }
                V mean;
                if(pass==6)
                {
                    mean=V.Cross(c.position-a.position,d.position-b.position);
                    if(lattice[j].w<0)mean=-mean;
                }
                else mean=.25f*(geometry?a.position+b.position+c.position+d.position:
                                           a.normal+b.normal+c.normal+d.normal);
                a.sum+=mean;b.sum+=mean;c.sum+=mean;d.sum+=mean;
            }
            for(int k=0;k<used;k++)
            {
                ref var p=ref points[k];
                if(geometry)
                {
                    V next=V.LerpUnclamped(p.position,p.sum/p.count,p.rate);
                    p.position=p.rest+V.ClampMagnitude(next-p.rest,p.rate*.85f/16);
                }
                else p.normal=p.sum/p.count;
                p.sum=V.zero;
            }
        }

        bool flexible=parent!=null || child!=null;
        weights=flexible && !compact?new BoneWeight[count]:null;
        if(flexible)
        {
            bindposes=new[]{Matrix4x4.Translate(-self.pivot),Matrix4x4.Translate(-(parent??self).pivot),
                Matrix4x4.Translate(-(child??self).pivot)};
        }
        for(int k=0;k<used;k++)
        {
            ref var p=ref points[k];
            p.normal.Normalize();
            p.position+=p.normal*(p.rate*.15f/16);
            if(p.cut!=0)CutCorner(ref p);
            if(!flexible)continue;
            // All the faces meeting here use the same two bones and weights.
            float from=parent!=null?(p.rest-self.pivot).sqrMagnitude:float.MaxValue;
            float to=child!=null?(p.rest-child.pivot).sqrMagnitude:float.MaxValue;
            p.upper=from<to;
            float distance=16*Mathf.Sqrt(p.upper?from:to);
            float radius=p.upper?(child==null?10:15):parent==null?15:10;
            if(input.animal)radius=id<=4?8:input.bird?4.5f:6;
            p.mix=.5f*Mathf.SmoothStep(1,0,Mathf.InverseLerp(radius*.55f,radius,distance));
            if(input.animal && p.upper && parent.id==AnimalModel.Body && id<32)
                p.mix=Mathf.SmoothStep(1,0,Mathf.InverseLerp(radius*.32f,radius*1.6f,distance));
            if(!input.animal && p.upper && (id is 1 or 2) && parent.id==14)
                p.mix=Mathf.SmoothStep(1,0,Mathf.InverseLerp(2,19,(self.pivot.y-p.rest.y)*16));
            V radial=p.rest-(p.upper?self:child).pivot;
            if(p.mix>0 && radial.sqrMagnitude>.00001f)p.radial=radial.normalized;
        }
        for(int i=0;i<count;i+=4)
        {
            V flat=V.Cross(points[links[i+2]].position-points[links[i]].position,
                points[links[i+3]].position-points[links[i+1]].position).normalized;
            if(lattice[i].w<0)flat=-flat;
            int m=faceLabels[i/4];
            float facet=Material(m,id,input.animal,input.bird).facet;
            bool wick=colors[i].a>CutLip && ResidentModel.Garment(m);
            for(int j=i;j<i+4;j++)
            {
                ref var p=ref points[links[j]];
                if(wick && (p.damp!=0 || colors[j].a!=Intact))
                {
                    var tint=colors[j];
                    tint.a=(byte)(Intact-36*p.damp);
                    colors[j]=tint;
                }
                V n=V.LerpUnclamped(p.normal,flat,facet);
                vertices[j]=p.position;
                normals[j]=n.sqrMagnitude>.00001f?n.normalized:normals[j];
                int neighbour=0;
                float mix=0;
                if(flexible)
                {
                    mix=p.mix;
                    vertices[j]+=p.normal*(mix*.98f/16);
                    if(p.radial.sqrMagnitude>0)
                    {
                        V joint=V.Lerp(normals[j],p.radial,mix*1.72f);
                        if(joint.sqrMagnitude>0)normals[j]=joint.normalized;
                    }
                    if(!compact)
                    {
                        neighbour=(p.upper?parent:child).id;
                        weights[j]=JointWeights(p);
                    }
                }
                if(compact)continue;
                // Negative part IDs distinguish animal palettes in both
                // render paths. The actual neighbour index stays untouched.
                int tag=input.animal?-(id+(input.bird?512:0)):id;
                tags.Add(new Vector4(input.shirt?m+.25f:m,tag,neighbour,mix));
            }
        }
    }
}
