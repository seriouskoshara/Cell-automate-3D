using System;
using System.Collections.Generic;
using UnityEngine;
using Cell=UnityEngine.Vector3Int;
using K=GrowthKind;
using M=GrowthBody;
using Node=GrowthBody.Node;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    // Build the sockets, exposed jaw and throat as one profile. Overlapping
    // tubes otherwise seal the mouth and displace the eyes on small hosts.
    void HumanFace(Node head,V joint,int start)
    {
        if(stopped || tips.Count>=MaxBranches){stopped=true;return;}
        int r=Mathf.Max(5,Mathf.RoundToInt(13*size));
        var root=Cell.FloorToInt(joint);
        var layers=new List<(Cell,int)>[r*3+1];
        for(int y=0;y<layers.Length;y++)
        {
            var layer=layers[y]=new();
            for(int z=-r;z<=r*1.5f;z++)
            for(int x=-r;x<=r;x++)
            {
                int tissue=Sample(Math.Abs(x)/(float)r,y/(float)r,z/(float)r,x,y);
                if(tissue!=0)layer.Add((root+new Cell(x,y,z),tissue));
            }
        }
        body.roots.Add(joint/16);
        tips.Add(new Tip{part=head.id,from=root-V.one*r,to=root+new V(r,3*r,2*r),
            profile=layers,core=M.Bone,steps=layers.Length-1,start=start,ordinal=tips.Count+1});

        int Sample(float x,float y,float z,int column,int row)
        {
            static float Sq(float v)=>v*v;
            float skull=Sq(x)+Sq((y-1.91f)*.96f)+Sq(z-.08f);
            float jaw=Sq(x/.76f)+Sq((y-1)*.93f)+Sq((z-.4f)/.72f);
            float throat=Sq(x/.46f)+Sq((y-.71f)/.56f);
            if(z>.52f && z<1.12f && throat<1)
            {
                if(throat>.65f)return M.Gum;
                if(Mathf.Abs(y-.71f)>.24f && (column&1)==0 && z<1.09f)return M.Enamel;
                return z<.72f?M.Clot:0;
            }
            if(z>.55f && x<.2f && y>1.17f && y<1.84f && z<1.41f-(y-1.17f)*.58f)
                return x>.08f && y<1.38f?M.Clot:M.Skin;
            float eye=Sq((x-.48f)/.31f)+Sq((y-1.68f-.1f*x)/.24f);
            if(z>.63f && eye<1.45f)
            {
                if(z>1.02f)return 0;
                if(eye>.83f)return M.Clot;
                return Math.Abs(column)==Mathf.RoundToInt(.48f*r)?M.Pupil:88;
            }
            if(skull<1)return skull<.53f?57:skull<.78f?M.Bone:M.Skin;
            if(jaw<1)return jaw<.53f?M.Bone:column<0 && (row+column)%4==0?M.Tendon:M.Raw;
            if(y<1.21f && x*x+z*z<.23f)return x*x+z*z<.07f?M.Bone:M.Muscle;
            return 0;
        }
    }

    bool Face(Node head,V joint,int start,float fraction=1)
    {
        if(!body.nodes.TryGetValue(body.human?5:AnimalModel.Head,out var source) || !source.Works)return false;
        return Profile(head,source,joint,start,fraction*(body.human?size:size/.48f));
    }

    // Sample the actual voxels, including facial features, markings and toes.
    // A hat or a previously attached mutation is not part of this profile.
    bool Profile(Node part,Node source,V joint,int start,float scale)
    {
        if(stopped || tips.Count>=MaxBranches)return false;
        var b=source.bounds;
        bool reverse=part.kind is K.Fork or K.Head && outward.z<-.5f;
        var stretch=(reverse?new V(-1,1,-1):V.one)*16*scale;
        Cell Offset(V p)=>Cell.RoundToInt(joint+V.Scale(p-source.pivot,stretch));
        var lo=Offset(b.min);
        var hi=Offset(b.max);
        var min=Cell.Min(lo,hi);
        var max=Cell.Max(lo,hi);
        int height=max.y-min.y;
        if(height<1 || height>TissueField.MaxTicks)return false;
        var layers=new List<(Cell,int)>[height];
        foreach(var block in body.blocks)
        {
            bool organ=source.id==(body.human?5:AnimalModel.Head) && block.partId==17 ||
                source.id==(body.human?14:AnimalModel.Body) && block.partId is >=18 and <=23;
            if(block.partId!=source.id && !organ)continue;
            int mat=block.materialId;
            if(ResidentModel.Garment(mat) || mat>=M.Muscle && mat!=M.Skin && !ResidentModel.Soft(mat))continue;
            if(body.human && source.id==5 && mat==55 && block.Box.center.y>b.center.y+b.extents.y*.48f)mat=12;
            if(body.human && source.id==14 && mat==55)
            {
                var p=(block.Box.center-b.center)*16;
                float x=Math.Abs(p.x);
                int band=Mathf.FloorToInt(p.y+.53f*x+1.6f*Mathf.Sin(p.z*.22f))&7;
                mat=x<1.6f?M.Tendon:band switch{0=>M.Clot,1=>M.Blood,2 or 3=>M.Raw,_=>M.Muscle};
            }
            var startCell=Offset(block.min);
            var endCell=Offset(block.min+V.one*block.Size);
            var a=Cell.Min(startCell,endCell);
            var end=Cell.Max(startCell,endCell);
            for(int y=Math.Max(min.y,a.y);y<Math.Min(max.y,end.y);y++)
            {
                var layer=layers[part.foot?max.y-1-y:y-min.y]??=new();
                for(int z=a.z;z<end.z;z++)
                for(int x=a.x;x<end.x;x++)layer.Add((new Cell(x,y,z),mat));
            }
        }
        body.roots.Add(joint/16);
        tips.Add(new Tip{part=part.id,from=min,to=max,profile=layers,core=M.Bone,
            steps=height-1,start=start,ordinal=tips.Count+1});
        return true;
    }

    // Narrow joints, broad vertebral bodies, paired transverse processes
    // and a backwards pointing ridge. All of these belong to the skeleton.
    void Vertebrae(V basePoint,V direction)
    {
        bool split=id=="SplitSpine",snake=id=="Snake";
        V dorsal=V.ProjectOnPlane(Math.Abs(direction.y)<.9f?V.up:V.back,direction).normalized;
        float length=ev.length>0?Mathf.Clamp(ev.length,4,80):snake?60:split?46:42;
        int count=Mathf.Clamp(Mathf.RoundToInt(length/7),1,10);
        float pitch=length*size/count;
        for(int branch=0;branch<(split?2:1);branch++)
        {
            int parent=target.id,t=0;
            V a=basePoint;
            Node spine=null;
            for(int i=0;i<count && !stopped;i++)
            {
                float f=(i+.5f)/count;
                float arc=snake?Mathf.Sin(f*6.28f)*.92f:split?(branch==0?1:-1)*(.38f+f*.52f):f*.85f-.12f;
                V axis=(direction+dorsal*arc).normalized;
                V side=V.Cross(axis,dorsal).normalized;
                V ridge=V.Cross(side,axis);
                V b=a+axis*pitch;
                if(i==0 || snake)
                {
                    spine=New(parent,a,recipe.title,recipe.kind);
                    spine.axis=axis;parent=spine.id;
                    if(snake){spine.low=-V.one*16;spine.high=V.one*16;}
                }
                float r=(1-.43f*f)*size;
                int next=Tube(parent,a,b,2.4f*r,2.15f*r,M.Marrow,M.Bone,t);
                V p=V.Lerp(a,b,.36f);
                Tube(parent,a+axis*.35f*r,p+axis*1.35f*r,3.8f*r,3*r,M.Bone,M.Bone,t,bulge:.75f*r);
                for(int s=-1;s<=1;s+=2)
                    Tube(parent,p,p+(side*s*7+ridge*2-axis*1.4f)*r,2.1f*r,.85f*r,M.Bone,M.Bone,t+1);
                Tube(parent,p,p+(ridge*7-axis*3.5f)*r,2.1f*r,.7f*r,M.Bone,M.Bone,t+2);
                a=b;t=next;
            }
        }
    }

    void Ribs(Node n,V d)
    {
        var b=target.bounds;
        V up=V.ProjectOnPlane(Math.Abs(d.y)<.9f?V.up:V.forward,d).normalized;
        V across=V.Cross(d,up);
        float width=Mathf.Clamp(Math.Abs(V.Dot(across,b.extents))*16,8,27);
        float height=Mathf.Clamp(b.size.y*5,10,31);
        if(id=="Chest")
        {
            // A second cage closes around its own central column.
            float w=width*.66f*size,h=height*.55f*size;
            V spine=origin+d*4*size,front=spine+d*w*1.35f;
            Tube(n.id,origin,spine,3*size,2*size,M.Marrow,M.Bone);
            Tube(n.id,spine-up*h,spine+up*h,2.4f*size,2*size,M.Bone,M.Marrow);
            Tube(n.id,front-up*h*.55f,front+up*h*.8f,1.3f*size,2*size,M.Bone,M.Bone,18);
            for(int i=0;i<6;i++)
            {
                float f=i/5f;
                V lift=up*h*(.8f-1.6f*f);
                for(int s=-1;s<=1;s+=2)
                {
                    V side=across*s*w;
                    V flank=(spine+front)*.5f+lift+side*(.8f+.2f*Mathf.Sin(3.14f*f));
                    int t=Tube(n.id,spine+lift,flank,1.6f*size,1.4f*size,M.Bone,M.Bone,i*3,
                        bend:side*.15f-d*w*.23f);
                    Tube(n.id,flank,front+lift*.78f,1.4f*size,size,M.Bone,M.Bone,t,
                        bend:side*.2f+d*w*.21f-up*size);
                }
            }
            return;
        }
        V o=Socket(origin+up*height*.34f);
        n.pivot=o/16;
        V sternum=o+d*2*size;
        Tube(n.id,o-up*height*.55f,sternum+up*height*.55f,1.7f*size,2.6f*size,M.Bone,M.Marrow);
        for(int i=0;i<6;i++)
        {
            float f=i/5f;
            V root=sternum+up*((.5f-f)*height);
            for(int s=-1;s<=1;s+=2)
            {
                V side=across*s;
                V flank=root+side*width*(.87f+.22f*Mathf.Sin(f*3.14f))+up*(4-f*6)*size;
                int t=Tube(n.id,root,flank,1.8f*size,1.45f*size,M.Bone,M.Bone,2+i*3,
                    bend:(d*5+up*2)*size);
                Tube(n.id,flank,flank-d*width*.72f+up*4*size,1.55f*size,.85f*size,
                    M.Bone,M.Bone,t,bend:side*3*size);
            }
        }
    }

    void Pelvis(Node n,V d,V x,V y)
    {
        float w=Mathf.Clamp(target.bounds.extents.x*12,9,20)*size;
        V At(float side,float lift,float depth)=>origin+(x*side+y*lift+d*depth)*w;
        Tube(n.id,origin,At(0,-.35f,.48f),3*size,2*size,M.Bone,M.Marrow);
        for(int s=-1;s<=1;s+=2)
        {
            V hip=At(s*.56f,-.21f,.55f);
            int t=Tube(n.id,origin,hip,2*size,3.3f*size,M.Bone,M.Marrow);
            for(int j=0;j<=5;j++)
            {
                float f=j/5f;
                V crest=At(s*(.19f+.81f*f),.48f+f*.23f,.22f+f*.36f);
                Tube(n.id,hip,crest,1.7f*size,1.9f*size,M.Bone,M.Bone,t,.8f,-d*w*.18f);
            }
            V pubis=At(0,-.5f,.98f);
            Tube(n.id,hip,pubis,2.1f*size,1.5f*size,M.Bone,M.Bone,t,bend:y*w*.18f);
            Tube(n.id,hip,pubis,1.9f*size,1.3f*size,M.Bone,M.Bone,t,bend:(x*s*.1f-y*.36f)*w);
        }
    }

    void Skull(Node n,V d,V x,V y)
    {
        // The gaps between brow, cheek bones and nose are actual openings.
        V o=origin+d*size;
        V At(float a,float b,float c=0)=>o+(x*a+y*b+d*c)*size;
        void Arch(V a,V b,float w,float end,V bend,int t)=>
            Tube(n.id,a,b,w*size,end*size,M.Bone,M.Bone,t,bend:bend*size);
        Arch(At(0,3,-4),At(0,8,1),2,3,V.zero,0);
        Arch(At(0,6),At(0,-3,3),2.3f,1,V.zero,3);
        for(int s=-1;s<=1;s+=2)
        {
            Arch(At(0,7),At(11*s,4,-3),3.6f,2.4f,y*2+d*2,3);
            Arch(At(10*s,4,-3),At(10*s,-4,-1),2.5f,2,x*s*1.5f,10);
            Arch(At(11*s,-3,-1),At(s*3,-6,2),2.2f,1.6f,-y*1.5f,14);
            Arch(At(10*s,-4,-2),At(s*3,-11,0),1.6f,1.2f,x*s*1.5f,16);
            Arch(At(s*3,-6,2),At(0,-7,3),2.2f,1.6f,V.zero,18);
        }
        for(int j=-3;j<=3;j++)Tube(n.id,At(j*1.75f,-7,3),At(j*1.75f,-10,3),
            size,.65f*size,M.Enamel,0,22);
    }

    void Muscle(Node n,V o,V d,V across,float width,int count)
    {
        float length=Mathf.Clamp(target.bounds.size.y*6.6f,6,24);
        V along=V.ProjectOnPlane(V.up,d).normalized;
        if(along==V.zero)along=V.forward;
        int fibers=Math.Max(count,3);
        for(int i=0;i<fibers;i++)
        {
            float s=i-(fibers-1)*.5f;
            V a=Socket(o-along*length+across*s*1.6f);
            V b=Socket(o+along*length+across*s*1.6f);
            V bend=(d*(width+2-Math.Abs(s))+across*s*2.35f)*size;
            V p=V.Lerp(a,b,.14f)+bend*.48f;
            V q=V.Lerp(a,b,.86f)+bend*.48f;
            int t=Tube(n.id,a,p,size,1.8f*size,M.Tendon,0,i);
            t=Tube(n.id,p,q,1.8f*size,1.6f*size,i%2==0?M.Muscle:M.Raw,0,t,.8f,bend*.52f,bulge:width*.23f*size);
            Tube(n.id,q,b,1.8f*size,.85f*size,M.Tendon,0,t);
        }
    }

    void Eye(Node n,V socket,V gaze,float r)
    {
        n.axis=gaze;
        if(id=="Facet")
        {
            // One compound eye owns all seven lenses. They move and see together.
            V cap=socket+gaze*r;
            int done=Tube(n.id,socket,cap,r*.86f,r*.94f,M.Chitin,0,bulge:r*.22f);
            V x=V.Cross(gaze,Math.Abs(gaze.y)>.9f?V.forward:V.up).normalized;
            for(int j=0;j<7;j++)
            {
                V ray=j==0?V.zero:Quaternion.AngleAxis(j*60,gaze)*x;
                V start=cap+ray*(r*.65f);
                Tube(n.id,start,start+(gaze+ray*.35f)*r*(j==0?.58f:.42f),
                    r*.33f,r*.26f,M.Iris,M.Pupil,done);
            }
            return;
        }
        int t=0;
        if(id=="Look")
        {
            var stalk=socket+gaze*9*size;
            t=Tube(n.id,socket,stalk,2*size,1.6f*size,M.Raw,M.Clot);
            socket=stalk;
        }
        V white=socket+gaze*r*1.5f;
        Tube(n.id,socket,socket+gaze*r*.62f,r*1.18f,r*1.12f,M.Gum,0,t);
        int end=Tube(n.id,socket,white,r*.72f,r*.67f,88,0,t+1,bulge:r*.41f);
        Tube(n.id,white,white+gaze*size,r*.64f,r*.5f,M.Iris,M.Pupil,end);
        Tube(n.id,white+gaze*size,white+gaze*size*1.6f,r*.33f,r*.29f,M.Pupil,0,end+1);
    }

    void Jaws(K k,V o,V d,V x,V y)
    {
        bool pincer=k==K.Pincer || id=="Mandible";
        bool horizontal=id is "Mandible" or "Cleft";
        V axis=horizontal?x:y,across=horizontal?y:x;
        float len=id switch{"Croc"=>29,"Muzzle"=>20,"Chin"=>16,"Mandible"=>18,"Pincer"=>26,"InnerMouth"=>5,_=>10};
        float gap=id=="SnakeJaw"?10:id=="Gap"?8:5;
        if(id=="ShiftMouth")o=Socket(o+across*6);
        for(int i=-1;i<=1;i+=2)
        {
            V v=axis*i;
            var n=New(target.id,o,recipe.title,k);
            n.mouth=k!=K.Pincer;n.hand=k==K.Pincer;
            V tip=o+(d*len+v*gap)*size;
            if(id=="Beak")
            {
                // Two keratin sheaths over bone. Only the upper bill hooks
                // down over the shorter lower bill. There is no tooth row.
                V bill=o+(d*(i>0?16:13)+v*(i>0?1:3))*size;
                int t=Tube(n.id,o,bill,(i>0?6:5)*size,1.3f*size,M.Horn,M.Bone,
                    depth:i>0?.59f:.4f,bend:v*(i>0?2.75f:1.55f)*size);
                if(i>0)Tube(n.id,bill,bill+(d-y*2.7f)*size,1.35f*size,.5f*size,M.Horn,0,t);
                else for(int s=-1;s<=1;s+=2)
                {
                    V joint=Socket(o+(x*s*6+y*2)*size);
                    V tendon=o+(x*s*4.5f+d*4-y*2)*size;
                    int flex=Tube(n.id,joint,tendon,1.65f*size,1.2f*size,M.Muscle,0,
                        bend:x*s*1.6f*size,bulge:1.4f*size);
                    Tube(n.id,tendon,V.Lerp(o,bill,.44f)-y*size,1.5f*size,size,M.Tendon,0,flex);
                }
                continue;
            }
            if(pincer)
            {
                var bend=v*8*size;
                int t=Tube(n.id,o,tip,4.7f*size,1.35f*size,M.Chitin,85,bend:bend,bulge:size);
                V socket=Socket(o+v*6*size);
                V baseJoint=V.Lerp(o,tip,.23f)+bend*.71f;
                Tube(n.id,socket,baseJoint,2.1f*size,1.6f*size,M.Muscle,M.Tendon,
                    bend:v*2.6f*size,bulge:1.8f*size);
                Tube(n.id,tip,tip+(d*2-v*4)*size,1.7f*size,.65f,M.Horn,0,t);
                for(int j=1;j<=4;j++)
                {
                    float f=j*.18f;
                    V point=V.Lerp(o,tip,f)+bend*(4*f*(1-f));
                    Tube(n.id,point,point-v*(7-j*.6f)*size,1.55f*size,.65f,M.Enamel,0,(int)(t*f));
                }
                continue;
            }
            // A broad hinge carries the bite. The two bellies fan out from
            // the cheek to the angle of the mandible, clear of the teeth.
            float width=(id=="InnerMouth"?4:horizontal?4.25f:len>=20?7.2f:5.7f)*size;
            const int bone=M.Bone;
            int end=Tube(n.id,o,tip,width*1.12f,width*.85f,i>0?M.Skin:M.Raw,bone,
                depth:.55f,bend:v*size,bulge:size);
            V gum=tip+d*size;
            Tube(n.id,gum-across*width,gum+across*width,2*size,1.8f*size,M.Gum,0,end-3,bend:d*1.5f*size);
            for(int s=-1;s<=1;s+=2)
            {
                V flank=across*s;
                V hinge=Socket(o+flank*(width*1.32f)-d*size*3);
                V corner=V.Lerp(o,tip,.45f)+flank*width+v*1.8f*size;
                V lip=gum+flank*width;
                int t=Tube(n.id,hinge,corner,3.6f*size,2.4f*size,M.Raw,bone,bend:flank*size);
                Tube(n.id,corner,lip,2.65f*size,1.8f*size,M.Gum,bone,t,bend:flank*size);
                // In a sideways split both halves pull from below. A second
                // pair above the joint would cover the sockets of the eyes.
                if(horizontal?s<0:i<0)
                {
                    V cheek=Socket(hinge-v*5*size+flank*size);
                    V insertion=corner+flank*size;
                    int stem=Tube(n.id,cheek,hinge,2.5f*size,2*size,M.Tendon,0);
                    Tube(n.id,cheek,insertion,1.8f*size,2.25f*size,M.Muscle,0,stem,
                        .87f,flank*2.7f*size,bulge:2.4f*size);
                    Tube(n.id,hinge,corner+v*1.8f*size,1.7f*size,size,M.Raw,0,stem,
                        bend:flank*3.3f*size,bulge:1.55f*size);
                    n.force=len>=20?1.32f:1.15f;
                }
                for(int j=1;j<=len/6;j++)
                {
                    float f=j/(Mathf.Floor(len/6)+1);
                    V root=V.Lerp(corner,lip,f)+flank*size;
                    Tube(n.id,root,root-(v*(3.3f+f)+d*.65f)*size,size,.55f*size,M.Enamel,0,end+j);
                }
            }
            for(int j=-2;j<=2;j++)
            {
                V basePoint=gum+across*j*width*.42f+d*(2.5f-.25f*j*j)*size;
                float fang=Math.Abs(j)==2?4:2.5f;
                Tube(n.id,basePoint,basePoint-v*fang*size,1.15f*size,.55f*size,M.Enamel,0,end+4+2*j);
            }
        }
    }
}
