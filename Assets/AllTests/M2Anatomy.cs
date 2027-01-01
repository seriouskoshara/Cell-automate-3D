#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Cell=UnityEngine.Vector3Int;
using M=GrowthBody;
using static UnityEngine.Mathf;

// Isolated M2 study. All dimensions below are integer-grid units (1/16).
// Sample implicit volumes at cell centres. Mesh vertices stay on the grid.
internal sealed class M2Anatomy
{
    const int Width=128,Depth=256,Height=208,Plane=Width*Depth;
    readonly ushort[] field=new ushort[Plane*Height];
    static int Address(int x,int y,int z)=>x+Width/2+(z+Depth/2)*Width+y*Plane;
    static ushort Label(int part,int material)=>(ushort)((part<<8)|material);
    static float Sq(float x)=>x*x;
    static float Rise(float x,float low,float high)=>Clamp01((x-low)/(high-low));
    static float Bulge(float x,float mid,float half)=>Max(0,1-Sq((x-mid)/half));
    static float Ellipse(float x,float y,float a,float b)=>Sq(x/a)+Sq(y/b);
    static float Curve(float t,params (float position,float radius)[] keys)
    {
        for(int i=1;i<keys.Length;i++)
            if(t<=keys[i].position)return Lerp(keys[i-1].radius,keys[i].radius,
                InverseLerp(keys[i-1].position,keys[i].position,t));
        return keys[^1].radius;
    }

    internal static M Original(BlockModel source)
    {
        var b=new M(source);
        for(int i=0;i<4;i++)
        {
            var e=GrowthEvent.Signal("Leg",777,1,1,100,14,GrowthError.None);
            e.direction=2;e.control=100;
            e.offsetX=(i%2*2-1)*15;e.offsetY=(i/2*2-1)*19;
            b=GrowthRun.Apply(b,e);
            if(b.tick==0)throw new InvalidOperationException(b.status);
        }
        return b;
    }

    // Keep the original organs, skeleton and identity of the resident.
    void Preserve(M body)
    {
        foreach(var b in body.blocks)
        {
            int m=b.materialId;
            if(b.partId!=5 && !ResidentModel.Organ(m) && !M.IsBone(m))continue;
            var o=Cell.RoundToInt(b.min*16);
            int d=16/b.divisions;
            for(int y=0;y<d;y++)for(int z=0;z<d;z++)for(int x=0;x<d;x++)
                field[Address(o.x+x,o.y+y,o.z+z)]=Label(b.partId,m);
        }
    }

    // Keep the plaid pattern in body coordinates over the rebuilt chest.
    static int Shirt(int x,int y,int z)
    {
        int u=(x+z+96)%12,v=(y+1)%12;
        return u==1||v==0?24:u<4&&v<4?19:u<4||v<4?21:22;
    }

    void Trunk()
    {
        for(int y=80;y<164;y++)
        {
            float w=Curve(y,(80,13),(84,18),(90,22),(100,22),(111,18.6f),(119,19.5f),
                (130,23),(140,25),(146,24),(152,18),(156,9),(163,8));
            float depth=Curve(y,(80,10),(84,14),(91,17),(103,18.5f),(113,16.9f),(127,17.4f),
                (137,19),(145,17),(151,13),(157,8),(163,7));
            float centre=Curve(y,(82,-2),(101,1),(117,1),(140,-1),(155,2),(163,4));
            for(int x=-26;x<26;x++)
            {
                float a=Abs(x+.5f);
                if(a>=w)continue;
                float r=depth*Sqrt(1-Sq(a/w));
                float chest=Bulge(a,10,10)*Bulge(y,138,10);
                float blades=Bulge(a,12,10)*Bulge(y,138,14);
                float collar=Bulge(y,149-a*.20f,1.8f)*Bulge(a,10,10);
                float rib=Bulge(y,124+a*.38f,3)*Bulge(a,14,9);
                float fold=Sin(y*.72f+.19f*a)*Bulge(y,107,14);
                int back=RoundToInt(centre-r-2.5f*blades+1.6f*Bulge(a,0,3)*Bulge(y,130,26));
                int front=RoundToInt(centre+r+2.7f*chest+1.4f*collar+rib+fold);
                bool open=y>144+.7f*a;
                bool lapel=y>140&&y<155&&Abs(a-(y-140)*.66f)<2.35f;
                bool seam=a<1.6f&&y<146;
                if(lapel)front+=2;
                if(seam)front+=1;
                for(int z=back;z<front;z++)
                {
                    int face=front-z-1;
                    bool outside=face<2||z-back<2||a>w-1.6f;
                    int m=55;
                    if(outside)
                    {
                        m=y<90?34:y<93?39:y>155?1:Shirt(x,y,z);
                        if(y>=93&&z>centre)
                        {
                            if(open)m=a<2&&y<151?6:1;
                            if(lapel)m=23;
                            if(seam)m=y%10<2?50:20;
                            if(y>118&&y<131&&x>=6&&x<16&&face==0)
                                m=y==130?24:y==128||x==6||x==15?20:m;
                        }
                    }
                    field[Address(x,y,z)]=Label(14,m);
                }
            }
        }
    }

