using System;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

internal sealed partial class VillagePopulation
{
    // Живое движение от отметки звука. Герой за стеной, до появления в
    // просвете преследователь не получает ни ссылки на него, ни координат.
    void CheckObstacles(StringBuilder report)
    {
        var saved=hero.pos;
        var rotation=hero.Visual.rotation;
        var savedRefresh=refresh;
        const float dt=.02f;
        byte wood=(byte)library.materials.FindIndex(m=>m.name=="Wood");
        Vector3 Pos(int x,int z=48)=>new Vector3(x,5,z)*vs;
        void Check(bool ok,string detail)
        {
            if(!ok) throw new InvalidOperationException("П14 "+detail);
        }
        void Wall(int height,byte material=1,int first=0,int last=95)
        {
            for(int z=first;z<=last;z++)
            for(int y=5;y<25;y++)
            {
                int k=world.Idx(44,y,z);
                if(world.g[k]!=0) ops.Clear(k);
                if(y<5+height) ops.Create(k,material);
            }
        }
        void Reset()
        {
            while(active.Count>0) Sleep(active.Count-1);
            ProcessRoutes();
            hero.pos=Pos(66);
            hero.life.Reset();
        }
        Creature Pursuer(ToolKind tool=ToolKind.Fists,Species kind=Species.Human)
        {
            Reset();
            var c=new Creature {id=1,root=1,kind=kind,position=Pos(31),spawn=Pos(31),
                facing=Vector3.right,intent=Intent.Investigate,goal=hero.pos};
            if(c.Person) c.resident=new Resident {settings=village.data,temper="Безрассудный"};
            if(tool!=ToolKind.Fists) c.tool=new Implement(1,tool,c.position);
            Size(c);
            Wake(c);
            Alert(c,hero.pos,16);
            Plan(c);
            return c;
        }
        void CrossWall(Creature c,Intent expected,Action physics=null)
        {
            Check(c.passage.action==expected,$"маршрут {expected}, выбран {c.passage.action}, узлов {c.path.Count}");
            bool acted=false;
            for(int i=0;i<500 && (c.position.x<53*vs || !c.body.Grounded);i++)
            {
                Tick(dt);
                physics?.Invoke();
                acted|=c.intent==expected;
                Check(c.body.Fits(c.position,vs),"пересечение препятствия "+c.position/vs);
            }
            Check(acted && c.position.x>=53*vs && c.body.Grounded,
                $"{expected}, действие {acted}, позиция {c.position/vs}, состояние {c.intent}");
        }
        try
        {
            Wall(12,wood);
            var man=Pursuer(ToolKind.Axe);
            // Compare the chunked scan with cell-by-cell sampling on both
            // sides of Y=16, including an empty column and the wall itself.
            ResetSurvey();
            int height=Mathf.CeilToInt(man.body.height/vs);
            for(int y=3;y<=Mathf.Min(19,world.sy-height);y++)
            for(int x=43;x<=45;x++)
            {
                int rise=-3;
                bool woody=true;
                for(int dy=-3;dy<height;dy++)
                {
                    int i=world.Idx(x,y+dy,48);
                    if(!registry.BlocksActor(world.g[i],world.state[i]))continue;
                    rise=dy+1;
                    if(dy>=0 && !registry.woody[world.g[i]])woody=false;
                }
                var column=Floor(man,new Vector3Int(x,y,48));
                Check(column.rise==rise && column.wood==woody && !column.door,"пол у границы чанка "+x+", "+y);
            }
            Check(Straight(man,Pos(38,51)) && !Straight(man,Pos(50,51)),"ход по диагонали и блокирующая стена");
            CrossWall(man,Intent.Climb);
            Check(world.g[world.Idx(44,11,48)]==wood,"лишняя рубка при перелезании");
            Check(man.position.x<55*vs,"перелёт через площадку");
            for(int z=0;z<96;z++) ops.Create(world.Idx(44,22,z),1);
            Check(Pursuer().passage.action==Intent.Idle,"перелезание без просвета для головы");
            Wall(2);
            CrossWall(Pursuer(kind:Species.Cat),Intent.Climb);
            Check(Pursuer(kind:Species.Dog).passage.action==Intent.Idle,"прыжок вне профиля вида");
            Wall(18,wood);
            var knife=Pursuer(ToolKind.Knife);
            for(int i=0;i<110;i++) Tick(dt);
            Check(knife.position.x<44*vs && Mathf.Abs(knife.position.z/vs-48)>4 &&
                world.g[world.Idx(44,11,48)]==wood,"боковой поиск вдоль глухой стены с ножом "+knife.position/vs);
            Wall(0,1,51,62);
            var walker=Pursuer(ToolKind.Axe);
            Check(walker.passage.action==Intent.Idle && walker.path[0].x>44*vs,"обход предпочтительнее рубки");
            Wall(18,wood);
            var interrupted=Pursuer(ToolKind.Axe);
            for(int i=0;i<100 && !interrupted.body.WindingUp;i++) Tick(dt);
            Check(interrupted.body.WindingUp,"замах перед сменой материала");
            Wall(18);
            for(int i=0;i<50;i++) Tick(dt);
            Check(world.g[world.Idx(44,11,48)]==1,"удар по заменённой стене");
            Wall(18,wood);
            CrossWall(Pursuer(ToolKind.Axe),Intent.Chop);
            Check(world.g[world.Idx(44,11,48)]==0 && world.g[world.Idx(44,11,40)]==wood &&
                world.g[world.Idx(44,21,48)]==wood,"границы прорубленного прохода");
            Wall(18);
            Check(Pursuer(ToolKind.Axe).passage.action==Intent.Idle,"рубка камня");
            report.AppendLine("PASS П14 ограда, прыжок по виду, глухая стена, обход и проход топором");

            Wall(0,1,50,95);
            var guard=Pursuer();
            TryAmbush(guard,1);
            var model=guard.body.Actor;
            for(int i=0;i<20;i++) { Tick(dt);model.Advance(dt); }
            Check(guard.inCover && model.BodyDrop*model.ModelUnit<-.2f*guard.height*vs &&
                Vector3.Dot(guard.body.Visual.forward,guard.tactics.edge)>.4f,"модель у угла");
            Wall(0);
            for(int i=0;i<20;i++) { Tick(dt);model.Advance(dt); }
            Check(!guard.inCover && !guard.body.Crouching,"подъём после потери укрытия");
            report.AppendLine("PASS П14 положение модели в засаде и подъём после пролома");

            Wall(18);
            Wall(0,1,42,54);
            BodyManager.CheckResidentDoor(world,registry,library,ops,vs,(unlock,simulate)=>
            {
                var locked=Pursuer(ToolKind.Axe);
                Check(locked.passage.action==Intent.Idle && !locked.path.Exists(p=>p.x>44*vs),"замок");
                hero.Visual.forward=Vector3.left;
                var sight=new PlayerSight(hero,new RenderOptions());
                Check(!sight.Sees(locked.body,world,registry,vs),"обзор через закрытую дверь");
                unlock();
                Check(Pursuer(kind:Species.Dog).passage.action==Intent.Idle,"собака за дверью");
                var opener=Pursuer();
                var behindDoor=opener.body.Bounds.center;
                CrossWall(opener,Intent.OpenDoor,simulate);
                Check(sight.Contains(behindDoor) && Clear(sight.origin,behindDoor),"обзор после открытия двери");
            });
            BodyManager.CheckResidentDoor(world,registry,library,ops,vs,(unlock,_)=>
            {
                unlock();
                // Пока физика не двигает створку, ИИ должен отказаться от этого прохода.
                var jam=Pursuer();
                for(int i=0;i<180 && !jam.stuckDoor;i++) Tick(dt);
                Check(jam.stuckDoor && jam.position.x<44*vs,"ожидание у заклиненной створки");
                Tick(dt);
                Check(jam.passage.action!=Intent.OpenDoor,"повторный выбор заклиненной створки");
            });
            report.AppendLine("PASS П14 замок, запрет для животных и проход после поворота двери PhysX");
            BodyManager.CheckResidentDoor(world,registry,library,ops,vs,(unlock,simulate)=>
            {
                unlock();
                var escaping=Pursuer();
                escaping.spawn=escaping.resident.home=Pos(66);
                hero.pos=Pos(11,15);
                escaping.lastSeen=hero.pos;
                escaping.morale.fleeing=true;
                escaping.morale.threat=hero.pos;
                escaping.morale.fear=95;
                escaping.morale.holdUntil=dangerTime+10;
                RememberDanger(escaping,Danger(hero.pos,Threat.Chase));
                SetAction(escaping,Intent.Flee,escaping.spawn,0);
                escaping.intent=Intent.Flee;
                escaping.goal=escaping.spawn;
                Plan(escaping);
                CrossWall(escaping,Intent.OpenDoor,simulate);
                Check(escaping.morale.fleeing && escaping.Objective==Purpose.Survive,
                    "открытие двери отменило побег");
            });
            report.AppendLine("PASS ИИ13 бегство через дверь PhysX без смены задачи");
        }
        finally
        {
            Reset();
            Wall(0);
            hero.pos=saved;
            hero.Visual.rotation=rotation;
            refresh=savedRefresh;
        }
    }
}

