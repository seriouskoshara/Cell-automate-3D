using UnityEngine;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthMotor
{
    internal int supportHand;
    internal bool canReload,braced;
    internal float supportQuality;

    internal void Support(GrowthBody body,TissueBody tissue=null)
    {
        foreach(var n in body.nodes.Values)
        {
            if(n.id==hand || !n.hand || !body.Usable(n.id) || body.Linked(n.id,hand) || body.Linked(hand,n.id))continue;
            if(tissue!=null && !tissue.CanHold(n.id))continue;
            float q=n.control*(1-n.injury);
            var p=n;
            while(p.parent>0 && p.parent!=14 && body.nodes.TryGetValue(p.parent,out p))
                q=Mathf.Min(q,p.control*(1-p.injury));
            if(q>supportQuality){supportHand=n.id;supportQuality=q;}
        }
        canReload=canFire && supportQuality>=.42f;
        braced=canFire && hand==13 && supportHand==12;
    }
}

public sealed partial class WeaponMount
{
    // Solve against the transforms of this mounted item. No cached distance
    // from a standard humanoid model survives a change of weapon or skeleton.
    internal bool FitGrowth(Vector3 direction,bool insert)
    {
        if(!actor || actor.growthMotor==null)return true;
        var motor=actor.growthMotor;var body=actor.growthBody;
        if(!motor.canFire || !Ready || body==null)return false;
        if(motor.hand==13 && motor.supportHand==12 && motor.angle<1 &&
            !body.nodes[13].borrowed && !body.nodes[12].borrowed)return true;
        var frame=actor.Frame(host);
        var stock=actor.Frame(butt);
        float unit=actor.ModelUnit;
        if(!frame || unit<=0 || !actor.Surfaces.TryGetValue(14,out var chest) || !chest)return false;
        var torso=body.nodes[14].bounds;
        V anchor=chest.transform.TransformPoint(torso.center+
            V.up*torso.extents.y*.63f+V.right*torso.extents.x*(body.nodes[motor.hand].side<0?-.58f:.58f));
        V aim=direction.sqrMagnitude>.0001f?direction.normalized:actor.transform.forward;
        void Align()
        {
            V barrel=(Left.forward+Right.forward)*.5f;
            if(barrel.sqrMagnitude>.0001f)frame.rotation=Quaternion.FromToRotation(barrel,aim)*frame.rotation;
        }
        Align();
        var aligned=frame.rotation;
        V desired=stock?anchor+(Handle.position-stock.position):anchor+aim*(2*unit);
        var primary=body.nodes[motor.hand];
        float error=Reach(primary,frame,Vector3.zero,desired,false);
        frame.rotation=aligned;
        float shoulder=stock?V.Distance(stock.position,anchor)/unit:error;
        motor.braced=shoulder<.95f;
        if(error>1.3f || shoulder>1.6f)
        {
            motor.reason=$"До упора приклада {shoulder*unit:0.00} м";return false;
        }
        bool stable=false;
        if(motor.supportHand!=0 && motor.supportQuality>=.42f)
        {
            var n=body.nodes[motor.supportHand];
            var front=actor.Frame(Model.attachments.Find(p=>p.key=="front"));
            V goal=insert?Breech(0):front?front.position:V.Lerp(Handle.position,Muzzle(0),.42f);
            var support=actor.Joint(n.id);
            V palm=n.bounds.center-n.pivot;
            float miss=Reach(n,support,palm,goal,true);
            // When reloading there is some travel at the stock. Fit both
            // hands to the same weapon and recheck the original tolerances.
            if(insert && miss>=1 && primary.id>=32 && n.id>=32)
            {
                var correction=V.ClampMagnitude(support.TransformPoint(palm)-goal,.9f*unit);
                error=Reach(primary,frame,V.zero,desired+correction,false);
                frame.rotation=aligned;
                shoulder=stock?V.Distance(stock.position,anchor)/unit:error;
                motor.braced=shoulder<.95f;
                if(error>1.3f || shoulder>1.6f)
                {
                    motor.canReload=false;motor.reason="Не удержать приклад при перезарядке";return false;
                }
                miss=Reach(n,support,palm,Breech(0),true);
            }
            stable=miss<1;
            motor.canReload=stable;
            if(insert && !stable)
            {
                motor.reason=$"До патронника осталось {miss*unit:0.00} м";
                return false;
            }
        }
        else motor.canReload=false;
        if(insert && !motor.canReload){motor.reason="Не дотянуться до патронника";return false;}
        if(!stable && (!motor.braced || motor.gripQuality<.82f))
        {motor.reason="Не хватает опоры под цевьём";return false;}
        motor.reason=insert?"Патронник доступен":stable?"Приклад и цевьё на опоре":"Упор прикладом • одна кисть";
        return true;

        float Reach(GrowthBody.Node end,Transform point,V local,V goal,bool secondary)
        {
            // In a side-grown arm the elbow hinge is not parallel to the
            // model's X axis. Solve in the actual shoulder / wrist plane.
            if(end.id>=32 && body.nodes.TryGetValue(end.parent,out var lower) &&
                lower.kind==GrowthKind.Forearm && body.nodes.TryGetValue(lower.parent,out var upper) &&
                upper.kind==GrowthKind.Arm && (!secondary || !body.Linked(motor.hand,upper.id)))
            {
                var shoulderJoint=actor.Joint(upper.id);
                var elbow=actor.Joint(lower.id);
                var hand=actor.Joint(end.id);
                shoulderJoint.localRotation=elbow.localRotation=hand.localRotation=Quaternion.identity;
                V root=shoulderJoint.position;
                float a=V.Distance(root,elbow.position),b=V.Distance(elbow.position,point.TransformPoint(local));
                float bend=Mathf.Max(Mathf.Abs(lower.low.x),Mathf.Abs(lower.high.x))*Mathf.Deg2Rad;
                float min=Mathf.Sqrt(Mathf.Max(0,a*a+b*b+2*a*b*Mathf.Cos(bend)));
                V axis=(goal-root).normalized;
                float span=Mathf.Clamp((goal-root).magnitude,Mathf.Max(min,.001f),a+b);
                float along=(a*a+span*span-b*b)/(2*span);
                var pole=V.ProjectOnPlane(actor.transform.right*(end.side<0?-1:1)-actor.transform.up*.4f,axis);
                if(pole.sqrMagnitude<.0001f)pole=V.ProjectOnPlane(actor.transform.forward,axis);
                V offset=axis*along+pole.normalized*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
                var turn=Quaternion.FromToRotation(elbow.position-root,offset);
                shoulderJoint.rotation=Quaternion.RotateTowards(Quaternion.identity,turn,150*upper.control)*shoulderJoint.rotation;
                V distal=point.TransformPoint(local)-elbow.position;
                var flex=Quaternion.FromToRotation(distal,goal-elbow.position);
                elbow.rotation=Quaternion.RotateTowards(Quaternion.identity,flex,165*lower.control)*elbow.rotation;
                // The palm centre is offset from the wrist. The trigger hand
                // keeps the barrel aligned, but the support hand can flex at
                // the wrist to reach the breech with its actual contact point.
                if(secondary)
                {
                    V palm=point.TransformPoint(local)-hand.position;
                    V towards=goal-hand.position;
                    if(palm.sqrMagnitude>1e-8f && towards.sqrMagnitude>1e-8f)
                    {
                        float before=(palm-towards).sqrMagnitude;
                        hand.rotation=Quaternion.FromToRotation(palm,towards)*hand.rotation;
                        V angles=hand.localEulerAngles;
                        for(int k=0;k<3;k++)angles[k]=Mathf.Clamp(Mathf.DeltaAngle(0,angles[k]),end.low[k],end.high[k]);
                        hand.localRotation=Quaternion.Slerp(Quaternion.identity,Quaternion.Euler(angles),end.control);
                        if((point.TransformPoint(local)-goal).sqrMagnitude>before)hand.localRotation=Quaternion.identity;
                    }
                }
                return V.Distance(point.TransformPoint(local),goal)/unit;
            }
            for(int pass=0;pass<9;pass++)
            {
                var joint=end;
                while(joint!=null && joint.parent>0 && joint.id!=14)
                {
                    if(secondary && body.Linked(motor.hand,joint.id))break;
                    var transform=actor.Joint(joint.id);
                    V from=point.TransformPoint(local)-transform.position,to=goal-transform.position;
                    if((from-to).sqrMagnitude<unit*unit*.0025f)return 0;
                    if(from.sqrMagnitude>1e-8f && to.sqrMagnitude>1e-8f)
                    {
                        var turn=Quaternion.RotateTowards(Quaternion.identity,Quaternion.FromToRotation(from,to),32*joint.control);
                        transform.rotation=turn*transform.rotation;
                        var a=transform.localEulerAngles;
                        for(int k=0;k<3;k++)a[k]=Mathf.Clamp(Mathf.DeltaAngle(0,a[k]),joint.low[k],joint.high[k]);
                        transform.localRotation=Quaternion.Euler(a);
                    }
                    if(!body.nodes.TryGetValue(joint.parent,out joint))break;
                }
            }
            return V.Distance(point.TransformPoint(local),goal)/unit;
        }
    }
}
