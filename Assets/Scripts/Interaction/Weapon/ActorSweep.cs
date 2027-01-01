using System;
using UnityEngine;

// Проверяем сечение снаряда в системе координат сочленения. Время всегда
// выражено долей одного шага, поэтому его можно сравнивать с попаданием в стену.
internal readonly struct ActorSweep
{
    readonly Vector3 start,delta,size,scale;
    readonly Quaternion rotation;
    readonly bool sphere;
    internal readonly Bounds bounds;
    internal ActorSweep(Vector3 start,Vector3 delta,Vector3 size,Quaternion rotation,bool sphere)
        :this(start,delta,size,rotation,sphere,Vector3.one){}
    ActorSweep(Vector3 start,Vector3 delta,Vector3 size,Quaternion rotation,bool sphere,Vector3 scale)
    {
        this.start=start;this.delta=delta;this.size=size;this.rotation=rotation;this.sphere=sphere;
        this.scale=scale;
        var radius=sphere?size*.5f:new ShapeSweep(rotation,size,delta).extent;
        radius=new Vector3(radius.x/scale.x,radius.y/scale.y,radius.z/scale.z);
        bounds=new Bounds(start+delta*.5f,radius*2+new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z)));
    }
    internal ActorSweep Local(Transform part)
    {
        var inv=part.worldToLocalMatrix;
        // У животных ширина и высота модели могут отличаться. Сравниваем
        // расстояния в одинаковых единицах по трём осям сустава.
        var s=part.lossyScale;
        s=new Vector3(Mathf.Abs(s.x),Mathf.Abs(s.y),Mathf.Abs(s.z));
        return new ActorSweep(inv.MultiplyPoint3x4(start),inv.MultiplyVector(delta),
            size/s.x,Quaternion.Inverse(part.rotation)*rotation,sphere,s/s.x);
    }
    internal bool Touch(Bounds box,float limit,out float t,out Vector3 normal)
    {
        t=0;normal=default;
        if(!bounds.Intersects(box))return false;
        var sweep=new ShapeSweep(rotation,size,Vector3.Scale(delta,scale),Vector3.Scale(box.extents,scale));
        var d=Vector3.Scale(box.center-start,scale);
        return (sphere?sweep.Sphere(d,out t,out normal):sweep.Intersect(d,out t,out normal)) && t<limit;
    }
    internal Vector3 Point(Bounds box,float t)=>box.ClosestPoint(start+delta*t);
    internal void PrepareCells(ref ShapeSweep.CellAxes axes)
    {
        if(!sphere)new ShapeSweep(rotation,size,Vector3.Scale(delta,scale),scale/32).Prepare(ref axes);
    }
    internal bool TouchCell(Vector3 center,ref ShapeSweep.CellAxes axes,out float t)
    {
        var cell=new Bounds(center,Vector3.one/16);
        if(sphere)return Touch(cell,float.PositiveInfinity,out t,out _);
        t=0;
        return bounds.Intersects(cell) && axes.Time(Vector3.Scale(center-start,scale),out t);
    }
    internal struct Hit
    {
        internal float time;
        internal Vector3 point,normal;
        internal byte sample;
        internal PlayerController body;
        internal float mass;
        internal void Set(float t,Vector3 at,Vector3 n,byte material)
        {time=t;point=at;normal=n;sample=material;}
    }
}

internal sealed partial class TissueBody
{
    internal void Sweep(in ActorSweep shot,ref ActorSweep.Hit best,ShotLayers layers=default)
    {
        if(!actor || !shot.bounds.Intersects(Outside))return;
        for(int i=0;i<volumes.Length;i++)
        {
            ref readonly var v=ref volumes[i];
            var g=v.grid;
            if(!g.Available || !v.surface || !v.surface.gameObject.activeSelf)continue;
            var local=shot.Local(v.joint);
            if(!local.Touch(g.bounds,best.time,out _,out _))continue;
            float previous=best.time;
            var lo=Vector3Int.Max(g.low,Vector3Int.FloorToInt(local.bounds.min*16));
            var hi=Vector3Int.Min(g.high-Vector3Int.one,Vector3Int.FloorToInt(local.bounds.max*16));
            for(int y=lo.y&~7;y<=hi.y;y+=8)
            for(int z=lo.z&~7;z<=hi.z;z+=8)
            for(int x=lo.x&~7;x<=hi.x;x+=8)
            {
                var cell=new Vector3Int(x,y,z);
                int page=g.Index(cell);
                if(page<0 || g.pages[page]==null)continue;
                if(!layers.pages.IsCreated)SweepCells(local,g.pages[page],cell,8,ref best);
                else if(local.Touch(new Bounds(((Vector3)cell+Vector3.one*4)/16,Vector3.one*.5f),
                    best.time,out _,out _))layers.AddPage(local,i,cell,g.pages[page]);
            }
            if(best.time<previous)
            {
                best.point=v.joint.TransformPoint(best.point);
                best.normal=v.joint.TransformDirection(best.normal);
            }
        }
    }

