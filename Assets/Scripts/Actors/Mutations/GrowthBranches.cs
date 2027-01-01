using System.Collections.Generic;
using UnityEngine;
using K=GrowthKind;
using V=UnityEngine.Vector3;
using Node=GrowthBody.Node;
using Input=BlockRig.Input;

internal sealed partial class GrowthMotion
{
    const float Tau=2*Mathf.PI;
    readonly List<Branch> branches=new();

    sealed class Branch
    {
        internal Node node;
        internal int depth,side;
        internal bool held;
        internal float seed;
        internal V angle,velocity,hinge,axis;

        // Точное затухание критически демпфированной пружины на интервале dt.
        internal void Follow(V target,float rate,float dt)
        {
            V delta=angle-target;
            V impulse=(velocity+rate*delta)*dt;
            float decay=Mathf.Exp(-rate*dt);
            angle=target+(delta+impulse)*decay;
            velocity=(velocity-rate*impulse)*decay;
        }
    }

    void AddBranch(GrowthBody body,Node n)
    {
        if(n.kind is not (K.Wing or K.Tentacle or K.Tongue or K.Arm or K.Forearm or K.Hand or
            K.Leg or K.Shin or K.Foot or K.Spider or K.Jaw or K.Pincer or K.Mouth or K.Neck or K.Head or K.Eye or
            K.Joint or K.Fork or K.Torso or K.Finger or K.Ear or K.Plant or K.Hair or K.Sac))return;
        var root=n;
        int depth=0;
        while(root.parent>=32 && body.nodes.TryGetValue(root.parent,out var parent) &&
            parent.kind==root.kind && parent.program==root.program)
        {root=parent;depth++;}
        var b=new Branch{node=n,depth=depth,side=n.side<0?-1:1,seed=root.id*2.39996f};
        if(n.kind is K.Arm or K.Forearm or K.Hand or K.Leg or K.Shin or K.Foot)
        {
            b.axis=n.axis.sqrMagnitude>.01f?n.axis.normalized:(n.bounds.center-n.pivot).normalized;
            if(n.side==0 && Mathf.Abs(b.axis.x)>.1f)b.side=b.axis.x<0?-1:1;
            // Сегменты одной конечности двигаются одной волной.
            if(n.parent>=32 && n.kind is K.Forearm or K.Hand or K.Shin or K.Foot)
                for(int i=branches.Count-1;i>=0;i--)
                    if(branches[i].node.id==n.parent){b.seed=branches[i].seed;b.side=branches[i].side;break;}
        }
        if(n.kind==K.Wing)b.side=n.bounds.center.x<n.pivot.x?-1:1;
        if(n.kind is K.Jaw or K.Mouth or K.Pincer)
        {
            // Реальная плоскость раскрытия пары, в том числе у боковой пасти.
            for(int i=branches.Count-1;i>=0;i--)
            {
                var other=branches[i];
                var a=other.node;
                if(a.program!=n.program || a.parent!=n.parent || a.pivot!=n.pivot || other.hinge!=V.zero)continue;
                b.hinge=V.Cross(a.bounds.center-a.pivot,n.bounds.center-n.pivot).normalized;
                other.hinge=-b.hinge;
                b.seed=other.seed;
                break;
            }
        }
        branches.Add(b);
    }

