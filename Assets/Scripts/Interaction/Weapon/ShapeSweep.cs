using UnityEngine;
using Unity.Collections;

// Вращение фиксировано на отрезке. Пересекаем интервалы движения по 15 разделяющим
// осям двух параллелепипедов. Простое касание вдоль боковой грани не задевает соседа.
internal readonly struct ShapeSweep
{
    readonly Vector3 x,y,z,half,delta,target;
    internal readonly Vector3 extent;
    const float Eps=.00001f;
    internal ShapeSweep(Quaternion rotation,Vector3 size,Vector3 delta)
        :this(rotation,size,delta,Vector3.one*.5f){}
    internal ShapeSweep(Quaternion rotation,Vector3 size,Vector3 delta,Vector3 targetHalf)
    {
        x=rotation*Vector3.right; y=rotation*Vector3.up; z=rotation*Vector3.forward;
        half=size*.5f;this.delta=delta;target=targetHalf;
        extent=Abs(x)*half.x+Abs(y)*half.y+Abs(z)*half.z;
    }
    static Vector3 Abs(Vector3 a)=>new(Mathf.Abs(a.x),Mathf.Abs(a.y),Mathf.Abs(a.z));
    // Расстояние от центра пули до ближайшей точки куба. Плоскость опоры
    // позволяет продвинуться к точке встречи, не перешагивая скруглённое ребро.
    internal bool Sphere(Vector3 d,out float t,out Vector3 n)
    {
        t=0;n=-delta.normalized;
        for(int i=0;i<16;i++)
        {
            var p=delta*t-d;
            Vector3 separation=p-Vector3.Max(-target,Vector3.Min(target,p));
            float distance=separation.magnitude;
            if(distance<Eps)return true;
            n=separation/distance;
            float approach=-Vector3.Dot(n,delta);
            if(distance<half.x-Eps)return true;
            if(approach<=Eps)return false;
            if(distance-half.x<=Eps)return true;
            t+=(distance-half.x)/approach;
            if(t>1)return false;
        }
        return false;
    }
    float Radius(Vector3 a)=>Vector3.Dot(Abs(a),target)+
        Mathf.Abs(Vector3.Dot(a,x))*half.x+Mathf.Abs(Vector3.Dot(a,y))*half.y+Mathf.Abs(Vector3.Dot(a,z))*half.z;

    // Для страницы ткани движение и размеры всех 512 целей совпадают.
    // Храним проекции разделяющих осей один раз, нормаль для среза не нужна.
    internal struct CellAxes
    {
        struct Plane
        {
            public Vector3 axis;
            public float speed,radius;
        }
        FixedList512Bytes<Plane> planes;
        internal void Add(in ShapeSweep sweep,Vector3 a)
        {
            if(a.sqrMagnitude<1e-9f)return;
            float s=Vector3.Dot(a,sweep.delta),r=sweep.Radius(a);
            if(Mathf.Abs(s)<1e-7f){s=0;r-=Eps*a.magnitude;}
            else r*=Mathf.Sign(s);
            planes.Add(new Plane{axis=a,speed=s,radius=r});
        }
        internal bool Time(Vector3 d,out float enter)
        {
            enter=0;
            float exit=1.00001f;
            for(int i=0;i<planes.Length;i++)
            {
                var plane=planes[i];
                float dist=Vector3.Dot(plane.axis,d);
                if(plane.speed==0)
                {
                    if(Mathf.Abs(dist)>=plane.radius)return false;
                    continue;
                }
                enter=Mathf.Max(enter,(dist-plane.radius)/plane.speed);
                exit=Mathf.Min(exit,(dist+plane.radius)/plane.speed);
                if(exit<=enter+1e-6f)return false;
            }
            return enter<=1;
        }
    }

    internal void Prepare(ref CellAxes axes)
    {
        axes.Add(this,Vector3.right);axes.Add(this,Vector3.up);axes.Add(this,Vector3.forward);
        axes.Add(this,x);axes.Add(this,y);axes.Add(this,z);
        for(int i=0;i<3;i++)
        {
            var a=i==0?x:i==1?y:z;
            axes.Add(this,Vector3.Cross(a,Vector3.right));
            axes.Add(this,Vector3.Cross(a,Vector3.up));
            axes.Add(this,Vector3.Cross(a,Vector3.forward));
        }
    }

    bool Axis(Vector3 a,Vector3 rel,ref float enter,ref float exit,ref Vector3 normal)
    {
        if(a.sqrMagnitude<1e-9f)return true;
        float r=Radius(a);
        float d=Vector3.Dot(a,rel),s=Vector3.Dot(a,delta);
        if(Mathf.Abs(s)<1e-7f)return Mathf.Abs(d)<r-Eps*a.magnitude;
        float first=(d-Mathf.Sign(s)*r)/s,last=(d+Mathf.Sign(s)*r)/s;
        if(first>enter){enter=first;normal=-Mathf.Sign(s)*a.normalized;}
        exit=Mathf.Min(exit,last);
        return exit>enter+1e-6f;
    }
    bool Edges(Vector3 a,Vector3 d,ref float t,ref float end,ref Vector3 n)=>
        Axis(Vector3.Cross(a,Vector3.right),d,ref t,ref end,ref n) &&
        Axis(Vector3.Cross(a,Vector3.up),d,ref t,ref end,ref n) &&
        Axis(Vector3.Cross(a,Vector3.forward),d,ref t,ref end,ref n);
    internal bool Intersect(Vector3 d,out float t,out Vector3 n)
    {
        float end=1.00001f;t=0;n=-delta.normalized;
        return Axis(Vector3.right,d,ref t,ref end,ref n) &&
            Axis(Vector3.up,d,ref t,ref end,ref n) &&
            Axis(Vector3.forward,d,ref t,ref end,ref n) &&
            Axis(x,d,ref t,ref end,ref n) && Axis(y,d,ref t,ref end,ref n) &&
            Axis(z,d,ref t,ref end,ref n) && Edges(x,d,ref t,ref end,ref n) &&
            Edges(y,d,ref t,ref end,ref n) && Edges(z,d,ref t,ref end,ref n) && t<=1;
    }
}

