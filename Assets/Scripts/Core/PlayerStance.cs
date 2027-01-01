using UnityEngine;

public partial class PlayerController
{
    const float CrouchDrop = .30f, ShoulderDuration = .32f;
    float crouchWeight, shoulderTime, shoulderLead;
    internal System.Action<Vector3> shoulderHit;
    Vector3 wallNormal, wallPose;
    internal bool Crouching => crouchWeight > 0;
    internal Vector3 WallNormal => wallNormal;
    internal bool Shouldering => shoulderTime>0;
    internal float ShoulderPose => Mathf.Max(shoulderLead,Mathf.SmoothStep(0,1,shoulderTime / ShoulderDuration));

    void UpdateStance(float dt,float vs,bool held)
    {
        shoulderTime = Mathf.Max(0,shoulderTime-dt);
        bool lower = held && (grounded || Crouching) && !Dodging && !Climbing && !inWater;
        // Проверяем весь рост, иначе на границе навеса герой застрянет полувставшим.
        // Основание объёма всегда совпадает со стопами.
        if (!lower && Crouching && Blocked(w,reg,pos,vs,radius,standingHeight,out _,this)) return;
        crouchWeight = Mathf.MoveTowards(crouchWeight,lower ? 1 : 0,dt/(lower ? .16f : .20f));
    }

    // Опора должна быть шире столбика и доходить до груди. Створки, ящики,
    // стекло и границы выгруженного окна не считаем стеной.
    bool WallAt(Vector3 inward,float vs)
    {
        var face = pos + inward*(radius + vs*.55f);
        var side = Vector3.Cross(Vector3.up,inward)*(radius*.74f);
        bool Solid(Vector3 point)
        {
            var c = Vector3Int.FloorToInt(point/vs);
            if (!w.In(c.x,c.y,c.z)) return false;
            int i = w.Idx(c.x,c.y,c.z);
            byte id = w.g[i];
            return id!=0 && id<reg.n && reg.kind[id]==MatKind.Solid &&
                reg.Walkable(id) && !reg.IsShrub(id,w.state[i]) && !w.PaneAt(i);
        }
        var chest = face+Vector3.up*(height*.65f);
        return Solid(chest) && Solid(chest+side) && Solid(chest-side) &&
            Solid(face+Vector3.up*(height*.35f));
    }

    Vector3 GuideAlongWall(ref Vector3 wish,float vs,bool leave,float dt,float speed)
    {
        Vector3 settle=default;
        if (leave || !grounded || inWater || Dodging || kickTime<KickDuration || shoulderTime>0)
            wallNormal = default;
        else
        {
            // Сохраняем выбранную грань в углу и при остановке. Шаг от стены
            // сразу снимает ограничение независимо от затухания анимации.
            if (wallNormal!=default && (Vector3.Dot(wish,wallNormal)>.05f || !WallAt(-wallNormal,vs)))
                wallNormal = default;
            if (wallNormal==default && wish.sqrMagnitude>.04f)
            {
                var x = Vector3.right*Mathf.Sign(wish.x);
                var z = Vector3.forward*Mathf.Sign(wish.z);
                bool lateral = Mathf.Abs(wish.x)>Mathf.Abs(wish.z);
                var first = lateral ? x : z;
                var second = lateral ? z : x;
                if (WallAt(first,vs)) wallNormal = -first;
                else if (Vector3.Dot(wish,second)>.2f && WallAt(second,vs)) wallNormal = -second;
            }
            if (wallNormal!=default)
            {
                bool pressing=Vector3.Dot(wish,wallNormal)<0;
                var along = Vector3.ProjectOnPlane(wish,wallNormal);
                // Убираем упор в стену без разгона от крошечного бокового ввода.
                wish = Vector3.ClampMagnitude(along*1.35f,wish.magnitude);
                drive = Vector3.ProjectOnPlane(drive,wallNormal);
                // Доводим корпус до плоскости через те же подшаги коллизии.
                // В покое не притягиваем игрока обратно после внешнего толчка.
                float edge=Vector3.Dot(pos,-wallNormal)+radius;
                float gap=Mathf.Floor(edge/vs+.55f)*vs-edge;
                if(pressing) settle=-wallNormal*Mathf.Clamp(gap,0,dt*speed*.6f);
            }
        }
        wallPose = Vector3.MoveTowards(wallPose,wallNormal,dt*7);
        return settle;
    }

    // Уводим оружие и подаём плечо вперёд за последнюю десятую секунды
    // разбега. Сам импульс возникает только в MoveHoriz при контакте.
    void PrepareShoulder(Vector3 motion,Vector3 forward,float dt,float vs,bool sprint)
    {
        bool ready=false;
        if (sprint && grounded && !inWater && !Dodging && !Shouldering && kickTime>=KickDuration &&
            runDistance>.35f && dt>0 && Vector3.Dot(motion,forward)>walkSpeed*dt)
        {
            var dir=motion.normalized;
            var start=pos+Vector3.up*(height*.65f);
            float edge=radius/Mathf.Max(Mathf.Abs(dir.x),Mathf.Abs(dir.z));
            float reach=edge+.11f*motion.magnitude/dt;
            for(float d=edge;d<=reach;d+=vs*.5f)
            {
                var cell=Vector3Int.FloorToInt((start+dir*d)/vs);
                if (!w.In(cell.x,cell.y,cell.z)) break;
                if (!SolidCell(cell.x,cell.y,cell.z)) continue;
                ready=BodyManager.ResidentDoor(w,w.Idx(cell.x,cell.y,cell.z));
                break;
            }
        }
        shoulderLead=Mathf.MoveTowards(shoulderLead,ready ? .75f : 0,dt*8);
    }

    bool TryShoulder(Vector3 motion,Vector3 wish,Vector3 forward,float dt,bool sprint,bool escaping)
    {
        if (!faceCameraHeading || !sprint || !grounded || inWater || escaping || Dodging ||
            kickTime<KickDuration || shoulderTime>0 || dt<=0 || runDistance<.7f ||
            Vector3.Dot(runDirection,wish)<.75f || Vector3.Dot(forward,wish)<.55f ||
            Vector3.Dot(pushDir,motion)<walkSpeed*dt*.8f) return false;

        // Только собственный разбег. Внешнее отбрасывание и течение не добавляют силы.
        if (!BodyManager.ShoulderDoor(w,new Vector3Int(pushX,pushY,pushZ),motion/dt,walkSpeed)) return false;
        shoulderTime = ShoulderDuration;
        runDistance = runGrace = 0;
        shoulderHit?.Invoke(motion.normalized);
        return true;
    }
}
