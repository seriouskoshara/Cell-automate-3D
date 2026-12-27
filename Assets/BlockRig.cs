using System;
using System.Collections.Generic;
using UnityEngine;

// All distances here are in model cells. No scene objects or simulation data are accessed by the solver.
[Serializable]
public class BlockRig
{
    [Serializable]
    public struct Chain
    {
        public int upper, middle, end;
        public Chain(int a, int b, int c) { upper=a; middle=b; end=c; }
        public bool Valid(BlockModel model)
        {
            var a=model.GetPart(upper);
            var b=model.GetPart(middle);
            var c=model.GetPart(end);
            return a!=null && b!=null && c!=null && b.parentId==upper && c.parentId==middle &&
                (a.pivot-b.pivot).sqrMagnitude>.000001f && (b.pivot-c.pivot).sqrMagnitude>.000001f;
        }
    }

    public BlockRig Copy() => (BlockRig)MemberwiseClone();
    public bool enabled;
    public int spine, head;
    public Chain leftLeg, rightLeg, leftArm, rightArm;
    public string primary = "Хват", support = "Цевьё";
    public Vector3 hold = new Vector3(.1f,-.65f,1.65f);
    public float stride = 2.6f, lift = .7f, footWeight = 1, handWeight = 1;
    public float breath = 1.5f, sway = 2f, kick = 7, recovery = .16f;
    public float probe = 1.5f;
    public string releaseEvent = "Отпустить", grabEvent = "Взяться";
    public bool IsLeg(int id) => id == leftLeg.upper || id == leftLeg.middle || id == leftLeg.end ||
        id == rightLeg.upper || id == rightLeg.middle || id == rightLeg.end;

    public struct Input
    {
        public float time, phase, speed, pitch, recoil, aim, leftGround, rightGround, releaseWeight;
        public float kickWeight, climb, stepLength, landing, air, rise, reload, insert;
        public float windup, thrust;
        public float stoop, seated, seatHeight, setback;
        public Vector3 dodge, flinch;
        public Vector3 direction;
        public bool grounded, release, weaponHidden;
    }

    public Vector3 Step(Input input, bool left)
    {
        if (!input.grounded) return Vector3.zero;
        float phase = Mathf.Repeat(input.phase + (left ? 0 : .5f),1);
        // The support foot moves backwards at walking speed, the other returns on an arc.
        float t = phase * 2;
        float forward = t < 1 ? .5f-t : Mathf.SmoothStep(-.5f,.5f,t-1);
        float height = t < 1 ? 0 : Mathf.Sin((t-1)*Mathf.PI);
        float length = input.stepLength > 0 ? input.stepLength : stride;
        var step = input.direction * (forward * length);
        // При приставном шаге внутренняя стопа возвращается под бедро,
        // не заходя на место второй. Вперёд и назад сохраняем полный мах.
        if (input.stepLength > 0)
        {
            float outside = (left ? -1 : 1) * Mathf.Abs(input.direction.x) * length * .5f;
            step.x = (step.x + outside) * .58f;
        }
        return (step + Vector3.up*(lift*height)) * input.speed;
    }

    static Vector3 Signed(Vector3 a) => new Vector3(Mathf.DeltaAngle(0,a.x), Mathf.DeltaAngle(0,a.y), Mathf.DeltaAngle(0,a.z));

    static void Set(BlockModel.Part part, Dictionary<int,Vector3> pose, Quaternion local, float weight)
    {
        pose.TryGetValue(part.id,out var from);
        var q = Quaternion.Slerp(Quaternion.Euler(from),local,weight);
        Vector3 a = Signed(q.eulerAngles);
        // The second equivalent Euler representation keeps a bent hinge on its own axis beyond 90°.
        var b = Signed(new Vector3(180-a.x,a.y+180,a.z+180));
        var ca = part.Limit(a);
        var cb = part.Limit(b);
        float da = Quaternion.Angle(q,Quaternion.Euler(ca));
        float db = Quaternion.Angle(q,Quaternion.Euler(cb));
        pose[part.id] = db + .05f < da || (Mathf.Abs(da-db)<.05f && (cb-from).sqrMagnitude < (ca-from).sqrMagnitude) ? cb : ca;
    }

    static void Add(BlockModel m, Dictionary<int,Vector3> pose, int id, Vector3 amount)
    {
        var p=m.GetPart(id);
        if (p==null) return;
        pose.TryGetValue(id,out var value);
        pose[id]=p.Limit(value+amount);
    }

