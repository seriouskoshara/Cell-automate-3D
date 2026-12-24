#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

[InitializeOnLoad]
public static class MapCheck
{
    const string Key="MapCheck.Run";
    public static void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException();
        EditorApplication.delayCall+=()=>
        {
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var owner=Object.FindAnyObjectByType<WorldController>();
            owner.settlement=SettlementMode.Impact;
            owner.seed=777; owner.randomSeed=false;
            owner.windowRadius=5;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        };
    }

    static MapCheck()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if (state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            var owner=Object.FindAnyObjectByType<WorldController>();
            int start=Time.frameCount,phase=0,frame=0,version=0;
            long ticks=0;
            Vector3 position=default;
            double begin=EditorApplication.timeSinceStartup;
            EditorApplication.update+=Tick;
            void Tick()
            {
                try
                {
                    if (EditorApplication.timeSinceStartup-begin>60) throw new TimeoutException();
                    if (Time.frameCount<start+12 || Time.frameCount==frame) return;
                    frame=Time.frameCount;
                    if (phase==0)
                    {
                        Time.timeScale=.75f;
                        owner.OpenMap();
                        ticks=owner.Grid.SimulationTicks;
                        version=owner.Grid.WindowVersion;
                        position=owner.Player.pos;
                        phase=1;
                    }
                    if (!WorldController.MapOpen || Time.timeScale!=0 || ticks!=owner.Grid.SimulationTicks ||
                        owner.Player.pos!=position || owner.Grid.WindowVersion!=version)
                        throw new InvalidOperationException("Во время просмотра изменился мир");
                    var map=owner.TestMap;
                    if (map.View.panel.width<=0) map.View.panel=new Rect(0,0,1080,640);
                    map.Refresh();
                    if (!map.Ready || map.Busy) return;
                    if (phase==1)
                    {
                        map.View.Focus(new Vector2(7800,7550),48);
                        map.Refresh();
                        phase=2;
                        return;
                    }
                    if (!map.Detailed) throw new InvalidOperationException("Нет детализации карты");
                    if (phase==2)
                    {
                        map.View.Focus(new Vector2(4096,4096),64);
                        map.Refresh();
                        phase=3;
                        return;
                    }
                    owner.CloseMap();
                    if (WorldController.MapOpen || Time.timeScale!=.75f) throw new InvalidOperationException("Выход из карты");
                    Debug.Log("PASS Карта в Play, пауза, приближение, неподвижное окно и восстановление скорости времени");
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
#endif
