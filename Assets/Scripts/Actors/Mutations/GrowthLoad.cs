using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Node=GrowthBody.Node;
using Input=BlockRig.Input;

// Координаты в клетках модели после разворота GrowthMotor. Состояние пружины
// меняет только Prepare. Повторный расчёт позы для хвата не двигает тело.
internal sealed partial class GrowthMotion
{
    readonly Dictionary<int,Matrix4x4> posed=new();
    readonly List<Vector2> footprint=new();
    V massFloor,loadShift,loadSpeed,counterTilt,catchStep,travel,lastOrigin,acceleration;
    bool measured,tracking;
    internal V MassCenter {get;private set;}
    internal float Support {get;private set;}=1;
    internal float Margin {get;private set;}
    internal int Loaded {get;private set;}
    int nativeLoad;
    internal float Coverage {get;private set;}=1;
    int strikePart,firstJaw,secondJaw;

    // Фактический объём после IK и ограничений суставов, в той же системе
    // координат, что и цель. У парной пасти измеряется вся область укуса.
    internal bool TryStrikeContact(out V center,out V extents,BlockModel sampled=null,
        Dictionary<int,V> angles=null,Matrix4x4 root=default,GrowthMotor motor=null)
    {
        center=extents=default;
        int id=motor?.attacker??strikePart;
        int first=motor?.strikePlan.jawA??firstJaw,second=motor?.strikePlan.jawB??secondJaw;
        if(owner==null || id==0 || !owner.Usable(id))return false;
        if(motor==null?!measured:sampled is null || angles==null)return false;
        if(first!=0 && second!=0 && Box(first,out var a) && Box(second,out var b))
        {
            a.Encapsulate(b);
            center=a.center;extents=a.extents;
            return true;
        }
        if(!Box(id,out var part))return false;
        center=part.center;extents=part.extents;
        return true;

        bool Box(int partId,out Bounds box)
        {
            box=default;
            if(!owner.Usable(partId))return false;
            Matrix4x4 m;
            if(motor!=null)m=root*sampled.JointPose(partId,angles);
            else if(!posed.TryGetValue(partId,out m))return false;
            var bounds=owner.nodes[partId].bounds;
            V e=bounds.extents;
            V radius=new(Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z,
                Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z,
                Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z);
            box=new Bounds(m.MultiplyPoint3x4(bounds.center),2*radius);
            return true;
        }
    }

    // Удар разрешён, когда получающая вес кисть уже коснулась земли
    // с учётом ограничений суставов в последней рассчитанной позе.
    internal bool CanRelease(GrowthMotor motor)
    {
        if(motor.attackSupport==0)return true;
        if(owner==null)return false;
        foreach(int id in motor.planted)
        {
            if(id==motor.attackSupport || !owner.Usable(id))continue;
            if(id<32 && (nativeLoad&(1<<id))!=0)return true;
            var f=Anchor(id);
            // MeasurePose обновляет геометрию, а землю под текущей
            // секцией может подтвердить только Prepare на основном потоке.
            if(f!=null && !f.moving && f.touch && (f.bearingLink==0 || f.bearingLink==f.probedLink) &&
                Strength(f.end)>=.1f)return true;
        }
        return false;
    }

    void ResetLoad()
    {
        posed.Clear();
        measured=tracking=false;
        massFloor=loadShift=loadSpeed=counterTilt=catchStep=travel=acceleration=MassCenter=default;
        Support=1;Margin=0;Loaded=nativeLoad=0;
        Coverage=1;
    }