    void AdvanceBranches(in Input p,float dt,bool flying,int attacker,Quaternion inverse,int strikeDepth)
    {
        float speed=p.speed,cycle=Tau*p.phase;
        float impact=p.hit.drop+p.landing+.5f*p.recoil;
        float stroke=Mathf.Sin(Tau*p.swimPhase);
        V down=inverse*V.down,front=inverse*V.forward;
        foreach(var b in branches)
        {
            var n=b.node;
            if(!n.Works)continue;
            bool strikes=(p.thrust>0 || p.windup>0) && (attacker==0 || owner.Linked(attacker,n.id) ||
                n.kind==K.Pincer && n.program=="MawTail" && n.parent==attacker ||
                n.kind is K.Jaw or K.Pincer or K.Mouth && owner.nodes.TryGetValue(attacker,out var jaw) &&
                jaw.parent==n.parent && jaw.kind==n.kind && jaw.pivot==n.pivot);
            float windup=strikes?p.windup:0,thrust=strikes?p.thrust:0;
            float attack=thrust-.58f*windup;
            int side=b.side;
            float breath=Mathf.Sin(p.time*2.15f+b.seed);
            float sway=side*speed*Mathf.Cos(cycle);
            float rate=19;
            V goal;
            switch(n.kind)
            {
                case K.Tentacle:case K.Tongue:
                    // Волна проходит по цепочке от корня к концу. На повороте
                    // основание следует за корпусом, кончик запаздывает.
                    float lag=b.depth*.76f;
                    float t=p.time*(n.kind==K.Tongue?5.7f:2.55f)+b.seed-lag;
                    float wave=Mathf.Sin(t)*(4+3*speed)+speed*5*Mathf.Sin(cycle-lag);
                    float bend=Mathf.Cos(.73f*t-lag*.55f)*4-6*p.turn-3*speed*p.direction.x;
                    float curl=7*windup-10*thrust+impact*6;
                    if(strikes && strikeDepth>0 && thrust>0)
                    {
                        // Один изгиб проходит к концу атакующей ветви
                        // (PMID 8929436). На пике звенья расправляются.
                        float phase=Mathf.Clamp01(thrust);
                        float section=b.depth/(float)strikeDepth;
                        float pulse=Mathf.Max(0,1-Mathf.Abs(phase-section)*3);
                        curl+=11*pulse*pulse*(4*phase*(1-phase));
                    }
                    V axis=n.axis.sqrMagnitude>.01f?n.axis.normalized:V.forward;
                    V force=V.up*(wave+curl)+V.right*(bend+p.swim*6*stroke)+V.forward*(speed*4+curl);
                    goal=V.Cross(axis,force);
                    rate=Mathf.Max(11,24-b.depth*1.6f);
                    break;
                case K.Wing:
                    bool fin=n.program is "Fin" or "Leaf";
                    float effort=fin?p.swim:flying?1-.69f*p.dive:p.air+speed*.26f;
                    float flap=Mathf.Sin(p.time*(fin?6:flying?26:12))*(fin?17:31)*effort;
                    float open=4*Mathf.Sin(p.time*2.2f)+flap+22*windup-17*thrust-13*impact;
                    goal=new V(-11*speed+6*stroke*p.swim,side*(15*speed+10*p.air),side*open-13*p.turn);
                    rate=34;
                    break;
                case K.Spider:
                    // Свободные паучьи лапы нащупывают опору каскадом,
                    // пришедшие в контакт ниже получают точную цель IK.
                    float probe=cycle+b.seed-b.depth*.87f;
                    float feel=Mathf.Sin(probe)*(speed*12+4*p.swim)+4*breath;
                    goal=new V(feel+9*attack,side*(6*speed*Mathf.Cos(probe)-5*p.turn),
                        side*((b.depth==1?1:-1)*(7+feel+9*windup)+8*p.air));
                    break;
                case K.Jaw:case K.Mouth:case K.Pincer:
                    goal=b.hinge*(2+2*breath+21*windup-8*thrust+6*impact);
                    rate=35;
                    break;
                case K.Neck:case K.Head:case K.Eye:
                    float focus=1-p.aim;
                    float scan=focus*Mathf.Sin(.84f*p.time+b.seed)*Mathf.Sin(1.7f*p.time);
                    goal=new V(-p.pitch*p.aim*.48f+breath*3+attack*15,
                        17*scan+15*p.turn,-5*scan+3*sway)-p.hit.torso*.32f;
                    break;
                case K.Arm:case K.Leg:
                {
                    // Свободную конечность тянет вниз в пространстве шага.
                    // Поворачиваем поперёк оси роста, иначе боковая рука
                    // лишь скручивается вокруг собственного плеча.
                    bool arm=n.kind==K.Arm;
                    float stride=(arm?-1:1)*side*speed*Mathf.Cos(cycle+.32f*Mathf.Sin(b.seed));
                    float free=(b.held?0:1)*swing;
                    V travel=front*(p.direction.z*(23+12*p.run))+V.right*(18*p.direction.x);
                    V target=down*(43+3*breath)+front*((arm?-11:15)+5*breath)+travel*stride+
                        V.right*(side*(6+9*speed+9*p.air)-9*p.turn);
                    goal=V.Cross(b.axis,target*free+front*(52*attack-23*impact-33*p.swim*stroke))-
                        V.up*(side*12*windup);
                    rate=17;
                    break;
                }
                case K.Forearm:case K.Shin:
                {
                    bool arm=n.kind==K.Forearm;
                    float delay=side*speed*Mathf.Cos(cycle+.32f*Mathf.Sin(b.seed)-.65f);
                    float curlAngle=arm?22+4*breath+21*speed-12*delay:27+5*breath+12*speed+17*delay;
                    float sign=arm?-1:1;
                    float free=b.held?0:swing;
                    goal=V.right*(sign*(free*curlAngle+19*p.air+18*p.swim*(1+stroke*side))-
                        40*windup+8*thrust)+V.Cross(b.axis,front)*((arm?1:-1)*free*15);
                    if(n.program=="Reverse")goal=-goal;
                    rate=14;
                    break;
                }
                case K.Hand:case K.Foot:
                    goal=new V(6*breath+11*sway+(n.hand?10:-12),4*breath,side*7*p.turn)*
                        (b.held?0:swing)-V.right*(18*attack);
                    rate=12;
                    break;
                case K.Finger:
                    goal=new V(-6-4*breath-25*windup-16*p.aim,side*3*breath,0);
                    break;
                case K.Fork:case K.Joint:case K.Torso:
                    goal=(new V(3*breath+5*attack,10*p.turn-5*sway,4*sway)-counterTilt*.65f)/
                        (1+b.depth);
                    break;
                case K.Ear:case K.Hair:case K.Sac:case K.Plant:
                    goal=new V(1.7f*breath+3*sway,side*3*p.turn,side*2*breath);
                    rate=n.kind==K.Ear?24:12;
                    break;
                default:
                    goal=new V(3*breath+13*sway-14*p.air+11*p.swim*stroke*side,side*5*p.turn,
                        side*(3+4*speed+3*breath));
                    break;
            }
            // Лёгкие концы запаздывают при смене направления. Переводим
            // инерцию в локальные оси крепления, в том числе у боковых ветвей.
            if(posed.TryGetValue(n.parent,out var parent))
            {
                var axisLocal=(n.bounds.center-n.pivot).normalized;
                var trailing=-acceleration*.11f-p.hit.shift*13;
                goal+=V.Cross(axisLocal,Quaternion.Inverse(parent.rotation)*trailing);
            }
            b.Follow(goal,rate*Mathf.Lerp(.54f,1,Strength(n)),dt);
        }
    }

