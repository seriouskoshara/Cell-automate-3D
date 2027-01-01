using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Role = BlockModel.HouseRole;
using Room = HousePlan.Room;

public static class HouseTests
{
    static readonly Room[] Destinations={Room.Store,Room.Bedroom,Room.Kitchen,Room.Living};

    static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

#if UNITY_EDITOR
    // Выполняется только на отдельной SampleScene из HouseCheck, с реальным PlayerController.
    public static Rigidbody CheckFurniture(WorldController owner)
    {
        owner.JoinSimulation();
        var house=owner.TestHouse;
        var bodies=UnityEngine.Object.FindObjectsByType<Rigidbody>();
        Rigidbody stool=null;
        foreach (var item in house.items)
        {
            if (item.role==Role.Door) continue;
            Vector3 center=item.bounds.center*owner.voxelSize;
            var matches=Array.FindAll(bodies,b=>Vector3.Distance(b.position,center)<1.5f*owner.voxelSize);
            Check(matches.Length==1 && !matches[0].isKinematic && matches[0].GetComponent<BoxCollider>(),
                $"Нет отдельного тела {item.role} в {center}, найдено {matches.Length}");
            var body=matches[0];
            var p=Vector3Int.FloorToInt(body.position/owner.voxelSize);
            if (item.role!=Role.Stool || item.room!=Room.Kitchen) continue;
            stool=body;
            p.y=item.bounds.yMax-1;
            int i=owner.Grid.Idx(p.x,p.y,p.z);
            Check(owner.Grid.g[i]==0 && BodyManager.IsBodyCell(p.x,p.y,p.z),
                "Сиденье не попало в карту тел или осталось в мире");
            // В произвольной планировке табурет может стоять у любой стены.
            var direction=house.estate==null?house.across*(-house.layout.sign):HousePlan.Rotate(Vector3Int.forward,item.turns);
            BodyManager.KickFromPlayer(owner.Grid,p,direction);
        }
        Check(stool,"В кухне нет табурета");
        Debug.Log($"PASS Отдельные тела мебели в доме, предметов {house.items.Count-1-house.otherDoors.Count}");
        return stool;
    }

    public static HingeJoint Entrance(WorldController owner,HingeJoint[] doors)
    {
        foreach (var door in doors)
        {
            var diff=door.connectedAnchor/owner.voxelSize-owner.TestHouse.anchor;
            if (Mathf.Abs(diff.x)<=1.1f && Mathf.Abs(diff.z)<=1.1f) return door;
        }
        throw new InvalidOperationException("Входная дверь не установлена");
    }

    public static void StartWalk(WorldController owner)
    {
        owner.Player.pos=((Vector3)owner.TestHouse.entry+new Vector3(.5f,0,.5f))*owner.voxelSize;
    }

    public static bool PushThrough(WorldController owner)
    {
        owner.JoinSimulation();
        var home=owner.TestHouse;
        var player=owner.Player;
        float vs=owner.voxelSize;
        player.Step(Time.deltaTime,90*home.turns,vs,0,1,false);
        Check(Mathf.Abs(player.pos.y/vs-home.entry.y)<.5f,"Створка вытолкнула персонажа вверх");
        int landing=home.estate==null?18:Math.Min(18,home.estate.Front.a.target.y);
        bool through=home.Local(Vector3Int.FloorToInt(player.pos/vs)).z>=-home.Z+landing;
        player.scriptedWalk=!through;
        return through;
    }

    public static void StandInDoorway(WorldController owner,HingeJoint door)
    {
        var home=owner.TestHouse;
        var center=home.World(home.Local(home.entry).x,1,-home.Z);
        owner.Player.pos=((Vector3)center+new Vector3(.5f,0,.5f))*owner.voxelSize;
        PushBack(door);
    }

    public static void PushBack(HingeJoint door)
    {
        var rb=door.GetComponent<Rigidbody>();
        var tangent=Vector3.Cross(Vector3.up,rb.worldCenterOfMass-door.connectedAnchor).normalized;
        rb.AddForce(tangent*rb.mass,ForceMode.Impulse);
    }

