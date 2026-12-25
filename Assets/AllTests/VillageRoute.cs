#if UNITY_EDITOR
using System;
using UnityEngine;

// Ускоряем только ходьбу. PhysX, стриминг колонок и возврат тел идут в обычном цикле сцены.
public sealed class VillageRoute
{
    readonly HingeJoint entrance;
    readonly Vector3Int hole, street;
    readonly Quaternion opened;
    readonly Vector3 position;
    readonly Vector3Int[] gates;
    int next, frame=-1;
    float waiting;
    bool returning,pushed;
    HingeJoint gate;
    readonly HingeJoint wicket;
    bool outside;
    readonly Quaternion wicketClosed;

    public VillageRoute(WorldController owner,HingeJoint entrance)
    {
        this.entrance=entrance;
        opened=entrance.transform.rotation;
        position=entrance.transform.position;
        gates=owner.TestVillage.gates;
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
            Debug.Log($"PASS За пределы трёх колец и обратно, сдвигов {owner.Window.Shifts}, одна дверь, ход после толчка {angle:F2}°, пробоина на месте");
            return true;
        }
        if (gate)
        {
            if (x<gates[next].x+6)
            {
                if (Time.time-waiting>8) throw new InvalidOperationException($"Ворота застряли, угол {gate.angle:F2}°");
                player.Step(Time.deltaTime,0,vs,1,0,false);
                return false;
            }
            Debug.Log($"Проход кольца {next/2+1}, угол {gate.angle:F2}°");
            if (!(Mathf.Abs(gate.angle)>=80)) throw new InvalidOperationException("Ворота застряли");
            next+=2;
            gate=null;
        }
        if (next<gates.Length && gates[next].x-x<20)
        {
            foreach (var joint in UnityEngine.Object.FindObjectsByType<HingeJoint>())
                if ((joint.connectedAnchor/vs-gates[next]).sqrMagnitude<100) gate=joint;
            if (!gate)
                throw new InvalidOperationException("В проёме нет ворот "+gates[next]);
            waiting=Time.time;
            return false;
        }
        if (!returning && x>gates[gates.Length-2].x+34) returning=true;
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
        }
        if (returning && player.pos.x/vs<=street.x+1) return false;
        if (Math.Abs(x-player.pos.x/vs)<.1f || Math.Abs(player.pos.y/vs-(VillagePlan.Ground+1))>4)
            throw new InvalidOperationException("Выход перекрыт "+player.pos/vs);
        return false;
    }
}
#endif
