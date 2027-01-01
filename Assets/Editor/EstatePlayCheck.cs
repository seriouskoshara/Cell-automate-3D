using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Profiling;
using Object=UnityEngine.Object;

// Только в копии проекта. Вход через реальную сцену, без сохранения сцены на диск.
[InitializeOnLoad]
public static class EstatePlayCheck
{
    const string Key="GH.Play";
    public static void Batch()=>Begin(true);
    public static void Baseline()=>Begin(false);
    static void Begin(bool enabled)=>EditorApplication.delayCall+=()=>StartCopy(enabled);
    static void StartCopy(bool enabled)
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var c=Object.FindAnyObjectByType<WorldController>();
        c.seed=777;c.randomSeed=false;c.windowRadius=6;c.windowMargin=0;
        c.settlement=SettlementMode.Impact;
        c.estates=new EstateSettings{enabled=enabled};
        c.villageCatalog.controlStreet=true;
        SessionState.SetInt(Key,enabled?2:1);
        EditorApplication.EnterPlaymode();
    }
    static EstatePlayCheck()
    {
        EditorApplication.playModeStateChanged+=s=>{
            int mode=SessionState.GetInt(Key,0);
            if(s!=PlayModeStateChange.EnteredPlayMode||mode==0)return;
            SessionState.SetInt(Key,0);
            var c=Object.FindAnyObjectByType<WorldController>();
            var frames=new List<float>();
            int frame=-1,step=0,start=0,target=0;
            long peak=0;
            Vector3Int hole=default;
            bool returning=false,unloaded=false;
            HingeJoint door=null;
            Rigidbody small=null;
            Vector3 position=default;
            bool stored=false;
            double begin=EditorApplication.timeSinceStartup;
            void Tick()
            {
                try{
                    if(EditorApplication.timeSinceStartup-begin>200)throw new TimeoutException("ГХ окно "+step);
                    if(frame==Time.frameCount||Time.frameCount<10||c.Window==null)return;
                    frame=Time.frameCount;
                    c.JoinSimulation();
                    if(c.Window.Error!=null)throw c.Window.Error;
                    var h=c.TestHouse;
                    var grid=c.Grid;
                    if(step==0){
                        if((h.estate!=null)!=(mode==2))throw new Exception("Режим генератора");
                        door=HouseTests.Entrance(c,Object.FindObjectsByType<HingeJoint>());
                        if(mode==2){
                            var item=h.items.Find(i=>i.room==HousePlan.Room.Kitchen&&i.model.furnishing.support==BlockModel.Furnishing.Support.Surface);
                            position=item.bounds.center*c.voxelSize;
                            small=Array.Find(Object.FindObjectsByType<Rigidbody>(),b=>Vector3.Distance(b.position,position)<c.voxelSize);
                            if(!small)throw new Exception("Пропал предмет на кухне");
                        }
                        hole=h.World(1-h.X,5,-h.Z);
                        if(grid.g[grid.Idx(hole.x,hole.y,hole.z)]==0)throw new Exception("Нет стены "+hole);
                        c.TestOperations.Clear(grid.Idx(hole.x,hole.y,hole.z));
                        start=grid.MinX+grid.sx/2;
                        target=start;
                        Debug.Log($"ГХ Play {mode} · {h.estate?.Title} · старт {c.TestVillage.spawn} · дверь {door.name}");
                    }
                    else frames.Add(Time.unscaledDeltaTime*1000);
                    peak=Math.Max(peak,Profiler.GetTotalAllocatedMemoryLong());
                    if(!grid.In(hole.x,hole.y,hole.z))unloaded=true;
                    if(small&&!small.gameObject.activeSelf)stored=true;
                    if(step>8&&!c.Window.Busy){
                        if(target>=start+grid.sx+32)returning=true;
                        if(returning&&target==start&&grid.MinX==start-grid.sx/2){
                            if(!unloaded||grid.g[grid.Idx(hole.x,hole.y,hole.z)]!=0||!door||!door.gameObject.activeSelf)
                                throw new Exception($"ГХ возврат {unloaded} {hole} {door}");
                            var active=HouseTests.Entrance(c,Object.FindObjectsByType<HingeJoint>());
                            if(active!=door)throw new Exception("Повторная установка двери");
                            if(mode==2){
                                var restored=Array.FindAll(Object.FindObjectsByType<Rigidbody>(),b=>Vector3.Distance(b.position,position)<c.voxelSize);
                                if(!stored||restored.Length!=1||restored[0]!=small)throw new Exception("Утварь при возврате");
                                Debug.Log($"ГХ утварь · вернулся тот же предмет {small.name}, без дублей");
                            }
                            frames.Sort();
                            Debug.Log($"ГХ Play OK режим {mode}, сдвигов {c.Window.Shifts}, p95 {frames[(frames.Count-1)*95/100]:F1} мс ({frames.Count} кадров), пик Unity {peak/1048576} МиБ");
                            EditorApplication.update-=Tick;
                            EditorApplication.Exit(0);return;
                        }
                        if(Math.Abs(c.Window.X-((target-grid.sx/2)>>4))<=1)
                            target=Math.Max(start,target+(returning?-16:16));
                    }
                    Vector3 pos=c.Player.pos;
                    pos.x=(target+.5f)*c.voxelSize;
                    pos.y=(VillagePlan.Ground+82)*c.voxelSize;
                    c.Player.pos=pos;
                    step++;
                }
                catch(Exception e){Debug.LogException(e);EditorApplication.update-=Tick;EditorApplication.Exit(1);}
            }
            EditorApplication.update+=Tick;
        };
    }
}
