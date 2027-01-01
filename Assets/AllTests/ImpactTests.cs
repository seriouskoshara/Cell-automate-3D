using System.Text;
using UnityEngine;
using Joint=ResidentLimbs.Joint;

internal static class ImpactTests
{
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new System.Exception("Попадание • "+reason);
    }

    static void CheckDynamics(TestFixture fixture,BlockModel model,StringBuilder log)
    {
        const float vs=.25f;
        var env=fixture.Make(64,32,64);
        env.ops.previewOnly=true;
        var w=env.w;
        for(int x=0;x<64;x++)
        for(int z=0;z<64;z++)
            env.ops.Create(w.Idx(x,3,z),fixture.idStone);
        var start=new Vector3(8,1,8);
        var body=new PlayerController(w,fixture.reg,model,vs,vitals:new VitalSettings{maxHP=500});
        var combat=new ActorCombat(w,env.ops,fixture.reg,vs,body,model,new VitalSettings());
        var round=Shooter.ResidentRound;
        float Shot(float speed,float mass,bool brace=false,GunRound[] rounds=null,float damage=100)
        {
            body.life.Reset();body.life.braced=brace;body.life.bodyMass=mass;
            foreach(var pellet in rounds??new[]{round})combat.Projectile(body.Bounds.center/vs,Vector3.right*speed,pellet,
                fixture.idStone,0,contact:(body,mass));
            Check(body.life.Last.FromShot && Mathf.Abs(body.life.HP-(500-damage))<.001f,"ось и суммарный урон заряда");
            return body.life.impulse.x;
        }
        try
        {
            body.Visual.position=body.pos=start;
            body.Actor.WeaponHidden=true;
            body.Step(.025f,0,vs,0,0,false);
            float normal=Shot(160,1);
            Check(normal>1.9f && normal<2.1f && Shot(20,1)==0 && Shot(160,4)==0 &&
                Shot(160,1,brace:true)<normal*.55f && Shot(260,1)>normal,"порог, скорость, масса и упор");
            Check(Mathf.Abs(Shot(320,2)-normal)<.001f && Shot(960,1)<=8.5f,"масса цели один раз и предел отброса");
            Check(Shot(160,64)==0 && Mathf.Abs(body.life.Last.impulse.x-2.4f/64)<.00001f,
                "двойной гигантизм · импульс до сопротивления опоры");
            var program=new ShotProgram();
            program.Begin(round,null,0,true);
            program.Apply(new GunStep(GunOp.Damage,2));
            Check(Mathf.Abs(Shot(160,1,rounds:program.Snapshot(),damage:200)-normal)<.001f,"урон не умножает толчок");
            program.Apply(new GunStep(GunOp.Split,8));
            Check(program.Count==8 && Mathf.Abs(Shot(160,1,rounds:program.Snapshot(),damage:200)-normal)<.001f,
                "восемь долей передают импульс целого заряда");
            program.Apply(new GunStep(GunOp.Merge));
            Check(program.Count==1 && Mathf.Abs(program.First.Mass-1)<.001f,"масса после слияния");
            var buck=round;buck.payload=GunCard.Buckshot;buck.impulse=1;
            program.Begin(buck,null,0,true);
            program.Barrel(null,0);
            Check(program.Count==Shotgun.Pellets &&
                Mathf.Abs(Shot(160,1,rounds:program.Snapshot(),damage:100*Shotgun.BuckshotImpact)-normal)<.001f,
                "бонус урона картечи не умножает толчок");
            for(int i=0;i<24;i++)body.Step(1/60f,0,vs,0,0,false);
            float distance=body.pos.x-start.x;
            Check(distance>.28f && distance<.32f && body.pos.z==start.z,"отброс живой цели на уровне");
            log.AppendLine($"PASS Выстрел 160 кл/с, скорость цели {normal:F3} м/с, смещение за 0,4 с {distance:F3} м");
            body.life.Reset();body.life.bodyMass=4;
            combat.Blast((body.Bounds.center-Vector3.right*.05f)/vs,4,10);
            Check(Mathf.Abs(body.life.impulse.x-2)<.001f,"масса при взрыве");
            body.life.bodyMass=1;
            body.life.Reset();
            var center=body.Bounds.center;
            foreach(float sign in new[]{-1f,1f})
                combat.Projectile((center+Vector3.forward*(sign*.24f))/vs,Vector3.right*(160*sign),
                    round,fixture.idStone,0,contact:(body,1));
            Check(body.life.impulse.sqrMagnitude<.00001f && body.life.AngularImpulse(center,3).y>.25f,
                "встречные попадания сохраняют момент без поступательного толчка");
            log.AppendLine("PASS Энергия попадания, опора, масса, дробь и перемещение живой цели");
        }
        finally{body.Dispose();}

        PlayerController Make()
        {
            var b=new PlayerController(w,fixture.reg,model,vs);
            b.Visual.position=b.pos=start;
            b.Actor.WeaponHidden=true;
            b.Actor.PrepareRig(.1f,Vector3.zero,true,false,0,null);
            b.Actor.Advance(.1f);
            return b;
        }
        Vector3 Simulate(int fps,bool reload,float side)
        {
            var b=Make();
            try
            {
                var axis=new Vector3(1,.17f,.63f).normalized;
                var point=b.Bounds.center+Vector3.forward*side;
                b.life.Hit(new ActorHit(200,DamageType.Physical,"Стенд",point,axis*6));
                var fall=new FallenBody(b,vs);
                var elbow=b.Actor.Joint(10);
                var initial=elbow.localRotation;
                for(int i=0;i<fps;i++)
                {
                    if(i==fps/2 && reload)
                    {
                        var hand=b.Actor.Joint(12).position;
                        var head=b.Actor.Joint(5).rotation;
                        fall.Unload();b=Make();fall.Attach(b);
                        Check((b.Actor.Joint(12).position-hand).magnitude<.001f &&
                            Quaternion.Angle(head,b.Actor.Joint(5).rotation)<.1f,"возврат позы при выгрузке");
                        elbow=b.Actor.Joint(10);
                    }
                    fall.Step(1f/fps);
                }
                Check(Quaternion.Angle(initial,elbow.localRotation)>2,"свободный локоть не двигался");
                var result=b.Actor.Joint(5).position;
                Check(result.x>start.x && result.z>start.z && result.y<start.y+1.6f,
                    "диагональная траектория "+result);
                return result;
            }
            finally{b.Dispose();}
        }
        var left=Simulate(30,false,-.32f);
        Check(Vector3.Distance(left,Simulate(120,true,-.32f))<.003f,"независимость падения от FPS и выгрузки");
        Check(Vector3.Distance(left,Simulate(60,false,.32f))>.09f,"момент от точки контакта");
        log.AppendLine("PASS Диагональный удар с разными плечами, свободный сустав, выгрузка и 30/60/120 кадров/с");

        var airborne=Make();
        try
        {
            airborne.pos+=Vector3.up*2;
            var dive=new Vector3(3,-2,4);
            Check(airborne.Fly(airborne.pos+dive/30,vs,1/30f),"выход в пикирование");
            airborne.life.Hit(new ActorHit(200,DamageType.Physical,"Стенд",airborne.Bounds.center,Vector3.left));
            var fall=new FallenBody(airborne,vs);
            var at=fall.Center;
            fall.Step(1/30f);
            var speed=(fall.Center-at)*30;
            Check(Mathf.Abs(speed.x-2)<.01f && Mathf.Abs(speed.z-4)<.01f && speed.y<dive.y,
                "смерть в полёте сохраняет пикирование и импульс");
        }
        finally{airborne.Dispose();}

        for(int y=4;y<24;y++)
        for(int z=0;z<64;z++)env.ops.Create(w.Idx(40,y,z),fixture.idStone);
        var target=Make();
        try
        {
            target.life.Hit(new ActorHit(200,DamageType.Physical,"Стенд",target.Bounds.center,Vector3.right*17));
            var fall=new FallenBody(target,vs);
            for(int i=0;i<240 && !fall.Sleeping;i++)
            {
                fall.Step(1/60f);
                foreach(var s in target.Actor.Surfaces.Values)
                {
                    var box=s.sharedMesh.bounds;
                    var m=s.transform.localToWorldMatrix;
                    var e=box.extents;
                    float x=m.MultiplyPoint3x4(box.center).x+Mathf.Abs(m.m00)*e.x+
                        Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z;
                    Check(x<40*vs+.02f,$"проход сквозь стену, кадр {i}, x={x}");
                }
            }
            Check(fall.Sleeping && fall.Resting,"нет покоя у стены");
            float before=fall.Center.y;
            for(int x=0;x<40;x++)
            for(int z=0;z<64;z++)env.ops.Clear(w.Idx(x,3,z));
            for(int i=0;i<90;i++)fall.Step(1/60f);
            Check(fall.Center.y<before-.52f,"нет падения при сносе опоры");
            log.AppendLine("PASS Тонкая стена, переход в покой и пробуждение при разрушении пола");
        }
        finally{target.Dispose();}
    }

    internal static void Run(TestFixture fixture,MaterialLibrary library,StringBuilder log)
    {
        const float vs=.25f;
        var env=fixture.Make(64,32,64);
        env.ops.previewOnly=true;
        var w=env.w;
        byte blood=fixture.reg.blood;
        Check(blood!=0 && env.ops.IsLiquid(blood),"Blood в реестре жидкостей");
        for(int x=0;x<64;x++)
        for(int z=0;z<64;z++)
        {
            env.ops.Create(w.Idx(x,0,z),fixture.idStone);
            env.ops.Create(w.Idx(x,3,z),fixture.idStone);
        }
        var fp=new FreeParticles(w,env.ops,fixture.reg,100){removalPercent=100,returnDebrisToWorld=false};
        fp.SetLibrary(library);
        var fx=new Projectiles(w,fixture.reg,fp,env.ops,library);
        var model=BlockModelExample.Create(library);
        var body=new PlayerController(env.w,fixture.reg,model,vs,cameraTarget:true);
        var actor=body.Actor;
        var start=new Vector3(8,4*vs,8);
        void Reset()
        {
            fx.Clear();
            fp.Clear();
            fp.ResetStats();
            for(int i=0;i<w.Length;i++)if(env.ops.IsLiquid(w.g[i]))env.ops.Clear(i);
            env.ops.ResetCounters();
        }
        void Balance(float expected,string stage)
        {
            var actual=fixture.LiquidMass(env)+fp.InFlightMass();
            Check(Mathf.Abs(actual-expected)<.0001f && Mathf.Abs(env.ops.createdMass-expected)<.0001f &&
                fp.lostCount==0,$"{stage}, в мире и полёте {actual}, создано {env.ops.createdMass}, ожидалось {expected}");
        }
        void Hit(int id,float loss,Vector3 force)
        {
            var surface=actor.Surfaces[id];
            var p=surface.transform.TransformPoint(surface.sharedMesh.bounds.center);
            body.life.Hit(new ActorHit(loss,DamageType.Physical,"Стенд",p,force));
            Check(body.ImpactPart==id,"часть "+id);
        }
        try
        {
            CheckDynamics(fixture,model,log);
            body.Visual.position=body.pos=start;
            actor.WeaponHidden=true;
            actor.PrepareRig(.25f,Vector3.zero,true,false,0,null);
            actor.Advance(.2f);
            var left=actor.Joint(10);
            var right=actor.Joint(11);
            var feet=actor.Joint(8);
            var rest=feet.position;
            Hit(10,26,Vector3.right*3);
            actor.Advance(.0625f);
            Check(Quaternion.Angle(left.localRotation,right.localRotation)>14,"разная отдача рук");
            var pose=left.rotation;
            actor.Advance(0);
            Check(Quaternion.Angle(pose,left.rotation)<.1f,"пауза");
            actor.Advance(.55f);
            Check(Quaternion.Angle(left.localRotation,right.localRotation)<.1f,"возврат рук");
            Hit(7,22,Vector3.back*3);
            actor.Advance(.14f);
            Check(actor.BodyDrop<-.35f && (feet.position-rest).magnitude<.01f,"просадка и опорная стопа");
            log.AppendLine("PASS Попадания в предплечье и колено, пауза и восстановление");

            var b=fx.blood;
            b.impact=0;
            fx.Blood(start/vs,Vector3.forward,40,false);
            Check(fp.count==0,"выключенные брызги");
            b.fatal=2;
            b.splashVolume=.125f;
            fx.Blood(start/vs+Vector3.up*6,Vector3.forward,40,true);
            Check(fp.count==34 && fp.Substance(0)==blood,"множитель смертельного попадания");
            Balance(34*b.splashVolume,"вылет");
            fp.Step(.02f);
            for(int i=0;i<fp.count;i++)
                Check(Vector3.Dot((fp.Position(i)-start/vs-Vector3.up*6).normalized,Vector3.forward)>.95f,
                    "капля отклонилась от направления выстрела");
            fx.Clear();
            for(int i=0;i<60;i++)fp.Step(1f/30);
            Check(fp.count==0 && fixture.CountId(env,blood)>1,"брызги на поверхности");
            Balance(34*b.splashVolume,"посадка при удалении обломков");
            log.AppendLine("PASS Объём брызг в полёте и в мире при удалении 100% обломков");

            Reset();
            var origin=new Vector3(12.5f,10.8f,12.5f);
            foreach(var axis in new[]{new Vector3(-1,.3f,.6f).normalized,Vector3.down,Vector3.up})
            {
                var life=new ActorLife();
                ActorCombat.HitByRound(life,fixture.reg.surfaces,Shooter.ResidentRound,fixture.idStone,0,origin*vs,axis*3);
                Check(life.Last.FromShot && Vector3.Dot(life.Last.WoundAxis,axis)>.999f,"ось попадания по персонажу");
                fx.Blood(origin,life.Last.WoundAxis,life.LastLoss,life.Dead);
                fp.Step(.02f);
                Check(fp.count>0,"нет капель от пули");
                for(int i=0;i<fp.count;i++)
                    Check(Vector3.Dot((fp.Position(i)-origin).normalized,axis)>.95f,"брызги летят вбок или назад");
                Reset();
            }
            int wall=w.Idx(16,10,12), edge=w.Idx(15,10,12);
            env.ops.Create(wall,fixture.idStone);
            float resistance=fp.Resistance(wall);
            int behind=w.Idx(17,10,12);
            env.ops.Create(behind,fixture.idStone);
            b.impact=1;
            fx.Blood(origin,Vector3.right,40,false);
            Check(w.stains.marks[wall]==0,"след появился до прилёта крови");
            for(int i=0;i<16;i++)fp.Step(.01f);
            Check(w.stains.marks[wall]!=0 && w.stains.marks[behind]==0 && w.g[edge]==blood,"удар крови о первую стену");
            Balance(7*b.splashVolume,"направленное попадание");
            log.AppendLine("PASS Полёт капель по оси выстрела, попадание в стену после пролёта");
            Reset();
            env.ops.Create(wall,fixture.idStone);
            fp.SprayBlood(new Vector3(12.5f,10.5f,12.5f),Vector3.right);
            Check(w.stains.marks[wall]!=0 && w.stains.marks[behind]==0 && fp.count==0,"взвесь сквозь стену");
            Balance(0,"след без физического объёма");
            env.ops.Clear(behind);
            env.ops.Create(wall,fixture.idStone);
            Check(fp.ReleaseBlood(new Vector3(15.7f,10.5f,12.5f),Vector3.right*14,.125f),"капля перед стеной");
            fp.Step(.04f);
            uint mark=w.stains.marks[wall];
            Check((byte)(mark>>8)==blood && ((mark>>16)&63)==2 && w.g[wall]==fixture.idStone &&
                fp.Resistance(wall)==resistance && w.g[edge]==blood,"кровь только на ближней грани стены");
            Balance(.125f,"окрашивание на стыке чанков");
            env.ops.Clear(edge);
            Check(w.stains.marks[wall]==mark,"исчезновение пятна вместе с жидкостью");
            env.ops.Clear(wall);
            env.ops.Create(wall,fixture.idStone);
            Check(w.stains.marks[wall]==0,"след на заново построенной стене");
            var styles=fixture.reg.stainStyles;
            byte waterId=fixture.idWater;
            var saved=styles[waterId];
            try
            {
                var def=new MatDef { name="Water",kind=MatKind.Liquid };
                styles[waterId]=new StainStyle(def);
                w.stains.Splash(wall,waterId,0,20,origin);
                w.stains.Recede(edge,waterId);
                Check(w.stains.marks[wall]==0,"у воды по умолчанию нет следов");
                def.stainMode=StainMode.Wet;
                def.wetness=.4f;
                styles[waterId]=new StainStyle(def);
                env.ops.Create(edge,waterId,.25f);
                for(int j=0;j<20;j++)env.sim.Step();
                uint wet=w.stains.marks[wall];
                Check(w.g[edge]==0 && (byte)(wet>>8)==waterId &&
                    Mathf.Abs(fixture.LiquidMass(env)-.25f)<.0001f,"стекающая вода оставляет только мокрость");
                var wear=new Vector4(.2f,1,0,0);
                styles[waterId].Encode(ref wear,wet);
                Check(wear.y==-(102*256+255) && ((int)wear.x&255)==51,"мокрость, сколы и копоть");
                def.stainMode=StainMode.Custom;
                def.stainColor=Color.green;
                wear=default;
                new StainStyle(def).Encode(ref wear,wet);
                Check(wear.y==31<<13 && def.color==Color.white,"свой цвет следа и цвет жидкости");
                def.stainMode=StainMode.Off;
                wear=default;
                new StainStyle(def).Encode(ref wear,wet);
                Check(wear==default,"выключение уже нанесённого следа");
            }
            finally { styles[waterId]=saved; }
            env.ops.Clear(wall);
            log.AppendLine("PASS Следы крови и воды на стыке чанков, масса, прочность, замена стены");

            Reset();
            b.sever=b.fatal=0;
            b.woundRate=20;
            b.limbRate=0;
            b.dripVolume=.0625f;
            b.woundSeconds=1;
            fx.ThrowLimb(actor,Joint.LeftElbow,Vector3.right,vs);
            ResidentLimbs.Hide(actor,ResidentLimbs.Mask(Joint.LeftElbow));
            Check(fx.limbCount==1 && fp.count==0,"отрыв без начальных брызг");
            for(int i=0;i<60;i++){fx.StepDebris(1f/30);fp.Step(1f/30);}
            Balance(12*b.dripVolume,"расход из раны за секунду");
            Reset();
            b.limbRate=20;
            b.woundRate=0;
            fx.ThrowLimb(actor,Joint.RightElbow,Vector3.left,vs);
            for(int i=0;i<240;i++){fx.StepDebris(1f/120);fp.Step(1f/120);}
            Balance(12*b.dripVolume,"потерянная конечность");
            Reset();
            log.AppendLine("PASS Расход жидкости из раны и с отделённой части при 30 и 120 кадрах/с");

            b.corpseRate=0;
            b.poolVolume=4.125f;
            b.corpseSeconds=3;
            body.life.impulse=default;
            Hit(14,150,Vector3.right*5);
            var head=actor.Joint(5);
            var before=head.position;
            var fall=new FallenBody(body,vs,effects:fx);
            Check((head.position-before).magnitude<.001f,"продолжение позы");
            void Step()
            {
                fall.Step(.05f);
                fx.StepDebris(.05f);
                fp.Step(.05f);
                env.sim.Step();
            }
            for(int i=0;i<22;i++)Step();
            Check(fall.Center.x>start.x+1 && head.position.x>start.x+2 &&
                head.position.y<before.y-1 && fall.Center.y<start.y+1,
                $"падение по импульсу, центр {fall.Center}, голова {head.position}");
            float initial=env.ops.createdMass;
            for(int i=0;i<80;i++)Step();
            Check(initial>0 && initial<env.ops.createdMass && fp.count==0 &&
                fixture.CountId(env,blood)>5,"рост и растекание лужи у тела");
            Balance(b.poolVolume,"полный объём из лежащего тела");
            b.enabled=false;
            for(int x=0;x<64;x++)
            for(int z=0;z<64;z++)env.ops.Clear(w.Idx(x,3,z));
            for(int i=0;i<20;i++)Step();
            float lower=0;
            for(int x=0;x<64;x++)
            for(int z=0;z<64;z++)lower+=w.Mixture(w.Idx(x,1,z)).Amount(blood);
            Check(lower>3,"сток на нижний этаж, объём "+lower);
            Balance(b.poolVolume,"снос пола и выключение источников");
            log.AppendLine("PASS Падение из текущей позы, рост лужи, сток после сноса пола без потери объёма");

            Reset();
            b.enabled=true;
            b.poolVolume=0;
            b.corpseRate=24;
            fx.BleedAfterDeath(body,fall,vs);
            fx.StepDebris(.1f);
            Balance(2*b.dripVolume,"капли после смерти без дополнительного потока");
            b.enabled=false;
            for(int i=0;i<20;i++){fx.StepDebris(.05f);fp.Step(.05f,onlyBlood:true);}
            Balance(2*b.dripVolume,"остановка кровотечения");
            Check(fp.count==0,"приземление капель на экране смерти");
            Reset();
            b.enabled=true;
            b.corpseRate=1;
            b.corpseSeconds=.5f;
            fx.BleedAfterDeath(body,fall,vs);
            for(int i=0;i<20;i++)Step();
            Balance(.3f*b.dripVolume,"неполная последняя капля");
            b.enabled=false;
            Reset();
            int water=w.Idx(15,1,16);
            env.ops.Create(water,fixture.idWater,.5f);
            w.chunkSleep[w.ChunkOf(water)]=true;
            var p=new Vector3(15.5f,1.5f,16.5f);
            Check(fp.ReleaseBlood(p+Vector3.up*3,Vector3.down,.125f),"капля над водой");
            for(int i=0;i<20;i++)fp.Step(.05f);
            Check(!w.chunkSleep[w.ChunkOf(water)] && w.IsMixed(water) && w.Mixture(water).Amount(blood)==.125f,
                "попадание в воду и пробуждение чанка");
            Check(fp.ReleaseBlood(p,default,.25f) && w.Mixture(water).Amount(fixture.idWater)==.5f &&
                w.Mixture(water).Amount(blood)==.375f && fp.count==0,"рана под водой");
            for(int i=0;i<12;i++)env.sim.Step();
            float red=0;
            for(int i=0;i<w.Length;i++)if(env.ops.IsLiquid(w.g[i]))red+=w.Mixture(i).Amount(blood);
            Check(Mathf.Abs(red-.375f)<.0001f && Mathf.Abs(fixture.LiquidMass(env)-.875f)<.0001f,"состав после течения");
            log.AppendLine("PASS Источник в воде, смешивание, пробуждение чанка и сохранение обеих долей");
            Reset();
            byte grass=(byte)library.materials.FindIndex(m=>m.name=="Grass");
            env.ops.Create(water,grass);
            Check(fp.ReleaseBlood(p+Vector3.up*3,Vector3.down,.0625f),"попадание в траву");
            for(int i=0;i<20;i++)fp.Step(.05f);
            Check(w.g[water]==grass && w.g[w.Idx(15,2,16)]==blood,"посадка над травой");
            Balance(.0625f,"трава");
            Reset();
            for(int i=0;i<fp.cap;i++)
                Check(fp.TryAddTrail(p+Vector3.up*5,fixture.idSand),"заполнение пула");
            Check(fp.ReleaseBlood(p+Vector3.up*2,Vector3.down,.25f) && fp.count==fp.cap &&
                w.g[w.Idx(15,3,16)]==blood,"выпуск в сетку при нехватке частиц");
            Balance(.25f,"заполненный пул");
            log.AppendLine("PASS Объём на траве и при заполненном пуле частиц");
            Reset();

            var hero=new PlayerController(env.w,fixture.reg,model,vs,cameraTarget:true);
            try
            {
                hero.Respawn(vs);
                hero.PrepareRig(.05f,vs);
                hero.Actor.Advance(.05f);
                hero.life.Hit(new ActorHit(100,DamageType.Physical,"Стенд",hero.Bounds.center,Vector3.back*4));
                for(int i=0;i<60;i++)hero.StepDeath(1f/60,vs,fx);
                var neck=hero.Actor.Joint(model.rig.head).position;
                Check(neck.z<hero.pos.z-1 && neck.y<hero.pos.y+hero.StandingHeight*.5f &&
                    hero.Actor.WeaponHidden && fp.count==0,"гибель героя, голова "+neck);
                hero.Respawn(vs);
                hero.Step(1f/30,0,vs,0,1,false);
                hero.PrepareRig(1f/30,vs);
                hero.Actor.Advance(1f/30);
                Check(hero.Visual.up.y>.999f && hero.Actor.Running && !hero.life.Dead,"возврат героя");
                log.AppendLine("PASS Завершение падения героя, возврат на старт и возобновление ходьбы");
            }
            finally {hero.Dispose();}
        }
        finally
        {
            fx.Dispose();
            fp.Dispose();
            body.Dispose();
            Object.Destroy(model.attachments[0].mounted);
            Object.Destroy(model);
        }
    }
}
