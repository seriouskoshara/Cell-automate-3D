using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Контрольные значения С01 с учётом текущего темпа движения.
    // Не выводить ожидания из каталога или из расчёта модификаторов.
    static void Same(float actual,float expected,string parameter)
    {
        if(!(Mathf.Abs(actual-expected)<.0001f))
            throw new InvalidOperationException($"{parameter}: {actual} вместо {expected}");
    }

    internal static void CheckBaseline(StringBuilder report)
    {
        void Sample(Species kind,int root,float hp,float diameter,float height,float mass,float speed,float force)
        {
            var c=new Creature {kind=kind,id=root,root=root};
            Size(c);
            string key=$"{kind}/{root}";
            Same(c.life.Max,hp,key+" HP");
            Same(c.diameter,diameter,key+" диаметр");
            Same(c.height,height,key+" высота");
            Same(c.mass,mass,key+" масса");
            Same(c.speed,speed,key+" скорость");
            Same(c.force,force,key+" сила");
            Same(c.attackDelay,1.2f,key+" период");
            report.AppendLine(FormattableString.Invariant(
                $"С01 {key} HP={c.life.Max} cells={c.diameter}x{c.height} mass={c.mass:F6} speed={c.speed} force={c.force} delay={c.attackDelay}"));
            c.life.SetFraction(.375f);
            c.generation=1;
            c.traits.AddRange(new[]{Mutation.Haste,Mutation.Haste,Mutation.Weight,Mutation.Vitality,
                Mutation.Strength,Mutation.Reflex,Mutation.Armor});
            Stats(c);
            Same(c.life.Max,hp*.945f,key+" максимум");
            Same(c.life.HP/c.life.Max,.375f,key+" доля");
            Same(c.force,force*1.04f,key+" удар");
            Same(c.mass,Mathf.Max(.12f,mass*.91f),key+" масса потомка");
            Same(c.speed,speed*1.54f,key+" скорость потомка");
            Same(c.attackDelay,.96f,key+" рефлексы");
            Same(c.life.settings.physical,.14f,key+" броня");
            int deaths=0;
            c.life.Died+=_=>deaths++;
            c.life.Hit(new ActorHit(5000,DamageType.Physical,"С01"));
            Stats(c);
            c.life.Hit(new ActorHit(5000,DamageType.Physical,"С01"));
            if(!c.life.Dead || deaths!=1) throw new InvalidOperationException(key+" повторная смерть");
        }
        Sample(Species.Human,3,80,4.8f,13.2f,.5866667f,2.08f,8);
        Sample(Species.Human,1,100,6,14.4f,1,1.92f,10);
        Sample(Species.Human,2,150,6.8f,15.6f,1.56f,1.68f,12);
        var catalog=new VillageCatalog().Snapshot();
        foreach(int root in new[]{3,1,2})
        {
            var c=new Creature {kind=Species.Human,id=root,root=root,resident=new Resident {settings=catalog}};
            Size(c);
            Same(c.speed,root==3?4.16f:root==1?3.76f:3.36f,"Скорость заражённого "+root);
            Same(ContactDamage(c),c.profile.force,"Удар кулаком");
            foreach(var (kind,hits) in new[]{(ToolKind.Knife,3),(ToolKind.Rake,3),(ToolKind.Shovel,2),
                (ToolKind.Axe,1),(ToolKind.Fork,1),(ToolKind.Scythe,1)})
            {
                c.tool=new Implement(1,kind,default);
                var target=new ActorLife();
                for(int i=1;i<=hits;i++)
                {
                    target.Hit(new ActorHit(ContactDamage(c),DamageType.Physical,kind.ToString()));
                    if(target.Dead!=(i==hits)) throw new InvalidOperationException($"Порог урона {kind}, комплекция {root}, удар {i}");
                }
            }
        }
        report.AppendLine("PASS Ближний бой против 100 HP • три комплекции, нож и грабли 3, лопата 2, топор, вилы и коса 1");
        Sample(Species.Dog,1,90,3,4,.12f,3.44f,12);
        Sample(Species.Dog,2,140,3,5,.15f,3.2f,16);
        Sample(Species.Dog,3,55,2,3,.12f,3.68f,9);
        Sample(Species.Bull,1,1100,7,11,4,2.4f,40);
        Sample(Species.Crow,1,8,2,2,.12f,5,4);
        report.AppendLine("PASS С01 База трёх жителей, трёх собак, быка и вороны, наследование, доля HP, смерть");
    }

    internal static void CheckProfiles(StringBuilder report)
    {
        int count=0;
        foreach(Species kind in Enum.GetValues(typeof(Species)))
        {
            count++;
            for(int root=1;root<=3;root++)
            {
                var c=new Creature {kind=kind,id=root,root=root};
                Size(c);
                var p=c.profile;
                bool charge=kind is Species.Bull or Species.Ram or Species.Boar or Species.Buck;
                bool jump=kind is Species.Cat or Species.Goat or Species.Kid or Species.Rabbit;
                if(p.kind!=kind || p.health<=0 || p.diameter<=0 || p.height<=0 || p.force<=0 ||
                   p.speed<=0 || p.mass<.12f || p.CanShoot!=(kind==Species.Human) ||
                   p.CanDive!=(kind==Species.Crow) || p.CanCharge!=charge || p.JumpsObstacles!=jump)
                    throw new InvalidOperationException("С02 профиль "+kind);
                Same(p.sight,kind==Species.Human?29:kind==Species.Crow?26:18,"С02 обзор");
                Same(CreatureProfile.Windup(kind),kind==Species.Human?.32f:
                    charge || kind is Species.Cow or Species.Horse?.4f:.21f,"С02 замах");
                Stats(c);
                Same(c.life.Max,p.health,"С02 HP");
                Same(c.speed,p.speed,"С02 скорость");
                Same(c.mass,p.mass,"С02 масса");
                Same(c.force,p.force,"С02 сила");
                Same(c.life.settings.physical,kind==Species.Boar?.25f:0,"С02 броня");
                Same(c.life.settings.fire,kind is Species.Ram or Species.Sheep?-.5f:0,"С02 огонь");
            }
        }
        report.AppendLine($"PASS С02 Профили видов — {count}, комплекции, защита, обзор и применимость действий");
    }

    void CheckPace(StringBuilder report)
    {
        // Один и тот же ровный пол и фиксированная секунда. Без случайных решений ИИ.
        foreach(var kind in new[]{Species.Human,Species.Dog,Species.Bull})
        {
            var c=new Creature {kind=kind,id=1,root=1};
            Size(c);
            var b=c.body=CreateBody(c);
            try
            {
                b.pos=new Vector3(24.5f,5,44.5f)*vs;
                var origin=b.pos;
                const float dt=.02f;
                for(int i=0;i<50;i++) b.Step(dt,0,vs,1,0,false);
                float travelled=Flat(b.pos-origin).magnitude;
                Same(travelled,kind==Species.Human?1.92f:kind==Species.Dog?3.44f:2.4f,"С01 движение "+kind);
                report.AppendLine(FormattableString.Invariant($"С01 {kind} 50 x 20 ms = {travelled:F5} m"));
                if(kind==Species.Bull)
                {
                    c.charge=-2;
                    c.visible=true;
                    c.lastSeen=b.pos+Vector3.right*5;
                    Vector3 direction=Vector3.zero;
                    AnimalMotion(c,ref direction,dt);
                    Same(b.walkSpeed,6.3f,"С01 разгон быка");
                    Same(c.charge,.95f,"С01 длительность тарана");
                }
            }
            finally { b.Dispose(); }
        }
        report.AppendLine("PASS С01 Перемещение за секунду, скорость и длительность тарана");
    }

    internal void CheckStatOrder(VillagePopulation reversed,StringBuilder report)
    {
        var first=new List<StatStep>();
        var second=new List<StatStep>();
        foreach(var c in all)
        {
            var other=reversed.all.Single(a=>a.id==c.id);
            Explain(c,first);
            reversed.Explain(other,second);
            if(!first.SequenceEqual(second) || first.Any(s=>s.stat==Stat.Reach) ||
                first.GroupBy(s=>(s.stat,s.source,s.key)).Any(g=>g.Count()!=1))
                throw new InvalidOperationException("С03 порядок, дубликат или выгруженное тело "+c.id);
            Same(first.Last(s=>s.stat==Stat.Speed).after,c.speed,"С03 сохранённая скорость");
            Same(first.Last(s=>s.stat==Stat.Health).after,c.life.Max,"С03 сохранённый максимум");
        }
        report.AppendLine($"PASS С03 Обратный обход {all.Count} особей, повтор импульса, уникальность источников");
    }

    void CheckModifiers(StringBuilder report)
    {
        var steps=new List<StatStep>();
        void Check(bool ok,string detail)
        {
            if(!ok) throw new InvalidOperationException("С03 "+detail);
        }
        void Value(Stat stat,float expected) =>
            Same(steps.Last(s=>s.stat==stat).after,expected,"С03 "+stat);
        var c=new Creature {kind=Species.Human,id=1,root=1,generation=1,anger=5,furious=true,
            friends=7,skill=Skill.Hunter,rifle=new Rifle(1,default),intent=Intent.Patrol};
        c.traits.AddRange(new[]{Mutation.Haste,Mutation.Haste,Mutation.Vitality,Mutation.Strength,
            Mutation.Armor,Mutation.Recovery,Mutation.Reflex,Mutation.Proliferation});
        Size(c,.375f);
        c.body=CreateBody(c);
        try
        {
            float hp=c.life.HP;
            Explain(c,steps);
            Value(Stat.Speed,1.92f*1.1f*1.4f*1.6f*.42f);
            Value(Stat.ContactDamage,10*.8f*1.3f*1.8f*1.7f);
            Value(Stat.Period,.96f);
            Value(Stat.Sight,34);
            Value(Stat.Recovery,1);
            Value(Stat.Division,.015f);
            Value(Stat.Spread,1.5f);
            Value(Stat.Memory,16);
            Check(steps.Single(s=>s.stat==Stat.Speed && s.source==StatSource.Trait).level==2 &&
                  steps.Single(s=>s.stat==Stat.Speed && s.source==StatSource.Anger).seconds==5,
                  "уровень и срок");
            var initial=steps.ToArray();
            c.traits.Reverse();
            Stats(c);
            Explain(c,steps);
            Explain(c,steps);
            Check(initial.SequenceEqual(steps) && c.life.HP==hp && c.anger==5,"повторное чтение");
            foreach(var s in steps.Where(s=>s.stat==Stat.Speed))
                report.AppendLine(FormattableString.Invariant(
                    $"С03 Speed {s.source}/{s.key} {s.op} {s.operand:G6} {s.before:G6} → {s.after:G6}"));

            c.traits.Remove(Mutation.Haste);
            Stats(c);
            Explain(c,steps);
            Value(Stat.Speed,1.92f*1.1f*1.2f*1.6f*.42f);
            Check(initial.Where(s=>s.stat!=Stat.Speed).SequenceEqual(steps.Where(s=>s.stat!=Stat.Speed)),
                "снятие уровня затронуло другие характеристики");
            c.traits.Remove(Mutation.Haste);
            c.traits.Remove(Mutation.Vitality);
            Stats(c);
            c.anger=0;
            c.memory=2;
            c.intent=Intent.Pursue;
            Explain(c,steps);
            Value(Stat.Recovery,0);
            Value(Stat.Speed,1.92f*1.1f*1.12f);
            Value(Stat.ContactDamage,10*.8f*1.3f*1.7f);
            Same(c.life.HP/c.life.Max,.375f,"С03 снятие живучести");
            Check(!steps.Any(s=>s.source==StatSource.Anger ||
                s.stat==Stat.Speed && s.source==StatSource.Trait),"снятый источник");

            for(int i=0;i<20;i++) c.traits.Add(Mutation.Proliferation);
            for(int i=0;i<15;i++) c.traits.AddRange(new[]{Mutation.Haste,Mutation.Reflex,Mutation.Armor,
                Mutation.Heat,Mutation.Insulation,Mutation.Breath,Mutation.BlastGuard,Mutation.ChemicalGuard});
            Stats(c);
            c.anger=2;
            var layer=c.life.surface;
            var catalog=registry.surfaces;
            layer.Touch(catalog.water);
            for(int i=0;i<30;i++) layer.Tick(c.life,catalog,1f/30,default);
            Explain(c,steps);
            Same(c.speed,8.448f,"С03 ускорение XV");
            Check(layer.Walk<1 && steps.Any(s=>s.stat==Stat.WalkFactor &&
                s.source==StatSource.Coating && s.key==catalog.water),"материал покрытия");
            Value(Stat.WalkFactor,layer.Walk);
            Value(Stat.Speed,13.5168f*layer.Walk);
            Value(Stat.Physical,2.24f);
            Value(Stat.Division,.115f);
            Value(Stat.Fire,3.75f);
            Value(Stat.Blast,3);
            Value(Stat.Electric,3);
            Value(Stat.Chemical,3);
            Value(Stat.Suffocation,3);
            float before=c.life.HP;
            foreach(DamageType type in Enum.GetValues(typeof(DamageType)))
            {
                Check(c.life.settings.Resistance(type)>1,"обрезано сопротивление "+type);
                c.life.Hit(new ActorHit(20,type,"С03"));
                Same(c.life.HP,before,"С03 иммунитет без лечения");
            }
            Value(Stat.Windup,c.attackDelay*.55f);
            layer.Clear();
            Explain(c,steps);
            Value(Stat.Speed,13.5168f);
            Check(!steps.Any(s=>s.source==StatSource.Coating),"смытое покрытие");
            var start=c.body.pos=new Vector3(24.5f,5,44.5f)*vs;
            c.body.walkSpeed=WalkSpeed(c);
            for(int i=0;i<25;i++) c.body.Step(.02f,0,vs,1,0,false);
            float distance=Flat(c.body.pos-start).magnitude;
            Same(distance,6.7584f,"С03 быстрое перемещение");
            report.AppendLine(FormattableString.Invariant(
                $"С03 Haste XV {c.speed:G6} m/s, Anger {c.body.walkSpeed:G6} m/s, 25 x 20 ms = {distance:F5} m"));
        }
        finally { c.body.Dispose(); }

        var bull=new Creature {kind=Species.Bull,root=1,charge=.75f};
        bull.traits.AddRange(new[]{Mutation.Weight,Mutation.Weight});
        Size(bull);
        bull.body=CreateBody(bull);
        try
        {
            Explain(bull,steps);
            Value(Stat.Speed,6.3f);
            Value(Stat.ChargeTime,.95f);
            Value(Stat.Push,21.6f);
            var victim=new ActorLife();
            victim.Hit(new ActorHit(1,DamageType.Physical,"С03",default,Vector3.right*3*bull.mass));
            Same(victim.impulse.x,21.6f,"С03 переданный импульс");
            Check(!steps.Any(s=>s.stat is Stat.DiveSpeed or Stat.Spread),"лишние действия быка");
        }
        finally { bull.body.Dispose(); }

        var dog=new Creature {kind=Species.Dog,root=2,id=4,legacyDamage=true};
        Size(dog);
        Explain(dog,steps);
        var build=steps.Single(s=>s.stat==Stat.Speed && s.source==StatSource.Build);
        Check(build.key==2 && build.before==3.44f && build.after==3.2f && dog.speed==build.after,
            "комплекция унаследована по корню");
        Value(Stat.Sight,18);
        Check(!steps.Any(s=>s.source==StatSource.Skill),"навык стрелка у собаки");

        dog.body=CreateBody(dog);
        try
        {
            dog.missing=1<<8;
            Explain(dog,steps);
            Value(Stat.Speed,3.2f*.53f);
            Same(WalkSpeed(dog),3.2f*.53f,"С03 опора на конечности");
        }
        finally { dog.body.Dispose();dog.body=null; }
        dog.storedPace=.53f;
        Same(WalkSpeed(dog),3.2f*.53f,"С03 прежняя скорость после выгрузки");

        var crow=new Creature {kind=Species.Crow,root=1,anger=3,friends=2};
        crow.traits.AddRange(new[]{Mutation.Haste,Mutation.Haste});
        Size(crow);
        Explain(crow,steps);
        Value(Stat.DiveSpeed,7);
        Value(Stat.DiveRecovery,4);
        Value(Stat.ContactDamage,4);
        Check(!steps.Any(s=>s.stat is Stat.Windup or Stat.Spread or Stat.ChargeTime or Stat.WalkFactor),
            "лишние действия вороны");
        report.AppendLine("PASS С03 Уровни без потолка, снятие эффекта, срок, гнев, группа, вода, таран, пикирование");
    }
}
