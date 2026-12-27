using System;
using System.Text;
using UnityEngine;

public static class ActorTests
{
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception("Персонаж • "+name);
    }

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

    public static void Run(StringBuilder log)
    {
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
            gun.programs[0] = new[]{GunCard.Stone,GunCard.Power,GunCard.Blast};
            gun.blocks[0] = BarrelBlock.Split;
            var shot = gun.Build(0);
            Check(shot.Count == 4 && shot.round.ImpactDamage == 7.5f && shot.round.BlastDamage == 10 &&
                shot.round.power == 12 && shot.round.radius==1,"деление силы разрушения и радиуса");
            gun.Reload();
            gun.Tick(1,.5f);
            Check(Mathf.Approximately(gun.Remaining,1.1f),"замедление зарядки");
            log.AppendLine("PASS Урон при делении, сила по миру и замедление зарядки");
            var fix = new TestFixture(reg,777,Id("Stone"),Id("Sand"),water,60);
            CheckWindow(fix,Id("Smoke"));
            log.AppendLine("PASS Дым, разбитое стекло и возврат после смены окна мира");
            var e = fix.Make(64,32,64);
            for (int z=0; z<64; z++)
            for (int x=0; x<64; x++) e.ops.Create(e.w.Idx(x,0,z),fix.idStone);
            const float vs = .25f;
            var hero = new PlayerController(e.w,reg,cameraTarget:true);
            var combat = new ActorCombat(e.w,e.ops,reg,vs,hero,null,new VitalSettings { maxHP=60 });
            var particles = new FreeParticles(e.w,e.ops,reg,128) { combat=combat };
            var shooter = new Shooter(e.w,reg,particles,hero,null,e.ops,lib);
            var shots = shooter.Shots;
            try
            {
                particles.SetLibrary(lib);
                var pane=new BoundsInt(13,3,14,5,6,1);
                var other=new BoundsInt(19,3,14,5,6,1);
                e.w.panes=new WindowPanes(e.w,new[]{pane,other});
                e.w.panes.Refresh();
                Check(hero.SolidCell(13,3,14) && hero.SolidCell(17,8,14),"Лист на границе чанков");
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
                    ActorContact.DebrisHit(false,18,Vector3.up*25,default).amount==0 &&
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
                Check(shooter.PreciseTarget(down,muzzle,vs,32)==new Vector3(45.5f,.5f,37.5f),
                    "ПКМ выбирает клетку пола под мышью");
                log.AppendLine("PASS Поворот за камерой, шаги вбок и назад, прицеливание по клетке с ПКМ");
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
                Check(shooter.PreciseTarget(enemyRay,muzzle,vs,32)==end,"ПКМ выбирает цель перед полом");
                var round = new Shotgun(lib,reg).Build(0).round;
                int confirmations=0;
                shots.hitActor+=()=>confirmations++;
                round.effect = oil;
                shots.Spawn(start,(end-start).normalized*round.speed,end,round);
                for (int i=0; i<6; i++) shots.Step(.05f);
                Check(target.life.HP==30 && target.life.surface[oil]>.5f && shots.Count==0 && confirmations==1,
                    "выстрел, подтверждение контакта и покрытие");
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
                    shooter.RunGun.volley=true;
                    shooter.RunGun.blocks[0]=BarrelBlock.Split;
                    shooter.Fire(start,end,vs);
                    shooter.Fire(start,end,vs);
                    Check(shots.Count==8 && shots.FlashCount==2,"по вспышке на ствол при делении и задержке");
                    shooter.RenderEffects(renderer,0);
                    Check(shots.FlashCount==2,"вспышки на паузе");
                    for(int i=0;i<5;i++) shooter.RenderEffects(renderer,.03f);
                    Check(shots.FlashCount==0 && shots.Count==8,"затухание независимо от полёта");
                    log.AppendLine("PASS Вспышки залпа игрока, деление, задержка и затухание");
                }
                finally { UnityEngine.Random.state=random; renderer.Dispose(); }
            }
            finally { combat.Clear(); shooter.Dispose(); particles.Dispose(); hero.Dispose(); }
        }
        finally { UnityEngine.Object.Destroy(lib); }
    }
}
