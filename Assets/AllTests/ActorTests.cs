using System;
using System.Text;
using UnityEngine;

public static class ActorTests
{
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception("Персонаж • "+name);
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
                shot.round.power == 48,"деление и отдельная сила разрушения");
            gun.Reload();
            gun.Tick(1,.5f);
            Check(Mathf.Approximately(gun.Remaining,1.1f),"замедление зарядки");
            log.AppendLine("PASS Урон при делении, сила по миру и замедление зарядки");
            var fix = new TestFixture(reg,777,Id("Stone"),Id("Sand"),water,60);
            var e = fix.Make(64,32,64);
            for (int z=0; z<64; z++)
            for (int x=0; x<64; x++) e.ops.Create(e.w.Idx(x,0,z),fix.idStone);
            const float vs = .25f;
            var hero = new PlayerController(e.w,reg);
            var combat = new ActorCombat(e.w,e.ops,reg,vs,hero,null,new VitalSettings { maxHP=60 });
            var particles = new FreeParticles(e.w,e.ops,reg,128) { combat=combat };
            var shots = new Projectiles(e.w,reg,particles,e.ops,lib);
            try
            {
                hero.Respawn(vs);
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
                Check(combat.Enemy != null,"установка цели");
                var target = combat.Enemy;
                Vector3 start = hero.Bounds.center/vs, end = target.Bounds.center/vs;
                var round = new Shotgun(lib,reg).Build(0).round;
                round.effect = oil;
                shots.Spawn(start,(end-start).normalized*round.speed,end,round);
                for (int i=0; i<6; i++) shots.Step(.05f);
                Check(target.life.HP==30 && target.life.surface[oil]>.5f && shots.Count==0,"выстрел и покрытие");
                combat.QueueBlast(32,3,32,4,50);
                Check(hero.life.HP==100,"отложенный взрыв");
                combat.ResolveBlasts();
                Check(hero.life.HP==70,"взрыв на главном потоке");
                for (int i=0; i<120; i++) combat.Step(1f/30);
                Check(hero.life.HP<70,"сближение и ближний бой");
                combat.Respawn();
                Check(hero.life.HP==100 && combat.Enemy==null,"сброс стенда");
                log.AppendLine("PASS Смесь, пауза, масса, цель, пуля, взрыв и ближний бой");
            }
            finally { combat.Clear(); shots.Dispose(); particles.Dispose(); hero.Dispose(); }
        }
        finally { UnityEngine.Object.Destroy(lib); }
    }
}
