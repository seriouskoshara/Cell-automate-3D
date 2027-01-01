using System.Collections.Generic;
using UnityEngine;

internal sealed partial class ActorCombat
{
    internal VillageHorizon horizon;
    internal DistantCover cover;
    VillagePopulation.Creature aimed;
    internal float FarRangeCells=>population?.Run==true && horizon?.Ready==true ? VillageHorizon.Range/vs : 0;

    // Выход из загруженного прямоугольника. Внутри него остаются
    // настоящие разрушаемые клетки, стекло, двери и движущиеся тела.
    float WindowExit(Ray ray)
    {
        float Axis(float p,float d,int min,int max)=>d==0?float.PositiveInfinity:
            (vs*(d>0?max:min)-p)/d;
        return Mathf.Min(Axis(ray.origin.x,ray.direction.x,w.MinX,w.MaxX),
                         Axis(ray.origin.z,ray.direction.z,w.MinZ,w.MaxZ));
    }

    internal bool FarAim(Ray ray,out Vector3 point)
    {
        point=default;
        aimed=null;
        if(FarRangeCells<=0)return false;
        float distance=VillageHorizon.Range;
        var target=horizon.Target(population,ray,ref distance,true);
        if(target==null)return false;
        float edge=WindowExit(ray);
        if(!SightLine.Clear(w,reg,vs,ray.origin,ray.GetPoint(Mathf.Min(edge,distance)-.002f),out _,bullet:true))return false;
        if(Blocked(ray,edge,distance))return false;
        point=ray.GetPoint(distance)/vs;
        aimed=target;
        return true;
    }

    internal void PrepareDistantShot(Vector3 aimCells)
    {
        if(aimed!=null && aimed.body==null && FarRangeCells>0 &&
           (aimed.position-aimCells*vs).sqrMagnitude<64)
            population.PrepareShot(aimed);
    }

    // Вход и выход баллистики в клетках. Точка наведения не фиксирует
    // жертву. За время полёта она может сместиться, уснуть или проснуться.
    internal bool FarHit(Vector3 from,Vector3 to,Vector3 velocity,GunRound round)
    {
        if(FarRangeCells<=0)return false;
        Vector3 step=to-from;
        float distance=step.magnitude*vs;
        if(distance<.00001f)return false;
        var ray=new Ray(from*vs,step);
        var target=horizon.Target(population,ray,ref distance,false);
        float start=w.ContainsXZ(Mathf.FloorToInt(from.x),Mathf.FloorToInt(from.z)) ? WindowExit(ray) : 0;
        if(Blocked(ray,start,distance))return true;
        if(target==null)return false;
        int version=target.life.HitVersion;
        if(!population.HitDistant(target,ray.GetPoint(distance)/vs,velocity,round))return false;
        if(target.life.HitVersion!=version)effects?.hitActor?.Invoke();
        return true;
    }

    bool Blocked(Ray ray,float start,float distance)
    {
        if(start>=distance)return false;
        var a=ray.GetPoint(start);
        if(cover?.Blocks(a/vs,ray.GetPoint(distance)/vs,w.panes)==true)return true;
        ray.origin=a;
        return BodyManager.InWorld(w)?.DistantObstacle(ray,distance-start)==true ||
               horizon.Occluded(ray,distance-start,cover);
    }
}

internal sealed partial class VillageHorizon
{
    // Квадраты сгруппированы по объектам при построении меша. Два уровня
    // ограничивающих объёмов дополняются по мере отрисовки.
    // Повторные запросы ничего не выделяют и не обращаются к архиву.
    const int Group=12*6,Page=16;
    readonly List<Bounds> obstacles=new(),pages=new();

    // Собираем индекс порциями, пока игрок осматривается. Если выстрел
    // произошёл сразу после сдвига, остаток достроится при первом луче.
    void IndexGeometry(int budget=int.MaxValue)
    {
        if(obstacles.Count==0)pages.Clear();
        for(int start=obstacles.Count*Group;start<indices.Count && budget-->0;start+=Group)
        {
            Vector3 lo=positions[indices[start]],hi=lo;
            int stop=Mathf.Min(start+Group,indices.Count);
            for(int j=start;j<stop;j+=6)
            {
                // Quad записывает a,b,c,a,c,d.
                Include(positions[indices[j]]);
                Include(positions[indices[j+1]]);
                Include(positions[indices[j+2]]);
                Include(positions[indices[j+5]]);
            }
            void Include(Vector3 p)
            {
                if(p.x<lo.x)lo.x=p.x;else if(p.x>hi.x)hi.x=p.x;
                if(p.y<lo.y)lo.y=p.y;else if(p.y>hi.y)hi.y=p.y;
                if(p.z<lo.z)lo.z=p.z;else if(p.z>hi.z)hi.z=p.z;
            }
            var b=new Bounds((lo+hi)*.5f,hi-lo+Vector3.one*.002f);
            if(obstacles.Count%Page==0)pages.Add(b);
            else
            {
                int i=pages.Count-1;
                var page=pages[i];page.Encapsulate(b);pages[i]=page;
            }
            obstacles.Add(b);
        }
    }

    internal bool Occluded(Ray ray,float end,DistantCover cover=null)
    {
        if(obstacles.Count*Group<indices.Count)IndexGeometry();
        Vector3 a=ray.origin,b=ray.GetPoint(end);
        var span=new Bounds((a+b)*.5f,Vector3.Max(a,b)-Vector3.Min(a,b)+Vector3.one*.002f);
        for(int p=0;p<pages.Count;p++)
        {
            if(!span.Intersects(pages[p]))continue;
            int last=Mathf.Min(obstacles.Count,(p+1)*Page);
            for(int group=p*Page;group<last;group++)
            {
                if(!span.Intersects(obstacles[group]))continue;
                int stop=Mathf.Min(indices.Count,(group+1)*Group);
                for(int j=group*Group;j<stop;j+=3)
                    if(Crosses(ray,end,indices[j],indices[j+1],indices[j+2],cover))return true;
            }
        }
        return false;
    }

    bool Crosses(Ray ray,float end,int i,int j,int k,DistantCover cover)
    {
        var a=positions[i];
        var edge=positions[j]-a;
        var side=positions[k]-a;
        var p=Vector3.Cross(ray.direction,side);
        float det=Vector3.Dot(edge,p);
        if(Mathf.Abs(det)<.000001f)return false;
        var offset=ray.origin-a;
        float u=Vector3.Dot(offset,p)/det;
        if(u<0 || u>1)return false;
        var q=Vector3.Cross(offset,edge);
        float v=Vector3.Dot(ray.direction,q)/det;
        if(v<0 || u+v>1)return false;
        float t=Vector3.Dot(side,q)/det;
        if(t<0 || t>end)return false;
        if(cover?.Known(ray.GetPoint(t)/unit)==true)return false;
        if(tones[i].z==Picket)
        {
            var n=Vector3.Cross(edge,side);
            var point=ray.GetPoint(t);
            float along=(Mathf.Abs(n.z)>Mathf.Abs(n.x)?point.x:point.z)/unit;
            if(Mathf.Repeat(along*.5f,1)<.4f)return false;
        }
        return true;
    }
}