    public static void CheckStop(WorldController owner,HingeJoint door)
    {
        Check(Mathf.Abs(owner.Player.pos.y/owner.voxelSize-owner.TestHouse.entry.y)<.5f,"Выталкивание вверх при обратном ходе");
        float angle=Mathf.Abs(door.angle);
        Check(angle>65 && angle<94,$"Створка не упёрлась в персонажа, угол {angle}°");
        Debug.Log($"PASS Обратный ход остановлен персонажем в проёме при {angle:F1}°");
    }

    static void CheckView(WorldController owner)
    {
        var h=owner.TestHouse;
        var plan=h.layout;
        var vr=owner.Voxels;
        if(h.estate!=null)
        {
            var op=h.estate.openings.Find(o=>o.b!=null&&!o.boarded);
            var glass=h.estate.openings.Find(o=>o.window);
            int Sight(EstatePlan.Opening o,int dx,int y)
            {
                Vector3 At(int t){
                    var v=o.at+o.normal*t+o.Across*dx;
                    return (Vector3)h.World(v.x-h.X,y,v.y-h.Z)+Vector3.one*.5f;
                }
                return vr.BlockedLevel(At(-1),At(2));
            }
            Check(Sight(op,0,10)<0,"Обзор через проём закрыт");
            Check(Sight(op,0,21)==h.center.y+21,"Не найдена перемычка");
            Check(Sight(glass,2,13)<0,"Стекло перекрыло обзор");
            Check(Sight(glass,0,13)==h.center.y+13,"Пропущен переплёт");
            Debug.Log("PASS Обзор через межкомнатный проём и стекло");
            return;
        }
        // Из коридора в кухню. Конец луча находится за обоими слоями стены.
        Vector3 Point(int u,int y,int v) => (Vector3)h.World(plan.X(u),y,plan.Z(v))+Vector3.one*.5f;
        int Trace(int v,int y) => vr.BlockedLevel(Point(plan.passage.xMax-3,y,v),Point(plan.kitchen.x+1,y,v));
        Check(Trace(plan.sideDoor,10)<0,"Обзор через проём закрыт");
        Check(Trace(plan.sideDoor,21)==h.center.y+21,"Не найдена перемычка");
        Check(Trace(plan.sideDoor-9,11)==h.center.y+11,"Не найдена перегородка");
        var window=plan.kitchen.x+plan.kitchen.width/2;
        Check(vr.BlockedLevel(Point(window+2,13,1),Point(window+2,13,-plan.shell-2))<0,
            "Стекло перекрыло обзор");
        Check(vr.BlockedLevel(Point(window,13,1),Point(window,13,-plan.shell-2))==h.center.y+13,
            "Пропущен переплёт");
        int Limit(int v,int y) => vr.TraceView(Point(plan.passage.xMax-3,y,v)*owner.voxelSize,
            Point(plan.kitchen.x+1,y,v)*owner.voxelSize);
        Check(Limit(plan.sideDoor,10)==owner.Grid.sy,"Свободный проём включил срез");
        Check(Limit(plan.sideDoor,21)==((h.center.y+21)&~VoxelWorld.ChunkMask),"Срез по перемычке");
        Check(Limit(plan.sideDoor-9,11)==((h.center.y+11)&~VoxelWorld.ChunkMask),"Срез в чанке персонажа");
        Debug.Log("PASS Обзор камеры через проход и стекло, срез по границе чанка стены и перемычки");
    }

