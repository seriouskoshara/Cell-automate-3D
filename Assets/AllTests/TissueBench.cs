using System;
using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;

// Optional CPU probe, never called from a game tick. Run on a fresh population
// in Play Mode. Actors share one unmodified model, poses and damage are local.
internal sealed partial class VillagePopulation
{
#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Тесты/Воксельный урон (Play Mode)")]
    internal static void RunTissueBench()
    {
        if(!Application.isPlaying){Debug.LogWarning("Сначала запустите Play Mode.");return;}
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var plan=new VillagePlan(catalog,lib,777,true,55);
        var reg=new MaterialRegistry();reg.Build(lib,30);
        var env=new TestFixture(reg,777,1,3,6,30).Make(48,32,48);
        using var population=new VillagePopulation(plan,.25f);
        var hero=new PlayerController(env.w,reg);
        try{population.MeasureTissue(env.w,reg,env.ops,hero);}
        finally{hero.Dispose();}
    }
#endif

    internal void MeasureTissue(VoxelWorld w,MaterialRegistry reg,CellOperations operations,PlayerController player)
    {
        if(active.Count!=0)throw new InvalidOperationException("Стенд требует пустой активный список");
        var model=ResidentModel.Create(new ResidentLook{build=ResidentLook.Build.М2});
        var combat=new ActorCombat(w,operations,reg,vs,player,model,new VitalSettings()){population=this};
        var times=new double[31];
        void Measure(string name,Action action)
        {
            for(int i=0;i<4;i++)action();
            for(int i=0;i<times.Length;i++)
            {
                var begin=Stopwatch.GetTimestamp();
                action();
                times[i]=(Stopwatch.GetTimestamp()-begin)*1000d/Stopwatch.Frequency;
            }
            Array.Sort(times);
            Debug.Log(FormattableString.Invariant($"TISSUE {name} median {times[15]:F3} p95 {times[29]:F3} ms"));
        }
        try
        {
            foreach(int n in new[]{1,10,100})
            {
                while(active.Count<n)
                {
                    int i=active.Count;
                    var c=new Creature{id=i+1,kind=Species.Human,life=new ActorLife()};
                    c.body=new PlayerController(w,reg,model,vs*ResidentLook.WorldScale,5,c.life,false,null,sharedSurfaces,true);
                    c.body.Visual.position=c.body.pos=new Vector3(i%10*12+6,3,i/10*12+6)*vs;
                    c.body.Actor.tissue=TissueBody.Create(model,true,new BodyScars(),c.body.Actor);
                    c.life.BindTissue(c.body.Actor.tissue);
                    active.Add(c);
                }
                var centre=active[0].body.Actor.Surfaces[14].transform.TransformPoint(new Vector3(0,8.25f,0))/vs;
                // Нейтральный материал и нулевая скорость оставляют цели нетронутыми.
                // Сравниваем с полным перебором вне залпа, в том числе на пустых клетках.
                var buckets=new TissueBuckets();
                int hits=0,misses=0;
                foreach(var c in active)
                {
                    var p=c.body.Actor.Surfaces[14].transform.TransformPoint(new Vector3(0,8.25f,0))/vs;
                    for(int offset=-6;offset<=6;offset++)
                    {
                        var point=p+Vector3.right*offset;
                        bool expected=combat.HasTarget(point,-1);
                        if(combat.Fragment(point,Vector3.zero,0,nearby:buckets)!=expected)
                            throw new InvalidOperationException("Расхождение при поиске цели осколка");
                        if(expected)hits++; else misses++;
                    }
                }
                if(hits==0 || misses==0)throw new InvalidOperationException("Недостаточно проб осколков");
                Debug.Log($"FRAGMENTS PASS {n} actors, {hits} hits, {misses} misses");
                void Volley()
                {
                    combat.BeginShots();
                    for(int i=0;i<9;i++)
                    {
                        var point=centre+Vector3.right*((i%3-1)*.48f)+Vector3.up*((i/3-1)*.48f);
                        combat.FirstTissue(point+Vector3.forward*3,point-Vector3.forward*3,0,out var contact);
                        if(contact.body!=active[0].body)throw new InvalidOperationException("Потеря контакта в толпе");
                    }
                    combat.FinishShots();
                }
                Measure(n+" actors 9 contacts",()=>
                {
                    foreach(var c in active)c.life.tissue.PoseChanged();
                    Volley();
                });
#if UNITY_EDITOR
                int step=0;
                Measure(n+" actors 9 contacts 20% poses",()=>
                {
                    foreach(var c in active)
                        c.life.tissue.BenchFrame((step+c.id)%5==0);
                    step++;
                    Volley();
                });
#endif
            }
            var actor=active[0].body.Actor;
            var filter=actor.Surfaces[14];
            var surface=filter.sharedMesh;
            var bodies=new TissueBody[35];
            for(int i=0;i<bodies.Length;i++)bodies[i]=TissueBody.Create(model,true,new BodyScars(),actor);
            var pellet=new[]{new BarrelProgram.Lane(0,0,1,1)};
            var energy=new float[1];
            int next=0;
            Measure("M2 nine channels + connectivity",()=>
            {
                var body=bodies[next++];
                for(int i=0;i<9;i++)
                {
                    var p=new Vector3((i%3-1)*.52f+.027f,(i/3-1)*.52f+8.29f,5);
                    var point=filter.transform.TransformPoint(p);
                    var axis=-filter.transform.forward;
                    energy[0]=32f/Shotgun.Pellets;
                    var shot=new TissueShot(point/vs,Quaternion.LookRotation(axis),axis,vs,pellet,true,energy);
                    body.Damage(new ActorHit(1,DamageType.Physical,"Стенд",point,shotDirection:axis),1,shot);
                }
                body.Finish(default);
            });
            var dirty=new System.Collections.Generic.List<int>(bodies[0].parts[14].dirty);
            next=0;
            Measure("M2 visual update",()=>
            {
                var body=bodies[next++];
                var mesh=ResidentSurface.Patch(model,body.parts[14],surface,null);
                ResidentModel.Free(mesh);
            });
            var sample=bodies[0];
            var g=sample.parts[14];
            g.dirty.UnionWith(dirty);
            actor.tissue=sample;
            var queue=new TissueBody.Visuals();
            queue.Schedule(sample);
            int steps=0;double worst=0;
            while(queue.Count>0 && steps++<100)
            {
                long start=Stopwatch.GetTimestamp();
                queue.Draw(2);
                worst=Math.Max(worst,(Stopwatch.GetTimestamp()-start)*1000d/Stopwatch.Frequency);
            }
            Debug.Log(FormattableString.Invariant($"TISSUE M2 actual removed {sample.Removed} full searches {sample.FullSearches} visual slices {steps} worst {worst:F3} ms"));
        }
        finally
        {
            foreach(var c in active)c.body.Dispose();
            active.Clear();
            ReleaseLooks();
            ResidentModel.Release(model);
        }
    }
}

#if UNITY_EDITOR
internal sealed partial class TissueBody
{
    // One timing sample emulates a new frame without advancing play mode.
    internal void BenchFrame(bool changed)
    {
        if(changed)PoseChanged();
        else frame=-1;
    }
}
#endif
