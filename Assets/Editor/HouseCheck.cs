using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

[InitializeOnLoad]
public static class HouseCheck
{
    const string Key="HouseCheck.Run";
    public static void Stand() => Run(SettlementMode.House);
    public static void Village() => Run(SettlementMode.Impact);
    public static void Street()
    {
        if(!StreetReview.Enabled) throw new ArgumentException("Укажите -streetSite 4 или -streetSite 17");
        Run(SettlementMode.Village);
    }
    public static void StandardHealth()
    {
        SessionState.SetBool(Key+".standard",true);
        Skirmish();
    }

    public static void Skirmish()
    {
        SessionState.SetBool(Key+".fight",true);
        Run(SettlementMode.Village);
    }

    public static void Campaign()
    {
        SessionState.SetBool(Key+".campaign",true);
        Run(SettlementMode.Impact);
    }

    static void Run(SettlementMode mode)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException();
        // Дать редактору закончить отложенную индексацию до смены сцены.
        EditorApplication.delayCall+=()=>
        {
            try { StartScene(mode); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        };
    }

    static void StartScene(SettlementMode mode)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var world=Object.FindAnyObjectByType<WorldController>();
        world.settlement=mode;
        world.houseTurns=1;
        world.randomSeed=false;
        world.seed=777;
        world.villageEnemies=mode==SettlementMode.Village;
        // В проверке улицы одновременно наблюдаем столбы, вход и мебель.
        // Выгрузка дома при радиусе 6 проверяется отдельно в EstatePlayCheck.
        world.windowRadius=world.villageEnemies||mode==SettlementMode.Impact&&world.estates.enabled ? 9 : 6;
        world.playerDiameterCells=6;
        if(StreetReview.Enabled) StreetReview.Prepare(world);
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    static HouseCheck()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if (state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            var controller=Object.FindAnyObjectByType<WorldController>();
            var review=StreetReview.Enabled?controller.gameObject.AddComponent<StreetReview>():null;
            double begin=EditorApplication.timeSinceStartup;
            int start=Time.frameCount;
            HingeJoint door=null;
            Rigidbody stool=null;
            Vector3 stoolStart=default;
            VillageRoute route=null;
            StreetFight fight=SessionState.GetBool(Key+".fight",false) ?
                new StreetFight {standard=SessionState.GetBool(Key+".standard",false)} : null;
            SessionState.SetBool(Key+".standard",false);
            SessionState.SetBool(Key+".fight",false);
            RunScenario scenario=SessionState.GetBool(Key+".campaign",false) ? new RunScenario() : null;
            SessionState.SetBool(Key+".campaign",false);
            float openedAt=0, pushedAt=-1, atGate=-1;
            int frame=-1;
            EditorApplication.update+=Tick;
            void Tick()
            {
                try
                {
                    if (EditorApplication.timeSinceStartup-begin>180) throw new TimeoutException();
                    if(review)
                    {
                        if(review.Failed) throw new InvalidOperationException("С18 прерван");
                        if(!review.Done) return;
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if (Time.frameCount<start+12) return;
                    if(fight!=null)
                    {
                        if(!fight.Tick(controller)) return;
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if(scenario!=null)
                    {
                        if(!scenario.Tick(controller,EditorApplication.timeSinceStartup)) return;
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if (route!=null)
                    {
                        if (!route.Tick(controller)) return;
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if(atGate>=0)
                    {
                        // Ускоренная ходьба прошла весь участок за один кадр. Дождёмся
                        // колонок со столбами и запаса для физической створки.
                        var a=controller.TestVillage.HomeLeaf.anchor;
                        var grid=controller.Grid;
                        if(Time.time-atGate>6)throw new TimeoutException($"Калитка вне окна {a}, начало {grid.MinX}, {grid.MinZ}");
                        if(controller.Window.Busy||!grid.ContainsXZ(a.x-19,a.z-19)||!grid.ContainsXZ(a.x+19,a.z+19))return;
                        route=new VillageRoute(controller,door);
                        return;
                    }
                    if (pushedAt>=0)
                    {
                        if (Time.time-pushedAt<2) return;
                        HouseTests.CheckStop(controller,door);
                        if (!stool || Vector3.Distance(stool.position,stoolStart)<controller.voxelSize)
                            throw new InvalidOperationException("Не сдвинулся табурет");
                        Debug.Log("PASS Пинок сдвинул табурет в кухне");
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if (door==null)
                    {
                        var doors=Object.FindObjectsByType<HingeJoint>();
                        int count=doors.Length;
                        Debug.Log($"Створок на стенде {count}");
                        if (count==0 || controller.settlement==SettlementMode.House && count!=1+controller.TestHouse.otherDoors.Count)
                            throw new InvalidOperationException("Проверьте установку дверей");
                        door=HouseTests.Entrance(controller,doors);
                        if (!BodyManager.Instance.TrySetDoorLocked(door.gameObject,true)) throw new InvalidOperationException("Засов");
                        HouseTests.Walk(controller,false);
                        HouseTests.StartWalk(controller);
                        openedAt=Time.time;
                        return;
                    }
                    if (frame==Time.frameCount) return;
                    frame=Time.frameCount;
                    // В доме проверяем один импульс U без помощи ходьбы, в деревне — только ходьбу.
                    if (controller.settlement==SettlementMode.House && Mathf.Abs(door.angle)<80)
                    {
                        if (Time.time-openedAt>4) throw new InvalidOperationException($"U не открыла дверь, угол {door.angle}°");
                        return;
                    }
                    if (!HouseTests.PushThrough(controller))
                    {
                        if (Time.time-openedAt>8) throw new InvalidOperationException($"Нет прохода, угол {door.angle}°");
                        return;
                    }
                    Debug.Log($"Угол двери в проёме {door.angle}°");
                    if (!(Mathf.Abs(door.angle)>=80)) throw new InvalidOperationException("Створка застряла");
                    HouseTests.Walk(controller,true);
                    if (controller.settlement==SettlementMode.Impact)
                    {
                        atGate=Time.time;
                        return;
                    }
                    HouseTests.StandInDoorway(controller,door);
                    stool=HouseTests.CheckFurniture(controller);
                    stoolStart=stool.position;
                    pushedAt=Time.time;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(1);
                }
            }
        };
    }
}
