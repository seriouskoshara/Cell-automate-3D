using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

// Шарнирное тело в обобщённых координатах. Три степени свободы переноса
// принадлежат общему центру масс. Положение любого другого узла определяется
// только поворотами его предков, поэтому кости не растягиваются при контакте.
// В снимке нет Transform, Mesh и ссылок на модель выгруженной особи.
internal sealed partial class FallMotion
{
    sealed class Link
    {
        internal int id;
        internal Link parent;
        internal V anchor,localCenter,centroid,extents,low,high,angles,rest,spin;
        internal float mass,inverseMoment,compliance,gravityMoment;
        internal Matrix4x4 frame;
        internal Q local,axes;
        internal V pivot,arm,massArm,x,y,z,weighted,previousCenter,contactAxis;
        internal float branchMass,moment;
        internal bool solid;
    }

    readonly List<Link> links=new();
    readonly V scale,offset;
    readonly Q pose;
    readonly float size,cell;
    V center,velocity,omega,origin;
    Q rotation;
    Matrix4x4 inverseInertia;
    float age,still,groundTime,restTime,probeTime;
    bool sounded;
    internal bool Resting=>restTime>.1f || Sleeping;
    internal bool Sleeping {get;private set;}
    internal V Center=>center;

#if ENABLE_MONO
    // Work on a private pose. Never apply it to the player or play a sound.
    internal static void WarmUp(PlayerController source,float vs)
    {
        var motion=new FallMotion(source,vs){sounded=true};
        motion.Step(source,1f/120);
    }
#endif

    internal FallMotion(PlayerController source,float vs)
    {
        var actor=source.Actor;
        var root=source.Visual;
        cell=vs;
        size=Mathf.Max(vs,source.StandingHeight);
        rotation=root.rotation;
        if(!actor)
        {
            // У мишени без скелета только одно звено. Контакты, трение,
            // вращение и проверка опоры общие с многозвенными телами.
            scale=unit=V.one;pose=Q.identity;
            links.Add(new Link{mass=1,solid=true,local=Q.identity,
                extents=new V(source.radius,size*.5f,source.radius)});
            Launch(source,source.pos+V.up*(size*.5f));
            return;
        }
        var geometry=actor.Joint(0);
        scale=root.localScale;
        offset=geometry.localPosition;
        pose=geometry.localRotation;

        // Сначала родители, даже если части в файле записаны в другом порядке.
        var map=new Dictionary<Transform,Link>();
        Link Build(Transform joint,int id)
        {
            if(map.TryGetValue(joint,out var known))return known;
            var link=new Link{id=id,anchor=joint.localPosition,local=joint.localRotation};
            if(joint!=geometry)
            {
                var parent=joint.parent;
                var part=actor.model.GetPart(id);
                link.parent=Build(parent,parent==geometry?0:part.parentId);
                link.spin=actor.Spin(id);
                Limits(link,part,actor.model.rig);
                if(actor.growthBody!=null && actor.growthBody.nodes.TryGetValue(id,out var n))
                {
                    if(n.program=="Reverse")
                    {
                        (link.low,link.high)=(-link.high,-link.low);
                        link.rest=-link.rest;
                    }
                    // Жёсткие наросты, зубы и органы передают нагрузку
                    // своему креплению. У них нет отдельного привода.
                    if(n.kind is GrowthKind.Organ or GrowthKind.Teeth or GrowthKind.Armor or GrowthKind.Spike or
                        GrowthKind.Plate or GrowthKind.Muscle or GrowthKind.Tendon or GrowthKind.Bud)
                    {
                        link.low=link.high=link.rest=link.angles;
                        link.spin=default;link.compliance=0;
                    }
                }
            }
            map.Add(joint,link);
            links.Add(link);
            return link;
        }
        var baseLink=Build(geometry,0);
        // Массы звеньев учитывают плотность материала. После разрыва
        // считаем только оставшиеся в сетке воксели.
        float sum=0;
        foreach(var pair in actor.Surfaces)
        {
            int id=pair.Key;
            var mesh=pair.Value;
            if(!mesh || !mesh.sharedMesh || !mesh.gameObject.activeSelf)continue;
            var bounds=mesh.sharedMesh.bounds;
            if(bounds.size.sqrMagnitude<1e-8f)continue;
            float mass=bounds.size.x*bounds.size.y*bounds.size.z;
            V centroid=bounds.center;
            if(actor.growthBody!=null && actor.growthBody.nodes.TryGetValue(id,out var node))
            {
                if(!node.present || node.volume<=0)continue;
                mass=node.mass/(4096f*1000);
                centroid=node.centroid;
            }
            if(actor.tissue!=null && actor.tissue.parts.TryGetValue(id,out var grid))
            {
                if(!grid.Available)continue;
                mass=actor.tissue.Mass(grid);
            }
            var part=Build(actor.Joint(id),id);
            part.mass=Mathf.Max(.00001f,mass);
            sum+=part.mass;
            part.localCenter=bounds.center+mesh.transform.localPosition;
            part.centroid=bounds.ClosestPoint(centroid)+mesh.transform.localPosition;
            part.extents=bounds.extents;
            part.solid=true;
        }
        if(sum<=0)
        {
            baseLink.extents=V.one*.25f;
            baseLink.mass=sum=1;
            baseLink.solid=true;
        }
        foreach(var link in links)link.mass/=sum;
        unit=geometry.localScale;
        Launch(source,root.position);
    }

