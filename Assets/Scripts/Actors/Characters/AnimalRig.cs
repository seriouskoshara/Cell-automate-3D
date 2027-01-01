using System.Collections.Generic;
using UnityEngine;
using static AnimalModel;
using Input=BlockRig.Input;

// Фазы всех конечностей выводятся из одного счётчика пути. При смене аллюра
// меняются интервалы между опорами, но сам счётчик не сбрасывается.
internal static class AnimalRig
{
    const float Tau=2*Mathf.PI;
    internal static float Reach(BlockRig rig,Input p)=>(p.thrust-.48f*p.windup)*rig.stride*.32f;

    static float Offset(Species kind,Input p,bool front,bool left)
    {
        if(kind==Species.Rabbit)return front?.45f:0;
        if(Bird(kind))return left?0:.5f;
        float gallop=p.charge;
        if(kind is Species.Dog or Species.Wolf or Species.Fox or Species.Cat or Species.Horse)
            gallop=Mathf.SmoothStep(0,1,(p.run-.5f)*2);
        // Шаг в четыре такта, диагональная рысь, затем сближенная пара задних лап.
        // У лошади диагонали сходятся до начала галопа. Иначе плавный
        // переход в галоп обгоняет рысь и пары ни разу не шагают вместе.
        float sync=kind==Species.Horse?Mathf.SmoothStep(0,1,p.run/.44f):p.run;
        float trot=front?Mathf.Lerp(.75f,.5f,sync):0;
        return Mathf.Lerp(trot+(left?0:.5f),(front?.52f:0)+(left?0:.14f),gallop);
    }

    internal static Vector3 Step(BlockRig rig,Input p,bool front,bool left,out float swing)
    {
        float phase=Mathf.Repeat(p.phase+Offset(rig.animal,p,front,left),1);
        bool hop=rig.animal==Species.Rabbit;
        float support=hop?.34f:Mathf.Lerp(.61f,.41f,p.run);
        float forward=BlockRig.Arc(phase,support,out swing);
        var delta=p.direction*(forward*p.stepLength*p.speed);
        delta.x*=.45f;
        delta.z+=p.turn*(left?1:-1)*forward*p.stepLength*.21f;
        // При выпаде плечи выходят вперёд, задняя пара отталкивается от земли.
        delta.z-=Reach(rig,p)*(front?.42f:1);
        swing*=Mathf.Max(p.speed,Mathf.Abs(p.turn)*.52f);
        delta.y=swing*rig.lift*(hop?1.55f:1+.45f*p.run);
        return delta;
    }

