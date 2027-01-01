using System.Collections.Generic;
using UnityEngine;

public partial class BodyManager
{
    // Ссылка на боксы живёт только до возврата из ActorLife.Hit. Ни сохранение
    // персонажа, ни история урона не должны удерживать геометрию Rigidbody.
    internal readonly struct Strike
    {
        internal readonly List<(int first,int last,BoxCollider box)> boxes;
        internal readonly Quaternion rotation;
        internal readonly Vector3 origin,axis;
        internal readonly float unit;

        internal Strike(List<(int first,int last,BoxCollider box)> boxes,Quaternion rotation,
            Vector3 origin,Vector3 axis,float unit)
        {
            this.boxes=boxes;this.rotation=rotation;this.origin=origin;
            this.axis=axis;this.unit=unit;
        }
    }

    struct Motion
    {
        public Body body;
        public Matrix4x4 from,to;
        public Vector3 velocity,spin,center;
        public float mass;
        public int shape;
        public bool spent;
        public Bounds bounds;
    }

    readonly List<Motion> motions=new();
    readonly List<(Body,PlayerController)> exiting=new();
    internal int MotionStep {get;private set;}

    // Обе позы взяты из того же следа, что и карта занятых клеток.
    // Позы мировые. Перестройка тела и пробуждение в новом окне сбрасывают след.
    void CaptureMotion(Body b,Matrix4x4 current)
    {
        if(!b.rb)return;
        var velocity=b.rb.linearVelocity;
        var spin=b.rb.angularVelocity;
        // Предмет мог за этот же шаг упереться в пол или отскочить от стены.
        if(b.incomingStep==MotionStep && b.incomingVelocity.sqrMagnitude>velocity.sqrMagnitude &&
            (velocity.sqrMagnitude<b.incomingVelocity.sqrMagnitude*.5f || Vector3.Dot(velocity,b.incomingVelocity)<=0) &&
            Vector3.Dot(b.incomingVelocity,current.GetColumn(3)-b.footprintMatrix.GetColumn(3))>0)
        {
            velocity=b.incomingVelocity;
            spin=b.incomingSpin;
        }
        if(velocity.sqrMagnitude+spin.sqrMagnitude*b.radius*b.radius<1e-6f)return;
        var bounds=new Bounds(b.footprintMatrix.GetColumn(3),Vector3.zero);
        bounds.Encapsulate((Vector3)current.GetColumn(3));
        bounds.Expand(2*b.radius);
        motions.Add(new Motion{body=b,shape=b.shapeRevision,from=b.footprintMatrix,to=current,
            velocity=velocity,spin=spin,center=b.rb.worldCenterOfMass,mass=b.rb.mass,bounds=bounds});
    }

    // Точный проход объединённых боксов нужен лишь вблизи персонажа.
    // Самый сильный предмет наносит один удар, независимо от числа его клеток.
    internal bool Impact(PlayerController actor,out ActorHit result,out Rigidbody source,out Strike strike)
    {
        result=default;
        source=null;
        strike=default;
        if(motions.Count==0)return false;
        var targetVelocity=actor.FallVelocity;
        var tissue=actor.life.tissue;
        var growth=actor.Actor?actor.Actor.grown:null;
        var bounds=tissue!=null?tissue.Outside:growth!=null?growth.Outside:actor.Bounds;
        int winner=-1;
        for(int i=0;i<motions.Count;i++)
        {
            var m=motions[i];
            if(m.spent || !m.bounds.Intersects(bounds))continue;
            var b=m.body;
            if(b.shapeRevision!=m.shape || !b.go || !b.go.activeInHierarchy || !b.rb ||
                actor.life.impactBody==b.rb && actor.life.impactDelay>0 ||
                b.insideAtCreation?.Contains(actor)==true || exiting.Contains((b,actor)))continue;
            var relative=m.velocity-targetVelocity;
            if(relative.magnitude+m.spin.magnitude*b.radius*2<=ActorContact.SafeSpeed)continue;
            var best=new ActorSweep.Hit{time=float.PositiveInfinity};
            var rotation=m.to.rotation;
            bool sharp=false;
            Vector3 startCenter=default;
            foreach(var entry in b.shape)
            {
                var box=entry.box;
                if(!box || !box.enabled)continue;
                var center=box.center;
                var start=m.from.MultiplyPoint3x4(center);
                var end=m.to.MultiplyPoint3x4(center);
                var path=new ActorSweep(start,end-start,box.size,rotation,false);
                if(!path.bounds.Intersects(bounds))continue;
                float previous=best.time;
                if(tissue!=null)tissue.Sweep(path,ref best);
                else if(growth!=null)growth.Sweep(path,ref best);
                else if(path.Touch(bounds,best.time,out float time,out var normal))
                    best.Set(time,path.Point(bounds,time),normal,0);
                if(best.time<previous)
                {
                    sharp=b.vox[entry.first]==reg.glass;
                    startCenter=start;
                }
                if(best.time==0)break;
            }
            if(float.IsPositiveInfinity(best.time))continue;
            var velocity=relative+Vector3.Cross(m.spin,best.point-m.center);
            // При начальном пересечении Sweep возвращает нормаль против хода.
            // Выход из персонажа не должен считаться ещё одним входом.
            if(best.time==0 && Vector3.Dot(bounds.center-startCenter,velocity)<=0)continue;
            float closing=-Vector3.Dot(velocity,best.normal);
            if(closing<=ActorContact.SafeSpeed)continue;
            var hit=ActorContact.DebrisHit(sharp,m.mass,-best.normal*closing,best.point,actor.life.bodyMass);
            if(hit.amount<=result.amount)continue;
            result=hit;
            winner=i;
            source=b.rb;
            Vector3 origin=Vector3.Lerp(m.from.GetColumn(3),m.to.GetColumn(3),best.time);
            strike=new Strike(b.shape,rotation,origin,velocity.normalized,b.vs);
        }
        if(winner<0)return false;
        // Снимок скорости сделан до отдачи. На этом шаге его нельзя потратить дважды.
        var used=motions[winner];
        used.spent=true;
        motions[winner]=used;
        return true;
    }
}
