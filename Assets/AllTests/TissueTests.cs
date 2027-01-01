using System;
using System.Text;
using Unity.Collections;
using UnityEngine;

public static class TissueTests
{
    static void Check(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException("Воксельный урон • "+name);
    }

    internal static int Slice(TissueBody body,int part,int y,bool boneOnly=false)
    {
        var g=body.parts[part];
        int n=0;
        for(int x=g.low.x;x<g.high.x;x++)for(int z=g.low.z;z<g.high.z;z++)
        {
            var p=new Vector3Int(x,y,z);
            if((!boneOnly || TissueBody.Bone(g.Get(p))) && body.Cut(part,p))n++;
        }
        body.Finish(default);
        return n;
    }

    internal static void Erase(TissueBody body,int part,int material=0,int leave=0)
    {
        var g=body.parts[part];
        int n=(material==0?g.count:g.counts[material])-leave;
        for(int k=0;k<g.pages.Length && n>0;k++)if(g.pages[k]!=null)
            for(int j=0;j<512 && n>0;j++)if(g.pages[k][j]!=0 && (material==0 || material==g.pages[k][j]))
                if(body.Cut(part,g.Origin(k)+TissueBody.Grid.Position(j)))n--;
        body.Finish(default);
    }

    static void CheckThreshold(BlockModel model,int part,int material)
    {
        var scars=new BodyScars();
        var body=TissueBody.Create(model,true,scars);
        int half=body.parts[part].counts[material]/2;
        Erase(body,part,material,half+1);
        Check(body.Alive && body.parts[part].counts[material]==half+1,"орган работает выше половины "+material);
        body=TissueBody.Create(model,true,scars);
        Check(body.Alive && body.parts[part].counts[material]==half+1,"сохранение ранения "+material);
        Erase(body,part,material,half);
        Check(!body.Alive && !TissueBody.Create(model,true,scars).Alive,"отказ на половине "+material);
    }

