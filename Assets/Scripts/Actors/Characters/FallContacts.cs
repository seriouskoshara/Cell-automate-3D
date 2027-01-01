using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

internal sealed partial class FallMotion
{
    struct Contact
    {
        internal Link link;
        internal V point,normal;
        internal Vector3Int voxel;
        internal float depth;
    }

    static readonly Vector3Int[] faces={Vector3Int.up,Vector3Int.down,Vector3Int.left,
        Vector3Int.right,Vector3Int.back,Vector3Int.forward};
    readonly Contact[] sides=new Contact[6];
    readonly List<Contact> contacts=new(32);
    readonly List<Vector3Int> supports=new(12);
    readonly List<Link> core=new();

    internal bool Supported(PlayerController body)
    {
        foreach(var p in supports)if(!body.SolidCell(p.x,p.y,p.z))
        {
            Sleeping=false;
            still=groundTime=restTime=probeTime=0;
            sounded=false;
            return false;
        }
        return true;
    }

    // Воксели не имеют PhysX-коллайдеров. Проверяем углы и середины
    // граней каждой ориентированной коробки. Внутренние грани сплошной
    // стены не создают толчков вдоль поверхности на границах клеток.
    void Gather(PlayerController body)
    {
        contacts.Clear();
        var probe=new PlayerController.ContactProbe(body);
        foreach(var p in links)
        {
            if(!p.solid)continue;
            System.Array.Clear(sides,0,6);
            for(int i=0;i<8;i++)
                Sample(probe,p,p.arm+p.x*((i&1)*2-1)+p.y*((i&2)-1)+p.z*((i&4)*.5f-1));
            Sample(probe,p,p.arm+p.x);Sample(probe,p,p.arm-p.x);
            Sample(probe,p,p.arm+p.y);Sample(probe,p,p.arm-p.y);
            Sample(probe,p,p.arm+p.z);Sample(probe,p,p.arm-p.z);
            for(int j=0;j<6;j++)if(sides[j].link!=null)contacts.Add(sides[j]);
        }
    }

    void Sample(in PlayerController.ContactProbe body,Link p,V point)
    {
        var world=center+point;
        var cellPoint=world/cell;
        var at=Vector3Int.FloorToInt(cellPoint);
        if(!body.SolidCell(at.x,at.y,at.z))return;
        V offset=cellPoint-(V)at-V.one*.5f;
        int side=-1;
        float depth=float.PositiveInfinity;
        for(int i=0;i<6;i++)
        {
            var n=faces[i];
            float d=.5f-V.Dot(offset,n);
            if(d>=depth || body.SolidCell(at.x+n.x,at.y+n.y,at.z+n.z))continue;
            side=i;depth=d;
        }
        if(side<0)return;
        depth*=cell;
        // У цельной мишени нет других звеньев, на которые она могла бы
        // опереться. Оставляем контакты обоих концов длинной грани.
        if(links.Count==1)
        {
            contacts.Add(new Contact{link=p,point=point,normal=faces[side],voxel=at,depth=depth});
            return;
        }
        ref var c=ref sides[side];
        if(c.link!=null && c.depth>=depth)return;
        c=new Contact{link=p,point=point,normal=faces[side],voxel=at,depth=depth};
    }

    static V Free(Link p,V torque)
    {
        // Реакция упора передаётся родителю, когда сустав исчерпал ход.
        for(int i=0;i<3;i++)
            if(torque[i]<0 && p.angles[i]<=p.low[i]+.1f || torque[i]>0 && p.angles[i]>=p.high[i]-.1f)
                torque[i]=0;
        return torque;
    }

    V Speed(in Contact c)
    {
        V v=velocity+V.Cross(omega,c.point);
        for(var p=c.link;p.parent!=null;p=p.parent)
            v+=V.Cross(p.axes*p.spin,c.point-p.pivot);
        return v;
    }

    // Эффективная масса в точке контакта включает вращение всего тела
    // и подвижность каждого сустава на пути от ударившейся части до таза.
    float Resolve(in Contact c,V n,float change,float limit)
    {
        var lever=V.Cross(c.point,n);
        var twist=inverseInertia.MultiplyVector(lever);
        float inverse=1+V.Dot(lever,twist);
        for(var p=c.link;p.parent!=null;p=p.parent)
        {
            if(p.inverseMoment==0)continue;
            // Pose and joint limits stay fixed until this impulse is applied.
            p.contactAxis=Free(p,Q.Inverse(p.axes)*V.Cross(c.point-p.pivot,n));
            inverse+=p.contactAxis.sqrMagnitude*p.inverseMoment;
        }
        float impulse=Mathf.Min(limit,change/inverse);
        velocity+=n*impulse;
        omega+=twist*impulse;
        for(var p=c.link;p.parent!=null;p=p.parent)
            if(p.inverseMoment!=0)p.spin+=p.contactAxis*(impulse*p.inverseMoment);
        return impulse;
    }

