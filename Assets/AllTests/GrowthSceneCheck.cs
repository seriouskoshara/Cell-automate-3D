#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

// Only the isolated batch runner opens a scene or changes a clock.
[InitializeOnLoad]
public static class GrowthSceneCheck
{
    const string Key="CellAutomate.GrowthSceneCheck";
    public static void Batch()=>Launch(0);
    public static void StreetBaseline()=>Launch(1);
    public static void StreetEnabled()=>Launch(2);

    static void Launch(int mode)
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        EditorApplication.delayCall+=()=>
        {
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            var controller=Object.FindAnyObjectByType<WorldController>();
            controller.settlement=mode==0?SettlementMode.Impact:SettlementMode.Village;
            controller.villageEnemies=mode!=0;
            controller.evolution.tissueGrowth=mode!=1;
            controller.houseTurns=1;
            SessionState.SetInt(Key+".mode",mode);
            controller.randomSeed=false;controller.seed=777;controller.windowRadius=9;
            controller.playerDiameterCells=6;
            SessionState.SetBool(Key,true);
            EditorApplication.EnterPlaymode();
        };
    }

    static GrowthSceneCheck()
    {
        EditorApplication.playModeStateChanged+=change=>
        {
            if(change!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false))return;
            SessionState.SetBool(Key,false);
            var controller=Object.FindAnyObjectByType<WorldController>();
            int mode=SessionState.GetInt(Key+".mode",0);
            var sample=new GrowthSceneCheckState();
            var street=mode!=0?new StreetFight():null;
            if(street!=null)
            {
                Time.captureDeltaTime=1f/60;
                Debug.Log($"Street control 60 Hz, growth {controller.evolution.tissueGrowth}");
            }
            double start=EditorApplication.timeSinceStartup;
            int first=Time.frameCount,frame=-1;
            string failure=null;
            void Observe(string message,string trace,LogType type)
            {
                if(type==LogType.Exception)failure??=message+"\n"+trace;
            }
            Application.logMessageReceived+=Observe;
            void Tick()
            {
                try
                {
                    if(failure!=null)throw new Exception(failure);
                    if(EditorApplication.timeSinceStartup-start>180)throw new TimeoutException("Окно эволюции");
                    if(Time.frameCount<first+12 || frame==Time.frameCount)return;
                    frame=Time.frameCount;
                    if(street!=null)
                    {
                        if(!street.Tick(controller))return;
                        Debug.Log("Growth street PASS");
                    }
                    else if(!sample.Tick(controller))return;
                    EditorApplication.update-=Tick;
                    Application.logMessageReceived-=Observe;
                    EditorApplication.Exit(0);
                }
                catch(Exception e)
                {
                    EditorApplication.update-=Tick;
                    Application.logMessageReceived-=Observe;
                    sample.Dispose();Debug.LogException(e);EditorApplication.Exit(1);
                }
            }
            EditorApplication.update+=Tick;
        };
    }
}