    void PoseBranches(GrowthBody body,Dictionary<int,V> angles)
    {
        foreach(var b in branches)
        {
            var n=b.node;
            if(!body.Usable(n.id))continue;
            angles[n.id]=V.Max(n.low,V.Min(n.high,b.angle*Strength(n)));
        }
    }

    static void ReachGun(BlockModel model,GrowthBody body,GrowthMotor motor,in Input p,Dictionary<int,V> angles)
    {
        if(p.aim>0 && motor.hand>=32 && body.Usable(motor.hand))
        {
            var hand=body.nodes[motor.hand];
            V mount=body.nodes.TryGetValue(14,out var chest)?chest.bounds.center:motor.center;
            V goal=mount+V.up*1.1f+Quaternion.Euler(-p.pitch,0,0)*V.forward*2.7f;
            Reach(model,body,hand,goal,p.aim,angles);
        }
    }

    // Направление выпада задаётся в пространстве движения даже у перевёрнутого
    // тела. Штатный кулак стоящего человека и укус животного уже ведёт их риг.
    static void PoseStrike(BlockModel model,GrowthBody body,GrowthMotor motor,BlockRig rig,in Input p,
        Dictionary<int,V> angles,V? targetPoint)
    {
        int id=motor.attacker;
        if(!body.Usable(id))return;
        var n=body.nodes[id];
        if(targetPoint.HasValue)
        {
            // Плечо опережает разгибание локтя. Доводим кисть к
            // контакту после начала поворота корпуса (PMID 29192550).
            if(p.thrust>0)
            {
                float extension=n.hand && id<32?Mathf.InverseLerp(.14f,1,p.thrust):p.thrust;
                AimStrike(model,body,motor,rig,n,targetPoint.Value,Mathf.SmoothStep(0,1,extension),angles);
            }
            return;
        }
        if(!body.human && id==rig.head)return;
        if(body.human && n.hand && id<32 && motor.angle<=1 && p.weaponHidden)return;
        float weight=Mathf.Clamp01(p.windup+p.thrust)*Strength(n);
        V swing=new V(n.side*.19f,.44f*p.windup+.28f*p.thrust,p.thrust-.54f*p.windup);
        V delta=Quaternion.Inverse(motor.Pose)*swing;
        V point=model.JointPose(id,angles).MultiplyPoint3x4(n.bounds.center);
        V goal=point+delta*(n.foot?3.5f:2.7f);
        // The arched tail starts beside the head. Aim its grip along the
        // attacker's forward axis instead of lunging beside the victim.
        if(n.hand && n.program is "MawTail" or "LashArms")
        {
            var trunk=body.nodes[body.human?14:AnimalModel.Body];
            V centre=model.JointPose(trunk.id,angles).MultiplyPoint3x4(trunk.bounds.center);
            V target=centre+Quaternion.Inverse(motor.Pose)*V.forward*(body.human?9.5f:4.5f);
            goal=V.Lerp(goal,target,p.thrust);
        }
        if(id<32 && (n.hand || n.foot))
        {
            var chain=id==rig.leftArm.end?rig.leftArm:id==rig.rightArm.end?rig.rightArm:
                id==rig.leftLeg.end?rig.leftLeg:rig.rightLeg;
            V pole=n.hand?V.back+V.right*n.side:V.forward;
            BlockRig.Solve(model,angles,chain,goal+n.pivot-n.bounds.center,pole,Quaternion.identity,weight);
        }
        else Reach(model,body,n,goal,weight,angles,true);
    }