    void Arms(int side)
    {
        int hand=side>0?13:12;
        for(int y=87;y<=154;y++)
        {
            float cx=Curve(y,(87,28),(104,29),(119,30),(137,27),(145,24),(154,17));
            float cz=Curve(y,(87,side>0?10:8),(102,2),(118,-2),(138,0),(154,1));
            float w=Curve(y,(87,3.8f),(96,4.2f),(107,6.6f),(115,6.2f),(119,6.7f),
                (133,8),(142,9),(149,7),(154,2));
            float cuff=1.6f*Bulge(y,116,3);
            float biceps=2.1f*Bulge(y,131,12),deltoid=Bulge(y,143,10);
            for(int i=13;i<=39;i++)for(int z=-15;z<=18;z++)
            {
                int x=side<0?-i-1:i;
                float u=i+.5f-cx,v=z+.5f-cz;
                float width=w+cuff+1.2f*deltoid*Rise(u,0,5);
                float radius=w*1.14f+cuff+(v>0?biceps:1.55f*Bulge(y,126,11));
                float d=Ellipse(u,v,width,radius);
                if(d>1)continue;
                int k=Address(x,y,z);
                if(i<19 && field[k]!=0)continue;
                int m=55;
                if(d>.50f||y>151||y==87)
                {
                    if(y>=113)m=y==113||y==119?20:y==114?24:Shirt(x,y,z);
                    else m=y==112?5:Abs(u-1.6f)<.62f&&v>0&&y<106?2:u<-3?4:1;
                }
                field[k]=Label(y>=120?hand-9:hand-2,m);
            }
        }
        // Thumb opposes the four tapered fingers. Keep the original grip joint.
        float z0=side>0?10:8;
        for(int i=21;i<=33;i++)for(int y=71;y<=91;y++)for(int z=-1;z<=19;z++)
        {
            float u=i+.5f-28,v=z+.5f-z0;
            int mat=0;
            if(Ellipse(u,v,3.6f,5.7f)+Sq((y-86)/6.7f)<1)mat=1;
            if(Ellipse(u+2.7f,v-4,2.1f,2.4f)+Sq((y-83)/5.8f)<1)mat=2;
            for(int f=0;f<4;f++)
            {
                float l=f==0?7:f==2?10:9,t=(83-y)/l;
                if(t<0||t>1)continue;
                float dx=u-1.2f+1.8f*t*t,dz=v-(f-1.5f)*(2.6f+.25f*t);
                if(Ellipse(dx,dz,1.75f-.48f*t,1.36f-.28f*t)<=1)mat=y==79?4:t>.86f?2:1;
            }
            if(mat>0)field[Address(side<0?-i-1:i,y,z)]=Label(hand,mat);
        }
    }

