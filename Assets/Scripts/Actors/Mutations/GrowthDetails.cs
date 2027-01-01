using System;
using UnityEngine;
using M=GrowthBody;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    void Sense(M.Node n,V o,V d,V across)
    {
        if(id is "Nose" or "Scent")
        {
            V bulb=o+d*6*size;
            Tube(n.id,Socket(o+V.up*4*size),bulb,2.4f*size,3.2f*size,M.Skin,0);
            for(int s=-1;s<=1;s+=2)
            {
                V rim=bulb+across*(s*2.7f*size);
                V root=Socket(rim-d*6*size);
                int t=Tube(n.id,root,rim,1.9f*size,2.6f*size,M.Skin,0,bulge:size);
                Tube(n.id,rim,rim+(d-V.up)*1.6f*size,1.6f*size,size,M.Clot,0,t);
                if(id!="Scent")continue;
                for(int j=0;j<3;j++)
                    Tube(n.id,root,rim+(across*s*(4+j)+V.up*j*2)*size,1.6f*size,.9f*size,M.Raw,0,j,bend:d*size);
            }
            return;
        }
        if(id=="Antenna")
        {
            for(int s=-1;s<=1;s+=2)
            {
                V root=Socket(o+across*(s*5*size));
                V tip=root+(d*23+across*s*12)*size;
                int t=Tube(n.id,root,tip,1.7f*size,.8f*size,M.Chitin,0,bend:V.up*5*size);
                Tube(n.id,tip,tip+d*3*size,1.6f*size,size,M.Horn,0,t,bulge:size);
            }
            return;
        }
        // Pinna with an outer helix, concha and a front-facing opening.
        float scale=size*(id=="Ears"?1.5f:1);
        V basePoint=o-V.up*4*scale;
        V high=o+(V.up*8+d*5)*scale;
        Tube(n.id,basePoint,high,2*scale,3*scale,M.Skin,0,depth:.55f,bulge:2.4f*scale);
        V bowl=o+(d*4+V.forward*2)*scale;
        Tube(n.id,bowl-V.up*2*scale,bowl+V.up*6*scale,1.55f*scale,2.25f*scale,M.Gum,0,4,bulge:scale);
        for(int s=-1;s<=1;s+=2)
            Tube(n.id,basePoint,high,1.65f*scale,1.8f*scale,M.Skin,0,2,
                bend:(d*(s*4.5f+2)+V.forward*2.6f)*scale);
    }

    void Extremity(M.Node n,V o,V d)
    {
        V across=V.ProjectOnPlane(V.right,d).normalized;
        if(across==V.zero)across=V.forward;
        float width=Mathf.Clamp(target.bounds.extents.x*13,1.5f,8*size);
        if(id=="Callus")
        {
            o=Socket((target.bounds.center-V.up*target.bounds.extents.y)*16+d*width);
            Tube(n.id,o-across*width,o+across*width,2*size,2*size,M.Horn,0,depth:.6f,bulge:1.6f*size);
            n.armor=.16f;return;
        }
        int count=id=="Talon"?3:id=="Claw"?4:5;
        float length=ev.length>0?ev.length:id=="Talon"?13:id=="Nails"?4:9;
        V curl=id=="Talon"?V.down:V.forward;
        for(int i=0;i<count;i++)
        {
            float s=i*2f/(count-1)-1;
            V root=Socket(o+across*s*width);
            V tip=root+(d*(length-1.6f*Math.Abs(s))+across*s*3+curl*(id=="Nails"?0:2))*size;
            if(id=="Membrane")
            {
                Tube(n.id,root,tip,2.2f*size,1.5f*size,91,0,i,.46f);
                continue;
            }
            V bed=root+d*1.6f*size;
            Tube(n.id,root,bed,1.5f*size,1.2f*size,M.Raw,0,i);
            Tube(n.id,bed,tip,1.45f*size,.58f*size,M.Horn,0,i+2,
                id=="Nails"?.52f:1,-curl*length*.18f*size);
        }
    }

    void Reservoir(M.Node n,V root,V d,V x,V y,float radius,int mat)
    {
        float r=radius*size;
        bool pressurized=id is "Gas" or "Air" or "Blast" or "Foam";
        bool electric=id is "Electric" or "Ray";
        bool nozzle=id is "Acid" or "Fire" or "Glue" or "Silk" or "Jet" or "Squid" or "Ink";
        V basePoint=root+d*r*.68f;
        int t=Tube(n.id,root,basePoint,.56f*r,.42f*r,M.Raw,M.Clot);
        V end=basePoint+d*r*(pressurized?1.38f:1.75f)-y*(pressurized?0:.46f*r);
        int finish=Tube(n.id,basePoint,end,.58f*r,.41f*r,mat,0,t,electric?.55f:1,
            -y*.19f*r,true,(pressurized?.81f:.61f)*r);
        if(electric)
        {
            for(int j=0;j<5;j++)
            {
                V p=V.Lerp(basePoint,end,.2f+.14f*j);
                Tube(n.id,p-x*r,p+x*r,r*.18f,r*.18f,j%2==0?M.Bone:M.Muscle,0,t+j,bend:y*r*.53f);
            }
        }
        else for(int s=-1;s<=1;s+=2)
        {
            V bend=(x*s+y*.35f)*r;
            Tube(n.id,root,end,1.3f*size,.85f*size,pressurized?M.Tendon:M.Blood,0,t,bend:bend);
        }
        if(nozzle)
        {
            V outlet=end+(d*(id=="Fire"?1.5f:1)+y*.3f)*r;
            Tube(n.id,end,outlet,r*.51f,r*.35f,id is "Fire" or "Acid"?M.Horn:M.Gum,0,finish,hollow:true);
        }
        else if(id=="OuterGut")
        {
            for(int j=0;j<4;j++)
            {
                V p=end-y*j*r*.65f;
                Tube(n.id,p-x*r,p+x*r,.44f*r,.37f*r,M.Gum,0,finish+j,bend:d*r*.6f);
            }
        }
    }

    void SoftLayer(M.Node n,V o,V d,V across)
    {
        if(id is "Throat" or "Voice")
        {
            V end=o+V.down*(id=="Voice"?5:10)*size;
            Tube(n.id,o,end,3.8f*size,2.8f*size,M.Raw,0,hollow:true);
            for(int i=0;i<3;i++)
            {
                V p=V.Lerp(o,end,(i+1)*.25f);
                Tube(n.id,p,p+V.down*size,4*size,3.8f*size,M.Tendon,0,i*2,hollow:true);
            }
            return;
        }
        if(id=="Fat")
        {
            for(int i=-1;i<=1;i++)
            {
                V root=Socket(o+(across*i*9-V.up*10)*size);
                V end=root+(d*6-V.up*12)*size;
                Tube(n.id,root,end,6*size,4*size,M.Skin,84,i+1,bulge:3.8f*size);
            }
            return;
        }
        if(id=="Gill")
        {
            for(int j=-1;j<=2;j++)
            {
                V root=Socket(o+V.up*(j*3*size));
                Tube(n.id,root-across*5*size,root+across*5*size,1.5f*size,size,M.Gum,0,j+1,
                    bend:(d*5-V.up*2)*size,bulge:size);
            }
            return;
        }
        V axis=target.axis==V.zero?V.down:target.axis;
        float span=Mathf.Min(target.bounds.extents.y*11,21*size);
        V a=Socket(o-axis*span),b=Socket(o+axis*span);
        if(id is "Tendon" or "Web")
        {
            n.force=id=="Tendon"?1.15f:1;
            Tube(n.id,a,b,1.75f*size,size,id=="Web"?91:M.Tendon,0,bend:d*3*size);
            if(id=="Web")for(int j=0;j<9;j++)
            {
                V p=V.Lerp(a,b,j*.125f);
                Tube(n.id,p,p+d*(2+Mathf.Sin(j*.3927f)*9)*size,2*size,1.6f*size,91,0,j,.46f);
            }
            return;
        }
        Tube(n.id,a,b,1.7f*size,size,M.Clot,0,bend:d*2*size);
        for(int j=0;j<6;j++)
        {
            V fork=V.Lerp(a,b,.12f+j*.14f)+d*size;
            V end=Socket(fork+(across*(j%2==0?6:-6)+axis*6)*size);
            Tube(n.id,fork,end,1.2f*size,.65f*size,M.Blood,0,2+j*3,bend:d*2*size);
        }
    }
}
