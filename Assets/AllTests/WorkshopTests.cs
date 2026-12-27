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
        WeaponEffectsTests.Run(lib,reg,log);
        var parts=new RunParts();
        parts.owned.Add(GunPart.Exchange);
        var build=new RunLoadout{rare=GunRelic.Exchange};
        using(var bench=new WeaponRange(lib,reg,build,parts,WeaponRange.Target.Stone))
        {
            bench.AimAt(66.5f/96,10.5f/32,false,false);
            bench.AimAt(66.5f/96,21.5f/32,false,true);
            Check(bench.Shoot(),"запуск пары обменника");
            bench.pair=true;
            for(int j=0;j<24;j++) bench.Tick(.04f);
            Check(bench.ShotsFired==2 && bench.gun.lastExchange?.result=="Области обменены" &&
                bench.world.g[bench.world.Idx(66,13,16)]==0 && bench.world.g[bench.world.Idx(66,24,16)]!=0,
                "два прицела на полигоне "+bench.gun.LastSwapStatus);
            log.AppendLine("PASS Две независимые точки прицела, пара и обмен края каменной стены на полигоне");
        }
        parts.owned.Add(GunPart.Compressor);
        build.rare=GunRelic.None;
        Check(build.SetShell(parts,0,GunCard.Compressor),"установка сжимателя из находок");
        using(var bench=new WeaponRange(lib,reg,build,parts,WeaponRange.Target.Armor))
        {
            var start=bench.TargetPosition;
            Check(bench.Shoot(),"сжиматель на полигоне");
            for(int j=0;j<12;j++) bench.Tick(.04f);
            Check(bench.Hits==1 && bench.Life.HP==77.5f && bench.TargetPosition.x<start.x &&
                bench.TargetPosition.y<start.y+1 && bench.world.rangeBodies && bench.View(false) && bench.View(true),
                $"притяжение манекена • {bench.Hits} / {bench.Life.HP} / {start} → {bench.TargetPosition}");
            log.AppendLine("PASS Сжиматель на полигоне • один удар по броне 22,5 HP, манекен движется к шару без выталкивания вверх");
        }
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
            foreach(var item in p.drops.Where(d=>d.component && !d.slot).Take(4))
            {
                if(item.Part==GunPart.Power) p.Apply(item);
                else p.bag.Add(item);
            }
            p.Apply(p.drops.First(d=>d.slot));
            p.Assemble(gun);
            p.bag.Add(new Relic {kind=Mutation.Reflex});
            p.bag.Add(new Relic {kind=Mutation.Armor});
            var discard=new Draft(p);
            discard.BreachPair();
            Check(discard.Choose(1,1) && !discard.Choose(2,2),"только оружейные награды");
            Check(!gun.fastReload && gun.Preview(1).round.power==108 && hero.life.settings.physical==0 &&
                p.bag.Count==3,"черновик изменил мир");
            var d=new Draft(p);
            d.BreachPair();
            Check(d.Choose(1,1) && d.Choose(1,0) && d.Choose(1,1) && d.Choose(2,1) && !d.Choose(2,1),"повторный выбор");
            Check(d.preview.Preview(0).round.ContactEnergy==108 && d.preview.Preview(1).round.ContactEnergy==144,"прогноз пары");
            Check(gun.Fire(out var old) && gun.Next==1 && d.Commit(gun),"монтаж в середине пары");
            Check(!d.Commit(gun) && !discard.Commit(gun) && gun.Next==1 && gun.fastReload && p.bag.Count==0 &&
                hero.life.settings.physical==0 && old.round.power==108 && gun.Shield && gun.blocks.Length==0 &&
                gun.programs[0].Length==1,"однократность, снимок и следующий патрон");
            Check(fp.HullDamage(32)==0 && fp.HullDamage(72)==0 && fp.HullDamage(96)==0 &&
                fp.HullDamage(108)==111 && fp.HullDamage(144)==147,"единицы урона оболочки");
            gun.Tick(.3f);
            Check(gun.Fire(out var second) && second.round.ContactEnergy==144,"второй выстрел");
            foreach(var mode in new[]{WeaponRange.Target.Armor,WeaponRange.Target.Dummy,WeaponRange.Target.Hull})
            {
                using var range=new WeaponRange(lib,reg,d.build,d.parts,mode);
                Check(range.Shoot(),"старт полигона");
                for(int i=0;i<15;i++) range.Tick(.04f);
                if(mode==WeaponRange.Target.Hull)
                    Check(range.WallDamage==111,"попадание в Hull "+range.WallDamage);
                else Check(range.Hits==1 && range.Life.HP==(mode==WeaponRange.Target.Armor ? 77.5f : 70),
                    "попадание по манекену "+range.Life.HP);
                Check(range.Shoot(),"второй патрон полигона");
                for(int i=0;i<15;i++) range.Tick(.04f);
                Check(mode==WeaponRange.Target.Hull ? range.Breached : range.Life.HP<40,"второй удар "+mode);
                Check(hero.life.HP==hero.life.Max && fp.count==0 && shooter.Shots.Count==0,"изоляция полигона");
            }
            log.AppendLine("PASS Полигон • пара, 111 единиц по Hull, пробой, манекен, броня и изоляция");
            float remaining=gun.Remaining;
            p.bag.Add(new Relic {fixedPart=GunPart.Fork});
            d=new Draft(p);
            Check(d.Choose(0,1),"развилка");
            d.build.manual=true;
            d.build.bypassBlock=0;d.build.bypassRound=1;
            for(int side=0;side<2;side++)
            {
                int split=d.Rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Split,4),new GunStep(GunOp.Fan)));
                d.Rack.Put(GunNode.Barrel,side,0,split);
            }
            int timer=d.Rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Timer),new GunStep(GunOp.Guide)));
            d.Rack.Put(GunNode.Barrel,1,1,timer);
            d.Refresh();
            Check(d.Commit(gun),"таймер");
            Check(gun.Remaining==remaining && gun.Build(0).Count==4 && gun.Preview(0).round.ImpactDamage==7.5f &&
                gun.Preview(1).Count==1 && gun.Build(1).blocks.Length==0,"обход, зарядка и деление");
            var timed=gun.Build(1).round;
            Check(timed.ContactEnergy==0 && timed.Energy(GunCard.Timer)==144,"ранний контакт таймера");
            p.bag.Add(new Relic{kind=Mutation.Recovery});
            d=new Draft(p);
            Check(d.Choose(0,1) && d.Commit(gun) && gun.Build(1).round.trigger==GunCard.Timer,"ручная программа затёрта");
            gun.Tick(2);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(Mathf.Approximately(gun.Remaining,.45f),"запасной ход");
            gun.Tick(1);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(gun.Remaining==.75f,"перезарядка перка");
            log.AppendLine("PASS Мастерская, отмена, однократное применение, ручная пара, таймер, развилка и резерв");

            p.bag.Add(new Relic{kind=Mutation.Heat});
            p.bag.Add(new Relic{kind=Mutation.Weight});
            p.bag.Add(new Relic{fixedPart=GunPart.LongScope});
            p.bag.Add(new Relic{fixedPart=GunPart.Damper});
            d=new Draft(p);
            Check(d.Choose(0,1) && d.Choose(1,1) && d.Choose(2,1) && d.Choose(3,1) &&
                d.Commit(gun) && gun.coldGrip && gun.brace && gun.CameraPan==3 && gun.damper,"модули");
            Check(hero.life.impulseScale==1,"изменены свойства героя");
            log.AppendLine("PASS Щит, цевьё, упор, прицел ×3 и амортизатор без усиления героя");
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

            Check(p.AwardShard(90001) && !p.AwardShard(90001),"одна награда за ID");
            var forge=new Draft(p);
            int id=forge.CreateArtifact(GunNode.Barrel);
            Check(id==p.RunArtifacts && forge.Rack.shards==0 && forge.CreateArtifact(GunNode.Barrel)<0,"расход осколка");
            var repeat=new Draft(p);
            Check(repeat.Rack.shards==1 && repeat.CreateArtifact(GunNode.Barrel)==id,"отмена создания");
            Check(repeat.Rack.items[id].Count==forge.Rack.items[id].Count,"число свойств после отмены");
            for(int j=0;j<forge.Rack.items[id].Count;j++)
                Check(forge.Rack.Step(id,j).Equals(repeat.Rack.Step(id,j)),"отмена не меняет результат");
            forge.build.manual=true;
            forge.Rack.Put(GunNode.Barrel,1,1,id);
            forge.Rack.Flip(id);
            forge.Refresh();
            Check(forge.Commit(gun) && !repeat.Commit(gun) && gun.rack.Reversed(id) &&
                gun.rack.At(GunNode.Barrel,1,1)==id && gun.rack.shards==0,"установка и расход один раз");
            var after=new Draft(p);
            after.Rack.Flip(id);
            Check(gun.rack.Reversed(id) && new Draft(p).Rack.Reversed(id),"примерка независима");
            log.AppendLine("PASS Осколки, создание, отмена, оборот и установка на одно дуло");

            projectiles.Clear();
            fp.Clear();
            var acid=lib.materials.FindIndex(m=>m.name=="Acid");
            var probe=new Shotgun(lib,reg){rack=new ArtifactRack()};
            int testId=probe.rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Trail,acid),new GunStep(GunOp.Split,4)));
            probe.rack.Put(GunNode.Barrel,0,0,testId);
            foreach(float expected in new[]{1f,4f})
            {
                var test=probe.Build(0);
                for(int j=0;j<test.Count;j++)
                    projectiles.Spawn(new Vector3(5,20,5+j),Vector3.right*160,default,test.Branch(j));
                projectiles.Step(.025f);
                Check(fp.count==4 && Mathf.Approximately(fp.InFlightMass(),expected),"сумма кислотного следа "+expected);
                projectiles.Clear();
                fp.Clear();
                probe.rack.Flip(testId);
            }
            log.AppendLine("PASS Физический след кислоты на четырёх траекториях 1 / 4");
            probe.rack.Clear();
            probe.programs[0]=new[]{GunCard.Water,GunCard.Open};
            var start=new Vector3(5.5f,24.5f,5.5f);
            projectiles.Spawn(start,Vector3.right*160,default,probe.Build(0).round);
            Check(projectiles.Count==0 && fp.count==1 && fp.InFlightMass()==1,"немедленный выпуск");
            fp.Clear();
            probe.programs[0]=new[]{GunCard.Water,GunCard.Timer,GunCard.Deposit};
            int wall=e.w.Idx(7,24,5);
            e.ops.Create(wall,1);
            projectiles.Spawn(start,Vector3.right*160,default,probe.Build(0).round);
            projectiles.Step(.02f);
            Check(projectiles.Count==1,"раннее препятствие сбросило таймер");
            for(int j=0;j<7;j++) projectiles.Step(.05f);
            Check(projectiles.Count==0 && e.w.g[e.w.Idx(6,24,5)]==reg.surfaces.water,"таймер у стены");
            e.ops.Clear(e.w.Idx(6,24,5));
            e.ops.Create(e.w.Idx(8,24,5),fp.hull);
            probe.programs[0]=new[]{GunCard.Sand,GunCard.Convert};
            projectiles.Spawn(start,Vector3.right*160,default,probe.Build(0).round);
            projectiles.Step(.02f);
            Check(e.w.g[wall]==GunMaterial.Resolve(GunCard.Sand,lib,reg) &&
                e.w.g[e.w.Idx(8,24,5)]==fp.hull && e.w.g[e.w.Idx(6,24,5)]==0,"превращатель, Hull и воздух");
            probe.programs[0]=new[]{GunCard.Stone};
            var far=probe.Build(0).round;
            far.range=2;
            projectiles.Spawn(start,Vector3.forward*160,default,far);
            projectiles.Step(.04f);
            Check(projectiles.Count==1,"удаление по дальности прицела");
            projectiles.Clear();
            log.AppendLine("PASS Выпуск, таймер у стены, превращатель и полёт вне дальности прицела");
        }
        finally {shooter.Dispose();hero.Dispose();}
    }
}
