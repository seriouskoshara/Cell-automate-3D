using System.Collections.Generic;
using UnityEngine;
using K=GrowthKind;
using V=UnityEngine.Vector3;

// One clock in unscaled seconds drives the replay, performance, lens and sound.
// Site and facial landmarks are in the same rest space as the resident shell.
internal sealed class GrowthScene
{
    internal enum Reaction { Recoil, Fold, Arch }
    internal readonly Reaction reaction;
    internal const float FaceCut=.48f, SiteCut=1.48f, Tear=1.77f, Sprout=2.14f,
        Formed=3.38f, Separate=3.92f, End=4.62f, TwinEnd=6.17f;
    internal readonly int host,side;
    internal readonly bool inside,repair,split,giant;
    readonly float startSize;
    internal readonly V site,normal;
    internal readonly float radius,variation;
    readonly Vector4 eyes;
    readonly float mouth,headPivot;
    readonly bool coveredMouth;
    readonly int firstNew,arm,visibleOrgan,regrownLeg;
    internal float Duration=>split?TwinEnd:End;
    internal float time {get; private set;}
    internal float wound {get; private set;}
    internal float growth {get; private set;}
    internal float recovery {get; private set;}
    readonly float span,waist,halfHeight;
    readonly bool regrow,divisionOnly,failed;
    float age=>time-Separate;
    float spread=>Ease(Separate,Separate+1.48f);
    float snap=>Beat(Separate+.97f,Separate+1.24f,Separate+1.77f);
    float strain=>Beat(Formed,Separate+.18f,Separate+1.2f);
    internal string DivisionLabel=>age<0?"МИТОЗ   /   СЖАТИЕ":age<1?"МИТОЗ   /   РАЗДЕЛЕНИЕ":
        age<1.38f?"МИТОЗ   /   РАЗРЫВ":"МИТОЗ   /   ОПОРА";
    float flinch,brace,pain,gasp,shake,motionTime;

