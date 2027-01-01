using System;
using UnityEngine;
using K=GrowthKind;
using M=GrowthBody;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    // Reference spans in lattice cells on the medium build. Use a transverse
    // dimension so that stretching a bone doesn't also inflate its attachments.
    float FitScale(K role)
    {
        V span=target.bounds.size*16;
        float usual=body.human?1:.48f;
        float actual=role switch
        {
            K.Head=>Mathf.Min(span.x/28,span.y/32),
            K.Torso=>Mathf.Min(span.x/48,(body.human?span.y:span.z)/74),
            K.Arm or K.Leg=>Mathf.Min(span.x,span.z)/22,
            K.Forearm or K.Shin=>Mathf.Min(span.x,span.z)/18,
            K.Hand=>Mathf.Min(span.x,span.z)/9,
            K.Foot=>Mathf.Min(span.x,span.z)/14,
            _=>usual
        };
        return Mathf.Lerp(usual,Mathf.Clamp(actual,usual*.62f,usual*1.25f),ev.fit*.01f);
    }

    // Wrap an open arc around the real surface. A cuff keeps clear of the two
    // joints. On a quadruped the long axis of the back runs towards the tail.
    void Mantle(M.Node n,V direction)
    {
        bool limb=LimbPart(Role(body,target));
        V along=limb?(target.axis==V.zero?V.down:target.axis):body.human?V.down:V.back;
        V front=V.ProjectOnPlane(direction,along).normalized;
        if(front==V.zero)front=V.ProjectOnPlane(Math.Abs(along.z)>.9f?V.up:V.forward,along).normalized;
        V side=V.Cross(along,front).normalized;
        V center=target.bounds.center*16;
        float Extent(V axis)=>V.Dot(new V(Math.Abs(axis.x),Math.Abs(axis.y),Math.Abs(axis.z)),target.bounds.extents)*16;
        float length=Extent(along),depth=Extent(front),width=Extent(side);
        if(limb && target.axis!=V.zero)
            length=Mathf.Min(length,V.Distance(target.pivot*16,center));
        float span=length*(limb?.56f:id=="Shell"?.72f:.54f);
        if(ev.length>0)span=Mathf.Min(length*.8f,ev.length*.5f);
        float shift=Mathf.Clamp(V.Dot(origin-center,along),span-length,length-span);
        center+=along*shift;
        V Surface(float u,float v)
        {
            V point=center+along*(v*span)+front*(Mathf.Cos(u)*depth*1.15f)+side*(Mathf.Sin(u)*width*1.15f);
            return Socket(point);
        }
        bool replace=ev.error==GrowthError.Substitute;
        bool fur=id=="Fur" || replace && ev.ForeignTissues && id is "Skin" or "Fold" or "Corn";
        int mat=id switch
        {
            "Ribs" or "Plate"=>replace?ev.ForeignTissues?M.Chitin:M.Horn:M.Bone,
            "Chitin" or "Shell" or "Armadillo"=>replace?M.Bone:M.Chitin,
            "Scales"=>replace?M.Enamel:M.Bone,
            "Corn"=>replace?M.Tendon:M.Horn,
            _=>replace?M.Horn:M.Skin
        };
        n.coating=body.HostTissue(fur?M.Undercoat:mat,recipe.foreign);
        n.armor=id switch
        {
            "Ribs"=>.38f,"Plate"=>.32f,"Chitin"=>.38f,"Scales"=>.22f,
            "Shell"=>.58f,"Armadillo"=>.46f,"Fold" or "Fur"=>0,_=>.12f
        };
        if(id=="Ribs")n.title="Рёберный наруч";
        if(replace && id!="Fur")
        {
            n.title+=" · "+(fur?(body.human?"волосы":"покров"):n.coating switch
            {
                M.Bone=>"кость",M.Chitin=>"хитин",M.Tendon=>"сухожилия",M.Enamel=>"эмаль",_=>"кератин"
            });
            n.armor=fur?.03f:mat==M.Bone?Math.Min(.7f,n.armor+.12f):n.armor*.65f;
        }
        body.status=n.title+" · "+target.title;
        n.pivot=Surface(0,0)/16;
        if(fur)
        {
            // Stagger the roots. A dark undercoat shows through between tufts,
            // with a lighter fringe following the direction of the limb.
            int rows=Mathf.Clamp(Mathf.RoundToInt(span/(3*size)),4,8);
            for(int j=0;j<rows;j++)for(int i=-4;i<=4;i++)
            {
                float u=(i+(j%2)*.5f)*.21f;
                float v=2f*j/(rows-1)-1;
                V root=Surface(u,v);
                V normal=front*Mathf.Cos(u)+side*Mathf.Sin(u);
                float tuft=(ev.length>0?Mathf.Min(ev.length,18):9)+rng.Next(-2,3);
                V tip=root+(along*tuft+normal*(5+rng.Next(3))+side*rng.Next(-2,3))*size;
                int color=j==rows-1 || rng.Next(8)==0?M.GuardHair:rng.Next(4)==0?M.Undercoat:M.Fur;
                Tube(n.id,root,tip,3.8f*size,.75f*size,color,M.Undercoat,j*2,depth:.8f,bend:normal*1.3f*size);
            }
            return;
        }
        bool ribs=id=="Ribs";
        int bands=ribs?Mathf.Clamp(Mathf.RoundToInt(span/2.5f),2,5):
            id is "Scales" or "Shell"?8:id is "Fold" or "Armadillo"?5:6;
        float reach=ribs?2.16f:id=="Shell"?1.38f:limb?1.26f:.87f;
        float radius=ribs?1.7f*size:Mathf.Clamp(span/(bands-1)*(id=="Fold"?.54f:1.28f),.9f,5*size);
        float ridge=id=="Shell"?6:ribs?2.6f:id=="Fold"?3.2f:1.8f;
        V previous=default;
        for(int i=0;i<bands;i++)
        {
            float v=2f*i/(bands-1)-1;
            V basePoint=Surface(0,v);
            V crest=basePoint+front*ridge*size;
            int start=i*3;
            Tube(n.id,basePoint,crest,radius,radius,mat,0,start);
            if(i>0 && (ribs || id=="Shell"))
                Tube(n.id,previous,crest,radius*1.4f,radius*1.25f,mat,0,start);
            previous=crest;
            for(int s=-1;s<=1;s+=2)
            {
                int t=start+1;
                V a=crest;
                for(int j=1;j<=4;j++)
                {
                    float f=j*.25f,u=s*reach*f*(1-.18f*v*v);
                    V normal=front*Mathf.Cos(u)+side*Mathf.Sin(u);
                    V b=Surface(u,v)+normal*ridge*size*(1-.68f*f)+along*(size*Mathf.Sin(f*Mathf.PI)*1.5f);
                    t=Tube(n.id,a,b,radius*(1.15f-.4f*f),j==4?.7f:radius,mat,0,t,
                        ribs?1:.68f,bend:normal*size*.7f);
                    a=b;
                }
            }
        }
    }
}
