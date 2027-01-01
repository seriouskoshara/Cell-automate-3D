#if UNITY_EDITOR || WINDOW_BENCHMARK
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;

// Вызывается из пакетной проверки на загруженной SampleScene в режиме Play.
public sealed class WindowRoute
{
    public static void Traverse(MaterialLibrary library)
    {
        const int seed=777;
        string folder=System.IO.Path.Combine(Application.temporaryCachePath,"VoxelTraverse-"+Guid.NewGuid().ToString("N"));
        var w=new VoxelWorld(256,256,256);
        var ops=new CellOperations(w);
        var reg=new MaterialRegistry();
        reg.Build(library,60);
        ops.SetKinds(reg.kind);
        var generator=new ColumnGenerator(seed,w.sy,new GenSettings { genHeight=128, baseHeight=30, amplitude=20, waterLevel=2, scale=.001f },library);
        var archive=new ColumnArchive(folder,generator,seed,w.ncy);
        try
        {
            using var window=new WorldWindow(w,ops,null,archive);
            window.Start(0,248);
            ops.Clear(w.Idx(1,1,4096));
            var times=new List<double>();
            long peak=0;
            var watch=System.Diagnostics.Stopwatch.StartNew();
            for (int pass=0; pass<2; pass++)
            {
                int target=pass==0 ? 496 : 0;
                while (window.X!=target || window.Busy)
                {
                    long start=PerfStats.Now();
                    if (window.Follow((target+8)*16,4096,1))
                    {
                        times.Add(PerfStats.ToMs(PerfStats.Now()-start));
                        peak=Math.Max(peak,GC.GetTotalMemory(false));
                    }
                    if (window.Error!=null) throw window.Error;
                    if (watch.Elapsed.TotalSeconds>240) throw new TimeoutException();
                    if (window.Busy) System.Threading.Thread.Sleep(1);
                }
            }
            if (window.Shifts!=992 || window.Allocated!=32 || w.g[w.Idx(1,1,4096)]!=0)
                throw new Exception("Ошибка пути через всю карту");
            times.Sort();
            Debug.Log($"TRAVERSE PASS shifts={window.Shifts}, snapshots={window.Allocated}, elapsed={watch.Elapsed.TotalSeconds:F2}s, "+
                $"commit ms p50={times[times.Count/2]:F2}, p95={times[(int)(times.Count*.95)]:F2}, max={times[times.Count-1]:F2}, managed peak={peak>>20} MiB");
        }
        finally { if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder,true); }
    }

    readonly List<float> frames = new();
    readonly List<float> shiftFrames = new();
    readonly FrameTiming[] timing = new FrameTiming[1];
    readonly List<float> gpu = new();
    int step, previousShifts;
    long startMemory, peak;
    readonly bool fullMap;
    int x0, z0;

    public WindowRoute(bool fullMap = false) => this.fullMap = fullMap;

    public bool Tick(WorldController controller)
    {
        var window = controller.Window;
        if (window==null) return false;
        controller.JoinSimulation();
        if (window.Error!=null) throw window.Error;
        var grid=controller.Grid;
        var player=controller.Player;
        var camera=Camera.main;
        for (int i=0;i<4;i++)
        {
            var ray=camera.ViewportPointToRay(new Vector3(i&1,i>>1,0));
            if (ray.direction.y>=0) throw new Exception("Камера видит горизонт");
            Vector3 p=ray.GetPoint((player.pos.y-ray.origin.y)/ray.direction.y)/controller.voxelSize;
            if ((p.x<grid.MinX && grid.MinX>0) || (p.x>=grid.MaxX && grid.MaxX<VoxelWorld.MapSide) ||
                (p.z<grid.MinZ && grid.MinZ>0) || (p.z>=grid.MaxZ && grid.MaxZ<VoxelWorld.MapSide))
                throw new Exception($"Угол {i} вне окна на шаге {step}, точка {p}, начало {grid.MinX},{grid.MinZ}");
        }
        if (step==0)
        {
            x0=grid.MinX + grid.sx/2;
            z0=grid.MinZ + grid.sz/2;
            int hole=grid.Idx(x0,1,z0);
            if (grid.g[hole]==0) throw new Exception("Нет грунта");
            controller.TestOperations.Clear(hole);
            PerfStats.Reset();
            startMemory=Profiler.GetTotalAllocatedMemoryLong();
        }
        else
        {
            float ms=Time.unscaledDeltaTime*1000;
            frames.Add(ms);
            if (window.Shifts!=previousShifts) shiftFrames.Add(ms);
            if (FrameTimingManager.GetLatestTimings(1,timing)>0 && timing[0].gpuFrameTime>0)
                gpu.Add((float)timing[0].gpuFrameTime);
        }
        FrameTimingManager.CaptureFrameTimings();
        previousShifts=window.Shifts;
        peak=Math.Max(peak,Profiler.GetTotalAllocatedMemoryLong());
        // Длинный путь идёт из центра к правому краю, к левому и обратно в центр.
        int span = fullMap ? (VoxelWorld.MapColumns-grid.ncx)/2 : 32;
        int shifts = fullMap ? span*4 : span*2;
        int progress = Math.Min(step/6,shifts);
        int distance = progress<=span ? progress : progress<=3*span ? 2*span-progress : progress-shifts;
        int target=x0+distance*16;
        int expected=(target-grid.sx/2)>>4;
        if (Math.Abs(expected-window.X)<=2)
        {
            var p=player.pos;
            p.x=(target+.5f)*controller.voxelSize;
            p.z=(z0+.5f)*controller.voxelSize;
            player.pos=p;
            bool turn = progress==span || progress==3*span;
            if (!turn || window.X==expected || step%6!=5) step++;
        }
        if (step<shifts*6+12 || window.Busy || window.X!=expected) return false;
        int pad=window.Prefetch==0 ? 1 : window.Prefetch+window.TileSide-1;
        int limit=(grid.ncx+2*pad)*(grid.ncz+2*pad)-grid.ncx*grid.ncz+grid.ncz;
        if (grid.g[grid.Idx(x0,1,z0)]!=0 || window.Shifts!=shifts || window.Allocated>limit)
            throw new Exception($"Маршрут: сдвигов {window.Shifts}/{shifts}, снимков {window.Allocated}/{limit}, проверка пробоины");
        string Stats(List<float> values)
        {
            if (values.Count==0) return "n/a";
            values.Sort();
            return $"n={values.Count}, p50={values[values.Count/2]:F2}, p95={values[(int)(values.Count*.95)]:F2}, max={values[values.Count-1]:F2}";
        }
        double Ms(long t) => PerfStats.ToMs(t)/frames.Count;
        Debug.Log($"WINDOW PHYSICS fixed={PerfStats.physicsSteps} curtains={PerfStats.curtainSteps} wakes={PerfStats.curtainWakes} ticks={PerfStats.simSteps} dropped={PerfStats.droppedSeconds:F2}s wait={Ms(PerfStats.joinTicks):F3}ms");
        Debug.Log($"WINDOW GRAPHICS light={PerfStats.lightBytes/1048576d:F2}MiB regions={PerfStats.lightPatches} full={PerfStats.lightFull} gpuCandidates={PerfStats.gpuInstances/frames.Count} geometry={PerfStats.gpuUploadBytes/1048576d:F2}MiB");
        Debug.Log($"WINDOW CPU sim={Ms(PerfStats.simTicks):F2}, render={Ms(PerfStats.renderTicks):F2}, rebuild={Ms(PerfStats.rebuildTicks):F2}, "+
            $"flush={Ms(PerfStats.flushTicks):F2}, cubes={PerfStats.cubes/frames.Count}, rebuilt={PerfStats.chunksRebuilt/frames.Count}");
        Debug.Log($"WINDOW PASS {SystemInfo.graphicsDeviceName} {grid.sx}x{grid.sy}x{grid.sz}, shifts={window.Shifts}, snapshots={window.Allocated}, "+
            $"frame ms [{Stats(frames)}], shift frames [{Stats(shiftFrames)}], GPU [{Stats(gpu)}], "+
            $"Unity allocated MiB start={startMemory>>20}, peak={peak>>20}, end={Profiler.GetTotalAllocatedMemoryLong()>>20}");
        return true;
    }
}
#endif