    internal GrowthScene(GrowthBody before,GrowthBody after,GrowthEvent signal)
    {
        firstNew=before.next;
        failed=signal.failed;
        giant=signal.recipe=="Giant" && !failed;
        if(giant)startSize=before.SizeFactor/after.SizeFactor;
        divisionOnly=signal.Rule.kind==K.Divide;
        regrow=signal.Rule.kind==K.Regrow;
        if(signal.divided)
        {
            var torso=after.nodes[after.human?14:AnimalModel.Body].bounds;
            waist=torso.center.y;
            halfHeight=Mathf.Max(.5f,torso.extents.y);
            foreach(var n in after.nodes.Values)if(n.present && n.volume>0)
                span=Mathf.Max(span,Mathf.Abs(n.bounds.center.x)+n.bounds.extents.x);
            span=Mathf.Max(1,span)*1.42f;
        }
        if(before.nodes.TryGetValue(5,out var head))headPivot=head.pivot.y;
        inside=signal.Rule.kind==K.Organ;
        repair=signal.Rule.kind==K.Repair || failed;
        split=signal.divided;
        variation=(GrowthCatalog.Seed(signal.seed,signal.actor,signal.cycle,34)&255)/255f;
        reaction=(Reaction)(((uint)GrowthCatalog.Seed(signal.seed,signal.actor,0,35)+(uint)signal.cycle)%3);
        int target=signal.anchor>0?signal.anchor:signal.part;
        if(!before.nodes.TryGetValue(target,out var part))part=before.nodes[before.human?14:AnimalModel.Body];
        V at=part.bounds.center;
        if(!part.present)
        {
            at=part.pivot;
            if(before.nodes.TryGetValue(part.parent,out var parent))part=parent;
        }
        else if(after.roots.Count>0)at=after.roots[0];
        else if(after.nodes.TryGetValue(firstNew,out var bud))at=bud.pivot;
        host=part.id;
        int limb=regrow && after.Usable(signal.part)?signal.part:host;
        arm=after.Linked(limb,3)?-1:after.Linked(limb,4)?1:0;
        if(regrow && after.human)regrownLeg=after.Linked(limb,1)?1:after.Linked(limb,2)?2:0;
        visibleOrgan=signal.recipe switch{"Pulse"=>20,"Breathe"=>18,_=>-1};
        side=Mathf.Abs(at.x)>.12f?(int)Mathf.Sign(at.x):variation<.5f?-1:1;
        V ext=part.bounds.extents;
        radius=inside?.92f:Mathf.Clamp(Mathf.Min(ext.x,ext.z)*.82f,.34f,.74f);
        // Close-ups of internal changes look through an aperture in the outer shell.
        // For a stretch or a repair there may be no new joint or tube at all.
        V radial=at-part.bounds.center;
        V axis=new(radial.x/Mathf.Max(.01f,ext.x*ext.x),radial.y/Mathf.Max(.01f,ext.y*ext.y),
            radial.z/Mathf.Max(.01f,ext.z*ext.z));
        if(inside || axis.sqrMagnitude<.01f)axis=V.forward;
        normal=axis.normalized;
        site=at;

        Bounds eyeLine=default;
        float lipTop=0,lipFront=float.NegativeInfinity,lipLeft=0,lipRight=0,front=float.NegativeInfinity;
        foreach(var b in before.blocks)
        {
            // The beard layers also use the eye white (9) for exposed teeth.
            // Only the pupils reliably describe the line and height of the lids.
            if(b.partId==5 && b.materialId is 10 or 11)
            {
                if(eyeLine.size==V.zero)eyeLine=b.Box;
                else eyeLine.Encapsulate(b.Box);
            }
            if(b.partId==5 && b.materialId==8)
            {
                // A full beard leaves only the two centre lip cells exposed.
                // Buried cells behind the hair must not widen the opening.
                lipTop=Mathf.Max(lipTop,b.min.y+b.Size);
                float depth=b.min.z+b.Size;
                if(depth>lipFront)
                {
                    lipFront=depth;lipLeft=b.min.x;lipRight=b.min.x+b.Size;
                }
                else if(depth==lipFront)
                {
                    lipLeft=Mathf.Min(lipLeft,b.min.x);lipRight=Mathf.Max(lipRight,b.min.x+b.Size);
                }
            }
            if(!inside && b.partId==host && radial.sqrMagnitude<.001f)
            {
                var box=b.Box;
                float z=box.max.z;
                if(z>front && Mathf.Abs(box.center.x-at.x)<.12f && Mathf.Abs(box.center.y-at.y)<.12f)
                {front=z;site=new V(at.x,at.y,z);}
            }
        }
        if(eyeLine.size!=V.zero)
        {
            eyes=new Vector4(eyeLine.extents.x,eyeLine.center.y,eyeLine.max.z,eyeLine.extents.y);
            mouth=lipTop>0?lipTop:eyes.y-.70f;
            coveredMouth=lipRight-lipLeft<=2f/16;
        }
    }

