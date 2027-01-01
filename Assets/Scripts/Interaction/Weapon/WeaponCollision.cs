using UnityEngine;

public partial class PlayerController
{
    // Доля свободного пути. Координаты в метрах. Объединяем соседние
    // сечения, чтобы не пропустить угол вокселя между отсчётами.
    internal float WeaponContact(Vector3 from,Vector3 to,float halfWidth,float vs)
    {
        Vector3 delta=to-from;
        int n=Mathf.Max(1,Mathf.CeilToInt(delta.magnitude/(.45f*vs)));
        var step=delta/n;
        var size=Vector3.one*(2*halfWidth)+new Vector3(Mathf.Abs(step.x),Mathf.Abs(step.y),Mathf.Abs(step.z));
        var probe=new Bounds(from,size);
        for (int i=0;i<n;i++)
        {
            probe.center=from+step*(i+.5f);
            var lo=Vector3Int.FloorToInt(probe.min/vs);
            var hi=Vector3Int.FloorToInt(probe.max/vs);
            if (BodyManager.NetBlocks(w,probe)) return (float)i/n;
            for(int y=lo.y;y<=hi.y;y++)
            for(int z=lo.z;z<=hi.z;z++)
            for(int x=lo.x;x<=hi.x;x++)
                if (SolidCell(w,reg,x,y,z,out _,this)) return (float)i/n;
        }
        return 1;
    }
}

public partial class Shooter
{
    float fallbackTuck;
    Vector3 fallbackTip,fallbackAxis;
    bool blockedTrigger;
    internal bool Obstructed => arc.obstructed;

    float FallbackClearance(Vector3 origin,Quaternion aim,float vs)
    {
        if (player.WeaponContact(origin-aim*Vector3.forward*(3*vs),origin,.48f*vs,vs)<1) return 0;
        var axis=aim*Quaternion.Euler(32*gun.OpenAmount,0,0);
        float free=1;
        for(int i=0;i<gun.Muzzles;i++)
        {
            var start=origin+axis*Vector3.right*((i-(gun.Muzzles-1)*.5f)*.65f*vs);
            free=Mathf.Min(free,player.WeaponContact(start,start+axis*Vector3.forward*(5*vs),.31f*vs,vs));
        }
        return free;
    }

    void SetObstructed(bool contact)
    {
        arc.obstructed=blockedTrigger || contact || player.ShoulderPose>.15f;
        blockedTrigger=false;
        if (arc.obstructed) gun.CancelTrigger();
    }

    internal void ResolveMounted(float dt,float vs) =>
        SetObstructed(mount.ResolvePose(player,dt,vs,gun.Muzzles));

    void DrawFallback(Vector3 muzzle,Quaternion aim,float dt,float vs)
    {
        float free=FallbackClearance(muzzle*vs,aim,vs);
        SetObstructed(free<1);
        fallbackTuck=WeaponMount.TuckAmount(fallbackTuck,free,player.ShoulderPose,dt);
        var ready=player.Visual.rotation*Quaternion.Euler(-90-32*gun.OpenAmount,0,0);
        var grip=player.Bounds.center/vs;
        grip.y=Mathf.Max(grip.y,player.pos.y/vs+3.6f);
        var rotation=Quaternion.Slerp(aim,ready,fallbackTuck);
        var origin=Vector3.Lerp(muzzle,grip,fallbackTuck);
        if (fallbackTuck>0 && FallbackClearance(origin*vs,rotation,vs)<1)
        {
            origin=free<1 ? grip : muzzle;
            rotation=free<1 ? ready : aim;
            fallbackTuck=free<1 ? 1 : 0;
        }
        fallbackAxis=rotation*Quaternion.Euler(32*gun.OpenAmount,0,0)*Vector3.forward;
        fallbackTip=(origin+fallbackAxis*5)*vs;
        proj.DrawGun(origin,rotation,vs,gun);
    }

    // Проверка в точной позе нажатия до списания патрона, вспышки и отдачи.
    bool CanShoot(Vector3 muzzle,Vector3 dir,float vs)
    {
        if (player.ShoulderPose>.15f || dir==default) return false;
        if (!mount.Ready) return FallbackClearance(muzzle*vs,Quaternion.LookRotation(dir),vs)>=1;
        player.SyncStance();
        player.Actor.PoseForShot(dir);
        mount.Hinge(0);
        return mount.Clearance(player,vs,gun.Muzzles)>=1;
    }
}
