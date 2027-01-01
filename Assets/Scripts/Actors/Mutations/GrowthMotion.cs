using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Node=GrowthBody.Node;
using Input=BlockRig.Input;
using K=GrowthKind;

// Состояние движения принадлежит видимому телу. Новая стойка после
// ранения или смены хвата не должна сбрасывать шаг уцелевших опор.
internal sealed partial class GrowthMotion
{
    readonly List<Node> parts=new();
    readonly List<Foot> feet=new();
    GrowthBody owner;
    GrowthMotor assigned;
    bool tool,rifle;
    V shift;
    float hop;
    int lastPair,palms,nextBeat;
    internal float flexion=1,swing=1;
    // В клетках модели от пола, в осях движения, до поворота скелета.
    internal V? strikeTarget;
    internal int Contacts {get; private set;}
    internal int Swinging {get; private set;}
    V assignedNormal;

    sealed class Foot
    {
        internal Node end;
        internal GrowthMotor.Stance plan;
        internal float phase,duration,height,radius,error,weight,wait;
        internal float yaw,fromYaw,toYaw;
        internal Quaternion orientation;
        internal bool active,valid,moving,touch,reachable,landed,releasing;
        internal int bearingLink,probedLink;
        // Во время опоры at неподвижна в мире. Цель фиксируется при отрыве.
        internal V at,from,to,previous,home,velocity,local;
    }

    internal void Reset()
    {
        owner=null;assigned=null;strikeTarget=null;parts.Clear();feet.Clear();branches.Clear();
        shift=default;hop=0;lastPair=Contacts=Swinging=palms=nextBeat=0;assignedNormal=default;
        ResetLoad();
    }

    // Полигон хранит историю отдельно от движущегося экземпляра. При ранении
    // меняются только состояние и наличие узлов, их ID и крепления сохраняются.
    internal void FollowCopy(GrowthBody copy)
    {
        if(owner==null)return;
        owner=copy;assigned=null;Coverage=1;
        for(int i=0;i<parts.Count;i++)parts[i]=copy.nodes[parts[i].id];
        foreach(var b in branches)b.node=copy.nodes[b.node.id];
        foreach(var f in feet)
        {
            f.end=copy.nodes[f.end.id];
            if(!f.active || copy.Usable(f.end.id))continue;
            if(f.moving)Swinging--;
            else if(f.valid)Contacts--;
            f.valid=f.active=f.moving=false;
            f.weight=0;
        }
    }

    void Bind(GrowthBody body)
    {
        if(owner==body)return;
        var target=strikeTarget;
        Reset();owner=body;strikeTarget=target;
        foreach(var n in body.nodes.Values)
        {
            parts.Add(n);
            if(n.id>=32 && n.present)AddBranch(body,n);
        }
    }

    // Если опорная плоскость не совпадает с обычной стойкой, стопы
    // получают те же мировые якоря, что кисти и отростки.
    internal static bool Rotated(GrowthMotor m)=>m!=null &&
        (m.angle>1 || m.Hopping || m.UsesHands && m.Compression>.001f);

    void Assign(GrowthBody body,GrowthMotor motor)
    {
        if(assigned==motor && assignedNormal==motor.normal && tool==motor.tool && rifle==motor.rifle)return;
        if(assignedNormal!=motor.normal)
        {
            // Якоря и смещение ЦМ старой плоскости в новой позе неприменимы.
            assignedNormal=motor.normal;
            foreach(var f in feet){f.active=f.valid=f.moving=f.touch=f.releasing=false;f.weight=0;}
            shift=default;
            ResetLoad();
        }
        nextBeat=lastPair=0;
        assigned=motor;tool=motor.tool;rifle=motor.rifle;
        foreach(var b in branches)b.held=(tool || rifle) && motor.Reserved(body,b.node.id);
        palms=0;
        foreach(var plan in motor.anchors)
        {
            Foot foot=null;
            foreach(var existing in feet)if(existing.end.id==plan.id){foot=existing;break;}
            if(foot==null)
            {
                foot=new Foot{end=body.nodes[plan.id]};
                feet.Add(foot);
            }
            if(foot.end.hand)palms++;
            foot.plan=plan;
        }
    }

    static float Strength(Node n)=>Mathf.Clamp01(n.control*(1-n.injury));

