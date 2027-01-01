using UnityEngine;
using K=GrowthKind;
using V=UnityEngine.Vector3;
using M=GrowthBody;

internal sealed partial class GrowthRun
{
    // The folded length is stored in the skeleton, not in a scaled render
    // mesh. Independent hips let the motor unload one leg without losing
    // every contact on that side. The sole stays on the native ground plane.
    void SupportLegs()
    {
        bool vault=id=="VaultLegs";
        float s=Mathf.Min(1,FitScale(K.Torso));
        int rows=vault?1:2;
        var box=target.bounds;
        int roots=0;
        foreach(var n in body.nodes.Values)
            if(n.present && n.parent==target.id && n.program==id)roots++;
        int band=(roots/(rows*2)+ev.siteAttempt)%3;
        for(int row=0;row<rows;row++)
        for(int side=-1;side<=1;side+=2)
        {
            int facing=row==0?-1:1;
            // Stagger the sockets so the rear stilts clear the spring muscles
            // even when both mutations are present on a narrow torso.
            float height=vault?(body.human?-.57f:-.35f):.02f;
            V seat=new V(side*.73f,height+.26f*band,facing*.88f);
            V hip=Socket((box.center+V.Scale(box.extents,seat))*16+new V(ev.offsetX,ev.offsetY,0));
            // Fold the huge spring backwards. The hard stilts cant outwards,
            // each diagonal pair carrying the weight while the other steps.
            V knee=new V(side*(vault?56:77)*s,hip.y*(vault?.73f:.78f),
                facing*((vault?62:37)+6*band)*s);
            V ankle=new V(side*(vault?45:62)*s,(vault?8:6)*s,
                (vault?-15:facing*38)*s);
            float width=s*(ev.error==GrowthError.Dwarf?.75f:1);
            if(vault)
            {
                // Reserve enough lattice cells for both soles on lengthened
                // bodies. The shank uses about a third of the thigh's section.
                float span=V.Distance(hip,knee)+.35f*V.Distance(knee,ankle);
                width=Mathf.Min(width,Mathf.Sqrt(92/span));
            }
            var thigh=New(target.id,hip,vault?"Пружинное бедро":"Костяная распорка",K.Leg);
            thigh.axis=(knee-hip).normalized;
            var shin=New(thigh.id,knee,vault?"Сгибатель":"Ходуля",K.Shin);
            shin.axis=(ankle-knee).normalized;
            var foot=New(shin.id,ankle,vault?"Толчковая стопа":"Раздвоенное копыто",K.Foot);
            foot.foot=true;
            foot.axis=vault?V.forward:new V(.45f*side,0,facing).normalized;
            foot.force=vault?1.38f:1.16f;

            int t;
            if(vault)
            {
                t=Tube(thigh.id,hip,knee,6.4f*width,5.3f*width,M.Muscle,M.Bone,
                    depth:.96f,bulge:5*width);
                V glint=V.ProjectOnPlane(V.right*side,thigh.axis).normalized;
                Tube(thigh.id,hip+glint*5*width,knee+glint*4*width,2.1f*width,1.6f*width,
                    M.Tendon,0,bend:glint*6.2f*width);
                Tube(shin.id,knee,knee+(V.back*9+V.right*side*3)*s,6.4f*width,3.8f*width,
                    M.Chitin,M.Bone,t,bulge:1.55f*width);
                t=Tube(shin.id,knee,ankle,4.5f*width,3.3f*width,M.Tendon,M.Bone,t,bulge:1.4f*width);
            }
            else
            {
                t=Tube(thigh.id,hip,knee,4.4f*width,3*width,M.Raw,M.Bone);
                Tube(shin.id,knee,knee+(V.right*side+V.up)*8*s,4.7f*width,.8f*width,M.Bone,0,t);
                t=Tube(shin.id,knee,ankle,3.3f*width,2.1f*width,M.Bone,M.Marrow,t);
            }
            V pad=ankle+foot.axis*((vault?17:6)*s);
            pad.y=(vault?4:3)*s;
            t=Tube(foot.id,ankle,pad,3.8f*width,(vault?7:5)*width,vault?M.Skin:M.Horn,
                M.Bone,t,.56f);
            V across=V.Cross(foot.axis,V.up);
            for(int toe=-1;toe<=1;toe+=vault?1:2)
            {
                V start=pad+across*(toe*2.7f*width);
                V tip=start+(foot.axis*(vault?13:8)+across*(toe*1.6f))*s;
                tip.y=1.5f*s;
                Tube(foot.id,start,tip,2.8f*width,2*width,M.Horn,M.Bone,t,.63f);
            }
        }
    }
}
