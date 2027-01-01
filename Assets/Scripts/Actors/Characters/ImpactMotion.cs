using System.Collections.Generic;
using UnityEngine;

// Короткий импульс поверх шага. Время идёт вместе с позой, в том числе
// при ручной прокрутке полигона. Повторный расчёт прицела его не двигает.
internal struct ImpactMotion
{
    // У каждого задетого шарнира собственная скорость. Дробины, попавшие
    // в разные руки за один кадр, не вытесняют друг друга.
    struct Joint
    {
        internal int id;
        internal float rate;
        internal Vector3 angle,speed;
    }

    List<Joint> joints;

    internal void Transfer(BlockModelActor actor,int part,Vector3 point,Vector3 direction,float strength)
    {
        var rig=actor.model.rig;
        if(rig==null || !rig.enabled || point==default)return;
        for(int i=0;part>0 && part!=rig.spine && i<8;i++)
        {
            var link=actor.model.GetPart(part);
            if(link==null)break;
            bool arm=Contains(rig.leftArm,part) || Contains(rig.rightArm,part);
            // Опорные ноги получают цель через IK. Свободным звеньям
            // передаём момент непосредственно в системе их родителя.
            if(part<32 && !rig.IsLeg(part) && (!arm || !rig.Animal || AnimalModel.Bird(rig.animal)))
            {
                var joint=actor.Joint(part);
                var armWorld=point-joint.position;
                var twist=joint.parent.InverseTransformDirection(Vector3.Cross(armWorld,direction));
                twist/=Mathf.Max(actor.ModelUnit*.4f,armWorld.magnitude);
                joints??=new List<Joint>(4);
                int k=0;
                while(k<joints.Count && joints[k].id!=part)k++;
                var j=k<joints.Count?joints[k]:new Joint{id=part,rate=24-i*1.6f};
                j.speed=Vector3.ClampMagnitude(j.speed+twist*(strength*910),1150);
                if(k==joints.Count)joints.Add(j);else joints[k]=j;
            }
            part=link.parentId;
            strength*=.62f;
        }
    }

    internal void Deflect(BlockModel model,Dictionary<int,Vector3> pose,bool handsFree)
    {
        if(joints==null)return;
        var rig=model.rig;
        foreach(var j in joints)
        {
            var part=model.GetPart(j.id);
            if(part==null || !handsFree && !rig.Animal &&
                (Contains(rig.leftArm,j.id) || Contains(rig.rightArm,j.id)))continue;
            pose.TryGetValue(j.id,out var angle);
            pose[j.id]=part.Limit(angle+j.angle);
        }
    }

    internal struct Frame
    {
        internal Vector3 torso, neck, shift, leftStep, rightStep, leftTwist, rightTwist;
        internal float drop, leftArm, rightArm, leftLeg, rightLeg;

        internal void Limit()
        {
            torso=Vector3.ClampMagnitude(torso,33);
            neck=Vector3.ClampMagnitude(neck,34);
            shift=Vector3.ClampMagnitude(shift,.55f);
            drop=Mathf.Min(drop,1.05f);
            leftArm=Mathf.Clamp01(leftArm);
            rightArm=Mathf.Clamp01(rightArm);
            leftLeg=Mathf.Clamp01(leftLeg);
            rightLeg=Mathf.Clamp01(rightLeg);
            leftStep=Vector3.ClampMagnitude(leftStep,.95f);
            rightStep=Vector3.ClampMagnitude(rightStep,.95f);
            leftTwist=Vector3.ClampMagnitude(leftTwist,27);
            rightTwist=Vector3.ClampMagnitude(rightTwist,27);
        }
    }

    struct Pulse
    {
        internal float age, strength, side, torque, push;
        internal Vector3 direction;
        internal bool head, leg, arm;

        static float Beat(float t,float peak,float end)
        {
            if(t<=0 || t>=end)return 0;
            return t<peak ? 1-Mathf.Pow(1-t/peak,2) : Mathf.SmoothStep(1,0,(t-peak)/(end-peak));
        }