    public static void Walk(WorldController owner,bool open)
    {
        owner.JoinSimulation();
        var player=owner.Player;
        float vs=owner.voxelSize;
        float height=owner.TestVillage==null ? 14.4f : owner.Population.residents[0].look.HeightCells();
        Check(Mathf.Abs(player.radius/vs-3.4f)<.01f && Mathf.Abs(player.height/vs-height)<.01f &&
            Mathf.Abs(player.Actor.ModelUnit/vs-1.2f)<.001f,"Неверный размер персонажа");
        var home=owner.TestHouse;
        var start=home.entry;
        int x=home.Local(start).x;
        StartWalk(owner);
        void Go(int targetX,int targetZ)
        {
            var target=(Vector3)home.World(targetX,1,targetZ)+new Vector3(.5f,0,.5f);
            // Переход через увеличенный дом и крыльцо может быть длиннее 80 клеток.
            int steps=Mathf.CeilToInt((target-player.pos/vs).magnitude*vs/(player.walkSpeed*.01f))+120;
            for (int i=0;i<steps;i++)
            {
                var d=target-player.pos/vs;
                d.y=0;
                // Запас в проходе 7 клеток для героя шириной 6,8 — всего 0,1 с каждой стороны.
                // Сбрасываем скорость ещё до поворота, иначе поперечная инерция цепляет косяк.
                if (d.magnitude<.04f) return;
                player.Step(.01f,0,vs,d.x*.35f,d.z*.35f,false);
            }
            throw new InvalidOperationException($"Нет прохода к {target}, игрок в {player.pos/vs}, доступна цель {player.Fits(target*vs,vs)}, HP {player.life.HP}");
        }
        if (!open)
        {
            CheckView(owner);
            Check(!BodyManager.Instance.TryUseNearestLock(),"Замок доступен издалека");
            Check(!BodyManager.Instance.TryOpenNearestDoor(),"Дверь доступна издалека");
            for (int i=0;i<90;i++) player.Step(.01f,90*home.turns,vs,0,1,false);
            var held=home.Local(Vector3Int.FloorToInt(player.pos/vs));
            Check(held.z< -home.Z && held.z> -home.Z-6,"Закрытая створка пропускает игрока");
            Check(!BodyManager.Instance.TryOpenNearestDoor(),"Кнопка обошла засов");
            Check(BodyManager.Instance.TryUseNearestLock(),"Не удалось отпереть замок рядом");
            if (owner.settlement == SettlementMode.House)
                Check(BodyManager.Instance.TryOpenNearestDoor(),"Кнопка не открыла отпертое полотно рядом");
            Debug.Log("PASS Засов удержал дверь, замок доступен только вблизи");
            player.Respawn(vs);
            return;
        }
        if(home.estate!=null)
        {
            // Следуем тем же свободным полосам, что резервирует расстановка.
            // У отдельной половины двухквартирного дома свой наружный вход.
            var p=home.estate;
            var seen=new HashSet<EstatePlan.Space>();
            void Reach(Vector2Int point)=>Go(point.x-home.X,point.y-home.Z);
            Vector2Int Bend(EstatePlan.Space room,EstatePlan.Opening o)=>
                o.normal.x!=0?new Vector2Int(room.target.x,o.at.y):new Vector2Int(o.at.x,room.target.y);
            void Tour(EstatePlan.Space room)
            {
                seen.Add(room);
                foreach(var op in p.openings)
                {
                    if(op.b==null||op.boarded||op.a!=room&&op.b!=room)continue;
                    var other=op.a==room?op.b:op.a;
                    if(seen.Contains(other))continue;
                    Reach(Bend(room,op));Reach(Bend(other,op));Reach(other.target);
                    Tour(other);
                    Reach(Bend(other,op));Reach(Bend(room,op));Reach(room.target);
                }
            }
            Reach(Bend(p.Front.a,p.Front));Reach(p.Front.a.target);
            Tour(p.Front.a);
            Check(seen.Contains(p.First(Room.Bedroom))&&seen.Contains(p.First(Room.Kitchen)),"Нет пути от входа");
            Reach(Bend(p.Front.a,p.Front));
        }
        else foreach (var room in Destinations)
        {
            var p=home.layout.Target(room);
            Go(x,p.y);
            Go(p.x,p.y);
            Go(x,p.y);
        }
        if (owner.settlement==SettlementMode.House) Go(x,home.Local(start).z);
        else foreach (var point in owner.TestVillage.PathToStreet(home))
        {
            var target=home.Local(point);
            Go(target.x,target.z);
            // Для движения створки нужны настоящие шаги PhysX в VillageRoute.
            var delta=point-owner.TestVillage.HomeWicket;
            if(delta.z==6&&Math.Abs(delta.x)<=1)break;
        }
        Debug.Log($"PASS Персонаж {player.radius*2/vs:F1} × {height:F1} прошёл через открытую дверь, комнаты и обратно");
    }
#endif

