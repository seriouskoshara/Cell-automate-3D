#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class RebirthTests
{
    public static void Run(System.Text.StringBuilder report=null)
    {
        Anatomy();
        report?.AppendLine("PASS Ткани носителя, восстановление и повтор роста");
        SupportLegTests.Run();
        report?.AppendLine("PASS Хват, рост ×2, ×4, ×8, ноги-пружины и костяные ходули");
        if(!Application.isPlaying)return;
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var plan=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog{controlStreet=true});
        using var pop=new VillagePopulation(plan,.25f);
        pop.CheckRebirth(lib);
        report?.AppendLine("PASS Поглощение, волна, возврат на месте, захват и рост в тесном проходе");
        report?.AppendLine("PASS Обзор сзади, прыжок, плевок, таран и тревога за стеной");
    }

    public static void Anatomy()
    {
        var dog=AnimalModel.Create(Species.Dog);
        try
        {
            var start=GrowthSeries.Actors(777)[1];
            var animal=new GrowthBody(dog,false);
            GrowthChecks.Graspers(start,animal);
            CheckTissues(start,animal);
            CheckSentinels(start);
            int blocks=start.blocks.Count,parts=start.next;
            var b=start;
            for(int i=1;i<=3;i++)
            {
                var e=GrowthEvent.Signal("Giant",777,1,i,0);
                b=GrowthRun.Apply(b,e);
                if(b.SizeFactor!=(1<<i) || b.blocks.Count!=blocks || b.next!=parts || e.part!=14)
                    throw new Exception("Повтор гигантизма изменил сетку или потерял масштаб");
            }
        }
        finally{ResidentModel.Release(dog);}
    }

    static void CheckTissues(GrowthBody human,GrowthBody dog)
    {
        GrowthBody Grow(GrowthBody host,string recipe,int target,int expected)
        {
            var e=GrowthEvent.Signal(recipe,777,1,1,0,target,GrowthError.None);
            var grown=GrowthRun.Apply(host,e);
            bool Found(BlockModel.Block b)=>b.partId>=host.next && b.materialId==expected;
            bool Alien(BlockModel.Block b)=>b.partId>=host.next &&
                b.materialId is 81 or 86 or 87 or 88 or 90 or 91 or 97 or 98 or >=100 and <=105;
            if(grown.tick<=0 || !grown.blocks.Exists(Found) || grown.blocks.Exists(Alien))
                throw new Exception("Покров носителя · "+recipe+" · "+grown.status);
            var saved=GrowthSnapshot.Unpack(GrowthSnapshot.Pack(grown));
            if(GrowthSeries.Digest(saved)!=GrowthSeries.Digest(GrowthRun.Apply(host,e.Copy())))
                throw new Exception("Изменились ткани при повторе · "+recipe);
            return saved;
        }
        var paw=Grow(human,"Paw",6,1);
        paw.Sever(human.next);
        var back=GrowthRun.Apply(paw,GrowthEvent.Signal("Regrow",777,1,2,0,human.next,GrowthError.None));
        if(!back.Usable(human.next) || !back.blocks.Exists(b=>b.partId==human.next && b.materialId==1))
            throw new Exception("Восстановление лапы из кожи носителя");
        Grow(human,"Chitin",14,GrowthBody.Bone);
        Grow(human,"Fur",14,14);
        Grow(human,"SpitFan",14,GrowthBody.Raw);
        Grow(dog,"CrossHand",1,1);
        Grow(dog,"Head",1,7);
        Grow(dog,"CrossHead",1,7);
    }

    static void CheckSentinels(GrowthBody basis)
    {
        var b=basis;
        foreach(string program in new[]{"WatchBloom","Choir","RamYoke"})
        {
            var e=GrowthEvent.Signal(program,777,1,1,0,forced:GrowthError.None);
            e.control=100;
            b=GrowthRun.Apply(b,e);
            GrowthSeries.Validate(b);
        }
        GrowthEffects Read()=>GrowthEffects.Read(b,GrowthMotor.Assess(b),.25f,false);
        var fx=Read();
        if(!fx.ram || fx.choir!=2 || CreatureProfile.SightDot-fx.visionArc> -1)
            throw new Exception("Не заработали таран, хор или круговой обзор");
        for(int i=basis.next;i<b.next;i++)b.Sever(i);
        var lost=Read();
        if(lost.ram || lost.choir!=0 || lost.visionArc>0)
            throw new Exception("Эффект отсечённого органа");
    }
}