    // Страница содержит 8³ мелких клеток. До отдельных вокселей доходим
    // только в блоках, куда фигура успеет войти до ближайшего контакта.
    static void SweepCells(in ActorSweep shot,byte[] page,Vector3Int at,int width,ref ActorSweep.Hit best)
    {
        int index=(at.x&7)+8*(at.z&7)+64*(at.y&7);
        if(width==1 && page[index]==0)return;
        var span=Vector3.one*(width/16f);
        var box=new Bounds((Vector3)at/16f+span*.5f,span);
        if(!shot.Touch(box,best.time,out float t,out var normal))return;
        if(width==1)
        {
            // Малое смещение внутрь оставляет пробу на поражённой ткани.
            best.Set(t,Vector3.Lerp(shot.Point(box,t),box.center,.05f),normal,page[index]);
            return;
        }
        int half=width/2;
        for(int i=0;i<8;i++)
            SweepCells(shot,page,at+new Vector3Int(i&1,(i>>1)&1,i>>2)*half,half,ref best);
    }
}

internal sealed partial class GrowthContact
{
    internal void Sweep(in ActorSweep shot,ref ActorSweep.Hit best)
    {
        if(!actor)return;
        if(actor.tissue!=null){actor.tissue.Sweep(shot,ref best);return;}
        if(!shot.bounds.Intersects(Outside))return;
        foreach(var pair in actor.Surfaces)
        {
            var s=pair.Value;
            if(!s || !s.sharedMesh || !s.gameObject.activeSelf || !PartRange(pair.Key,out var list))continue;
            var transform=s.transform;
            var local=shot.Local(transform);
            if(!local.Touch(s.sharedMesh.bounds,best.time,out _,out _))continue;
            foreach(int i in list)
            {
                var box=blocks[i].Box;
                if(!local.Touch(box,best.time,out float t,out var normal))continue;
                var point=Vector3.Lerp(local.Point(box,t),box.center,.05f);
                best.Set(t,transform.TransformPoint(point),transform.TransformDirection(normal),(byte)blocks[i].materialId);
            }
        }
    }
}

internal sealed partial class ActorCombat
{
    internal ActorSweep.Hit FirstActor(Vector3 start,Vector3 delta,Vector3 size,Quaternion rotation,bool sphere,
        System.Collections.Generic.HashSet<PlayerController> passed=null,int source=0,bool surfacesOnly=false)
    {
        var best=new ActorSweep.Hit{time=float.PositiveInfinity};
        if(Enemy==null && population==null)return best;
        var shot=new ActorSweep(start*vs,delta*vs,size*vs,rotation,sphere);
        void Test(PlayerController target,float mass)
        {
            if(target==null || target.life.Dead || passed?.Contains(target)==true)return;
            float prior=best.time;
            if(target.life.tissue!=null)target.life.tissue.Sweep(shot,ref best);
            else if(target.Actor && target.Actor.grown!=null)target.Actor.grown.Sweep(shot,ref best);
            else if(!surfacesOnly && shot.Touch(target.Bounds,prior,out float t,out var n))
                best.Set(t,shot.Point(target.Bounds,t),n,0);
            if(best.time<prior){best.body=target;best.mass=mass;}
        }
        Test(Enemy,1);
        if(population!=null)
        {
            foreach(var c in Candidates(shot.bounds.min/vs,shot.bounds.max/vs))
                if(c.Alive && c.id!=source)Test(c.body,c.mass);
            foreach(var f in population.fragments)Test(f.body,VillagePopulation.Fragment.Mass);
        }
        best.point/=vs;
        return best;
    }
}