    internal static void CheckArea(HousePlan h)
    {
        const float cell=.90f/6;
        float outside=(2*h.halfX+1)*(2*h.halfZ+1)*cell*cell;
        Check(outside>=158 && Mathf.Abs(h.Area-outside)<.01f,"Площадь дома по внешним стенам");
        var plan=h.layout;
        Check(plan.insideArea>=158,"Площадь дома внутри стен меньше 158 м²");
        if (!h.HasRoof) return;
        int[] area=new int[(int)Room.Attic],free=new int[area.Length];
        for (int z=1-h.Z;z<h.Z;z++)
        for (int x=1-h.X;x<h.X;x++)
        {
            Check(h.At(x,0,z)!=0,"Нет пола комнаты");
            if (plan.At(x,z) is not Room room)
            {
                Check(h.At(x,22,z)!=0,"Лишняя перегородка на плане");
                continue;
            }
            area[(int)room]++;
            int y=1;
            while (y<=ResidentLook.Clearance && !h.Occupied(x,y,z)) y++;
            if (y>ResidentLook.Clearance) free[(int)room]++;
        }
        float total=0;
        for (Room r=Room.Hall;r<Room.Attic;r++)
        {
            float meters=area[(int)r]*cell*cell;
            Check(Mathf.Abs(meters-plan.Area(r))<.01f,"Несовпадение площади " + r);
            total+=meters;
            if (r==Room.Bedroom) Check(meters>=14 && meters<16,"Площадь спальни");
            if (r==Room.Kitchen || r==Room.Living)
                Check(free[(int)r]*cell*cell>=27,"Мало свободного пола " + r);
            if (r!=Room.Living) Check(meters<plan.Area(Room.Living),"Гостиная должна быть самой просторной");
        }
        Check(total>=158 && Mathf.Abs(total-plan.insideArea)<.01f,"Площадь внутри дома");
        Check(plan.living.width>2*plan.living.height,"Пропорции гостиной");
        Check(plan.passage.height>plan.passage.width && free[(int)Room.Corridor]==area[(int)Room.Corridor],"Коридор");

        // При центре в середине клетки диаметр 6,8 затрагивает 7 ячеек.
        void Walk(int x,int z)
        {
            for (int j=-3;j<=3;j++)
            for (int i=-3;i<=3;i++)
            for (int y=1;y<=ResidentLook.Clearance;y++)
                if (h.Occupied(x+i,y,z+j))
                    throw new InvalidOperationException($"Дом {h.seed}, проход перекрыт в {x+i},{y},{z+j}");
        }
        int doorX=h.Local(h.entry).x;
        for (int z=3-h.Z;z<=plan.Target(Room.Living).y;z++) Walk(doorX,z);
        if (plan.diningDoor is int dining)
            for (int v=plan.sideDoor;v<=plan.living.y+3;v++) Walk(plan.X(dining),plan.Z(v));
        foreach (var room in Destinations)
        {
            var p=plan.Target(room);
            Check(plan.At(p.x,p.y)==room,"Неверная цель " + room);
            for (int x=Math.Min(doorX,p.x);x<=Math.Max(doorX,p.x);x++) Walk(x,p.y);
        }
    }

    static void CheckWalls(HouseCatalog catalog,HousePlan h,bool masonry)
    {
        var plan=h.layout;
        var core=masonry ? catalog.stone : catalog.wood;
        int axis=plan.X(plan.axis);
        Check(plan.shell==(masonry ? 3 : 2) && plan.kitchen.x-plan.passage.xMax==2 &&
            plan.living.y-plan.kitchen.yMax==2,"Толщина стен");
        Check(h.door.blocks.Count==13*18 && h.anchor+h.across==h.World(axis-6,1,-h.Z),"Размер или ось двери");
        Check(catalog.Gate(h.door).blocks.Count==9*13,"Размер ворот");
        for (int layer=0;layer<plan.shell;layer++)
        {
            int z=-h.Z+layer;
            for (int y=1;y<HousePlan.Ceiling;y++)
            {
                Check(h.At(plan.X(1),y,z)==core,"Разрыв наружной стены");
                Check((h.At(axis,y,z)==0)==(y<=18),"Проём входа");
            }
            if (layer>0)
                Check(h.At(plan.X(plan.kitchen.x+plan.kitchen.width/2+2),13,z)==0,"Окно закрыто изнутри");
        }
        for (int d=0;d<2;d++)
        for (int y=1;y<HousePlan.Ceiling;y++)
        {
            int x=plan.X(plan.passage.xMax+d);
            Check(h.At(x,y,plan.Z(4))==catalog.wood,"Разрыв перегородки кухни");
            Check((h.At(x,y,plan.Z(plan.sideDoor))==0)==(y<=18),"Проём кухни");
            Check(h.At(plan.X(2),y,plan.Z(plan.kitchen.yMax+d))==core,"Разрыв поперечной стены");
        }
    }

