using System;

public static class ShotgunTests
{
    static void Check(bool result, string feature)
    {
        if (!result) throw new Exception("ТОЗ-БМ: " + feature);
    }

    static void Timing()
    {
        var g = new Shotgun();
        Check(g.Trigger(true,1) && g.Fire(out _),"первое нажатие");
        Check(!g.Trigger(true,1),"слишком ранний клик");
        g.Tick(.15f);
        Check(!g.Trigger(false,1) && !g.Trigger(true,1) && !g.Fire(out _),"задержка второго ствола");
        g.Tick(.071f);
        Check(g.Trigger(false,1) && !g.Trigger(false,1) && g.Fire(out _),"одно отложенное нажатие");
        Check(g.OpenAmount==0 && g.ReloadProgress==0,"стволы закрыты при отдаче");
        g.Tick(.8f);
        Check(g.OpenAmount==1 && g.ReloadProgress==.5f,"стволы раскрыты");
        g.Tick(.8f,0);
        Check(g.ReloadProgress==.5f && !g.Trigger(true,0),"остановка перезарядки");
        g.Tick(.74f);
        Check(!g.Trigger(true,1),"ожидание закрытия");
        g.CancelTrigger();
        g.Tick(.07f);
        Check(!g.Trigger(false,1) && g.OpenAmount==0,"отмена при потере управления");
        g.fastReload = true;
        g.Reload();
        g.Tick(.72f);
        Check(!g.Trigger(true,.5f),"ускоренная зарядка с замедлением");
        g.Tick(.07f,.5f);
        Check(g.Trigger(false,.5f) && g.Fire(out _),"выстрел после закрытия");
    }

    static void Hands()
    {
        const int l=Shotgun.Left, r=Shotgun.Right, both=Shotgun.Both;
        var g=new Shotgun { handControl=true, relic=GunRelic.Mark };
        g.programs[1][0]=GunCard.Ice;
        Check(!g.LoadChamber(),"полное оружие");
        Check(g.FireBarrels(r,out var left,out var right) &&
            left==null && right.Muzzle(0)==1 && right.round.body==GunCard.Ice && g.Loaded==l,"правый первым");
        g.Contact(right.round,UnityEngine.Vector3.one,1);
        Check(g.mark.HasValue && g.Next==0,"метка для левого");
        g.Tick(.25f);
        Check(g.Triggers(r,1)==0 && !g.FireBarrels(r,out _,out _) && g.Loaded==l,"холостой правый");
        Check(g.FireBarrels(l,out left,out _) && left.Muzzle(0)==0 && !g.mark.HasValue &&
            g.Loaded==0 && g.Remaining==0,"левый вторым, без автозарядки");
        g.Contact(right.round,UnityEngine.Vector3.one,1);
        Check(!g.mark.HasValue && g.LoadChamber(),"поздняя метка");
        g.Tick(.8f);
        Check(g.Loaded==l && g.Spent==0 && g.Remaining>0 && g.Triggers(r,1)==0,"тап R, обе гильзы выброшены, заряжен левый");
        g.Tick(.5f);
        Check(g.Loaded==l && g.Triggers(0,1)==0 && g.LoadChamber() && g.Spent==0,"дозарядка без лишней гильзы");
        g.Tick(.8f);
        Check(g.Loaded==both && g.Remaining>0,"вставлен только недостающий");
        g.Tick(.5f);
        g.relic=GunRelic.Exchange;
        Check(g.FireBarrels(both,out left,out right) && left.round.exchange!=null &&
            left.round.exchange==right.round.exchange && left.round.side==0 && right.round.side==1 &&
            g.Loaded==0,"дуплет, общая пара обмена");
        g.LoadChamber();
        g.LoadChamber();
        Check(g.PendingLoad==both,"повторное нажатие до начала подачи");
        g.Tick(.8f);
        Check(g.Loaded==l && g.Triggers(l,1)==0 && g.TriggerQueued,"спуск после первого патрона");
        Check(g.PendingLoad==0 && !g.LoadChamber() && g.PendingLoad==0,"спуск отменяет второй патрон");
        g.Tick(.5f);
        Check(g.Loaded==l && g.Triggers(0,1)==l && g.FireBarrels(l,out _,out _),"выстрел после закрытия");
        g.LoadChamber();
        g.Tick(.8f);
        Check(g.Loaded==l && g.PendingLoad==0 && g.Remaining>0,"один сигнал заряжает только один патрон");
        float open=g.OpenAmount;
        g.LoadChamber();
        Check(g.Loaded==l && g.PendingLoad==r && Math.Abs(g.OpenAmount-open)<.001f,"второй тап после установки первого");
        g.Tick(1);
        Check(g.Loaded==both && g.FireBarrels(r,out _,out right) && right.round.side==0,"поздняя дозарядка");
        g.Tick(.04f);
        Check(g.Triggers(l,1,true)==l && g.FireBarrels(l,out left,out _) && left.round.side==1 &&
            left.round.exchange==right.round.exchange,"дуплет в соседних кадрах");
        g.LoadChamber();
        g.LoadChamber();
        g.LoadChamber();
        Check(g.PendingLoad==both,"третье нажатие не переносится на следующий выстрел");
        g.Tick(1.7f);
        Check(g.Loaded==both && g.PendingLoad==0 && g.FireBarrels(l,out _,out _),"два нажатия R");
        g.Tick(.16f);
        Check(g.Triggers(r,1)==0 && g.TriggerQueued,"буфер именно правого ствола");
        g.CancelTrigger();
        g.Tick(.1f);
        Check(g.Triggers(0,1)==0 && g.Loaded==r,"сброс буфера при потере управления");
        Check(g.LoadChamber() && !g.LoadChamber() && g.PendingLoad==l,"при одном пустом стволе нужен один патрон");
        g.Tick(2);
        Check(g.Loaded==both && g.FireBarrels(both,out _,out _),"оба готовы");
        g.fastReload=true;
        g.LoadChamber();
        g.Tick(.45f);
        open=g.OpenAmount;
        Check(open>0 && open<1 && g.Loaded==l,"ускоренное закрытие");
        g.LoadChamber();
        Check(Math.Abs(open-g.OpenAmount)<.001f && g.PendingLoad==r,"плавная дозарядка при закрытии");
        g.Tick(1);
        Check(g.Loaded==both && g.Remaining==0,"закрытие после второго нажатия");
    }

