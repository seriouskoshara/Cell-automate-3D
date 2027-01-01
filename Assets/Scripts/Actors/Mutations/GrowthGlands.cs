using UnityEngine;
using V=UnityEngine.Vector3;
using M=GrowthBody;
using K=GrowthKind;

internal sealed partial class GrowthRun
{
    // Paired front sacs have independent roots, wounds and reservoirs.
    // The smoke hood has one shared sac feeding its dorsal chimneys.
    void SpitGlands()
    {
        int occupied=0;
        foreach(var n in body.nodes.Values)
            if(n.present && n.parent==target.id && n.program==id)occupied++;
        bool fan=id=="SpitFan",hood=id=="SmokeHood";
        int row=(fan?occupied/2:occupied)+ev.siteAttempt;
        float s=FitScale(K.Torso)*(ev.error==GrowthError.Dwarf?.7f:ev.error==GrowthError.Giant?1.28f:1);
        for(int side=fan?-1:0;side<=1;side+=2)
        {
            var seat=new V(side*.91f,hood?.68f:fan?.9f:-.14f,hood?-1:fan?.69f:1);
            if(!body.human)seat=new V(side*.72f,hood?1:.72f,hood?-.22f:.87f);
            seat.y=Mathf.Clamp(seat.y+(row%3)*(hood || fan?-.25f:.28f),-.9f,1);
            V a=Socket((target.bounds.center+V.Scale(target.bounds.extents,seat))*16+
                new V(ev.offsetX,ev.offsetY,0));
            var gland=New(target.id,a,recipe.title,K.Sac);
            gland.capacity=hood?8:fan?6:9;
            gland.fill=gland.capacity;
            if(hood)
            {
                V basePoint=a+(V.back*9+V.up*6)*s;
                int neck=Tube(gland.id,a,basePoint,5*s,8*s,M.Raw,M.Clot);
                for(int j=-2;j<=2;j++)
                {
                    V top=basePoint+new V(9*j,23-Mathf.Abs(j)*3,-8)*s;
                    int t=Tube(gland.id,basePoint,top,5*s,3*s,91,0,neck,hollow:true,bulge:3*s);
                    Tube(gland.id,top,top+new V(2*j,6,0)*s,3*s,5*s,M.Chitin,0,t,hollow:true);
                }
                continue;
            }
            V d=fan?new V(side*1.25f,1.34f,.78f).normalized:
                new V(0,body.human?-.12f:.67f,1).normalized;
            float r=s*(fan?8:11);
            V sac=a+d*(fan?2.45f:1)*r,throat=sac+d*1.6f*r;
            int root=Tube(gland.id,a,sac,.56f*r,.72f*r,M.Raw,M.Clot);
            int tip=Tube(gland.id,sac,throat,.72f*r,.45f*r,fan?M.Raw:M.Clot,0,root,hollow:true,bulge:.54f*r);
            V end=throat+(fan?new V(.55f*side,-.16f,1.7f):new V(0,1.76f,1.18f))*r;
            V curve=(fan?V.up*.55f:V.forward*.68f)*r;
            int lip=Tube(gland.id,throat,end,.48f*r,.35f*r,M.Gum,0,tip,bend:curve,hollow:true);
            V mouth=end+V.forward*.81f*r;
            Tube(gland.id,end,mouth,.35f*r,.66f*r,fan?M.Horn:M.Raw,0,lip,hollow:true);
            for(int j=-1;j<=1;j+=2)
            {
                V radial=fan?V.right*j:V.up*j;
                Tube(gland.id,sac,throat,.16f*r,.11f*r,fan?M.Tendon:M.Blood,0,root,bend:radial*1.25f*r);
                Tube(gland.id,mouth+radial*.5f*r,mouth+(V.forward*.75f+radial*.24f)*r,
                    .19f*r,s,fan?M.Enamel:M.Horn,0,lip+4);
            }
        }
    }
}