public partial class FreeParticles
{
    // Возвращает прочность оставшегося материала, которую пришлось преодолеть.
    // Бесконечность останавливает луч даже при большом запасе энергии.
    internal float PierceCell(Vector3Int p,float power,Vector3 direction,Color light)
    {
        int i=w.Idx(p.x,p.y,p.z);
        byte m=w.g[i];
        if(m==0 || m>=reg.n || protectBottom && p.y==0 || power<=0 || power<threshold[m] ||
            float.IsInfinity(strength[m]) || w.IsMixed(i))return float.PositiveInfinity;
        // Carries означает способность удерживать примесь. Сухой блок не требует
        // места в пуле жидкостей, даже когда все физические частицы уже заняты.
        bool transfer=ops.IsLiquid(m) || ops.Carries(m) && w.mass[i]>0;
        if(transfer && count>=cap)return float.PositiveInfinity;
        float s=strength[m];
        float cost=s*(1-(dmgMat[i]==m?dmg[i]:0)/255f);
        if(s>0 && !ApplyDamage(i,m,s,power))return float.PositiveInfinity;
        if(transfer)
        {
            if(!TryAddFragment(i,direction*power))return float.PositiveInfinity;
        }
        else
        {
            RecordBreak(i);
            BreakVoxel((Vector3)p+Vector3.one*.5f,m,DebrisKind.Pierce,Vector3.zero,direction,power,1,default,light);
        }
        ClearSource(i);
        return Mathf.Max(.001f,cost);
    }

    internal void Repel(Vector3 point,float radius,float force)
    {
        for(int i=0;i<count;i++)
        {
            Vector3 d=Position(i)-point;
            if(d.sqrMagnitude>=radius*radius)continue;
            var dv=d.normalized*(force*(1-d.magnitude/radius));
            vx[i]+=dv.x;vy[i]+=dv.y;vz[i]+=dv.z;
        }
    }
}