    // The local forward direction of the extra feet is +Y. Their load axis
    // is -Z in the bind pose. Build independent sections around the real pivots.
    void DorsalLeg(M body,M.Node root)
    {
        int id=root.id;
        V hip=root.pivot*16,knee=body.nodes[id+1].pivot*16,ankle=body.nodes[id+2].pivot*16;
        int side=hip.x<0?-1:1;
        for(int z=CeilToInt(hip.z+5);z>=FloorToInt(ankle.z);z--)
        {
            float dz=knee.z-z-.5f;
            bool thigh=dz<0;
            V a=thigh?hip:knee,b=thigh?knee:ankle;
            float t=InverseLerp(a.z,b.z,z+.5f);
            float cy=Lerp(a.y,b.y,t);
            float width=thigh?
                Curve(t,(0,8.5f),(.13f,9.1f),(.39f,9.5f),(.64f,8.2f),(.87f,5.7f),(1,6.25f)):
                Curve(t,(0,6.25f),(.09f,5.3f),(.26f,6.6f),(.45f,5.9f),(.72f,3.8f),(.88f,3.45f),(1,4.15f));
            float depth=thigh?
                Curve(t,(0,9),(.25f,10.2f),(.52f,10),(.82f,6.5f),(1,6.1f)):
                Curve(t,(0,6.1f),(.12f,5.5f),(.32f,6.1f),(.59f,5.1f),(.86f,3.7f),(1,4.2f));
            float fromHip=hip.z-z-.5f;
            float socket=Bulge(fromHip,1,7);
            for(int x=FloorToInt(hip.x)-14;x<=CeilToInt(hip.x)+14;x++)
            for(int y=FloorToInt(cy)-15;y<=CeilToInt(cy)+15;y++)
            {
                float u=(x+.5f-hip.x)*side,v=y+.5f-cy;
                float r=width+socket*3.1f,d=depth+socket*2.7f;
                float cap=Bulge(dz,0,5.6f)*Bulge(u,0,4.1f);
                float ridge=0,groove=0;
                if(thigh)
                {
                    // Lateral quadriceps, medial teardrop and paired hamstrings.
                    r+=(u>0?2*Bulge(t,.39f,.39f):1.8f*Bulge(t,.69f,.23f))*Bulge(v,2,8);
                    if(v>0)
                    {
                        ridge=Bulge(u,1.4f-4*t,4.6f)*Bulge(t,.42f,.44f);
                        groove=Bulge(u,-3-1.6f*t,1.15f)*Bulge(t,.55f,.29f);
                        d+=2.1f*ridge-1.2f*groove+cap*2.7f;
                    }
                    else d+=Bulge(t,.46f,.43f)*(2.2f*Bulge(Abs(u),3.7f,4)-.7f*Bulge(u,0,2));
                }
                else
                {
                    // Two calf bellies, a sharp tibial crest and Achilles tendon.
                    if(v<0)
                    {
                        float calf=Bulge(t,u<0?.31f:.245f,u<0?.32f:.27f);
                        ridge=Bulge(Abs(u),2.6f,3.95f)*calf;
                        d+=4.5f*ridge+2.35f*Bulge(u,0,2.1f)*Bulge(t,.74f,.38f);
                        r+=calf*1.35f;
                    }
                    else
                    {
                        ridge=Bulge(u,1-2*t,2)*Bulge(t,.48f,.44f);
                        d+=1.55f*ridge+2.7f*cap;
                    }
                    r+=1.32f*Bulge(t,u>0?.94f:.895f,.073f);
                }
                float dist=Ellipse(u,v,r,d);
                if(dist>1)continue;
                int m=M.Muscle;
                if(dist>.70f)
                {
                    m=M.Skin;
                    if(cap>.32f&&v>0)m=2;
                    if(ridge>.56f)m=2;
                    if(groove>.35f||Abs(dz)<1.5f&&v<0)m=4;
                    if(!thigh&&t>.6f&&v<0&&Abs(u)<1.5f)m=M.Tendon;
                    float seam=Sin(5*Atan2(v,u)+fromHip*.21f);
                    if(fromHip<7+3.4f*seam)m=seam>.5f?M.Raw:seam<-.7f?M.Clot:M.Muscle;
                }
                else if(Abs(dz)<4.4f&&v>3.5f&&Abs(u)<2.7f)m=M.Bone;
                else if(!thigh&&t>.6f&&v<-2&&Abs(u)<1.4f)m=M.Tendon;
                int k=Address(x,y,z);
                if(field[k]!=0 && fromHip<0)continue;
                // Rotate a convex knee into a matching socket instead of
                // exposing a pair of flat, cut faces at the pivot.
                bool ball=Sq(dz)+Sq(y+.5f-knee.y)+Sq(u)<Sq(6.6f);
                field[k]=Label(thigh||ball?id:id+1,m);
            }
        }
        Foot(body,id+2,ankle,side);
    }

