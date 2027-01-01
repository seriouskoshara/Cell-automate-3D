using System;
using System.Text;
using UnityEngine;

public static class ActorTests
{
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception("Персонаж • "+name);
    }

    static void CheckKnockback(TestFixture fix)
    {
        const float vs=.25f;
        var e=fix.Make(32,32,32);
        for(int z=0;z<32;z++)
        for(int x=0;x<32;x++) e.ops.Create(e.w.Idx(x,0,z),fix.idStone);
        var start=new Vector3(3.125f,vs,3.125f);
        PlayerController Target(Vector3 push)
        {
            var p=PlayerController.Stationary(e.w,fix.reg,start);
            p.Step(.01f,0,vs,0,0,false);
            p.life.bodyPush=p.life.impulse=push;
            return p;
        }
        var force=new Vector3(10,0,3);
        var open=Target(force);
        open.Step(.05f,0,vs,0,0,false);
        Check(open.pos.x>start.x+.25f && open.life.HitVersion==0 && open.life.bodyPush==open.life.impulse,
            "свободный полёт после толчка");
        for(int z=8;z<18;z++)e.ops.Create(e.w.Idx(16,1,z),fix.idStone);
        var stair=Target(force);
        stair.Step(.05f,0,vs,0,0,false);
        Check(stair.pos.y>start.y && stair.life.HitVersion==0,"ступенька не стена");
        for(int z=8;z<18;z++)
        for(int y=2;y<16;y++) e.ops.Create(e.w.Idx(16,y,z),fix.idStone);
        var wall=Target(force);
        wall.Step(.05f,0,vs,0,0,false);
        var life=wall.life;
        Check(wall.pos.x>start.x && life.HitVersion==1 && life.Last.type==DamageType.Physical &&
            life.Last.point.x==4 && life.Last.impulse==default && life.HP<life.Max &&
            life.impulse.x==0 && life.bodyPush.x==0 && life.impulse.z>0 && life.bodyPush.z==life.impulse.z,
            "удар о стену на промежуточном подшаге, скольжение вдоль стены");
        wall.walkSpeed=10;
        for(int i=0;i<5;i++)wall.Step(.05f,0,vs,1,0,false);
        Check(life.HitVersion==1,"повторного урона при беге в стену нет");
        var supported=Target(Vector3.down*14);
        supported.Step(.05f,0,vs,0,0,false);
        Check(supported.life.HitVersion==0,"передача толчка на опору без второго падения");
        var falling=PlayerController.Stationary(e.w,fix.reg,start+Vector3.up*.4f);
        falling.life.bodyPush=falling.life.impulse=Vector3.down*14;
        falling.Step(.05f,0,vs,0,0,false);
        Check(falling.life.HitVersion==1 && falling.life.bodyPush.y==0 &&
            Mathf.Approximately(falling.life.Last.amount,.3f*(14*14-16)),"удар о пол без повторного урона от падения");
    }

#if UNITY_EDITOR
    static void CheckGiantStrike(TestFixture fix)
    {
        const float cell=.25f;
        var env=fix.Make(64,64,64);
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        BlockModel model=null;
        PlayerController b=null,foe=null;
        try
        {
            var giant=new GrowthBody(source);
            int cycle=0;
            foreach(string program in new[]{"Giant","Giant","LashArms"})
            {
                var e=GrowthEvent.Signal(program,777,1,++cycle,0,14,GrowthError.None);
                e.control=100;
                giant=GrowthRun.Apply(giant,e);
            }
            var c=VillagePopulation.TestMotorActor(new Vector3(8,1,6));
            c.Attach(giant,cell);
            model=giant.Materialize(source);
            b=c.body=new PlayerController(env.w,fix.reg,model,cell*giant.scale,persistentLife:c.life,fitPlayer:false);
            b.Actor.growthBody=giant;b.Actor.growthMotor=c.motor;
            b.pos=b.Visual.position=c.position;
            b.radius=3*Mathf.Lerp(1,1.6f,Vector3.Cross(c.motor.normal,Vector3.up).magnitude);
            b.height=c.motor.Height*b.Actor.ModelUnit;
            foe=c.target=PlayerController.Stationary(env.w,fix.reg,c.position+Vector3.forward*(b.radius+.7f));
            foe.height=3;foe.radius=.6f;
            Check(VillagePopulation.AimLow(c,foe,cell,out var aim) && aim.HasValue && c.motor.attacker==13,
                "гигант не выбрал свободную кисть");
            Vector3 point=aim.Value;
            Check(b.StrikePath(point,cell),"нет пути для низкого удара");
            float cooldown=0;
            bool Strike(float dt)=>b.Strike(dt,foe,true,ref cooldown,1,.28f,attacker:c.motor.attacker,aim:aim);
            Check(!Strike(.01f) && b.WindingUp && b.StrikePoint==point,"фиксация цели");
            c.resident=new VillagePopulation.Resident{settings=new VillageCatalog()};
            c.drive=Vector3.forward*2;
            var braking=VillagePopulation.ResidentMotion(c,Vector3.forward,2,.02f);
            Check(braking.z>0 && braking.z<1,"замах должен гасить скорость гиганта постепенно");
            b.PrepareRig(.01f,cell);
            Check(Strike(.28f) && b.Actor.StrikeTouches(point,foe.Bounds,.125f),"рука гиганта не достигла игрока");
            foe.pos+=Vector3.right*3;
            Check(!b.Actor.StrikeTouches(point,foe.Bounds,.125f),"рука догнала ушедшую в сторону цель");
            var wall=Vector3Int.FloorToInt(new Vector3(point.x,point.y,point.z-1)/cell);
            env.ops.Create(env.w.Idx(wall.x,wall.y,wall.z),fix.idStone);
            Check(!b.StrikePath(point,cell),"низкий удар прошёл сквозь стену");
            b.BreakStrike();
            Check(!b.StrikePoint.HasValue,"после отмены осталась старая точка удара");
        }
        finally
        {
            b?.Dispose();foe?.Dispose();
            if(model)ResidentModel.Release(model);
            ResidentModel.Release(source);
        }
    }
