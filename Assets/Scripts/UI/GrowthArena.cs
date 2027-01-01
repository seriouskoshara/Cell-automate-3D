using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

// Coordinates are local to the experiment. No layers, colliders or objects are
// registered with the scene's physics system.
internal sealed class GrowthArena
{
    internal static readonly string[] names={"Площадка","Стена","Низкий потолок","Окно","Ступень"};
    internal int room;
    internal bool walking;
    internal string result;
    internal V displacement;
    internal V? previewTarget;
    internal readonly GrowthMotion motion=new();
    internal BlockRig.Input input;
    internal bool paused,run;
    internal float rate=1,pace=1;
    internal sealed class Tuning
    {
        internal float probe=1,lift=1,stride=1,speed=1,duration=1,amplitude=1,flexion=1,swing=1;
    }
    internal Tuning tuning=new();
    internal GrowthMotor.Roles roles=new();
    BlockRig original,preview;
    // И поиск пола, и отрисовка работают с одной копией скелета полигона.
    internal BlockRig PreviewRig(BlockRig source)
    {
        if(original!=source){original=source;preview=source.Copy();}
        preview.probe=source.probe*tuning.probe;
        preview.lift=source.lift*tuning.lift;
        preview.stride=source.stride*tuning.stride;
        motion.flexion=tuning.flexion;motion.swing=tuning.swing;
        return preview;
    }
    float heading,turnTo,strike;
    ImpactMotion impact;
    internal void Hit(BlockRig rig,GrowthBody body,GrowthBody.Node n)
    {
        motion.Strike(body,n.id,V.back,default,ImpactMotion.Strength(22,2));
        impact.Strike(rig,n.id,V.back,n.bounds.center,22,2,body);
    }
    internal Quaternion Facing=>Quaternion.Euler(0,heading,0);
    internal void Pivot()=>turnTo+=90;
    internal bool Attacking=>strike>0;
    internal void Attack()=>strike=.72f;
    internal void CancelAttack()
    {
        motion.strikeTarget=null;
        strike=input.windup=input.thrust=0;
    }
    readonly System.Func<V,float> ground;
    internal GrowthArena(){ground=Ground;}
    readonly List<Bounds> solids=new();
    Mesh scenery;
    internal void Dispose(){ResidentModel.Free(scenery);scenery=null;}
    internal void Cycle()
    {
        room=(room+1)%names.Length;
        Reset();Dispose();solids.Clear();
        void Box(V center,V size)=>solids.Add(new Bounds(center,size));
        switch(room)
        {
            case 1:Box(new V(0,5,4),new V(9,10,.4f));break;
            case 2:Box(new V(0,8,2),new V(11,.35f,12));break;
            case 3:
                Box(new V(0,2,4),new V(10,4,.4f));Box(new V(0,10,4),new V(10,4,.4f));
                Box(new V(-4,6,4),new V(2,4,.4f));Box(new V(4,6,4),new V(2,4,.4f));break;
            case 4:Box(new V(0,.35f,5),new V(11,.7f,6));break;
        }
    }
    internal void Reset()
    {
        walking=paused=false;displacement=V.zero;result="";
        heading=turnTo=strike=0;
        impact=default;
        input=new BlockRig.Input{grounded=true,weaponHidden=true};
        motion.Reset();
    }

    float Ground(V point)=>room==4 && solids[0].min.z<=point.z && point.z<=solids[0].max.z &&
        Mathf.Abs(point.x)<=solids[0].extents.x?.7f:0;