    void Foot(M body,int id,V ankle,int side)
    {
        // Heel, instep, medial arch and broad metatarsal pad.
        for(int y=FloorToInt(ankle.y)-6;y<=CeilToInt(ankle.y)+16;y++)
        {
            float t=y+.5f-ankle.y;
            float w=Curve(t,(-6,0),(-4,3.6f),(-1,4.6f),(6,4.3f),(12,6.5f),(15,6.6f),(17,0));
            if(w<=0)continue;
            for(int x=FloorToInt(ankle.x)-8;x<=CeilToInt(ankle.x)+8;x++)
            {
                float u=side*(x+.5f-ankle.x);
                if(Abs(u)>=w)continue;
                float edge=Sqrt(1-Sq(u/w));
                float sole=ankle.z-4.1f*edge+2.35f*Bulge(t,6,6)*Rise(-u,-2,3);
                float top=ankle.z+edge*(2.4f+5.2f*Bulge(t,1,10)-.06f*t);
                for(int z=RoundToInt(sole);z<RoundToInt(top);z++)
                {
                    int k=Address(x,y,z);
                    if((field[k]>>8)==id-1&&z>=ankle.z)continue;
                    int m=z==RoundToInt(sole)?4:z>=top-1.45f&&t>6&&Abs(u)<1?2:M.Skin;
                    if(z>sole+1.4f&&z<top-1.6f&&edge>.5f)m=M.Muscle;
                    field[k]=Label(id,m);
                }
            }
        }
        // Preserve the five independent toe transforms and their order.
        for(int j=0;j<5;j++)
        {
            int digit=id+1+j;
            var origin=body.nodes[digit].pivot*16;
            int order=side<0?4-j:j;
            float len=order==0?7.3f:7.7f-.78f*order;
            for(int y=FloorToInt(origin.y);y<origin.y+len;y++)
            {
                float t=Clamp01((y+.5f-origin.y)/len);
                float cx=origin.x+(j-2)*.94f*t;
                float cz=origin.z-1.95f+.81f*Sin(t*PI);
                float w=(order==0?1.83f:1.39f)-t*.31f;
                for(int x=FloorToInt(cx)-2;x<=CeilToInt(cx)+2;x++)
                for(int z=FloorToInt(cz)-2;z<=CeilToInt(cz)+2;z++)
                {
                    float d=Ellipse(x+.5f-cx,z+.5f-cz,w,w+.45f);
                    if(d>1)continue;
                    int mat=t>.62f&&z+.5f>cz+.35f?3:t>.8f?4:M.Skin;
                    field[Address(x,y,z)]=Label(digit,mat);
                }
            }
        }
    }