    // Однородный образец в системе координат реального сустава. Измеряем
    // канал до отсечения несвязанных фрагментов, отдельно от формы жителя.
    internal static void CheckShotGeometry(BlockModelActor actor)
    {
        var model=ScriptableObject.CreateInstance<BlockModel>();
        model.residentGrid=true;
        model.parts.Add(new BlockModel.Part{id=14});
        var joint=actor.Surfaces[14].transform;
        var unit=actor.ModelUnit;
        var hit=new ActorHit(1,DamageType.Physical,"Проба",joint.position,shotDirection:joint.forward);
        TissueBody Sample()=>TissueBody.Create(model,true,new BodyScars(),actor,assembling:true);
        TissueShot Shape(GraphShape shape,float power,float roll=0)
        {
            var energy=new float[shape.lanes.Length];
            Array.Fill(energy,power);
            return new TissueShot(joint.TransformPoint(Vector3.back*.5f)/unit,
                joint.rotation*Quaternion.AngleAxis(roll,Vector3.forward),joint.forward,unit,
                shape.lanes,shape.sphere,energy);
        }
        TissueBody Fire(TissueShot shot)
        {
            var target=Sample();
            Check(target.Damage(hit,1,shot),"след снаряда в образце");
            return target;
        }
        bool Hole(TissueBody t,int x,int y,int z)=>t.parts[14].Get(new Vector3Int(x,y,z))==0;
        int Depth(TissueBody t,int x=0)
        {
            int d=0;
            while(d<64 && Hole(t,x,0,d))d++;
            return d;
        }
        try
        {
            for(int x=-2;x<2;x++)for(int y=-2;y<2;y++)for(int z=0;z<4;z++)
                model.blocks.Add(new BlockModel.Block{partId=14,min=new Vector3(x,y,z),divisions=1,
                    materialId=x==1?56:55});
            var cube=GraphShape.Pack(new[]{Vector3.zero});
            var weak=Fire(Shape(cube,1));
            var strong=Fire(Shape(cube,3));
            Check(Depth(weak)>0 && Depth(strong)>Depth(weak) && !Hole(strong,9,0,1) &&
                Hole(weak,7,7,1) && Hole(strong,7,7,1),"энергия меняет глубину при той же ширине");
            var spent=Shape(cube,1);
            var through=Shape(cube,24);
            Fire(spent);
            var tunnel=Fire(through);
            float left=through.energy[0];
            Check(spent.energy[0]==0 && Mathf.Approximately(left,16) &&
                !tunnel.Damage(hit,1,through) && through.energy[0]==left,
                "расход энергии на четыре клетки ткани и повторный пролёт без потерь");
            var shell=Shape(GraphShape.Pack(new[]{Vector3.zero,Vector3.back*2}),1);
            Check(Depth(Fire(shell))==Depth(weak) && shell.energy[0]==0 && shell.energy[1]==0,
                "стенки полого снаряда используют одну энергию сечения");
            var ball=new GraphShape{lanes=cube.lanes,sphere=true};
            var round=Fire(Shape(ball,24));
            Check(Hole(round,6,0,5) && !Hole(round,7,7,5) && Depth(round)==64 &&
                !round.Damage(hit,1,Shape(ball,24)),"круглое сечение и свободная пробоина");
            var large=Fire(Shape(cube.Scaled(2,2,1),2));
            Check(Hole(large,13,0,1) && !Hole(large,17,0,1),"масштаб снаряда");
            var ring=GraphShape.Pack(new[]{Vector3.up,Vector3.down,Vector3.left,Vector3.right,
                Vector3.up+Vector3.left,Vector3.up+Vector3.right,Vector3.down+Vector3.left,Vector3.down+Vector3.right});
            var rim=Fire(Shape(ring,3));
            Check(!Hole(rim,0,0,3) && Hole(rim,0,16,3) && Hole(rim,-16,-16,3),"пустой центр кольца");
            var bar=GraphShape.Pack(new[]{Vector3.left,Vector3.zero,Vector3.right});
            var rotated=Fire(Shape(bar,2,90));
            Check(!Hole(rotated,16,0,2) && Hole(rotated,0,16,2),"поворот сечения");
            var partial=Shape(bar,2);
            partial.energy[0]=0;
            var cut=Fire(partial);
            Check(!Hole(cut,-16,0,1) && Depth(cut)>Depth(cut,18) && Depth(cut,18)>0,
                "закрытая полоса, мягкая ткань и кость");
            Check(round.ChannelCount==1 && round.ChannelAt(0).through,"канал пробившего снаряда");
            round.Finish(hit);
            Check(round.ChannelCount==0,"следы не переходят в следующий залп");

            var contact=joint.TransformPoint(Vector3.one/32);
            var push=joint.forward;
            var intact=Sample();
            var life=new ActorLife();
            life.BindTissue(intact);
            life.Hit(new ActorHit(15,DamageType.Physical,"Проверка",contact,push,contact:ActorHit.Contact.Blunt));
            Check(life.HitVersion==1 && Vector3.Dot(life.impulse,push)>.9f && intact.Removed==0 &&
                intact.BloodTenths==0 && !intact.Pending,"толчок без пробития и выброса крови");
            var thrust=Sample();
            Check(thrust.Damage(new ActorHit(25,DamageType.Physical,"Укол",contact,push,
                contact:ActorHit.Contact.Thrust),25) && Depth(thrust)>9 && !Hole(thrust,5,0,1),
                "узкий след острия");

            // Сравниваем неизменённый мягкий слой за свободной поверхностью
            // и за преградой в том же суставе. Точка находится на 29/36 радиуса.
            var blast=new ActorHit(400,DamageType.Blast,"Проверка",contact,push);
            var exposed=Sample();
            Check(exposed.Damage(blast,400) && Hole(exposed,0,0,29),"волна в открытом слое");
            void Facing(int material)
            {
                for(int i=0;i<model.blocks.Count;i++)
                {
                    var b=model.blocks[i];
                    if(b.min.z!=0)continue;
                    b.materialId=material;
                    model.blocks[i]=b;
                }
                TissueBody.Invalidate(model);
            }
            Facing(56);
            var covered=Sample();
            Check(covered.Damage(blast,400) && Hole(covered,0,0,1) && !Hole(covered,0,0,29),
                "твёрдый слой ослабляет взрыв до собственного разрушения");
            Facing(19);
            var cloth=Fire(Shape(ball,24));
            int threads=0;
            foreach(var scar in cloth.scars.Cells)
            {
                var p=scar.at;
                if(p.z<16 && p.x*p.x+p.y*p.y>121)threads++;
            }
            Check(threads>0 && !cloth.Damage(hit,1,Shape(ball,24)),
                "кромка ткани за пределами канала, пустой проход не расширяет разрыв");

            Facing(55);
            int spot=model.blocks.FindIndex(b=>b.min==Vector3.forward);
            var organ=model.blocks[spot];
            organ.materialId=60;
            model.blocks[spot]=organ;
            TissueBody.Invalidate(model);
            var pellet=new GraphShape{lanes=new[]{new BarrelProgram.Lane(0,0,.48f,.48f)},sphere=true};
            var local=Fire(Shape(pellet,128));
            int remains=local.parts[14].counts[60];
            Check(!Hole(local,7,0,0) && !Hole(local,7,-1,20) && Hole(local,7,0,20) &&
                !Hole(local,15,15,20),"узкий вход дробины и локальное повреждение органа в глубине");
            Check(!local.Damage(hit,1,Shape(pellet,128)) && local.parts[14].counts[60]==remains,
                "повтор через пустой канал не передаёт ударную волну");
        }
        finally{ResidentModel.Free(model);}
    }