public partial class BodyManager
{
    internal static void CheckResidentDoor(VoxelWorld world,MaterialRegistry registry,MaterialLibrary library,
        CellOperations operations,float vs,Action<Action,Action> test)
    {
        var scene=SceneManager.CreateScene("Resident door "+Guid.NewGuid(),new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var saved=Instance;
        try
        {
            var host=new GameObject("Resident door");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host,scene);
            var m=host.AddComponent<BodyManager>();
            m.wc=host.AddComponent<WorldController>();
            m.wc.voxelSize=vs;
            m.wc.library=library;
            m.w=world;
            m.ops=operations;
            m.reg=registry;
            m.RefreshCollidable();
            m.doorWidth=HouseLayout.DoorWidth;
            m.doorHeight=HouseLayout.DoorHeight;
            if(!m.SpawnDoor(new Vector3Int(44,5,41),Vector3Int.forward)) throw new InvalidOperationException("П14 дверь");
            var door=m.bodies[0];
            SceneManager.MoveGameObjectToScene(door.go,scene);
            door.rb.interpolation=RigidbodyInterpolation.None;
            door.rb.useGravity=false;
            if(!m.TrySetDoorLocked(door.go,true)) throw new InvalidOperationException("П14 засов");
            var physics=scene.GetPhysicsScene();
            void Refresh()
            {
                m.CollectFootprint();
                m.BuildCellMap();
            }
            Refresh();
            bool running=false;
            test(()=>m.TrySetDoorLocked(door.go,false),()=>{running=true;physics.Simulate(.02f);Refresh();});
            if(running && Mathf.Abs(door.hinge.Angle(door.rb.rotation))<40)
                throw new InvalidOperationException("П14 створка не открылась");
        }
        finally
        {
            Instance=saved;
            SceneManager.UnloadSceneAsync(scene);
        }
    }
}
