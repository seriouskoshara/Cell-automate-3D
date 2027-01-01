#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Standalone Play Mode regression runner. Never changes the saved SampleScene.
[InitializeOnLoad]
public static class VillageLoadCheck
{
    const string Key="VillageLoadCheck";
    static string Option(string name,string fallback)
    {
        var args=Environment.GetCommandLineArgs();
        int i=Array.IndexOf(args,name);
        return i>=0 && i+1<args.Length?args[i+1]:fallback;
    }
    // Export only after measuring the whole run, including heap and GC counters.
    static void WriteSteps(string mode,int cycles,List<double> times,List<(PerfStats.CrowdSample step,int gc,long camera)> steps,CrowdDrawCheck draw)
    {
        var csv=new System.Text.StringBuilder("frame,ms,gc,camera,total,skin,death,sleep,fallen,world,route,contact,decision,growth,behavior,pose,cut,resolve,flood,wound,model,shoot,cost,id,part,searches,damage,swaps,remounts,deaths");
        csv.AppendLine(draw==null?"":",actorsDrawn");
        string Ms(long v)=>PerfStats.ToMs(v).ToString("F4",System.Globalization.CultureInfo.InvariantCulture);
        for(int i=0;i<times.Count;i++)
        {
            var (s,gc,camera)=steps[i];
            string ms=times[i].ToString("F4",System.Globalization.CultureInfo.InvariantCulture);
            csv.AppendLine($"{i},{ms},{gc},{Ms(camera)},{Ms(s.total)},{Ms(s.skin)},{Ms(s.death)},{Ms(s.sleep)},{Ms(s.fallen)},"+
                $"{Ms(s.world)},{Ms(s.route)},{Ms(s.contact)},{Ms(s.decision)},{Ms(s.growth)},{Ms(s.behavior)},{Ms(s.pose)},"+
                $"{Ms(s.cut)},{Ms(s.resolve)},{Ms(s.flood)},{Ms(s.wound)},{Ms(s.model)},{Ms(s.shoot)},{Ms(s.cost)},"+
                $"{s.id},{s.part},{s.searches},{s.damage},{s.swaps},{s.remounts},{s.deaths}"+(draw==null?"":","+draw.Drawn(i)));
        }
        System.IO.Directory.CreateDirectory("Logs");
        string path=$"Logs/Actors-{mode}-{cycles}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.csv";
        System.IO.File.WriteAllText(path,csv.ToString());
        Debug.Log($"CROWD {mode} {path} "+PerfStats.slowestCrowd.Report());
    }
    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var w=UnityEngine.Object.FindAnyObjectByType<WorldController>();
        w.randomSeed=false;w.seed=777;w.settlement=SettlementMode.Impact;
        var mode=Option("-loadCase","fire");
        if(!Walking(mode))
        {
            w.windowRadius=mode=="village"?20:10;
            w.lockCameraDist=110;
        }
        w.houseTurns=1;
        w.evolution.tissueGrowth=true;w.evolution.voxelDamage=true;
        // The fixed crowd must contain the requested number of mutation events per subject.
        // Street runs retain the scene's natural probability.
        if(mode is "mutant" or "battle")w.evolution.mutationChance=1;
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }
    static bool Walking(string mode)=>mode is "walk" or "turn" or "roam";

    static VillageLoadCheck()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            if(state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false))return;
            SessionState.SetBool(Key,false);
            var controller=UnityEngine.Object.FindAnyObjectByType<WorldController>();
            var mode=Option("-loadCase","fire");
            int cycles=Mathf.Clamp(int.Parse(Option("-loadCycles","6")),0,24);
            bool full=Option("-fullGeometry","0")=="1";
            int frames=Mathf.Clamp(int.Parse(Option("-loadFrames","300")),30,3600);
            bool walking=Walking(mode);
            int crowd=walking ? 0 : mode switch{"normal" or "mixed" or "mutant"=>100,"battle"=>50,"fire" or "village"=>0,
                _=>throw new ArgumentException("Expected walk, turn, roam, normal, mixed, mutant, fire, village or battle")};
            int houses=mode=="village"?3:mode is "fire" or "battle"?1:0;
            int falls=Mathf.Clamp(int.Parse(Option("-loadFalls","0")),0,Math.Min(crowd, (frames-1)/8));
            Time.captureDeltaTime=1f/60;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            var times=new List<double>(frames);
            var steps=new List<(PerfStats.CrowdSample step,int gc,long camera)>(frames);
            string actorDraw=Option("-actorDraw","");
            CrowdDrawCheck drawCheck=null;
            var timing=new FrameTiming[1];
            double gpu=0;int samples=0;
            int first=Time.frameCount,prev=-1,phase=0,placed=0,burned=0;
            var started=EditorApplication.timeSinceStartup;
            double last=0;
            Vector3 start=default;
            int shifts=0,visible=0,decisions=0,packed=0,unpacked=0;
            double cpu=0,begin=0;
            long cameraTicks=0,previousActors=0,previousRender=0,previousWake=0;
            double slow=0;
            long slowCamera=0,slowActors=0,slowRender=0,slowWake=0;
            long memory=0,allocated=0,batches=0,draws=0,casters=0;int collections=0;
            Unity.Profiling.ProfilerRecorder gc=default,batch=default,draw=default,shadow=default;
            RenderTexture target=null;
            string failure=null;
            void Observe(string message,string trace,LogType type)
            {
                if(type==LogType.Exception || type==LogType.Error)failure??=message+" "+trace;
            }
            Application.logMessageReceived+=Observe;
            void Exit(int code)
            {
                EditorApplication.update-=Tick;
                Application.logMessageReceived-=Observe;
                if(gc.Valid)gc.Dispose();
                if(batch.Valid)batch.Dispose();
                if(draw.Valid)draw.Dispose();
                if(shadow.Valid)shadow.Dispose();
                Time.captureDeltaTime=0;
                if(target)
                {
                    controller.TestCamera.targetTexture=null;
                    target.Release();UnityEngine.Object.Destroy(target);
                }
                EditorApplication.Exit(code);
            }
            void Tick()
            {
                try
                {
                    if(failure!=null)throw new Exception(failure);
                    if(EditorApplication.timeSinceStartup-started>360)throw new TimeoutException(mode);
                    if(Time.frameCount<first+12 || prev==Time.frameCount)return;
                    prev=Time.frameCount;
                    var p=controller.Population;
                    if(p==null)return;
                    controller.JoinSimulation();
                    var camera=controller.TestCamera;
                    if(mode=="turn" && !controller.FirstPerson)
                        throw new InvalidOperationException("Поворот камеры требует вида от первого лица");
                    void Walk()
                    {
                        p.WalkStreet();
                        if(mode=="turn")controller.TestStreetTurn();
                    }
                    if(phase==0)
                    {
                        target=new RenderTexture(1280,720,24);
                        camera.enabled=false;camera.targetTexture=target;
                        if(walking)p.PrepareWalk(mode=="roam");
                        else p.PrepareLoad(crowd,mode is "mutant" or "battle",mode=="mixed",cycles);
                        if(actorDraw!="")
                        {
                            if(mode!="mixed")throw new ArgumentException("-actorDraw needs -loadCase mixed");
                            drawCheck=new CrowdDrawCheck(actorDraw,int.Parse(Option("-drawBlock","24")),frames,camera,p,controller.Player);
                        }
                        placed=p.active.Count;
                        phase=1;
                    }
                    if(drawCheck!=null)
                    {
                        if(controller.paused || p.Processing || p.clock.cycle!=cycles)
                            throw new InvalidOperationException("Paused or mutating during draw comparison");
                        drawCheck.BeforeRender(p,times.Count);
                    }
                    long renderStart=PerfStats.Now();
                    camera.Render();
                    long cameraFrame=PerfStats.Now()-renderStart;
                    cameraTicks+=cameraFrame;
                    if(phase<=30)
                    {
                        if(phase++==30)
                        {
                            if(full)Array.Clear(controller.Grid.plume,1,255);
                            if(houses>0)burned=p.IgniteHouses(houses);
                            if(crowd>0)p.Noise(controller.Player.pos,100);
                            if(walking)p.loadTrace=new System.Text.StringBuilder();
                            Debug.Log($"CULL main={(Camera.main?Camera.main.name:"none")} view={camera.name} "+
                                $"frustum={controller.graphics.frustumCulling} culled={controller.Voxels.HasViewPlanes} firstPerson={controller.FirstPerson}");
                            p.MeasureShell(camera,mode);
                            p.MeasureGrowthStorage();
                            start=controller.Player.pos;
                            shifts=controller.Window?.Shifts??0;
                            cameraTicks=0;
                            if(walking)Walk();
                            PerfStats.Reset();memory=GC.GetTotalMemory(false);collections=GC.CollectionCount(0);
                            Debug.Log($"LOAD start {mode}, actors={placed}, mutated={p.active.Count(c=>c.HasGrowth)}, cycles={p.clock.cycle}, events={p.active.Sum(c=>c.history.Count)}, snapshots={p.active.Sum(c=>(long)(c.checkpoint?.Length??0))}, ignited={burned}, {SystemInfo.graphicsDeviceType}");
                            packed=GrowthSnapshot.packCount;unpacked=GrowthSnapshot.unpackCount;
                            gc=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocated In Frame");
                            batch=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render,"Batches Count");
                            draw=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render,"Draw Calls Count");
                            shadow=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render,"Shadow Casters Count");
                            cpu=FrameProbe.ProcessMs();
                            begin=last=EditorApplication.timeSinceStartup;
                        }
                        return;
                    }
                    double now=EditorApplication.timeSinceStartup;
                    times.Add(1000*(now-last));last=now;
                    steps.Add((PerfStats.lastCrowd,GC.CollectionCount(0)-collections,cameraFrame));
                    if(gc.Valid)allocated+=gc.LastValue;
                    if(batch.Valid)batches+=batch.LastValue;
                    if(draw.Valid)draws+=draw.LastValue;
                    if(shadow.Valid)casters+=shadow.LastValue;
                    if(times[^1]>slow)
                    {
                        slow=times[^1];slowCamera=cameraFrame;
                        slowActors=PerfStats.actorTicks-previousActors;
                        slowRender=PerfStats.renderTicks-previousRender;
                        slowWake=PerfStats.wakeTicks-previousWake;
                    }
                    previousActors=PerfStats.actorTicks;
                    previousRender=PerfStats.renderTicks;
                    previousWake=PerfStats.wakeTicks;
                    if(FrameTimingManager.IsFeatureEnabled())
                    {
                        FrameTimingManager.CaptureFrameTimings();
                        if(FrameTimingManager.GetLatestTimings(1,timing)>0 && timing[0].gpuFrameTime>0)
                        {
                            gpu+=timing[0].gpuFrameTime;samples++;
                        }
                    }
                    foreach(var c in p.active)
                    {
                        if(!c.body.HiddenFromPlayer)visible++;
                        if(c.decisionDue)decisions++;
                    }
                    if(times.Count<frames)
                    {
                        if(walking)Walk();
                        if(falls>0 && times.Count%8==0)
                        {
                            // Drop an intact skeleton without a blast or tissue destruction.
                            var life=p.active.First(c=>c.Alive).life;
                            var grid=life.tissue;
                            life.BindTissue(null);
                            life.SetFraction(0);
                            life.BindTissue(grid);
                            falls--;
                        }
                        return;
                    }
                    double Ms(long ticks)=>PerfStats.ToMs(ticks)/frames;
                    double cpuMs=FrameProbe.ProcessMs()-cpu;
                    string Metric(long value,double unit=1)=>value>0?(value/(unit*frames)).ToString("F1"):"n/a";
                    Debug.Log($"VIEW gcKiB={Metric(allocated,1024)} batches={Metric(batches)} draws={Metric(draws)} casters={Metric(casters)} "+
                        $"setup={Ms(PerfStats.setupTicks):F2} grid={Ms(PerfStats.gridTicks):F2} draw={Ms(PerfStats.gridDrawTicks):F2} "+
                        $"props={Ms(PerfStats.propTicks):F2} bodies={Ms(PerfStats.ragdollTicks):F2} light={Ms(PerfStats.lightTicks):F2} "+
                        $"particles={Ms(PerfStats.particleTicks):F2} cubes={PerfStats.cubes/frames} gpuCubes={PerfStats.gpuInstances/frames}");
                    Debug.Log($"CPU {mode} logical={Environment.ProcessorCount} avgCores={cpuMs/((now-begin)*1000):F2} "+
                        $"processMs={cpuMs/frames:F2} decisions={decisions/(double)frames:F1} "+
                        $"poses={PerfStats.poses/(double)frames:F1} poseMs={Ms(PerfStats.poseTicks+PerfStats.advanceTicks):F2} "+
                        $"pack={GrowthSnapshot.packCount-packed} unpack={GrowthSnapshot.unpackCount-unpacked} "+
                        $"schedule={Ms(PerfStats.phSched):F2} normalize={Ms(PerfStats.phNorm):F2} main={Ms(PerfStats.phMain):F2} "+
                        $"flow={Ms(PerfStats.phFlow):F2} sleep={Ms(PerfStats.phSleep):F2}");
                    float distance=controller.Player.pos.x-start.x;
                    if(p.loadTrace!=null)Debug.Log(p.loadTrace.ToString());
                    Debug.Log($"PLAY {mode} distance={distance:F2} shifts={(controller.Window?.Shifts??0)-shifts} seen={(double)visible/frames:F1} "+
                        $"sim={Ms(PerfStats.simTicks):F2} render={Ms(PerfStats.renderTicks):F2} flush={Ms(PerfStats.flushTicks):F2} "+
                        $"camera={Ms(cameraTicks):F2} gui={Ms(PerfStats.guiTicks):F2} awake={PerfStats.awakened}");
                    if(walking && distance<1)throw new InvalidOperationException("Street route blocked");
                    int slowest=times.IndexOf(times.Max());
                    Debug.Log($"PEAK {mode} #{slowest} {slow:F2}ms camera={PerfStats.ToMs(slowCamera):F2} "+
                        $"render={PerfStats.ToMs(slowRender):F2} actors={PerfStats.ToMs(slowActors):F2} wake={PerfStats.ToMs(slowWake):F2}");
                    double peakFrame=times[slowest];
                    var sorted=times.ToArray();
                    Array.Sort(sorted);
                    double P(double fraction)=>sorted[(int)((frames-1)*fraction)];
                    Debug.Log($"LOAD {mode} full={full} N={frames} peakFrame={slowest} active={placed}/{p.active.Count} ignited={burned} "+
                        $"frame ms median={P(.5):F2} p95={P(.95):F2} p99={P(.99):F2} max={peakFrame:F2} "+
                        $"actor={PerfStats.ToMs(PerfStats.actorTicks)/frames:F2} join={PerfStats.ToMs(PerfStats.joinTicks)/frames:F2} "+
                        $"rebuild={PerfStats.ToMs(PerfStats.rebuildTicks)/frames:F2} light patches/full={PerfStats.lightPatches}/{PerfStats.lightFull} "+
                        (samples>0?$"GPU ms={gpu/samples:F2} ({samples}) ":"GPU ms=n/a ")+
                        $"GPU upload={PerfStats.gpuUploadBytes/1048576d:F2} MiB tick={PerfStats.simSteps} "+
                        $"GC={GC.CollectionCount(0)-collections} heap delta={(GC.GetTotalMemory(false)-memory)/1048576d:F1} MiB "+
                        PerfStats.LoadReport(frames));
                    if(falls>0 || SupportEvents.Dropped>0 || PerfStats.simSteps==0 || controller.Player.life.Dead ||
                        (crowd>0 && PerfStats.activePeak==0))throw new InvalidOperationException("Incomplete load scenario");
                    WriteSteps(mode,cycles,times,steps,drawCheck);
                    drawCheck?.Verify(p,controller.Player);
                    if(Option("-checkEquipment","0")=="1")p.CheckGrownEquipment();
                    if(Option("-checkWounds","0")=="1")p.CheckGrownWounds();
                    if(Option("-measureContacts","0")=="1")VillagePopulation.RunTissueBench();
                    Exit(0);
                }
                catch(Exception e){Debug.LogException(e);Exit(1);}
            }
            EditorApplication.update+=Tick;
        };
    }
}