    void Launch(PlayerController source,V atRoot)
    {
        foreach(var link in links)if(link.solid && link.mass>=.1f)core.Add(link);
        Rebuild();
        center=atRoot-origin;
        velocity=V.ClampMagnitude(source.FallVelocity,24);
        var hit=source.life.Last;
        var force=source.life.impulse;
        var at=hit.point==default?center:hit.point;
        V lever=V.ClampMagnitude(at-center,size*.8f);
        omega=V.ClampMagnitude(inverseInertia.MultiplyVector(source.life.AngularImpulse(center,size))*.57f,8);
        // В момент потери тонуса смещённая опора тормозит ноги раньше
        // груди. Даже без удара симметричная стойка не остаётся на носках.
        V drift=V.ProjectOnPlane(velocity,V.up);
        var facing=rotation*V.forward;
        if(drift.sqrMagnitude<.025f)drift=facing+rotation*V.right*Mathf.Sin(center.x*7+center.z);
        float initial=source.Actor?1.65f:3.85f;
        omega+=V.Cross(V.up,drift.normalized)*Mathf.Lerp(initial,.38f,Mathf.Clamp01(omega.magnitude/6));
        foreach(var link in links)
        {
            if(link.id!=source.ImpactPart || link.parent==null)continue;
            float share=.48f;
            for(var p=link;p.parent!=null;p=p.parent)
            {
                var twist=V.Cross(lever-p.pivot,force)*share;
                p.spin+=V.ClampMagnitude(Q.Inverse(p.axes)*twist*p.inverseMoment,10);
                share*=.53f;
            }
        }
    }

    readonly V unit;

    static V Signed(V a)=>new(Mathf.DeltaAngle(0,a.x),Mathf.DeltaAngle(0,a.y),Mathf.DeltaAngle(0,a.z));