    static void AimStrike(BlockModel model,GrowthBody body,GrowthMotor motor,BlockRig rig,Node tip,
        V target,float weight,Dictionary<int,V> angles)
    {
        int id=tip.id;
        var plan=motor.strikePlan;
        if(id<32 && (tip.hand || tip.foot))
        {
            var chain=id==rig.leftArm.end?rig.leftArm:id==rig.rightArm.end?rig.rightArm:
                id==rig.leftLeg.end?rig.leftLeg:rig.rightLeg;
            if(chain.Valid(model))
            {
                var a=body.nodes[chain.upper];
                V from=model.JointPose(a.parent,angles).MultiplyPoint3x4(a.pivot);
                V axis=tip.bounds.center-tip.pivot;
                var rotation=axis.sqrMagnitude>.00001f && (target-from).sqrMagnitude>.00001f?
                    Quaternion.FromToRotation(axis,target-from):Quaternion.identity;
                V pole=tip.hand?V.back+V.right*tip.side:V.forward;
                BlockRig.Solve(model,angles,chain,target-rotation*axis,pole,rotation,weight);
                return;
            }
        }
        // У хвоста-хватателя контактируют обе створки за последним суставом.
        // У пасти ведём к цели шею и голову, сохраняя раскрытие обеих челюстей.
        var end=tip;
        V point=model.JointPose(id,angles).MultiplyPoint3x4(tip.bounds.center);
        if(plan.jawA!=0 && plan.jawB!=0 && body.Usable(plan.jawA) && body.Usable(plan.jawB))
        {
            var a=body.nodes[plan.jawA];var b=body.nodes[plan.jawB];
            point=(model.JointPose(a.id,angles).MultiplyPoint3x4(a.bounds.center)+
                model.JointPose(b.id,angles).MultiplyPoint3x4(b.bounds.center))*.5f;
            if(tip.program!="MawTail" && body.nodes.TryGetValue(tip.parent,out var parent))end=parent;
        }
        Reach(model,body,end,target,weight,angles,true,point);
    }

