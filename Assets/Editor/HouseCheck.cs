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
        world.windowRadius=6;
        world.playerDiameterCells=6;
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
            double begin=EditorApplication.timeSinceStartup;
            int start=Time.frameCount;
            HingeJoint door=null;
            VillageRoute route=null;
            float openedAt=0;
            EditorApplication.update+=Tick;
            void Tick()
            {
                try
                {
                    if (EditorApplication.timeSinceStartup-begin>180) throw new TimeoutException();
                    if (Time.frameCount<start+12) return;
                    if (route!=null)
                    {
                        if (!route.Tick(controller)) return;
                        EditorApplication.update-=Tick;
                        EditorApplication.Exit(0);
                        return;
                    }
                    if (door==null)
                    {
                        var doors=Object.FindObjectsByType<HingeJoint>();
                        int count=doors.Length;
                        Debug.Log($"Створок на стенде {count}");
                        if (count==0 || controller.settlement==SettlementMode.House && count!=1)
                            throw new InvalidOperationException("Проверьте установку дверей");
                        door=HouseTests.Entrance(controller,doors);
                        HouseTests.Walk(controller,false);
                        if (!BodyManager.Instance.ToggleHinge(door.gameObject)) throw new InvalidOperationException("Петля");
                        openedAt=Time.time;
                        return;
                    }
                    if (Time.time-openedAt<3) return;
                    Debug.Log($"Угол двери в проёме {door.angle}°");
                    if (!(Mathf.Abs(door.angle)>=80)) throw new InvalidOperationException("Створка застряла");
                    HouseTests.Walk(controller,true);
                    if (controller.settlement==SettlementMode.Impact)
                    {
                        route=new VillageRoute(controller,door);
                        return;
                    }
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(0);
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