    static void Limits(Link l,BlockModel.Part part,BlockRig rig)
    {
        int id=l.id;
        l.low=part.lower;l.high=part.upper;
        l.compliance=1;
        void Range(V low,V high,V rest)
        {
            var a=V.Max(l.low,low);
            var b=V.Min(l.high,high);
            if(a.x<=b.x && a.y<=b.y && a.z<=b.z){l.low=a;l.high=b;}
            l.rest=V.Max(l.low,V.Min(l.high,rest));
        }
        if(rig!=null && rig.enabled)
        {
            bool leg=rig.IsLeg(id);
            bool arm=id==rig.leftArm.upper || id==rig.leftArm.middle || id==rig.leftArm.end ||
                id==rig.rightArm.upper || id==rig.rightArm.middle || id==rig.rightArm.end;
            var left=leg?rig.leftLeg:rig.leftArm;
            bool first=id==left.upper || id==left.middle || id==left.end;
            var chain=first?left:leg?rig.rightLeg:rig.rightArm;
            float side=first?-1:1;
            if(id==rig.spine)
            {
                l.compliance=rig.Animal?.05f:.27f;
                Range(new V(-23,-35,-26),new V(48,35,26),new V(12,0,0));
            }
            else if(id==rig.head)Range(new V(-45,-68,-37),new V(53,68,37),new V(13,0,0));
            else if((arm || leg) && !(rig.Animal && arm && AnimalModel.Bird(rig.animal)))
            {
                bool limb=leg || rig.Animal;
                if(id==chain.middle)
                {
                    if(leg)Range(new V(-3,-9,-7),new V(145,9,7),new V(38,0,0));
                    else Range(new V(-145,-15,-9),new V(3,15,9),new V(-31,0,0));
                }
                else if(id==chain.upper && limb)
                    Range(new V(-118,-43,-56),new V(51,43,56),new V(leg?-22:17,side*6,side*9));
                else if(id==chain.upper)
                    Range(new V(-164,-85,-115),new V(65,85,115),new V(-12,0,side*19));
                else Range(new V(-44,-34,-31),new V(48,34,31),new V(leg?-12:6,0,0));
            }
        }
        // Вариант Эйлера без переворота осей при сгибе более 90 градусов.
        V a=Signed(l.local.eulerAngles);
        V b=Signed(new V(180-a.x,a.y+180,a.z+180));
        float Error(V v)=>(v-V.Max(l.low,V.Min(l.high,v))).sqrMagnitude+.001f*v.sqrMagnitude;
        l.angles=Error(a)<=Error(b)?a:b;
    }

    // Матрицы хранят также неравномерный масштаб животных. Все плечи и
    // тензор инерции рассчитываем в мировых метрах относительно центра масс.
    void Rebuild()
    {
        var root=Matrix4x4.TRS(V.zero,rotation,scale);
        V com=default;
        foreach(var p in links)
        {
            var parent=p.parent;
            p.frame=parent==null ? root*Matrix4x4.TRS(offset,pose,unit) :
                parent.frame*Matrix4x4.TRS(p.anchor,p.local,V.one);
            p.axes=parent==null?rotation:parent.axes*parent.local;
            p.pivot=p.frame.GetColumn(3);
            p.arm=p.frame.MultiplyPoint3x4(p.localCenter);
            p.massArm=p.frame.MultiplyPoint3x4(p.centroid);
            com+=p.massArm*p.mass;
            p.x=p.frame.MultiplyVector(V.right*p.extents.x);
            p.y=p.frame.MultiplyVector(V.up*p.extents.y);
            p.z=p.frame.MultiplyVector(V.forward*p.extents.z);
        }
        origin=-com;
        Matrix4x4 tensor=Matrix4x4.identity;
        tensor.m00=tensor.m11=tensor.m22=size*size*.004f;
        foreach(var p in links)
        {
            p.pivot-=com;p.arm-=com;p.massArm-=com;
            p.weighted=p.massArm*p.mass;p.branchMass=p.mass;
            p.moment=p.mass*((p.massArm-p.pivot).sqrMagnitude+
                (p.x.sqrMagnitude+p.y.sqrMagnitude+p.z.sqrMagnitude)/3);
            Add(ref tensor,p.massArm,p.mass);
            Add(ref tensor,p.x,p.mass/3);
            Add(ref tensor,p.y,p.mass/3);
            Add(ref tensor,p.z,p.mass/3);
        }
        tensor.m10=tensor.m01;tensor.m20=tensor.m02;tensor.m21=tensor.m12;
        inverseInertia=tensor.inverse;
        for(int i=links.Count-1;i>0;i--)
        {
            var p=links[i];var parent=p.parent;
            p.inverseMoment=p.compliance/Mathf.Max(size*size*.003f,p.moment);
            // Лёгкие кисти и ступни под собственным весом продолжают
            // опускаться, когда основная масса уже остановилась.
            p.gravityMoment=p.compliance/Mathf.Max(size*size*.00045f,p.moment);
            var d=p.pivot-parent.pivot;
            parent.moment+=p.moment+d.sqrMagnitude*p.branchMass+2*V.Dot(d,p.weighted-p.pivot*p.branchMass);
            parent.branchMass+=p.branchMass;
            parent.weighted+=p.weighted;
        }
        static void Add(ref Matrix4x4 t,V v,float mass)
        {
            var w=v*mass;
            t.m00+=w.y*v.y+w.z*v.z;t.m11+=w.x*v.x+w.z*v.z;t.m22+=w.x*v.x+w.y*v.y;
            t.m01-=w.x*v.y;t.m02-=w.x*v.z;t.m12-=w.z*v.y;
        }
    }