    internal static void CheckChestShot(MaterialLibrary lib,MaterialRegistry reg,float yaw,NodeWeapon nodes=null)
    {
        using var bench=new WeaponRange(lib,reg,new RunLoadout(),new RunParts(),WeaponRange.Target.Resident);
        if(nodes!=null)
        {
            bench.UseNodes(nodes);
            // Смерть должна произойти от отказа органов даже при завышенном HP.
            bench.Life.settings.maxHP=10000;
            bench.Life.Reset();
        }
        var target=bench.Tissue;
        target.actor.transform.rotation=Quaternion.Euler(0,yaw,0);
        target.PoseChanged();
        bench.aim=bench.TargetPosition+Vector3.up*10;
        int deaths=0;
        bench.Life.Died+=_=>deaths++;
        for(int i=0;i<2 && !bench.Life.Dead;i++)
        {
            if(i>0 && bench.Nodes!=null)
            {
                bench.Reload();
                bench.Nodes.Step(bench.Nodes.Remaining);
            }
            Check(bench.Shoot(),"выстрел в грудь");
            for(int j=0;j<16;j++)bench.Tick(.04f);
        }
        Check(bench.Life.Dead && !target.Alive && target.VitalTypes!=7 && deaths==1,
            $"два залпа в грудь, угол {yaw}, попаданий {bench.Hits}, органы {target.VitalTypes}");
    }

    // У пола ReleaseBlood может сразу передать каплю в сетку.
    // В этих проверках на полигоне нет других летящих веществ.
    static float BloodMass(WeaponRange bench,MaterialRegistry reg)
    {
        float sum=bench.particles.InFlightMass();
        for(int i=0;i<bench.world.Length;i++)
            if(bench.world.g[i]==reg.blood)sum+=bench.world.mass[i];
        return sum;
    }

    static void CheckBlood(MaterialLibrary lib,MaterialRegistry reg,StringBuilder log)
    {
        using var bench=new WeaponRange(lib,reg,new RunLoadout(),new RunParts(),WeaponRange.Target.Resident);
        const float vs=WeaponRange.Unit;
        var actor=bench.Tissue.actor;
        var fx=bench.shots;
        var fp=bench.particles;
        var point=new Vector3(22,14,16)*vs;
        var hit=new ActorHit(1,DamageType.Physical,"Срез",point,shotDirection:Vector3.forward);
        var scars=new BodyScars();
        var grid=TissueBody.Create(actor.model,true,scars,actor);
        float side=ResidentLook.WorldScale/16;
        float unit=side*side*side;
        float Mass()=>BloodMass(bench,reg);
        void Cut(byte material,int count)
        {
            foreach(var part in grid.parts.Values)
            for(int k=0;k<part.pages.Length;k++)
            {
                var page=part.pages[k];
                if(page==null)continue;
                for(int j=0;j<page.Length;j++)if(page[j]==material)
                {
                    var p=part.Origin(k)+TissueBody.Grid.Position(j);
                    Check(grid.Cut(part.id,p) && !grid.Cut(part.id,p),"повторный срез "+material);
                    if(--count==0)return;
                }
            }
            Check(false,"нет ткани "+material);
        }
        Check(TissueBody.BloodYield(60,true)==10 && TissueBody.BloodYield(61,true)==10 &&
            TissueBody.BloodYield(58,true)==5 && TissueBody.BloodYield(59,true)==5 &&
            TissueBody.BloodYield(1,true)==1 && TissueBody.BloodYield(GrowthBody.Skin,false)==1 &&
            TissueBody.BloodYield(GrowthBody.Fat,true)==0 && TissueBody.BloodYield(56,true)==0 &&
            TissueBody.BloodYield(34,true)==0,"выход крови по материалам");
        Cut(GrowthBody.Muscle,500);
        Cut(60,1);Cut(61,1);Cut(58,1);Cut(59,1);Cut(56,1);
        Check(grid.BloodTenths==5030,"объём мышц и органов");
        grid.onResolved=(damage,h)=>fx.TissueBlood(damage,h,vs);
        grid.Finish(hit);
        Check(Mass()>0 && Mass()<503*unit && grid.BloodTenths==0,"разделение на брызги и рану");
        for(int i=0;i<120;i++)fx.StepDebris(1f/60);
        Check(Mathf.Abs(Mass()-503*unit)<.00001f,"масса по сетке 16³");
        grid.Finish(hit);
        Check(TissueBody.Create(actor.model,true,scars,actor).BloodTenths==0 &&
            Mathf.Abs(Mass()-503*unit)<.00001f,"загрузка шрама без новой крови");
        log.AppendLine("PASS Кровь по объёму тканей, повторный срез, восстановление шрамов");
        fx.Clear();fp.Clear();

        // По отдельности проверяем обе стороны отрыва. Отсечённая
        // неповреждённая стопа не оплачивает дополнительную массу.
        for(int pass=0;pass<2;pass++)
        {
            fx.blood=new BloodSettings{woundRate=pass==0?20:0,limbRate=pass==1?10:0,
                woundSeconds=3,severVolume=1.5f};
            int hz=pass==0?30:120;
            grid=TissueBody.Create(actor.model,true,new BodyScars(),actor);
            grid.onResolved=(damage,h)=>fx.ThrowTissue(damage,new ActorHit(1,DamageType.Physical,"Отрыв",point),vs);
            Erase(grid,grid.parts[8].parent);
            Check(fx.limbCount==1 && Mass()==0,"нет выброса за всю конечность");
            for(int i=0;i<hz;i++)fx.StepDebris(1f/hz);
            float expected=pass==0?1:.5f;
            Check(Mass()>0 && Mass()<expected,"постепенное истечение со среза "+pass);
            for(int i=0;i<5*hz;i++)fx.StepDebris(1f/hz);
            Check(Mathf.Abs(Mass()-expected)<.00001f,"ограничение на срезе "+pass+" • "+Mass());
            fx.Clear();fp.Clear();
        }
        log.AppendLine("PASS Кровь при отрыве • 1 клетка из культи, 0,5 из отделённой части");
    }

