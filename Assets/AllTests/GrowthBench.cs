#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Debug=UnityEngine.Debug;

// Synthetic load only. This measures rebuilding and querying real rigged surfaces
// in the Editor, separately from camera rendering and the cost of a village tick.
internal static class GrowthBench
{
    internal static void Run(GrowthBody basis,BlockModel template)
    {
        Directory.CreateDirectory("Logs");
        using var csv=new StreamWriter("Logs/GrowthBench.csv");
        csv.WriteLine("actors;variant;growth_ms;rebuild_ms;pose_p50_ms;pose_p95_ms;rays_ms;managed_bytes;peak_working_set");
        foreach(int count in new[]{1,10,100})
        {
            Measure(count,false,basis,template,csv);
            Measure(count,true,basis,template,csv);
        }
        Debug.Log("Growth bench PASS");
    }
    static void Measure(int count,bool mutate,GrowthBody basis,BlockModel template,StreamWriter csv)
    {
        var clock=Stopwatch.StartNew();
        var snapshots=new GrowthBody[count];
        var actors=new BlockModelActor[count];
        var models=new BlockModel[count];
        try
        {
            if(mutate)Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=4},i=>
            {
                string program=i%3==0?"Spike":i%3==1?"Length":"Hand";
                snapshots[i]=GrowthRun.Apply(basis,GrowthEvent.Signal(program,777,i,1,100,11,GrowthError.None));
            });
            double growth=clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            for(int i=0;i<count;i++)
            {
                var game=new GameObject("Проверка "+i);
                game.transform.position=Vector3.right*i*5;
                var actor=actors[i]=game.AddComponent<BlockModelActor>();
                if(mutate)
                {
                    actor.model=models[i]=snapshots[i].Materialize(template);
                    actor.growthBody=snapshots[i];actor.growthMotor=GrowthMotor.Assess(snapshots[i]);
                    actor.grown=new GrowthContact(actor,snapshots[i]);
                }
                else actor.model=template;
                actor.Rebuild();
                actor.Apply();
            }
            double build=clock.Elapsed.TotalMilliseconds;
            var samples=new List<double>();
            for(int f=0;f<60;f++)
            {
                clock.Restart();
                foreach(var actor in actors)actor.Apply();
                samples.Add(clock.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            clock.Restart();
            foreach(var actor in actors)
            {
                var ray=new Ray(actor.transform.position+new Vector3(0,1.5f,-5),Vector3.forward);
                float best=float.MaxValue;
                if(actor.grown!=null)actor.grown.Raycast(ray,ref best,out _);
                else foreach(var s in actor.Surfaces.Values)
                {
                    if(!s || !s.sharedMesh)continue;
                    var m=s.transform.worldToLocalMatrix;
                    var local=new Ray(m.MultiplyPoint3x4(ray.origin),m.MultiplyVector(ray.direction));
                    if(s.sharedMesh.bounds.IntersectRay(local,out float d))best=Math.Min(best,d);
                }
            }
            double rays=clock.Elapsed.TotalMilliseconds;
            using var self=Process.GetCurrentProcess();
            csv.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "{0};{1};{2:F3};{3:F3};{4:F3};{5:F3};{6:F3};{7};{8}",
                count,mutate?"growth":"base",growth,build,samples[29],samples[56],rays,GC.GetTotalMemory(false),self.PeakWorkingSet64));
            csv.Flush();
        }
        finally
        {
            foreach(var actor in actors)if(actor)ResidentModel.Free(actor.gameObject);
            foreach(var model in models)ResidentModel.Release(model);
        }
    }
}
#endif
