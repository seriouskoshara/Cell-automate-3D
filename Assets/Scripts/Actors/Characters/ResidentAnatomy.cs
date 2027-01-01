using System;
using UnityEngine;
using static UnityEngine.Mathf;
using static ResidentModel;
using static HumanSection;
using M=GrowthBody;
using V=UnityEngine.Vector3;

// Coordinates and distances here are in sixteenths. Joint frames, the
// physical field and the grip are derived from the same fitted landmarks.
internal sealed class ResidentAnatomy
{
    readonly ResidentLook look;
    readonly ResidentMorph morph;
    readonly Fit fit;
    readonly V[] joints=new V[16];
    readonly ushort[] field;
    readonly float width,height,muscle,fat,air;
    internal V Joint(int id)=>joints[id]/16;
    float Girth(bool arm)=>width*(look.Woman && arm?.89f:1)*(.34f+.66f*muscle);
    internal V TissueScale=>new V(Girth(true),Girth(false)*(1+morph.legs*.001f),fat);
    static float Sq(float a)=>a*a;
    static float Ellipse(float x,float z,float w,float d)=>Sq(x/w)+Sq(z/d);
    static int Index(int x,int y,int z)=>y*Layer+(z+Depth/2)*Width+x+Width/2;
    static ushort Label(int part,int mat)=>(ushort)(part<<8|mat);

    internal ResidentAnatomy(ResidentLook look,ResidentMorph morph,Fit fit,ResidentKit kit,ushort[] cells)
    {
        this.look=look;this.morph=morph;this.fit=fit;field=cells;
        width=((int)look.build%3) switch {0=>.83f,1=>1f,_=>1.164f};
        height=look.BaseHeight/192f;
        muscle=1+Clamp(look.muscle,-15,15)*.01f;
        fat=1+Clamp(look.fat,-30,60)*.01f;
        air=Pow(1+morph.lungs*.001f,1f/3);
        for(int i=1;i<=15;i++)
        {
            V p=fit.Joint(kit.pivots[i])*16;
            if(i is 3 or 4 or 10 or 11 or 12 or 13 or 15)
            {
                float shift=Clamp(look.shoulders,-12,12)*.23f*width;
                if(i>=10)shift+=width*morph.torso*.019f;
                p.x+=Sign(p.x)*Round(shift);
            }
            if(i is 1 or 2 or 6 or 7 or 8 or 9)p.x+=Sign(p.x)*Round(Clamp(look.hips,-12,12)*width*.1f);
            joints[i]=p;
        }
    }

    internal void Build(ushort[] features)
    {
        Array.Clear(field,0,((fit.top+7)&~7)*Layer);
        Trunk();
        for(int side=-1;side<=1;side+=2)
        {
            Limb(side,false);
            Limb(side,true);
        }
        if(look.bottom==ResidentLook.Bottom.Юбка)Skirt();
        Cover();
        // Facial landmarks, skull, brain, hair and hats are the authored
        // head of the same resident. No limbs or clothing stamps are copied.
        for(int y=Max(0,(int)joints[5].y-26);y<fit.top;y++)
        {
            int row=fit.FromY(y)*96*96;
            for(int z=-32;z<32;z++)for(int x=-40;x<40;x++)
            {
                ushort cell=features[row+(z+48)*96+x+48];
                if((cell>>8)==5)field[Index(x,y,z)]=cell;
            }
        }
    }

    void Skirt()
    {
        int bottom=(int)joints[6].y+RoundToInt(7*height);
        for(int y=bottom;y<joints[14].y+2;y++)
        {
            float t=InverseLerp(bottom,joints[14].y+2,y);
            float w=width*(26-3*t)*(1+morph.legs*.00065f);
            float d=width*(17+3*t)*(1+morph.legs*.0007f);
            for(int z=-32;z<32;z++)for(int x=-48;x<48;x++)
            {
                float r=Ellipse(x+.5f,z+.5f,w,d);
                if(r<.82f || r>1)continue;
                int k=Index(x,y,z);
                if(field[k]==0)field[k]=Label(x<0?1:2,y==bottom?37:34);
            }
        }
    }