    static void CheckShotEffects(MaterialLibrary lib,MaterialRegistry reg,StringBuilder log)
    {
        using var bench=new WeaponRange(lib,reg,new RunLoadout(),new RunParts(),WeaponRange.Target.Resident);
        var fx=bench.shots;
        var t=bench.Tissue;
        var round=new GunRound{speed=160,power=32};
        float full=ShotAppearance.Pressure(round);
        round.power/=9;
        Check(Mathf.Approximately(full,ShotAppearance.Pressure(round,9)) &&
            ShotAppearance.Pressure(round)<full,"мощность дроби за весь ствол");
        var random=UnityEngine.Random.state;
        for(int i=0;i<60;i++)fx.MuzzleFlash(bench.muzzle,Vector3.right,round);
        Check(fx.MoteCount==256 && bench.particles.count==0 && random.Equals(UnityEngine.Random.state),
            "лимит искр и изоляция от баллистики");
        fx.StepDebris(0);
        Check(fx.MoteCount==256,"пауза эффектов");
        for(int i=0;i<40;i++)fx.StepDebris(1f/60);
        Check(fx.MoteCount==0,"затухание искр");
        fx.Clear();
        bench.particles.animateFragments=false;
        fx.MuzzleFlash(bench.muzzle,Vector3.right,round);
        Check(fx.MoteCount==0,"отключение искр в настройках");
        bench.particles.animateFragments=true;
        fx.Clear();
        var glow=fx.Effects;
        glow.Burst(Vector3.one,Vector3.right,Color.yellow,GunCard.Contact,.76f,0);
        glow.Burst(Vector3.one+Vector3.up,Vector3.right,Color.yellow,GunCard.Contact,1,0);
        Check(glow.pulseCount==1 && glow.pulses[0].radius==1,"единый блик от соседних дробин");
        glow.Step(.1f);
        Check(glow.pulseCount==0,"затухание блика");
        log.AppendLine("PASS Энергия залпа, изоляция и лимит искр, отключение, пауза и затухание, единый блик");

        // Разрезы двух предплечий в одном Resolve. На каждой стороне
        // кисть летит вместе с оставшейся частью предплечья.
        foreach(int id in new[]{10,11})
        {
            var g=t.parts[id];
            int y=(int)g.pivot.y-8;
            for(int x=g.low.x;x<g.high.x;x++)for(int z=g.low.z;z<g.high.z;z++)
                t.Cut(id,new Vector3Int(x,y,z));
        }
        bool split=false;
        t.onResolved=(damage,hit)=>{
            split=damage.lostParts.Contains(12) && damage.lostParts.Contains(13);
            fx.ThrowTissue(damage,hit,WeaponRange.Unit);
        };
        t.Finish(new ActorHit(62,DamageType.Physical,"Срез",bench.aim*WeaponRange.Unit,
            Vector3.right*3,Vector3.right));
        Check(split && fx.limbCount==2 && t.Hands==0 && t.Alive,"две независимые группы");
        var centers=new System.Collections.Generic.List<Vector3>();
        fx.RangeLimbs((box,pose,color)=>centers.Add(pose.MultiplyPoint3x4(box.center)));
        Check(Vector3.Distance(centers[0],centers[1])>2,"центры отделённых частей");
        for(int j=0;j<300;j++)fx.StepDebris(1f/60);
        Check(fx.limbCount==2,"обе части остаются над полом после вращения и отскоков");
        float released=BloodMass(bench,reg);
        Check(Mathf.Abs(released-fx.blood.severVolume)<.0001f,
            $"одна доза на одновременный разрыв • всего {released}, в полёте {bench.particles.InFlightMass()}");
        log.AppendLine($"Объём после двух срезов • всего {released:F4}, в полёте {bench.particles.InFlightMass():F4}");
        fx.Clear();
        Check(fx.limbCount==0 && fx.SprayCount==0,"освобождение обломков");
        log.AppendLine("PASS Два среза одним залпом, центры, общая доза, освобождение обломков");

        // Здесь ноги заведомо целы. В опыте с дробью осыпь может уже
        // отделить стопу, даже если прицел стоит на предплечье.
        Check(t.parts[8].attached && t.parts[9].attached,"опоры перед отдельными срезами");
        t.onResolved=(damage,hit)=>fx.ThrowTissue(damage,hit,WeaponRange.Unit);
        Erase(t,t.parts[8].parent);
        Check(!t.parts[8].attached && t.parts[8].count>0 && fx.limbCount==1,
            "новая отделённая часть");
        t.onResolved=(damage,hit)=>fx.ThrowTissue(damage,hit,WeaponRange.Unit,
            new System.Collections.Generic.HashSet<int>(damage.lostParts));
        Erase(t,t.parts[9].parent);
        Check(!t.parts[9].attached && fx.limbCount==1,"повторный выброс старой части");
    }