    internal void Apply(PlayerController body)
    {
        body.Visual.SetPositionAndRotation(center+origin,rotation);
        var actor=body.Actor;
        if(!actor)return;
        var root=actor.Joint(0);
        root.SetLocalPositionAndRotation(offset,pose);
        for(int i=1;i<links.Count;i++)
        {
            var p=links[i];
            var joint=actor.Joint(p.id);
            if(joint!=root)joint.localRotation=p.local;
        }
        actor.tissue?.PoseChanged();
    }

    void Integrate(float dt,float gravity)
    {
        age+=dt;
        bool grounded=groundTime>0;
        float fade=Mathf.SmoothStep(0,1,age/.23f);
        float speed=omega.magnitude;
        if(speed>.0001f)rotation=Q.AngleAxis(speed*dt*Mathf.Rad2Deg,omega/speed)*rotation;
        float drag=Mathf.SmoothStep(0,1,restTime/.45f);
        omega*=Mathf.Exp(-(grounded?1.65f+6*drag:.15f)*dt);
        if(grounded)velocity*=Mathf.Exp(-drag*4*dt);
        velocity.y=Mathf.Max(-36,velocity.y-gravity*dt);
        center+=velocity*dt;
        for(int i=1;i<links.Count;i++)
        {
            var p=links[i];
            // При свободном падении все звенья ускоряются одинаково.
            // Когда корпус получил опору, вес свободных концов сгибает цепь.
            if(grounded)
            {
                V torque=V.Cross(p.weighted-p.pivot*p.branchMass,V.down*gravity);
                p.spin+=Q.Inverse(p.axes)*torque*(dt*Mathf.Lerp(p.inverseMoment,p.gravityMoment,drag)*.66f);
            }
            float spring=Mathf.Lerp(37,6,fade)*(1-.78f*drag);
            p.spin+=(p.rest-p.angles)*(dt*spring*Mathf.Deg2Rad);
            p.spin=V.ClampMagnitude(p.spin*Mathf.Exp(-(grounded?6+5*drag:3)*dt),13);
            V next=p.angles+p.spin*(dt*Mathf.Rad2Deg);
            for(int j=0;j<3;j++)
            {
                // Уход из экстремальной позы замаха без скачка в первом кадре.
                float lo=Mathf.Min(p.low[j],p.angles[j]+dt*270);
                float hi=Mathf.Max(p.high[j],p.angles[j]-dt*270);
                float a=Mathf.Clamp(next[j],lo,hi);
                if(a!=next[j])p.spin[j]=0;
                p.angles[j]=a;
            }
            p.local=Q.Euler(p.angles);
        }
        Rebuild();
    }
}