    static readonly int[] directions={1,-1,Width,-Width,Layer,-Layer};
    // Cover joints before the actor starts moving. A sleeve may uncover
    // the neighbouring upper arm, but never exposes an uninjured bone.
    void Cover()
    {
        for(int y=2;y<joints[5].y+7;y++)
        {
            float h=(fit.FromY(y)+.5f)/height;
            for(int k=y*Layer+Width;k<(y+1)*Layer-Width;k++)
            {
                int m=field[k]&255;
                if(m==0 || !OriginalTissue(m) && m>8)continue;
                int part=field[k]>>8;
                int coat=part switch{
                    1 or 2 or 6 or 7 or 8 or 9=>h<39?41:look.bottom==ResidentLook.Bottom.Юбка && h<62?1:34,
                    14=>h<93?34:h>=152?1:22,
                    3 or 4 or 10 or 11=>h>(look.top==ResidentLook.Top.Куртка?91:look.top==ResidentLook.Top.Рубашка?112:126)?22:1,
                    _=>1
                };
                bool open=false;
                bool hip=false;
                foreach(int dir in directions)
                {
                    int adjacent=field[k+dir];
                    if(adjacent>>8==part)continue;
                    if(adjacent!=0)
                    {
                        // Keep the muscle and tendon continuous at elbows,
                        // knees and wrists. The hip has its own trouser cap.
                        if(part==14 || adjacent>>8==14)open=true;
                        int other=adjacent>>8;
                        if(part==14 && (other is 1 or 2) || other==14 && (part is 1 or 2))hip=true;
                        continue;
                    }
                    open=true;
                    if(Bone(m) || Organ(m) || m<=8 && coat>8 && part!=14)
                        field[k+dir]=Label(part,coat);
                }
                // Continue the trousers inside the hip fold when a leg is raised.
                if((open && Soft(m)) || (hip && m<=8))field[k]=Label(part,coat);
            }
        }
    }

    int Fabric(int x,int y,int z)
    {
        if(look.top==ResidentLook.Top.Футболка)return 22;
        if(look.top==ResidentLook.Top.Куртка)return (y+2)%9==0?20:21;
        int u=(x+z+120)%12,v=(y+1)%12;
        return u==1||v==0?24:u<4&&v<4?19:u<4||v<4?21:22;
    }

    // Organ coordinates belong to the skeleton. Clothing, muscle mass and
    // chest expansion cannot scale the heart or move it across the midline.
    int Internal(float x,float y,float z)
    {
        float a=Abs(x);
        if(Sq(x/2.5f)+Sq((z+8)/2.6f)<=1)return 64;
        if(y<102 && (Ellipse(a-11,y-92,6.6f,10)+Sq((z+3)/6)<1 ||
            y>88 && y<96 && a<12 && Abs(z+8)<2.1f))return 65;
        if(Ellipse(x-1.6f,y-126,5.1f,6.4f)+Sq((z-7)/5.9f)<1)return 60;
        if(Ellipse(a-8.6f,y-133,7*air,12.5f*air)+Sq((z-.4f)/(10*air))<1)return x<0?58:59;
        if(Ellipse(x+6,y-116,10,5.1f)+Sq((z-3)/9)<1)return 61;
        if(Ellipse(x-8,y-115,6.3f,6)+Sq((z-3)/7)<1)return 62;
        if(Ellipse(x,y-104,13,7)+Sq((z-3)/9)<1)return 63;
        if(y>118 && y<147)
        {
            float ring=Ellipse(x,z-1,17,13);
            if(ring>.82f && ring<1 && (y+.21f*a)%3.7f<1.6f)return 56;
            if(a<2 && z>12 && z<14)return 56;
        }
        if(a<21 && Abs(y-145+.18f*a)<1.25f && Abs(z-5)<1.5f)return 56;
        return 0;
    }