    static void CheckFinish(HouseCatalog catalog,HousePlan h)
    {
        var layout=h.layout;
        int window=layout.X(layout.kitchen.x+layout.kitchen.width/2);
        Check(h.At(window,12,-h.Z)==catalog.wood && h.At(window+2,15,-h.Z)==catalog.wood,
            "Переплёт окна");
        int sheets=0;
        foreach(var pane in h.panes)
        {
            if(!pane.Contains(h.World(window+2,12,-h.Z))) continue;
            sheets++;
            Check(pane.size.x*pane.size.y*pane.size.z==30,"Размер листа стекла");
        }
        Check(sheets==1,"Перекрытие или отсутствие листа стекла");
        for(int dx=-5;dx<=5;dx++)
        for(int y=9;y<=19;y++)
            Check(h.At(window+dx,y,-h.Z)==(dx==0 || y==15 ? catalog.wood : 0),"Лишние клетки в переплёте");
        Check(h.curtains.Exists(c=>c.anchor==h.World(window,20,-h.Z+layout.shell-1) &&
            c.room==Room.Kitchen && c.inward==HousePlan.Rotate(Vector3Int.forward,h.turns)),
            "Штора не смотрит в кухню");
        int x=layout.X(layout.kitchen.x+3);
        byte id=h.At(x,13,-h.Z);
        int faces=h.Coating(x,13,-h.Z,id);
        int outward=(faces>>(6*((h.turns+2)&3)))&63;
        int innerZ=-h.Z+layout.shell-1;
        int inward=(h.Coating(x,13,innerZ,h.At(x,13,innerZ))>>(6*h.turns))&63;
        Check(faces>0 && outward!=0 && outward!=inward && inward==(int)Finish.Mint,"Отделка двух сторон стены");
        Check(h.Coating(x,13,-h.Z,catalog.dirt)==0,"Покраска замены стены");
        int Paint(Role role,int dx,int dy,int dz)
        {
            var item=h.items.Find(i=>i.role==role);
            var pos=h.Local(item.origin+HousePlan.Rotate(new Vector3Int(dx,dy,dz),item.turns));
            Check(h.At(pos.x,pos.y,pos.z)==0 && h.Occupied(pos.x,pos.y,pos.z),"Нет отдельной детали "+role);
            return -(int)item.paint[dx,dy,dz];
        }
        Check(Paint(Role.Bed,2,5,2)==-(int)Finish.Cream &&
            Paint(Role.Bed,8,4,2)==-(int)Finish.Quilt,"Подушка и одеяло сверху");
        Check(Paint(Role.Stove,2,6,2)==-(int)Finish.CastIron &&
            Paint(Role.Stove,3,5,3)==-(int)Finish.Enamel,"Конфорка и эмаль");
        Check(Paint(Role.Sofa,2,4,2)==-(int)Finish.Ochre &&
            Paint(Role.Sofa,6,4,2)==-(int)Finish.Upholstery,"Подушка и обивка дивана");
        Check(Paint(Role.Table,1,7,3)==-(int)Finish.Brick,"Кант скатерти");
        Check(Paint(Role.Crate,0,5,0)==-(int)Finish.Umber,"Ящик на чердаке");
        var p=h.World(layout.X(layout.axis),0,-h.Z-6);
        Check(h.Porch(p.x,p.z,out int roof) && roof>=16,"Козырёк над входом");
        var ledge=h.World(window,8,-h.Z-1);
        Check(h.WindowLedge(ledge.x,ledge.z,out int top) && top==23 &&
            h.DetailFinish(ledge.x,8,ledge.z,catalog.wood,catalog.wood,catalog.stone)<0 &&
            h.DetailFinish(ledge.x,9,ledge.z,catalog.wood,catalog.wood,catalog.stone)==0,"Отлив и навершие");
    }