public partial class WorldController
{
    // Маршрут остаётся на оси улицы. Камера проходит полный оборот за 3 с.
    internal void TestStreetTurn()=>camCtl.Turn(2f,1f);
}

// The test camera can omit characters without changing gameplay visibility,
// animation, damage or mesh preparation. Only used in an opt-in batch run.
internal sealed class CrowdDrawCheck
{
    const int Layer=29;
    const int Bit=1<<Layer;
    readonly string mode;
    readonly int block;
    readonly Camera camera;
    readonly int mask;
    readonly bool[] shown;

    internal CrowdDrawCheck(string mode,int block,int frames,Camera camera,VillagePopulation p,PlayerController player)
    {
        if(mode is not ("on" or "off" or "abba" or "baab") || block<1)throw new ArgumentException("Invalid actor draw test");
        this.mode=mode;this.block=block;this.camera=camera;
        mask=camera.cullingMask;
        shown=new bool[frames];
        if((mask&Bit)==0 || LayerMask.LayerToName(Layer)!="")throw new InvalidOperationException("Need an unused visible test layer");
        Mark(player.Visual);
        foreach(var c in p.active)Mark(c.body.Visual);
        Debug.Log($"DRAW mode={mode} block={block} roots={p.active.Count+1} mask={mask:X8}");
    }