internal sealed partial class VillagePopulation
{
    internal void CheckRebirth(MaterialLibrary lib)
    {
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Возвращение из земли · "+detail);
        }
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var env=new TestFixture(reg,777,1,3,6,30).Make(96,64,96);
        var w=env.w;
        for(int x=0;x<w.sx;x++)
        for(int z=0;z<w.sz;z++)env.ops.Create(w.Idx(x,4,z),1);
        var particles=new FreeParticles(w,env.ops,reg,64);
        particles.SetLibrary(lib);
        var home=new Vector3(48,5,48)*vs;
        var player=new PlayerController(w,reg){pos=new Vector3(12,5,12)*vs};
        var gun=new Shooter(w,reg,particles,player,null,env.ops,lib);
        try
        {
            growthSaved=true; // Never replace the player's last growth journal.
            growthEnabled=true;
            all.Clear();
            Configure(new EvolutionSettings{mutationChance=0,division=1});
            Connect(w,reg,env.ops,player,null,lib,gun);
            var c=new Creature{id=1,root=1,kind=Species.Human,position=home,spawn=home,
                resident=new Resident{look=ResidentLook.Generate(777,1,ResidentLook.Build.М2,55),hasLook=true}};
            Size(c);
            all.Add(c);
            Wake(c);
            Check(c.body!=null && c.body.Grounded && !TryBurial(0),"здоровый носитель");
            float radius=c.body.radius,unit=c.body.Actor.ModelUnit;
            Sleep(0,true);
            c.missing=(1<<8)|(1<<9);
            Wake(c);
            Check(c.life.tissue!=null && !c.life.tissue.CanWalk,"потеря опоры");
            // At seed 777, actor 1 fails the default 35% roll during cycle 0.
            Check(!TryBurial(0) && c.burialRoll==0,"неудачный бросок");
            config.burialChance=1;
            Check(!TryBurial(0),"повторный бросок в том же цикле");
            clock.cycle=1;
            Tick(.02f);
            Check(active.Count==0 && c.body==null && c.Alive && c.returnCycle==2 &&
                gun.Shots.Effects.waves.Count>0,"отключение тела и волна");
            Check(sinking.Count==1 && sinking[0].body.Visual.position.y<home.y,"погружение модели");
            Wake(c);
            Check(c.body==null && c.history.Count==0,"досрочное пробуждение");
            TimeStep((float)clock.Remaining+.001f);
            Check(Processing && clock.cycle==2,"очередь импульсов");
            CheckPulse(2);
            Check(all.Count==1 && all[0]==c && c.returnCycle==-1 && c.position==home &&
                c.humanity==0 && c.history.Count==6 && c.traits.Count==6 && c.checkpointAt==6 &&
                new HashSet<long>(c.rights).Count==6,"шесть мутаций без деления");
            for(int i=0;i<6;i++)
            {
                var e=c.history[i];
                Check(e.tick>0 && !e.failed && e.after==0 && e.cycle==2 &&
                    e.Rule.foreign==(i>=3) && (i<3 || e.recipe==RebirthProgram(i,e.seed,true)),"программа "+e.recipe);
            }
            player.pos=home;
            Wake(c);
            Check(c.body==null && c.position==home,"занятая точка");
            player.pos=home+Vector3.right*7;
            Wake(c);
            Check(c.body!=null && c.body.pos==home && c.returnCycle==0 && c.missing==0 &&
                c.body.radius==2*radius && c.body.Actor.ModelUnit==2*unit && c.Alive,"возврат и габариты");
            Check(c.CanStrike && c.effects.pull>0 && c.extraReach>1,"дальний захват");
            player.pos=home+Vector3.right*(c.body.radius+player.radius+1);
            HitOpponent(c,player,.02f);
            Check(player.life.impulse.x<0,"удар должен подтянуть жертву к мутанту");
            var replay=Replay(GrowthBasisForTest(),c.history,c.history.Count);
            Check(GrowthSeries.Digest(c.anatomy)==GrowthSeries.Digest(replay),"повтор без снимка");
            player.pos=new Vector3(12,5,12)*vs;
            int roof=w.Idx(48,5+Mathf.CeilToInt(c.body.height/vs)+1,48);
            env.ops.Create(roof,1);
            var giant=GrowthEvent.Signal("Giant",777,c.id,3,0);
            giant.Record(c.anatomy);
            c.Attach(GrowthRun.Apply(c.anatomy,giant),vs);
            RecordGrowth(c,giant,Trait(giant.Rule));
            c.cycle=3;
            ChangeModel(c);
            Check(c.body.radius==2*radius && c.body.Actor.ModelUnit==4*unit,"рост под потолком");
            env.ops.Clear(roof);
            FitGrowth(c,c.body);
            Check(c.body.radius==4*radius && c.burialSize==default,"восстановление габаритов");
            Sleep(0,true);
            c.condition[14]=(1,1);
            c.returnCycle=4;
            CheckPulse(4);
            Check(c.history.Count==13 && c.history[7].recipe=="BoneHeal" && c.history[11].recipe=="LungShutters" &&
                c.sizeFactor==8 && c.returnCycle==-1,"повторное поглощение и восстановление основания");
            CheckAbilities(home);
            GrowthBody GrowthBasisForTest()
            {
                var model=Basis(c);
                try{return new GrowthBody(model);}
                finally{ResidentModel.Release(model);}
            }
        }
        finally{gun.Dispose();player.Dispose();particles.Dispose();}
    }

    void CheckAbilities(Vector3 home)
    {
        Creature Spawn(int id,params string[] programs)
        {
            var c=new Creature{id=id,root=id,kind=Species.Human,position=home,spawn=home,
                resident=new Resident{settings=village.data,look=ResidentLook.Generate(777,id,ResidentLook.Build.М2,55),hasLook=true}};
            Size(c);
            foreach(var program in programs)
            {
                var e=GrowthEvent.Signal(program,777,id,1,0,forced:GrowthError.None);
                e.control=100;
                RecordGrowth(c,e,Trait(e.Rule));
            }
            all.Add(c);
            Wake(c);
            c.facing=Vector3.forward;c.body.Visual.forward=c.facing;
            return c;
        }
        var scout=Spawn(2,"VaultLegs","WatchBloom","SpitFan");
        hero.pos=home+Vector3.back*7;
        if(!See(scout,hero,out _,false))throw new Exception("Пропустил игрока за спиной");
        hero.pos=home+Vector3.forward*7;
        scout.target=hero;scout.visible=true;scout.lastSeen=hero.pos;
        int before=emitted;
        Emit(scout,1,false);
        if(emitted-before!=6)throw new Exception("Веер из сопел живого противника · "+(emitted-before));
        scout.lastSeen=hero.pos=home+Vector3.forward*4;
        scout.intent=Intent.Pursue;
        var dir=Vector3.forward;
        scout.drive=dir*scout.speed;
        AnimalMotion(scout,ref dir,.03f);
        if(scout.body.Grounded || scout.body.pos.y<=home.y)throw new Exception("Не прыгнул при сближении");
        Sleep(0,true);
        scout.position=home+Vector3.right*8;
        scout.memory=0;
        var bull=Spawn(3,"BoneStilts","Choir","RamYoke");
        for(int y=5;y<30;y++)ops.Create(world.Idx(64,y,48),1);
        Signal(bull);
        if(scout.memory<=0 || scout.lastSeen!=home || scout.callReason!="Хор рёбер")
            throw new Exception("Сигнал за стеной не передал позицию зовущего");
        bull.target=hero;bull.visible=true;bull.lastSeen=hero.pos;
        bull.intent=Intent.Pursue;bull.charge=-3;
        AnimalMotion(bull,ref dir,.03f);
        if(bull.charge<=0 || bull.rush!=Vector3.forward)throw new Exception("Нет разбега тарана");
    }
}
#endif