    // Solve the triangle in parent space, then point the end segment independently.
    public static void Solve(BlockModel m, Dictionary<int,Vector3> pose, Chain chain,
        Vector3 target, Vector3 pole, Quaternion orientation, float weight)
    {
        if (weight<=0 || !chain.Valid(m)) return;
        var a=m.GetPart(chain.upper);
        var b=m.GetPart(chain.middle);
        var c=m.GetPart(chain.end);
        var parent=m.JointPose(a.parentId,pose);
        Vector3 ab=b.pivot-a.pivot, bc=c.pivot-b.pivot;
        float l=ab.magnitude, r=bc.magnitude;
        var delta=parent.inverse.MultiplyPoint3x4(target)-a.pivot;
        float d=Mathf.Clamp(delta.magnitude,Mathf.Abs(l-r)+.0001f,l+r);
        Vector3 dir=delta.sqrMagnitude<1e-8f ? ab.normalized : delta.normalized;
        var bend=Vector3.ProjectOnPlane(parent.inverse.MultiplyVector(pole),dir);
        if (bend.sqrMagnitude<1e-6f)
            bend=Vector3.Cross(dir,Mathf.Abs(dir.x)<.9f ? Vector3.right : Vector3.up);
        float x=(l*l-r*r+d*d)/(2*d);
        Vector3 middle=dir*x+bend.normalized*Mathf.Sqrt(Mathf.Max(0,l*l-x*x));
        var upper=Quaternion.FromToRotation(ab,middle);
        var lower=Quaternion.FromToRotation(bc,dir*d-middle);
        Set(a,pose,upper,weight);
        Set(b,pose,Quaternion.Inverse(upper)*lower,weight);
        Set(c,pose,Quaternion.Inverse(m.JointPose(b.id,pose).rotation)*orientation,weight);
    }

    float Drop(BlockModel m, Chain leg, Vector3 offset)
    {
        if (!leg.Valid(m)) return 0;
        var hip=m.GetPart(leg.upper).pivot;
        var knee=m.GetPart(leg.middle).pivot;
        var foot=m.GetPart(leg.end).pivot;
        float reach=Vector3.Distance(hip,knee)+Vector3.Distance(knee,foot);
        Vector3 delta=foot+offset-hip;
        float vertical=Mathf.Sqrt(Mathf.Max(0,reach*reach-delta.x*delta.x-delta.z*delta.z));
        return Mathf.Clamp(delta.y+vertical,-probe,0);
    }

    public float Evaluate(BlockModel m, Dictionary<int,Vector3> pose, Input input)
    {
        if (!enabled) return 0;
        float breathing=Mathf.Sin(input.time*2*Mathf.PI/3.6f)*breath;
        float swing=Mathf.Sin(input.phase*2*Mathf.PI)*sway*input.speed;
        float pitch=Mathf.Lerp(Mathf.Clamp(input.pitch,-75,75)*input.aim,-14,input.reload);
        Add(m,pose,spine,new Vector3(breathing-pitch*.22f-input.recoil*kick*.35f,swing,-swing*.6f));
        Add(m,pose,head,new Vector3(-pitch*.65f-breathing*.5f,0,0));
        float drop=0;
        if (input.grounded && footWeight>0)
        {
            bool l=leftLeg.Valid(m) && !float.IsNaN(input.leftGround);
            bool r=rightLeg.Valid(m) && !float.IsNaN(input.rightGround);
            Vector3 left=l ? Step(input,true)+Vector3.up*input.leftGround : Vector3.zero;
            Vector3 right=r ? Step(input,false)+Vector3.up*input.rightGround : Vector3.zero;
            drop=Mathf.Min(l ? Drop(m,leftLeg,left) : 0,r ? Drop(m,rightLeg,right) : 0)*footWeight;
            // Сгибаем колени при контакте, не сдвигая стопы с опоры.
            if (l || r) drop-=(.58f*input.landing+.75f*input.dodge.magnitude+.3f*input.windup)*footWeight;
            if(input.seated>0 && l && r)
            {
                // Таз опирается на край скамьи, ступни остаются на земле.
                float hip=m.GetPart(leftLeg.upper).pivot.y;
                drop=Mathf.Lerp(drop,input.seatHeight-hip,input.seated);
                left.z+=input.setback;
                right.z+=input.setback;
            }
            if (l) Solve(m,pose,leftLeg,m.GetPart(leftLeg.end).pivot+left-Vector3.up*drop,
                Vector3.forward,Quaternion.identity,footWeight);
            if (r) Solve(m,pose,rightLeg,m.GetPart(rightLeg.end).pivot+right-Vector3.up*drop,
                Vector3.forward,Quaternion.identity,footWeight);
        }
        else if (input.air > 0 && input.climb <= 0)
        {
            float t=input.rise;
            Bend(m,pose,leftLeg,-12-37*t,26+42*t,-12,input.air);
            Bend(m,pose,rightLeg,-20+32*t,25+38*t,-8,input.air);
        }
        if (input.climb > 0) ClimbPose(m,pose,input.climb);
        else
        {
            // Сначала наклон корпуса, затем решение хвата. Прицел остаётся
            // независимым от движения плеч при попадании и уклонении.
            Vector3 lean = (input.dodge*13 + input.flinch*11);
            float forward = lean.z + 24*input.thrust - 14*input.windup +
                (input.stoop+input.seated*13)*(1-input.aim);
            Add(m,pose,spine,new Vector3(forward,0,-lean.x));
            Add(m,pose,head,new Vector3(-forward*.55f,0,lean.x*.5f));
            ApplyHands(m,pose,input,pitch,breathing,swing,forward,lean.x);
            if(input.seated>0 && input.weaponHidden)
            {
                float reach=.5f+.5f*Mathf.Sin(input.time*1.7f);
                Bend(m,pose,rightArm,-35-reach*25,-64+reach*24,0,input.seated);
                Bend(m,pose,leftArm,-32,-65,0,input.seated);
            }
            if (input.weaponHidden && (input.windup>0 || input.thrust>0))
            {
                Add(m,pose,spine,Vector3.up*(36*input.windup-38*input.thrust));
                Bend(m,pose,rightArm,-30,-90,0,input.windup);
                Bend(m,pose,rightArm,-63,-12,0,input.thrust);
                Bend(m,pose,leftArm,-32,-86,0,Mathf.Clamp01(input.windup+input.thrust));
            }
        }
        if (input.kickWeight > 0 && rightLeg.Valid(m))
        {
            float t = input.kickWeight;
            Bend(m,pose,rightLeg,-100,16 + 56 * (1-t),40,t);
        }
        return drop;
    }

