using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using UnityEngine;
using Debug=UnityEngine.Debug;

// Workers see only detached arrays and per-run dictionaries. No UnityEngine.Object on this path.
internal sealed class GrowthSeries
{
    internal volatile int completed,failed,denied;
    internal int total;
    internal GrowthEvent failure;
    internal int failedBuild;
    internal static GrowthBody[] Actors(int seed,BodyMaterials materials=null)
    {
        var result=new GrowthBody[6];
        for(int i=0;i<6;i++)
        {
            var source=ResidentModel.Create(ResidentLook.Generate(seed,1,(ResidentLook.Build)i,55));
            materials?.Apply(source.library,true);
            result[i]=new GrowthBody(source);
            ResidentModel.Release(source);
        }
        return result;
    }
    internal volatile bool cancel;
    internal string folder;
    internal Task task;
    internal static ulong Digest(GrowthBody body)
    {
        ulong h=14695981039346656037;
        void Add(int x){unchecked{h=(h^(uint)x)*1099511628211;}}
        foreach(var b in body.blocks)
        {
            Add(b.partId);Add(b.materialId);Add(b.divisions);
            Add((int)(b.min.x*16));Add((int)(b.min.y*16));Add((int)(b.min.z*16));
        }
        foreach(var n in body.nodes.Values)
        {
            Add(n.id);Add(n.parent);Add(n.present?1:0);Add(n.pivot.GetHashCode());Add(n.control.GetHashCode());
            Add(n.mature?1:0);Add(n.borrowed?1:0);Add(n.hand?1:0);Add(n.foot?1:0);
            Add(n.low.GetHashCode());Add(n.high.GetHashCode());Add(n.axis.GetHashCode());
            Add(n.injury.GetHashCode());Add(n.fill.GetHashCode());Add(n.capacity.GetHashCode());
            Add(n.force.GetHashCode());Add(n.armor.GetHashCode());Add((int)n.kind);Add(n.coating);
            Add(n.eye?1:0);Add(n.mouth?1:0);
            if(n.program!=null)foreach(char c in n.program)Add(c);
        }
        Add(body.grip.GetHashCode());Add(body.tissueScale.GetHashCode());Add(body.scale.GetHashCode());
        Add(body.next);Add(body.fingers);
        if(body.detached!=null){ulong other=Digest(body.detached);Add((int)other);Add((int)(other>>32));}
        return h;
    }

    internal static GrowthMotor Validate(GrowthBody b,GrowthMotor unchanged=null,bool tool=false,bool rifle=false,int graftHand=0)
    {
        if(b.tick>TissueField.MaxTicks || b.nodes.Count>512)throw new Exception("Превышен бюджет");
        foreach(var n in b.nodes.Values)
        {
            var p=n;int count=0;
            while(p.parent>0)
                if(++count>b.nodes.Count || !b.nodes.TryGetValue(p.parent,out p))throw new Exception("Разрыв скелета");
        }
        foreach(var block in b.blocks)if(!b.nodes.TryGetValue(block.partId,out var n) || !n.present)
            throw new Exception("Потерян владелец "+block.partId);
        var motor=unchanged??GrowthMotor.Assess(b,tool:tool,rifle:rifle,graftHand:graftHand);
        if(motor.hand>0 && !b.Usable(motor.hand))throw new Exception("Хват утраченной кистью");
        return motor;
    }

    internal void Start(GrowthBody basis,GrowthBody dog,int seed,int count,GrowthBody[] builds=null,GrowthRecipe only=null,int threads=4,bool reverse=false)
    {
        folder=Path.GetFullPath("Logs/Growth-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        var human=basis.Copy();var animal=dog.Copy();
        int[] levels={100,75,50,1,0};
        bool matrix=builds!=null;
        total=count;
        task=Task.Run(()=>
        {
            using var csv=new StreamWriter(Path.Combine(folder,"series.csv"));
            csv.AutoFlush=true;
            csv.WriteLine("program;seed;actor;H;part;error;tick;parts;blocks;added;milliseconds;memory;digest;result;build;version;details");
            var gate=new object();
            Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(threads,Math.Max(1,Environment.ProcessorCount-1))},(index,state)=>
            {
                if(cancel){state.Stop();return;}
                int i=reverse?count-1-index:index;
                int build=matrix?i/50%6:1;
                var r=only??GrowthCatalog.all[(matrix?i/300:i)%GrowthCatalog.all.Length];
                var initial=r.id is "CrossHand" or "CrossHead"?animal:matrix?builds[build]:human;
                int h=matrix?levels[i/10%5]:r.foreign?0:i%3*50;
                int eventSeed=matrix?seed+i%10:seed;
                var e=GrowthEvent.Signal(r.id,eventSeed,matrix?1:i,1,h,r.kind==GrowthKind.Regrow?13:0,
                    !matrix && i<GrowthCatalog.all.Length?GrowthError.None:null);
                string key=$"{r.id};{eventSeed};{e.actor};{h}";
                if(!r.Allowed(initial.human,h))
                {
                    Interlocked.Increment(ref denied);
                    lock(gate)csv.WriteLine($"{key};;;;;;;;;;DENIED;{build};{e.revision};");
                    Interlocked.Increment(ref completed);return;
                }
                var sw=Stopwatch.StartNew();
                try
                {
                    if(r.kind==GrowthKind.Regrow){initial=initial.Copy();initial.Sever(13);}
                    if(r.id is "Graft" or "Merge")GrowthRun.Offer(e,human,-1,r.id=="Merge"?0:13);
                    var result=GrowthRun.Apply(initial,e);
                    if(ReferenceEquals(result.blocks,initial.blocks))throw new Exception("Список блоков остался общим с исходной моделью");
                    if(r.id is "Graft" or "Merge" && result.tick==0)throw new Exception(result.status);
                    var motor=Validate(result);
                    var fx=GrowthEffects.Read(result,motor,.25f,false);
                    if(!float.IsFinite(fx.power+fx.Speed+fx.mass+fx.air+fx.period+fx.senses+fx.reach+fx.jump) ||
                        fx.mass<=0 || fx.Speed<=0 || fx.period<=0 || fx.glands.Exists(p=>!result.Usable(p)))
                        throw new Exception("Недопустимый расчёт функций");
                    if(!matrix && i<GrowthCatalog.all.Length && r.id==GrowthCatalog.all[i].id && result.tick==0)
                        throw new Exception(result.status);
                    ulong digest=Digest(result);
                    var replay=GrowthRun.Apply(initial,e.Copy());
                    if(Digest(replay)!=digest || replay.tick!=result.tick)throw new Exception("Расхождение повтора");
                    lock(gate)csv.WriteLine($"{key};{e.part};{e.error};{result.tick};{result.nodes.Count};{result.blocks.Count};{result.added};{sw.ElapsedMilliseconds};{GC.GetTotalMemory(false)};{digest:X};{result.status};{build};{e.revision};{string.Join(" ",result.log)}");
                }
                catch(Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    lock(gate){
                        if(failure==null){failure=e.Copy();failedBuild=build;}
                        csv.WriteLine($"{key};{e.part};{e.error};;;;;;;;FAIL;{build};{e.revision};");
                        File.WriteAllText(Path.Combine(folder,i+"-"+r.id+".txt"),$"v{e.revision} {r.id} {eventSeed} {e.actor} {h} {e.part} {e.error} build {build} basis {seed}\n"+ex);
                    }
                }
                Interlocked.Increment(ref completed);
            });
        });
    }
}