    public static void Range(MaterialLibrary lib,StringBuilder log)
    {
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var catalog=new MaterialTree(lib,reg);
        Check(BarrelProgram.Compile(GunGraph.Basic(),catalog,out var starter)==null &&
            starter.sphere && starter.count==9,"учебный дробовик");
        var pellets=starter.baked[starter.fire.id];
        foreach(var p in pellets)
        {
            float d=p.lanes[0].size.x;
            Check(Mathf.Approximately(d*d*d*pellets.Count,1) && p.lanes[0].size==starter.lanes[0].size &&
                Mathf.Approximately(p.volume*pellets.Count,1) &&
                Mathf.Approximately(p.power*p.tissueMultiplier*d*d*pellets.Count,32),
                "калибр дроби, объём и работа сечения до и после деления");
        }
        Check(BarrelProgram.Compile(GunGraph.Basic(GunGraph.Kind.Cube),catalog,out var cubic)==null &&
            cubic.lanes[0].size.x==1,"деление не сужает пользовательскую фигуру");
        using var bench=new WeaponRange(lib,reg,new RunLoadout(),new RunParts(),WeaponRange.Target.Resident);
        Check(bench.Tissue!=null && bench.Tissue.Alive && bench.Tissue.Hands==2,"мишень");
        CheckBlood(lib,reg,log);
        CheckShotEffects(lib,reg,log);
        bench.QueueRangeWounds();
        Check(bench.Shoot() && bench.shots.Count==9,"дробь");
        for(int i=0;i<4;i++)bench.Tick(.04f);
        Check(bench.shots.SprayCount>0 && bench.Tissue.channel.cells==0,"веер дроби и сброс канала");
        for(int i=4;i<14;i++)bench.Tick(.04f);
        var t=bench.Tissue;
        Debug.Log($"TISSUE hits {bench.Hits}, edits {t.Removed}, revision {t.Revision}, lost {t.LostVolume}, hands {t.Hands}, missing {bench.Missing}, debris {bench.shots.limbCount}, alive {t.Alive}, full checks {t.FullSearches}");
        Check(bench.Hits>0 && t.Removed>0 && t.Revision>0,"пробоины на мишени");
        Check(!t.Pending,"не остался необработанный залп");
        Check(t.Alive && t.Hands==1,"попадание в руку не должно убить мишень");
        float paused=bench.TimePassed;
        int slices=0;
        while(slices<100 && bench.DrawWounds())slices++;
        Check(slices>0 && slices<100 && bench.TimePassed==paused,
            "сборка ран на паузе без шагов полигона");
        var torso=t.parts[14];
        var ray=new Ray(torso.bounds.center+Vector3.forward*3,Vector3.back);
        Check(torso.Raycast(ray,10,out _,out var cell),"повторный контакт");
        var visuals=new TissueBody.Visuals();
        var previous=t.onResolved;
        t.onResolved=(damage,hit)=>visuals.Schedule(damage);
        t.Excavate(torso,cell,3);
        t.Excavate(torso,cell+Vector3Int.down*8,3);
        t.Finish(default);
        visuals.Draw(0);
        Check(visuals.Count>0,"отложенная графика");
        t.Excavate(torso,cell+Vector3Int.up*8,3);
        t.Finish(default);
        t.onResolved=previous;
        for(int i=0;i<50 && visuals.Count!=0;i++)visuals.Draw(2);
        Check(visuals.Count==0 && torso.dirty.Count==0,"очередь графики");
        var blocks=new System.Collections.Generic.List<BlockModel.Block>();
        for(int i=0;i<torso.pages.Length;i++)ResidentSurface.EmitPage(torso,i,blocks);
        ResidentSurface.TryBuild(t.actor.model,14,out var reference,out _,null,blocks);
        try{Check(t.actor.Surfaces[14].sharedMesh.vertexCount==reference.vertexCount,"поверхность после двух срезов");}
        finally{ResidentModel.Free(reference);}
        int deaths=0;bench.Life.Died+=_=>deaths++;
        bench.Life.Breathe(30,true,true,default);
        Check(!bench.Life.Dead,"без удушья");
        bench.Life.Hit(new ActorHit(100000,DamageType.Blast,"контроль"));
        bench.Life.Hit(new ActorHit(100000,DamageType.Blast,"повтор"));
        Check(deaths==1 && bench.Life.Dead,"одна смерть");
        foreach(float yaw in new[]{-90f,0f,90f})CheckChestShot(lib,reg,yaw);
        log.AppendLine("PASS Полигон • ранение руки, грудь с трёх сторон, одна смерть");
    }

