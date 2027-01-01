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
            return a!=null && b!=null && c!=null && Connected(model,b,upper) && Connected(model,c,middle) &&
                (a.pivot-b.pivot).sqrMagnitude>.000001f && (b.pivot-c.pivot).sqrMagnitude>.000001f;
        }
        static bool Connected(BlockModel model,BlockModel.Part part,int parent)
        {
            for(int i=0;i<model.parts.Count && part!=null;i++)
            {
                if(part.parentId==parent)return true;
                if(part.parentId<32)return false;
                part=model.GetPart(part.parentId);
            }
            return false;
        }
    }

    public BlockRig Copy() => (BlockRig)MemberwiseClone();
    public bool enabled;
    [SerializeField,HideInInspector] internal Species animal;
    internal bool Animal => animal!=Species.Human;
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
        public float kickWeight, climb, wallStep, stepLength, landing, air, rise, reload, insert;
        public int feedSide;
        public float windup, thrust, run, turn, swim, swimPhase;
        public float frontLeftGround, frontRightGround, charge, dive, stepOffset;
        public float stoop, seated, seatHeight, setback, cover;
        public float crouch, crouchDrop, shoulder, kickSlope, tuck, lookDown, carry;
        internal float flinch;
        internal bool firing;
        public Vector3 wall;
        public Vector3 dodge;
        internal ImpactMotion.Frame hit;
        internal int unsupported;
        public Vector3 direction;
        public Vector3? sight;
        public bool grounded, release, weaponHidden;
        internal bool leftStrike, singleHand;
    }

    internal float StepLength(in Input input,bool player)=>Mathf.Max(.1f,stride)*(player?1.55f:1)*
        (1+input.run*(Animal?.46f:.31f))*(1-.46f*input.crouch);

    // В игре и на полигоне фаза зависит от пройденного пути и поворота.
    internal void AdvanceGait(ref Input input,float dt,Vector3 local,float unit,bool feet,float? playerSprint=null)
    {
        local.y=0;
        float distance=local.magnitude/unit;
        float velocity=dt>0?distance/dt:0;
        float rate=velocity/Mathf.Max(.1f,stride);
        float sprint=playerSprint??Mathf.InverseLerp(2.4f,Animal?5.8f:4.7f,rate);
        input.run=Mathf.MoveTowards(input.run,feet?sprint:0,dt*5);
        float pace=Mathf.Clamp01(rate*.76f);
        var gait=Vector3.MoveTowards(input.direction*input.speed,
            feet?local.normalized*pace:Vector3.zero,dt*8);
        input.speed=gait.magnitude;
        input.direction=gait.normalized;
        input.stepLength=StepLength(input,playerSprint.HasValue);
        if(feet)
        {
            float travel=distance/(2*input.stepLength);
            float pivot=Mathf.Abs(input.turn)*dt*1.65f;
            float maxRate=Animal?4.6f:3.4f;
            input.phase=Mathf.Repeat(input.phase+Mathf.Min(maxRate*dt,Mathf.Max(travel,pivot)),1);
        }
        if(input.swim>0)input.swimPhase=Mathf.Repeat(input.swimPhase+dt*(.65f+.72f*pace),1);
    }

    // В опоре лапа движется с постоянной скоростью относительно корпуса.
    // Кривая Эрмита продолжает эту скорость в начале и конце переноса.
    internal static float Arc(float phase,float support,out float lift)
    {
        if(phase<support)
        {
            lift=0;
            return support-2*phase;
        }
        float u=(phase-support)/(1-support);
        float wave=4*u*(1-u);
        lift=wave*wave;
        return -support-2*(1-support)*u+2*u*u*(3-2*u);
    }

    public Vector3 Step(Input input, bool left)
    {
        if (!input.grounded) return Vector3.zero;
        float phase = Mathf.Repeat(input.phase + (left ? 0 : .5f),1);
        float forward=Arc(phase,Mathf.Lerp(.56f,.39f,input.run),out float height);
        float length = input.stepLength > 0 ? input.stepLength : stride;
        var step = input.direction * (forward * length);
        // При приставном шаге внутренняя стопа возвращается под бедро,
        // не заходя на место второй. Вперёд и назад сохраняем полный мах.
        if (input.stepLength > 0)
        {
            float side=left?-1:1;
            float outside=Mathf.Abs(input.direction.x)*length*.5f;
            step.x=side*Mathf.Max(0,side*step.x+outside)*.58f;
        }
        float turn=Mathf.Abs(input.turn)*(1-input.speed);
        step*=input.speed;
        step.z+=forward*(left?1:-1)*input.turn*(1-input.speed)*length*.35f;
        step.y=lift*height*((1+.62f*input.run)*input.speed+.5f*turn)*(1-.55f*input.crouch);
        return step;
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
        // Дополнительные суставы внутри бедра или предплечья уже согнуты
        // вторичным движением. Решаем треугольник по фактическим хордам.
        var first=Segment(a.id,b.parentId);
        var second=Segment(b.id,c.parentId);
        Vector3 ab=first.MultiplyPoint3x4(b.pivot)-a.pivot, bc=second.MultiplyPoint3x4(c.pivot)-b.pivot;
        float l=ab.magnitude, r=bc.magnitude;
        if(l<.0001f || r<.0001f)return;
        var delta=parent.inverse.MultiplyPoint3x4(target)-a.pivot;
        float d=Mathf.Clamp(delta.magnitude,Mathf.Abs(l-r)+.0001f,l+r);
        Vector3 dir=delta.sqrMagnitude<1e-8f ? ab.normalized : delta.normalized;
        var bend=Vector3.ProjectOnPlane(parent.inverse.MultiplyVector(pole),dir);
        if (bend.sqrMagnitude<1e-6f)
            bend=Vector3.Cross(dir,Mathf.Abs(dir.x)<.9f ? Vector3.right : Vector3.up);
        float x=(l*l-r*r+d*d)/(2*d);
        Vector3 middle=dir*x+bend.normalized*Mathf.Sqrt(Mathf.Max(0,l*l-x*x));
        var upper=Quaternion.FromToRotation(ab,middle);
        var shin=dir*d-middle;
        var lower=Quaternion.Inverse(upper*first.rotation)*Quaternion.FromToRotation(bc,shin);
        if(b.lower.x>=0 || b.upper.x<=0)
        {
            // Шарнирное колено поворачивается в своей плоскости. Внешний
            // разворот выполняет бедро, иначе у 90° голень перескакивает
            // с одного предела скручивания на противоположный.
            var axis=Vector3.Cross(bend,dir).normalized*(b.lower.x>=0?1:-1);
            var hinge=Vector3.ProjectOnPlane(upper*first.rotation*Vector3.right,middle);
            if(hinge.sqrMagnitude>1e-6f)
                upper=Quaternion.AngleAxis(Vector3.SignedAngle(hinge,axis,middle),middle)*upper;
            lower=Quaternion.FromToRotation(bc,Quaternion.Inverse(upper*first.rotation)*shin);
        }
        Set(a,pose,upper,weight);
        Set(b,pose,lower,weight);
        Set(c,pose,Quaternion.Inverse(m.JointPose(c.parentId,pose).rotation)*orientation,weight);

        Matrix4x4 Segment(int from,int to)
        {
            var result=Matrix4x4.identity;
            while(to!=from)
            {
                var part=m.GetPart(to);
                if(pose.TryGetValue(to,out var value))
                {
                    var q=Quaternion.Euler(part.Limit(value));
                    result=Matrix4x4.TRS(part.pivot-q*part.pivot,q,Vector3.one)*result;
                }
                to=part.parentId;
            }
            return result;
        }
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
        if (Animal) return AnimalRig.Evaluate(m,pose,input);
        float breathing=Mathf.Sin(input.time*2*Mathf.PI/3.6f)*breath;
        float cycle=input.phase*2*Mathf.PI;
        float walk=input.speed*(1-input.seated);
        float swing=Mathf.Cos(cycle)*sway*walk*(1+input.run);
        float leanTurn=input.turn*(1-input.aim);
        float water=input.swim;
        float free=Mathf.Max(input.air,water);
        float cover=input.cover*(1-free)*(1-input.seated);
        float glance=cover*Mathf.Sin(input.time*3.1f);
        float pitch=Mathf.Lerp(Mathf.Clamp(input.pitch,-75,75)*input.aim,-14,input.reload);
        float kickAngle=input.recoil*kick;
        Add(m,pose,spine,new Vector3(breathing-pitch*.22f-kickAngle*.51f,
            swing+9*leanTurn+kickAngle*.29f,-swing*.6f-4*leanTurn));
        Add(m,pose,head,new Vector3(-pitch*.65f-breathing*.5f+kickAngle*.34f,
            -swing*.65f+6*leanTurn-kickAngle*.19f,swing*.35f));
        if(cover>0)
        {
            Add(m,pose,spine,new Vector3(6*cover,5*glance,-5*glance));
            Add(m,pose,head,new Vector3(-9*cover,19*glance,3*glance));
        }
        float drop=-input.crouchDrop;
        if (input.grounded && footWeight>0)
        {
            bool l=leftLeg.Valid(m) && !float.IsNaN(input.leftGround);
            bool r=rightLeg.Valid(m) && !float.IsNaN(input.rightGround);
            Vector3 left=l ? Step(input,true)+Vector3.up*input.leftGround : Vector3.zero;
            Vector3 right=r ? Step(input,false)+Vector3.up*input.rightGround : Vector3.zero;
            drop=Mathf.Min(l ? Drop(m,leftLeg,left) : 0,r ? Drop(m,rightLeg,right) : 0)*footWeight;
            drop+=input.stepOffset-input.crouchDrop;
            // Опускаем таз на столько же, на сколько сократился объём игрока.
            // В глубоком приседе разводим стопы и оставляем место для коленей.
            if (input.crouch>0)
            {
                left+=new Vector3(-.25f,0,.52f)*input.crouch;
                right+=new Vector3(.25f,0,.12f)*input.crouch;
            }
            drop-=(.32f*input.wall.magnitude+.62f*input.shoulder)*(1-input.crouch);
            // Сгибаем колени при контакте, не сдвигая стопы с опоры.
            float compress=(.5f+.5f*Mathf.Cos(2*cycle-.65f))*walk;
            if (l || r) drop-=(.58f*input.landing+.75f*input.dodge.magnitude+.3f*input.windup+
                (.12f+.16f*input.run)*compress+.07f*walk)*footWeight;
            if(input.seated>0 && l && r)
            {
                // Таз опирается на край скамьи, ступни остаются на земле.
                float hip=m.GetPart(leftLeg.upper).pivot.y;
                drop=Mathf.Lerp(drop,input.seatHeight-hip,input.seated);
                left.z+=input.setback;
                right.z+=input.setback;
            }
            // Перенос веса входит в цели IK до решения ног. Опорная стопа
            // остаётся на месте, задетая на мгновение уходит под корпус.
            drop-=input.hit.drop*(1-input.seated)*(1-.68f*input.crouch);
            left+=new Vector3(-.25f,.55f,-.5f)*input.hit.leftLeg-input.hit.shift+input.hit.leftStep;
            right+=new Vector3(.25f,.55f,-.5f)*input.hit.rightLeg-input.hit.shift+input.hit.rightStep;
            if (l) Solve(m,pose,leftLeg,m.GetPart(leftLeg.end).pivot+left-Vector3.up*drop,
                Vector3.forward,FootRoll(input,true),footWeight);
            if (r) Solve(m,pose,rightLeg,m.GetPart(rightLeg.end).pivot+right-Vector3.up*drop,
                Vector3.forward,FootRoll(input,false),footWeight);
            drop=Mathf.Lerp(drop,-input.crouchDrop,free);
        }
        if (input.air > 0)
        {
            float t=input.rise;
            Bend(m,pose,leftLeg,-12-37*t,26+42*t,-12,input.air);
            Bend(m,pose,rightLeg,-20+32*t,25+38*t,-8,input.air);
        }
        if (water>0)
        {
            float kick=Mathf.Sin(input.swimPhase*4*Mathf.PI);
            Bend(m,pose,leftLeg,26+kick*22,31-17*kick,15,water);
            Bend(m,pose,rightLeg,26-kick*22,31+17*kick,15,water);
            drop+=.13f*water*Mathf.Sin(input.swimPhase*2*Mathf.PI);
        }
        if(input.stepLength>0)
        {
            // Свободные руки в противофазе с ногами. Поверх них решается
            // хват оружия, поэтому свободная рука сохраняет мах при ходьбе.
            float spread=(21+input.run*13)*Mathf.Cos(cycle)*input.direction.z;
            float bend=12+input.run*48;
            Bend(m,pose,leftArm,spread-3,-bend+.31f*spread,4,walk*(1-input.releaseWeight));
            Bend(m,pose,rightArm,-spread-3,-bend-.31f*spread,4,walk);
            float lift=input.air*(1-input.aim);
            Bend(m,pose,leftArm,-32-35*input.rise,-42,10,lift);
            Bend(m,pose,rightArm,-19+24*input.rise,-41,8,lift);
            if(water>0)
            {
                float stroke=Mathf.Cos(input.swimPhase*2*Mathf.PI);
                Bend(m,pose,leftArm,-56-48*stroke,-46+26*stroke,0,water);
                Bend(m,pose,rightArm,-56+48*stroke,-46-26*stroke,0,water);
                Add(m,pose,leftArm.upper,Vector3.back*(26*water));
                Add(m,pose,rightArm.upper,Vector3.forward*(26*water));
            }
        }
        {
            // Сначала наклон корпуса, затем решение хвата. Прицел остаётся
            // независимым от движения плеч при попадании и уклонении.
            Vector3 lean = input.dodge*13 + input.direction*(walk*(3+7*input.run));
            lean.z+=input.hit.torso.x;
            lean.x-=input.hit.torso.z;
            lean-=input.wall*5;
            lean.x-=8*input.shoulder;
            float forward = lean.z + 24*input.thrust - 14*input.windup +
                16*input.crouch+24*input.shoulder-10*input.kickWeight+
                (input.stoop+input.seated*13+water*28)*(1-input.aim)+input.landing*9;
            float turn=62*Mathf.Abs(input.wall.z)+44*input.shoulder;
            Add(m,pose,spine,new Vector3(forward,turn+input.hit.torso.y,-lean.x));
            Add(m,pose,head,new Vector3(-forward*.55f,-turn*.75f,lean.x*.5f));
            ApplyHands(m,pose,input,pitch,breathing,swing,forward,lean.x,drop);
            if(input.weaponHidden)
            {
                float brace=Mathf.Max(input.wall.magnitude,input.shoulder);
                Bend(m,pose,leftArm,-32,-86,4,brace);
                Bend(m,pose,rightArm,-15,-95,0,brace);
            }
            if(input.seated>0 && input.weaponHidden)
            {
                float reach=.5f+.5f*Mathf.Sin(input.time*1.7f);
                Bend(m,pose,rightArm,-35-reach*25,-64+reach*24,0,input.seated);
                Bend(m,pose,leftArm,-32,-65,0,input.seated);
            }
            if (input.weaponHidden && (input.windup>0 || input.thrust>0))
            {
                var fist=input.leftStrike?leftArm:rightArm;
                Add(m,pose,spine,Vector3.up*((input.leftStrike?-1:1)*(36*input.windup-38*input.thrust)));
                Bend(m,pose,fist,-30,-90,0,input.windup);
                Bend(m,pose,fist,-63,-12,0,input.thrust);
                if(!input.singleHand)Bend(m,pose,leftArm,-32,-86,0,Mathf.Clamp01(input.windup+input.thrust));
            }
            if(input.hit.neck!=default) Add(m,pose,head,input.hit.neck);
            if((input.hit.leftArm>0 || input.hit.rightArm>0) && (input.weaponHidden || MainPoint(m)?.mounted==null))
            {
                ReactArm(leftArm,-1,input.hit.leftArm);
                ReactArm(rightArm,1,input.hit.rightArm);
            }

            void ReactArm(Chain arm,float side,float weight)
            {
                if(weight<=0)return;
                Add(m,pose,arm.upper,new Vector3(12,side*9,side*33)*weight);
                var twist=side<0?input.hit.leftTwist:input.hit.rightTwist;
                Add(m,pose,arm.upper,twist);
                Add(m,pose,arm.middle,Vector3.left*(48*weight));
                Add(m,pose,arm.end,new Vector3(18,side*10,0)*weight-twist*.65f);
            }
        }
        if (input.climb > 0) ClimbPose(m,pose,input.climb,input.wallStep);
        if (input.kickWeight > 0 && rightLeg.Valid(m))
        {
            float t = input.kickWeight;
            Bend(m,pose,rightLeg,-100+Mathf.Atan(input.kickSlope)*Mathf.Rad2Deg,16 + 56 * (1-t),40,t);
            if(input.kickSlope>0) Bend(m,pose,leftLeg,-46,93,-27,t);
        }
        return drop;
    }

    static Quaternion FootRoll(Input input,bool left)
    {
        float phase=Mathf.Repeat(input.phase+(left?0:.5f),1);
        float t=Mathf.InverseLerp(Mathf.Lerp(.56f,.39f,input.run),1,phase);
        float toe=Mathf.Sin(t*Mathf.PI*2)*Mathf.Sin(t*Mathf.PI);
        return Quaternion.Euler(toe*(18+18*input.run)*input.direction.z*input.speed,0,0);
    }

    internal static void Bend(BlockModel m, Dictionary<int,Vector3> pose, Chain limb,
        float upper, float middle, float end, float weight)
    {
        if (weight<=0 || !limb.Valid(m)) return;
        Set(m.GetPart(limb.upper),pose,Quaternion.Euler(upper,0,0),weight);
        Set(m.GetPart(limb.middle),pose,Quaternion.Euler(middle,0,0),weight);
        Set(m.GetPart(limb.end),pose,Quaternion.Euler(end,0,0),weight);
    }

    void ClimbPose(BlockModel m, Dictionary<int,Vector3> pose, float t,float wallStep)
    {
        float weight = Mathf.SmoothStep(0,1,Mathf.Min(t/.12f,(1-t)/.25f));
        // На высокой стене ноги отталкиваются по очереди перед подтягиванием.
        float approach=.32f*wallStep;
        float pull = Mathf.SmoothStep(0,1,Mathf.InverseLerp(approach,.65f,t));
        float step=wallStep*(1-Mathf.SmoothStep(0,1,t/.4f))*Mathf.Sin(t*19);
        var torso = m.GetPart(spine);
        if (torso != null) Set(torso,pose,Quaternion.Euler(32*pull,8*step,0),weight);
        float shoulder = -145 + 110*pull;
        Bend(m,pose,leftArm,shoulder+24*step,-28,-18*pull,weight);
        Bend(m,pose,rightArm,shoulder-24*step,-28,-18*pull,weight);
        Bend(m,pose,leftLeg,-35-80*pull-50*step,95+20*step,-14,weight);
        Bend(m,pose,rightLeg,-10-55*pull+50*step,75-20*step,-14,weight);
    }

    public BlockModel.Attachment MainPoint(BlockModel m)
    {
        if (string.IsNullOrEmpty(primary)) return null;
        foreach (var p in m.attachments)
            if ((p.partId==rightArm.end || m.residentGrid && p.partId==leftArm.end) &&
                (p.key==primary || p.name==primary)) return p;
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
        float forward,float side,float drop)
    {
        if (handWeight<=0) return;
        var host=MainPoint(m);
        bool mirrored=host!=null && host.partId==leftArm.end;
        var main=mirrored?leftArm:rightArm;
        var other=mirrored?rightArm:leftArm;
        float sign=mirrored?-1:1;
        if(!main.Valid(m))return;
        BlockModel.Attachment grip=null;
        bool equipped=!input.weaponHidden && host!=null && host.Resolve(out grip);
        var butt = equipped && grip != null ? host.mounted.attachments.Find(p => p.key == "butt") : null;
        float weight=handWeight*(equipped ? 1 : input.aim);
        if (weight<=0) return;
        var shoulder=m.GetPart(main.upper);
        float swayWeight = (1-input.aim)*.25f;
        var direction=Quaternion.Euler(-pitch-input.recoil*kick+breathing*swayWeight,
            swing*swayWeight-29*input.reload,-21*input.reload);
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
            // Лицом к стене подставляем плечо, спиной к ней расправляем плечи.
            float stance = Mathf.Lerp(60,75,Mathf.Max(-input.wall.z,input.shoulder));
            stance = sign*Mathf.Lerp(stance,18,Mathf.Max(0,input.wall.z));
            var torso = m.GetPart(spine);
            if (torso != null)
            {
                relativePitch=(pitch+input.recoil*kick)*.4f+breathing*.5f
                    +forward;
                var lean = direction*Quaternion.Euler(relativePitch,0,-side);
                var torsoPose=lean*Quaternion.Euler(0,stance+input.hit.torso.y*.55f,0);
                var neckPose=Quaternion.Euler(0,-stance,0)*Quaternion.Euler(-relativePitch,0,0);
                // Глаза поворачиваются сильнее плеч. При взгляде на ступни
                // не сгибаем весь скелет вслед за направлением ствола.
                if(input.lookDown>0)
                {
                    var upright=Quaternion.Euler(-4+forward*.3f,sign*6+input.hit.torso.y,-side);
                    torsoPose=Quaternion.Slerp(torsoPose,upright,input.lookDown);
                    neckPose=Quaternion.Slerp(neckPose,Quaternion.Inverse(upright),input.lookDown);
                }
                if (input.tuck>0)
                {
                    // При снятии приклада с плеча локти уходят вниз. Убираем
                    // наклон прицела из корпуса, иначе рука вытянется за предел IK.
                    float against=Mathf.Max(0,-input.wall.z);
                    var close=Quaternion.Euler(10+9*input.crouch+17*input.shoulder-12*against,
                        -8+50*input.shoulder-35*against,-12+6*input.shoulder+5*input.wall.x);
                    torsoPose=Quaternion.Slerp(torsoPose,close,input.tuck);
                    neckPose=Quaternion.Slerp(neckPose,Quaternion.Inverse(close),input.tuck);
                }
                Set(torso,pose,torsoPose,1);
                var neck = m.GetPart(head);
                if (neck != null) Set(neck,pose,neckPose,1);
            }
        }
        var chest=shoulder.pivot;
        if (other.Valid(m)) chest=(chest+m.GetPart(other.upper).pivot)*.5f;
        var target=m.JointPose(shoulder.parentId,pose).MultiplyPoint3x4(chest)
            +direction*(hold-Vector3.forward*(kick*.035f*input.recoil));
        var wrist=m.GetPart(main.end);
        var rotation=host==null ? direction : direction*Quaternion.Inverse(Quaternion.Euler(host.euler));
        if (host!=null) target-=rotation*(host.position-wrist.pivot);
        var fore=equipped && !input.singleHand && other.Valid(m) ? SupportPoint(host.mounted) : null;
        if (butt != null)
        {
            // Anchor the heel of the stock first. A short support arm must never
            // pull the gun back through the torso to reach the fore-end.
            // Slide vertically on the shoulder as the fore-end rises or falls.
            float rise = 1.6f * Mathf.Sin(relativePitch * Mathf.Deg2Rad);
            var seat = shoulder.pivot + new Vector3(-.10f*sign,-.22f-rise,1.72f);
            var heel = m.JointPose(shoulder.parentId,pose).MultiplyPoint3x4(seat);
            if(input.lookDown>0)
                heel=Vector3.Lerp(heel,chest+new Vector3(sign*2.7f,-.5f,2.4f),input.lookDown);
            // Когда стена справа, сдвигаем приклад ближе к центру груди.
            // Вдоль стены можно вести огонь, не выходя из укрытия.
            heel.x+=sign*Mathf.Min(0,sign*input.wall.x)*1.25f;
            var toButt = grip.Rest.inverse.MultiplyPoint3x4(butt.position)*host.MountScale;
            if (input.sight.HasValue && input.reload<1)
            {
                // Линия между стволами должна проходить через цель. Приклад
                // смещён к правому плечу, а планка выше точки упора.
                var left=host.mounted.attachments.Find(p=>p.key=="left");
                var right=host.mounted.attachments.Find(p=>p.key=="right");
                if (left!=null && right!=null)
                {
                    var bore=grip.Rest.inverse.MultiplyVector((left.position+right.position)*.5f-butt.position)*host.MountScale;
                    var delta=input.sight.Value-Vector3.up*drop-input.hit.shift-heel;
                    float flat=Mathf.Sqrt(delta.x*delta.x+delta.z*delta.z);
                    float yaw=Mathf.Atan2(delta.x,delta.z)-Mathf.Asin(Mathf.Clamp(bore.x/Mathf.Max(.01f,flat),-1,1));
                    float reach=Mathf.Sqrt(Mathf.Max(.001f,flat*flat-bore.x*bore.x));
                    float elevation=Mathf.Atan2(delta.y,reach)-Mathf.Atan2(bore.y,
                        Mathf.Sqrt(Mathf.Max(.001f,reach*reach+delta.y*delta.y-bore.y*bore.y)));
                    var aligned=Quaternion.Euler(-Mathf.Clamp(elevation*Mathf.Rad2Deg,-75,75),yaw*Mathf.Rad2Deg,0);
                    float alignment=input.aim*(1-input.reload)*(1-Mathf.Clamp01(input.recoil));
                    direction=Quaternion.Slerp(direction,aligned,alignment);
                    rotation=direction*Quaternion.Inverse(Quaternion.Euler(host.euler));
                }
            }
            // Опустить цевьё сбоку, когда герой осматривает землю или пинает.
            // При точном наведении и в момент выстрела работают реальные сокеты.
            if(input.carry>0)
            {
                var low=Quaternion.Euler(43,sign*12,-sign*13);
                direction=Quaternion.Slerp(direction,low,input.carry*(1-input.reload));
                rotation=direction*Quaternion.Inverse(Quaternion.Euler(host.euler));
            }
            // Руки удерживают одно ружьё. Удар в цевьё уводит оба хвата,
            // расчёт самого выстрела по сокетам оставляем точным.
            if(input.flinch>0 && (input.hit.leftArm>0 || input.hit.rightArm>0))
            {
                float response=input.flinch*(1-input.reload);
                float dip=Mathf.Max(input.hit.leftArm,input.hit.rightArm)*response;
                float twist=(input.hit.rightArm-input.hit.leftArm)*response;
                direction=Quaternion.Euler(12*dip,8*twist,-14*twist)*direction;
                rotation=direction*Quaternion.Inverse(Quaternion.Euler(host.euler));
            }
            target = heel - direction * toButt - rotation * (host.position-wrist.pivot);
        }
        else if (fore!=null)
        {
            // Both grips travel together. Project the primary target into the intersection
            // of both arm reach spheres, keeping orientation and grip spacing unchanged.
            var local=(grip==null ? Matrix4x4.identity : grip.Rest.inverse).MultiplyPoint3x4(fore.position);
            var span=direction*(local*host.MountScale)+rotation*(host.position-wrist.pivot);
            for (int i=0;i<8;i++)
            {
                var previous=target;
                target=Reach(m,pose,other,target+span)-span;
                target=Reach(m,pose,main,target);
                if ((previous-target).sqrMagnitude<1e-8f) break;
            }
        }
        if (input.tuck>0 && equipped)
        {
            // Поднимаем стволы вдоль груди, выводя приклад из плеча.
            // Сначала меняется хват, затем обе руки решаются для одной позы ружья.
            // Срезы проходят сбоку от головы, в том числе при наклоне в удар.
            var ready=Quaternion.Euler(0,0,-11)*Quaternion.Euler(-85-32*input.reload,0,0)*
                Quaternion.Inverse(Quaternion.Euler(host.euler));
            var holdClose=chest+new Vector3(sign*(.86f+.28f*input.shoulder),-2.75f,1.58f-.55f*input.reload)
                -ready*(host.position-wrist.pivot);
            rotation=Quaternion.Slerp(rotation,ready,input.tuck);
            target=Vector3.Lerp(target,holdClose,input.tuck);
        }
        Solve(m,pose,main,target,new Vector3(.55f*sign,-1,-.35f),rotation,weight);
        if (input.release || fore==null) return;
        var weapon=host.Mount(m.JointPose(host.partId,pose),grip);
        var hinge=host.mounted.GetPart(fore.partId);
        var bend=hinge!=null ? Quaternion.Euler(input.reload*32,0,0) : Quaternion.identity;
        var pivot=hinge?.pivot??Vector3.zero;
        var support=weapon.MultiplyPoint3x4(pivot+bend*(fore.position-pivot));
        var palm=weapon.rotation*bend*Quaternion.Euler(fore.euler);
        float contact=(1-input.releaseWeight)*(1-input.carry);
        if (input.insert>0 && hinge!=null)
        {
            var bore=host.mounted.attachments.Find(p=>p.key==(input.feedSide==0?"left":"right"));
            if(bore!=null)
            {
                var socket=bore.position-pivot;
                float travel=1-input.insert;
                socket.z=-.42f-travel*1.7f;
                socket+=new Vector3(-.7f,.9f,0)*travel;
                var breech=weapon.MultiplyPoint3x4(pivot+bend*socket);
                support=Vector3.Lerp(support,breech,input.insert);
                support+=new Vector3(-.55f,.42f,0)*Mathf.Sin(input.insert*Mathf.PI);
                palm*=Quaternion.Euler(0,0,-36*input.insert);
                contact=Mathf.Max(contact,input.insert);
            }
        }
        Solve(m,pose,other,support,new Vector3(-.6f*sign,-1,-.35f),palm,weight*contact);
    }
}