    // Единственная точка чтения рельефа. Повторный Apply при выстреле или
    // перерисовке окна не меняет ни контакты, ни состояние пружин.
    internal void Prepare(GrowthBody body,GrowthMotor motor,BlockRig rig,in Input p,float dt,
        Matrix4x4 world,Func<V,float> ground)
    {
        Bind(body);
        if(dt<=0)return;
        Assign(body,motor);
        int released=p.windup>0 || p.thrust>0?motor.attackSupport:0;
        TrackMovement(dt,world);
        hop=0;
        if(feet.Count==0)AdvanceLoad(motor,rig,p,dt,released);
        if(feet.Count==0 && branches.Count==0)return;
        var pose=motor.Pose;
        var inverse=Quaternion.Inverse(pose);
        AdvanceBranches(p,dt,rig.animal==Species.Crow,motor.attacker,inverse,
            strikeTarget.HasValue?motor.strikePlan.depth:0);
        if(feet.Count==0)return;
        var local=world.inverse;
        float unit=world.MultiplyVector(V.up).magnitude;
        V upAxis=inverse*V.up;
        bool loaded=p.grounded && p.air<.5f && p.swim<.5f && p.climb<=0 && p.seated<.5f;
        bool rotated=Rotated(motor);
        int count=0,bearing=0;
        bool touchdown=false;
        Contacts=Swinging=0;
        Foot next=null;
        float priority=0;
        float yaw=V.SignedAngle(V.forward,world.MultiplyVector(V.forward),V.up);
        float urgency=0,compression=0;
        V baseCenter=default;
        foreach(var f in feet)
        {
            var n=f.end;
            if(n.id<32 && n.foot && !rotated)
            {
                f.active=f.valid=f.moving=f.touch=false;f.weight=0;
                continue;
            }
            f.probedLink=0;
            bool available=loaded && n.id!=released && motor.planted.Contains(n.id) && body.Usable(n.id);
            if(!available)
            {
                // Вес уходит сразу. Позу от последнего якоря отпускаем
                // плавно и возвращаем к земле в конце выпада.
                f.releasing=loaded && n.id==released && strikeTarget.HasValue &&
                    (f.releasing || f.active && f.valid);
                f.active=f.valid=f.moving=f.touch=false;
                if(f.releasing)
                {
                    f.weight=Mathf.SmoothStep(1,0,1.8f*(p.windup+p.thrust));
                    if(p.windup<=0)
                    {
                        f.local.x=f.plan.planned.x;
                        f.local.z=f.plan.planned.z;
                    }
                }
                else f.weight=n.id==released || f.weight>0 && motor.Reserved(body,n.id)?0:Mathf.MoveTowards(f.weight,0,dt*9);
                continue;
            }
            f.releasing=false;
            V home=f.plan.planned;
            f.landed=false;
            f.home=world.MultiplyPoint3x4(home);
            f.radius=Mathf.Clamp(f.plan.reach*.22f,.16f,Mathf.Max(.22f,p.stepLength*.45f));
            var delta=local.MultiplyVector(f.home-f.previous);
            delta.y=0;
            if(!f.active || delta.magnitude>f.radius*3 || dt>.32f)
            {
                f.active=true;f.moving=f.touch=false;
                f.velocity=V.zero;f.at=f.home;
                f.yaw=yaw;
                f.valid=Probe(ref f.at);
                f.weight=f.valid?1:0;f.wait=0;
            }
            else f.velocity=V.Lerp(f.velocity,delta/dt,1-Mathf.Exp(-22*dt));
            f.previous=f.home;
            if(f.moving)
            {
                f.phase=Mathf.Min(1,f.phase+dt/f.duration);
                float u=f.phase,arc=4*u*(1-u);
                f.at=V.Lerp(f.from,f.to,Mathf.SmoothStep(0,1,u));
                // На подъёме выносим стопу над кромкой до середины шага,
                // при спуске опускаем её только после прохода края.
                float t=f.to.y>f.from.y?u/.58f:(u-.42f)/.58f;
                f.at.y=Mathf.SmoothStep(f.from.y,f.to.y,t)+arc*arc*f.height*unit;
                if(motor.Hopping)hop=arc*arc*f.height*.83f;
                f.yaw=Mathf.LerpAngle(f.fromYaw,f.toYaw,Mathf.SmoothStep(0,1,u));
                f.moving=u<1;
                if(!f.moving)
                {
                    // При разрушении площадки во время замаха не ждать
                    // следующего кадра, чтобы потерять опору.
                    f.valid=Probe(ref f.at);
                    if(f.valid)touchdown=f.landed=true;
                }
            }
            else
            {
                // Проверяем ту же точку и при разрушении опоры мягко отпускаем ногу.
                var groundPoint=f.at;
                f.valid=Probe(ref groundPoint);
                if(f.valid)f.at=V.Lerp(f.at,groundPoint,1-Mathf.Exp(-26*dt));
            }
            f.local=local.MultiplyPoint3x4(f.at);
            if(f.touch && f.bearingLink!=0 && posed.TryGetValue(f.bearingLink,out var frame))
            {
                var at=world.MultiplyPoint3x4(frame.MultiplyPoint3x4(body.nodes[f.bearingLink].bounds.center));
                f.touch=Probe(ref at) && Mathf.Abs(at.y-f.at.y)<unit*.085f;
                if(f.touch)f.probedLink=f.bearingLink;
            }
            float twist=Mathf.DeltaAngle(yaw,f.yaw);
            f.orientation=Quaternion.AngleAxis(Mathf.Clamp(twist,-38,38),upAxis);
            if(f.moving && f.plan.span>0)
            {
                // Кисть/носок отрывается с запаздыванием и раскрывается к
                // касанию. В опорной фазе наклон строго нулевой.
                float roll=Mathf.Sin(f.phase*Tau)*Mathf.Sin(f.phase*Mathf.PI);
                f.orientation=Quaternion.AngleAxis(roll*(n.hand?22:16)*flexion,inverse*V.right)*f.orientation;
            }
            f.weight=Mathf.MoveTowards(f.weight,f.valid?1:0,dt*10);
            if(f.valid && f.plan.span>0)
                compression=Mathf.Max(compression,f.plan.span*(n.hand?.1f:.067f)*f.weight);
            if(f.moving)Swinging++;
            else if(f.valid)
            {
                Contacts++;
                if(f.touch)bearing++;
            }
            baseCenter+=home;count++;
            var miss=home-f.local;miss.y=0;
            f.error=Mathf.Max(miss.magnitude/f.radius,Mathf.Abs(twist)/44);
            if(f.plan.range>0 && !f.plan.transverse)
            {
                var radial=f.local-f.plan.origin;radial.y=0;
                f.error=Mathf.Max(f.error,(radial.magnitude/f.plan.range-.61f)*2.8f);
            }
            urgency=Mathf.Max(urgency,f.velocity.magnitude/f.radius);
            if(f.moving)continue;
            float need=f.valid?f.error:2;
            if(need<.64f){f.wait=0;continue;}
            // Сначала разгружаем дальнюю от проекции веса лапу.
            if(f.valid && measured)need+=.19f*Mathf.Clamp01((f.local-massFloor).magnitude/(2*f.radius));
            if(f.plan.beat>0 && p.run<.35f)
            {
                if(f.plan.beat==nextBeat)need+=.42f;
            }
            else if(f.plan.pair!=lastPair)need+=.27f;
            // При смещении ЦМ (например, тяжёлым хвостом) дольше
            // нагружаем лапы со стороны смещения. Срочный шаг сохраняется.
            if(motor.supports>=6 && measured && f.touch && f.error<1.1f)
            {
                V arm=home-motor.center;
                arm.y=0;
                float pressure=V.Dot(massFloor-motor.center,arm)/Mathf.Max(1,arm.sqrMagnitude);
                need-=.36f*Mathf.Clamp01(pressure);
                if(need<.64f)continue;
            }
            if(need>priority){priority=need;next=f;}
        }
        // Диагонали чередуются. На медленном ходу отрывается одна стопа,
        // в беге допускается одновременный перенос половины опор.
        bool brisk=p.run>=.35f || urgency>3.5f;
        int limit=Mathf.Max(1,count/(brisk?2:4));
        if(next!=null && Swinging<limit && (released==0 || Contacts>1 || !next.valid))
        {
            int pair=next.plan.pair;
            // При развороте внешняя стопа описывает самую длинную дугу.
            // Сначала переносим наиболее вытянутую цепь, затем её диагональ.
            if(count>=5 && Mathf.Abs(p.turn)>.12f)limit=count-2;
            for(int index=-1;index<feet.Count;index++)
            {
                var f=index<0?next:feet[index];
                if(index>=0 && f==next)continue;
                if(!f.active || f.moving || f!=next && (f.plan.pair!=pair || f.error<.48f))continue;
                // Последнюю несущую ладонь отпускаем после касания сменной.
                // При резком движении или промахе не задерживаем шаг дольше
                // нескольких кадров и не пытаемся растянуть плечо за телом.
                bool carries=f.valid && f.touch;
                if(carries && palms>0 && count>1 && bearing==1 && (touchdown || Swinging>0) &&
                    f.error<1.55f && f.wait<.06f)
                {
                    f.wait+=dt;
                    continue;
                }
                float speed=f.velocity.magnitude;
                float duration=Mathf.Clamp(.88f*f.radius/Mathf.Max(.1f,speed),.078f,.25f);
                duration*=Mathf.Lerp(1.24f,.94f,Strength(f.end));
                if(count>=5 && Mathf.Abs(p.turn)>.12f)duration=Mathf.Min(duration,.1f);
                var lead=V.ClampMagnitude(f.velocity*(duration+.14f)+catchStep,1.48f*f.radius);
                V destination=local.MultiplyPoint3x4(f.home)+lead;
                if(f.plan.range>0)
                {
                    // При посадке плечо уже пройдет путь за время переноса.
                    V origin=f.plan.origin+f.velocity*duration;
                    destination=origin+V.ClampMagnitude(destination-origin,f.plan.range*(f.plan.transverse?1:.82f));
                }
                V landing=world.MultiplyPoint3x4(destination);
                if(!Probe(ref landing))
                {
                    landing=f.home;
                    if(!Probe(ref landing))continue;
                }
                f.reachable=true;
                if(f.plan.range>0)
                {
                    var d=local.MultiplyPoint3x4(landing)-f.plan.origin-f.velocity*duration;
                    d.y-=f.plan.heightToFloor;
                    f.reachable=d.magnitude<=f.plan.span+.6f;
                    if(!f.reachable)continue;
                }
                f.duration=duration;
                f.from=f.at;f.to=landing;f.phase=0;
                f.fromYaw=f.yaw;f.toYaw=yaw+Mathf.Clamp(310*p.turn*duration,-25,25);
                f.height=Mathf.Min(rig.lift*(1+.35f*p.run),f.plan.reach*.18f)*Mathf.Lerp(.45f,1,Strength(f.end));
                if(f.valid)Contacts--;
                if(carries)bearing--;
                f.wait=0;
                f.moving=f.valid=true;lastPair=pair;
                if(f.plan.beat>0)nextBeat=(f.plan.beat&3)+1;
                if(++Swinging>=limit)break;
            }
        }
        AdvanceLoad(motor,rig,p,dt,released);
        V balance=default;
        if(count>0 && Contacts>0)
        {
            baseCenter/=count;
            foreach(var f in feet)if(f.active && !f.moving && f.valid)
                balance+=f.local-baseCenter;
            balance=V.ClampMagnitude(balance/Contacts*.08f,.13f);
            // Сжатие под весом оставляет запас сгиба даже у вертикальной
            // опоры на кистях. При смешанной стойке та же поправка идёт
            // в цели штатных стоп, чтобы они оставались на земле.
            float load=.5f+.5f*Mathf.Cos(2*Tau*p.phase-.65f);
            balance.y=-Mathf.Min(.65f,compression*flexion*(1+.44f*load*p.speed+.6f*p.landing+
                .055f*Mathf.Sin(2.15f*p.time)));
            if(motor.supports>count)balance*=.35f;
        }
        shift=V.Lerp(shift,balance,1-Mathf.Exp(-14*dt));

        bool Probe(ref V point)
        {
            float y=ground==null?world.m13:ground(point);
            if(!float.IsFinite(y) || Mathf.Abs(y-world.m13)>unit*(rig.probe+.0001f))return false;
            point.y=y;
            return true;
        }
    }