    static void CheckSockets()
    {
        // Two 8-cell bones, separated by one missing page. The second bone
        // is the seed component, so compacting pages must not shift it.
        const int width=26,slice=width*10,size=slice*10;
        using var pages=new NativeArray<byte>(1024,Allocator.Temp);
        using var labels=new NativeArray<byte>(size,Allocator.Temp);
        using var queue=new NativeArray<int>(size,Allocator.Temp);
        using var sockets=new NativeArray<TissueFlood.Socket>(5,Allocator.Temp);
        using var result=new NativeArray<int>(2,Allocator.Temp);
        var job=new TissueFlood{pages=pages,labels=labels,queue=queue,sockets=sockets,result=result,
            nx=3,nz=1,width=width,slice=slice,bone=true,origin=new Vector3(17,1,1),limit=0};
        job.queue[0]=0;job.queue[1]=2;
        for(int i=0;i<8;i++)job.pages[i]=job.pages[512+i]=56;
        void Socket(int i,Vector3 position,float limit)
            =>job.sockets[i]=new TissueFlood.Socket{position=position,limit=limit};
        Socket(0,new Vector3(17,1,1),0);
        Socket(1,new Vector3(8,1,1),1);
        Socket(2,new Vector3(24,4,5),25);
        Socket(3,new Vector3(24,4,5),24.99f);
        Socket(4,new Vector3(17,-2,1),9);
        job.Execute();
        for(int i=0;i<sockets.Length;i++)
            Check(sockets[i].linked==(i is 0 or 2 or 4?1:0),"связь через разрыв или границу сустава "+i);
    }

    static void CheckLargeCut()
    {
        var model=ScriptableObject.CreateInstance<BlockModel>();
        try
        {
            model.residentGrid=true;
            model.parts.Add(new BlockModel.Part{id=14});
            model.parts.Add(new BlockModel.Part{id=11,parentId=14,pivot=new Vector3(.5f,0,.5f)});
            model.blocks.Add(new BlockModel.Block{partId=14,divisions=1,materialId=55});
            model.blocks.Add(new BlockModel.Block{partId=11,divisions=1,materialId=55});
            for(int y=0;y<16;y++)
                model.blocks.Add(new BlockModel.Block{partId=11,divisions=16,materialId=56,
                    min=new Vector3(8,y,8)/16});
            var scars=new BodyScars();
            var body=TissueBody.Create(model,true,scars,assembling:true);
            var arm=body.parts[11];
            for(int i=0;i<512;i++)
            {
                Check(body.Cut(11,TissueBody.Grid.Position(i)),"крупный срез мышцы");
                if(i==95)Check(arm.changed.Count==96,"сохранены все точки локальной проверки");
            }
            Check(arm.changed.Count==96 && body.Cut(11,new Vector3Int(8,8,8)),
                "срез кости после крупной раны");
            body.Finish(default);
            Check(body.FullSearches==2 && arm.Available && scars.Count==513 &&
                arm.changed.Count==0 && arm.tissueCuts==0 && arm.boneCuts==0,
                "независимая проверка ткани и кости, сброс после залпа");
        }
        finally{ResidentModel.Free(model);}
    }