    static void Bend(BlockModel m, Dictionary<int,Vector3> pose, Chain limb,
        float upper, float middle, float end, float weight)
    {
        if (!limb.Valid(m)) return;
        Set(m.GetPart(limb.upper),pose,Quaternion.Euler(upper,0,0),weight);
        Set(m.GetPart(limb.middle),pose,Quaternion.Euler(middle,0,0),weight);
        Set(m.GetPart(limb.end),pose,Quaternion.Euler(end,0,0),weight);
    }

    void ClimbPose(BlockModel m, Dictionary<int,Vector3> pose, float t)
    {
        float weight = Mathf.SmoothStep(0,1,Mathf.Min(t/.12f,(1-t)/.25f));
        float pull = Mathf.SmoothStep(0,1,t/.65f);
        var torso = m.GetPart(spine);
        if (torso != null) Set(torso,pose,Quaternion.Euler(32*pull,0,0),weight);
        float shoulder = -145 + 110*pull;
        Bend(m,pose,leftArm,shoulder,-28,0,weight);
        Bend(m,pose,rightArm,shoulder,-28,0,weight);
        Bend(m,pose,leftLeg,-35-80*pull,95,0,weight);
        Bend(m,pose,rightLeg,-10-55*pull,75,0,weight);
    }

    public BlockModel.Attachment MainPoint(BlockModel m)
    {
        if (string.IsNullOrEmpty(primary)) return null;
        foreach (var p in m.attachments)
            if (p.partId==rightArm.end && (p.key==primary || p.name==primary)) return p;
        return null;
    }

    public BlockModel.Attachment SupportPoint(BlockModel weapon)
    {
        if (string.IsNullOrEmpty(support)) return null;
        if (weapon)
            foreach (var p in weapon.attachments)
                if (p.key==support || p.name==support) return p;
        return null;
    }

    static Vector3 Reach(BlockModel m,Dictionary<int,Vector3> pose,Chain arm,Vector3 target)
    {
        var a=m.GetPart(arm.upper);
        var b=m.GetPart(arm.middle);
        var c=m.GetPart(arm.end);
        var origin=m.JointPose(a.parentId,pose).MultiplyPoint3x4(a.pivot);
        float length=Vector3.Distance(a.pivot,b.pivot)+Vector3.Distance(b.pivot,c.pivot);
        return origin+Vector3.ClampMagnitude(target-origin,length*.985f);
    }