    static void Mark(Transform node)
    {
        node.gameObject.layer=Layer;
        for(int i=0;i<node.childCount;i++)Mark(node.GetChild(i));
    }

    internal void BeforeRender(VillagePopulation p,int frame)
    {
        // New meshes inherit the layer of the actor. Detached living branches
        // get their own root when spawned during a fight.
        foreach(var f in p.fragments)
            if(f.body!=null && f.body.Visual.gameObject.layer!=Layer)Mark(f.body.Visual);
        bool draw=mode=="on" || (mode=="abba" ? frame/block%4 is 0 or 3 : mode=="baab" && frame/block%4 is 1 or 2);
        camera.cullingMask=draw?mask:mask&~Bit;
        shown[frame]=draw;
    }

    internal int Drawn(int frame)=>shown[frame]?1:0;

    internal void Verify(VillagePopulation p,PlayerController player)
    {
        int renderers=0;
        void Inspect(Transform root)
        {
            foreach(var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if(r.gameObject.layer!=Layer)throw new InvalidOperationException("Character renderer outside test layer: "+r.name);
                renderers++;
            }
        }
        Inspect(player.Visual);
        foreach(var c in p.active)Inspect(c.body.Visual);
        foreach(var f in p.fragments)if(f.body!=null)Inspect(f.body.Visual);
        Debug.Log($"DRAW checked={renderers} on={shown.Count(b=>b)} off={shown.Count(b=>!b)}");
        camera.cullingMask=mask;
    }
}