    public static void Run(StringBuilder log)
    {
        CheckSockets();
        CheckLargeCut();
        foreach(ResidentLook.Build build in Enum.GetValues(typeof(ResidentLook.Build)))
        {
            var model=ResidentModel.Create(new ResidentLook{build=build});
            try
            {
                var scars=new BodyScars();
                var body=TissueBody.Create(model,true,scars);
                Check(body!=null && body.Alive && body.Hands==2 && body.Feet==2 && body.Pulls==2,
                    build+" • исходные функции "+body?.VitalTypes+" "+body?.Hands+" "+body?.Feet+" "+body?.Pulls);
                var arm=body.parts[11];
                int y=94+(int)build%3*8+((int)build%3==2?1:0);
                if(build==ResidentLook.Build.М2)
                {
                    var ray=new Ray(arm.bounds.center+Vector3.forward*3,Vector3.back);
                    Check(arm.Raycast(ray,20,out _,out var cell),"луч в руку");
                    Check(arm.Raycast(new Ray(((Vector3)cell+Vector3.one*.5f)/16,Vector3.back),1,out var t,out _) && t==0,"старт внутри");
                    var empty=new Vector3Int(cell.x,y,cell.z);
                    for(int z=arm.low.z;z<arm.high.z;z++){empty.z=z;body.Cut(11,empty);}
                    body.Finish(default);
                    Check(body.Hands==2 && body.Alive,"канал сохраняет хват");
                    Check(!body.Cut(11,empty),"пустота");
                }
                Check(Slice(body,11,y)>0 && body.Alive && body.Hands==1 && arm.Available &&
                    !body.Linked(13),build+" • срез предплечья "+body.Hands+" "+body.VitalTypes);
                var again=TissueBody.Create(model,true,scars);
                Check(again.Alive && again.Hands==1 && !again.Linked(13),build+" • повторная сборка");
                var intact=TissueBody.Create(model,true,new BodyScars());
                Check(intact.Hands==2 && intact.parts[11].count>arm.count,"нет общей раны");
                if(build!=ResidentLook.Build.М2)continue;
                Check(Slice(intact,11,y,true)>0 && intact.Hands==1 && intact.Linked(13) && intact.Pulls==2,"перебитая кость");
                Erase(intact,8);
                Check(intact.Alive && intact.Feet==1 && !intact.CanWalk && intact.Pace==.18f,"одна нога, только ползание");
                Erase(intact,9);
                Check(intact.Alive && intact.Feet==0 && intact.Pace>0,"ползание");
                Erase(intact,10);Erase(intact,11);
                Check(intact.Alive && intact.Pace==0 && !intact.CanAttack,"жив без действий");
                Erase(intact,14,58,intact.parts[14].counts[58]/2);
                Check(intact.Alive && intact.ActiveCores(4)==1,"запасное лёгкое");
                Erase(intact,14,59,intact.parts[14].counts[59]/2);
                Check(!intact.Alive,"потеря последнего лёгкого");
                CheckThreshold(model,14,60);
                CheckThreshold(model,5,57);
                var grounded=TissueBody.Create(model,true,new BodyScars());
                Erase(grounded,9);Erase(grounded,10);Erase(grounded,11);
                Check(grounded.Alive && grounded.Feet==1 && !grounded.CanWalk && grounded.Pace==0,
                    "одна нога без возможности подтянуться");
                var saved=new BodyScars();
                var limb=TissueBody.Create(model,true,saved);
                var palm=limb.parts[13];
                int raw=palm.count;
                Erase(limb,13,56);
                Check(limb.Hands==1 && palm.count>0 && palm.count<raw,"хват зависит от вокселей внутри кисти");
                var child=saved.Copy();child.Repair(13);
                Check(saved.Count>0 && child.Count==0 && TissueBody.Create(model,true,child).Hands==2,"ремонт потомка");
                var grown=new GrowthBody(model);
                var cut=grown.ForkForRun();
                int originalCount=grown.blocks.Count;
                cut.Sever(11,measured:true);
                var measured=cut.Copy();
                measured.Measure();
                Check(cut.lost[11].Count+cut.lost[13].Count+cut.blocks.Count==originalCount &&
                    grown.blocks.Count==originalCount,"отделение ветви не портит исходную модель");
                foreach(var n in cut.nodes.Values)
                {
                    var other=measured.nodes[n.id];
                    Check(n.volume==other.volume && n.centroid==other.centroid && n.bounds==other.bounds,
                        "геометрия после отделения ветви "+n.id);
                }
                var heart=grown.nodes[20].Copy();heart.id=grown.next++;grown.nodes.Add(heart.id,heart);
                foreach(var b in grown.blocks.FindAll(b=>b.partId==20))
                {var copy=b;copy.partId=heart.id;copy.min+=Vector3.right;grown.blocks.Add(copy);}
                var mutant=grown.Materialize(model);
                try
                {
                    Check(TissueBody.Create(mutant,true,saved,growth:grown).Hands==1,"первый импульс сохраняет рану");
                    var twin=TissueBody.Create(mutant,true,new BodyScars(),growth:grown);
                    Check(twin.ActiveCores(2)==2,"два независимых сердца");
                    Erase(twin,20,60,twin.parts[20].counts[60]/2);
                    Check(twin.Alive && twin.ActiveCores(2)==1,"второе сердце");
                    Erase(twin,heart.id,60,twin.parts[heart.id].counts[60]/2);
                    Check(!twin.Alive && twin.ActiveCores(2)==0,"оба сердца");
                    twin=TissueBody.Create(mutant,true,new BodyScars(),growth:grown);
                    Erase(twin,17);Check(!twin.Alive,"мозг при двух сердцах");
                    var damaged=TissueBody.Create(mutant,true,saved,growth:grown);
                    var branch=damaged.Survivors(grown,13);
                    Check(branch.nodes[13].volume==damaged.parts[13].count && branch.nodes[13].volume<raw,
                        "автономная ветвь не восстанавливает выбитые воксели");
                }
                finally{ResidentModel.Release(mutant);}
            }
            finally{ResidentModel.Release(model);}
        }
        foreach(var kind in new[]{Species.Dog,Species.Crow})
        {
            var model=AnimalModel.Create(kind);
            try
            {
                var a=TissueBody.Create(model,false,new BodyScars());
                var b=TissueBody.Create(model,false,new BodyScars());
                Check(a.Alive && b.Alive && a.Feet>0,kind+" • опоры");
                Erase(a,AnimalModel.Head);Check(!a.Alive && b.Alive,kind+" • голова");
            }
            finally{ResidentModel.Release(model);}
        }
        log.AppendLine("PASS Воксельные ранения • 6 основ, две опоры для шага, порог 50%, два сердца, пёс, ворона");
    }
}

