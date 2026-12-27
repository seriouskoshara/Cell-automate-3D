using UnityEngine;

// Модель остаётся в мире без ходьбы, контактов и участия в бою.
// При выгрузке сохраняются только положение и ход падения.
internal sealed class FallenBody
{
    readonly float vs;
    readonly Quaternion upright;
    readonly Vector3 direction;
    Vector3 feet;
    float progress, speed, probeDelay;
    Renderer[] surfaces;
    PlayerController body;
    internal bool Visible => body != null;

    internal FallenBody(PlayerController source,float voxelSize,bool animal=false)
    {
        vs=voxelSize;
        feet=source.pos;
        upright=source.Visual.rotation;
        var push=Vector3.ProjectOnPlane(source.life.Last.impulse,Vector3.up);
        var preferred=animal ? source.Visual.right : -source.Visual.forward;
        if(Vector3.Dot(preferred,push)<0) preferred=-preferred;
        // Выбираем свободную сторону, чтобы голова не оказалась за стеной.
        float best=-1;
        for(int i=0;i<4;i++)
        {
            var dir=Quaternion.AngleAxis(90*i,Vector3.up)*preferred;
            float clear=0;
            while(clear<source.height)
            {
                var cell=Vector3Int.FloorToInt((feet+dir*clear)/vs+Vector3.up*.01f);
                if(source.SolidCell(cell.x,cell.y,cell.z)) break;
                clear+=vs;
            }
            if(clear<=best) continue;
            best=clear;
            direction=dir;
            if(clear>=source.height) break;
        }
        Attach(source);
    }

    internal void Attach(PlayerController source)
    {
        body=source;
        if(body.Actor) new WeaponMount(body.Actor).SetVisible(false);
        else body.Visual.localScale=new Vector3(body.radius*2,body.height*.5f,body.radius*2);
        surfaces=body.Visual.GetComponentsInChildren<Renderer>();
        Pose();
    }

    internal void Unload()
    {
        body?.Dispose();
        body=null;
        surfaces=null;
    }

    void Pose()
    {
        // У блочной модели начало координат в стопах, у капсулы в центре.
        var root=body.Visual;
        if(body.Actor) body.Actor.FallPose(progress);
        float angle=90*progress*progress;
        var turn=Quaternion.AngleAxis(angle,Vector3.Cross(Vector3.up,direction));
        var origin=body.Actor ? feet : feet+turn*Vector3.up*(body.height*.5f);
        root.SetPositionAndRotation(origin,turn*upright);
        float bottom=float.PositiveInfinity;
        foreach(var part in surfaces) bottom=Mathf.Min(bottom,part.bounds.min.y);
        if(surfaces.Length>0) root.position+=Vector3.up*(feet.y-bottom);
    }

    bool Supported(int y)
    {
        float length=body.height*Mathf.Sin(progress*progress*Mathf.PI*.5f);
        for(int i=0;i<=2;i++)
        {
            var p=(feet+direction*(length*(.15f+.35f*i)))/vs;
            if(body.SolidCell(Mathf.FloorToInt(p.x),y,Mathf.FloorToInt(p.z))) return true;
        }
        return false;
    }

    internal void Step(float dt)
    {
        if(dt<=0) return;
        // После приземления достаточно изредка проверять, не разрушен ли пол.
        probeDelay-=dt;
        if(probeDelay>0) return;
        bool turning=progress<1;
        progress=Mathf.Min(1,progress+dt/.48f);
        float previous=feet.y;
        speed=Mathf.Min(40,speed+25*dt);
        float next=previous-speed*dt;
        for(int y=Mathf.FloorToInt(previous/vs+.001f)-1;y>=Mathf.FloorToInt(next/vs);y--)
        {
            if(!Supported(y)) continue;
            next=(y+1)*vs;
            speed=0;
            if(progress>=1) probeDelay=.25f;
            break;
        }
        feet.y=next;
        if(turning || next!=previous) Pose();
    }
}
