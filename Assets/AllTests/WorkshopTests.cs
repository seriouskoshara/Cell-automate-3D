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

    static void CheckRange(MaterialLibrary lib,MaterialRegistry reg,StringBuilder log)
    {
        var catalog=new RangeCatalog(lib,reg);
        var all=catalog.pages.SelectMany(page=>page).ToArray();
        foreach(var item in all)
        {
            var sample=catalog.Build(item,0,item.coating);
            var shot=sample.Preview(0);
            Check(shot.Count>0 && sample.Manual,"сборка примера "+item.label);
            if(item.shell!=GunCard.Empty)
                Check(shot.round.payload==item.shell,"оболочка примера "+item.label);
        }
        var original=catalog.Build(all.First(i=>i.shell==GunCard.Buckshot));
        original.programs[0]=new[]{GunCard.Water,GunCard.Blast};
        original.effects[0]=reg.surfaces.fire;
        using(var range=new WeaponRange(lib,reg,original,WeaponRange.Target.Timber,1))
        {
            var copy=range.gun;
            Check(copy.Next==1 && copy.effects[0]==reg.surfaces.fire && copy.rack!=original.rack &&
                copy.blocks!=original.blocks && copy.programs[0]!=original.programs[0],"снимок сборки верстака");
            var random=UnityEngine.Random.state;
            Check(range.Shoot(Shotgun.Right) && range.shots.Count==9 && copy.Loaded==Shotgun.Left,
                "выбор правого ствола");
            range.Tick(.05f);
            Check(random.Equals(UnityEngine.Random.state),"генератор забега не меняется");
            range.Reload();
            for(int i=0;i<50;i++)range.Tick(.1f);
            Check(copy.Loaded==Shotgun.Both && copy.Remaining==0 && range.Shoot(Shotgun.Left),
                "зарядка и выстрел из левого ствола");
            Check(original.Loaded==Shotgun.Both && original.Spent==0 && original.Next==0 &&
                original.Remaining==0 && original.Recovery==0,"независимый боезапас");
        }
        var queue=new Shotgun(lib,reg){handControl=true};
        queue.Resize(4,2);
        queue.programs[2]=new[]{GunCard.Stone,GunCard.Buckshot};
        using(var range=new WeaponRange(lib,reg,queue,WeaponRange.Target.Stone,2))
        {
            Check(!range.gun.Manual && range.Shoot() && range.shots.Count==9 && range.gun.Next==3 &&
                queue.Next==0,"третий патрон очереди из песочницы");
        }
        foreach(var item in all.Where(i=>i.Pair))
        {
            using var range=new WeaponRange(lib,reg,catalog.Build(item),item.target,0);
            Check(range.Shoot(Shotgun.Left),"первый ствол • "+item.label);
            range.pair=true;
            for(int i=0;i<20 && range.pair;i++)range.Tick(.05f);
            Check(!range.pair && range.ShotsFired==2 && range.gun.Loaded==0,"связка • "+item.label);
        }
        log.AppendLine($"PASS Стрельбище • {all.Length} примеров, выбор ствола, перезарядка, изоляция");
    }

    internal static void Run(VillagePlan plan,MaterialLibrary lib,StringBuilder log)
    {
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        WeaponEffectsTests.Run(lib,reg,log);
        CheckRange(lib,reg,log);
        var parts=new RunParts();
        using(var bench=new WeaponRange(lib,reg,new RunLoadout(),parts,WeaponRange.Target.Resident))
        {
            Check(bench.View(false) && bench.Shoot() && bench.shots.Count==9,"дробь по жителю на полигоне");
            for(int j=0;j<14;j++) bench.Tick(.04f);
            Check(bench.Hits>=3 && bench.Tissue.Removed>0 && bench.Tissue.Hands<2 && bench.shots.limbCount>0 && bench.View(true),
                $"попадание в руку • цель {bench.aim}, {bench.Hits} попаданий, хватов {bench.Tissue.Hands}, маска {bench.Missing}, частей {bench.shots.limbCount}");
            log.AppendLine($"PASS Житель на полигоне • {bench.Hits} попаданий, выбито {bench.Tissue.Removed}, {bench.Injury}");
            for(int j=0;j<20;j++)bench.Tick(.04f);
            float volume=0;
            for(int i=0;i<bench.world.Length;i++)
                if(bench.world.g[i]==reg.blood)volume+=bench.world.mass[i];
            Check(reg.blood!=0 && volume>0,"жидкость после потери предплечья");
            log.AppendLine($"PASS Жидкая кровь на полигоне после отрыва руки • {volume:F3} кл. в сетке");
        }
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
            Check(bench.Hits==1 && bench.Life.HP==25 && bench.TargetPosition.x<start.x &&
                bench.TargetPosition.y<start.y+1 && bench.world.rangeBodies && bench.View(false) && bench.View(true),
                $"притяжение манекена • {bench.Hits} / {bench.Life.HP} / {start} → {bench.TargetPosition}");
            log.AppendLine("PASS Сжиматель на полигоне • один удар по броне 75 HP, манекен движется к шару без выталкивания вверх");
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
            // The dismemberment test must not put blood in the workshop's particle pool.
            p.Connect(e.w,reg,e.ops,hero,null,lib,null);
            p.Configure(new EvolutionSettings());
            p.CheckWoundedResident(log);
            p.Connect(e.w,reg,e.ops,hero,null,lib,shooter);
            hero.pos=new Vector3(12.5f,14,12.5f)*.25f;
            var pickup=new Relic{position=hero.Bounds.center+Vector3.right*1.65f,fixedPart=GunPart.Damper};
            Check(p.CanCollect(pickup),"подбор в открытом проходе");
            var barrier=Vector3Int.FloorToInt((hero.Bounds.center+pickup.position)*2);
            int stop=e.w.Idx(barrier.x,barrier.y,barrier.z);
            e.ops.Create(stop,GunMaterial.Resolve(GunCard.Stone,lib,reg));
            Check(!p.CanCollect(pickup),"подбор через стену");
            e.ops.Clear(stop);
            Check(p.CanCollect(pickup),"подбор через пролом");
            pickup.position=hero.pos+Vector3.right*3.1f;
            Check(!p.CanCollect(pickup),"дальность подбора");
            pickup.position=hero.Bounds.center+Vector3.down;
            barrier=Vector3Int.FloorToInt((hero.Bounds.center+pickup.position)*2);
            stop=e.w.Idx(barrier.x,barrier.y,barrier.z);
            e.ops.Create(stop,GunMaterial.Resolve(GunCard.Stone,lib,reg));
            Check(!p.CanCollect(pickup),"подбор через перекрытие");
            e.ops.Clear(stop);
            log.AppendLine("PASS Л05 расстояние, преграда, разрушение, перекрытие");
            RunTests.EquipBreach(p,false);
            p.Assemble(gun);
            var reload=new Relic {kind=Mutation.Reflex};
            Check(p.Apply(reload) && !p.Apply(reload) && p.Apply(new Relic {kind=Mutation.Armor}),"однократный подбор");
            var stale=new Draft(p);
            p.Apply(new Relic {fixedPart=GunPart.Blast});
            stale.BreachPair();
            Check(!stale.Commit(gun),"устаревший черновик");
            var discard=new Draft(p);
            discard.Rack.Toggle(6);
            discard.BreachPair();
            Check(!gun.fastReload && gun.Preview(1).round.ContactEnergy==144 && hero.life.settings.physical==0,
                "черновик изменил мир");
            var d=new Draft(p);
            d.BreachPair();
            Check(!d.Mount(6,GunNode.Barrel,0,0) && !d.Mount(0,GunNode.Barrel,1,1),"несовместимое гнездо");
            d.Rack.Toggle(6);
            d.Rack.Toggle(7);
            d.Refresh();
            Check(d.preview.fastReload && d.preview.Shield && !gun.fastReload,"примерка механизмов");
            d.Rack.Toggle(6);
            d.Refresh();
            Check(!d.preview.fastReload,"снятие механизма");
            d.Rack.Toggle(6);
            d.Refresh();
            Check(d.preview.Preview(0).round.ContactEnergy==108 && d.preview.Preview(1).round.ContactEnergy==144,"прогноз пары");
            using(var range=new DebrisRange(lib,reg,fp))
            {
                range.OpenWeapon(d.preview,1);
                var preview=range.bench.gun;
                Check(preview.fastReload && preview.Shield && preview.Next==1 && !gun.fastReload,
                    "примерка несохранённых деталей на полигоне");
                range.RequestShot();
                range.StepWeapon(.1f);
                Check(range.bench.ShotsFired==1 && d.preview.Next==0 && d.dirty && gun.Next==0 &&
                    !gun.fastReload && fp.count==0,"выстрел не меняет ни черновик, ни оружие забега");
            }
            Check(gun.Fire(out var old) && gun.Next==1 && d.Commit(gun),"монтаж в середине пары");
            Check(!d.Commit(gun) && !discard.Commit(gun) && gun.Next==1 && gun.fastReload && p.RunArtifacts==8 &&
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
                else Check(range.Hits==1 && range.Life.HP==(mode==WeaponRange.Target.Armor ? 25 : 0),
                    "попадание по манекену "+range.Life.HP);
                Check(range.Shoot(),"второй патрон полигона");
                for(int i=0;i<15;i++) range.Tick(.04f);
                Check(mode==WeaponRange.Target.Hull ? range.Breached : range.Life.Dead,"второй удар "+mode);
                Check(hero.life.HP==hero.life.Max && fp.count==0 && shooter.Shots.Count==0,"изоляция полигона");
            }
            log.AppendLine("PASS Полигон • пара, 111 единиц по Hull, пробой, манекен, броня и изоляция");
            float remaining=gun.Remaining;
            p.Apply(new Relic {fixedPart=GunPart.Fork});
            d=new Draft(p);
            d.build.Equip(GunPart.Fork);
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
            Check(gun.Remaining==remaining && gun.Build(0).Count==4 && gun.Preview(0).round.ImpactDamage==25 &&
                gun.Preview(1).Count==1 && gun.Build(1).blocks.Length==0,"обход, зарядка и деление");
            var timed=gun.Build(1).round;
            Check(timed.ContactEnergy==0 && timed.Energy(GunCard.Timer)==144,"ранний контакт таймера");
            p.Apply(new Relic{kind=Mutation.Recovery});
            d=new Draft(p);
            d.Rack.Toggle(d.Rack.items.Count-1);
            d.Refresh();
            Check(d.Commit(gun) && gun.Build(1).round.trigger==GunCard.Timer,"ручная программа затёрта");
            gun.Tick(2);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(Mathf.Approximately(gun.Remaining,.45f),"запасной ход");
            gun.Tick(1);
            hero.life.Hit(new ActorHit(3,DamageType.Physical,"проверка"));
            gun.Reload();
            Check(gun.Remaining==.75f,"перезарядка перка");
            log.AppendLine("PASS Мастерская, отмена, однократное применение, ручная пара, таймер, развилка и резерв");

            p.Apply(new Relic{kind=Mutation.Heat});
            p.Apply(new Relic{kind=Mutation.Weight});
            p.Apply(new Relic{fixedPart=GunPart.LongScope});
            p.Apply(new Relic{fixedPart=GunPart.Damper});
            d=new Draft(p);
            d.Rack.Toggle(d.Rack.items.Count-2);
            d.Rack.Toggle(d.Rack.items.Count-1);
            d.build.Equip(GunPart.LongScope);
            d.build.Equip(GunPart.Damper);
            d.Refresh();
            Check(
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
            var move=new Draft(p);
            var one=new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Return));
            int a=move.Rack.Add(one),b=move.Rack.Add(one);
            Check(a!=b && move.Mount(a,GunNode.Barrel,0,2) && move.Mount(b,GunNode.Barrel,1,2) &&
                move.Mount(a,GunNode.Barrel,1,2) && move.Rack.At(GunNode.Barrel,0,2)==b &&
                move.Rack.At(GunNode.Barrel,1,2)==a,"обмен одинаковых пластин");
            move.Rack.Flip(a);move.Rack.Flip(a);
            Check(!move.Rack.Reversed(a)&&move.Rack.Step(a,0).op==GunOp.Return &&
                move.Mount(-1,GunNode.Barrel,1,2)&&move.Rack.At(GunNode.Barrel,1,2)==-1,"снятие и переворот");
            log.AppendLine("PASS Л02–Л04 один экземпляр, две одинаковые пластины, обмен и снятие");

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
