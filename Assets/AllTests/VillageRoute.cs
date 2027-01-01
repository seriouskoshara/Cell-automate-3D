#if UNITY_EDITOR
using System;
using UnityEngine;

// Ускоряем только ходьбу. PhysX, стриминг колонок и возврат тел идут в обычном цикле сцены.
public sealed class VillageRoute
{
    readonly HingeJoint entrance;
    readonly Rigidbody cupboard;
    readonly Vector3 cupboardPosition;
    readonly Vector3Int hole, street;
    readonly Quaternion opened;
    readonly Vector3 position;
    int frame=-1;
    float waiting;
    int walkSteps;
    bool assembled;
    bool returning,pushed;
    readonly HingeJoint wicket;
    bool outside;
    readonly Quaternion wicketClosed;

    public VillageRoute(WorldController owner,HingeJoint entrance)
    {
        this.entrance=entrance;
        var item=owner.TestHouse.items.Find(i=>i.room==HousePlan.Room.Hall && i.role==BlockModel.HouseRole.Cupboard);
        if(owner.TestHouse.estate!=null&&item.model==null)
            item=owner.TestHouse.items.Find(i=>i.role==BlockModel.HouseRole.Cupboard);
        cupboardPosition=item.bounds.center*owner.voxelSize;
        cupboard=Array.Find(UnityEngine.Object.FindObjectsByType<Rigidbody>(),b=>!b.isKinematic &&
            Vector3.Distance(b.position,cupboardPosition)<owner.voxelSize);
        if (!cupboard) throw new InvalidOperationException($"Нет отдельного шкафа · {owner.TestHouse.estate?.Title} · {item.room} · {cupboardPosition/owner.voxelSize}");
        opened=entrance.transform.rotation;
        position=entrance.transform.position;
        street=owner.TestVillage.StreetPoint(owner.TestHouse);
        var middle=owner.TestVillage.HomeWicket;
        var leaf=owner.TestVillage.HomeLeaf;
        var pivot=leaf.Pivot;
        foreach (var joint in UnityEngine.Object.FindObjectsByType<HingeJoint>())
            if ((joint.connectedAnchor/owner.voxelSize-pivot).sqrMagnitude<.01f) wicket=joint;
        var manager=BodyManager.Instance;
        if (!wicket) throw new InvalidOperationException("Нет петли калитки "+pivot);
        wicketClosed=wicket.transform.rotation;
        if (Vector3.Dot(wicketClosed*Vector3.right,leaf.across)<.999f ||
            (wicket.transform.position/owner.voxelSize-leaf.center).sqrMagnitude>.01f)
            throw new InvalidOperationException("Створка развёрнута относительно забора "+middle);
        if (!manager.TryUseNearestLock() || manager.TryOpenNearestDoor())
            throw new InvalidOperationException("Не заперлась калитка "+middle);
        for (int i=0;i<60;i++) owner.Player.Step(.01f,0,owner.voxelSize,0,-1,false);
        if (owner.Player.pos.z/owner.voxelSize<middle.z+3 || !manager.TryUseNearestLock() || !manager.TryOpenNearestDoor())
            throw new InvalidOperationException("Не работает засов калитки");
        waiting=Time.time;
        hole=owner.TestHouse.WallSample;
        if (!owner.Grid.In(hole.x,hole.y,hole.z) || owner.Grid.g[owner.Grid.Idx(hole.x,hole.y,hole.z)]==0)
            throw new InvalidOperationException("Стена не загружена перед повреждением "+hole);
        owner.TestOperations.Clear(owner.Grid.Idx(hole.x,hole.y,hole.z));
    }