    float Ease(float from,float to)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(from,to,time));
    float Beat(float begin,float peak,float end)=>Ease(begin,peak)*(1-Ease(peak,end));

    internal void Sample(float t,float held=0)
    {
        time=t;
        motionTime=t+held;
        gasp=Beat(.19f,.72f,1.31f);
        brace=Ease(.08f,1.08f)*(1-.83f*Ease(2.86f,4.52f));
        flinch=Beat(Tear-.03f,Tear+.065f,2.1f)+.53f*Beat(2.34f,2.45f,2.81f)+.27f*Beat(2.85f,2.94f,3.21f);
        pain=Ease(.94f,1.27f)*(1-Ease(2.45f,4.4f));
        shake=(Mathf.Sin(motionTime*39)+.46f*Mathf.Sin(motionTime*67+variation*6))*(.36f*pain+flinch);
        wound=divisionOnly || failed || giant?0:repair?Ease(FaceCut,SiteCut)*(1-Ease(SiteCut,Formed)):
            Ease(Tear-.04f,Tear+.28f)*(1-Ease(inside?3.32f:2.68f,3.87f));
        growth=Ease(Sprout,Formed);
        recovery=Ease(3.08f,Separate);
        if(split)
        {
            pain=Mathf.Max(pain,strain*.86f);
            gasp=Mathf.Max(gasp,snap);
            flinch+=snap*.83f;
        }
    }

    internal int Frame(int count)
    {
        if(time<Sprout)return 0;
        // The first visible section always follows the tear, even for one-tick signals.
        return Mathf.Min(count-1,1+Mathf.FloorToInt(growth*(count-1)));
    }

    internal Matrix4x4 Pose(Dictionary<int,V> angles,GrowthBody body,int twin)
    {
        if(split && (time>=Separate || !body.human))return DivisionPose(angles,body,twin);
        if(giant && !body.human)return Matrix4x4.Rotate(Quaternion.Euler(6,123,0));
        float s=side;
        float breath=Mathf.Sin(motionTime*4.6f+variation)*1.3f;
        float fold=reaction==Reaction.Fold?brace:0;
        float arch=reaction==Reaction.Arch?brace:0;
        float sink=Beat(.3f,1.35f,3.8f);
        float bend=brace*(16+variation*10)-flinch*21+recovery*9+breath;
        bend+=fold*(17+flinch*12)-arch*37;
        angles[14]=new V(bend, s*(-11*brace+flinch*13+3*recovery+17*fold-9*arch),
            s*(brace*10-16*flinch+shake-4*recovery+fold*9-arch*19));
        angles[5]=new V(-bend*.65f-11*gasp+13*brace-24*flinch+2*shake+11*recovery,
            s*(gasp*8+brace*14-21*flinch+13*recovery-19*fold),s*(-gasp*7+pain*8+flinch*11+shake*2-17*arch));
        float knee=4+brace*25+flinch*9+recovery*7+sink*(14*fold-11*arch);
        for(int i=0;i<2;i++)
        {
            int sign=i*2-1;
            bool hurt=sign==s;
            float lift=hurt?brace*29+32*flinch:brace*14+flinch*12;
            angles[3+i]=new V(-bend*.7f-lift-4-recovery*8,sign*(hurt?9:-18)*brace,
                sign*(6+lift*.72f+shake*2+recovery*5));
            angles[10+i]=new V(-9-brace*(hurt?32:78)+flinch*23+breath*1.7f,sign*-17*brace,0);
            angles[12+i]=new V(6+brace*17+shake*6,0,sign*(flinch*24-8*pain));
            // Fold one forearm across the ribs or fling both arms back.
            // Preserve a clear line of sight to the affected forearm below.
            if(!hurt && fold>0)
            {
                // Bring the elbow in front of the ribs before swinging the
                // wrist inwards. Drop the hand as the camera cuts to the site.
                float reach=fold*Ease(.24f,.83f);
                float release=Ease(1.42f,1.76f);
                angles[3+i]=V.Lerp(angles[3+i],new V(-57+19*release,sign*4,sign*(8+19*release)),reach);
                angles[10+i]=V.Lerp(angles[10+i],new V(-54+24*release,-sign*(87-52*release),-sign*15),reach);
                angles[12+i]=V.Lerp(angles[12+i],new V(-8,0,-sign*10),reach);
            }
            angles[3+i]+=new V(37,sign*21,sign*(hurt?19:45))*arch;
            angles[10+i]+=new V(hurt?18:57,sign*21,0)*arch;
            angles[12+i]+=new V(-34,0,sign*26)*arch;
            if(hurt && host==14 && !inside)
            {
                angles[3+i]+=new V(-15,0,sign*26)*recovery;
                angles[10+i]+=new V(-38,0,0)*recovery;
            }
            if(sign==arm)
            {
                // Expose the injured forearm instead of folding it under the upper arm.
                angles[3+i]=new V(-bend-13*brace,sign*8*brace,sign*(8+34*brace+flinch*9+recovery*16));
                angles[10+i]=new V(-11-10*brace+7*flinch,0,0);
            }
            angles[1+i]=new V(-knee,0,0);
            angles[6+i]=new V(2*knee,0,0);
            angles[8+i]=new V(-knee,0,0);
        }
        if(regrow && arm!=0)
        {
            // After the new hand forms, try the elbow, then turn the wrist.
            int i=arm<0?0:1;
            angles[3+i]+=new V(-28,0,arm*16)*recovery;
            angles[10+i]+=new V(-52,arm*24,0)*Beat(Formed,3.98f,End);
            angles[12+i]+=new V(22,-arm*48,0)*Beat(3.77f,4.23f,End);
        }
        float gather=split?Ease(Formed,Separate):0;
        if(gather>0)
        {
            knee=Mathf.Lerp(knee,32,gather);
            Gather(angles,knee,gather);
        }
        var lower=Plant(body,angles,knee);
        if(regrownLeg!=0 && !split)
        {
            float lift=Beat(Formed,3.98f,End);
            angles[regrownLeg]+=V.left*(44*lift);
            angles[regrownLeg+5]+=V.right*(66*lift);
            angles[regrownLeg+7]+=V.left*(22*lift);
            angles[14]+=V.forward*((regrownLeg==1?-1:1)*9*lift);
        }
        Quaternion rotation;
        if(time<SiteCut)
            rotation=Quaternion.Euler(time<FaceCut?6:-4,180-s*(23-16*Ease(0,SiteCut)),s*3*gasp);
        else
        {
            V outward=normal;
            for(int id=host;id>0 && body.nodes.TryGetValue(id,out var node);id=node.parent)
                if(angles.TryGetValue(id,out var a))outward=Quaternion.Euler(a)*outward;
            if(arm!=0)outward.x+=arm*.32f;
            if(outward.x*outward.x+outward.z*outward.z<.09f)outward.z+=.42f;
            float arc=inside?4:14;
            var detail=Quaternion.Euler(inside?0:4,s*arc*(1-2*Ease(SiteCut,Formed)),s*(-7+shake*2))*
                Quaternion.Inverse(Quaternion.LookRotation(-outward));
            var reveal=Quaternion.Euler(3,180-s*(32-16*Ease(Separate,Duration)),0);
            if(normal.z<-.38f && !split)reveal=Quaternion.Euler(5,s*39,0);
            rotation=Quaternion.Slerp(detail,reveal,recovery);
        }
        if(gather>0)rotation=Quaternion.Slerp(rotation,Quaternion.Euler(3,180,0),gather);
        if(giant)rotation=Quaternion.Euler(3,180-s*(19-10*growth),0);
        return Matrix4x4.Rotate(rotation)*Matrix4x4.Translate(lower);
    }

    static V Plant(GrowthBody body,Dictionary<int,V> angles,float knee)
    {
        // Keep the planted ankle fixed while the hips drop.
        int leg=body.Usable(8)?1:2;
        V lower=V.zero;
        if(body.nodes.TryGetValue(leg,out var hip) && body.nodes.TryGetValue(leg+5,out var joint) &&
            body.nodes.TryGetValue(leg+7,out var foot))
        {
            lower=foot.pivot-hip.pivot-Quaternion.Euler(angles[leg])*(joint.pivot-hip.pivot)
                -Quaternion.Euler(knee,0,0)*(foot.pivot-joint.pivot);
        }
        return lower;
    }

    static void Gather(Dictionary<int,V> angles,float knee,float weight)
    {
        void Set(int id,V value)=>angles[id]=angles.TryGetValue(id,out var a)?V.Lerp(a,value,weight):value;
        Set(14,new V(29,0,0));Set(5,new V(14,0,0));
        for(int i=0;i<2;i++)
        {
            int s=2*i-1;
            Set(3+i,new V(-36,-s*19,s*19));Set(10+i,new V(-79,-s*32,0));
            Set(12+i,new V(18,0,-s*26));
            angles[1+i]=new V(-knee,0,0);angles[6+i]=new V(2*knee,0,0);angles[8+i]=new V(-knee,0,0);
        }
    }

    Matrix4x4 DivisionPose(Dictionary<int,V> angles,GrowthBody body,int twin)
    {
        float delay=twin<0?.15f:0;
        float unfold=Ease(Separate+.1f,Separate+1.15f);
        float catchWeight=Beat(Separate+1.19f+delay,Separate+1.52f+delay,Separate+2.19f);
        float look=Ease(Separate+1.44f+delay,TwinEnd);
        float x=twin*span*(spread+.105f*snap-.04f*catchWeight);
        V lower=default;
        if(body.human)
        {
            float knee=32-23*unfold+19*catchWeight-5*snap;
            Gather(angles,knee,1);
            angles[14]+=new V(-24*unfold-14*snap+22*catchWeight,twin*(14*unfold-21*look),
                twin*(14*snap-8*catchWeight));
            angles[5]+=new V(-17*unfold-19*snap+8*catchWeight,twin*(32*look+9*snap),-twin*11*snap);
            for(int i=0;i<2;i++)
            {
                int s=i*2-1;
                bool inner=s==twin;
                float free=inner?Ease(Separate+.72f,Separate+1.47f+delay):unfold;
                angles[3+i]+=new V(28*free-32*catchWeight,s*21*free,s*((inner?25:51)*snap-9*free));
                angles[10+i]+=new V(54*free+17*snap-30*catchWeight,s*31*free,0);
                angles[12+i]+=new V(-17*free,s*24*snap,s*22*free);
            }
            lower=Plant(body,angles,knee);
        }
        else
        {
            angles[AnimalModel.Neck]=new V(19*strain-15*snap,-twin*18*look,0);
            angles[AnimalModel.Head]=new V(9*strain-8*snap,-twin*21*look,twin*12*catchWeight);
            angles[AnimalModel.Tail]=new V(26*strain,-twin*37*snap,0);
        }
        return Matrix4x4.TRS(V.right*x,Quaternion.Euler(3,180+twin*12*look,0),V.one)*
            Matrix4x4.Translate(lower);
    }

    // Fit the completed silhouette once in relative units. Keep the lowest
    // point planted as it grows without changing model-space picking or depth.
    internal static Bounds GrowthFrame(Bounds full,float fraction)
    {
        var size=full.size;
        size.x/=fraction;
        size.y/=fraction;
        return new Bounds(full.center+V.up*((size.y-full.size.y)*.5f),size);
    }

    internal Bounds FrameBounds(Bounds full,Dictionary<int,Matrix4x4> pose,GrowthBody body,float aspect)
    {
        if(giant)return GrowthFrame(full,Mathf.Lerp(startSize,1,growth));
        float zoom=Mathf.Max(full.extents.y,full.extents.x/aspect);
        V center=full.center;
        if(divisionOnly && time>=Formed)return full;
        if(time<SiteCut && pose.TryGetValue(5,out var head))
        {
            V face=body.nodes[5].bounds.center;
            if(eyes.w>0)face.y=eyes.y-.24f;
            center=head.MultiplyPoint3x4(face);
            if(time<FaceCut){center.y-=1.52f;zoom=Mathf.Lerp(3.8f,3.27f,Ease(0,FaceCut));}
            else
            {
                // Open the tight shot just before the cut so the viewer
                // can read the direction of the approaching contraction.
                float pull=Ease(1.13f,SiteCut);
                center.y-=pull*1.35f;
                zoom=Mathf.Lerp(Mathf.Lerp(1.62f,1.22f,Ease(FaceCut,1.13f)),3.52f,pull);
            }
        }
        else if(time>=SiteCut && pose.TryGetValue(host,out var part))
        {
            V point=part.MultiplyPoint3x4(site);
            float focus=(inside?1.32f:Mathf.Max(1.04f,radius*1.95f))+.21f*(1-Ease(SiteCut,Tear))-.09f*flinch;
            // Keep the growing end in frame without re-centring on every voxel step.
            var detail=new Bounds(point,V.zero);
            foreach(var n in body.nodes.Values)
                if(n.id>=firstNew && n.present && n.volume>0 && pose.TryGetValue(n.id,out var m))
                    detail.Encapsulate(TissueBody.Enclose(m,n.bounds));
            float extent=Mathf.Max(detail.extents.y,detail.extents.x/aspect);
            focus=Mathf.Max(focus+growth*.64f,extent+.32f);
            point=V.Lerp(point,detail.center,Mathf.Clamp01(extent/focus*1.4f));
            point+=new V(.028f*shake,.04f*flinch,0);
            center=V.Lerp(point,center,recovery);
            zoom=Mathf.Lerp(focus,zoom,recovery);
        }
        center.z=full.center.z;
        return new Bounds(center,new V(0,2*zoom,full.size.z+2));
    }

    internal void Light(Material material,GrowthBody body,int twin=0)
    {
        if(!material)return;
        material.SetVector("_Division",new Vector4(twin,spread,waist,halfHeight));
        material.SetFloat("_Strain",strain*(split?1:0));
        material.SetFloat("_Release",Ease(Separate+.95f,Separate+1.21f));
        var line=eyes;
        if(body.nodes.TryGetValue(5,out var head))line.y+=head.pivot.y-headPivot;
        material.SetVector("_Eyes",line);
        material.SetFloat("_CoveredMouth",coveredMouth?1:0);
        material.SetVector("_Expression",new Vector4(gasp,pain,Mathf.Clamp01(.54f*gasp+.89f*pain+.14f*shake),mouth+line.y-eyes.y));
        material.SetVector("_Site",new Vector4(site.x,site.y,site.z,radius));
        material.SetVector("_Outward",new Vector4(normal.x,normal.y,normal.z,host));
        material.SetVector("_Trauma",new Vector4(wound,flinch,inside?1:0,firstNew));
        material.SetFloat("_Growth",growth*(1-recovery));
        material.SetFloat("_VisibleOrgan",visibleOrgan);
        material.SetInt("_Cull",inside && wound>0?0:2);
    }
}
