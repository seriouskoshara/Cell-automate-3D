using System;
using System.Linq;
using System.Text;
using UnityEngine;
using Relic = VillagePopulation.Relic;
using Draft = VillagePopulation.Draft;

internal static class WorkshopTests
{
    static void Check(bool ok,string name)
    {
        if(!ok) throw new InvalidOperationException("Мастерская • "+name);
    }

    internal static void Run(VillagePlan plan,MaterialLibrary lib,StringBuilder log)
    {
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var e=new TestFixture(reg,777,1,3,6,30).Make(48,32,48);
        var fp=new FreeParticles(e.w,e.ops,reg,64);
        fp.SetLibrary(lib);
        var hero=new PlayerController(e.w,reg);
        var shooter=new Shooter(e.w,reg,fp,hero,null,e.ops,lib);
        using var p=new VillagePopulation(plan,.25f);
        try
        {
            shooter.ResetRun();
            var gun=shooter.RunGun;
            p.Connect(e.w,reg,e.ops,hero,null,lib,shooter);
            p.Apply(p.drops.First(d=>d.slot),false);
            p.Assemble(gun);
            p.bag.AddRange(p.drops.Where(d=>d.component && !d.slot).Take(4));
            p.bag.Add(new Relic {kind=Mutation.Reflex});
            p.bag.Add(new Relic {kind=Mutation.Armor});
            var discard=new Draft(p);
            discard.BreachPair();
            Check(discard.Choose(4,1) && discard.Choose(5,2),"назначение наград");
            Check(!gun.fastReload && gun.Preview(0).round.power==32 && hero.life.settings.physical==0 &&
                p.bag.Count==6,"черновик изменил мир");
            var d=new Draft(p);
            d.BreachPair();
            Check(d.Choose(4,2) && d.Choose(4,1) && d.Choose(5,2) && !d.Choose(5,2),"повторный выбор");
            Check(d.preview.Preview(0).round.ContactEnergy==108 && d.preview.Preview(1).round.ContactEnergy==144,"прогноз пары");
            Check(gun.Fire(out var old) && gun.Next==1 && d.Commit(gun),"монтаж в середине пары");
            Check(!d.Commit(gun) && !discard.Commit(gun) && gun.Next==1 && gun.fastReload && p.bag.Count==0 &&
                hero.life.settings.physical==.1f && old.round.power==32,"однократность, снимок и следующий патрон");
            Check(fp.HullDamage(32)==0 && fp.HullDamage(72)==0 && fp.HullDamage(96)==0 &&
                fp.HullDamage(108)==111 && fp.HullDamage(144)==147,"единицы урона оболочки");
            gun.Tick(.3f);
            Check(gun.Fire(out var second) && second.round.ContactEnergy==144,"второй выстрел");
            var dummy=new BenchTarget();
            dummy.Reset(true);
            dummy.Hit(second.round,lib,reg);
            Check(dummy.life.HP==37.5f && hero.life.HP==hero.life.Max,"манекен с бронёй или урон герою");
            dummy.Reset(false);
            dummy.Hit(second.round,lib,reg);
            Check(dummy.life.HP==30,"урон манекену без брони");
            float remaining=gun.Remaining;
            p.bag.Add(new Relic {split=true});
            p.bag.Add(new Relic {fixedPart=GunPart.Fork});
            p.bag.Add(new Relic {kind=Mutation.Detonation});
            d=new Draft(p);
            Check(d.Choose(0,1) && d.Choose(1,1) && d.Choose(2,1),"каталог");
            d.build.bypassBlock=0;d.build.bypassRound=1;
            Check(d.build.SetCard(d.parts,1,1,GunCard.Timer) && d.Commit(gun),"таймер");
            Check(gun.Remaining==remaining && gun.Build(0).Count==4 && gun.Preview(0).round.ImpactDamage==7.5f &&
                gun.Preview(1).Count==1 && gun.Build(1).blocks[0]==BarrelBlock.Empty,"обход, зарядка и деление");
            var timed=gun.Build(1).round;
            Check(timed.ContactEnergy==48 && timed.Energy(GunCard.Timer)==96,"ранний контакт таймера");
            p.bag.Add(new Relic{kind=Mutation.Recovery});
            d=new Draft(p);
            Check(d.Choose(0,1) && d.Commit(gun) && gun.programs[1][1]==GunCard.Timer,"ручная программа затёрта");
            gun.Tick(2);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(Mathf.Approximately(gun.Remaining,.45f),"запасной ход");
            gun.Tick(1);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(gun.Remaining==.75f,"перезарядка перка");
            log.AppendLine("PASS Мастерская, отмена, однократное применение, ручная пара, таймер, развилка и резерв");

            var f=new Relic{kind=Mutation.Emitter,substance=reg.surfaces.water};
            p.bag.Add(f);
            p.bag.Add(new Relic{kind=Mutation.Heat});
            p.bag.Add(new Relic{kind=Mutation.Weight});
            p.bag.Add(new Relic{kind=Mutation.Armor});
            hero.life.surface.Coat(reg.surfaces.fire,.5f);
            d=new Draft(p);
            Check(d.Choose(0,2) && d.Choose(1,1) && d.Choose(2,2) && d.Choose(3,1) &&
                d.Commit(gun),"эффекты");
            Check(hero.life.surface[reg.surfaces.fire]==0 && gun.Shield && gun.coldGrip &&
                hero.life.impulseScale==.75f,"очищение, щит, цевьё, масса");
            p.bag.Add(f);
            p.bag.Add(new Relic{kind=Mutation.Weight});
            d=new Draft(p);
            Check(d.Choose(0,1) && d.Choose(1,1) && d.Commit(gun) &&
                gun.Preview(1).round.trail==GunMaterial.Trail(f.substance) && gun.brace,"след и упор");
            log.AppendLine("PASS Полигон с бронёй и без, щит, смыв, след, масса и упор");
            var rare=new Shotgun(lib,reg){relic=GunRelic.Sample};
            byte oil=GunMaterial.Resolve(GunCard.Oil,lib,reg);
            int at=e.w.Idx(15,14,15);
            e.ops.Create(at,oil);
            var projectiles=shooter.Shots;
            projectiles.owner=rare;
            Check(rare.Fire(out var first),"первый выстрел");
            projectiles.Spawn(new Vector3(12,14.5f,15.5f),Vector3.right*160,Vector3.right*32,first.round);
            projectiles.Step(.04f);
            Check(rare.sample==oil && rare.Preview(1).round.body==GunMaterial.Body(oil),"захват масла в полёте");
            rare.Tick(.3f);
            Check(rare.Fire(out var copy) && copy.round.materialId==oil && rare.sample==0,"образец на один выстрел");
            rare.Tick(2);
            rare.Fire(out var current);
            rare.Contact(first.round,Vector3.one,oil);
            Check(rare.sample==0,"запоздалый слепок");
            rare.relic=GunRelic.Mark;
            rare.Reload();rare.Tick(2);
            rare.Fire(out var marked);
            rare.Contact(marked.round,Vector3.right,0);
            rare.Contact(marked.round,Vector3.up,0);
            Check(rare.mark==Vector3.right,"метка сместилась");
            rare.Reload();
            Check(!rare.mark.HasValue,"метка пережила перелом");
            log.AppendLine("PASS Слепок при прямом контакте, отсечение старой серии, неподвижная зарубка");
        }
        finally {shooter.Dispose();hero.Dispose();}
    }
}