internal sealed class GrowthSceneCheckState
{
    int phase,count,frame;
    double frozenTime,begin,last,cpuStart;
    int beforeGc;
    bool cameraEnabled;
    string voice,inhale,exhale;
    Unity.Profiling.ProfilerRecorder allocation;
    long allocated;
    readonly List<double> frames=new();
    readonly List<double> growthFrames=new();
    float readyAt=-1,previousTime;
    readonly List<VillagePopulation.Creature> affected=new(),skipped=new();
    VillagePopulation.Creature example;
    internal void Dispose(){if(allocation.Valid)allocation.Dispose();}
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    internal bool Tick(WorldController world)
    {
        world.JoinSimulation();
        var p=world.Population;
        if(p==null)return false;
        switch(phase)
        {
            case 0:
                Check(p.Run && p.growthEnabled,"Забег не запущен");
                p.PlaceGrowthSubjects();
                count=p.all.Count;frozenTime=p.clock.elapsed;
                world.GrowthTestMenu(MenuPage.Mutations);phase++;
                return false;
            case 1:
                if(++frame<4)return false;
                Check(p.clock.elapsed==frozenTime && p.all.Count==count && Time.timeScale==0,"Полигон изменил забег");
                world.GrowthTestMenu(MenuPage.Game);frame=0;
                foreach(var c in p.all)
                    if(c.Alive && p.InGrowthArea(c))
                        (p.ReceivesPulse(c,1)?affected:skipped).Add(c);
                Check(affected.Count>0 && skipped.Count>0,"Импульс должен затронуть часть поселения");
                p.clock.next=p.clock.elapsed+.0001;
                cpuStart=FrameProbe.ProcessMs();
                beforeGc=GC.CollectionCount(0);
                cameraEnabled=world.TestCamera.enabled;
                allocation=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocated In Frame");
                begin=last=EditorApplication.timeSinceStartup;phase++;
                return false;
            case 2:
                if(allocation.Valid)allocated+=allocation.LastValue;
                if(!p.Processing)return false;
                frozenTime=p.clock.elapsed;phase++;return false;
            case 3:
                if(allocation.Valid)allocated+=allocation.LastValue;
                var now=EditorApplication.timeSinceStartup;
                if(p.Processing)
                {
                    Check(p.clock.elapsed==frozenTime,"Шли часы мира");
                    if(p.ShowingGrowth)Check(!world.TestCamera.enabled,"Мир отрисовывается за экраном мутации");
                    var (time,ready)=p.PortraitTiming();
                    if(ready && readyAt<0)readyAt=time;
                    if(previousTime>=GrowthScene.Sprout && previousTime<GrowthScene.Formed)
                    {
                        Check(ready,"Сетка не готова к началу роста");
                        growthFrames.Add((now-last)*1000);
                    }
                    previousTime=time;
                    if(world.Sound!=null)
                    {
                        Check(world.Sound.GrowthChannel("Wade")==null,"Всплеск воды в сцене роста");
                        voice??=world.Sound.GrowthChannel("CryGrowth");
                        inhale??=world.Sound.GrowthChannel("InGrowth");
                        exhale??=world.Sound.GrowthChannel("OutGrowth");
                    }
                    frames.Add((now-last)*1000);last=now;
                    return false;
                }
                frames.Sort();
                Check(world.TestCamera.enabled==cameraEnabled,"После мутации не восстановлена камера");
                if(world.Sound!=null)
                {
                    if(world.sounds.speech*world.sounds.master>0)
                    {
                        var key=WorldAudio.GrowthVoice(affected.Single(c=>c.shows==1)).key;
                        Check(voice=="Cry"+key && inhale=="In"+key && exhale=="Out"+key,"Несогласованный голос мутации");
                    }
                    Check(world.Sound.GrowthChannel("")==null,"Остался звук после показа");
                }
                Check(frames.Count>1 && Time.timeScale==1,"Пауза не восстановлена");
                Check(affected.All(c=>c.history.Count==1 && c.cycle==1),"Потерян импульс");
                Check(skipped.All(c=>c.history.Count==0 && c.traits.Count==0 && c.shows==0 &&
                    c.humanity==100 && c.rights.Count==0),"Пропущенный импульс изменил жителя");
                Check(affected.Count(c=>c.shows==1)==1,"Показано несколько носителей");
                var shown=affected.Single(c=>c.shows==1);
                growthFrames.Sort();
                Check(readyAt>=0 && readyAt<GrowthScene.Sprout && growthFrames.Count>0,"Нет предварительной загрузки стадий");
                Debug.Log($"Growth playback ready at {readyAt:F3}s, {growthFrames.Count} frames, "+
                    $"p95 {growthFrames[(growthFrames.Count-1)*95/100]:F2}ms max {growthFrames[^1]:F2}ms");
                Check(shown.Person && shown.humanity==affected.Where(c=>c.Person && (!c.history[0].failed || c.history[0].divided))
                    .Min(c=>c.humanity),"Неверный носитель");
                Debug.Log(allocated>0 ? $"PULSE managedMiB={allocated/1048576d:F1}" : "PULSE managedMiB=n/a");
                Dispose();
                double cpu=FrameProbe.ProcessMs()-cpuStart;
                if(cpu>0)Debug.Log($"PULSE processMs={cpu:F1} avgCores={cpu/(1000*(EditorApplication.timeSinceStartup-begin)):F2} "+
                    $"logical={Environment.ProcessorCount} GC={GC.CollectionCount(0)-beforeGc}");
                Debug.Log($"Growth scene {affected.Count} affected, {p.active.Count} active, {frames.Count} frames, "+
                    $"{now-begin:F2}s, median {frames[frames.Count/2]:F2}ms p95 {frames[(frames.Count-1)*95/100]:F2}ms");
                frame=0;phase++;return false;
            case 4:
                if(++frame<10)return false;
                example=p.active.FirstOrDefault(c=>c.HasGrowth && c.Person && c.body?.Actor?.grown!=null);
                Check(example!=null,"Нет активной модели после импульса");
                p.VerifyGrowthLook();
                p.VerifyDetached(example);
                world.GrowthTestMenu(MenuPage.Residents);
                WorldController.TestGrowth(example,0);
                count=p.all.Count;frozenTime=p.clock.elapsed;frame=0;phase++;
                return false;
            default:
                if(++frame<16)return false;
                Check(Time.timeScale==0 && p.clock.elapsed==frozenTime && p.all.Count==count,"Просмотр истории затронул оригинал");
                world.GrowthTestMenu(MenuPage.Game);
                Debug.Log("Growth scene PASS");
                return true;
        }
    }
}