internal sealed partial class VillagePopulation
{
    internal readonly bool disableIncoming=Array.IndexOf(Environment.GetCommandLineArgs(),"-noPreload")>=0;
    internal System.Text.StringBuilder loadTrace;
    internal void CheckGrownEquipment()
    {
        int tested=0;
        foreach(var c in active)
        {
            if(!c.Person || !c.HasGrowth || !c.Alive || !c.CanGrip || c.rifle!=null || c.tool!=null ||
                c.growing>0 || c.life.tissue==null || !c.body.Actor)continue;
            var actor=c.body.Actor;
            var model=actor.model;
            var torso=actor.Joint(14);
            var grid=c.life.tissue;
            var hidden=actor.GeometryHidden;
            foreach(var kind in new[]{ToolKind.Axe,ToolKind.Knife})
            {
                var item=new Implement(c.lot,kind,c.position);
                if(!TakeTool(c,item))break;
                var point=model.rig.MainPoint(model);
                var edge=ToolModel(kind).attachments.Find(a=>a.key=="edge");
                if(model!=actor.model || !actor.Frame(edge) || actor.WeaponHidden || !actor.Frame(point) ||
                    actor.Frame(point).parent!=actor.Joint(point.partId))throw new InvalidOperationException("Grown weapon grip "+c.id);
                DropTool(c);
                actor.HideGeometry(!hidden);actor.HideGeometry(hidden);
                if(actor.Frame(edge) || !actor.WeaponHidden || grid!=c.life.tissue || grid!=actor.tissue ||
                    actor.Joint(14)!=torso || actor.model!=model)throw new InvalidOperationException("Grown weapon swap "+c.id);
                tested++;
            }
        }
        if(tested==0)throw new InvalidOperationException("No eligible grown actor");
        Debug.Log($"GRIP PASS {tested} swaps");
    }