    Foot Anchor(int id)
    {
        foreach(var f in feet)if(f.end.id==id && f.active && f.valid)
            return f;
        return null;
    }

    internal bool Contact(int id,out V target,out bool moving)
    {
        var f=Anchor(id);
        if(f!=null){target=f.local;moving=f.moving;return true;}
        target=default;moving=false;return false;
    }

    internal float Evaluate(BlockModel model,GrowthBody body,GrowthMotor motor,Input p,
        Dictionary<int,V> angles,out V offset,bool sampleOnly=false)
    {
        Bind(body);
        var rig=model.rig;
        bool inclined=motor.angle>1;
        // Смещение таза должно попасть и в расчёт целей штатных ног.
        float unit=rig.Animal?Mathf.Max(.01f,rig.stride*.48f):1;
        if(!inclined)p.hit.shift+=(loadShift+shift)/unit;
        var pose=motor.Pose;
        var inverse=Quaternion.Inverse(pose);
        p.hit.torso=inverse*p.hit.torso+counterTilt;
        p.hit.neck=inverse*p.hit.neck-counterTilt*.57f;
        var native=p;
        if(inclined)native.speed=native.turn=0;
        bool rotated=Rotated(motor);
        float lean=motor.elbowLean*(p.grounded?1-p.swim:0);
        native.stoop+=lean;
        // Если вместо родной ноги нагружена новая ветвь, штатному шагу
        // нельзя снова назначать цель для свободной стопы.
        bool unweighted=body.human && motor.supports>0 && p.grounded && p.air<.5f &&
            p.swim<.5f && p.seated<.5f && p.climb<=0;
        bool freeLeft=(unweighted || inclined) && !motor.planted.Contains(rig.leftLeg.end);
        bool freeRight=(unweighted || inclined) && !motor.planted.Contains(rig.rightLeg.end);
        if(rotated || body.human && freeLeft)native.leftGround=float.NaN;
        if(rotated || body.human && freeRight)native.rightGround=float.NaN;
        bool strike=motor.attacker>0 && (p.thrust>0 || p.windup>0);
        var plan=motor.strikePlan;
        bool aimed=strike && strikeTarget.HasValue && plan.id==motor.attacker && !motor.rifle;
        var target=strikeTarget.GetValueOrDefault();
        float dip=0,fold=0;
        if(strike && body.human)
        {
            native.leftStrike=motor.attacker==rig.leftArm.end;
            if(native.leftStrike || motor.attacker==rig.rightArm.end)native.singleHand=true;
            else native.thrust=native.windup=0;
        }
        if(aimed && p.grounded && p.seated<.5f && p.air<.5f && p.swim<.5f && p.climb<=0)
        {
            // При наклоне корпус начинает движение раньше таза, при
            // выпрямлении таз ведёт. Порядок фаз по PMID 17055098.
            float bend=plan.Bend(target);
            float progress=Mathf.Clamp01(.68f*p.windup+p.thrust);
            fold=bend*Mathf.SmoothStep(0,1,progress);
            dip=plan.drop*bend*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,1,progress));
            if(!inclined)native.crouchDrop+=dip;
            if(body.human && plan.lean>0)
            {
                if(!motor.tool)native.thrust*=.32f;
                native.stoop+=fold*plan.lean-24*native.thrust+14*native.windup;
            }
            // AnimalRig рассчитывает общую высоту по всем четырём лапам.
            // Одиночный NaN там недопустим. Выпад накладывается после него.
            if(body.human && motor.attackSupport==rig.leftLeg.end)native.leftGround=float.NaN;
            if(body.human && motor.attackSupport==rig.rightLeg.end)native.rightGround=float.NaN;
        }
        PoseBranches(body,angles);
        float drop=rig.Evaluate(model,angles,native);
        if(inclined || freeLeft || freeRight)
        {
            // Корпус балансирует по диагонали. В разгруженных коленях и
            // локтях движение запаздывает относительно бедра и плеча.
            float phase=Tau*p.phase;
            float breath=4*Mathf.Sin(2.15f*p.time);
            float sway=swing*(breath+15*Mathf.Sin(phase)*p.speed+6*p.turn);
            float lag=swing*(3*Mathf.Cos(2.15f*p.time)+17*Mathf.Sin(phase-.65f)*p.speed+5*p.turn);
            if(freeLeft)
                BlockRig.Bend(model,angles,rig.leftLeg,-45+sway,72-lag,-18+sway*.5f,1);
            if(freeRight)
                BlockRig.Bend(model,angles,rig.rightLeg,-38-sway,65+lag,-12-sway*.5f,1);
            if(body.human && inclined)
            {
                // Взгляд направлен по ходу движения.
                // Свободные руки балансируют, занятые оставляем решателю хвата.
                if(motor.normal.z!=0 && angles.TryGetValue(rig.head,out var head))
                    angles[rig.head]=model.GetPart(rig.head).Limit(head+new V(57*motor.normal.z,-sway,0));
                float free=(1-p.aim)*(p.weaponHidden && !strike?1:0);
                if(free>0 && !motor.Reserved(body,rig.leftArm.end))
                    BlockRig.Bend(model,angles,rig.leftArm,16-sway,-51+lag,8-sway*.5f,free);
                if(free>0 && !motor.Reserved(body,rig.rightArm.end))
                    BlockRig.Bend(model,angles,rig.rightArm,16+sway,-51-lag,8+sway*.5f,free);
            }
            if(inclined)drop=p.stepOffset-dip;
        }
        V up=inverse*V.up;
        V ext=new(Mathf.Abs(up.x),Mathf.Abs(up.y),Mathf.Abs(up.z));
        foreach(var n in parts)
        {
            if(!n.present || n.volume==0)continue;
            if(n.id<32 && n.control<1 && angles.TryGetValue(n.id,out var a))angles[n.id]=a*n.control;
        }
        float reach=rig.Animal?AnimalRig.Reach(rig,p):0;
        offset=motor.Carry+V.up*(drop+hop-motor.Floor)+(inclined?loadShift+shift:V.zero)+
            V.forward*(reach-p.setback-.48f*p.recoil)+p.hit.shift*(rig.Animal?rig.stride*.48f:1);
        if(lean>0)
        {
            // При потере кистей подаём плечи вперёд. Нижнее ребро
            // наклонённой грудной клетки должно остаться над землёй.
            var trunk=body.nodes[rig.spine];
            var frame=model.JointPose(trunk.id,angles);
            V e=trunk.bounds.extents;
            float depth=Mathf.Abs(frame.m10)*e.x+Mathf.Abs(frame.m11)*e.y+Mathf.Abs(frame.m12)*e.z;
            offset.y=Mathf.Max(offset.y,depth-frame.MultiplyPoint3x4(trunk.bounds.center).y);
        }
        ReachGun(model,body,motor,p,angles);
        if(inclined || motor.UsesHands || motor.Hopping)
        {
            // Если до дальней точки не хватает длины бедра и голени, опускаем
            // весь корпус до решения суставов. При смешанной опоре высоту
            // диктует штатный скелет, его стопы нельзя погружать под землю.
            float lower=0;
            foreach(var f in feet)
            {
                if(!f.valid || strike && f.end.id==motor.attackSupport ||
                    f.plan.limb.upper==0 || !f.plan.limb.Valid(model))continue;
                var a=body.nodes[f.plan.limb.upper];
                var hip=model.JointPose(a.parent,angles).MultiplyPoint3x4(a.pivot);
                float span=f.plan.span*(1-(f.end.hand?.055f:.018f)*flexion);
                V ankle=f.local+V.up*V.Dot(ext,f.end.bounds.extents)+
                    pose*(f.orientation*(f.end.pivot-f.end.bounds.center));
                V d=ankle-(offset+pose*hip);
                float length=Mathf.Sqrt(Mathf.Max(0,span*span-d.x*d.x-d.z*d.z));
                lower=Mathf.Min(lower,(d.y+length-.025f)*f.weight);
            }
            if(rotated || motor.footCount==0)offset.y+=Mathf.Max(-.6f,lower);
        }
        // У инструмента хват и траекторию кромки уже решил ApplyHands.
        if(strike && !(aimed && motor.tool && motor.attacker<32))
        {
            // Дуга на подлёте оставляет место кисти над землёй. На пике
            // смещение равно нулю, контакт по-прежнему проверяется по цели.
            float arc=aimed?fold*p.thrust*(1-Mathf.Clamp01(p.thrust))*3:0;
            PoseStrike(model,body,motor,rig,p,angles,aimed?inverse*(target+V.up*arc-offset):(V?)null);
        }
        foreach(var f in feet)
        {
            var n=f.end;
            // Синтетический кадр контакта может опережать последнее Prepare.
            // В нём силу удержания определяет именно переданная фаза удара.
            float hold=strike && motor.attackSupport==n.id?
                f.releasing?Mathf.SmoothStep(1,0,1.8f*(p.windup+p.thrust)):0:f.weight;
            if(hold<=0 || !body.Usable(n.id))continue;
            if(n.id<32 && n.foot && !rotated)continue;
            bool bearing=f.active && f.valid && (f.plan.range>0 || f.plan.flexRoot!=0 || aimed && n.kind==K.Tentacle);
            float weight=bearing?hold:hold*Mathf.Sqrt(Strength(n));
            // Цель задаётся подошвой в системе тела, решатель работает в
            // системе скелета до преобразования опорной плоскости.
            V center=inverse*(f.local-offset+V.up*V.Dot(ext,n.bounds.extents));
            if(f.plan.transverse || f.plan.oblique || f.plan.stump)
            {
                PlaceArm(model,body,f,angles,center,up,weight);
                continue;
            }
            if(f.plan.limb.upper!=0 && f.plan.limb.Valid(model))
            {
                var a=body.nodes[f.plan.limb.upper];var b=body.nodes[f.plan.limb.middle];
                // Пока кисть несёт вес, контроль меняет скорость переноса
                // и силу опоры, но не долю расстояния до пола.
                if(!bearing)weight*=Mathf.Sqrt(Mathf.Min(Strength(a),Strength(b)));
                V pole=f.plan.pole;
                if(rotated && n.id<32 && n.foot && V.Dot(pole,up)<-.5f)
                    pole=V.right*(n.pivot.x<0?-1:1)+up*.25f;
                BlockRig.Solve(model,angles,f.plan.limb,center+f.orientation*(n.pivot-n.bounds.center),
                    pole,f.orientation,weight);
            }
            else
            {
                if(fold>0 && bearing && f.plan.flexRoot!=0 && motor.attackSupport!=n.id)
                {
                    // При приседании грудь уводит средние звенья под пол,
                    // даже если кончик уже на месте. Сначала разгибаем корень
                    // опорной ветви, затем ведём присоску к прежнему якорю.
                    var root=body.nodes[f.plan.flexRoot];
                    var vertical=pose*model.JointPose(root.parent,angles).MultiplyVector(V.up);
                    float pitch=Mathf.Atan2(vertical.z,vertical.y)*Mathf.Rad2Deg;
                    angles.TryGetValue(root.id,out V bend);
                    bend.x-=Mathf.Clamp(pitch,0,80)*fold;
                    angles[root.id]=V.Max(root.low,V.Min(root.high,bend));
                }
                Reach(model,body,n,center,weight,angles,true);
                if((aimed || f.plan.flexRoot!=0) && n.kind==K.Tentacle && bearing && !f.moving && weight>=.99f)
                {
                    // При сгибе крайняя присоска может лечь на другую грань.
                    // Уточняем высоту, сохраняя неподвижный якорь в мире.
                    var axis=Quaternion.Inverse(model.JointPose(n.id,angles).rotation)*up;
                    var size=n.bounds.extents;
                    float depth=V.Dot(size,new V(Mathf.Abs(axis.x),Mathf.Abs(axis.y),Mathf.Abs(axis.z)));
                    float delta=depth-V.Dot(size,ext);
                    if(Mathf.Abs(delta)>.04f)Reach(model,body,n,center+up*delta,1,angles,true);
                    if(f.plan.flexRoot!=0 && (!strike || motor.attackSupport!=n.id))
                        RestOnLink(model,body,f,angles,pose,offset);
                }
            }
        }
        if(!sampleOnly)MeasurePose(motor,angles,offset,strike);
        return drop;
    }

    struct LinkBox
    {
        internal V center,x,y,z;
        internal float Low(V axis)=>V.Dot(axis,center)-Mathf.Abs(V.Dot(axis,x))-
            Mathf.Abs(V.Dot(axis,y))-Mathf.Abs(V.Dot(axis,z));
    }

    // У сложенного щупальца локтевая дуга может коснуться пола раньше
    // конца. Поворачиваем ветвь целиком до первого касания любой секции.
    static void RestOnLink(BlockModel model,GrowthBody body,Foot foot,Dictionary<int,V> angles,
        Quaternion pose,V offset,int baseId=0)
    {
        Span<int> chain=stackalloc int[8];
        Span<LinkBox> boxes=stackalloc LinkBox[8];
        int count=0;
        var root=foot.end;
        while(true)
        {
            if(count==chain.Length)return;
            chain[count++]=root.id;
            if(root.id==(baseId==0?foot.plan.flexRoot:baseId))break;
            root=body.nodes[root.parent];
        }
        var frame=Matrix4x4.TRS(offset,pose,V.one)*model.JointPose(root.parent,angles);
        var parent=frame.rotation;
        var pivot=frame.MultiplyPoint3x4(root.pivot);
        float height=pivot.y-foot.local.y,low=-.04f;
        V along=default;
        for(int i=count-1;i>=0;i--)
        {
            var n=body.nodes[chain[i]];
            angles.TryGetValue(n.id,out V a);
            var q=Quaternion.Euler(a);
            frame*=Matrix4x4.TRS(n.pivot-q*n.pivot,q,V.one);
            var e=n.bounds.extents;
            boxes[i]=new LinkBox{center=frame.MultiplyPoint3x4(n.bounds.center)-pivot,
                x=frame.MultiplyVector(V.right*e.x),y=frame.MultiplyVector(V.up*e.y),z=frame.MultiplyVector(V.forward*e.z)};
            float bottom=height+boxes[i].Low(V.up);
            if(bottom<low){low=bottom;along=boxes[i].center;}
        }
        along.y=0;
        if(along.sqrMagnitude<.01f)return;
        along.Normalize();
        float from=0,to=.72f;
        for(int pass=0;pass<8;pass++)
        {
            float angle=(from+to)*.5f;
            V axis=V.up*Mathf.Cos(angle)+along*Mathf.Sin(angle);
            bool clear=true;
            for(int i=0;i<count;i++)
                if(height+boxes[i].Low(axis)<0){clear=false;break;}
            if(clear)to=angle;else from=angle;
        }
        var turn=Quaternion.AngleAxis(to*Mathf.Rad2Deg,Quaternion.Inverse(parent)*V.Cross(along,V.up));
        var prior=angles[root.id];
        var bend=(turn*Quaternion.Euler(prior)).eulerAngles;
        if(Mathf.Abs(Mathf.DeltaAngle(prior.y,bend.y))>90)bend=new V(180-bend.x,bend.y+180,bend.z+180);
        bool limited=false;
        for(int i=0;i<3;i++)
        {
            float wanted=Mathf.DeltaAngle(0,bend[i]);
            bend[i]=Mathf.Clamp(wanted,root.low[i],root.high[i]);
            limited|=Mathf.Abs(wanted-bend[i])>.01f;
        }
        angles[root.id]=bend;
        // Если плечо упёрлось в предел, остаток сгиба берёт следующее
        // звено. Каждый вызов сокращает цепь на один сустав.
        if(limited && count>1)RestOnLink(model,body,foot,angles,pose,offset,chain[count-2]);
    }

    // У боковой руки ось обычного сгиба почти параллельна плечу.
    // Меняем длину хорды разворотом локтя вокруг Y. Если кисти нет,
    // решаем тот же треугольник до середины предплечья со сгибом по X.
    static void PlaceArm(BlockModel model,GrowthBody body,Foot f,Dictionary<int,V> angles,
        V center,V up,float weight)
    {
        bool side=f.plan.transverse,hand=!f.plan.stump;
        var end=f.end;
        var b=hand?body.nodes[end.parent]:end;
        var a=body.nodes[b.parent];
        var parent=model.JointPose(a.parent,angles);
        V ab=b.pivot-a.pivot;
        V bc=(hand?end.pivot:end.bounds.center)-b.pivot;
        V axis=side?V.up:V.right;
        var curl=side?Quaternion.Euler(Mathf.Clamp(-18,b.low.x,b.high.x),0,0):Quaternion.identity;
        V bent=curl*bc;
        // dot(ab, R(t)*bc) = constant + cosine*cos(t) + sine*sin(t)
        float constant=V.Dot(axis,ab)*V.Dot(axis,bent);
        float cosine=V.Dot(ab,bent)-constant,sine=V.Dot(ab,V.Cross(axis,bent));
        float radius=Mathf.Max(.0001f,Mathf.Sqrt(cosine*cosine+sine*sine));
        float phase=Mathf.Atan2(sine,cosine);
        V e=end.bounds.extents;
        float depth=Extent(up),extra=0;
        Quaternion upper=Quaternion.identity,lower=Quaternion.identity;
        var inverse=parent.inverse;
        for(int i=0;i<(hand?1:3);i++)
        {
            V target=hand?center+f.orientation*(end.pivot-end.bounds.center):center+up*extra;
            V d=inverse.MultiplyPoint3x4(target)-a.pivot;
            float dot=(d.sqrMagnitude-ab.sqrMagnitude-bc.sqrMagnitude)*.5f;
            float span=Mathf.Acos(Mathf.Clamp((dot-constant)/radius,-1,1));
            float angle=(phase-(side?Mathf.Sign(phase):1)*span)*Mathf.Rad2Deg;
            int j=side?1:0;
            lower=Quaternion.AngleAxis(Mathf.Clamp(angle,b.low[j],b.high[j]),axis)*curl;
            upper=Quaternion.FromToRotation(ab+lower*bc,d);
            if(hand)break;
            // Сгиб меняет нижнюю грань предплечья. Уточняем высоту центра.
            extra=Extent(Quaternion.Inverse(parent.rotation*upper*lower)*up)-depth;
        }
        Set(a,upper);
        Set(b,lower);
        if(hand)Set(end,Quaternion.Inverse(parent.rotation*upper*lower)*f.orientation);

        float Extent(V v)=>Mathf.Abs(v.x)*e.x+Mathf.Abs(v.y)*e.y+Mathf.Abs(v.z)*e.z;
        void Set(Node n,Quaternion q)
        {
            if(weight<1)
            {
                angles.TryGetValue(n.id,out V previous);
                q=Quaternion.Slerp(Quaternion.Euler(previous),q,weight);
            }
            V ang=q.eulerAngles;
            for(int j=0;j<3;j++)ang[j]=Mathf.Clamp(Mathf.DeltaAngle(0,ang[j]),n.low[j],n.high[j]);
            angles[n.id]=ang;
        }
    }
}