#if UNITY_EDITOR
public static partial class GrowthChecks
{
    static void Check(bool success,string reason){if(!success)throw new Exception(reason);}
    public static void FullMatrix()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Только пакетный запуск");
        var dog=AnimalModel.Create(Species.Dog);
        try
        {
            var all=GrowthSeries.Actors(777);
            var series=new GrowthSeries();
            series.Start(all[1],new GrowthBody(dog,false),777,300*GrowthCatalog.all.Length,all,threads:10);
            series.task.GetAwaiter().GetResult();
            Debug.Log($"Growth matrix {series.completed}, denied {series.denied}, failed {series.failed} · {series.folder}");
            UnityEditor.EditorApplication.Exit(series.failed==0?0:1);
        }
        finally{ResidentModel.Release(dog);}
    }
    public static void Batch()=>Run(true);
    public static void Focused()=>Run(false);
    static void Run(bool broad)
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Только пакетный запуск");
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        var animal=AnimalModel.Create(Species.Dog);
        try
        {
            var start=new GrowthBody(source);
            var baseline=GrowthSeries.Digest(start);
            var e=GrowthEvent.Signal("Length",777,1,1,100,11,GrowthError.None);
            var next=GrowthRun.Apply(start,e);
            Check(Math.Abs(next.nodes[13].pivot.y-start.nodes[13].pivot.y+.5f)<.0001f &&
                next.nodes[12].pivot==start.nodes[12].pivot && next.grip==start.grip+Vector3.down*.5f,"ПМ03");
            var clone=next.Materialize(source);
            ResidentModel.Release(clone);
            Check(GrowthSeries.Digest(start)==baseline,"ПМ01");
            var wound=start.Copy();wound.Sever(13);
            var heal=GrowthEvent.Signal("Regrow",1,1,1,100,13,GrowthError.None);
            Check(GrowthRun.Apply(wound,heal).Usable(13),"ПМ04");
            heal.error=GrowthError.Position;heal.anchor=1;
            var moved=GrowthRun.Apply(wound,heal);
            Check(!moved.Usable(13) && moved.nodes[32].parent==1,"ПМ04 перенос");
            var hoof=GrowthCatalog.byId["Hoof"];
            Check(!hoof.Allowed(true,26) && hoof.Allowed(true,25) && hoof.Allowed(true,0),"ПМ09");
            Check(start.Breath==1 && start.nodes.ContainsKey(18) && start.nodes.ContainsKey(19),"Исходные лёгкие");
            var breath=start.Copy();breath.nodes[18].injury=1;
            Check(breath.Breath==.5f && start.Breath==1,"Независимые лёгкие");
            var branch=GrowthRun.Apply(next,GrowthEvent.Signal("Hand",777,2,1,100,11,GrowthError.None));
            Check(branch.Usable(32),"ПМ05 кисть");
            var partial=GrowthRun.Apply(next,GrowthEvent.Signal("Hand",777,2,1,100,11,GrowthError.None),4);
            Check(!partial.Usable(32),"Незавершённая кисть получила хват");
            branch.Sever(13);Check(branch.Usable(32),"ПМ05 ветвь");
            branch.Sever(11);Check(!branch.Usable(32),"ПМ05 общий сегмент");
            var spike=GrowthEvent.Signal("Spike",777,1,1,100,11,GrowthError.Branch);
            var first=GrowthRun.Apply(start,spike);
            Check(first.tick>4 && first.added>0 && GrowthSeries.Digest(first)==GrowthSeries.Digest(GrowthRun.Apply(start,spike.Copy())),"ПМ02");
            Rig(source,first);
            Motor(source,start);
            Anatomy(start,new GrowthBody(animal,false));
            Graspers(start,new GrowthBody(animal,false));
            var copied=GrowthRun.Apply(start,GrowthEvent.Signal("Plate",777,2,2,100,11,GrowthError.None));
            Check(copied.nodes[32].armor>0 && start.nodes[11].armor==0,"Локальная броня");
            var gene=GrowthEvent.Signal("Hand",779,15,2,100,11,GrowthError.None);
            gene.heritable=true;gene.digits=7;
            var custom=GrowthRun.Apply(start,gene);
            Check(custom.fingers==7 && start.fingers==5,"Изоляция правила кисти");
            var bag=GrowthRun.Apply(start,GrowthEvent.Signal("Oil",777,2,1,100,14,GrowthError.None));
            var l=bag.Copy();var r=bag.Copy();
            VillagePopulation.Inherit(l,-1);VillagePopulation.Inherit(r,1);
            Check(l.nodes[32].fill+r.nodes[32].fill==bag.nodes[32].fill &&
                l.nodes[12].control==1 && r.nodes[13].control==1 && l.nodes[13].control<.2f &&
                r.nodes[12].control<.2f,"Наследование сторон и вещества");
            if(!broad)
            {
                RenderSpine(source,start);
                WeaponTrial(source,start);
                FocusedCases(start,animal);
                Village();
                Debug.Log("Growth focused PASS");
                UnityEditor.EditorApplication.Exit(0);
                return;
            }
            var series=new GrowthSeries();
            series.Start(start,new GrowthBody(animal,false),777,300);
            series.task.GetAwaiter().GetResult();
            Debug.Log($"Growth series {series.completed}, failed {series.failed} · {series.folder}");
            Check(series.failed==0 && series.completed==300,"Серия");
            Check(GrowthSeries.Digest(new GrowthBody(source))==baseline,"Модель изменилась");
            RepeatSeries(start,new GrowthBody(animal,false),series.folder);
            Village();
            var builds=GrowthSeries.Actors(777);
            var matrix=new GrowthSeries();
            matrix.Start(start,new GrowthBody(animal,false),777,300,builds,GrowthCatalog.byId["Spike"]);
            matrix.task.GetAwaiter().GetResult();
            Check(matrix.failed==0 && matrix.completed==300 && matrix.denied==0,"Матрица шипов");
            Debug.Log("Growth matrix PASS "+matrix.folder);
            ResidentTests.Run();
            GrowthBench.Run(start,source);
            UnityEditor.EditorApplication.Exit(0);
        }
        catch(Exception ex){Debug.LogException(ex);UnityEditor.EditorApplication.Exit(1);}
        finally{ResidentModel.Release(source);ResidentModel.Release(animal);}
    }

    internal static void Graspers(GrowthBody basis,GrowthBody dog)
    {
        var wounded=basis.Copy();
        for(int i=1;i<=4;i++)wounded.Sever(i);
        foreach(var host in new[]{wounded,dog})
        {
            var body=host;
            foreach(string program in new[]{"LashArms","MawTail"})
            {
                var signal=GrowthEvent.Signal(program,777,1,1,0,forced:GrowthError.None);
                signal.control=100;
                var grown=GrowthRun.Apply(body,signal);
                GrowthSeries.Validate(grown);
                int grips=0,jaws=0;
                foreach(var n in grown.nodes.Values)if(n.program==program && grown.Usable(n.id))
                {
                    if(n.hand)grips++;
                    if(n.kind==GrowthKind.Pincer)jaws++;
                }
                bool tail=program=="MawTail";
                Check(grips==(tail?1:2) && jaws==(tail?2:0) && grown.tick<TissueField.MaxTicks,
                    program+" · незавершённый хват · "+grown.status);
                Check(GrowthSeries.Digest(grown)==GrowthSeries.Digest(GrowthRun.Apply(body,signal.Copy())),
                    program+" · расхождение при повторе");
                body=grown;
            }
            if(!host.human)continue;
            Check(GrowthMotor.Assess(body).gripQuality>.6f,"Не удалось схватить после потери обеих рук");
            var root=new List<int>();
            foreach(var n in body.nodes.Values)
                if(n.parent==14 && n.program is "MawTail" or "LashArms")root.Add(n.id);
            foreach(int part in root)body.Sever(part);
            Check(GrowthMotor.Assess(body).hand==0,"Хват сохранился после отсечения всех ветвей");
        }
    }

    static void Anatomy(GrowthBody basis,GrowthBody dog)
    {
        GrowthEvent Signal(string program,int part=0)=>GrowthEvent.Signal(program,777,1,1,100,part,GrowthError.None);
        var noArm=basis.Copy();
        noArm.Sever(4);
        var hand=Signal("Hand",10);
        var extra=GrowthRun.Apply(noArm,hand);
        Check(hand.part==10 && extra.nodes[32].parent==10 && extra.Usable(32),"Оставшееся предплечье");
        Check(!GrowthRun.Apply(noArm,hand.Copy(),extra.tick-1).Usable(32),"Хват до завершения пальцев");
        Check(GrowthRun.Apply(noArm,Signal("Regrow",13)).tick==0,"Кисть без предплечья");
        var growing=GrowthRun.Apply(noArm,Signal("Regrow",4),8);
        Check(growing.nodes[4].present && !growing.nodes[11].present && !growing.nodes[13].present,"Порядок восстановления руки");
        var full=GrowthRun.Apply(noArm,Signal("Regrow",4));
        Check(full.Usable(13) && full.nodes[11].volume==basis.nodes[11].volume &&
            !full.blocks.Exists(b=>full.Linked(b.partId,4) && ResidentModel.Garment(b.materialId)),"Ткани без новой одежды");
        var all=GrowthRun.Apply(noArm,Signal("Rejoin",4));
        Check(all.tick==1 && all.Usable(13) && all.blocks.Count==basis.blocks.Count,"Приживление всей ветви");
        noArm.Sever(3);
        Check(GrowthRun.Apply(noArm,Signal("Hand",14)).Usable(32),"Кисть на туловище без рук");
        var both=GrowthRun.Apply(noArm,Signal("Multi",3));
        Check(both.Usable(12) && both.Usable(13) && both.lost.Count==0,"Независимые утраты");
        var limb=GrowthRun.Apply(noArm,Signal("Arm",14));
        Check(limb.nodes[32].parent==14 && limb.nodes[33].parent==32 && limb.nodes[34].parent==33 &&
            limb.Usable(34),"Цепочка новой руки");
        var onBranch=Signal("Hand",33);
        GrowthRun.Apply(limb,onBranch);
        Check(onBranch.part==33,"Выбор выросшего предплечья");
        limb.Sever(33);
        var wander=Signal("Wander",33);wander.anchor=1;
        var moved=GrowthRun.Apply(limb,wander);
        Check(moved.nodes[limb.next].kind==GrowthKind.Forearm && moved.nodes[limb.next+1].hand &&
            !moved.Usable(33),"Перенос предплечья сохранил тип и длину цепи");
        var head=GrowthRun.Apply(basis,Signal("Head",14));
        Check(head.nodes[32].kind==GrowthKind.Neck && head.nodes[33].parent==32 &&
            head.Usable(33) && head.nodes[33].bounds.center!=basis.nodes[5].bounds.center,"Отдельная голова на шее");
        Check(head.blocks.Exists(b=>b.partId==33 && b.materialId is >=9 and <=11) &&
            !head.blocks.Exists(b=>b.partId==33 && ResidentModel.Garment(b.materialId)),"Черты лица без копии одежды");
        head.Sever(32);
        Check(!head.Usable(33) && head.Usable(5),"Отделение дополнительной головы");
        var foot=Signal("Foot",6);
        var dogPaw=GrowthRun.Apply(dog,foot);
        Check(foot.part is 6 or 9 or 12 or 15,"Крепление лапы четвероногого");
        Check(dogPaw.Usable(32) && dogPaw.nodes[32].foot && dogPaw.next==33 &&
            dogPaw.blocks.Exists(b=>b.partId==32 && b.materialId==3),"Лапа собаки с исходными отметинами");
        foreach(var species in new[]{Species.Crow,Species.Horse})
        {
            var model=AnimalModel.Create(species);
            try
            {
                var leg=GrowthRun.Apply(new GrowthBody(model,false),Signal("Shin",5));
                Check(leg.Usable(33) && leg.nodes[33].foot && leg.next==34 &&
                    leg.blocks.Exists(b=>b.partId==33 && b.materialId==(species==Species.Crow?6:5)),
                    "Окраска и форма лапы или копыта · "+species);
            }
            finally{ResidentModel.Release(model);}
        }
        var paw=dog.Copy();paw.Sever(13);
        var migrated=GrowthRun.Apply(paw,Signal("Wander",13));
        Check(migrated.nodes[32].foot && !migrated.nodes[32].hand,"Лапа не превращается в кисть");
        foreach(string name in new[]{"Spine","SplitSpine","Snake","Ribs","Skull","Spike","Chest","Pelvis"})
        {
            var e=GrowthEvent.Signal(name,777,1,1,0,name is "Ribs" or "Chest" or "Pelvis"?14:name=="Skull"?5:11,GrowthError.None);
            var skeleton=GrowthRun.Apply(basis,e);
            Check(skeleton.Usable(32) && !skeleton.blocks.Exists(b=>b.partId>=32 && !GrowthBody.IsBone(b.materialId)),
                "Наружная кость покрыта кожей • "+name);
            if(name!="Spine")continue;
            Check(skeleton.blocks.Exists(b=>b.partId==11 && b.materialId==GrowthBody.Blood) &&
                skeleton.nodes[10].volume==basis.nodes[10].volume,"Край раны у основания");
            VillagePopulation.Inherit(skeleton,-1);
            Check(!skeleton.blocks.Exists(b=>b.partId>=32 && !GrowthBody.IsBone(b.materialId)),"Материал кости после митоза");
        }
        var torn=GrowthRun.Apply(basis,Signal("Ribs",14));
        long Clothes(GrowthBody body,int part)
        {
            long total=0;
            foreach(var b in body.blocks)
                if(b.partId==part && ResidentModel.Garment(b.materialId))
                {
                    int w=16/b.divisions;total+=w*w*w;
                }
            return total;
        }
        Check(Clothes(torn,14)>0 && Clothes(torn,14)<Clothes(basis,14) &&
            Clothes(torn,4)==Clothes(basis,4),"Локальный разрыв рубашки");
        var muscle=GrowthRun.Apply(basis,Signal("Muscle",4));
        Check(Clothes(muscle,4)<Clothes(basis,4) && Clothes(muscle,3)==Clothes(basis,3) &&
            muscle.blocks.Exists(b=>b.partId==4 && b.materialId==GrowthBody.Blood),"Прорыв рукава мышцей");
        Debug.Log("Growth anatomy PASS");
    }

    static void Spine(GrowthBody basis)
    {
        var e=GrowthEvent.Signal("Spine",777,1,1,100,14,GrowthError.None);
        e.length=24;
        var extra=GrowthEvent.Signal("Hand",779,1,1,100,11,GrowthError.None);
        var start=GrowthRun.Apply(basis,extra);
        var parts=new HashSet<int>{3,4,5,10,11,12,13,32};
        var original=start.blocks.FindAll(b=>parts.Contains(b.partId));
        for(int tick=1;tick<=e.length;tick++)
        {
            var next=GrowthRun.Apply(start,e.Copy(),tick);
            var offset=Vector3.up*(tick/16f);
            foreach(int id in parts)Check(next.nodes[id].pivot==start.nodes[id].pivot+offset,"Позвоночник • сустав "+id);
            Check(next.grip==start.grip+offset && next.nodes[1].pivot==start.nodes[1].pivot,"Хват и таз");
            int i=0;
            foreach(var b in next.blocks)if(parts.Contains(b.partId))
            {
                var old=original[i++];
                Check(old.partId==b.partId && old.min+offset==b.min && old.divisions==b.divisions,"Разрыв руки");
            }
            Check(i==original.Count,"Объём рук");
        }
        var cut=start.Copy();cut.Sever(11);
        var grown=GrowthRun.Apply(cut,e);
        var healed=GrowthRun.Apply(grown,GrowthEvent.Signal("Regrow",1,1,3,100,11,GrowthError.None));
        Check(healed.nodes[13].bounds.center==start.nodes[13].bounds.center+Vector3.up*1.5f &&
            healed.nodes[32].bounds.center==start.nodes[32].bounds.center+Vector3.up*1.5f,"Восстановление смещённой руки");
        Debug.Log("Growth spine PASS 24 ticks + sever/regrow");
    }

    static void RenderSpine(BlockModel source,GrowthBody basis)
    {
        if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
        var preview=new ModelPreview();
        var meshes=new List<Mesh>();
        var screen=new Texture2D(1240,780,TextureFormat.RGBA32,false);
        var previous=RenderTexture.active;
        try
        {
            var e=GrowthEvent.Signal("Spine",777,1,1,100,14,GrowthError.None);
            e.length=36;
            for(int i=0;i<3;i++)
            {
                var stage=GrowthRun.Apply(basis,e.Copy(),i*18);
                var model=stage.Materialize(source);
                try
                {
                    var groups=ResidentSurface.Group(model);
                    foreach(var p in model.parts)
                    {
                        var mesh=BlockModelMesh.Build(model,p.id,out _,null,groups[p.id]);
                        if(!mesh)continue;
                        meshes.Add(mesh);
                        preview.parts.Add((mesh,Matrix4x4.TRS(Vector3.right*((i-1)*9),Quaternion.Euler(4,162,0),Vector3.one)));
                    }
                }
                finally{ResidentModel.Release(model);}
            }
            RenderTexture.active=preview.Render(screen.width,screen.height);
            Check(RenderTexture.active,"Рендер фаз роста");
            screen.ReadPixels(new Rect(0,0,screen.width,screen.height),0,0);screen.Apply();
            File.WriteAllBytes("Logs/GrowthSpine.png",screen.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=previous;
            preview.Dispose();ResidentModel.Free(screen);
            foreach(var mesh in meshes)ResidentModel.Free(mesh);
        }
    }

    static void WeaponTrial(BlockModel source,GrowthBody start)
    {
        var weapon=UnityEditor.AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/ТОЗ-БМ.asset");
        var one=start.Copy();one.Sever(3);one.Sever(4);
        var e=GrowthEvent.Signal("Arm",777,1,1,100,1,GrowthError.None);
        e.direction=5;e.length=62;e.control=100;
        one=GrowthRun.Apply(one,e);
        var motor=GrowthMotor.Assess(one);
        bool fired=GrowthWeaponTrial.Attempt(source,weapon,one,motor,2,out string result);
        Debug.Log("Growth weapon trial "+fired+" "+result);
        Check(fired,"ПМ08 • рука на бедре • "+result);
        Check(!GrowthWeaponTrial.Attempt(source,weapon,one,motor,0,out _),"Перезарядка одной кистью");
        var other=e.Copy();other.part=2;other.direction=6;
        var both=GrowthRun.Apply(one,other);
        motor=GrowthMotor.Assess(both);
        for(int i=2;i>=0;i--)
        {
            bool success=GrowthWeaponTrial.Attempt(source,weapon,both,motor,i,out result);
            Check(success,"ПМ08 • "+i+" • "+result);
        }
        Debug.Log("Growth weapon PASS");
    }

    static void FocusedCases(GrowthBody start,BlockModel animal)
    {
        RuleChecks(start,new GrowthBody(animal,false));
        Spine(start);
        var spineBodies=GrowthSeries.Actors(777);
        for(int i=0;i<spineBodies.Length;i++)if(i!=1)Spine(spineBodies[i]);
        var lung=GrowthRun.Apply(start,GrowthEvent.Signal("Breathe",777,1,1,100,14,GrowthError.None));
        Check(lung.Breath>start.Breath,"Объём увеличенного лёгкого");
        var gill=GrowthRun.Apply(start,GrowthEvent.Signal("Gill",777,1,1,0,5,GrowthError.None));
        Check(GrowthEffects.Read(gill,GrowthMotor.Assess(gill),.25f,false).gills,"Нет жабр");
        gill.Sever(32);
        Check(!GrowthEffects.Read(gill,GrowthMotor.Assess(gill),.25f,false).gills,"Жабры после утраты");
        var ear=GrowthRun.Apply(start,GrowthEvent.Signal("Ear",777,1,1,100,5,GrowthError.None));
        Check(GrowthEffects.Read(ear,GrowthMotor.Assess(ear),.25f,false).hearing>1,"Нет слуха");
        Debug.Log("Growth functions PASS breath, gills, hearing");
        var donor=GrowthRun.Apply(start,GrowthEvent.Signal("Length",1,2,1,100,11,GrowthError.None));
        donor.nodes[13].injury=.25f;
        var cut=start.Copy();cut.Sever(11);
        var graft=GrowthEvent.Signal("Graft",1,1,2,100,11,GrowthError.None);
        GrowthRun.Offer(graft,donor,2,11);
        var joined=GrowthRun.Apply(cut,graft);
        Check(joined.Usable(13) && joined.nodes[13].injury==.25f && joined.nodes[13].borrowed &&
            joined.nodes[13].pivot==donor.nodes[13].pivot && !joined.lost.ContainsKey(13),"Совместимость пересадки");
        var merge=GrowthEvent.Signal("Merge",1,1,2,100,14,GrowthError.None);
        GrowthRun.Offer(merge,donor,2,0);
        var pair=GrowthRun.Apply(start,merge);
        Check(pair.Function("Heart")==2 && pair.MassRatio>1.8f &&
            GrowthSeries.Digest(pair)==GrowthSeries.Digest(GrowthRun.Apply(start,merge.Copy())),"Слияние двух тел");
        Debug.Log("Growth exchange PASS");
        var dog=new GrowthBody(animal,false);
        var fieldBody=start.Copy();
        using(var field=new TissueField(fieldBody,new Bounds(Vector3.zero,Vector3.one*1024)))
        {
            field.Bid(new Vector3Int(400,400,400),32,82,3,1);
            field.Commit(14,false);field.Bake();
            Check(field.Count==0 && fieldBody.blocks.Count==start.blocks.Count,"Оторванная клетка");
        }
        // Overlapping blocks and negative coordinates on all eight page corners.
        var test=new GrowthBody{blocks=new()};
        test.blocks.Add(new BlockModel.Block{min=-Vector3.one*.25f,divisions=2,partId=1,materialId=20});
        test.blocks.Add(new BlockModel.Block{min=Vector3.zero,divisions=2,partId=2,materialId=21});
        using(var field=new TissueField(test,new Bounds(Vector3.zero,Vector3.one*32)))
        {
            for(int i=-5;i<=8;i++)
            {
                var cell=field.Read(Vector3Int.one*i);
                Check(cell.part==(i is >=-4 and <4?1:i is >=4 and <8?2:0),"Индекс клеток на границе страницы");
            }
        }
        var series=new GrowthSeries();
        series.Start(start,dog,777,GrowthCatalog.all.Length);
        series.task.GetAwaiter().GetResult();
        Debug.Log($"Growth focused catalogue {series.completed}, denied {series.denied}, failed {series.failed} · {series.folder}");
        Check(series.failed==0 && series.denied==0 && series.completed==GrowthCatalog.all.Length,"Программы роста");
    }

    static void RepeatSeries(GrowthBody basis,GrowthBody dog,string source)
    {
        var serial=new GrowthSeries();
        serial.Start(basis,dog,777,48,threads:1,reverse:true);
        serial.task.GetAwaiter().GetResult();
        var expected=new Dictionary<string,string>();
        foreach(var row in File.ReadLines(Path.Combine(source,"series.csv")))
        {
            var fields=row.Split(';');
            expected[fields[2]]=fields[12];
        }
        foreach(var row in File.ReadLines(Path.Combine(serial.folder,"series.csv")))
        {
            var fields=row.Split(';');
            Check(expected[fields[2]]==fields[12],"Разница порядка / потока "+fields[0]);
        }
        Debug.Log("Growth reverse serial PASS");
    }

    static void Motor(BlockModel source,GrowthBody original)
    {
        var b=original;
        for(int i=0;i<4;i++)
        {
            var e=GrowthEvent.Signal("Leg",777,1,1,100,14,GrowthError.None);
            e.direction=2;e.control=100;e.offsetX=(i%2*2-1)*15;e.offsetY=(i/2*2-1)*19;
            b=GrowthRun.Apply(b,e);
        }
        var motor=GrowthMotor.Assess(b);
        Debug.Log($"Growth motor {motor.supports} [{string.Join(",",motor.planted)}] {motor.normal} {motor.stability} {motor.angle}");
        Check(motor.supports==7 && motor.footCount==6 && motor.UsesHands &&
            motor.normal.z>.5f && motor.normal.y>.5f,"ПМ07 шесть стоп и кисть на наклонной плоскости");
        var stance=CheckPlane(motor);
        var roots=new HashSet<int>();
        foreach(int id in motor.planted)
        {
            var n=b.nodes[id];
            while(n.parent>0 && n.parent!=14)n=b.nodes[n.parent];
            Check(b.Usable(id) && roots.Add(n.id),"ПМ07 повторная или недоступная опора");
        }
        Check(roots.Count==motor.supports && motor.MoveFactor==motor.CruiseFactor && motor.MoveFactor>0,
            "ПМ07 нет полной скорости с первого кадра");
        for(int i=0;i<120;i++)
        {
            motor.Step(b,i==0?0:.02f);
            Check(Quaternion.Angle(stance,motor.Pose)<.1f,"ПМ07 вращение после выбора плоскости");
        }
        var next=GrowthMotor.Reassess(b,motor);
        Check(Quaternion.Angle(stance,CheckPlane(next))<.1f && next.supports==motor.supports,
            "ПМ07 повтор оценки изменил опоры");
        Debug.Log("Growth plane PASS "+motor.margin);
        CheckMotion(source,original,b);
        var arm=GrowthEvent.Signal("Arm",777,1,1,100,1,GrowthError.None);
        arm.direction=5;arm.control=100;
        var isolated=original.Copy();isolated.Sever(3);isolated.Sever(4);
        var extended=GrowthRun.Apply(isolated,arm);
        var grip=GrowthMotor.Assess(extended);
        Debug.Log($"Growth grip {grip.hand} {grip.gripQuality} {grip.reach} {grip.canFire}");
        Check(grip.hand>=32 && grip.gripQuality>.6f,"ПМ08 хват");
        arm.length=62;
        var longArm=GrowthMotor.Assess(GrowthRun.Apply(isolated,arm));
        Check(longArm.canFire && !longArm.canReload && longArm.reach>grip.reach,"ПМ08 удлинение");
        arm.control=5;
        var weak=GrowthMotor.Assess(GrowthRun.Apply(isolated,arm));
        Check(!weak.canFire && weak.gripQuality<grip.gripQuality,"ПМ08 контроль");
    }

    static void Rig(BlockModel source,GrowthBody grown)
    {
        var model=grown.Materialize(source);
        var go=new GameObject("Проверка контактов");
        var preview=new ModelPreview();
        try
        {
            var actor=go.AddComponent<BlockModelActor>();
            actor.model=model;actor.growthBody=grown;actor.growthMotor=GrowthMotor.Assess(grown);
            actor.Rebuild();actor.Apply();
            var contact=new GrowthContact(actor,grown);
            Check(actor.Surfaces.ContainsKey(32),"Нет меша шипа");
            var surface=actor.Surfaces[32];
            var cell=grown.blocks.Find(b=>b.partId==32);
            var point=surface.transform.TransformPoint(cell.Box.center);
            Check(contact.Part(point)>0 && contact.Part(point+Vector3.up*30)==0,"Прямое попадание");
            float best=50;
            Check(contact.Raycast(new Ray(point-Vector3.forward*10,Vector3.forward),ref best,out _),"Луч пропустил шип");
            best=50;
            Check(!contact.Raycast(new Ray(point+Vector3.up*30,Vector3.forward),ref best,out _),"Ложное попадание");
            if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                foreach(var pair in actor.Surfaces)
                    preview.parts.Add((pair.Value.sharedMesh,Matrix4x4.Rotate(Quaternion.Euler(7,150,0))));
                var rt=preview.Render(560,690);
                Check(rt,"Рендер полигона");
                var old=RenderTexture.active;
                var screen=new Texture2D(560,690);
                try
                {
                    RenderTexture.active=rt;
                    screen.ReadPixels(new Rect(0,0,560,690),0,0);
                    screen.Apply();
                    File.WriteAllBytes("Logs/GrowthRig.png",screen.EncodeToPNG());
                }
                finally{RenderTexture.active=old;ResidentModel.Free(screen);}
            }
            Debug.Log("Growth rig PASS");
        }
        finally{preview.Dispose();ResidentModel.Free(go);ResidentModel.Release(model);}
    }

    public static void VerifyRecovery()
    {
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var plan=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog {controlStreet=true});
        using var pop=new VillagePopulation(plan,.25f);
        var c=pop.all.Find(x=>x.Alive && x.Person && plan.InZone(x.position/.25f));
        var animal=pop.all.Find(x=>x.Alive && !x.Person && !AnimalModel.Bird(x.kind) && plan.InZone(x.position/.25f));
        Check(c!=null,"Нет раненого для проверки");
        pop.all.Clear();pop.all.Add(c);
        void SetChance(float chance)=>pop.Configure(new EvolutionSettings{mutationChance=chance,division=0,perLevel=0,adaptation=1});
        SetChance(.12f);
        Check(pop.PulseChance(c)==.12f,"Базовый шанс");
        c.scars=new BodyScars();
        c.scars.Remember(12,Vector3Int.zero);
        c.scars.Remember(13,Vector3Int.zero);
        c.scars.Remember(13,Vector3Int.right);
        c.exposure=Mutation.Armor;
        Check(pop.PulseChance(c)==.24f,"Шанс раненого");
        SetChance(0);
        Check(!pop.ReceivesPulse(c,1),"Выключенные мутации");
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            var sample=new GrowthBody(source);
            var baked=GrowthMotor.Assess(sample);
            var probe=VillagePopulation.TestMotorActor(c.position);
            pop.all[0]=probe;
            probe.Attach(sample,.25f,baked);
            pop.CheckPulse(1);
            Check(probe.motor==baked && !baked.Matches(sample.Copy()),"Повторный расчёт неизменённого тела");
            sample.Sever(1);sample.Sever(2);
            pop.CheckPulse(2);
            Check(probe.motor!=baked && probe.motor.Crawling && probe.history.Count==0,
                $"Нет расчёта без мутации • тот же {probe.motor==baked}, опоры {probe.motor.supports}, {probe.motor.Gait}");
            baked=probe.motor;
            sample.nodes[12].injury=.5f;
            pop.CheckPulse(3);
            Check(probe.motor!=baked && probe.motor.Matches(sample),"Ранение без изменения числа узлов");
            probe.UnloadGrowth();
            pop.all[0]=c;
        }
        finally{ResidentModel.Release(source);}
        SetChance(1);
        pop.CheckPulse(1);
        Check(c.history.Count==1 && c.history[0].recipe=="Heal" && c.history[0].part==13 &&
            c.traits[0]==Mutation.Recovery && c.humanity==98 && c.rights.Count==1 &&
            c.scars.Count==1 && c.scars.Missing(12,Vector3Int.zero),"Приоритет большей раны");
        pop.CheckPulse(1);
        Check(c.humanity==98 && c.scars.Count==1,"Повторное списание за заживление");
        pop.CheckPulse(2);
        Check(c.history[1].part==12 && !c.Wounded && c.humanity==96,"Вторая рана после выгрузки");
        c.missing=1<<13;
        SetChance(.12f);
        Check(Mathf.Approximately(pop.PulseChance(c),.36f),"Шанс при утрате");
        SetChance(1);
        pop.CheckPulse(3);
        Check(c.history[2].recipe=="Regrow" && c.history[2].part==13 && c.humanity==91 &&
            c.missing==0 && c.rights.Count==3,"Восстановление утраченной кисти");
        var record=JsonUtility.FromJson<GrowthArchive>(JsonUtility.ToJson(pop.CollectGrowth())).records.Find(x=>x.id==c.id);
        var model=ResidentModel.Create(record.look,record.Morph);
        try
        {
            c.Attach(record.Build(model,-1,out _),.25f);
            Check(c.anatomy.Usable(13) && record.humanity==91,"Воспроизведение лечения из журнала");
            c.anatomy.nodes[11].injury=.25f;
            SetChance(.12f);
            Check(pop.PulseChance(c)==.24f,"Травма на загруженном теле");
            SetChance(1);
            pop.CheckPulse(4);
            Check(c.history[3].part==11 && c.history[3].recipe=="Heal" &&
                (!c.condition.TryGetValue(11,out var state) || state.injury==0) && c.humanity==89,"Лечение загруженного тела");
        }
        finally{ResidentModel.Release(model);}
        Check(animal!=null,"Нет животного для проверки отрастания");
        pop.all.Clear();pop.all.Add(animal);
        animal.cuts.Add(7);
        pop.CheckPulse(1);
        Check(animal.history[0].recipe=="Regrow" && animal.history[0].part==7 && animal.missingAnimal==0 &&
            animal.cuts.Count==0 && animal.humanity==95,"Утрата лапы до первой мутации");
    }

    static void Village()
    {
        VerifyRecovery();
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var plan=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog {controlStreet=true});
        using var pop=new VillagePopulation(plan,.25f);
        var subject=pop.all.Find(c=>c.Alive && c.Person && plan.InZone(c.position/.25f));
        Check(subject!=null,"Нет испытуемого");
        var animal=pop.all.Find(c=>c.Alive && !c.Person && plan.InZone(c.position/.25f));
        Check(animal!=null,"Нет животного для проверки импульса");
        pop.all.Clear();pop.all.Add(animal);
        pop.Configure(new EvolutionSettings{mutationChance=1,division=0,perLevel=0});
        var previousScale=Time.timeScale;
        pop.CheckPulse(1);
        Check(animal.history.Count==1 && animal.cycle==1 && animal.shows==0 &&
            Time.timeScale==previousScale && !pop.ShowingGrowth,"Импульс без людей");
        pop.all.Clear();pop.all.Add(subject);
        pop.Configure(new EvolutionSettings{mutationChance=0,division=1});
        var scale=Time.timeScale;
        pop.CheckPulse(1);
        Check(subject.history.Count==0 && subject.traits.Count==0 && subject.humanity==100 &&
            subject.cycle==0 && pop.all.Count==1 && Time.timeScale==scale,"Пустой импульс");
        pop.Configure(new EvolutionSettings{mutationChance=1,division=1});
        pop.CheckPulse(1);
        Check(subject.history.Count==1 && subject.history[0].divided && pop.all.Count==2 && subject.shows==1,"Деление");
        pop.CheckPulse(1);
        Check(pop.all.Count==2,"Повторное деление");
        pop.CheckPulse(2,skipDuringReaction:true);
        Check(pop.all.Count==4 && Time.timeScale==scale,"ПМ06");
        int rights=0;
        foreach(var c in pop.all)
        {
            Check(c.history.Count==2 && c.humanity<=50 && !c.history.Exists(e=>e.failed),"Ветвь");
            rights+=c.rights.Count;
            using var stand=new MutationRange();
            pop.InspectGrowth(stand,c,-1);
        }
        Check(rights==8,"Наследование прав");
        var journal=pop.CollectGrowth();
        string folder=Path.Combine("Logs","Growth-village-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"growth-focus.json.gz");
        journal.Write(path);
        var persisted=GrowthArchive.Read(path);
        Check(persisted.records.Count==7,"Архив родословной");
        foreach(var entry in persisted.records)
        {
            var original=ResidentModel.Create(entry.look,entry.Morph);
            try
            {
                var recorded=entry.Build(original,-1,out _);
                var packed=GrowthSnapshot.Unpack(GrowthSnapshot.Pack(recorded));
                Check(GrowthSeries.Digest(recorded)==GrowthSeries.Digest(packed),"Снимок");
                var live=pop.all.Find(c=>c.id==entry.id);
                if(live!=null)
                {
                    Check(GrowthSeries.Digest(recorded)==GrowthSeries.Digest(
                        VillagePopulation.Replay(new GrowthBody(original),live.history,live.history.Count)),"Повтор ветви");
                    var expected=GrowthEffects.Read(recorded,GrowthMotor.Assess(recorded),.25f,live.tool!=null);
                    Check(Mathf.Approximately(live.effects.mass,expected.mass) &&
                        Mathf.Approximately(live.effects.Speed,expected.Speed),"Вес и скорость потомка после деления");
                }
            }
            finally{ResidentModel.Release(original);}
        }
        Debug.Log("Growth archive PASS "+persisted.records.Count);
        pop.VerifyExchange(folder);
        Debug.Log("Growth village PASS");
    }
}
internal sealed partial class VillagePopulation
{
    internal void VerifyExchange(string folder)
    {
        var a=all[0];
        var b=all.Find(c=>c!=a);
        if(b==null)throw new Exception("Нет совместимого донора для проверки слияния");
        b.position=a.position+Vector3.right*.75f;
        a.missing|=ResidentLimbs.Mask(ResidentLimbs.Joint.RightElbow);
        int start=all.Count;
        void Step(string program,int cycle)
        {
            jobs=new List<GrowthJob>();
            submitted=completed=visibleFrame=births=0;showing=0;
            foreach(var c in new[]{a,b})
            {
                var e=GrowthEvent.Signal(c==a?program:"Ear",777,c.id,cycle,c.humanity,0,GrowthError.None);
                e.damage=c.missing;e.cuts=c.cuts.ToArray();e.reward=((long)c.id<<32)|(uint)cycle;
                jobs.Add(new GrowthJob{actor=c,signal=e,trait=Trait(e.Rule)});
            }
            PairGrowth();
            example=Basis(a);
            for(int i=0;i<15000 && Processing;i++){ProcessGrowth(.12f);System.Threading.Thread.Sleep(1);}
            if(Processing || a.cycle!=cycle || a.history[^1].recipe!=program)
                throw new Exception($"Обмен • {program} • #{a.id} цикл {a.cycle} • {a.history[^1].recipe} • {a.history[^1].result}");
        }
        Step("Graft",3);
        if((a.missing&(1<<13))!=0 || (b.missing&(1<<13))==0)throw new Exception("Состояние донора");
        var expected=new HashSet<long>(a.rights);expected.UnionWith(b.rights);
        Step("Merge",4);
        if(all.Count!=start-1 || !b.retired || a.rights.Count!=expected.Count+1 || b.rights.Count>0)
            throw new Exception("Численность или права после слияния");
        var path=Path.Combine(folder,"growth-exchange.json.gz");
        CollectGrowth().Write(path);
        var entry=GrowthArchive.Read(path).records.Find(c=>c.id==a.id);
        var source=Basis(a);
        try
        {
            var body=entry.Build(source,-1,out _);
            var restored=Restore(a,new GrowthBody(source));
            if(a.checkpointAt!=4 || GrowthSeries.Digest(restored)!=GrowthSeries.Digest(body))
                throw new Exception("Контрольная точка слияния");
            if(body.Function("Heart")<1.5f || !body.Usable(13))throw new Exception("Повтор обмена");
        }
        finally{ResidentModel.Release(source);}
        Debug.Log("Growth village exchange PASS");
    }
}
#endif