    static void Buckshot()
    {
        var parts=new RunParts();
        var build=new RunLoadout();
        var gun=new Shotgun();
        build.Install(parts,gun);
        for(int side=0;side<2;side++)
        {
            var shot=gun.Build(side);
            Check(shot.Count==9 && shot.round.payload==GunCard.Buckshot && shot.round.size==1 &&
                gun.Preview(side).Count==shot.Count,
                "стартовый патрон и прогноз дроби");
            float dx=0,dy=0,hp=0,power=0,volume=0;
            for(int i=0;i<shot.Count;i++)
            {
                var (x,y)=shot.SplitOffset(i);
                var r=shot.Branch(i);
                Check(x*x+y*y<.013f && (i==0 || x*x+y*y>.001f) && shot.Muzzle(i)==side,"конус своего дула");
                dx+=x;dy+=y;hp+=r.ImpactDamage;power+=r.power;volume+=r.volume;
            }
            Check(Math.Abs(dx)+Math.Abs(dy)<.00001f && Math.Abs(hp-162)<.001f &&
                Math.Abs(power-32)<.001f && Math.Abs(volume-1)<.001f,"центр осыпи, урон и сохранение материала");
        }
        Check(build.SetShell(parts,0,GunCard.Deposit),"возврат одиночной пули");
        build.Install(parts,gun);
        Check(gun.Build(0).Count==1 && gun.Build(0).round.ImpactDamage==100 && gun.Build(0).round.size==.5f,"обычный камень");
        gun.blocks=new[]{BarrelBlock.Split,BarrelBlock.Split,BarrelBlock.Split};
        Check(gun.Build(1).Count==Shotgun.Limit,"ограничение числа дробин с делителями");
    }