#endif

    static void CheckWindow(TestFixture fix,byte smoke)
    {
        var env=fix.Make(64,32,64);
        var w=env.w;
        w.SetWindow(0,0);
        w.panes=new WindowPanes(w,new[]{new BoundsInt(13,3,14,5,6,1),new BoundsInt(19,3,14,5,6,1),
            new BoundsInt(35,3,14,5,6,1)});
        w.panes.Refresh();
        int source=w.Idx(15,4,13), window=w.Idx(15,4,14);
        env.ops.Create(source,smoke);
        env.ops.Create(w.Idx(15,5,13),fix.idStone);
        env.ops.Create(w.Idx(15,4,12),fix.idStone);
        env.ops.Create(w.Idx(14,4,13),fix.idStone);
        env.ops.Create(w.Idx(16,4,13),fix.idStone);
        var gas=new GasSystem(env.ctx);
        void Flow()
        {
            for(int i=0;i<128 && w.g[source]==smoke;i++) gas.Step(15,4,13,source,smoke);
        }
        Flow();
        Check(w.g[source]==smoke && w.g[window]==0,"Целый лист удерживает дым");
        int Revision(int x) => w.panes.Revision(w.ChunkOf(w.Idx(x,4,14)));
        int left=Revision(13),right=Revision(17),far=Revision(35);
        w.panes.Break(w.panes.At(window),null,default);
        Check(Revision(13)>left && Revision(17)>right && Revision(35)==far && Revision(51)==0,
            "Пересчёт коллайдеров только в двух чанках разбитого листа");
        Flow();
        Check(w.g[window]==smoke,"Дым проходит через разбитое окно");
        w.SetWindow(4,0);
        w.panes.Refresh();
        Check(w.panes.active.Count==0 && !w.PaneAt(w.Idx(83,4,14)),"Выгрузка листов из кольца");
        w.SetWindow(0,0);
        w.panes.Refresh();
        Check(!w.PaneAt(window) && w.PaneAt(w.Idx(19,4,14)),"Состояние листов после возврата");
    }

    static void CheckWeapon(TestFixture fix,MaterialLibrary lib,BlockModel model)
    {
        const float vs=.25f, dt=1f/60;
        var e=fix.Make(48,32,48);
        var p=new PlayerController(e.w,fix.reg,model,vs,cameraTarget:true) {pos=new Vector3(24,0,20)*vs};
        var particles=new FreeParticles(e.w,e.ops,fix.reg,128);
        var gun=new Shooter(e.w,fix.reg,particles,p,null,e.ops,lib) { active=true };
        try
        {
            particles.SetLibrary(lib);
            gun.BindWeapon();
            var mount=new WeaponMount(p.Actor);
            Vector3 start=(p.pos+Vector3.up*(p.height*.7f))/vs, end=start+Vector3.forward*24;
            void Frame()
            {
                p.Step(dt,0,vs,0,0,false);
                p.Aim(Vector3.forward,end*vs);
                p.PrepareRig(dt,vs);
                if (model) gun.ResolveMounted(dt,vs);
            }
            if(model)
            {
                Check(mount.Ready,"ружьё на модели");
                var enemy=new PlayerController(e.w,fix.reg,model,vs){pos=p.pos};
                try
                {
                    enemy.Visual.forward=Vector3.forward;
                    for(int i=0;i<10;i++) enemy.Step(dt,0,vs,1,0,false,combatFacing:Vector3.forward);
                    Check(enemy.pos.x>p.pos.x && Vector3.Dot(enemy.Visual.forward,Vector3.forward)>.999f,
                        "боковой шаг лицом к цели");
                    enemy.Step(dt,0,vs,0,0,false,combatFacing:Vector3.right);
                    float angle=Vector3.Angle(enemy.Visual.forward,Vector3.forward);
                    Check(angle>0 && angle<=420*dt+.01f,"ограничение поворота корпуса за кадр");
                    var heading=enemy.Visual.forward;
                    enemy.Aim(heading);
                    enemy.ShowShot(Vector3.left);
                    Check(Vector3.Dot(enemy.Visual.forward,heading)>.999f,"выстрел в упор не разворачивает корпус");
                }
                finally { enemy.Dispose(); }
            }
            for(int i=0;i<15;i++) Frame();
            Check(!gun.Obstructed,"свободная стойка");
            void Wall(bool solid)
            {
                for(int x=17;x<=31;x++)
                for(int y=0;y<18;y++)
                {
                    int index=e.w.Idx(x,y,23);
                    if(solid) e.ops.Create(index,fix.idStone); else e.ops.Clear(index);
                }
            }
            Wall(true);
            gun.Fire(start,end,vs,triggers:Shotgun.Both);
            Check(gun.Obstructed && gun.RunGun.Loaded==Shotgun.Both && gun.Shots.Count==0 &&
                gun.Shots.FlashCount==0 && !gun.RunGun.TriggerQueued,"стена перехватывает ружьё до выстрела");
            Frame();
            if(model)
            {
                Check(gun.Obstructed && mount.Clearance(p,vs,2)>=1,"отвод стволов перед стеной");
                Check(mount.Left.position.z<23*vs && mount.Right.position.z<23*vs,"оба дула со стороны героя");
                for(int i=0;i<15;i++)
                {
                    p.Step(dt,0,vs,0,1,false);
                    p.Aim(Vector3.left,(start+Vector3.left*20)*vs);
                    p.PrepareRig(dt,vs);
                    gun.ResolveMounted(dt,vs);
                }
                Check(p.WallNormal==Vector3.back && !gun.Obstructed && mount.Clearance(p,vs,2)>=1,
                    "стрельба вдоль стены у правого плеча");
                // Низкая перемычка, разворот вплотную к стене, открытое и закрытое ружьё.
                Vector3 here=p.pos;
                foreach(bool low in new[]{false,true})
                {
                    for(int i=0;i<20;i++) p.Step(dt,0,vs,0,0,false,crouch:low);
                    void Beam(bool solid)
                    {
                        for(int z=12;z<=22;z++)
                        for(int x=17;x<=31;x++)
                        {
                            int index=e.w.Idx(x,low?9:12,z);
                            if(solid) e.ops.Create(index,fix.idStone); else e.ops.Clear(index);
                        }
                    }
                    Beam(true);
                    p.pos.z=20.5f*vs;
                    for(int yaw=0;yaw<360;yaw+=30)
                    for(int pitch=-50;pitch<=50;pitch+=50)
                    for(int open=0;open<=1;open++)
                    {
                        var dir=Quaternion.Euler(pitch,yaw,0)*Vector3.forward;
                        p.Aim(dir,p.Bounds.center+dir*6);
                        mount.SyncReload(open*.42f);
                        p.PrepareRig(dt,vs);
                        gun.ResolveMounted(dt,vs);
                        Check(mount.Clearance(p,vs,2)>=1,$"стволы у балки, углы {yaw}/{pitch}, присед {low}, перелом {open}");
                    }
                    Beam(false);
                }
                p.pos=here;
                mount.SyncReload(1);
            }
            Wall(false);
            for(int i=0;i<15;i++) Frame();
            gun.Fire(start,end,vs,triggers:Shotgun.Both);
            Check(!gun.Obstructed && gun.RunGun.Loaded==0 && gun.Shots.FlashCount==2,"дуплет после разрушения преграды");
        }
        finally { gun.Dispose(); particles.Dispose(); p.Dispose(); }
    }

    static void CheckProjectorWalls(TestFixture fix)
    {
        const float vs=.25f;
        var env=fix.Make(48,32,48);
        var w=env.w;
        var tip=new Vector3(24.5f,8.5f,10.5f)*vs;
        var options=new RenderOptions{panelReach=4,panelDistance=2};
        var beam=new XenoProjector.Beam(tip,Vector3.forward,Vector3.right,options);
        Color Trace(int side,float x=0,float y=0) =>
            XenoProjector.Stop(w,fix.reg,vs,tip,beam.RayVector(side,x,y));
        var open=new Color(0,0,0,1);
        Check(Trace(1)==open && Trace(-1)==open,"свободная проекция на заданной дальности");
        // Crossing both sides of a slot in each direction must address the
        // right cell, even where the world window wraps to the first slot.
        var ring=fix.Make(64,48,64);
        var map=ring.w;
        map.SetWindow(2,2);
        foreach(var axis in new[]{Vector3Int.right,Vector3Int.up,Vector3Int.forward})
        foreach(int sign in new[]{1,-1})
        {
            var a=new Vector3Int(56,24,56)-axis*(20*sign);
            var b=a+axis*(40*sign);
            Vector3 Centre(Vector3Int p)=>((Vector3)p+Vector3.one*.5f)*vs;
            bool TraceCell(out int hit)=>SightLine.Clear(map,fix.reg,vs,Centre(a),Centre(b),out hit);
            Check(TraceCell(out _),"свободный луч через три чанка");
            for(int i=1;i<=40;i++)
            {
                var cell=a+axis*(i*sign);
                int address=map.Idx(cell.x,cell.y,cell.z);
                ring.ops.Create(address,fix.idStone);
                Check(!TraceCell(out var hit) && hit==address,"первая преграда в кольцевом окне");
                ring.ops.Clear(address);
            }
            int slot=map.ChunkOf(map.Idx(56,24,56));
            map.chunkLoaded[slot]=false;
            Check(!TraceCell(out int unloaded) && unloaded==-1,"луч проходит через незагруженный чанк");
            map.chunkLoaded[slot]=true;
        }
        int near=w.Idx(28,8,18),far=w.Idx(31,8,24);
        env.ops.Create(far,fix.idStone);
        env.ops.Create(near,fix.idStone);
        Check(Trace(1)==new Color(0,0,-1,tip.z-18*vs),"проекция на первой грани перед дулом");
        Check(Trace(-1)==open && Trace(1,-.8f)==open && Trace(1,0,.9f)==open,
            "преграда закрывает только свою часть изображения");
        env.ops.Clear(near);
        Check(Trace(1)==new Color(0,0,-1,tip.z-24*vs),"после разрушения луч доходит до следующей стены");
        options.panelReach=2;
        beam=new XenoProjector.Beam(tip,Vector3.forward,Vector3.right,options);
        env.ops.Create(w.Idx(33,8,19),fix.idStone);
        Check(Trace(1)==open,"стена за заданной дальностью не перехватывает свет");
        options.panelReach=4;
        var raised=new XenoProjector.Beam(tip,new Vector3(0,1,1),Vector3.right,options);
        Check(raised.RayVector(1,0,0).y>2 && Mathf.Abs(Vector3.Dot(raised.up,raised.axis))<.001f,
            "свет проектора следует за подъёмом стволов");
    }

    static void CheckProjection()
    {
        var projection=new XenoProjection();
        projection.Update(true,false,.11f);
        Check(Mathf.Abs(projection.Open-.5f)<.001f,"Tab плавно раскрывает проекцию");
        projection.Update(false,false,.4f);
        Check(projection.Open==1,"проекция остаётся открытой до следующего нажатия");
        projection.Update(true,false,.3f);
        Check(projection.Open==0,"второй Tab сворачивает проекцию");
        projection.Update(true,true,1);
        Check(projection.Open==0,"пауза и скрытый интерфейс блокируют Tab");
        Check(XenoText.Encode("ts txtz rr ll tt dd",false)=="щ чё я э ь ъ" &&
            XenoText.Encode("TSÜKKEL",true)=="тсяккел","глифы Xeno для двух языков");
        foreach(string font in new[]{"XenoGothic","XenoMincho","XenoStencil"})
            Check(Resources.Load<Font>("Fonts/"+font),"шрифт "+font);
        Check(Resources.Load<Shader>("XenoHud"),"шейдер проекции");
        Check(Resources.Load<Shader>("XenoLight"),"шейдер световых пучков");

        var go=new GameObject("Xeno test camera");
        try
        {
            var cam=go.AddComponent<Camera>();
            cam.enabled=false;
            cam.pixelRect=new Rect(0,0,1440,900);
            go.transform.SetPositionAndRotation(Vector3.up*14,Quaternion.Euler(90,0,0));
            XenoProjector.Beam Beam(float distance,float reach=3.8f)=>new(Vector3.zero,Vector3.forward,Vector3.right,
                new RenderOptions{panelDistance=distance,panelReach=reach});
            Vector3 Corner(int side,float distance,float open,float x)
            {
                var layout=new XenoProjection.Layout(cam,Beam(distance));
                var plane=layout.Panel(side,false,open);
                return plane.MultiplyPoint(new Vector3(x,0));
            }
            float near=RenderOptions.MinPanelDistance,far=RenderOptions.MaxPanelDistance;
            var l=Corner(-1,near,0,0);
            var r=Corner(1,near,0,300);
            Check(Mathf.Abs(l.x+r.x-cam.pixelWidth)<.1f && Mathf.Abs(l.y-r.y)<.1f,
                "окна симметричны при виде сверху");
            var top=new XenoProjection.Layout(cam,Beam(near));
            var front=top.Panel(1,false,0);
            var raised=front.MultiplyPoint(new Vector3(150,0));
            var low=front.MultiplyPoint(new Vector3(150,94));
            Check(top.face==0 && (raised-low).sqrMagnitude<.001f && low.y<cam.pixelHeight*.5f,
                "сверху вертикальные окна видны с торца впереди героя");
            var ahead=new XenoProjection.Layout(cam,Beam(near,5));
            Check(ahead.Panel(1,false,0).MultiplyPoint(new Vector3(150,0)).y<raised.y,
                "вынос вперёд отодвигает проекцию вдоль взгляда");
            Check(top.Panel(-1,false,1).MultiplyPoint(new Vector3(300,0)).x<cam.pixelWidth*.3f,
                "Tab оставляет центр кадра открытым");
            Check(Corner(-1,far,0,0).x<l.x && Corner(1,far,0,300).x>r.x,"ползунок раздвигает обе стороны");
            Check(Corner(1,far,1,0)==Corner(1,near,1,0),"развёрнутый вид не зависит от ползунка");
            go.transform.position=Vector3.up*5;
            Check(Corner(-1,far,1,0).x>0 && Corner(1,far,1,300).x<cam.pixelWidth,
                "при зуме Tab возвращает в кадр даже далёкие проекции");
        }
        finally { UnityEngine.Object.Destroy(go); }
    }

    static void CheckContactBatch(TestFixture fix)
    {
        var e=fix.Make(32,32,32);
        var pos=new Vector3(16,3,16)*.25f;
        var a=PlayerController.Stationary(e.w,fix.reg,pos);
        var b=PlayerController.Stationary(e.w,fix.reg,pos);
        var serial=new ActorContact(a,e.w,e.ops,fix.reg,.25f);
        var batch=new ActorContact(b,e.w,e.ops,fix.reg,.25f);
        int cell=e.w.Idx(16,3,16);
        const float dt=.075f;
        // Предыдущий участник меняет сетку после чтения. Старое наблюдение
        // об отсутствии воды должно быть отброшено до применения эффекта.
        batch.Prepare(dt,null);
        e.ops.Create(cell,fix.reg.surfaces.water);
        serial.Update(dt);
        batch.Update(dt,false);
        Check(serial.Hazard && batch.Hazard,"отмена устаревшего контакта");
        for(int i=0;i<6;i++)
        {
            if(i==3)e.ops.Clear(cell);
            batch.Prepare(dt,null);
            serial.Update(dt);
            batch.Update(dt,true);
            Check(serial.Hazard==batch.Hazard && a.life.breath==b.life.breath &&
                a.life.surface[fix.reg.surfaces.water]==b.life.surface[fix.reg.surfaces.water] &&
                a.life.surface.Walk==b.life.surface.Walk,"порядок тиков контакта");
        }
    }

    static void CheckOccupiedCells(TestFixture fix)
    {
        const float vs=.25f;
        var env=fix.Make(64,48,64);
        var w=env.w;
        w.SetWindow(1,1);
        var probe=PlayerController.Stationary(w,fix.reg,default);
        var rng=new System.Random(777);
        for(int i=0;i<500;i++)
            env.ops.Create(w.Idx(rng.Next(16,80),rng.Next(0,48),rng.Next(16,80)),fix.idStone);
        var steps=new[]{Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back,
            Vector3.zero,Vector3.one,Vector3.up*.08f,Vector3.down*.08f};
        for(int i=0;i<1800;i++)
        {
            var p=new Vector3(rng.Next(14,82)+.5f,rng.Next(-1,51),rng.Next(14,82)+.5f)*vs;
            float radius=rng.Next(1,5)*vs,height=rng.Next(2,18)*vs;
            var prior=i>=600?PlayerController.CellBox(p-steps[i%steps.Length]*vs,vs,radius,height):
                i%2==0?PlayerController.CellBox(p-Vector3.right*vs,vs,radius,height):default;
            bool expected=false;
            foreach(var cell in PlayerController.CellBox(p,vs,radius,height).allPositionsWithin)
                if(!prior.Contains(cell) && probe.SolidCell(cell.x,cell.y,cell.z)){expected=true;break;}
            bool actual=PlayerController.Blocked(w,fix.reg,p,vs,radius,height,out _,null,prior);
            Check(expected==actual,"Границы движения "+p);
        }
    }

    public static void Run(StringBuilder log)
    {
        CheckProjection();
        log.AppendLine("PASS Xeno, Tab, расстояние и проекция сверху");
        var life = new ActorLife(new VitalSettings { fire = .5f });
        int deaths = 0;
        life.Died += _ => deaths++;
        life.Hit(new ActorHit(20,DamageType.Fire,"огонь"));
        Check(life.HP == 90,"сопротивление");
        life.Heal(100);
        Check(life.HP == 100,"предел лечения");
        life.Breathe(9,true,false,default);
        Check(life.HP == 88 && life.breath == 0,"под водой");
        life.Hit(new ActorHit(120,DamageType.Physical,"удар"));
        life.Hit(new ActorHit(1,DamageType.Fire,"огонь"));
        life.Heal(50);
        Check(deaths == 1 && life.HP == 0 && life.Last.source == "удар","однократная смерть");
        life.Reset();
        Check(life.HP == 100 && life.breath == 8,"возрождение");
        log.AppendLine("PASS HP, сопротивления, удушье, лечение и смерть");

        var lib = ScriptableObject.CreateInstance<MaterialLibrary>();
        try
        {
            lib.FillDefaults();
            var reg = new MaterialRegistry();
            reg.Build(lib,60);
            byte Id(string name) => (byte)lib.materials.FindIndex(m=>m.name==name);
            byte water = Id("Water"), oil = Id("Oil"), fire = Id("Fire"), ice = Id("Ice");
            var c = reg.surfaces;
            var a = life.surface;
            void Tick(int n)
            {
                for (int i=0; i<n; i++) a.Tick(life,c,1f/30,default);
            }
            a.Touch(water);
            Tick(30);
            Check(Mathf.Abs(a.Walk-.8f)<.001f && a.Jump < 1,"мокрый");
            a.BeginContact();
            a.Coat(fire,.5f);
            Tick(1);
            Check(a[fire] == 0 && life.HP == 100 && a.steam > 0,$"тушение • огонь {a[fire]}, HP {life.HP}, пар {a.steam}, пара {c.Pair(water, fire)}");
            a.Coat(ice,1);
            Tick(1);
            Check(a[c.frozen] > .8f && a.Walk < .2f,"замерзание");
            Tick(180);
            Check(a[c.frozen] == 0 && a.Walk > .8f,"оттаивание");
            a.Clear();
            a.Coat(water,1);
            a.Touch(Id("Dirt"));
            Tick(10);
            Check(a[c.mud] > .25f && a.Walk < .8f,"грязь");
            a.Clear();
            a.Coat(oil,1);
            a.Coat(fire,.5f);
            Tick(30);
            Check(life.HP < 92 && a[fire] > .9f && a[oil] < .8f && a.Reload < 1,"топливо");
            var b = new ActorSurface();
            float fuel = a[oil];
            a.Exchange(b,c,.25f);
            Check(b[fire] > 0 && b[oil] > 0 && Mathf.Abs(a[oil]+b[oil]-fuel)<.0001f,"контакт");
            a.Touch(water);
            Tick(90);
            Check(a[fire]==0 && a[oil]==0,"тушение и мытьё");
            log.AppendLine("PASS Вода, масло, грязь, лёд, оттаивание, горение, обмен и тушение");

            var rule = lib.rules.Find(r=>r.materialX=="Oil" && r.materialY=="Fire");
            rule.worldOnly = true;
            lib.materials[oil].exposure = new Exposure { custom=true, role=SurfaceRole.Fuel, slow=.6f, gain=1 };
            lib.ImportJson(lib.ExportJson());
            reg.Build(lib,60);
            Check(!reg.surfaces.Pair(oil,fire) && reg.contacts[oil*reg.n+fire] != null &&
                Mathf.Approximately(reg.surfaces.profiles[oil].slow,.6f),"JSON и переключатель пары");
            log.AppendLine("PASS Профили материалов и область действия реакции в JSON");

            lib.FillDefaults();
            reg.Build(lib,60);
            var gun = new Shotgun(lib,reg);
            Check(gun.Build(0).round.ImpactDamage==100 && gun.Build(1).round.ImpactDamage==100 &&
                Shooter.ResidentRound.ImpactDamage==100,"обычные патроны игрока и жителя");
            var unarmored=new ActorLife();
            ActorCombat.HitByRound(unarmored,reg.surfaces,Shooter.ResidentRound,Id("Stone"),0,default,default);
            Check(unarmored.Max==100 && unarmored.Dead,"прямое попадание жителя по игроку без защиты");
            log.AppendLine("PASS Стартовые патроны обоих стволов и патрон жителя по 100 HP, герой без защиты гибнет за выстрел");
            gun.programs[0] = new[]{GunCard.Stone,GunCard.Power,GunCard.Blast};
            gun.blocks[0] = BarrelBlock.Split;
            var shot = gun.Build(0);
            Check(shot.Count == 4 && shot.round.ImpactDamage == 25 && shot.round.BlastDamage == 10 &&
                shot.round.power == 12 && shot.round.radius==1,"деление силы разрушения и радиуса");
            gun.Reload();
            gun.Tick(1,.5f);
            Check(Mathf.Approximately(gun.Remaining,1.1f),"замедление зарядки");
            log.AppendLine("PASS Урон при делении, сила по миру и замедление зарядки");
            var fix = new TestFixture(reg,777,Id("Stone"),Id("Sand"),water,60);
            CheckContactBatch(fix);
            log.AppendLine("PASS Пакетное чтение контактов и отмена устаревшего результата");
            CheckOccupiedCells(fix);
            log.AppendLine("PASS 600 проверок движения на границах чанков, окна и занятого объёма");
            CheckKnockback(fix);
            log.AppendLine("PASS Отброс в стену и пол, свободный путь, ступенька, скольжение и повторный контакт");
            ImpactTests.Run(fix,lib,log);
            CheckWeapon(fix,lib,null);
#if UNITY_EDITOR
            CheckGiantStrike(fix);
            log.AppendLine("PASS Низкий удар гиганта, уход цели и стена");
            var model=WeaponMount.Equip(UnityEditor.AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/Механик 3.asset"),
                UnityEditor.AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/ТОЗ-БМ.asset"));
            try { Check(model,"модель игрока с ТОЗ"); CheckWeapon(fix,lib,model); }
            finally { UnityEngine.Object.Destroy(model); }
#endif
            log.AppendLine("PASS Упор оружия, сохранение патронов и выстрел после разрушения стены");
            CheckProjectorWalls(fix);
            log.AppendLine("PASS Проекция Xeno на первую стену, проём, разрушение, предел дальности и подъём стволов");
            CheckWindow(fix,Id("Smoke"));
            log.AppendLine("PASS Дым, разбитое стекло и возврат после смены окна мира");
            var e = fix.Make(64,32,64);
            for (int z=0; z<64; z++)
            for (int x=0; x<64; x++) e.ops.Create(e.w.Idx(x,0,z),fix.idStone);
            const float vs = .25f;
            var hero = new PlayerController(e.w,reg,cameraTarget:true);
            var combat = new ActorCombat(e.w,e.ops,reg,vs,hero,null,new VitalSettings { maxHP=60, walkSpeed=1.5f });
            var particles = new FreeParticles(e.w,e.ops,reg,128) { combat=combat };
            var shooter = new Shooter(e.w,reg,particles,hero,null,e.ops,lib);
            var shots = shooter.Shots;
            try
            {
                particles.SetLibrary(lib);
                shooter.EnemyShot(7,new Vector3(6,14,9),Vector3.forward*3,Vector3.forward,new Vector3(6,14,21));
                shots.Step(.03f);
                Check(shots.Count==1 && shots.PreviewTint(0)==default && shots.Effects.trailCount==0,
                    "нет неоновой пули и трассы жителя");
                e.ops.Create(e.w.Idx(6,13,18),fix.idStone);
                shots.Step(.045f);
                Check(shots.Count==0 && shots.Effects.flashCount==0 && !particles.weaponImpact,
                    "попадание жителя без эффектов модулей");
                e.ops.Clear(e.w.Idx(6,13,18));
                shots.Clear();
                particles.Clear();
                log.AppendLine("PASS Пороховой выстрел жителя без неоновой трассы и подсветки обломков");
                var pane=new BoundsInt(13,3,14,5,6,1);
                var other=new BoundsInt(19,3,14,5,6,1);
                e.w.panes=new WindowPanes(e.w,new[]{pane,other});
                e.w.panes.Refresh();
                Check(hero.SolidCell(13,3,14) && hero.SolidCell(17,8,14),"Лист на границе чанков");
                var glassRay=new Ray(new Vector3(15,5,13)*vs,Vector3.forward);
                shooter.AimTarget(glassRay,hero.pos/vs,vs,32,true,out _,out var glassPlane);
                Check(glassPlane.normal==Vector3.back && Mathf.Abs(glassPlane.point.z/vs-14.43f)<.001f,
                    "прицел на стекле учитывает толщину листа");
                particles.Explode(13,3,14,1,.05f,1,Vector3.forward);
                Check(!hero.SolidCell(13,3,14) && !hero.SolidCell(17,8,14) && particles.count==4,
                    "Весь лист от слабого попадания, четыре осколка");
                e.w.panes.Refresh();
                Check(!hero.SolidCell(17,8,14) && hero.SolidCell(19,3,14),"Соседнее стекло и повторная загрузка");
                shots.Spawn(new Vector3(22.5f,6.5f,12),Vector3.forward*80,default,shot.round);
                shots.Step(.05f);
                Check(shots.Count==0 && !hero.SolidCell(19,3,14),"Пуля перехвачена целым листом");
                e.w.panes=null;
                particles.Clear();
                log.AppendLine("PASS Стекло без заполнения сетки, разрушение до рамы и повторная загрузка");
                hero.Respawn(vs);
                var at=hero.Bounds.center/vs;
                foreach(string id in new[]{"Stone","Dirt","Wood","Sand"})
                    combat.Fragment(at,Vector3.forward*180,Id(id));
                Check(hero.life.HP==hero.life.Max && hero.life.impactDelay==0 &&
                    ActorContact.DebrisHit(false,18,Vector3.up*25,default).amount>0 &&
                    ActorContact.DebrisHit(false,90,Vector3.up*8,default).amount>0,"Масса обломков");
                combat.Fragment(at,Vector3.forward*12,reg.glass);
                Check(hero.life.HP==hero.life.Max,"Медленное стекло");
                for(int j=0;j<20;j++) combat.Fragment(at,Vector3.forward*180,reg.glass);
                Check(hero.life.HP==hero.life.Max-6,"Предел урона от града осколков");
                log.AppendLine("PASS Лёгкие обломки, тяжёлый предмет, скорость и серия осколков стекла");
                hero.Respawn(vs);
                var timed = new GunRound { body=GunCard.Oil, speed=40, gravity=80, range=100,
                    trigger=GunCard.Timer, payload=GunCard.Deposit };
                int deposit=e.w.Idx(15,11,5);
                foreach(int fps in new[]{24,30,60,120})
                {
                    shots.Spawn(new Vector3(3.5f,14.72f,5.5f),Vector3.right*timed.speed,default,timed);
                    for(int i=0;i<Mathf.CeilToInt(.3f*fps);i++) shots.Step(1f/fps);
                    Check(shots.Count==0 && e.w.g[deposit]==oil,"дуга и момент таймера "+fps);
                    e.ops.Clear(deposit);
                }
                log.AppendLine("PASS Падение снаряда и таймер при 24/30/60/120 кадрах/с");
                hero.Respawn(vs);
                var muzzle = (hero.pos + Vector3.up * (.7f * hero.height)) / vs;
                var before = hero.pos;
                hero.Step(.02f,90,vs,1,0,false);
                Check(hero.pos.z < before.z && hero.Visual.forward == Vector3.right,
                    "боковой шаг без разворота от направления камеры");
                hero.Step(.02f,90,vs,0,-1,false);
                Check(hero.pos.x < before.x && hero.Visual.forward == Vector3.right,
                    "задний ход без разворота от направления камеры");
                hero.Step(.02f,180,vs,0,0,false);
                Check(hero.Visual.forward == Vector3.back,"разворот на месте вслед за камерой");
                hero.Respawn(vs);
                var down = new Ray(new Vector3(45.25f,30,37.75f) * vs,Vector3.down);
                var floor=shooter.AimTarget(down,muzzle,vs,32,true,out bool trackFloor,out var floorPlane);
                var level=shooter.AimTarget(down,muzzle,vs,32,false,out bool trackLevel,out var free);
                Check(floorPlane.normal==Vector3.up && Mathf.Approximately(floorPlane.point.y,vs) &&
                    free.normal==Vector3.zero,"плоскость прицела на полу и свободное сечение на высоте ствола");
                // За один шаг луч проходит верх первой клетки и попадает в соседнюю.
                var seam=new Ray(new Vector3(45.94f,1.1f,37)*vs,new Vector3(.5f,-1,0));
                shooter.AimTarget(seam,muzzle,vs,32,true,out _,out var seamPlane);
                Check(seamPlane.normal==Vector3.up && Mathf.Approximately(seamPlane.point.y,vs),
                    "на стыке кубов кольцо остаётся на поверхности пола");
                Check(trackFloor && !trackLevel,"фонарь ведёт точку по Q и опускается на свободной земле");
                Check(floor.x==45.25f && floor.z==37.75f && floor.y>=0 && floor.y<1 &&
                    Mathf.Approximately(level.y,muzzle.y),"Q выбирает пол, обычный выстрел идёт на высоте оружия");
                int wall=e.w.Idx(45,8,37);
                e.ops.Create(wall,fix.idStone);
                var sideRay=new Ray(new Vector3(45.25f,8.5f,36.75f)*vs,Vector3.forward);
                shooter.AimTarget(sideRay,muzzle,vs,32,true,out _,out var sidePlane);
                Check(sidePlane.normal==Vector3.back && Mathf.Approximately(sidePlane.point.z,37*vs),
                    "прицел лежит на лицевой грани стены");
                var testHud=new GunHud();
                var mixed=new Shotgun(lib,reg){handControl=true,shells=new[]{GunCard.Buckshot,GunCard.Blast}};
                testHud.Aim(mixed,false,2);
                Check(testHud.Risk,"цвет прицела предупреждает о близком взрыве из второго ствола");
                mixed.FireBarrels(Shotgun.Right,out _,out _);
                testHud.Aim(mixed,false,2);
                Check(!testHud.Risk,"разряженный ствол не влияет на цвет прицела");
                var high=shooter.AimTarget(down,muzzle,vs,32,false,out bool trackWall);
                Check(trackWall,"фонарь ведёт видимую стену по высоте");
                var cut=shooter.AimTarget(down,muzzle,vs,8,true);
                Check(high.y>=8 && high.y<9 && high.x==45.25f && cut==floor,
                    "высота видимой стены и отсечённая крыша");
                e.ops.Clear(wall);
                log.AppendLine("PASS Поворот за камерой, шаги вбок и назад, стена, срез крыши и пол по Q");
                var mix = LiquidMix.Pure(water,.5f);
                mix.Add(oil,.5f);
                int cell = e.w.Idx(32,1,32);
                e.w.SetMixture(cell,mix);
                for (int i=0; i<60; i++) combat.Step(1f/60);
                var layer = hero.life.surface;
                Check(Mathf.Abs(layer[water]-.5f)<.001f && layer[oil]>0 && layer[oil]<.3f,"контакт со смесью");
                float wet = layer[water];
                combat.Step(0);
                Check(layer[water] == wet && Mathf.Approximately(e.w.mass[cell],1),"пауза и масса");
                // Обе серии в одной точке. Respawn встанет на поверхность залитой клетки.
                hero.life.Reset();
                for (int i=0; i<10; i++) combat.Step(.1f);
                Check(Mathf.Abs(layer[water]-wet)<.001f,"одинаковое покрытие при 10 и 60 кадрах/с");
                e.ops.Clear(cell);
                combat.Respawn();
                int wood = e.w.Idx(33,2,32);
                e.ops.Create(wood,Id("Wood"));
                layer.Coat(fire,1);
                combat.Step(.04f);
                Check(e.w.g[wood] == Id("BurningWood") && e.w.state[wood] > 0,"поджог дерева");
                e.ops.Clear(wood);
                combat.Respawn();
                e.ops.Create(wood,oil);
                layer.Coat(oil,.5f);
                combat.Step(.04f);
                Check(e.w.mass[cell] == .25f && e.w.mass[wood] == .75f,"перенос капли без создания массы");
                e.ops.Clear(wood);
                e.ops.Clear(cell);
                combat.Respawn();
                int head = e.w.Idx(32,6,32);
                e.ops.Create(head,Id("Smoke"));
                for (int i=0; i<90; i++) combat.Step(.1f);
                Check(Mathf.Abs(hero.life.HP-88)<.01f,"дым на уровне головы");
                e.ops.Clear(head);
                combat.Respawn();
                hero.pos += Vector3.up*5;
                for (int i=0; i<60; i++) hero.Step(1f/60,0,vs,0,0,false);
                Check(hero.life.HP < 100 && hero.life.HP > 50,"падение");
                log.AppendLine("PASS Частота кадров, поджог дерева, перенос капли, дым и падение");
                combat.Respawn();
                Check(layer[water] == 0 && layer.Walk == 1,"очистка слоя");
                combat.ToggleEnemy();
                var sparring=combat.Enemy;
                Check(sparring.walkSpeed==1.5f,"скорость учебного противника из настроек");
                hero.Step(0,0,vs,0,0,false);
                sparring.pos=hero.pos+Vector3.forward*.78f;
                hero.BeginKick();
                combat.Step(0);
                combat.Step(.1f);
                Check(sparring.life.HP==60,"замах и пауза");
                hero.BeginKick();
                combat.Step(.05f);
                Check(sparring.life.HP==45 && sparring.life.impulse.z>0 && sparring.life.Last.source=="Пинок",
                    "один пинок и отбрасывание");
                hero.BeginKick();
                combat.Step(.2f);
                Check(sparring.life.HP==45,"задержка между пинками");
                combat.Respawn();
                combat.ToggleEnemy();
                sparring=combat.Enemy;
                sparring.pos=hero.pos+Vector3.forward*.95f;
                for(int y=1;y<=6;y++) e.ops.Create(e.w.Idx(32,y,34),fix.idStone);
                hero.BeginKick();
                combat.Step(.2f);
                Check(sparring.life.HP==60,"пинок не проходит сквозь стену");
                for(int y=1;y<=6;y++) e.ops.Clear(e.w.Idx(32,y,34));
                combat.Respawn();
                log.AppendLine("PASS Пинок, отбрасывание, преграда и пауза");
                foreach(bool jump in new[]{true,false})
                {
                    combat.ToggleEnemy();
                    sparring=combat.Enemy;
                    hero.Step(0,0,vs,0,0,false);
                    if(!jump) hero.pos+=Vector3.up*1.1f;
                    hero.Step(.02f,0,vs,0,0,jump);
                    hero.BeginKick();
                    for(int i=0;i<8;i++)
                    {
                        hero.Step(.02f,0,vs,0,0,false);
                        sparring.pos=hero.pos+Vector3.forward*.92f-Vector3.up*.25f;
                        combat.TickKick(.02f);
                    }
                    Check(hero.Airborne && sparring.life.HP==45 && sparring.life.impulse.z>0,
                        jump?"пинок на взлёте":"пинок в падении");
                    combat.Respawn();
                }
                log.AppendLine("PASS Пинок в прыжке и падении");
                void Windup()
                {
                    combat.Respawn();
                    combat.ToggleEnemy();
                    sparring=combat.Enemy;
                    hero.Step(0,0,vs,0,0,false);
                    sparring.pos=hero.pos+Vector3.forward*.66f;
                    for(int i=0;i<50 && !sparring.WindingUp;i++) combat.Step(.02f);
                    Check(sparring.Threatens(hero) && hero.life.HP==100,"предупреждение до контакта");
                }
                Windup();
                combat.Step(.12f);
                float phase=sparring.StrikeProgress;
                combat.Step(0);
                Check(phase>0 && sparring.StrikeProgress==phase && hero.life.HP==100,"пауза в замахе");
                combat.Step(.42f);
                combat.Step(.05f);
                Check(hero.life.HP==88,"один контакт за длинный кадр");
                var hud=hero.feedback;
                Check(hud.Loss==12 && hud.Direction(0,Vector3.right)==Vector2.down &&
                    hud.Direction(0,Vector3.back)==Vector2.left,"направление удара в координатах камеры");
                hero.life.Hit(new ActorHit(1,DamageType.Fire,"огонь"));
                Check(hud.Loss==13 && hud.Direction(0,Vector3.right)==Vector2.down &&
                    hud.Direction(1,Vector3.right)==Vector2.zero,"нет ложного направления у горения");
                hud.Tick(.7f);
                Check(hud.Direction(0,Vector3.right)==Vector2.zero,"затухание указателя");
                hud.Tick(.1f);
                Check(hud.Loss==0,"затухание числа урона");
                Windup();
                hero.BeginKick();
                combat.Step(.15f);
                Check(!sparring.Striking && sparring.life.HP==45,"пинок прерывает замах");
                combat.Step(.25f);
                Check(hero.life.HP==100,"отменённый удар");
                Windup();
                for(int i=0;i<24;i++)
                {
                    hero.Step(.02f,0,vs,1,0,false,dodge:i==0);
                    if(i==2) hero.life.Hit(new ActorHit(1,DamageType.Physical,"проверка"));
                    combat.Step(.02f);
                }
                Check(hero.life.HP==99,"выход из зоны удара без неуязвимости");
                Windup();
                hero.pos=sparring.pos+Vector3.right*.66f;
                combat.Step(.34f);
                Check(hero.life.HP==100,"промах после смены стороны");
                Windup();
                for(int y=1;y<=6;y++) e.ops.Create(e.w.Idx(32,y,34),fix.idStone);
                combat.Step(.34f);
                Check(hero.life.HP==100,"преграда появилась после начала замаха");
                for(int y=1;y<=6;y++) e.ops.Clear(e.w.Idx(32,y,34));
                combat.Respawn();
                log.AppendLine("PASS Замах, прерывание пинком, уход с линии удара, укрытие и указатель урона");
                combat.ToggleEnemy();
                Check(combat.Enemy != null,"установка цели");
                var target = combat.Enemy;
                Vector3 start = hero.Bounds.center/vs, end = target.Bounds.center/vs;
                var enemyRay = new Ray(target.Bounds.center + Vector3.up * 10,Vector3.down);
                var atEnemy=shooter.AimTarget(enemyRay,muzzle,vs,32,true,out _,out var skin);
                var bodyAim=shooter.AimTarget(enemyRay,muzzle,vs,32,false,out _,out var bodyFace);
                Check(skin.normal!=Vector3.zero && (skin.point-atEnemy*vs).sqrMagnitude<.000001f &&
                    bodyFace.point==skin.point,"при наведении в корпус контур остаётся на поверхности персонажа");
                Check(bodyAim.y<atEnemy.y && target.Bounds.Contains(bodyAim*vs),"обычный прицел ведёт осыпь в корпус");
                Check(atEnemy.y>end.y && Mathf.Abs(atEnemy.x-end.x)<.001f,"Q выбирает видимую поверхность цели перед полом");
                var round = new Shotgun(lib,reg).Build(0).round;
                int confirmations=0;
                shots.hitActor+=()=>confirmations++;
                round.effect = oil;
                shots.Spawn(start,(end-start).normalized*round.speed,end,round);
                for (int i=0; i<6; i++) shots.Step(.05f);
                Check(target.life.Dead && target.life.surface[oil]>.5f && shots.Count==0 && confirmations==1,
                    "выстрел, подтверждение контакта и покрытие");
                target.life.Reset();
                combat.QueueBlast(32,3,32,4,50);
                Check(hero.life.HP==100,"отложенный взрыв");
                combat.ResolveBlasts();
                Check(hero.life.HP==70,"взрыв на главном потоке");
                for (int i=0; i<120; i++) combat.Step(1f/30);
                Check(hero.life.HP<70,"сближение и ближний бой");
                target.pos+=Vector3.up*3;
                target.life.Hit(new ActorHit(100,DamageType.Physical,"Стенд"));
                combat.Step(.15f);
                var visual=target.Visual;
                Check(combat.Enemy==null && visual.up.y>0 && visual.up.y<1,"начало падения цели");
                var midair=visual.position;
                combat.Step(0);
                Check(visual.position==midair,"пауза в падении");
                for(int i=0;i<45;i++) combat.Step(1f/30);
                Check(Mathf.Abs(visual.up.y)<.001f &&
                    Mathf.Abs(visual.GetComponent<Renderer>().bounds.min.y-vs)<.001f,"приземление цели с высоты");
                for(int z=0;z<64;z++)
                for(int x=0;x<64;x++) e.ops.Clear(e.w.Idx(x,0,z));
                for(int i=0;i<30;i++) combat.Step(1f/30);
                Check(Mathf.Abs(visual.GetComponent<Renderer>().bounds.min.y)<.001f,"падение после разрушения пола");
                log.AppendLine("PASS Гибель учебной цели в воздухе, пауза, приземление и разрушение пола");
                combat.Respawn();
                Check(hero.life.HP==100 && combat.Enemy==null,"сброс стенда");
                log.AppendLine("PASS Смесь, пауза, масса, цель, пуля, взрыв и ближний бой");

                var random = UnityEngine.Random.state;
                var renderer = new VoxelRenderer(e.w,reg) { voxelSize=vs };
                try
                {
                    shooter.RunGun.programs[0][1]=GunCard.Empty;
                    shooter.RunGun.volley=true;
                    shooter.RunGun.blocks[0]=BarrelBlock.Split;
                    shooter.Fire(start,end,vs);
                    shooter.Fire(start,end,vs);
                    Check(shots.Count==8 && shots.FlashCount==2,"по вспышке на ствол при делении и задержке");
                    shooter.RenderEffects(renderer,0);
                    Check(shots.FlashCount==2,"вспышки на паузе");
                    for(int i=0;i<5;i++) shooter.RenderEffects(renderer,.03f);
                    Check(shots.FlashCount==0 && shots.Count==8,"затухание независимо от полёта");
                    shooter.Clear();
                    shooter.ResetRun();
                    shooter.RunGun.relic=GunRelic.Sample;
                    Check(shooter.RunGun.FireBarrels(Shotgun.Right,out _,out var right),"правый спуск");
                    shooter.RunGun.Contact(right.round,Vector3.one,oil);
                    Check(shooter.RunGun.Preview(0).round.materialId==oil && shooter.RunGun.Preview(1).round.materialId!=oil,
                        "слепок переносится с правого на левый");
                    shooter.ResetRun();
                    shooter.Fire(start,end,vs,triggers:Shotgun.Both);
                    Check(shots.Count==2 && shots.FlashCount==2 && shooter.RunGun.Loaded==0 &&
                        shooter.RunGun.Remaining==0,"дуплет игрока, оба ствола пусты");
                    log.AppendLine("PASS Вспышки залпа игрока, деление, задержка, затухание и дуплет");
                }
                finally { UnityEngine.Random.state=random; renderer.Dispose(); }
            }
            finally { combat.Clear(); shooter.Dispose(); particles.Dispose(); hero.Dispose(); }
        }
        finally { UnityEngine.Object.Destroy(lib); }
    }
}