    internal void CheckGrownWounds()
    {
        int tested=0;
        double worst=0;
        foreach(var c in active)
        {
            var grid=c.life.tissue;
            if(!c.Person || !c.HasGrowth || !c.Alive || grid==null || !grid.Alive ||
                !grid.parts.TryGetValue(8,out var foot) || !foot.Available ||
                !grid.parts.TryGetValue(foot.parent,out var shin) || !shin.Available)continue;
            // Cut the supporting segment after the timed run. This exercises
            // the uploaded (CPU-unreadable) in-game skin and the damage callback.
            long before=PerfStats.crowd.wound;
            TissueTests.Erase(grid,shin.id);
            worst=Math.Max(worst,PerfStats.ToMs(PerfStats.crowd.wound-before));
            if(foot.attached || !c.body.Actor.Surfaces.TryGetValue(8,out var mesh) || mesh.gameObject.activeSelf)
                throw new InvalidOperationException("Grown wound "+c.id);
            if(++tested==8)break;
        }
        if(tested==0)throw new InvalidOperationException("No eligible grown limb");
        Debug.Log($"WOUND PASS {tested} cuts, slowest callback {worst:F2} ms");
    }

    internal void MeasureGrowthStorage()
    {
        var s=GrowthStorage();
        Debug.Log($"STORAGE cycles={clock.cycle} population={s.total} sleepingMutants={s.unloaded} "+
            $"events={s.count} eventKiB={s.history/1024d:F1} snapshots={s.snapshots} snapshotKiB={s.saved/1024d:F1} "+
            $"heapMiB={GC.GetTotalMemory(false)/1048576d:F1} unityMiB={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576d:F1}");
    }

