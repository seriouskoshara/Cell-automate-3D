using System;
using System.Text;
using UnityEngine;

internal static class WeaponEffectsTests
{
    static void Check(bool value,string label)
    {
        if(!value) throw new InvalidOperationException("ТОЗ • "+label);
    }

    internal static void Run(MaterialLibrary lib,MaterialRegistry reg,StringBuilder report)
    {
        ImpactWaveTests.Run(lib,reg);
        report.AppendLine("PASS Ударная волна • деформация, пересечение, пробоина и попадание в жителя без волны");
        FreeParticles.TestDebrisMotion(lib,reg);
        report.AppendLine("PASS Полигон • повтор, отскок, скольжение, опора, столкновения и возврат вещества");
        Neon(lib,reg,report);
        byte stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        byte sand=GunMaterial.Resolve(GunCard.Sand,lib,reg);
        byte water=reg.surfaces.water;
        var start=new Vector3(7.5f,14.5f,16.5f);
        var gun=new Shotgun(lib,reg){shells=new[]{GunCard.Blast,GunCard.Deposit},rack=new ArtifactRack()};
        void Mount(GunNode node,int slot,params GunStep[] ops)
        {
            gun.rack.Put(node,0,slot,gun.rack.Add(new GunArtifact(node,ops)));
        }

        Mount(GunNode.Receiver,0,new(GunOp.Mass,2),new(GunOp.Strength,2),new(GunOp.Stability,2),new(GunOp.Elasticity,2));
        Mount(GunNode.Receiver,1,new(GunOp.Duration,2),new(GunOp.Rate,2),new(GunOp.Coating,2),new(GunOp.Volume,2));
        Mount(GunNode.Barrel,0,new(GunOp.Timer),new(GunOp.SideTrail,water),new(GunOp.Split,4),new(GunOp.Merge));
        var shot=gun.Build(0);
        var r=shot.round;
        Check(shot.Count==1 && r.ImpactDamage==100 && r.radius==4 && r.volume==2 && r.power==64 &&
            r.Mass==2 && r.toughness==lib.materials[stone].ImpactStrength*2 && r.spread==.6f &&
            r.elasticity==.6f && r.TimerSeconds==.6f && r.Rate==2 && r.Coating==2,"свойства колодки и слияние");
        float amount=0;
        foreach(var trace in r.trails) { Check(trace.side,"боковой след");amount+=trace.amount; }
        Check(amount==1,"сумма доз после слияния");
        gun.rack.Clear();
        Mount(GunNode.Barrel,0,new(GunOp.Amplify),new(GunOp.Multiply,2),new(GunOp.Ring),new(GunOp.Rotate));
        Mount(GunNode.Barrel,1,new(GunOp.Sequence),new(GunOp.RandomSubset),new(GunOp.Spiral));
        shot=gun.Build(0);
        int spirals=0;
        for(int i=0;i<shot.Count;i++)
        {
            var b=shot.Branch(i);
            if(b.spiral) spirals++;
            Check(Mathf.Approximately(b.delay,i*.055f),$"задержка ветви {i} • {b.delay}");
            Check(b.spiral==gun.Build(0).Branch(i).spiral,$"воспроизводимость ветви {i}");
        }
        var offset=shot.SplitOffset(0);
        Check(shot.Count==4 && spirals>0 && spirals<4 && offset.x>0 && offset.y>0,"кольцо и случайная часть");
        Mount(GunNode.Barrel,2,new(GunOp.Mirror),new(GunOp.Jitter));
        var reflected=gun.Build(0);
        var mirror=reflected.SplitOffset(0);
        Check(Mathf.Approximately(mirror.x,-offset.x) && Mathf.Approximately(mirror.y,offset.y) &&
            reflected.Branch(0).delay>0,"зеркало и задержка");
        report.AppendLine("PASS Колодка, усиление следующего блока, слияние, выбор ветвей, кольцо, поворот, зеркало и задержки");

        gun.rack.Clear();
        Mount(GunNode.Barrel,0,new(GunOp.Multiply,2),new(GunOp.Alternate),new(GunOp.Amplify),new(GunOp.Multiply,2));
        Check(gun.Build(0).Count==5,"усилитель изменил невыбранную ветвь");
        gun.rack.Clear();
        Mount(GunNode.Barrel,0,new(GunOp.OnImpact),new(GunOp.Amplify),new(GunOp.Split,4));
        shot=gun.Build(0);
        Check(shot.Count==1 && shot.round.onImpact.Length==2,"усилитель преждевременно запустил стадию");
        report.AppendLine("PASS Усиление только выбранных ветвей и двух отложенных операций");

        var w=new VoxelWorld(96,32,32);
        var ops=new CellOperations(w){previewOnly=true};
        ops.SetKinds(reg.kind);
        var particles=new FreeParticles(w,ops,reg,1024);
        particles.SetLibrary(lib);
        var proj=new Projectiles(w,reg,particles,ops,lib);
        int At(int x,int y=14,int z=16)=>w.Idx(x,y,z);
        byte Cell(int x)=>w.g[At(x)];
        void Reset()
        {
            proj.Clear();
            particles.Clear();
            gun.rack.Clear();
            for(int y=7;y<=21;y++)
            for(int x=9;x<=25;x++)
            for(int z=9;z<=23;z++)
                if(w.g[At(x,y,z)]!=0) ops.Clear(At(x,y,z));
            ops.Create(At(16),stone);
            ops.Create(At(18),particles.hull);
        }
        void Fire(GunCard shell,byte material)
        {
            gun.shells[0]=shell;
            gun.programs[0][0]=GunMaterial.Body(material);
            var round=gun.Build(0).round;
            proj.Spawn(start,Vector3.right*round.speed,start+Vector3.right*80,round);
            proj.Step(.04f);
            proj.Step(.025f);
            Check(Cell(18)==particles.hull,"защита Hull при "+shell);
        }
        try
        {
            Reset();
            ops.Clear(At(16));
            w.panes=new WindowPanes(w,new[]{new BoundsInt(16,12,16,1,9,1)});
            w.panes.Refresh();
            Fire(GunCard.Convert,sand);
            Check(!w.PaneAt(At(16)) && Cell(16)==sand && w.g[At(16,20)]==reg.glass,"локальное превращение окна");
            w.panes=null;
            var model=ScriptableObject.CreateInstance<BlockModel>();
            model.library=lib;
            var cube=new BlockModel.Block {materialId=stone,divisions=16};
            model.blocks.Add(cube);
            var far=cube;
            far.min=Vector3.up;
            model.blocks.Add(far);
            var subject=new PlayerController(w,reg,model,fitPlayer:false);
            try
            {
                var actor=subject.Actor;
                var point=actor.Surfaces[0].transform.TransformPoint(cube.Centroid);
                subject.life.substances.Convert(actor,point,.05f,sand,lib);
                Check(subject.life.substances.At(cube)==sand && subject.life.substances.At(far)==0 &&
                    model.blocks[0].materialId==stone,"превращение в общей модели");
                actor.Rebuild();
                var colors=actor.Surfaces[0].sharedMesh.colors32;
                Check(Array.Exists(colors,color=>color.Equals((Color32)lib.materials[sand].color)),"материал после смены позы");
            }
            finally {subject.Dispose();UnityEngine.Object.Destroy(model);}
            report.AppendLine("PASS Превращение части окна и мелкой сетки актёра без изменения общего шаблона");
            Reset();
            Fire(GunCard.Displacer,sand);
            Check(Cell(16)==sand && particles.count==1 && particles.Substance(0)==stone,"выброс камня");
            Reset();
            ops.Create(At(17),sand);
            ops.Create(At(16,15),reg.glass);
            Fire(GunCard.Absorber,stone);
            Check(Cell(16)==0 && Cell(17)==sand && w.g[At(16,15)]==0,"поглощение твёрдых по классу");
            foreach(var kind in new[]{MatKind.Powder,MatKind.Liquid,MatKind.Gas,MatKind.Effect})
            {
                Reset();
                byte id=(byte)lib.materials.FindIndex(m=>m.kind==kind);
                Check(id!=0 && id<reg.n,"класс в библиотеке "+kind);
                ops.Create(At(16),id);
                ops.Create(At(17),stone);
                Fire(GunCard.Absorber,id);
                Check(Cell(16)==0 && Cell(17)==stone,"поглощение класса "+kind);
            }
            report.AppendLine("PASS Фильтр поглотителя для твёрдых тел, порошков, жидкостей, газов и эффектов");
            Reset();
            Fire(GunCard.Spray,water);
            Check(proj.Count==0 && particles.count==4 && Mathf.Approximately(particles.InFlightMass(),1) &&
                Cell(16)==stone && particles.Position(0)==start,"распылитель у дула");
            particles.Step(.015f);
            Check(particles.Position(0).x>start.x && particles.Position(3).x>start.x &&
                (particles.Position(0)-particles.Position(3)).sqrMagnitude>.01f,"направленный конус");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.Contact),new(GunOp.Guide));
            Fire(GunCard.Spray,water);
            Check(particles.count==4 && particles.Position(0).x>15,"конус при контакте");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.Timer),new(GunOp.Guide));
            Fire(GunCard.Spray,water);
            Check(proj.Count==1 && particles.count==0,"ожидание таймера у стены");
            Check(proj.Effects.pulseCount==0 && proj.Effects.trailCount>0,"волна до срабатывания таймера");
            for(int j=0;j<6;j++) proj.Step(.05f);
            Check(proj.Count==0 && particles.count==4 && particles.Position(0).x>15,"конус после таймера");
            Check(proj.Effects.pulseCount==1 && proj.Effects.pulses[0].shell==GunCard.Spray &&
                proj.Effects.trailCount==0,"повтор трассы или пропуск волны после таймера");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.Timer),new(GunOp.Immediate));
            Fire(GunCard.Deposit,sand);
            Check(proj.Count==0 && Cell(7)==sand,"переопределение таймера немедленным выпуском");
            ops.Clear(At(7));
            Reset();
            Mount(GunNode.Receiver,0,new(GunOp.Volume,8),new(GunOp.Rate,1));
            Fire(GunCard.Generator,water);
            Check(proj.EmitterCount==1 && Mathf.Approximately(particles.InFlightMass(),8),"запуск генератора");
            for(int i=0;i<101;i++) proj.Step(.05f);
            Check(proj.EmitterCount==0 && Mathf.Approximately(particles.InFlightMass(),160),
                "конец генерации "+particles.InFlightMass());
            Reset();
            Mount(GunNode.Receiver,0,new(GunOp.Volume,2),new(GunOp.Rate,2));
            Mount(GunNode.Barrel,0,new(GunOp.Split,4),new(GunOp.Contact));
            Fire(GunCard.Generator,water);
            for(int i=0;i<101;i++) proj.Step(.05f);
            Check(Mathf.Approximately(particles.InFlightMass(),20),"объём генератора после деления");
            Reset();
            ops.Create(At(17),stone);
            Fire(GunCard.Replicator,sand);
            Check(Cell(16)==sand && Cell(17)==stone,"первый очаг репликатора");
            for(int i=0;i<101;i++) proj.Step(.05f);
            Check(proj.EmitterCount==0 && Cell(17)==sand && Cell(15)==0,"распространение через контакт");
            Reset();
            Mount(GunNode.Receiver,0,new(GunOp.Volume,8),new(GunOp.Strength,2));
            Fire(GunCard.Reflector,stone);
            Check(proj.Count==1 && proj.Position(0).x<16,"отражение");
            var bounce=proj.Effects.pulses[0];
            Check(proj.Effects.pulseCount==1 && bounce.axis.x<0 && bounce.shell==GunCard.Reflector,
                "искры отскока должны следовать отражённой ветви");
            float x=proj.Position(0).x;
            proj.Step(.05f);
            Check(proj.Count==1 && proj.Position(0).x<x && proj.Charge(0)==4,
                $"полёт и половина заряда после отскока • {x} → {proj.Position(0).x}, {proj.Count} / {proj.Charge(0)}");
            report.AppendLine("PASS Выброс, поглощение по классу, конус у дула, контакт, таймер, 160 порций генератора, рост и отскок с половиной заряда");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.Pierce),new(GunOp.Remote));
            Fire(GunCard.Convert,sand);
            Check(Cell(16)==stone,"мягкая основа прошла камень");
            proj.ActivateRemote();
            Check(Cell(16)==sand && proj.Count==0,"дистанционный запуск");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.Pierce),new(GunOp.Remote));
            Fire(GunCard.Deposit,stone);
            Check(Cell(16)==0 && proj.Count==1,"пробитие камня");
            Reset();
            Mount(GunNode.Barrel,0,new(GunOp.OnImpact),new(GunOp.Split,4));
            // Препятствие должно пережить первый удар, иначе остальные ветви пролетают дальше.
            ops.Create(At(16),particles.hull);
            Mount(GunNode.Barrel,1,new(GunOp.OnImpact),new(GunOp.Ring));
            Fire(GunCard.Blast,stone);
            Check(proj.Count==4,"деление по контакту");
            proj.Step(.01f);
            Check(proj.Count==0,"однократное срабатывание по контакту");
            Reset();
            ops.Clear(At(16));
            ops.Clear(At(18));
            gun.shells[0]=GunCard.Deposit;
            Mount(GunNode.Barrel,0,new(GunOp.Return),new(GunOp.Spiral));
            proj.ownerPosition=start;
            proj.Spawn(start,Vector3.right*160,start+Vector3.right*80,gun.Build(0).round);
            for(int i=0;i<16;i++) proj.Step(.05f);
            Check(proj.Count==0,"возвращение владельцу");
            Reset();
            ops.Clear(At(16));
            ops.Clear(At(18));
            ops.Create(At(13,17),sand);
            Mount(GunNode.Barrel,0,new(GunOp.Seek,sand),new(GunOp.Contact));
            proj.Spawn(start,Vector3.right*160,start+Vector3.right*80,gun.Build(0).round);
            proj.Step(.02f);
            Check(proj.Count==1 && proj.Position(0).y>15,"поиск материала");
            WallEffects(lib,reg,report);
            report.AppendLine("PASS Ударная прочность, пробитие, дистанционный запуск, отложенное деление, возврат, спираль и поиск вещества");
        }
        finally { proj.Dispose();particles.Dispose(); }
    }

    static void Neon(MaterialLibrary lib,MaterialRegistry reg,StringBuilder report)
    {
        var fallback=ShotAppearance.Neon(Color.black,Color.cyan);
        Check(fallback==Color.cyan && ShotAppearance.Neon(Color.gray,Color.magenta)==Color.magenta,
            "ахроматическая основа должна принять цвет оболочки");
        var blue=new Color(.01f,.22f,.9f);
        Check(ShotAppearance.Neon(blue,Color.green)==ShotAppearance.Neon(blue,Color.red),
            "яркая основа потеряла собственный оттенок");
        var w=new VoxelWorld(32,32,32);
        var ops=new CellOperations(w){previewOnly=true};
        ops.SetKinds(reg.kind);
        var fp=new FreeParticles(w,ops,reg,100);
        fp.SetLibrary(lib);
        var proj=new Projectiles(w,reg,fp,ops,lib);
        var gun=new Shotgun(lib,reg){shells=new[]{GunCard.Blast,GunCard.Absorber}};
        var start=new Vector3(3.5f,14.5f,16.5f);
        var velocity=Vector3.right*160;
        var stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        var water=reg.surfaces.water;
        int src=w.Idx(10,14,16), dst=w.Idx(11,14,16);
        var random=UnityEngine.Random.state;
        try
        {
            var a=gun.Build(0).round;
            var b=gun.Build(1).round;
            Check(gun.Appearance(a).edge!=gun.Appearance(b).edge,"два ствола с разными оболочками");
            a.effect=water;
            Check(gun.Appearance(a).Coated,"нет полосы покрытия");
            a.effect=0;
            var normal=gun.Appearance(a);
            a.glow=true;
            Check(gun.Appearance(a).intensity>normal.intensity,"усиление свечения");
            proj.Spawn(start,velocity,default,a);
            a.material.color=Color.green;
            proj.Step(.02f);
            Check(proj.PreviewTint(0)==normal.core && proj.Effects.trailCount>0 &&
                fp.count==0 && ops.createdMass==0,"след создал вещество или сменил оттенок после выстрела");
            float age=proj.Effects.trails[0].age;
            proj.Step(0);
            Check(proj.Effects.trails[0].age==age,"след стареет в паузе");
            proj.Clear();
            Check(proj.Effects.trailCount==0,"сброс следа");
            ops.Create(src,stone);
            int made=fp.Explode(10,14,16,2,512,1,velocity,proj.Effects,Color.cyan);
            proj.Effects.waves.Evaluate();
            Check(made==1 && fp.FragmentLight(0).a!=0 && proj.Effects.cellCount==0 && proj.Effects.waves.Count==0,
                "свет должен остаться на обломке, место выбитой клетки пустое");
            fp.Clear();
            proj.Clear();
            ops.Create(src,stone);
            ops.Create(dst,stone);
            made=fp.Explode(10,14,16,3,512,1,velocity,proj.Effects,Color.cyan);
            proj.Effects.waves.Evaluate();
            Check(made==2 && proj.Effects.cellCount==0 && proj.Effects.waves.Count==0,
                "свет на месте уничтоженных слоёв стены");
            fp.Clear();
            ops.Create(src,stone);
            fp.Explode(10,14,16,2,512,1,velocity);
            Check(fp.FragmentLight(0).a==0 && !fp.weaponImpact,"цвет перешёл на обычный взрыв при переиспользовании слота");
            fp.Clear();
            proj.Clear();
            ops.Create(src,water);
            var residue=ops.weaponResidue=new WeaponResidue(w);
            residue.Track(src,water,Color.cyan);
            ops.Swap(src,dst);
            Check(residue.Match(src,water,-1,0).substance==0 && residue.Match(dst,water,-1,0).substance==water,
                "метка не переместилась вместе с водой");
            ops.RelayQuarter(dst,src);
            var tag=residue.Match(src,water,-1,0);
            Check(tag.substance==water && w.mass[src]==.25f && w.mass[dst]==.75f,"перенос четверти жидкости");
            residue.React(src,tag);
            proj.Step(.01f);
            Check(proj.Effects.cellCount==1,"передача реакции после тика");
            ops.Clear(src);
            ops.Create(src,water);
            Check(residue.Match(src,water,-1,0).substance==0,"цвет прежней воды на новой порции");
            residue.Recycle(w.ChunkOf(dst));
            Check(residue.Count==0,"метка осталась при выгрузке");
            var acid=(byte)lib.materials.FindIndex(m=>m.name=="Acid");
            ops.Create(src,acid);
            ops.Create(dst,stone);
            residue.Track(src,acid,Color.green);
            var ctx=new SimContext(w,ops,reg,new SimRandom(777));
            var reactions=new ReactionSystem(ctx,new CellRules.ReactionEvents(ctx));
            var rule=reg.contacts[acid*reg.n+stone];
            int before=proj.Effects.cellCount;
            for(int tick=0;tick<600 && w.g[dst]!=0;tick++)
                reactions.Run(rule,src,dst,stone,w.ChunkOf(src),tick);
            proj.Step(.01f);
            Check(w.g[dst]==0 && w.g[src]==water && proj.Effects.cellCount>before &&
                proj.Effects.cells[proj.Effects.cellCount-1].color==Color.green,"реакция выпущенной кислоты");
            for(int i=0;i<1000;i++)proj.Effects.Cell(start,Color.green);
            Check(proj.Effects.cellCount==proj.Effects.cells.Length,"лимит световых копий");
            for(int i=0;i<8;i++)proj.Step(.05f);
            Check(proj.Effects.cellCount==0 && ops.weaponResidue==null,"затухание следов");
            var fx=proj.Effects;
            void Burst(Vector3 at,Color tint)=>fx.Burst(at,velocity,tint,GunCard.Blast,4,0);
            Burst(start,Color.green);
            Burst(start,Color.green);
            Burst(start,Color.red);
            proj.Step(0);
            Check(fx.pulseCount==2 && fx.pulses[0].age==0 && fx.pulses[1].color==Color.red,
                "разные оттенки залпа или пауза");
            for(int i=0;i<64;i++)Burst(start+Vector3.right*i*2,Color.cyan);
            Check(fx.pulseCount==fx.pulses.Length,"лимит фронтов");
            for(int i=0;i<8;i++)proj.Step(.05f);
            Check(fx.pulseCount==0,"фронты не погасли");
            Burst(start,Color.red);
            ops.TrackShot(src,water,Color.cyan);
            Check(ReferenceEquals(ops.weaponResidue,residue) && residue.Count==1,"повторное использование буфера реакций");
            proj.Clear();
            Check(fx.pulseCount==0,"вспышки остались после перезапуска");
            var reactive=new GunRound{body=GunMaterial.Body(acid),effect=stone,payload=GunCard.Blast,trigger=GunCard.Contact};
            proj.Spawn(start,Vector3.right,default,reactive);
            for(int j=0;j<60 && proj.Count>0;j++)proj.Step(.05f);
            Check(proj.Count==1 && proj.PreviewTint(0)==ShotAppearance.Neon(lib.materials[water].color,gun.Appearance(reactive).edge),
                "цвет воды после реакции кислоты с каменным покрытием в полёте");
            report.AppendLine("PASS ТОЗ • цвета, свободный полёт, пауза, обломки, перенос жидкости, выгрузка и лимит неона");
        }
        finally {UnityEngine.Random.state=random;proj.Dispose();fp.Dispose();}
    }

    static void WallEffects(MaterialLibrary lib,MaterialRegistry reg,StringBuilder report)
    {
        byte stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        byte sand=GunMaterial.Resolve(GunCard.Sand,lib,reg);
        byte water=reg.surfaces.water;
        var start=new Vector3(7.5f,14.5f,16.5f);
        var gun=new Shotgun(lib,reg){shells=new[]{GunCard.Deposit,GunCard.Deposit}};
        var w=new VoxelWorld(64,32,32);
        var ops=new CellOperations(w){previewOnly=true};
        ops.SetKinds(reg.kind);
        var particles=new FreeParticles(w,ops,reg,2048);
        particles.SetLibrary(lib);
        var shots=new Projectiles(w,reg,particles,ops,lib);
        int At(int x,int y=14,int z=16)=>w.Idx(x,y,z);
        void Wall()
        {
            shots.Clear();
            particles.Clear();
            particles.SetLibrary(lib);
            for(int y=4;y<26;y++)
            for(int z=5;z<28;z++)
            for(int x=8;x<=52;x++)
                if(x>=16 && x<36) ops.Create(At(x,y,z),stone);
                else ops.Clear(At(x,y,z));
        }
        int Count(byte id)
        {
            int n=0;
            for(int y=4;y<26;y++)
            for(int z=5;z<28;z++)
            for(int x=16;x<36;x++)
                if(w.g[At(x,y,z)]==id) n++;
            return n;
        }
        void Fire(GunCard shell,byte id,float power=64,float volume=8)
        {
            gun.shells[0]=shell;
            gun.programs[0][0]=GunMaterial.Body(id);
            var r=gun.Build(0).round;
            r.power=power;
            r.volume=volume;
            shots.Spawn(start,Vector3.right*r.speed,start+Vector3.right*45,r);
            shots.Step(.04f);
            shots.Step(.025f);
        }
        try
        {
            Wall();
            Fire(GunCard.Displacer,sand);
            Check(particles.FragmentLight(0).a!=0 && shots.Effects.cellCount>0,"вытеснитель без светящихся обломков");
            Check(particles.count==94 && Count(sand)==8 && Count(0)==86 && particles.dmg[At(18)]>0,
                $"вытеснение на сплошной стене • {particles.count} обломков, {Count(sand)} песка, {Count(0)} пустот");
            Wall();
            Fire(GunCard.Absorber,sand);
            Check(shots.Effects.cellCount==0,"поглотитель подсветил нетронутую стену");
            Check(Count(0)==0,"песок поглотил каменную стену");
            Fire(GunCard.Absorber,stone);
            Check(Count(0)==94,"слои поглотителя "+Count(0));
            Wall();
            Fire(GunCard.Absorber,stone,64,2);
            Check(Count(0)==32 && w.g[At(16)]==0,"лимит поглощения");
            Wall();
            Fire(GunCard.Absorber,stone,16);
            Check(Count(0)==0 && particles.dmg[At(16)]>0,"неполное пробитие");
            Fire(GunCard.Absorber,stone,16);
            Check(Count(0)==49,"накопленное повреждение слоя");
            Wall();
            Fire(GunCard.Convert,sand,1);
            Check(Count(sand)==153 && particles.count==8,"превращение без проверки прочности "+Count(sand));
            report.AppendLine("PASS Стена толщиной 20 • превращено 153 при силе 1, вытеснено 94, засыпано 8, поглощено 94 / 32 / 0, накопление удара");
            Wall();
            gun.relic=GunRelic.Exchange;
            gun.shells[0]=GunCard.Blast;
            gun.programs[0][0]=GunCard.Stone;
            int other=At(48);
            ops.Create(other,water,.75f);
            byte oil=GunMaterial.Resolve(GunCard.Oil,lib,reg);
            var mix=LiquidMix.Pure(water,.25f);
            mix.Add(oil,.5f);
            w.SetMixture(At(48,15),mix);
            w.state[other]=63;
            w.state[At(16)]=11;
            Check(gun.Fire(out var first),"первая отметка");
            shots.Spawn(start,Vector3.right*160,default,first.round);
            shots.Step(.05f);shots.Step(.02f);
            Check(w.g[At(16)]==stone && w.g[other]==water && first.round.exchange.first.HasValue,
                "ожидание второго попадания");
            gun.Tick(.3f);
            Check(gun.Fire(out var second),"вторая отметка");
            shots.Spawn(new Vector3(42.5f,14.5f,16.5f),Vector3.right*160,default,second.round);
            shots.Step(.05f);
            Check(gun.Remaining>0 && w.g[other]==stone && w.g[At(16)]==water && w.mass[At(16)]==.75f &&
                w.state[At(16)]==63 && w.state[other]==11 && w.g[At(49)]==stone && w.g[At(17)]==0,
                "обмен при переломе "+gun.LastSwapStatus);
            Check(w.IsMixed(At(16,15)) && !w.IsMixed(At(48,15)) && w.Mixture(At(16,15)).Amount(oil)==.5f &&
                w.Mixture(At(16,15)).Amount(water)==.25f,"обмен смеси");
            report.AppendLine("PASS Обмен двух сфер с воздухом, состоянием, массой воды и смесью после автоматического перелома");
            Wall();
            var left=first.round;
            var right=second.round;
            left.trigger=right.trigger=GunCard.Immediate;
            void Swap(int otherX)
            {
                right.exchange=left.exchange=new SpatialExchange();
                shots.Spawn(new Vector3(otherX+.5f,14.5f,16.5f),Vector3.right,default,right);
                shots.Spawn(new Vector3(16.5f,14.5f,16.5f),Vector3.right,default,left);
            }
            ops.Create(At(51),particles.hull);
            ops.Create(other,water,.25f);
            Swap(48);
            Check(left.exchange.result=="Обмен заблокирован" && w.g[At(16)]==stone && w.g[other]==water && Count(0)==0,
                "частичный обмен у Hull");
            Swap(21);
            Check(left.exchange.result=="Области пересеклись" && Count(0)==0,"пересечение сфер");
            right.radius=2;
            Swap(48);
            Check(left.exchange.radius==2 && w.g[At(16)]==water && w.g[At(18)]==0 && w.g[At(19)]==stone &&
                w.g[At(51)]==particles.hull,"граница меньшей сферы при обратном порядке прилёта");
            gun.Tick(2);
            Check(gun.Fire(out var manual),"первая половина пары до сброса");
            gun.Reload();
            Check(gun.pendingExchange==null && gun.lastExchange==null,"отмена неполной пары при перезарядке");
            gun.relic=GunRelic.None;
            report.AppendLine("PASS Отказ без частичного обмена у Hull и при пересечении, меньший радиус, обратный порядок и ручная перезарядка");
            Wall();
            Fire(GunCard.Compressor,sand,1);
            var manager=w.rangeBodies;
            Check(shots.Effects.cellCount>1 && shots.Effects.cells[0].pull &&
                shots.Effects.cells[shots.Effects.cellCount-1].attached,"эффект не следует за новым шаром");
            Check(manager && manager.BodyCount==1 && manager.AbsorbedCount==1153 &&
                manager.CompressedSize==257 && Count(0)==1153 && w.g[At(24)]==0 && w.g[At(25)]==stone,
                $"сжатие стены • {manager?.AbsorbedCount} → {manager?.CompressedSize}, выемка {Count(0)}");
            Vector3 center=new(16.5f,14.5f,16.5f);
            int core=0,rock=0;
            Vector3 sum=default;
            manager.DrawRange((q,id)=>{
                Check((q-center).sqrMagnitude<=16.0001f,"радиус сжатого тела");
                if(id==sand) core++;
                if(id==stone) rock++;
                sum+=q;
            });
            Check(core==8 && rock==249 && (sum/257-center).sqrMagnitude<.0001f,"ядро и центр сжатия");
            // Повторный удар попадает уже в отдельный предмет. Отслеживаем
            // конкретный воксель во время падения, не привязывая волну к стене.
            var surface=new Vector3Int(12,14,16);
            var waves=shots.Effects.waves;
            waves.Clear();
            using(waves.Begin(surface,Vector3Int.left)) { }
            Check(waves.Count>0 && BodyManager.IsBodyCell(w,surface.x,surface.y,surface.z),
                "нет контакта с поверхностью подвижного шара");
            for(int j=0;j<16;j++) shots.Step(.02f);
            waves.Evaluate();
            int displaced=0;
            manager.DrawRange((q,id,rotation,scale)=>{if(scale!=Vector3.one)displaced++;},waves);
            Check(displaced>0 && displaced<257 && !waves.TryCell(surface,out _),
                "деформация не движется вместе с предметом");
            sum=default;
            manager.DrawRange((q,id)=>sum+=q);
            float drop=center.y-sum.y/257;
            Check(drop>1 && drop<4,"шар застрял в стене или провалился сквозь неё • "+drop);
            manager.CloseRange();
            report.AppendLine($"PASS Сжиматель на стене • R 4, захват 8, 1153 → 257 клеток, ядро 8, падение за 0,32 с на {drop:0.00} кл.");

            Wall();
            var round=gun.Build(0).round;
            round.trigger=GunCard.Immediate;
            round.volume=1;
            var inner=new Vector3(25.5f,14.5f,16.5f);
            void Compress(Vector3 point)=>shots.Spawn(point,Vector3.right*160,default,round);
            Compress(inner);
            manager=w.rangeBodies;
            Check(manager.AbsorbedCount==2109 && Count(0)==2109 && manager.CompressedSize==257,"полная сфера внутри стены");
            Compress(inner);
            Check(manager.BodyCount==1 && manager.AbsorbedCount==257 && manager.CompressedSize==129,"повторное сжатие шара");
            manager.CloseRange();
            Wall();
            // Разреженная область содержит десять клеток разных классов, а рядом Hull.
            for(int j=0;j<10;j++) ops.Create(At(44,10+j),j<4 ? stone : j<8 ? sand : water);
            ops.Create(At(46),particles.hull);
            Compress(new Vector3(44.5f,14.5f,16.5f));
            manager=w.rangeBodies;
            Check(manager.AbsorbedCount==10 && manager.CompressedSize==5 && w.g[At(46)]==particles.hull,
                $"разреженная область • {manager.AbsorbedCount} → {manager.CompressedSize}");
            for(int j=0;j<10;j++) Check(w.g[At(44,10+j)]==0,"остаток разреженной области");
            manager.CloseRange();
            Wall();
            round.radius=1;
            Compress(inner);
            Check(w.rangeBodies.AbsorbedCount==33 && w.rangeBodies.CompressedSize==7 &&
                Count(0)==33,"четверть радиуса у делителя");
            w.rangeBodies.CloseRange();
            report.AppendLine("PASS Полная сфера 2109 → 257, повторный захват тела 257 → 129, разреженная смесь 10 → 5, защита Hull и уменьшение радиуса");
            Wall();
            var hero=PlayerController.Stationary(w,reg,new Vector3(16,8.5f,16.5f)*.25f);
            var combat=new ActorCombat(w,ops,reg,.25f,hero,null,new VitalSettings());
            particles.combat=combat;
            var enemy=new PlayerController(w,reg);
            combat.AttachTarget(enemy);
            try
            {
                enemy.pos=new Vector3(9.5f,11.5f,16.5f)*.25f;
                enemy.life.settings.physical=.25f;
                round=gun.Build(0).round;
                round.trigger=GunCard.Immediate;
                round.baseImpact=30;
                round.damage=.5f;
                Compress(center);
                Check(enemy.life.HP==88.75f && enemy.life.impulse.x>0 && hero.life.HP==100 && hero.life.impulse==Vector3.zero,
                    "урон по площади, защита, притяжение и исключение стрелка");
                var before=enemy.pos;
                enemy.Step(.02f,0,.25f,0,0,false);
                Check(enemy.pos.x>before.x,"противник не сдвинулся к телу");
                w.rangeBodies.CloseRange();
                Wall();
                enemy.pos=new Vector3(6,11.5f,16.5f)*.25f;
                enemy.life.Reset();
                Compress(center);
                Check(enemy.life.HP==100 && enemy.life.impulse==Vector3.zero,"враг вне радиуса захвата");
                w.rangeBodies.CloseRange();
                Wall();
                enemy.life.settings.physical=0;
                // Мишень должна пережить первый удар, чтобы заметить повторный урон и проверить тягу.
                enemy.life.settings.maxHP=200;
                enemy.life.Reset();
                enemy.pos=new Vector3(12,11.5f,16.5f)*.25f;
                Fire(GunCard.Compressor,stone);
                Check(enemy.life.HP==100 && enemy.life.impulse.x<0,
                    $"двойной удар или толчок наружу при прямом контакте • {enemy.life.HP} / {enemy.life.impulse}");
                before=enemy.pos;
                enemy.Step(.02f,0,.25f,0,0,false);
                Check(enemy.pos.x<before.x && enemy.pos.y<=before.y+.05f,
                    $"враг застрял в новом теле или вытолкнут вверх • {before} → {enemy.pos}");
                report.AppendLine("PASS Один прямой удар камнем 100 HP, захват по радиусу с заданной базой 30 HP, бронёй и модификатором 11,25 HP, движение к шару, стрелок и дальняя цель целы");
            }
            finally {combat.Clear();hero.Dispose();}
        }
        finally { shots.Dispose();particles.Dispose(); }
    }
}