        internal void Sample(float dt,ref Frame pose)
        {
            if(strength<=0)return;
            age+=dt;
            float t=age/(.74f+.46f*strength);
            if(t>=.43f){strength=0;return;}
            // Сначала задетая часть, затем грудная клетка, таз и перенос веса.
            float snap=strength*Beat(t,.038f,.18f);
            float follow=strength*Beat(t-.022f,.065f,.29f);
            float catchStep=strength*Beat(t-.047f,.104f,.38f);
            float settle=strength*Beat(t-.18f,.095f,.25f);
            float lean=(leg?.36f:1)*(.58f*snap+.69f*follow-.19f*settle);
            float nod=head ? 27*snap-12*follow+5*settle : -11*snap+14*follow-5*settle;
            pose.torso+=new Vector3(20*direction.z*lean+(leg?19:8)*catchStep,
                torque*(arm?29:19)*lean,-21*direction.x*lean-(leg?12:3)*side*catchStep);
            pose.neck+=new Vector3(direction.z*nod+5*catchStep,
                (torque*12-direction.x*9)*(head?snap:follow),-direction.x*nod);
            var flat=new Vector3(direction.x,0,direction.z);
            pose.shift+=flat*((leg?.19f:.41f)*follow-.055f*settle);
            pose.drop+=((leg?1.06f:.45f)+.32f*Mathf.Max(0,-direction.y))*catchStep;
            // Сначала разгружаем ногу, затем ставим её по направлению
            // срыва равновесия. Вторая остаётся на опоре до переноса веса.
            float stumble=Mathf.InverseLerp(1.7f,6,push);
            var step=(flat*(catchStep+.38f*settle)+Vector3.up*(follow*.54f))*stumble;
            if((leg || Mathf.Abs(direction.x)<.22f ? side:direction.x)<0)pose.leftStep+=step;
            else pose.rightStep+=step;
            if(arm)
            {
                var twist=Vector3.Cross(Vector3.down,direction)*(28*snap-9*settle);
                if(side<0)pose.leftTwist+=twist;else pose.rightTwist+=twist;
            }
            if(leg)
            {
                if(side<0)pose.leftLeg+=follow;
                else pose.rightLeg+=follow;
            }
            float recoil=(arm?1.18f:.52f)*snap+.24f*follow;
            pose.leftArm+=side<0 ? recoil : .56f*catchStep;
            pose.rightArm+=side>0 ? recoil : .56f*catchStep;
        }
    }

    Pulse current, previous;
    internal bool Active=>current.strength>0 || previous.strength>0 || joints?.Count>0;

    static bool Contains(BlockRig.Chain limb,int part)=>
        part>0 && (part==limb.upper || part==limb.middle || part==limb.end);

    internal static float Strength(float loss,float push)=>Mathf.Clamp01(.68f*Mathf.Sqrt(loss/40)+.32f*push/4);

    internal void Strike(BlockRig rig,int part,Vector3 direction,Vector3 offset,float loss,float push,GrowthBody body=null)
    {
        float strength=Strength(loss,push);
        if(strength<=0)return;
        var kind=body!=null && body.nodes.TryGetValue(part,out var n)?n.kind:GrowthKind.Origin;
        bool left=rig!=null && (Contains(rig.leftArm,part) || Contains(rig.leftLeg,part));
        bool right=rig!=null && (Contains(rig.rightArm,part) || Contains(rig.rightLeg,part));
        var next=new Pulse {
            direction=direction, strength=strength,push=push,
            side=left?-1:right?1:Mathf.Sign(offset.x),
            head=rig!=null && part>0 && part==rig.head || kind is GrowthKind.Head or GrowthKind.Neck,
            leg=rig!=null && part>0 && rig.IsLeg(part) || kind is GrowthKind.Leg or GrowthKind.Shin or GrowthKind.Foot or GrowthKind.Spider,
            arm=rig!=null && (Contains(rig.leftArm,part) || Contains(rig.rightArm,part)),
            torque=Mathf.Clamp(Vector3.Cross(offset,direction).y,-1,1)
        };
        // Дробь за один кадр даёт один ограниченный толчок. При следующем
        // ударе предыдущая реакция продолжает затухать со своей фазы.
        if(current.strength>0 && current.age<.028f)
        {
            float total=current.strength+strength;
            var combined=current.strength>=strength?current:next;
            combined.direction=(current.direction*current.strength+direction*strength)/total;
            combined.torque=(current.torque*current.strength+next.torque*strength)/total;
            combined.strength=Mathf.Min(1,total);
            combined.push=(current.direction*current.push+next.direction*push).magnitude;
            combined.age=current.age;
            current=combined;
        }
        else {previous=current;current=next;}
    }

    internal Frame Advance(float dt)
    {
        if(joints!=null && dt>0)
        for(int i=joints.Count-1;i>=0;i--)
        {
            var j=joints[i];
            var d=(j.speed+j.angle*j.rate)*dt;
            float decay=Mathf.Exp(-j.rate*dt);
            j.angle=(j.angle+d)*decay;
            j.speed=(j.speed-d*j.rate)*decay;
            if(j.angle.sqrMagnitude<.0001f && j.speed.sqrMagnitude<.01f)joints.RemoveAt(i);
            else joints[i]=j;
        }
        Frame frame=default;
        previous.Sample(dt,ref frame);
        current.Sample(dt,ref frame);
        frame.Limit();
        return frame;
    }
}
