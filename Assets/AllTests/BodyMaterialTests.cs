#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static partial class GrowthChecks
{
    public static void VerifyCombatRoles()
    {
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try{VillagePopulation.CheckCombatRoles(source);}
        finally{ResidentModel.Release(source);}
    }
}

internal sealed partial class VillagePopulation
{
    internal static Creature TestMotorActor(Vector3 position)
    {
        var c=new Creature{id=1,root=1,kind=Species.Human,position=position};
        Size(c);
        return c;
    }

    internal static void CheckHandPace(GrowthBody body,BlockModel model)
    {
        var c=TestMotorActor(Vector3.one);
        c.body=PlayerController.Stationary(new VoxelWorld(32,32,32),new MaterialRegistry(),Vector3.one);
        try
        {
            float normal=WalkSpeed(c);
            var tissue=TissueBody.Create(model,true,new BodyScars(),growth:body);
            c.life.BindTissue(tissue);
            var plan=GrowthMotor.Assess(body,tissue:tissue);
            c.Attach(body,.25f,plan);
            float speed=WalkSpeed(c);
            Debug.Log($"Growth speed M2 {normal:F2}, hands {speed:F2} supports {plan.supports}");
            if(tissue==null || !tissue.Alive || plan.supports<4 || speed<=normal || c.motor!=plan)
                throw new InvalidOperationException("Скорость на четырёх кистях с воксельными ранами");
            var motion=new GrowthMotion();
            var input=new BlockRig.Input{grounded=true,weaponHidden=true};
            var angles=new Dictionary<int,Vector3>();
            var stance=plan.Pose;
            const float dt=1/60f;
            for(int i=0;i<60;i++)
            {
                motion.Prepare(body,plan,model.rig,input,dt,Matrix4x4.identity,_=>float.NaN);
                angles.Clear();
                motion.Evaluate(model,body,plan,input,angles,out _);
                plan.Step(body,dt,motion);
            }
            if(motion.Loaded!=0 || WalkSpeed(c)>=speed || Quaternion.Angle(stance,plan.Pose)>.1f)
                throw new InvalidOperationException("Потеря опоры не снизила скорость или изменила ориентацию");
            c.UnloadGrowth();
            if(c.storedPace<=0 || !Mathf.Approximately(c.storedPace,plan.CruiseFactor))
                throw new InvalidOperationException("Временная потеря опоры сохранилась после выгрузки");
        }
        finally{c.life.BindTissue(null);c.body.Dispose();}
    }

    internal static void CheckCombatRoles(BlockModel source)
    {
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Выбор атаки · "+detail);
        }
        var basis=new GrowthBody(source);
        var c=new Creature{id=1,root=1,kind=Species.Human};
        Size(c);
        c.Attach(basis,.25f);
        Check(c.CanStrike && c.effects.attacker==13 && c.motor.attackSupport==0,"свободная кисть");
        var extended=GrowthRun.Apply(basis,GrowthEvent.Signal("Length",777,1,1,100,10,GrowthError.None));
        var longArm=GrowthMotor.Assess(extended);
        Check(GrowthEffects.Read(extended,longArm,.25f,false).attacker==12,"длинная левая рука");
        var ignoreReach=GrowthMotor.Assess(extended,roles:new GrowthMotor.Roles{reach=0});
        Check(GrowthEffects.Read(extended,ignoreReach,.25f,false).attacker==13,"нулевой вес длины");
        var arm=basis.Copy();
        arm.nodes[12].force=1.5f;
        c.Attach(arm,.25f);
        Check(c.effects.attacker==12 && c.motor.attacker==12 && Mathf.Approximately(c.effects.power,1.5f),
            "усиленная левая рука");
        var preview=GrowthMotor.Assess(arm,roles:new GrowthMotor.Roles{preferred=13});
        var previewHit=GrowthEffects.Read(arm,preview,.25f,false);
        Check(previewHit.attacker==13 && preview.attacker==13 && c.motor.attacker==12 &&
            Mathf.Approximately(previewHit.power,1),"выбор руки в отдельном полигоне");
        var rig=c.motor;
        rig.Equip(arm,null,true,false);
        var equipped=GrowthEffects.Read(arm,rig,.25f,true);
        Check(equipped.attacker==rig.hand && rig.attackSupport==0,"удар с инструментом");
        rig.Equip(arm,null,false,true);
        var rifle=GrowthEffects.Read(arm,rig,.25f,false);
        Check(rifle.attacker is 8 or 9 && !rig.Reserved(arm,rifle.attacker),"обе кисти заняты ружьём");