    internal void MeasureShell(Camera camera,string mode)
    {
        long vertices=0,triangles=0,blocks=0,bytes=0,seen=0,seenTris=0,skin=0,patches=0,shared=0;
        int surfaces=0;
        var unique=new HashSet<Mesh>();
        foreach(var c in active)
        {
            var actor=c.body.Actor;
            if(!actor || !actor.model)continue;
            blocks+=actor.model.blocks.Count;
            if(ReferenceEquals(c.anatomy?.blocks,actor.model.blocks))shared+=actor.model.blocks.Count;
            foreach(var surface in actor.Surfaces.Values)
            {
                if(!surface || !surface.sharedMesh || !surface.gameObject.activeSelf)continue;
                var mesh=surface.sharedMesh;
                long tris=mesh.GetIndexCount(0)/3;
                surfaces++;vertices+=mesh.vertexCount;triangles+=tris;
                if(mesh.bindposeCount>0)skin+=mesh.vertexCount;
                if(!c.body.HiddenFromPlayer){seen+=mesh.vertexCount;seenTris+=tris;}
                if(!unique.Add(mesh))continue;
                patches+=ResidentSurface.SourceBytes(mesh);
                for(int s=0;s<mesh.vertexBufferCount;s++)bytes+=(long)mesh.vertexCount*mesh.GetVertexBufferStride(s);
                bytes+=mesh.GetIndexCount(0)*(mesh.indexFormat==UnityEngine.Rendering.IndexFormat.UInt32?4L:2L);
            }
        }
        int stride=Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<BlockModel.Block>();
        Debug.Log($"SHARED {mode} blocks={shared} blockBytes={stride} payloadMiB={shared*stride/1048576d:F1}");
        Debug.Log($"SHELL {mode} blocks={blocks} parts={surfaces} unique={unique.Count} verts={vertices} tris={triangles} "+
            $"skin={skin} shownVerts={seen} shownTris={seenTris} buffers={bytes/1048576d:F1} MiB patchData={patches/1048576d:F1} MiB "+
            $"cameraDist={(camera.transform.position-hero.pos).magnitude:F1} ortho={camera.orthographic} fov={camera.fieldOfView:F1}");
    }