    internal static void Run(StringBuilder report, MaterialLibrary library)
    {
        using var catalog = new HouseCatalog(library,null);
        var center = new Vector3Int(64,4,64);
        var variants = new HashSet<int>();
        var sizes = new HashSet<Vector2Int>();
        for (int seed=0;seed<12;seed++)
        {
            var a=new HousePlan(catalog,seed,center,0);
            var b=new HousePlan(catalog,seed,center,seed%4);
            CheckArea(a);
            CheckFinish(catalog,b);
            CheckWalls(catalog,b,false);
            var abandoned=new HousePlan(catalog,seed,center,0,HousePlan.Condition.Abandoned,true);
            CheckWalls(catalog,abandoned,true);
            int window=abandoned.layout.X(abandoned.layout.kitchen.x+abandoned.layout.kitchen.width/2);
            Check(abandoned.curtains.Count==0 && !abandoned.panes.Exists(p=>p.Contains(abandoned.World(window+2,11,-abandoned.Z))) &&
                abandoned.At(window,11,-abandoned.Z)==catalog.wood,"Разбитое окно каменного дома");
            sizes.Add(new Vector2Int(a.X,a.Z));
            Check(a.X==b.X && a.Z==b.Z,"Поворот изменил габариты дома");
            Check(a.items.Count==b.items.Count,"Поворот изменил состав");
            for (int i=0;i<a.items.Count;i++)
            {
                var u=a.items[i]; var v=b.items[i];
                Check(u.role==v.role && u.variant==v.variant && u.room==v.room &&
                    a.Local(u.origin)==b.Local(v.origin) && (u.turns+b.turns)%4==v.turns,"Поворот изменил предмет");
                if (v.role!=Role.Door)
                foreach (var block in v.model.blocks)
                {
                    var world=v.World(Vector3Int.RoundToInt(block.min));
                    var p=b.Local(world);
                    Check(v.bounds.Contains(world) && b.At(p.x,p.y,p.z)==0 && b.Occupied(p.x,p.y,p.z),
                        "Предмет в стене или за пределами тела");
                }
                if (u.role==Role.Sofa && seed%2==0) variants.Add(u.variant);
            }
            void Need(Room room,params Role[] roles)
            {
                foreach (var role in roles)
                    Check(a.items.Exists(i=>i.room==room && i.role==role),"Отсутствует " + role);
            }
            Need(Room.Hall,Role.Door,Role.Cupboard);
            Need(Room.Store,Role.Chest);
            Need(Room.Kitchen,Role.Stove,Role.Fridge,Role.Table,Role.Cupboard,Role.Heater);
            Need(Room.Living,Role.Sofa,Role.Table,Role.TV,Role.Stand);
            Need(Room.Bedroom,Role.Bed,Role.Stand);
            Need(Room.Attic,Role.Crate);
            var profile=(HousePlan.Household)(seed%5);
            var family=new HousePlan(catalog,seed,center,seed%4,household:profile);
            CheckArea(family);
            int beds=profile==HousePlan.Household.Couple ? 2 : 1;
            Check(family.items.FindAll(i=>i.role==Role.Bed).Count==beds,"Количество кроватей");
            if (profile==HousePlan.Household.Workshop)
                Check(family.items.Exists(i=>i.room==Room.Store && i.role==Role.Table),"Нет верстака в мастерской");
            var column=new WorldColumn(4);
            for (int cz=(center.z+b.halfZ)>>4;cz>=(center.z-b.halfZ)>>4;cz--)
            for (int cx=(center.x+b.halfX)>>4;cx>=(center.x-b.halfX)>>4;cx--)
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
        report.AppendLine("PASS Фасад, внутренняя отделка, козырёк, переплёты, стёкла и крепления штор");
        Check(sizes.Count>1,"Повторяется один размер дома");
        Check(variants.Count>1,"В одной планировке повторяется один диван");
        report.AppendLine("PASS Дом от 158 м², спальня 14–16 м², кухня и гостиная от 27 м² свободного пола, коридор, 12 семян, мебель, повороты, швы и проходы 7 × 16");
    }
}