        var world=new VoxelWorld(32,32,32);
        var registry=new MaterialRegistry();
        var sourceActor=PlayerController.Stationary(world,registry,Vector3.one);
        var target=PlayerController.Stationary(world,registry,Vector3.one+Vector3.forward);
        float cooldown=0;
        bool Strike(float dt)=>sourceActor.Strike(dt,target,c.CanStrike,ref cooldown,1,.25f,attacker:c.motor.attacker);
        try
        {
            c.Attach(arm,.25f);
            Check(!Strike(.01f) && sourceActor.WindingUp,"начало замаха");
            arm.Sever(3);
            c.Attach(arm,.25f);
            Check(c.motor.attacker==13 && !Strike(.28f) && !sourceActor.ContactFrame &&
                !sourceActor.Striking && cooldown>0,"отсечённая рука не передаёт удар другой");
            cooldown=0;
            Check(!Strike(.01f) && Strike(.28f) && sourceActor.ContactFrame &&
                !Strike(.05f) && !sourceActor.ContactFrame,"ровно один контакт");
        }
        finally{sourceActor.Dispose();target.Dispose();}

        var crawler=basis.Copy();
        crawler.Sever(1);crawler.Sever(2);
        var model=crawler.Materialize(source);
        try
        {
            var tissue=TissueBody.Create(model,true,new BodyScars(),growth:crawler);
            Check(tissue!=null && tissue.Alive,"воксельное тело без ног");
            foreach(var grid in new TissueBody[]{null,tissue})
            {
                c.life.BindTissue(grid);
                c.Attach(crawler,.25f);
                c.motor=GrowthMotor.Assess(crawler,tissue:grid);
                c.RefreshEffects(.25f);
                Check(c.motor.supports==2 && c.motor.footCount==0 && c.motor.Crawling &&
                    c.LegPace>0 && c.LegPace<1 && c.CanStrike && c.motor.attackSupport==c.effects.attacker &&
                    c.motor.planted.Contains(c.effects.attacker),"перенос веса перед ударом");
            }
        }
        finally{c.life.BindTissue(null);ResidentModel.Release(model);}
        crawler.Sever(4);
        c.Attach(crawler,.25f);
        Check(c.motor.supports==1 && !c.CanStrike && c.motor.attacker==0,"последняя опора занята");
        crawler.Sever(3);
        c.Attach(crawler,.25f);
        Check(c.motor.supports==0 && c.LegPace==0 && !c.CanStrike,"без конечностей");
    }

    static void CheckFracture(GrowthBody basis)
    {
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Перелом при приземлении · "+detail);
        }
        var c=TestMotorActor(Vector3.one);
        var feet=new GrowthMotor.Roles{hands=0};
        void Mount(GrowthBody b)=>c.Attach(b,.25f,GrowthMotor.Assess(b,roles:feet));
        var legs=basis.Copy();
        Mount(legs);
        int weak=c.motor.weakBone;
        float load=c.motor.loadRatio;
        Check(c.motor.supports==2 && weak>0 && load>0 && !c.TryFracture(14,.25f),"здоровые ноги");
        legs.nodes[weak].injury=.8f;
        Mount(legs);
        Same(c.motor.loadRatio,5*load,"остаточная прочность повреждённой кости");
        Check(!c.TryFracture(12.5f,.25f) && !c.TryFracture(c.motor.fractureSpeed,.25f),"безопасный прыжок и порог");
        int count=legs.blocks.Count;
        c.charge=1;
        Check(c.TryFracture(14,.25f) && c.charge==0 && c.motor.supports==1 &&
            !c.TryFracture(100,.25f),"одна сломанная опора и остановка атаки");
        Check(legs.nodes[weak].present && !legs.Usable(weak) && legs.blocks.Count==count &&
            !LostPart(c) && NeedsRecovery(c),"повреждение без ампутации");
        c.UnloadGrowth();
        Check(c.condition[weak].injury==1 && NeedsRecovery(c),"выгрузка");
        var saved=GrowthSnapshot.Unpack(GrowthSnapshot.Pack(legs));
        Check(saved.nodes[weak].injury==1,"снимок");
        var repair=RecoverySignal(saved,null,GrowthEvent.Signal("Heal",777,1,1,0),false);
        Check(repair?.recipe=="BoneHeal" && repair.part==weak,"выбор лечения сломанной кости");
        repair.error=GrowthError.None;
        Mount(GrowthRun.Apply(saved,repair));
        Check(c.anatomy.Usable(weak) && c.motor.supports==2 && !NeedsRecovery(c),"восстановление кости");
        Same(c.motor.loadRatio,load,"нагрузка после лечения");

        var giant=basis.Copy();
        giant.Sever(1);giant.Sever(2);
        var stilts=GrowthEvent.Signal("BoneStilts",777,1,1,0,forced:GrowthError.None);
        stilts.control=100;
        giant=GrowthRun.Apply(giant,stilts);
        Mount(giant);
        load=c.motor.loadRatio;
        for(int i=2;i<=3;i++)
            giant=GrowthRun.Apply(giant,GrowthEvent.Signal("Giant",777,1,i,0,forced:GrowthError.None));
        Mount(giant);
        Same(c.motor.loadRatio,4*load,"масса растёт в 64 раза, сечение в 16");
        Check(c.motor.supports==4 && load>0 && !c.TryFracture(12.5f,.25f),"четыре опоры гиганта");
    }

    internal static void CheckBodyMaterials(BlockModel source)
    {
        CheckCombatRoles(source);
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Материалы тела · "+detail);
        }
        GrowthBody Grow(GrowthBody basis,string id,int part)
        {
            var signal=GrowthEvent.Signal(id,777,1,1,100,part,GrowthError.None);
            signal.control=100;
            var grown=GrowthRun.Apply(basis,signal);
            Check(grown.tick>0 && grown.Usable(32),id+" · "+grown.status);
            return grown;
        }
        var basis=new GrowthBody(source);
        CheckFracture(basis);
        var c=new Creature{id=1,root=1,kind=Species.Human};
        Size(c,.375f);
        c.Attach(basis,.25f);
        Same(c.mass,c.profile.mass,"Исходный вес");
        Same(c.speed,c.profile.speed,"Исходный темп");
        var fat=Grow(basis,"Fat",14);
        c.history.Add(GrowthEvent.Signal("Fat",777,1,1,100,14,GrowthError.None));
        c.traits.Add(Mutation.Weight);
        c.Attach(fat,.25f);
        Check(c.mass>c.profile.mass && c.speed<c.profile.speed && c.life.jump<1,"нагрузка");
        Same(c.mass,c.profile.mass*fat.MassRatio,"Вес без повторного бонуса");
        Same(c.speed,c.profile.speed*c.effects.pace/Mathf.Sqrt(fat.MassRatio),"Цена нагрузки");
        float speed=c.speed,mass=c.mass;
        for(int i=0;i<8;i++){c.RefreshEffects(.25f);Stats(c);}
        Same(c.mass,mass,"Повторный вес");Same(c.speed,speed,"Повторный темп");
        Same(c.life.HP/c.life.Max,.375f,"Доля здоровья");
        var steps=new List<StatStep>();
        _=new CreatureStats(c,steps);
        Same(steps.Last(s=>s.stat==Stat.Speed).after,speed,"Разбор скорости");
        Same(steps.Last(s=>s.stat==Stat.Mass).after,mass,"Разбор массы");
        var giant=fat;
        float push=Push(c),inertia=c.inertia;
        var catalog=new VillageCatalog();
        var victim=new ActorLife();
        Vector3 launch=default;
        for(int i=1;i<=3;i++)
        {
            giant=GrowthRun.Apply(giant,GrowthEvent.Signal("Giant",777,1,i,0,forced:GrowthError.None));
            c.Attach(GrowthSnapshot.Unpack(GrowthSnapshot.Pack(giant)),.25f);
            c.RefreshEffects(.25f);
            float expected=mass*(1<<(3*i));
            steps.Clear();
            _=new CreatureStats(c,steps);
            Same(c.mass,expected,"Масса после роста "+i);
            Same(c.effects.mass,expected/c.profile.mass,"Масса в полигоне");
            Same(steps.Last(s=>s.stat==Stat.Mass).after,expected,"Масса гиганта в инспекторе");
            Same(c.speed,speed,"Рост мышц вместе с телом");
            Same(c.inertia,inertia/(1<<i),"Инерция по массе");
            float impulse=Push(c,steps,victim);
            Same(impulse,Mathf.Min(22,push*(1<<i)),"Возросший толчок с ограничением");
            Same(steps.Last(s=>s.stat==Stat.Push).after,impulse,"Толчок в инспекторе");
            var hit=ContactImpulse(c,Vector3.forward,victim);
            Same(hit.magnitude,impulse,"Подброс входит в общий импульс");
            Check(hit.y>0 && hit.y<=10.001f && hit.z>0,"Направление удара гиганта");
            if(i==2)
            {
                launch=hit;
                victim.bodyMass=4;
                Same(ContactImpulse(c,Vector3.forward,victim).magnitude,impulse/4,"Масса цели учитывается один раз");
                victim.bodyMass=1;
            }
            const float dt=.02f;
            c.resident=new Resident{settings=catalog};
            ResidentMotion(c,Vector3.forward,speed,dt);
            float acceleration=Handling(c,Stat.Acceleration,catalog.acceleration,steps);
            Same(c.drive.z,acceleration*dt,"Разгон по массе");
            Same(steps.Last(s=>s.stat==Stat.Acceleration).after,acceleration,"Разгон в инспекторе");
            for(int j=0;j<90;j++)ResidentMotion(c,Vector3.forward,speed,dt);
            Same(c.drive.z,speed,"Достижимая скорость гиганта");
            ResidentMotion(c,Vector3.zero,speed,dt);
            Same(speed-c.drive.z,Handling(c,Stat.Braking,catalog.braking)*dt,"Торможение по массе");
            ResidentMotion(c,Vector3.right,speed,dt);
            float angle=Vector3.Angle(Vector3.forward,c.drive);
            Check(Mathf.Abs(angle-Handling(c,Stat.Turn,catalog.turnDegrees)*dt)<.01f,"Поворот по массе");
            c.drive=default;c.resident=null;
            Debug.Log($"MASS Giant {i} size={giant.SizeFactor} mass={c.mass} inertia={c.inertia} a={acceleration} push={hit}");
        }
        c.UnloadGrowth();
        c.Attach(GrowthSnapshot.Unpack(GrowthSnapshot.Pack(fat)),.25f);
        Same(c.mass,mass,"Вес после восстановления");
        Same(c.inertia,inertia,"Инерция после восстановления");
        Same(Push(c),push,"Толчок после восстановления");
        Same(c.speed,speed,"Темп после восстановления");
        c.anatomy.Sever(32,true);c.Attach(c.anatomy,.25f);
        Check(c.mass<mass && c.speed>speed,"отделение нароста");
        var fast=Grow(basis,"Fast",1);
        c.Attach(fast,.25f);
        Check(c.speed>c.profile.speed,"усиление ноги");
        float running=c.speed;
        fast.nodes[32].injury=1;c.RefreshEffects(.25f);
        Check(c.speed<running,"потеря функции ноги");
        c.Attach(Grow(basis,"Fast",4),.25f);
        Check(c.speed<=c.profile.speed && c.attackDelay<CreatureProfile.Period,"быстрое сокращение на руке");
        var muscle=Grow(basis,"Muscle",4);
        c.Attach(muscle,.25f);
        Check(c.force>c.profile.force,"усиление руки");
        Same(ContactDamage(c),c.force,"Множитель силы применяется один раз");
        Debug.Log($"PASS Body stats · M2 · fat {mass:F5} / {speed:F5} m/s · fast {running:F5} m/s · arm {c.force:F3}");

        var lib=ScriptableObject.CreateInstance<MaterialLibrary>();
        var sample=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            lib.FillDefaults();
            CheckGiantLaunch(lib,source,launch);
            var names=lib.materials.Select(m=>m.name).ToArray();
            var old=lib.ExportJson().Replace("\"bodyMaterials\"","\"ignored\"");
            var edit=BodyMaterials.All.First(k=>k.first==GrowthBody.Fat).initial.Copy();
            edit.density=4;edit.strength=7;edit.blood=3;edit.recolor=true;edit.color=Color.green;
            lib.bodyMaterials.Add(edit);
            var json=lib.ExportJson();
            lib.ImportJson(json);
            var values=lib.BodySnapshot();
            var cell=values.Get(GrowthBody.Fat,true);
            Check(cell.mass==4000 && cell.strength==7 && cell.blood==3 && cell.recolor &&
                values.Get(1,false).blood==0 && values.Get(1,true).blood==1,"JSON и палитры");
            Check(lib.materials.Select(m=>m.name).SequenceEqual(names),"ID мира");
            values.Apply(sample.library,true);
            var weighted=Grow(new GrowthBody(sample),"Fat",14);
            Check(weighted.MassRatio>fat.MassRatio,$"плотность жира · {weighted.MassRatio} / {fat.MassRatio}");
            Check(sample.library.materials[84].color==Color.green &&
                source.library.materials[84].color!=Color.green,"изоляция окраски");
            var restored=GrowthSnapshot.Unpack(GrowthSnapshot.Pack(weighted),values);
            Same(restored.MassRatio,weighted.MassRatio,"Плотность после загрузки");
            var model=weighted.Materialize(sample);
            try
            {
                var scars=new BodyScars();
                var grid=TissueBody.Create(model,true,scars,growth:weighted);
                var voxel=weighted.blocks.First(b=>b.partId==32 && b.materialId==GrowthBody.Fat);
                var p=Vector3Int.RoundToInt(voxel.min*16);
                Check(grid.Cut(32,p) && !grid.Cut(32,p) && grid.BloodTenths==3 &&
                    grid.parts[32].removedMass==4000,"потеря ткани и кровь");
                Check(grid.MassRatio(weighted)<weighted.MassRatio,"масса раненого");
                var again=TissueBody.Create(model,true,scars,growth:weighted);
                Same(again.MassRatio(weighted),grid.MassRatio(weighted),"Вес после загрузки раны");
                var large=weighted.Copy();
                large.scale*=4;
                var wounded=TissueBody.Create(model,true,scars,growth:large);
                var fx=GrowthEffects.Read(large,GrowthMotor.Assess(large,tissue:wounded),.25f,false,true,wounded);
                Same(fx.mass,64*grid.MassRatio(weighted),"Масса раненого гиганта после загрузки");
                Check(again.BloodTenths==0,"загрузка без повторной крови");
            }
            finally{ResidentModel.Release(model);}
            lib.bodyMaterials[0].density=0;
            var broken=lib.ExportJson();
            lib.ImportJson(json);
            var original=lib.materials;
            try{lib.ImportJson(broken);Check(false,"принята нулевая плотность");}
            catch(FormatException){Check(lib.materials==original && lib.bodyMaterials[0].density==4,"частичная загрузка");}
            lib.ImportJson(old);
            Check(lib.bodyMaterials.Count==0 && lib.BodySnapshot().Get(84,true).mass==900,"старый JSON");
            Debug.Log($"PASS Body materials · {BodyMaterials.All.Length} groups · custom fat {weighted.MassRatio:F5}");
        }
        finally{ResidentModel.Release(sample);ResidentModel.Free(lib);}
    }

    static void CheckGiantLaunch(MaterialLibrary library,BlockModel source,Vector3 launch)
    {
        var registry=new MaterialRegistry();
        registry.Build(library,60);
        byte stone=(byte)library.materials.FindIndex(m=>m.name=="Stone");
        var env=new TestFixture(registry,777,stone,3,6,60).Make(32,32,64);
        env.ops.previewOnly=true;
        for(int x=0;x<32;x++)
        for(int z=0;z<64;z++)env.ops.Create(env.w.Idx(x,3,z),stone);
        var body=new PlayerController(env.w,registry,source,.25f,cameraTarget:true);
        try
        {
            var start=new Vector3(4,1,3);
            body.Visual.position=body.pos=start;
            const float dt=1/60f;
            body.Step(dt,0,.25f,0,0,false);
            body.life.Hit(new ActorHit(1,DamageType.Physical,"Удар гиганта",body.Bounds.center,launch));
            float peak=0;
            for(int i=0;i<75;i++)
            {
                body.Step(dt,0,.25f,0,0,false);
                peak=Mathf.Max(peak,body.pos.y-start.y);
            }
            float shift=body.pos.z-start.z;
            if(peak<.8f || peak>1.5f || shift<2 || !body.Grounded || body.life.HP!=99)
                throw new InvalidOperationException($"Подброс игрока · высота {peak}, путь {shift}, здоровье {body.life.HP}");
            Debug.Log($"PASS Giant launch · height {peak:F2}, distance {shift:F2}");
        }
        finally{body.Dispose();}
    }
}
#endif