    internal void PrepareWalk(bool mutated)
    {
        hero.scriptedWalk=true;hero.life.settings.maxHP=100000;hero.life.Reset();
        var street=village.StreetPoint(village.home);
        street.y=village.WalkHeight(street.x,street.z)+1;
        hero.houseSpawn=street;
        hero.Respawn(vs);
        if(mutated)
        {
            for(int i=1;i<=6;i++)CheckPulse(i);
            clock.cycle=6;
        }
        clock.next=clock.elapsed+600;
    }

    internal void WalkStreet()
    {
        int x=Mathf.FloorToInt(hero.pos.x/vs);
        var dir=new Vector2(4,village.RouteZ(x+4)+.5f-hero.pos.z/vs).normalized;
        hero.Step(1f/60,0,vs,dir.x,dir.y,false);
    }

    internal void PrepareLoad(int count,bool mutated,bool mixed=false,int cycles=6)
    {
        while(active.Count>0)Sleep(active.Count-1);
        pendingWake.Clear();
        // Keep the sample size independent of normal window population refreshes.
        refresh=float.PositiveInfinity;
        hero.scriptedWalk=true;hero.life.settings.maxHP=100000;hero.life.Reset();
        var home=village.home;
        hero.houseSpawn=home.entry;
        hero.Respawn(vs);
        if(mutated || mixed)
        {
            for(int i=1;i<=cycles;i++)CheckPulse(i);
            clock.cycle=cycles;
        }
        refresh=float.PositiveInfinity;
        clock.next=clock.elapsed+600;
        if(count==0)return;
        var subjects=all.FindAll(c=>c.Alive && (!mutated || c.history.Count==cycles));
        var origin=Vector3Int.FloorToInt(hero.pos/vs);
        // Concentric rings, so the closest fighters start within striking distance.
        for(int ring=1;ring<=16 && active.Count<count;ring++)
        for(int z=-ring;z<=ring && active.Count<count;z++)
        for(int x=-ring;x<=ring && active.Count<count;x++)
        {
            if(Math.Max(Math.Abs(x),Math.Abs(z))!=ring)continue;
            int px=origin.x+x*8,pz=origin.z+z*8;
            if(!world.ContainsXZ(px,pz))continue;
            var at=new Vector3(px+.5f,village.WalkHeight(px,pz)+1,pz+.5f)*vs;
            if(!Loaded(at) || !hero.Fits(at,vs) || hero.Fits(at-Vector3.up*vs,vs))continue;
            var c=subjects[active.Count];
            c.position=c.spawn=at;Wake(c);
        }
        if(active.Count!=count)throw new InvalidOperationException($"Only {active.Count}/{count} actors");
    }

    internal int IgniteHouses(int requested)
    {
        int lit=0,buildings=0;
        byte wood=(byte)library.materials.FindIndex(d=>d.name=="Wood");
        byte burning=(byte)library.materials.FindIndex(d=>d.name=="BurningWood");
        if(wood>=registry.n || burning>=registry.n)throw new InvalidOperationException("Missing fire material");
        foreach(var h in village.houses.OrderBy(h=>(h.center-hero.pos/vs).sqrMagnitude))
        {
            if(!world.ContainsXZ(h.center.x-h.halfX,h.center.z-h.halfZ) ||
                !world.ContainsXZ(h.center.x+h.halfX,h.center.z+h.halfZ))continue;
            int before=lit;
            for(int y=1;y<h.Layers;y++)
            for(int z=-h.Z;z<=h.Z;z++)
            for(int x=-h.X;x<=h.X;x++)
            {
                var point=h.World(x,y,z);
                if(!world.In(point.x,point.y,point.z))continue;
                int i=world.Idx(point.x,point.y,point.z);
                if(world.g[i]!=wood || !world.chunkLoaded[world.ChunkOf(i)])continue;
                ops.Transform(i,burning);world.state[i]=(byte)(60+(i*37u)%91);
                lit++;
            }
            if(lit>before && ++buildings==requested)return lit;
        }
        throw new InvalidOperationException($"Only {buildings}/{requested} houses");
    }
}
#endif