    void MeasurePose(GrowthMotor motor,Dictionary<int,V> angles,V offset,bool strike)
    {
        strikePart=motor.attacker;
        firstJaw=motor.strikePlan.jawA;secondJaw=motor.strikePlan.jawB;
        posed.Clear();
        var root=Matrix4x4.TRS(offset,motor.Pose,V.one);
        V sum=default;
        float total=0;
        foreach(var n in parts)
        {
            if(!n.present || n.volume<=0)continue;
            sum+=Frame(n).MultiplyPoint3x4(n.centroid)*n.mass;
            total+=n.mass;
        }
        measured=total>0;
        MassCenter=measured?sum/total:motor.center;
        massFloor=new V(MassCenter.x,0,MassCenter.z);
        foreach(var f in feet)
        {
            f.touch=false;
            f.bearingLink=0;
            if(!f.active || !f.valid || f.moving || !posed.TryGetValue(f.end.id,out var frame))continue;
            // Сравниваем с полом нижнюю грань повёрнутого объёма после
            // ограничений суставов. Попадания луча в пол недостаточно.
            var bounds=f.end.bounds;
            V delta=frame.MultiplyPoint3x4(bounds.center)-f.local;
            var ext=bounds.extents;
            delta.y-=Mathf.Abs(frame.m10)*ext.x+Mathf.Abs(frame.m11)*ext.y+Mathf.Abs(frame.m12)*ext.z;
            f.touch=Mathf.Abs(delta.y)<.085f && delta.x*delta.x+delta.z*delta.z<.18f*.18f;
            if(f.plan.flexRoot!=0 && (!strike || motor.attackSupport!=f.end.id))
            {
                float lowest=float.PositiveInfinity;
                var n=f.end;
                while(true)
                {
                    if(!posed.TryGetValue(n.id,out var m))break;
                    var e=n.bounds.extents;
                    float y=m.MultiplyPoint3x4(n.bounds.center).y-f.local.y-
                        Mathf.Abs(m.m10)*e.x-Mathf.Abs(m.m11)*e.y-Mathf.Abs(m.m12)*e.z;
                    if(y<lowest){lowest=y;f.bearingLink=n.id;}
                    if(n.id==f.plan.flexRoot || !owner.nodes.TryGetValue(n.parent,out n))break;
                }
                f.touch=Mathf.Abs(lowest)<.085f;
            }
        }

        Matrix4x4 Frame(Node n)
        {
            if(posed.TryGetValue(n.id,out var pose))return pose;
            pose=n.parent!=0 && owner.nodes.TryGetValue(n.parent,out var parent)?Frame(parent):root;
            if(angles.TryGetValue(n.id,out var angle) && angle!=default)
            {
                var q=Quaternion.Euler(angle);
                pose*=Matrix4x4.TRS(n.pivot-q*n.pivot,q,V.one);
            }
            return posed[n.id]=pose;
        }
    }

    void TrackMovement(float dt,Matrix4x4 world)
    {
        var origin=world.MultiplyPoint3x4(V.zero);
        var speed=world.inverse.MultiplyVector(origin-lastOrigin)/dt;
        speed.y=0;
        if(!tracking || dt>.26f || speed.magnitude>60)
        {
            travel=acceleration=default;
            speed=default;
            tracking=true;
        }
        lastOrigin=origin;
        var change=(speed-travel)*(1-Mathf.Exp(-15*dt));
        travel+=change;
        acceleration=V.Lerp(acceleration,V.ClampMagnitude(change/dt,65),1-Mathf.Exp(-13*dt));
    }