    void Trunk()
    {
        for(int y=(int)joints[14].y-11;y<Min(fit.top,joints[5].y+7);y++)
        {
            int sy=fit.FromY(y);
            float h=(sy+.5f)/height;
            float pelvis=Belly(h,92,17),chest=Belly(h,137,24);
            float neck=InverseLerp(145,157,h);
            float w=Lerp(17.8f+pelvis*(3.7f+Clamp(look.hips,-12,12)*.15f)+
                chest*(look.Woman?3.6f:5.7f)*muscle,7.3f,neck);
            float d=Lerp(14.5f+2.7f*chest+2.9f*Belly(h,105,19)*fat,7.2f,neck);
            if(h<89){float r=Sqrt(Max(0,1-Sq((89-h)/10.5f)));w*=r;d*=r;}
            float sx=width*fit.Girth(sy),sz=(.1f+.9f*width)*fit.Girth(sy);
            if(w<1 || d<1)continue;
            int range=Min(Width/2,CeilToInt((w+4)*sx));
            int depth=Min(Depth/2,CeilToInt((d+9)*sz));
            for(int x=-range;x<range;x++)
            {
                float u=(x+.5f)/sx,a=Abs(u);
                bool collar=h>140 && h<154 && Abs(a-(h-140)*.67f)<2;
                bool open=h>144+.68f*a;
                bool seam=a<1.6f && h<146;
                float pec=Belly(a,9,10)*Belly(h,look.Woman?132:138,11);
                float fold=Belly(h,106,14)*Sin(h*.72f+.19f*a);
                for(int z=-depth;z<depth;z++)
                {
                    float v=(z+.5f)/sz;
                    float r=d+(v>0?(look.Woman?5:2.4f)*pec:2*Belly(a,11,11)*chest);
                    float margin=(1-Sqrt(Ellipse(u,v,w,r)))*Min(w,r)*Min(sx,sz);
                    bool clothed=h<155 && !(open && v>0) || collar && v>0;
                    float cloth=clothed?1.4f+.55f*fold+(look.top==ResidentLook.Top.Куртка?.85f:0):0;
                    if(clothed && v>0 && (collar||seam))cloth+=1;
                    if(margin< -cloth)continue;
                    int m=Internal((x+.5f)/width,h,(z+.5f)/(.1f+.9f*width));
                    if(m==0)
                    {
                        if(margin<0)
                        {
                            m=h<90?34:h<93?39:Fabric(x,sy,z);
                            if(h>=93 && v>0 && look.top!=ResidentLook.Top.Футболка)
                            {
                                if(collar)m=23;
                                if(seam)m=sy%10<2?50:20;
                                if(h>118 && h<131 && u>6 && u<16 && (h>129 || u<7 || u>15))m=20;
                            }
                        }
                        else if(margin<1.2f)m=1;
                        else if(margin<1.3f+fat*1.72f)m=M.Fat;
                        else if(margin<6.9f*muscle)m=a<1.3f?M.Tendon:M.Muscle;
                        else m=55;
                    }
                    field[Index(x,y,z)]=Label(14,m);
                }
            }
        }
    }

    void Limb(int side,bool arm)
    {
        int upper=(arm?3:1)+(side>0?1:0),lower=upper+(arm?7:5),end=lower+2;
        V a=joints[upper],b=joints[lower],c=joints[end];
        float girth=Girth(arm);
        float stretch=arm?1:1+morph.legs*.001f;
        int cap=CeilToInt((arm?9:6)*girth);
        for(int y=(int)c.y;y<(int)a.y+cap;y++)
        {
            float line=y+.5f;
            bool top=line>b.y;
            float t=top?InverseLerp(a.y,b.y,line):InverseLerp(b.y,c.y,line);
            V mid=top?V.Lerp(a,b,t):V.Lerp(b,c,t);
            float round=line>a.y?Sqrt(Max(.01f,1-Sq((line-a.y)/cap))):1;
            float scale=girth*round*Lerp(1,stretch,Clamp01((line-c.y)/15)*Clamp01((a.y-line)/13));
            var shape=new HumanSection(arm?(top?Segment.UpperArm:Segment.Forearm):
                top?Segment.Thigh:Segment.Shin,t,scale,fat);
            int sy=fit.FromY(y);
            float h=(sy+.5f)/height;
            bool sleeve=arm && h> (look.top==ResidentLook.Top.Куртка?91:look.top==ResidentLook.Top.Рубашка?112:126);
            bool boot=!arm && h<39;
            bool skirt=!arm && look.bottom==ResidentLook.Bottom.Юбка;
            float cloth=arm?(sleeve?(look.top==ResidentLook.Top.Куртка?2.45f:1.55f):0):
                boot?1.95f:skirt && h<62?0:look.bottom==ResidentLook.Bottom.Трико?1.1f:1.65f;
            if(boot && (h>36||h<14))cloth+=1;
            if(!arm && !boot && cloth>0)cloth+=.6f*Sin(h*1.36f)*Belly(h,50,8);
            int reach=CeilToInt(shape.reach+cloth+2);
            for(int x=Max(-Width/2,(int)mid.x-reach);x<Min(Width/2,(int)mid.x+reach);x++)
            for(int z=Max(-Depth/2,(int)mid.z-reach);z<Min(Depth/2,(int)mid.z+reach);z++)
            {
                if(side*x<(side<0?1:0))continue;
                int index=Index(x,y,z),old=field[index]&255;
                float u=side*(x+.5f-mid.x),v=z+.5f-mid.z;
                int m=shape.Sample(u,v,out float edge);
                if(m==0)
                {
                    if(cloth<=0 || edge< -cloth)continue;
                    if(arm)m=h<115 && look.top==ResidentLook.Top.Рубашка?20:Fabric(x,sy,z);
                    else if(boot)m=h>36||h<14?43:41;
                    else m=Abs(v)<1 && u>0?37:h<54 && h>47?33:34;
                }
                if(old!=0 && (OriginalTissue(old) && m!=56 || Organ(old) || Bone(old) ||
                    arm && (field[index]>>8)!=14 || !arm && !top))continue;
                field[index]=Label(top?upper:lower,m);
            }
        }
        if(arm)Hand(end,side,c,girth);
        else Foot(end,side,c);
    }