    public bool Tick(WorldController owner)
    {
        if (Time.frameCount==frame) return false;
        frame=Time.frameCount;
        owner.JoinSimulation();
        if (owner.Window.Error!=null) throw owner.Window.Error;
        var player=owner.Player;
        float vs=owner.voxelSize;
        float x=player.pos.x/vs;
        if (!outside)
        {
            if (Time.time-waiting>8) throw new InvalidOperationException($"Калитка застряла, угол {wicket.angle:F1}°");
            if (Mathf.Abs(wicket.angle)<85) return false;
            for (int i=0;i<50 && player.pos.z/vs>street.z+.6f;i++)
                player.Step(.01f,0,vs,0,-1,false);
            outside=player.pos.z/vs<=street.z+.6f;
            if (outside) Debug.Log($"PASS Засов, открытие и выход через калитку, угол {wicket.angle:F1}°");
            return false;
        }
        if (pushed)
        {
            if (Time.time-waiting<3) return false;
            float angle=Quaternion.Angle(entrance.transform.rotation,opened);
            if (!(angle>15)) throw new InvalidOperationException("Петля после возврата не реагирует на толчок");
            Debug.Log($"PASS По улице и обратно, сдвигов {owner.Window.Shifts}, одна дверь, ход после толчка {angle:F2}°, пробоина на месте");
            return true;
        }
        // Исходный маршрут проверяет возврат разрушений и петель вдоль улицы.
        var run=owner.Population;
        if(!assembled && run.RouteAssembly())
        {
            assembled=true;
            Debug.Log($"PASS Прорыв из найденных деталей. После калитки {walkSteps*.01f:F1} с ускоренной ходьбы");
        }
        if (!returning && x>street.x+1850)
        {
            if(!assembled) throw new InvalidOperationException("Не собран комплект на улице");
            returning=true;
        }
        if (returning && x<=street.x+1)
        {
            // От улицы до задней части дома бывает больше половины окна.
            // Проверяем сохранность стены, вернувшись во двор через тот же въезд.
            if (!wicket || !wicket.gameObject.activeSelf || Quaternion.Angle(wicketClosed,wicket.transform.rotation)<80)
                throw new InvalidOperationException("Калитка не сохранилась после возврата");
            if (player.pos.z/vs<owner.TestVillage.HomeWicket.z+8)
            {
                for (int i=0;i<50;i++)
                    player.Step(.01f,0,vs,street.x+.5f-player.pos.x/vs,1,false);
                return false;
            }
            if (!entrance || !entrance.gameObject.activeSelf) throw new InvalidOperationException("Нет створки");
            if (!owner.Grid.In(hole.x,hole.y,hole.z)) throw new InvalidOperationException("Стена за границей окна "+hole);
            if (owner.Grid.g[owner.Grid.Idx(hole.x,hole.y,hole.z)]!=0)
                throw new InvalidOperationException("Пробоина закрыта");
            if (!(Quaternion.Angle(entrance.transform.rotation,opened)<=4 && Vector3.Distance(position,entrance.transform.position)<=.12f))
                throw new InvalidOperationException("Смещение двери");
            int count=0;
            foreach (var joint in UnityEngine.Object.FindObjectsByType<HingeJoint>())
                if ((joint.connectedAnchor-entrance.connectedAnchor).sqrMagnitude<.1f) count++;
            if (count!=1) throw new InvalidOperationException("Дублирование двери");
            var returned=Array.FindAll(UnityEngine.Object.FindObjectsByType<Rigidbody>(),b=>!b.isKinematic &&
                Vector3.Distance(b.position,cupboardPosition)<owner.voxelSize);
            if (returned.Length!=1 || returned[0]!=cupboard)
                throw new InvalidOperationException("Шкаф пропал или появился заново");
            Debug.Log("PASS Возврат того же физического шкафа без дубликатов");
            HouseTests.PushBack(entrance);
            waiting=Time.time;
            pushed=true;
            return false;
        }
        if (Math.Abs(x-(owner.Grid.MinX+owner.Grid.sx/2))>32) return false;
        float z=player.pos.z/vs;
        if (Math.Abs(z-(owner.Grid.MinZ+owner.Grid.sz/2))>32) return false;
        int direction=returning ? -1 : 1;
        for (int i=0;i<50;i++)
        {
            if (returning && player.pos.x/vs<=street.x+1) break;
            int target=Mathf.FloorToInt(player.pos.x/vs)+direction*4;
            float dz=owner.TestVillage.RouteZ(target)+.5f-player.pos.z/vs;
            var d=new Vector2(4*direction,dz).normalized;
            player.Step(.01f,0,vs,d.x,d.y,false);
            walkSteps++;
        }
        if (returning && player.pos.x/vs<=street.x+1) return false;
        var cell=Vector3Int.FloorToInt(player.pos/vs);
        if (Math.Abs(x-player.pos.x/vs)<.1f || !owner.Grid.ContainsXZ(cell.x,cell.z) ||
            Math.Abs(player.pos.y/vs-(owner.TestVillage.WalkHeight(cell.x,cell.z)+1))>4)
            throw new InvalidOperationException("Выход перекрыт "+player.pos/vs);
        return false;
    }
}

internal sealed partial class VillagePopulation
{
    internal bool RouteAssembly()
    {
        if(shooter?.RunGun.nodes is NodeWeapon nodes)
        {
            if(!shooter.CanBreach && nodes.Finds>=3)
            {
                RemasterTests.BuyBreach(nodes);
                Debug.Log($"РО · находок {nodes.Finds}, наград за врагов {nodes.earned-nodes.Finds}, потрачено {nodes.paid}");
            }
            return shooter.CanBreach;
        }
        if(parts.CanBreach)
        {
            var draft=new Draft(this);
            draft.BreachPair();
            draft.Commit(shooter.RunGun);
        }
        return parts.CanBreach && shooter.CanBreach;
    }
}
#endif
