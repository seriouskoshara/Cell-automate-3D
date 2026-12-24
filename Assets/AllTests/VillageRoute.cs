#if UNITY_EDITOR
using System;
using UnityEngine;

// Ускоряем только ходьбу. PhysX, стриминг колонок и возврат тел идут в обычном цикле сцены.
public sealed class VillageRoute
{
    readonly HingeJoint entrance;
    readonly Vector3Int hole;
    readonly Quaternion opened;
    readonly Vector3 position;
    readonly Vector3Int[] gates;
    int next, frame=-1;
    float waiting;
    bool returning,closing;
    HingeJoint gate;

    public VillageRoute(WorldController owner,HingeJoint entrance)
    {
        this.entrance=entrance;
        opened=entrance.transform.rotation;
        position=entrance.transform.position;
        gates=owner.TestVillage.gates;
        hole=owner.TestHouse.World(0,6,-25);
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
        if (closing)
        {
            if (Time.time-waiting<3) return false;
            float error=Quaternion.Angle(entrance.transform.rotation,Quaternion.identity);
            if (!(error<5)) throw new InvalidOperationException($"Петля после возврата не закрылась, угол {error}°");
            Debug.Log($"PASS За пределы трёх колец и обратно, сдвигов {owner.Window.Shifts}, одна дверь, закрытие {error:F2}°, пробоина на месте");
            return true;
        }
        if (gate)
        {
            if (Time.time-waiting<3) return false;
            Debug.Log($"Проход кольца {next/2+1}, угол {gate.angle:F2}°");
            if (!(Mathf.Abs(gate.angle)>=80)) throw new InvalidOperationException("Ворота застряли");
            next+=2;
            gate=null;
        }
        if (next<gates.Length && gates[next].x-x<20)
        {
            foreach (var joint in UnityEngine.Object.FindObjectsByType<HingeJoint>())
                if ((joint.connectedAnchor/vs-gates[next]).sqrMagnitude<100) gate=joint;
            if (!gate || !BodyManager.Instance.ToggleHinge(gate.gameObject))
                throw new InvalidOperationException("В проёме нет ворот "+gates[next]);
            waiting=Time.time;
            return false;
        }
        if (!returning && x>gates[gates.Length-2].x+34) returning=true;
        if (returning && x<=owner.TestHouse.entry.x+1)
        {
            if (!entrance || !entrance.gameObject.activeSelf) throw new InvalidOperationException("Нет створки");
            if (!owner.Grid.In(hole.x,hole.y,hole.z) || owner.Grid.g[owner.Grid.Idx(hole.x,hole.y,hole.z)]!=0)
                throw new InvalidOperationException("Пробоина закрыта");
            if (!(Quaternion.Angle(entrance.transform.rotation,opened)<=4 && Vector3.Distance(position,entrance.transform.position)<=.12f))
                throw new InvalidOperationException("Смещение двери");
            int count=0;
            foreach (var joint in UnityEngine.Object.FindObjectsByType<HingeJoint>())
                if ((joint.connectedAnchor-entrance.connectedAnchor).sqrMagnitude<.1f) count++;
            if (count!=1) throw new InvalidOperationException("Дублирование двери");
            if (!BodyManager.Instance.ToggleHinge(entrance.gameObject)) throw new InvalidOperationException("Сорвана петля");
            waiting=Time.time;
            closing=true;
            return false;
        }
        if (Math.Abs(x-(owner.Grid.MinX+owner.Grid.sx/2))>32) return false;
        float z=player.pos.z/vs;
        if (Math.Abs(z-(owner.Grid.MinZ+owner.Grid.sz/2))>32) return false;
        int direction=returning ? -1 : 1;
        for (int i=0;i<50;i++)
        {
            int target=Mathf.FloorToInt(player.pos.x/vs)+direction*4;
            float dz=owner.TestVillage.RouteZ(target)+.5f-player.pos.z/vs;
            var d=new Vector2(4*direction,dz).normalized;
            player.Step(.01f,0,vs,d.x,d.y,false);
        }
        if (Math.Abs(x-player.pos.x/vs)<.1f || Math.Abs(player.pos.y/vs-(VillagePlan.Ground+1))>.5f)
            throw new InvalidOperationException("Выход перекрыт "+player.pos/vs);
        return false;
    }
}
#endif