    void Hand(int part,int side,V wrist,float scale)
    {
        for(int y=(int)wrist.y-23;y<(int)wrist.y;y++)
        {
            float dist=(wrist.y-y-.5f)/height;
            var palm=new HumanSection(Segment.Palm,dist/9,scale);
            for(int x=(int)wrist.x-10;x<=(int)wrist.x+10;x++)
            for(int z=(int)wrist.z-12;z<=(int)wrist.z+12;z++)
            {
                float u=side*(x+.5f-wrist.x),v=z+.5f-wrist.z;
                int m=dist<=9?palm.Sample(v,u,out _):0;
                for(int f=0;f<5 && m==0;f++)
                {
                    bool thumb=f==0;
                    float t=(dist-(thumb?4:8))/DigitLength(f,5,true,1);
                    if(t<0 || t>=1)continue;
                    var digit=new HumanSection(Segment.Digit,t,scale);
                    float dx=u-(thumb?-2.8f-t:1.1f-1.6f*t*t)*scale;
                    float dz=v-(thumb?3.4f+1.6f*t:(f-2.5f)*(2.56f+.18f*t))*scale;
                    m=digit.Sample(dx,dz,out _);
                }
                int k=Index(x,y,z);
                if(m!=0 && field[k]==0)field[k]=Label(part,m);
            }
        }
    }

    void Foot(int part,int side,V ankle)
    {
        // A rigid boot follows the foot. The sole and the five toes inside it
        // share the existing ankle joint so locomotion and separation agree.
        int w=CeilToInt(9*width);
        for(int z=(int)ankle.z-9;z<=(int)ankle.z+29;z++)
        {
            float along=(z+.5f-ankle.z)/height;
            if(along< -6 || along>23.5f)continue;
            var foot=new HumanSection(Segment.Foot,along/15,width);
            for(int x=(int)ankle.x-w;x<(int)ankle.x+w;x++)
            {
                float u=side*(x+.5f-ankle.x);
                float arch=Max(0,1-Sq(u/(width*(6.35f+1.2f*Belly(along,15,9)))));
                float top=height*(5.2f+(5.2f+5.9f*Belly(along,1,11))*Sqrt(arch));
                if(arch==0 || Sq(u/(7*width))+Sq((along-Clamp(along,0,17))/6.6f)>1)continue;
                for(int y=0;y<ankle.y && y<top;y++)
                {
                    int mat=y<2?39:y==2?43:along>4 && along<13 && Abs(u)<4 && y>top-2?((z&1)==0?44:40):41;
                    if(y>2 && y<top-1 && along> -4 && along<22 && arch>.15f)
                    {
                        float v=y+.5f-7*height;
                        int tissue=foot.Sample(u,v,out _);
                        if(along>15)
                        {
                            int toe=Clamp(RoundToInt(u/(2.35f*width))+2,0,4);
                            float t=(along-15)/DigitLength(toe,5,false,1);
                            tissue=t<1?new HumanSection(Segment.Digit,t,width).Sample(
                                u-(toe-2)*2.35f*width,v+2*width,out _):0;
                        }
                        if(tissue!=0)mat=tissue;
                        if(Abs(u)<1.9f*width && Abs(along)<2.1f && y>=5*height)mat=56;
                    }
                    field[Index(x,y,z)]=Label(part,mat);
                }
            }
        }
    }
}