    // Предплечье, голова и свободные концы не должны свободно проходить
    // сквозь грудь. Соседние звенья на шарнире намеренно пересекаются.
    void Separate(float dt)
    {
        foreach(var a in links)
        {
            if(!a.solid || a.parent==null)continue;
            foreach(var b in core)
            {
                if(b==a || b==a.parent || b.parent==a || b.mass<a.mass)continue;
                V d=a.arm-b.arm;
                float radius=.8f*(Radius(a)+Radius(b));
                if(d.sqrMagnitude>=radius*radius || d.sqrMagnitude<1e-8f)continue;
                var push=d.normalized*((radius-d.magnitude)*70*dt);
                a.spin+=Free(a,Q.Inverse(a.axes)*V.Cross(a.arm-a.pivot,push))*a.inverseMoment*a.mass;
            }
        }
        static float Radius(Link p)=>Mathf.Sqrt(Mathf.Min(p.x.sqrMagnitude,Mathf.Min(p.y.sqrMagnitude,p.z.sqrMagnitude)));
    }

    internal void Step(PlayerController body,float dt)
    {
        // Даже при броске с высоты или сильном вращении не перескакиваем
        // через тонкий пол или стену за один такт.
        float travel=velocity.magnitude+omega.magnitude*size*.8f;
        int steps=Mathf.Clamp(Mathf.CeilToInt(travel*dt/(cell*.38f)),1,8);
        for(int i=0;i<steps && !Sleeping;i++)Substep(body,dt/steps);
    }

    void Substep(PlayerController body,float dt)
    {
        Integrate(dt,body.gravity);
        Separate(dt);
        Gather(body);
        V lo=default,hi=default;
        bool grounded=false,loaded=false;
        supports.Clear();
        float closing=0;
        V strike=default;
        foreach(var c in contacts)
        {
            V push=c.normal*c.depth;
            hi=V.Max(hi,push);lo=V.Min(lo,push);
            if(c.normal.y>.5f)
            {
                supports.Add(c.voxel);
                grounded=true;
                loaded|=c.link.mass>.075f || -c.point.y<size*.29f;
            }
            float approach=-V.Dot(Speed(c),c.normal);
            if(approach>closing && c.link.mass>.035f){closing=approach;strike=c.point;}
        }
        if(!sounded && closing>3.1f)
        {
            sounded=true;
            body.LandSound(center+strike,Mathf.Clamp01(closing/10));
        }
        // Трение Кулона ограничено нормальным импульсом. При скользящем
        // ударе об стену остаётся скорость вдоль неё. Гасим только сближение.
        for(int pass=0;pass<3;pass++)
        foreach(var c in contacts)
        {
            var normal=c.normal;
            var approach=-V.Dot(Speed(c),normal);
            if(approach<=0)continue;
            var reaction=Resolve(c,normal,approach*(approach>3?1.09f:1),32);
            var tangent=V.ProjectOnPlane(Speed(c),normal);
            if(tangent.sqrMagnitude>1e-8f)Resolve(c,-tangent.normalized,tangent.magnitude,.71f*reaction);
        }
        center+=V.ClampMagnitude(hi+lo,cell*.55f);
        velocity=V.ClampMagnitude(velocity,36);
        omega=V.ClampMagnitude(omega,12);
        groundTime=grounded ? groundTime+dt:0;
        restTime=loaded && velocity.sqrMagnitude<3 && omega.sqrMagnitude<5?restTime+dt:0;
        // Касание одной пяткой ещё не означает, что тело легло.
        if(!loaded || velocity.sqrMagnitude>1.3f || omega.sqrMagnitude>2.25f)
        {
            still=probeTime=0;
            return;
        }
        float activity=velocity.sqrMagnitude+omega.sqrMagnitude*size*size*.05f;
        foreach(var p in links)activity+=p.spin.sqrMagnitude*Mathf.Max(p.moment,p.mass*.18f);
        still=activity<.4f?still+dt:0;
        // Масса пальца или конца щупальца мала. Суммарная энергия может
        // быть низкой даже во время заметного движения этих частей.
        probeTime+=dt;
        if(probeTime<.1f)return;
        probeTime=0;
        float travel=0;
        foreach(var p in links)
        {
            if(!p.solid)continue;
            V point=center+p.arm;
            travel=Mathf.Max(travel,(point-p.previousCenter).sqrMagnitude);
            p.previousCenter=point;
        }
        float tolerance=Mathf.Lerp(.006f,.02f,Mathf.Clamp01(restTime-1))*size;
        if(travel<tolerance*tolerance && (still>.26f || restTime>1.25f && activity<.85f))
        {
            Sleeping=true;
            velocity=omega=default;
            foreach(var p in links)p.spin=default;
        }
    }
}
