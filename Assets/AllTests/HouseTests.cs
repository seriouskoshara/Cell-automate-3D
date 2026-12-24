using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Role = BlockModel.HouseRole;
using Room = HousePlan.Room;

public static class HouseTests
{
    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

#if UNITY_EDITOR
    // Выполняется только на отдельной SampleScene из HouseCheck, с реальным PlayerController.
    public static HingeJoint Entrance(WorldController owner,HingeJoint[] doors)
    {
        foreach (var door in doors)
        {
            var diff=door.connectedAnchor/owner.voxelSize-owner.TestHouse.anchor;
            if (Mathf.Abs(diff.x)<=1.1f && Mathf.Abs(diff.z)<=1.1f) return door;
        }
        throw new InvalidOperationException("Входная дверь не установлена");
    }

    public static void Walk(WorldController owner,bool open)
    {
        owner.JoinSimulation();
        var player=owner.Player;
        float vs=owner.voxelSize;
        Check(Mathf.Abs(player.radius/vs-3)<.01f && Mathf.Abs(player.height/vs-12)<.01f,"Неверный размер персонажа");
        var home=owner.TestHouse;
        var start=home.entry;
        int x=home.Local(start).x;
        player.pos=((Vector3)start+new Vector3(.5f,0,.5f))*vs;
        void Go(int targetX,int targetZ)
        {
            var target=(Vector3)home.World(targetX,1,targetZ)+new Vector3(.5f,0,.5f);
            for (int i=0;i<400;i++)
            {
                var d=target-player.pos/vs;
                d.y=0;
                if (d.magnitude<.15f) return;
                player.Step(.01f,0,vs,d.x,d.z,false);
            }
            throw new InvalidOperationException($"Нет прохода к {target}, игрок в {player.pos/vs}");
        }
        if (!open)
        {
            for (int i=0;i<90;i++) player.Step(.01f,90*home.turns,vs,0,1,false);
            var held=home.Local(Vector3Int.FloorToInt(player.pos/vs));
            Check(held.z< -HousePlan.Z && held.z> -HousePlan.Z-6,"Закрытая створка пропускает игрока");
            player.Respawn(vs);
            return;
        }
        Go(x,-13); Go(-x,-13); Go(-x,13); Go(x,13); Go(x,-13);
        Go(x,owner.settlement==SettlementMode.House ? -36 : home.Local(owner.TestVillage.StreetPoint(home)).z);
        Debug.Log("PASS Персонаж 6 × 12 прошёл через открытую дверь, комнаты и обратно");
    }
#endif

    internal static void Run(StringBuilder report, MaterialLibrary library)
    {
        using var catalog = new HouseCatalog(library,null);
        var center = new Vector3Int(64,4,64);
        var variants = new HashSet<int>();
        for (int seed=0;seed<12;seed++)
        {
            var a=new HousePlan(catalog,seed,center,0);
            var b=new HousePlan(catalog,seed,center,seed%4);
            Check(a.items.Count==b.items.Count,"Поворот изменил состав");
            for (int i=0;i<a.items.Count;i++)
            {
                var u=a.items[i]; var v=b.items[i];
                Check(u.role==v.role && u.variant==v.variant && u.room==v.room &&
                    a.Local(u.origin)==b.Local(v.origin) && (u.turns+b.turns)%4==v.turns,"Поворот изменил предмет");
                if (u.role==Role.Sofa && seed%2==0) variants.Add(u.variant);
            }
            void Need(Room room,params Role[] roles)
            {
                foreach (var role in roles)
                    Check(a.items.Exists(i=>i.room==room && i.role==role),"Отсутствует " + role);
            }
            Need(Room.Hall,Role.Door,Role.Chest);
            Need(Room.Kitchen,Role.Stove,Role.Fridge,Role.Table,Role.Cupboard,Role.Heater);
            Need(Room.Living,Role.Sofa,Role.Table,Role.TV,Role.Stand);
            Need(Room.Bedroom,Role.Bed,Role.Cupboard,Role.Stand);
            Need(Room.Attic,Role.Crate);
            // Проверяем объём диаметром 6 при центре в середине клетки (7 ячеек).
            void Walk(int x,int z)
            {
                for (int j=-3;j<=3;j++)
                for (int i=-3;i<=3;i++)
                for (int y=1;y<=12;y++)
                    Check(a.At(x+i,y,z+j)==0,$"Проход перекрыт в {x+i},{y},{z+j}");
            }
            int doorX=a.Local(a.entry).x;
            for (int z=-22;z<=13;z++) Walk(doorX,z);
            for (int x=-15;x<=15;x++) { Walk(x,-13); Walk(x,13); }
            var column=new WorldColumn(4);
            for (int cz=5;cz>=2;cz--)
            for (int cx=5;cx>=2;cx--)
            {
                column.Reset(cx,cz);
                b.Write(column);
                for (int z=0;z<16;z++)
                for (int x=0;x<16;x++)
                {
                    int wx=cx*16+x,wz=cz*16+z;
                    if (!b.Contains(wx,wz)) continue;
                    var p=b.Local(new Vector3Int(wx,center.y,wz));
                    for (int y=0;y<HousePlan.Height;y++)
                        if (column.ids[((y+center.y)<<8)+z*16+x]!=a.At(p.x,y,p.z))
                            throw new InvalidOperationException("Шов или поворот изменил оболочку");
                }
            }
        }
        Check(variants.Count>1,"В одной планировке повторяется один диван");
        report.AppendLine("PASS Дом, 12 семян, варианты, повороты, швы и проходы 6 × 12");
    }
}