// План зависит только от анатомии и выбранной плоскости. Не содержит
// ссылок на модель, состояние шага и узлы временной копии тела.
internal sealed partial class GrowthMotor
{
    // Все размеры в клетках скелета. Giant меняет масштаб клетки, поэтому
    // цель переводится в эту систему один раз на стороне владельца модели.
    internal struct StrikePlan
    {
        internal int id,jawA,jawB,depth;
        internal V anchor,hip,direction,hinge;
        internal float height,reach,drop,lean;

        internal float Bend(V target)
        {
            // Опорное щупальце уже около пола, хотя крепится высоко.
            // Приседание даёт ему запас длины для выноса вперёд.
            float start=Mathf.Max(height,anchor.y-.45f*reach);
            return Mathf.Clamp01((start-target.y)/Mathf.Max(1,start-1.6f));
        }

        internal bool CanReach(V target,float tolerance)
        {
            if(id==0)return false;
            float amount=Bend(target);
            var socket=hip+Quaternion.AngleAxis(lean*amount,hinge)*(anchor-hip)-V.up*(drop*amount);
            float span=reach+Mathf.Max(0,tolerance);
            return (target-socket).sqrMagnitude<=span*span;
        }
    }

    internal StrikePlan strikePlan;

    internal StrikePlan BakeStrike(GrowthBody body,int id)
    {
        if(id<=0 || !body.nodes.TryGetValue(id,out var tip) || !body.Usable(id) ||
            !body.nodes.TryGetValue(body.human?14:AnimalModel.Body,out var trunk))return default;
        V basePoint=Carry-V.up*Floor;
        var root=tip;
        int depth=0;
        float length=V.Distance(tip.bounds.center,tip.pivot);
        while(root.parent>0 && root.parent!=trunk.id && body.nodes.TryGetValue(root.parent,out var parent))
        {
            length+=V.Distance(root.pivot,parent.pivot);
            if(parent.kind==tip.kind && parent.program==tip.program)depth++;
            root=parent;
        }
        var plan=new StrikePlan{id=id,depth=depth,anchor=basePoint+Pose*root.pivot,hip=basePoint+Pose*trunk.pivot,hinge=Pose*V.right,
            height=(basePoint+Pose*tip.bounds.center).y,reach=length};
        bool bite=tip.mouth || tip.kind is K.Jaw or K.Mouth or K.Teeth || !body.human && id==AnimalModel.Head;
        bool whip=tip.kind is K.Tentacle or K.Tongue;
        if(supports>0)
        {
            if(body.human && normal.y>.46f && footCount>0)
            {
                // Размах на двух ногах задаётся высотой таза и глубиной груди.
                // Рука тянется от плеча, укус требует большего наклона шеи.
                bool upper=root.id is not (1 or 2) && !tip.foot;
                float fraction=!upper?.34f:whip?.57f:bite?1:.86f;
                plan.drop=Mathf.Max(0,plan.hip.y-trunk.bounds.extents.z-.57f)*fraction;
                // Часть наклона уже задана стойкой на ногах и щупальцах.
                var vertical=Pose*V.up;
                float pitch=Mathf.Atan2(vertical.z,vertical.y)*Mathf.Rad2Deg;
                if(upper)plan.lean=Mathf.Clamp((bite?82:whip?42:66)-pitch,0,Mathf.Max(0,trunk.high.x));
            }
            else if(angle>1 || body.human)
                plan.drop=Mathf.Clamp(Bottom(trunk.bounds,normal)-Floor-.15f,0,1.3f);
        }
        var lowered=plan.hip+Quaternion.AngleAxis(plan.lean,plan.hinge)*(plan.anchor-plan.hip)-V.up*plan.drop;
        plan.direction=(new V(0,1.6f,4.5f)-lowered).normalized;
        if(tip.program=="MawTail" || tip.kind is K.Jaw or K.Mouth or K.Pincer)
        {
            foreach(var n in body.nodes.Values)
            {
                if(n.program!=tip.program || !body.Usable(n.id))continue;
                bool claw=tip.program=="MawTail"?n.parent==id && n.kind==K.Pincer:
                    n.parent==tip.parent && n.kind==tip.kind && n.pivot==tip.pivot;
                if(!claw)continue;
                if(plan.jawA==0)plan.jawA=n.id;
                else {plan.jawB=n.id;break;}
            }
        }
        return plan;
    }