    internal static float Evaluate(BlockModel m,Dictionary<int,Vector3> pose,Input p)
    {
        var rig=m.rig;
        var k=rig.animal;
        bool bird=Bird(k),crow=k==Species.Crow,hop=k==Species.Rabbit;
        float wave=p.phase*Tau,step=Mathf.Sin(wave)*p.speed;
        float pulse=Mathf.Cos(2*wave)*p.speed;
        float breath=Mathf.Sin(p.time*(bird?4.7f:2.6f));
        float strike=p.thrust-.52f*p.windup;
        float travel=p.run*p.speed,water=p.swim;
        float lean=p.charge*10+strike*(bird?14:7)+p.cover*9;
        float roll=(bird?6:2.2f)*step-7*p.turn;
        float pitch=lean+.9f*breath+pulse*(bird?3:1.6f)+travel*2;
        float dip=bird?23:14;
        float look=Mathf.Sin(p.time*1.57f)*Mathf.Sin(p.time*.61f)*(1-p.speed);
        float wag=k==Species.Dog?26:bird?4:11;
        if(crow)
        {
            pitch=6*breath+15*p.dive;
            roll=-24*p.turn;
        }
        else
        {
            pitch+=p.air*(11-24*p.rise)-water*6;
            if(hop)pitch+=step*9;
        }
        pose[Body]=new Vector3(pitch,step*2.7f,roll)+p.hit.torso*.55f;
        pose[Neck]=new Vector3(-pitch*.52f+p.charge*20+strike*dip+(bird?pulse*7:0),
            12*p.turn+look*11,-roll*.52f);
        pose[Head]=new Vector3(-pitch*.35f-pulse*2+strike*7+p.charge*8-12*water,
            look*9+5*p.turn+p.cover*18*Mathf.Sin(p.time*3.1f),-roll*.33f-4*look)+p.hit.neck;
        pose[Tail]=new Vector3(-4*breath+5*pulse+12*strike,
            wag*Mathf.Sin(p.time*(k==Species.Dog?8:3.2f))+step*8-16*p.turn,0);
        if(bird)
        {
            float flap=p.time*(crow?26:18);
            float strength=crow?1-.69f*p.dive:p.air+.24f*p.thrust;
            float upper=Mathf.Sin(flap)*strength*(crow?39:28)+breath*2;
            float tip=Mathf.Sin(flap-.95f)*strength*(crow?25:17);
            for(int s=-1;s<=1;s+=2)
            {
                int wing=s<0?11:14;
                pose[wing]=new Vector3(0,s*(crow?21*p.dive:strength*12),s*upper);
                pose[wing+1]=new Vector3(0,s*(crow?14*p.dive:0),s*tip);
            }
            if(crow)
            {
                float tuck=1-p.dive;
                BlockRig.Bend(m,pose,rig.leftLeg,48*tuck,-24,24,1);
                BlockRig.Bend(m,pose,rig.rightLeg,48*tuck,-24,24,1);
                return 0;
            }
        }

        // При перевороте все лапы решаются в GrowthMotion в плоскости опор.
        if(float.IsNaN(p.leftGround) && float.IsNaN(p.rightGround))return p.stepOffset;
        // Единый уровень корпуса для двух или четырёх опор. Учитываем реальный
        // поворот плеч и таза, чтобы не растягивать дальнюю ногу на косогоре.
        float stride=rig.stride;
        float drop=-stride*(.017f+.055f*p.speed+.09f*p.windup+.19f*p.landing+.21f*p.cover);
        var trunk=m.JointPose(Body,pose);
        float air=Mathf.Max(p.air,water);
        int count=bird?2:4;
        for(int i=0;i<count;i++)
        {
            var limb=Limb(rig,i);
            var a=m.GetPart(limb.upper).pivot;
            var b=m.GetPart(limb.middle).pivot;
            var c=m.GetPart(limb.end).pivot;
            var d=c+Target(rig,p,i,out _)-trunk.MultiplyPoint3x4(a);
            float reach=(a-b).magnitude+(b-c).magnitude;
            drop=Mathf.Min(drop,d.y+Mathf.Sqrt(Mathf.Max(0,reach*reach-d.x*d.x-d.z*d.z)));
        }
        drop=Mathf.Max(-stride*.37f,drop+p.stepOffset-stride*.17f*p.hit.drop);
        for(int i=0;i<count;i++)
        {
            var limb=Limb(rig,i);
            var target=m.GetPart(limb.end).pivot+Target(rig,p,i,out float swing);
            bool back=i<2 && !bird;
            BlockRig.Solve(m,pose,limb,target-Vector3.up*drop,back?Vector3.forward:Vector3.back,
                Quaternion.Euler(21*swing*p.direction.z,0,0),1);
            if(p.air>0)
                BlockRig.Bend(m,pose,limb,back?14-52*p.rise:-18+26*p.rise,
                    back?62:-54,back?-21:24,p.air);
            if(water>0)
            {
                float paddle=Mathf.Sin(Tau*p.swimPhase+((i==0 || i==3)?0:Mathf.PI));
                BlockRig.Bend(m,pose,limb,22+26*paddle,back?37:-33,18*paddle,water);
            }
        }
        float bounce=hop?Mathf.Pow(Mathf.Max(0,-Mathf.Sin(wave)),2)*stride*.34f*p.speed:0;
        return (drop+bounce)*(1-air)+water*stride*.08f*breath;
    }

    static BlockRig.Chain Limb(BlockRig rig,int index)=>index switch {
        0=>rig.leftLeg,1=>rig.rightLeg,2=>rig.leftArm,_=>rig.rightArm
    };

    static Vector3 Target(BlockRig rig,Input p,int index,out float swing)
    {
        float level=index switch {0=>p.leftGround,1=>p.rightGround,2=>p.frontLeftGround,_=>p.frontRightGround};
        var delta=Step(rig,p,index>=2,index%2==0,out swing);
        delta.y+=level;
        var catchStep=index%2==0?p.hit.leftStep:p.hit.rightStep;
        return delta+(catchStep*(index<2?.36f:.8f)-p.hit.shift)*(rig.stride*.48f);
    }
}