    void AdvanceLoad(GrowthMotor motor,BlockRig rig,in Input p,float dt,int released)
    {
        footprint.Clear();
        Loaded=nativeLoad=0;
        V centroid=default;
        float weight=0;
        if(measured && p.grounded && p.air<.5f && p.swim<.5f && p.climb<=0 && p.seated<.5f)
        {
            int available=0;
            foreach(int id in motor.planted)
            {
                if(id==released || !owner.Usable(id) || !posed.TryGetValue(id,out var pose))continue;
                var n=owner.nodes[id];
                V center=pose.MultiplyPoint3x4(n.bounds.center);
                float load=Strength(n);
                if(load<.1f)continue;
                bool native=id<32 && n.foot && !Rotated(motor);
                if(!native)
                {
                    var f=Anchor(id);
                    if(f==null)continue;
                    // В кадре посадки IK ещё не проверен. До следующего
                    // MeasurePose ладонь доступна, но не несёт вес.
                    if(f.moving || f.landed){if(f.reachable)available++;continue;}
                    if(!f.touch)continue;
                    if(f.bearingLink!=0 && posed.TryGetValue(f.bearingLink,out var frame))
                    {
                        n=owner.nodes[f.bearingLink];pose=frame;
                        center=pose.MultiplyPoint3x4(n.bounds.center);
                    }
                    else center=f.local;
                }
                else
                {
                    bool left=id==rig.leftLeg.end || id==rig.leftArm.end;
                    var step=rig.Animal?AnimalRig.Step(rig,p,!rig.IsLeg(id),left,out _):rig.Step(p,left);
                    if((p.unsupported&(1<<id))!=0)continue;
                    if(rig.IsLeg(id))load*=1-(left?p.hit.leftLeg:p.hit.rightLeg);
                    float ground=rig.IsLeg(id)?(left?p.leftGround:p.rightGround):
                        (left?p.frontLeftGround:p.frontRightGround);
                    if(float.IsNaN(ground))continue;
                    if(step.y>.025f){available++;continue;}
                }
                if(load<.1f)continue;
                available++;
                if(native)nativeLoad|=1<<id;
                Loaded++;
                var e=n.bounds.extents;
                var x=pose.MultiplyVector(V.right*e.x);
                var y=pose.MultiplyVector(V.up*e.y);
                var z=pose.MultiplyVector(V.forward*e.z);
                // При наклонной стойке проекция центра нижней грани
                // отличается от проекции центра кисти или стопы.
                if(Mathf.Abs(x.y)>Mathf.Abs(y.y))(x,y)=(y,x);
                if(Mathf.Abs(z.y)>Mathf.Abs(y.y))(z,y)=(y,z);
                center-=y*Mathf.Sign(y.y);
                centroid+=center*load;
                weight+=load;
                for(int i=0;i<4;i++)
                {
                    var q=center+(x*((i&1)*2-1)+z*((i&2)-1))*Mathf.Sqrt(load);
                    footprint.Add(new Vector2(q.x,q.z));
                }
            }
            // Освобождённая для выпада ладонь доступна для возврата, но не
            // расширяет площадь опоры и не даёт дополнительной нагрузки.
            if(released!=0 && Loaded>0 && motor.planted.Contains(released) && owner.Usable(released))
                available++;
            Coverage=motor.supports>0?Mathf.Clamp01(available/(float)motor.supports):0;
        }
        V target=default,tilt=default;
        Margin=-1;Support=0;catchStep=default;
        if(weight>0)
        {
            centroid=centroid/weight-massFloor;
            centroid.y=0;
            // При торможении вес продолжает идти вперёд. При разгоне
            // наклон опережает таз, шея частично компенсирует крен.
            float lever=Mathf.Clamp(MassCenter.y,.5f,9);
            V projection=massFloor+V.ClampMagnitude(travel*.033f-acceleration*(.0017f*lever),.72f);
            Margin=GrowthMotor.Margin(footprint,new Vector2(projection.x,projection.z),out var correction);
            V recover=new(correction.x,0,correction.y);
            Support=Mathf.Clamp((.62f+.21f*weight+.22f*Mathf.Clamp(Margin,-1,1))*motor.traction,.18f,1.65f);
            catchStep=V.ClampMagnitude(-recover*.55f+p.hit.shift*.6f,.46f);
            target=V.ClampMagnitude(centroid*.13f+recover*.34f,.26f);
            var lean=acceleration*.11f+recover*5;
            tilt=V.ClampMagnitude(new V(lean.z,-p.turn*5,-lean.x),9);
        }
        float rate=15+Mathf.Min(4,weight);
        var delta=loadShift-target;
        var impulse=(loadSpeed+delta*rate)*dt;
        float decay=Mathf.Exp(-rate*dt);
        loadShift=target+(delta+impulse)*decay;
        loadSpeed=(loadSpeed-rate*impulse)*decay;
        counterTilt=V.Lerp(counterTilt,Quaternion.Inverse(motor.Pose)*tilt,1-Mathf.Exp(-12*dt));
    }

    // Паузу импульс не сдвигает. Плечо удара измеряем в последней
    // рассчитанной позе, передаём угловую скорость к основанию цепи.
    internal void Strike(GrowthBody body,int part,V direction,V point,float strength)
    {
        Bind(body);
        if(!body.nodes.TryGetValue(part,out var node))return;
        if(point==default)point=posed.TryGetValue(part,out var at)
            ?at.MultiplyPoint3x4(node.bounds.center):node.bounds.center;
        while(node.id>=32 && strength>.025f)
        {
            foreach(var b in branches)if(b.node==node)
            {
                var parent=posed.TryGetValue(node.parent,out var pose)?pose:Matrix4x4.identity;
                var arm=point-parent.MultiplyPoint3x4(node.pivot);
                var axis=V.Cross(arm,direction)/Mathf.Max(.35f,arm.magnitude);
                b.velocity=V.ClampMagnitude(b.velocity+Quaternion.Inverse(parent.rotation)*axis*(1320*strength),1800);
                break;
            }
            if(!body.nodes.TryGetValue(node.parent,out node))break;
            strength*=.59f;
        }
    }
}