    static void AimCone()
    {
        var gun=new Shotgun { handControl=true, shells=new[]{GunCard.Buckshot,GunCard.Deposit} };
        float Expected(float slope,float degrees) => MathF.Tan(MathF.Atan(slope)+degrees*MathF.PI/180);
        float normal=gun.AimSlope(0,false);
        Check(Math.Abs(normal-Expected(Shotgun.ConeSlope,1.2f))<.00001f &&
            Math.Abs(gun.AimSlope(0,true)-Expected(Shotgun.ConeSlope,.2f))<.00001f,
            "граница осыпи с угловой погрешностью и фокусировкой");
        float single=gun.AimSlope(1,false);
        Check(Math.Abs(single-Expected(0,1.2f))<.00001f,"одиночный снаряд без осыпи");
        gun.rack=new ArtifactRack();
        int fan=gun.rack.Add(new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Fan)));
        gun.rack.Put(GunNode.Barrel,0,0,fan);
        Check(Math.Abs(gun.AimSlope(0,false)-Expected(1.8f*Shotgun.ConeSlope,1.2f))<.00001f,
            "расширение осыпи артефактом");
        gun.rack.Clear();
        Check(gun.Loaded==Shotgun.Both && gun.FireBarrels(Shotgun.Left,out _,out _)
            && gun.AimSlope(1,false)>single,"прогноз не расходует патрон и учитывает отдачу");
        gun.Tick(1);
        Check(Math.Abs(gun.AimSlope(1,false)-single)<.00001f,"восстановление после выстрела");
        gun.volley=gun.triple=true;
        gun.blocks=new[]{BarrelBlock.Split,BarrelBlock.Split};
        var burst=gun.Build(1);
        for(int barrel=0;barrel<burst.muzzles;barrel++)
        {
            float radius=0;
            for(int i=barrel;i<burst.Count;i+=burst.muzzles)
            {
                var (x,y)=burst.SplitOffset(i);
                radius=Math.Max(radius,MathF.Sqrt(x*x+y*y));
            }
            Check(Math.Abs(gun.AimSlope(1,false,barrel)-Expected(radius,burst.round.spread))<.00001f,
                "сечение каждого ствола при ограничении числа снарядов");
        }
    }

    public static void Run()
    {
        Timing();
        Hands();
        Buckshot();
        AimCone();
        ArtifactOrder();
        var g = new Shotgun();
        var start = g.Build(0);
        Check(start.Count == 1 && start.round.body == GunCard.Stone && start.round.size == .5f, "старт");
        Check(start.Muzzle(0) == 0 && g.Build(1).Muzzle(0) == 1, "выбор дула");
        g.programs[0] = new[] {GunCard.Stone, GunCard.Contact, GunCard.Blast};
        g.blocks = new[] {BarrelBlock.Split, BarrelBlock.Sine, BarrelBlock.Oil};
        int stage = -1;
        var stones = g.Build(0, (i, r, count) => {
            Check(i == stage++ && count == (i < 0 ? 1 : 4), "порядок деления");
            Check(r.body == GunCard.Stone && r.trigger == GunCard.Contact && r.payload == GunCard.Blast,
                "взрыв наследуется на каждом этапе");
            Check(r.sine == (i >= 1) && r.trail == (i == 2 ? BarrelBlock.Oil : BarrelBlock.Empty),
                "траектория и след после деления");
        });
        Check(stage == 3 && stones.Count == 4 && stones.Muzzle(3) == 0, "четыре камня");
        Check(start.SplitOffset(0) == (0f,0f), "одиночная пуля по центру");
        for (int i = 1; i < 4; i++)
            Check(stones.SplitOffset(i).x - stones.SplitOffset(i-1).x > .099f, "интервал веера");
        Check(stones.SplitOffset(0).x == -stones.SplitOffset(3).x, "симметрия веера");
        g.volley = true;
        g.programs[0] = new[] {GunCard.Speed, GunCard.Water, GunCard.Ice};
        g.blocks = new[] {BarrelBlock.Fire, BarrelBlock.Split, BarrelBlock.Sine};
        Check(g.Fire(out var shot) && g.Next == 1 && !g.Fire(out _), "темп");
        Check(shot.Count == 8 && shot.round.damage == .25f && shot.round.trail == BarrelBlock.Fire &&
            shot.round.sine && shot.round.speed == start.round.speed && shot.round.body == GunCard.Ice, "наследование");
        g.blocks[0] = BarrelBlock.Split;
        g.blocks[1] = BarrelBlock.Water;
        g.programs[0][2] = GunCard.Oil;
        Check(shot.blocks[0] == BarrelBlock.Fire && shot.cards[2] == GunCard.Ice, "снимок");
        g.Tick(.3f);
        Check(g.Fire(out var second) && second.round.trail == BarrelBlock.Water && second.Count == 8 &&
            g.Remaining > 0 && g.Next == 0, "перезарядка");
        g.Resize(5,4);
        Check(g.Build(4).round.body == GunCard.Stone && !g.Fire(out _), "рост");
        g.Tick(2);
        g.Fire(out _);
        g.Reload();
        Check(g.Next == 0 && g.programs[0][2] == GunCard.Oil, "досрочная зарядка");
        g.Resize(1,3);
        g.Resize(2,3);
        Check(g.programs[1][0] == GunCard.Empty, "удаление хвоста");
        g.triple = g.scope = g.precision = true;
        g.blocks[1] = g.blocks[2] = BarrelBlock.Split;
        var full = g.Build(0);
        var directions = new System.Collections.Generic.HashSet<(int,float,float)>();
        for (int i = 0; i < full.Count; i++)
        {
            var offset = full.SplitOffset(i);
            Check(directions.Add((full.Muzzle(i),offset.x,offset.y)), "разные направления при лимите");
        }
        Check(full.Count == Shotgun.Limit && full.shield && full.round.spread < start.round.spread &&
            full.round.range == start.round.range && g.CameraPan==2, "прицел смещает камеру без ограничения полёта");
        g.triple = false;
        Check(!g.Shield, "смена ствола");
        g.shield = true;
        Check(g.Shield, "съёмный щит");
        g.shield = false;
        Check(!g.Shield, "снятие щита");
        g.programs[0] = new[]{GunCard.Water,GunCard.Timer,GunCard.Empty};
        Check(g.Build(0).round.trigger == GunCard.Empty, "пустой таймер");
        g.programs[0][2] = GunCard.Deposit;
        Check(g.Build(0).round.trigger == GunCard.Timer, "нагрузка");
        g.programs[0][0] = GunMaterial.Body(254);
        g.blocks[2] = GunMaterial.Trail(123);
        var custom = g.Build(0).round;
        Check(custom.body == GunMaterial.Body(254) && custom.trail == GunMaterial.Trail(123)
            && custom.trigger == GunCard.Timer && custom.payload == GunCard.Deposit, "материалы библиотеки");
        g.effects[0] = 9;
        g.effects[1] = 7;
        g.blocks[0] = g.blocks[1] = BarrelBlock.Split;
        g.volley = false;
        var fan = g.Build(0);
        g.Resize(1, 3);
        g.Resize(2, 3);
        Check(g.effects[1] == 0 && g.effects[0] == 9, "эффект принадлежит патрону");
        g.effects[0] = 0;
        Check(fan.Count == 16 && fan.round.effect == 9 && fan.round.body == custom.body
            && g.Build(0).round.effect == 0, "снимок эффекта при двойном делении");
    }

    static void ArtifactOrder()
    {
        var rack=new ArtifactRack();
        var g=new Shotgun {rack=rack};
        g.programs[0]=new[]{GunCard.Stone,GunCard.Blast};
        const GunNode barrel=GunNode.Barrel;
        var trace=new GunStep(GunOp.Trail,28);
        var split=new GunStep(GunOp.Split,4);
        var copy=new GunStep(GunOp.Multiply,2);
        int id=rack.Add(new GunArtifact(barrel,trace,split));
        rack.Put(barrel,0,0,id);
        var first=g.Build(0);
        Check(first.Count==4 && first.round.radius==1 && first.round.ImpactDamage==25 &&
            first.round.power==8 && first.round.volume==.25f && first.round.trails[0].amount==.25f,"след до делителя");
        rack.Flip(id);
        Check(g.Build(0).round.trails[0].amount==1 && first.round.trails[0].amount==.25f &&
            g.Build(1).Count==1,"оборот, снимок и второе дуло");
        int triple=rack.Add(new GunArtifact(barrel,split,trace,copy));
        rack.Put(barrel,0,0,triple);
        var shot=g.Build(0);
        Check(shot.Count==8 && shot.Branch(7).trails[0].amount==1 && shot.Branch(7).damage==.25f,"умножение доли");
        rack.Flip(triple);
        Check(g.Build(0).Count==8 && g.Build(0).round.trails[0].amount==.25f,"обратный порядок тройки");
        int four=rack.Add(new GunArtifact(barrel,copy,new GunStep(GunOp.Alternate),trace,new GunStep(GunOp.Wave)));
        rack.Put(barrel,0,0,four);
        shot=g.Build(0);
        Check(shot.Count==2 && shot.Branch(0).trails==null && shot.Branch(1).trails[0].amount==1 &&
            shot.Branch(0).sine && shot.Branch(1).sine,"ветви независимы");
        rack.Flip(four);
        Check(rack.Step(four,0).op==GunOp.Wave && rack.Step(four,1).op==GunOp.Trail &&
            rack.Step(four,2).op==GunOp.Alternate && rack.Step(four,3).op==GunOp.Multiply,"оборот четвёрки");
        rack.Flip(four);
        rack.Put(barrel,1,1,id);
        rack.Put(barrel,0,0,id);
        Check(rack.At(barrel,1,1)==four && rack.At(barrel,0,0)==id,"перестановка без копирования");
        rack.Put(barrel,0,1,triple);
        shot=g.Build(0);
        Check(shot.Count==32 && shot.round.trails.Length==2 && shot.round.trails[0].amount==.25f &&
            shot.round.trails[1].amount==.25f,"два следа и повторное деление");
        var isolated=rack.Copy();
        isolated.Clear();
        Check(rack.At(barrel,0,1)==triple && isolated.At(barrel,0,1)==-1,"независимость копии");
        int receiver=isolated.Add(new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Speed,2),new GunStep(GunOp.Repeat)));
        isolated.Put(GunNode.Receiver,0,0,receiver);
        g.rack=isolated;
        Check(g.Preview(0).round.speed==640,"повтор множителя колодки");
        isolated.Flip(receiver);
        Check(g.Preview(0).round.speed==320,"повтор до первого свойства");
    }
}