internal sealed partial class VillagePopulation
{
    internal (float,bool) PortraitTiming()=>(showing,queuedStages && portraits.Ready(featured.result));

    internal void VerifyGrowthLook()
    {
        int index=active.FindIndex(c=>c.HasGrowth && CanKeepLook(c) && c.body.Actor &&
            c.altered && c.body.Actor.model==c.altered && c.body.Actor.Surfaces.Count>0);
        if(index<0)throw new Exception("Нет здоровой модели для проверки кэша");
        var c=active[index];
        var anatomy=c.anatomy;
        int originalParts=c.body.Actor.Surfaces.Count;
        Sleep(index);
        if(c.saved==null || c.cachedGrowth!=anatomy || c.surfaces.Count==0)
            throw new Exception($"Не сохранены поверхности мутанта #{c.id}, {c.surfaceBytes} байт, {c.surfaces?.Count}/{originalParts}");
        if(lookBytes>LookBudget)throw new Exception("Превышен бюджет внешности");
        int savedParts=c.surfaces.Count;
        var part=c.surfaces.First();
        Wake(c);
        if(c.body==null || c.anatomy!=anatomy || c.saved!=null || c.cachedGrowth!=null ||
           c.body.Actor.Surfaces.Count!=originalParts ||
           !c.body.Actor.Surfaces.TryGetValue(part.Key,out var surface) ||
           !surface.sharedMesh || surface.sharedMesh!=part.Value)
            throw new Exception("Потеря модели или повторная сборка при возвращении");
        Debug.Log($"Growth cache PASS • {savedParts}/{originalParts} parts retained, {c.surfaceBytes/1048576d:F1} MiB");
    }

    internal void VerifyDetached(Creature owner)
    {
        var before=owner.rights.Count;
        var seed=GrowthEvent.Signal("Bud",777,owner.id,2,owner.humanity,14,GrowthError.None);
        var result=GrowthRun.Apply(owner.anatomy,seed);
        if(result.detached==null || result.detached.blocks.Count==0)throw new Exception("Почка не отделилась");
        QueueFragment(owner,result.detached,"Bud",owner.position+Vector3.up*vs);
        var f=fragments[^1];ShowFragment(f);
        var point=f.tissue.blocks[0];
        var mesh=f.body.Actor.Surfaces[point.partId];
        if(f.body.Actor.grown.Part(mesh.transform.TransformPoint(point.Box.center))==0)
            throw new Exception("Нет контакта с отделившейся тканью");
        f.body.life.Hit(new ActorHit(100,DamageType.Physical,"Проверка отделения",f.position));
        MoveFragments(.01f);
        if(fragments.Contains(f) || owner.rights.Count!=before)throw new Exception("Дублирование прав фрагмента");
        Debug.Log("Growth independent fragment PASS");
    }

    internal void PlaceGrowthSubjects()
    {
        var subjects=all.FindAll(c=>c.Alive && c.Person && c.body==null && InGrowthArea(c) && ReceivesPulse(c,1));
        var origin=Vector3Int.FloorToInt(hero.pos/vs);
        int next=0;
        for(int z=-40;z<=40 && next<Math.Min(6,subjects.Count);z+=8)
        for(int x=-40;x<=40 && next<Math.Min(6,subjects.Count);x+=8)
        {
            int px=origin.x+x,pz=origin.z+z;
            if(!world.ContainsXZ(px,pz))continue;
            var a=new Vector3(px+.5f,village.WalkHeight(px,pz)+1,pz+.5f)*vs;
            if(!Loaded(a) || !village.InZone(a/vs) || !hero.Fits(a,vs) || hero.Fits(a-Vector3.up*vs,vs))continue;
            var subject=subjects[next];
            subject.position=a;Wake(subject);
            if(subject.body!=null)next++;
        }
        Debug.Log("Growth subjects "+next);
        var person=active.Find(c=>c.Person && InGrowthArea(c));
        if(person==null)throw new InvalidOperationException("Нет участка для проверки моделей");
        float hp=person.life.HP;
        WoundGrowth(person,11,8);
        WoundGrowth(person,11,8);
        if(person.life.HP!=hp || !person.condition.TryGetValue(11,out var damage) || damage.injury!=.25f)
            throw new InvalidOperationException("Локальная травма до мутации");
    }
    internal bool InGrowthArea(Creature c)=>village.InZone(c.position/vs);
}

internal sealed partial class WorldAudio
{
    internal string GrowthChannel(string prefix)
    {
        foreach(var v in voices)
            if(v.growthCue && v.started && v.source.volume>0 && v.source.clip && v.key.StartsWith(prefix,StringComparison.Ordinal))return v.key;
        return null;
    }
}

public partial class WorldController
{
    internal void GrowthTestMenu(MenuPage page)=>SwitchMenu(page);
}
#endif