    // Короткая или нестандартная цепочка. Ось и пределы каждого сустава
    // локальные, поэтому переносим цель в уже повёрнутую систему родителя.
    static void Reach(BlockModel model,GrowthBody body,Node end,V goal,float weight,Dictionary<int,V> angles,
        bool includeNative=false,V? contact=null)
    {
        V point=contact??model.JointPose(end.id,angles).MultiplyPoint3x4(end.bounds.center);
        goal=V.Lerp(point,goal,weight);
        if((point-goal).sqrMagnitude<.0004f)return;
        // На обратном проходе вращение дочернего звена не меняет
        // родителя. Собираем матрицы один раз за проход от основания.
        System.Span<int> chain=stackalloc int[8];
        System.Span<Matrix4x4> parents=stackalloc Matrix4x4[8];
        int count=0;
        var link=end;
        while(count<chain.Length)
        {
            if(link.id<32 && (!includeNative || link.id==(body.human?14:AnimalModel.Body)))break;
            chain[count++]=link.id;
            if(!body.nodes.TryGetValue(link.parent,out link))break;
            if(end.foot && link.kind is not (K.Leg or K.Shin or K.Spider or K.Plant or K.Joint))break;
        }
        if(count==0)return;
        var basis=model.JointPose(body.nodes[chain[count-1]].parent,angles);
        for(int pass=0;pass<(contact.HasValue?8:5);pass++)
        {
            var frame=basis;
            for(int i=count-1;i>=0;i--)
            {
                parents[i]=frame;
                if(i==0 || !angles.TryGetValue(chain[i],out V angle))continue;
                var part=model.GetPart(chain[i]);
                if(part==null)continue;
                var q=Quaternion.Euler(part.Limit(angle));
                frame*=Matrix4x4.TRS(part.pivot-q*part.pivot,q,V.one);
            }
            for(int i=0;i<count;i++)
            {
                if((point-goal).sqrMagnitude<.0004f)return;
                var n=body.nodes[chain[i]];
                var parent=parents[i];
                V pivot=parent.MultiplyPoint3x4(n.pivot);
                V from=point-pivot,to=goal-pivot;
                if(from.sqrMagnitude>.00001f && to.sqrMagnitude>.00001f)
                {
                    var rotation=parent.rotation;
                    var inv=Quaternion.Inverse(rotation);
                    var q=Quaternion.FromToRotation(inv*from,inv*to);
                    angles.TryGetValue(n.id,out V current);
                    var change=Quaternion.RotateTowards(Quaternion.identity,q,23*Strength(n));
                    var original=Quaternion.Euler(current);
                    var a=(change*original).eulerAngles;
                    for(int j=0;j<3;j++)a[j]=Mathf.Clamp(Mathf.DeltaAngle(0,a[j]),n.low[j],n.high[j]);
                    angles[n.id]=a;
                    var turn=Quaternion.Euler(a)*Quaternion.Inverse(original);
                    point=pivot+rotation*(turn*(inv*from));
                }
            }
        }
    }
}