    void NativeLegs(int side)
    {
        int foot=side<0?8:9;
        float shift=side<0?2:-2;
        for(int y=0;y<98;y++)
        {
            float cx=12-2*Rise(y,36,87);
            float cz=shift+Curve(y,(0,7.8f),(5,7.8f),(9,4),(14,0),(32,-.8f),(43,0),(55,2),(74,0),(97,-1));
            float w=Curve(y,(0,6),(2,7),(6,6.7f),(12,5.3f),(20,5.1f),(32,7.4f),(38,7.8f),
                (40,6.4f),(45,8.1f),(55,7),(72,9.3f),(88,10.6f),(97,10));
            float r=Curve(y,(0,15),(4,15),(9,10),(15,6),(31,8.3f),(40,8.1f),
                (48,9),(55,9.7f),(64,9.3f),(82,12),(97,13));
            for(int i=0;i<23;i++)for(int z=-18;z<28;z++)
            {
                float u=i+.5f-cx,v=z+.5f-cz;
                float fold=Bulge(y,48,9)*Sin(y*1.46f+.42f*u);
                float knee=Bulge(y,55,5)*Bulge(u,0,5);
                float d=Ellipse(u,v,w+.56f*fold,r+fold+(v>0?2*knee:0));
                if(d>1||y<=1&&z-shift is >-2 and <3)continue;
                int m=55;
                if(d>.59f||y<4||y==39)
                {
                    m=y<2?39:y==2?43:y<39?41:34;
                    if(y==37||y==38||y==12||y==13)m=43;
                    if(y>=6&&y<15&&v>0&&Abs(u)<4)m=y%2==0?44:40;
                    if(y>40)m=Abs(v)<1&&u>0?37:fold<-.45f?33:knee>.4f&&v>0?36:34;
                }
                int k=Address(side<0?-i-1:i,y,z);
                if(y<90&&field[k]==0)field[k]=Label(y<12?foot:y<53?foot-2:foot-7,m);
            }
        }
    }

    static readonly int[] Adjacent={1,-1,Width,-Width,Plane,-Plane};

    static int Cover(int part,int y)
    {
        if(part>=32)return M.Skin;
        if(part==5)return y>180?14:1;
        if(part==14)return y<93?34:y>154?1:22;
        if(part is 1 or 2 or 6 or 7 or 8 or 9)return y<39?41:34;
        return y>=113?22:1;
    }

    void Finish(M body)
    {
        // Cover joint faces that become visible during flexion. Drop small
        // islands of skin cut off by an adjacent moving part.
        var seen=new bool[field.Length];
        var queue=new List<int>();
        for(int k=0;k<field.Length;k++)
        {
            if(field[k]==0||seen[k])continue;
            int part=field[k]>>8;
            var node=body.nodes[part];
            seen[k]=true;queue.Clear();queue.Add(k);
            for(int n=0;n<queue.Count;n++)
            {
                int i=queue[n],m=field[i]&255;
                bool outer=false;
                foreach(int dir in Adjacent)
                {
                    int j=i+dir;
                    if((uint)j>=field.Length||(field[j]>>8)!=part){outer=true;continue;}
                    if(!seen[j]){queue.Add(j);seen[j]=true;}
                }
                bool root=node.kind==GrowthKind.Leg&&node.pivot.z*16-(i/Width%Depth-Depth/2)<11;
                if(outer&&(m==55||m==M.Muscle&&!root))field[i]=Label(part,Cover(part,i/Plane));
            }
            if(queue.Count<8)foreach(int i in queue)
                if(!M.IsBone(field[i]&255))field[i]=0;
        }
        // Include the new patellae. Add skin only to empty coordinates.
        for(int i=Plane;i<field.Length-Plane;i++)
        {
            if(field[i]==0||!M.IsBone(field[i]&255))continue;
            int part=field[i]>>8;
            foreach(int dir in Adjacent)if(field[i+dir]==0)
                field[i+dir]=Label(part,Cover(part,i/Plane));
        }
    }

    internal BlockModel Rebuild(BlockModel source,M body)
    {
        Trunk();
        for(int s=-1;s<=1;s+=2){NativeLegs(s);Arms(s);}
        int count=0;
        foreach(var n in body.nodes.Values)
        {
            if(n.kind!=GrowthKind.Leg||n.parent!=14)continue;
            DorsalLeg(body,n);
            count++;
        }
        if(count!=4)throw new InvalidOperationException("М2: нужны четыре спинные ноги");
        Preserve(body);
        Finish(body);
        var result=body.Materialize(source);
        result.name="М2 · Анатомия 1/16";
        result.blocks.Clear();
        ResidentModel.Emit(result,field,Width,Depth,Height);
        return result;
    }
}
#endif