    internal struct Stance
    {
        internal int id,pair,flexRoot,beat;
        internal bool transverse,oblique,stump;
        internal BlockRig.Chain limb;
        internal float reach,span,range,heightToFloor;
        internal V origin,pole,planned;
    }

    internal Stance[] anchors=Array.Empty<Stance>();
    internal float elbowLean;

    internal void BakeStance(GrowthBody body)
    {
        elbowLean=0;
        bool native=GrowthMotion.Rotated(this);
        V centroid=default;
        int count=0,palms=0;
        foreach(int id in planted)
        {
            var n=body.nodes[id];
            centroid+=n.bounds.center;
            if(!native && id<32 && n.foot)continue;
            count++;
            if(n.hand)palms++;
        }
        if(anchors.Length!=count)anchors=count==0?Array.Empty<Stance>():new Stance[count];
        if(count==0)return;
        var plane=Pose;
        V carry=Carry;
        centroid=plane*(centroid/supports)+carry;
        centroid.y=0;
        int index=0,hands=0,legs=0;
        foreach(int id in planted)
        {
            var n=body.nodes[id];
            bool nativeFoot=id<32 && n.foot;
            if(!native && nativeFoot)continue;
            int order=n.hand?hands++:legs++;
            var f=new Stance{id=id,reach=V.Distance(n.pivot,n.bounds.center)};
            if(n.kind==K.Tentacle && n.program=="LashArms")
            {
                var link=n;
                while(body.nodes.TryGetValue(link.parent,out var parent) && parent.program==n.program &&
                    parent.kind==K.Tentacle)link=parent;
                f.flexRoot=link.id;
            }
            V shoulder=default,fold=default;
            if((n.parent>=32 || body.human && id<32 || nativeFoot) && Segment(n) is Node b)
            {
                f.reach+=V.Distance(n.pivot,b.pivot);
                if((b.parent>=32 || body.human && n.hand || nativeFoot) && Segment(b) is Node a)
                {
                    f.reach+=V.Distance(b.pivot,a.pivot);
                    if(nativeFoot || a.kind==K.Leg && b.kind==K.Shin && n.kind==K.Foot ||
                        a.kind==K.Arm && b.kind==K.Forearm && n.kind==K.Hand ||
                        body.human && n.hand && (a.id==3 && b.id==10 || a.id==4 && b.id==11))
                    {
                        f.limb=new BlockRig.Chain(a.id,b.id,n.id);
                        shoulder=a.pivot;
                        f.span=V.Distance(a.pivot,b.pivot)+V.Distance(b.pivot,n.pivot);
                        if(n.hand && a.id>=32 && n.parent==b.id && b.parent==a.id)
                        {
                            f.transverse=Mathf.Abs(n.pivot.x-a.pivot.x)>.78f*f.span;
                            // Для сильно вынесенной вперёд руки поворот вокруг
                            // собственной оси локтя не скручивает плечо до упора.
                            f.oblique=angle<=1 && Mathf.Abs(n.pivot.z-a.pivot.z)>.55f*f.span;
                        }
                        f.pole=V.Cross(n.pivot-a.pivot,V.right).normalized;
                        if(n.program is "VaultLegs" or "BoneStilts")
                            f.pole=V.ProjectOnPlane(b.pivot-a.pivot,n.pivot-a.pivot).normalized;
                        if(f.pole==V.zero)f.pole=V.forward;
                        if(n.hand || nativeFoot && !body.human && id is 13 or 16)
                            f.pole=-f.pole+V.right*(n.side*.5f);
                        if(b.program=="Reverse")f.pole=-f.pole;
                        if(angle>1 && (nativeFoot || n.hand))fold=(a.pivot-n.pivot)*(nativeFoot?.21f:.14f);
                    }
                }
            }
            f.planned=plane*(n.bounds.center+fold)+carry;
            f.planned.y=0;
            if(body.human && id is 10 or 11 && angle<=1 && footCount==0 && palms==0 && n.parent is 3 or 4 &&
                body.nodes.TryGetValue(14,out var trunk))
            {
                elbowLean=60;
                f.stump=true;
                f.planned.z=trunk.pivot.z+.69f*(body.nodes[n.parent].pivot.y-trunk.pivot.y);
            }
            bool narrow=n.foot && (id>=32 && margin<.22f || angle>1 && angle<89);
            if(f.span>0 && (UsesHands && n.hand || Hopping || narrow))
                f.planned=Spread(ref f,n,plane,plane*shoulder+carry,centroid,order,palms,normal,Floor,supports);
            f.pair=(f.planned.x<center.x?-1:1)*(f.planned.z<center.z?-1:1);
            anchors[index++]=f;
        }

        if(count==supports && count>=4)Sequence(anchors,centroid.x);

        // Вставной сустав гнётся вместе с ветвью. Solve учтёт его в длине
        // хорды, а шарниром треугольника останется локоть или колено.
        Node Segment(Node tip)
        {
            while(tip.parent>0 && body.nodes.TryGetValue(tip.parent,out tip))
                if(tip.kind!=K.Joint)return tip;
            return null;
        }
    }