internal sealed partial class VillagePopulation
{
    internal void CheckWoundedResident(StringBuilder log)
    {
        var original=all.Find(p=>p.Person && p.resident!=null);
        var c=new Creature {kind=Species.Human,id=original.id,root=original.root,resident=original.resident};
        var tool=c.tool=new Implement(original.lot,ToolKind.Axe,original.position){holder=c.id};
        Size(c);
        try
        {
            c.body=CreateBody(c);
            var first=c.life.tissue;
            if(first==null || !first.Alive || !c.CanGrip)throw new InvalidOperationException("Исходный хват жителя");
            int y=Mathf.FloorToInt(first.parts[11].bounds.center.y*16);
            TissueTests.Slice(first,11,y);
            if(c.life.Dead || c.tool!=null || tool.holder!=0 || c.life.tissue.Hands!=1)
                throw new InvalidOperationException("Житель не выронил топор");
            if(first!=c.life.tissue || !c.refreshGrip || c.gripHand!=12)
                throw new InvalidOperationException("Сброс должен сохранить тело и выбрать вторую руку");
            // Re-equip before the queued wound mesh is ready. Both the
            // collision grid and the existing torso must survive the swap.
            var actor=c.body.Actor;
            var torso=actor.Surfaces[14];
            var left=actor.Joint(12);
            c.tool=tool;tool.holder=c.id;
            ChangeEquipment(c);
            var grip=actor.model.rig.MainPoint(actor.model);
            var edge=ToolModel(ToolKind.Axe).attachments.Find(a=>a.key=="edge");
            if(c.refreshGrip || first!=c.life.tissue || actor.Surfaces[14]!=torso ||
                grip.partId!=12 || actor.Frame(grip).parent!=left || !actor.Frame(edge) || actor.WeaponHidden)
                throw new InvalidOperationException("Подбор топора после ранения изменил тело или хват");
            DropTool(c);
            actor.HideGeometry(true);actor.HideGeometry(false);
            if(actor.Frame(edge) || !actor.WeaponHidden || actor.Surfaces[14]!=torso || first!=c.life.tissue)
                throw new InvalidOperationException("После сброса топора осталось крепление или сменилось тело");
            TissueTests.Erase(first,8);
            if(first.CanWalk || first.Feet!=1 || c.LegPace!=.18f || c.storedPace!=.18f || c.body.height>4.5f*vs ||
                !c.BodyStatus.Contains("Ползёт"))throw new InvalidOperationException("Потеря первой ноги");
            int count=c.scars.Count;
            c.body.Dispose();c.body=null;
            ReleaseLook(c);
            c.body=CreateBody(c);
            if(!c.Alive || c.life.tissue.Hands!=1 || c.scars.Count!=count || c.life.tissue.Linked(13))
                throw new InvalidOperationException("Потеря повреждения при смене облика");
            if(c.life.tissue.CanWalk || c.life.tissue.Feet!=1 || c.LegPace!=.18f || c.body.height>4.5f*vs)
                throw new InvalidOperationException("После загрузки встал на одну ногу");
            var model=c.body.Actor.model;
            if(model.rig.MainPoint(model)?.partId!=12)throw new InvalidOperationException("Крепление на нерабочей руке");
            var pose=new System.Collections.Generic.Dictionary<int,Vector3>();
            var strike=new BlockRig.Input{grounded=true,weaponHidden=true,leftStrike=true,singleHand=true,windup=1};
            model.rig.Evaluate(model,pose,strike);
            float start=model.JointPose(12,pose).MultiplyPoint3x4(model.GetPart(12).pivot).z;
            strike.windup=0;strike.thrust=1;pose.Clear();
            model.rig.Evaluate(model,pose,strike);
            if(model.JointPose(12,pose).MultiplyPoint3x4(model.GetPart(12).pivot).z<=start)
                throw new InvalidOperationException("Удар оставшейся рукой");
            TissueTests.Slice(c.life.tissue,10,Mathf.FloorToInt(c.life.tissue.parts[10].bounds.center.y*16));
            if(c.CanGrip || c.life.tissue.CanAttack || !c.Alive)
                throw new InvalidOperationException("Нет рук, остался удар");
            log.AppendLine("PASS Сброс топора, повторная сборка и отключение удара");
        }
        finally
        {
            c.body?.Dispose();ReleaseLook(c);
        }
    }
}