    void ApplyHands(BlockModel m, Dictionary<int,Vector3> pose, Input input,float pitch,float breathing,float swing,
        float forward,float side)
    {
        if (!rightArm.Valid(m) || handWeight<=0) return;
        var host=MainPoint(m);
        BlockModel.Attachment grip=null;
        bool equipped=!input.weaponHidden && host!=null && host.Resolve(out grip);
        var butt = equipped && grip != null ? host.mounted.attachments.Find(p => p.key == "butt") : null;
        float weight=handWeight*(equipped ? 1 : input.aim);
        if (weight<=0) return;
        var shoulder=m.GetPart(rightArm.upper);
        float swayWeight = (1-input.aim)*.25f;
        var direction=Quaternion.Euler(-pitch-input.recoil*kick+breathing*swayWeight,
            swing*swayWeight-22*input.reload,-12*input.reload);
        if(equipped && host.mounted && host.mounted.attachments.Exists(p=>p.key=="edge"))
        {
            bool overhead=host.mounted.swingPath==BlockModel.SwingPath.Overhead;
            bool straight=host.mounted.swingPath==BlockModel.SwingPath.Thrust;
            float load=input.windup, hit=input.thrust;
            direction=Quaternion.Euler(12-((overhead?104:24)*load)+12*hit,
                straight?4*load:overhead?12*load:62*load-56*hit,
                overhead?Mathf.Lerp(-22,-90,Mathf.Max(load,hit)):0);
        }
        float relativePitch=0;
        // Share elevation between torso and arms while preserving the barrel direction.
        if (butt != null)
        {
            const float stance = 60;
            var torso = m.GetPart(spine);
            if (torso != null)
            {
                relativePitch=(pitch+input.recoil*kick)*.4f+breathing*.5f
                    +input.speed*input.direction.z*4+input.landing*7+forward;
                var lean = direction*Quaternion.Euler(relativePitch,0,-input.speed*input.direction.x*5-side);
                Set(torso,pose,lean*Quaternion.Euler(0,stance,0),1);
                var neck = m.GetPart(head);
                if (neck != null)
                    Set(neck,pose,Quaternion.Euler(0,-stance,0)*Quaternion.Euler(-relativePitch,0,0),1);
            }
        }
        var chest=shoulder.pivot;
        if (leftArm.Valid(m)) chest=(chest+m.GetPart(leftArm.upper).pivot)*.5f;
        var target=m.JointPose(shoulder.parentId,pose).MultiplyPoint3x4(chest)
            +direction*(hold-Vector3.forward*(kick*.035f*input.recoil));
        var wrist=m.GetPart(rightArm.end);
        var rotation=host==null ? direction : direction*Quaternion.Inverse(Quaternion.Euler(host.euler));
        if (host!=null) target-=rotation*(host.position-wrist.pivot);
        var fore=equipped && leftArm.Valid(m) ? SupportPoint(host.mounted) : null;
        if (butt != null)
        {
            // Anchor the heel of the stock first. A short support arm must never
            // pull the gun back through the torso to reach the fore-end.
            // Slide vertically on the shoulder as the fore-end rises or falls.
            float rise = 1.6f * Mathf.Sin(relativePitch * Mathf.Deg2Rad);
            var seat = shoulder.pivot + new Vector3(-.18f,-.22f-rise,1.58f);
            var heel = m.JointPose(shoulder.parentId,pose).MultiplyPoint3x4(seat);
            var toButt = grip.Rest.inverse.MultiplyPoint3x4(butt.position);
            target = heel - direction * toButt - rotation * (host.position-wrist.pivot);
        }
        else if (fore!=null)
        {
            // Both grips travel together. Project the primary target into the intersection
            // of both arm reach spheres, keeping orientation and grip spacing unchanged.
            var local=(grip==null ? Matrix4x4.identity : grip.Rest.inverse).MultiplyPoint3x4(fore.position);
            var span=direction*local+rotation*(host.position-wrist.pivot);
            for (int i=0;i<8;i++)
            {
                var previous=target;
                target=Reach(m,pose,leftArm,target+span)-span;
                target=Reach(m,pose,rightArm,target);
                if ((previous-target).sqrMagnitude<1e-8f) break;
            }
        }
        Solve(m,pose,rightArm,target,new Vector3(.55f,-1,-.35f),rotation,weight);
        if (input.release || fore==null) return;
        var weapon=host.Mount(m.JointPose(host.partId,pose),grip);
        var frame=weapon*fore.Rest;
        var support=frame.MultiplyPoint3x4(Vector3.zero);
        float contact=1-input.releaseWeight;
        var hinge=host.mounted.GetPart(fore.partId);
        if (input.insert>0 && hinge!=null)
        {
            // Поднести патрон к открытой казённой части, затем вернуться к цевью.
            support=weapon.MultiplyPoint3x4(hinge.pivot+new Vector3(-.75f,.45f,-.5f));
            contact=input.insert;
        }
        Solve(m,pose,leftArm,support,new Vector3(-.6f,-1,-.35f),frame.rotation,weight*contact);
    }
}