    // Считаем ряды от задних опор к передним в выбранной плоскости.
    // На каждом борту соседние лапы принадлежат разным группам.
    // В асимметричной стойке очередность остаётся мягким приоритетом.
    internal static void Sequence(Span<Stance> contacts,float middle)
    {
        int left=0;
        foreach(var f in contacts)if(f.planned.x<middle)left++;
        if(left==0 || left==contacts.Length)return;
        bool four=contacts.Length==4 && left==2;
        for(int i=0;i<contacts.Length;i++)
        {
            ref var f=ref contacts[i];
            bool right=f.planned.x>=middle;
            int rank=0;
            foreach(var other in contacts)
            {
                if((other.planned.x>=middle)!=right)continue;
                if(other.planned.z<f.planned.z || other.planned.z==f.planned.z && other.id<f.id)rank++;
            }
            f.pair=((rank&1)==0?1:-1)*(right?-1:1);
            // У лошади на шагу задняя и передняя одного борта следуют
            // друг за другом, на рыси вступают диагональные пары.
            if(four)f.beat=1+rank+(right?2:0);
        }
    }

    // В опорной плоскости кисть доступна в круге вокруг проекции плеча.
    // Центр круга включает смещение запястья до центра ладони. Оставляем
    // часть радиуса на перенос веса, торможение и поворот корпуса.
    V Spread(ref Stance f,Node n,Quaternion pose,V shoulder,V centroid,int order,int palms,V up,float floor,int count)
    {
        var home=f.planned;
        float widthScale=roles?.spread??1;
        var origin=shoulder+pose*(n.bounds.center-n.pivot);
        float thick=V.Dot(n.bounds.extents,new V(Mathf.Abs(up.x),Mathf.Abs(up.y),Mathf.Abs(up.z)));
        f.heightToFloor=origin.y-floor-thick;
        origin.y=0;f.origin=origin;
        float h=Mathf.Max(0,f.heightToFloor-.08f*f.span);
        float reach=f.span*.97f;
        f.range=Mathf.Sqrt(Mathf.Max(.035f*f.span*f.span,reach*reach-h*h));
        if(f.transverse)
            return origin+(home-origin).normalized*f.range;
        if(n.foot && Hopping)
        {
            V goal=center;goal.y=0;
            return origin+V.ClampMagnitude(goal-origin,f.range*.72f);
        }
        if(n.foot)
        {
            // Сначала подвести основание под ЦМ, потом развести тесные
            // опоры. Предельная точка остаётся внутри досягаемости бедра.
            V goal=center;goal.y=0;
            var delta=home-centroid;
            var spread=home+V.ClampMagnitude(goal-centroid,f.span*.28f);
            float sx=Mathf.Abs(delta.x)>.12f?Mathf.Sign(delta.x):((order&1)==0?-1:1);
            float sz=Mathf.Abs(delta.z)>.12f?Mathf.Sign(delta.z):((order&2)==0?1:-1);
            spread.x+=sx*Mathf.Max(0,f.span*.18f*widthScale-Mathf.Abs(delta.x));
            if(count>2)spread.z+=sz*Mathf.Max(0,f.span*.16f-Mathf.Abs(delta.z));
            return origin+V.ClampMagnitude(spread-origin,f.range*.72f);
        }
        float side=Mathf.Abs(shoulder.x-center.x)>.28f?Mathf.Sign(shoulder.x-center.x):((order&1)==0?-1:1);
        float row=Mathf.Abs(shoulder.z-center.z)>.68f?Mathf.Sign(shoulder.z-center.z):((order&2)==0?1:-1);
        float width=palms>2?.26f:.095f;
        float length=palms>2?.34f:.09f;
        V radial=new(side*width*widthScale,0,row*length);
        V bias=V.ClampMagnitude(home-origin,f.range*.22f);
        var offset=bias+radial*f.span;
        // На двух кистях длинной базы нет. Ставим их ближе к поперечной
        // оси центра масс, чтобы корпус на каждом шаге не клевал вперёд.
        if(count==2 && palms==2)offset.z=center.z-origin.z;
        return origin+V.ClampMagnitude(offset,f.range*.65f);
    }
}