    // Кадр зависит от площадки и исходных габаритов, а не от взмаха
    // крыла или поднятой ноги. При ходьбе сетка не ездит за телом.
    internal Bounds Frame(Quaternion camera,Bounds model)
    {
        var bounds=Rotate(Scenery().bounds,camera);
        model.center-=V.up*model.min.y;
        var pose=Rotate(model,camera);
        bounds.Encapsulate(pose);
        pose.center+=camera*(V.forward*5.5f);
        bounds.Encapsulate(pose);
        return bounds;
    }
    static Bounds Rotate(Bounds b,Quaternion q)
    {
        var e=b.extents;
        V Abs(V v)=>new(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
        var radius=Abs(q*V.right)*e.x+Abs(q*V.up)*e.y+Abs(q*V.forward)*e.z;
        return new Bounds(q*b.center,radius*2);
    }
    internal static float Floor(GrowthBody body,Quaternion q)
    {
        float min=float.MaxValue;
        foreach(var n in body.nodes.Values)
            if(n.present && n.volume>0)min=Mathf.Min(min,Rotate(n.bounds,q).min.y);
        return min==float.MaxValue?0:min;
    }

    bool Free(GrowthBody body,Quaternion q,V offset)
    {
        if(solids.Count==0)return true;
        offset.y-=Floor(body,q);
        q=Facing*q;
        foreach(var n in body.nodes.Values)
        {
            if(!n.present || n.volume==0)continue;
            var bounds=Rotate(n.bounds,q);bounds.center+=offset;
            foreach(var solid in solids)if(solid.Intersects(bounds))return false;
        }
        return true;
    }

    internal void Advance(GrowthBody body,GrowthMotor motor,BlockRig source,float dt)
    {
        if(dt<=0)return;
        var rig=PreviewRig(source);
        float start=heading;
        heading=Mathf.MoveTowards(heading,turnTo,dt*144);
        V old=displacement;
        Move(body,motor,dt,start);
        var delta=displacement-old;
        input.time+=dt;
        input.hit=impact.Advance(dt);
        input.stepOffset=Mathf.Clamp(input.stepOffset*Mathf.Exp(-18*dt)-delta.y,-rig.probe,rig.probe);
        delta.y=0;
        input.turn=Mathf.Lerp(input.turn,(heading-start)/(310*dt),1-Mathf.Exp(-13*dt));
        input.grounded=rig.animal!=Species.Crow;
        rig.AdvanceGait(ref input,dt,Quaternion.Inverse(Facing)*delta,1,input.grounded);
        if(strike!=.72f || motion.CanRelease(motor))
            strike=Mathf.Max(0,strike-dt/tuning.duration);
        input.windup=tuning.amplitude*Mathf.SmoothStep(0,1,(.72f-strike)/.29f)*Mathf.SmoothStep(0,1,(strike-.31f)/.12f);
        input.thrust=tuning.amplitude*Mathf.SmoothStep(0,1,(.43f-strike)/.15f)*Mathf.SmoothStep(0,1,strike/.28f);
        input.leftGround=Level(rig.leftLeg,false,true,input.leftGround);
        input.rightGround=Level(rig.rightLeg,false,false,input.rightGround);
        if(rig.Animal && !AnimalModel.Bird(rig.animal))
        {
            input.frontLeftGround=Level(rig.leftArm,true,true,input.frontLeftGround);
            input.frontRightGround=Level(rig.rightArm,true,false,input.frontRightGround);
        }
        motion.Prepare(body,motor,rig,input,dt,Matrix4x4.TRS(displacement,Facing,V.one),ground);

        float Level(BlockRig.Chain limb,bool front,bool left,float value)
        {
            if(GrowthMotion.Rotated(motor))return 0;
            if(!body.nodes.TryGetValue(limb.end,out var foot))return 0;
            V step=rig.Animal?AnimalRig.Step(rig,input,front,left,out _):rig.Step(input,left);
            float y=Ground(displacement+Facing*(foot.pivot+step))-displacement.y;
            return Mathf.Lerp(value,Mathf.Abs(y)<=rig.probe?y:0,1-Mathf.Exp(-23*dt));
        }
    }

    void Move(GrowthBody body,GrowthMotor motor,float dt,float startHeading)
    {
        motor.Step(body,dt,motion);
        V carry=Facing*motor.Carry;
        if(heading!=startHeading && !Free(body,motor.Pose,displacement+carry))
        {
            heading=turnTo=startHeading;
            result="Путь перекрыт";walking=false;return;
        }
        if(!walking)return;
        if(motor.supports==0){result="Нет доступной опоры";walking=false;return;}
        var p=displacement;
        p.z=Mathf.Min(5.5f,p.z+dt*Mathf.Min(3.2f,motor.stability+1)*pace*motor.MoveFactor*tuning.speed*(run?3.6f:1));
        if(!Free(body,motor.Pose,p+carry))
        {
            p.y+=.71f;
            if(room!=4 || motor.supports<2 || !Free(body,motor.Pose,p+carry))
            {result="Путь перекрыт";walking=false;return;}
        }
        displacement=p;
        if(p.z>=5.5f){result="Метка достигнута";walking=false;}
        else result=$"До метки {(5.5f-p.z)*body.scale*.25f:0.00} м";
    }

    internal Mesh Scenery()
    {
        if(scenery)return scenery;
        var vertices=new List<V>();var colors=new List<Color32>();var triangles=new List<int>();
        void Face(V p,V x,V y,Color32 tint)
        {
            int k=vertices.Count;
            vertices.Add(p-x-y);vertices.Add(p+x-y);vertices.Add(p+x+y);vertices.Add(p-x+y);
            for(int i=0;i<4;i++)colors.Add(tint);
            triangles.AddRange(new[]{k,k+1,k+2,k,k+2,k+3});
        }
        var grid=new Color32(54,85,91,255);
        for(int i=-7;i<=7;i++)
        {
            Face(new V(i,0,1),V.forward*7,V.right*.013f,grid);
            Face(new V(0,0,i+1),V.forward*.013f,V.right*7,grid);
        }
        Face(new V(0,room==4?.72f:.01f,5.5f),V.forward*.16f,V.right*1.1f,new Color32(240,166,57,255));
        foreach(var solid in solids)
        {
            var r=solid.extents;
            for(int axis=0;axis<3;axis++)
            {
                V x=V.zero,y=V.zero,z=V.zero;
                int a=(axis+1)%3,b=(axis+2)%3;
                x[a]=r[a];y[b]=r[b];z[axis]=r[axis];
                var tint=new Color32(99,119,124,255);
                Face(solid.center+z,x,y,tint);
                Face(solid.center-z,y,x,tint);
            }
        }
        scenery=new Mesh{name="Площадка испытаний",hideFlags=HideFlags.HideAndDontSave};
        scenery.SetVertices(vertices);scenery.SetColors(colors);scenery.SetTriangles(triangles,0);scenery.RecalculateNormals();
        return scenery;
    }
}
