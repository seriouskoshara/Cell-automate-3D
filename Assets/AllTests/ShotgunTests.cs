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

    public static void Run()
    {
        Timing();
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
        Check(first.Count==4 && first.round.radius==1 && first.round.ImpactDamage==7.5f &&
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
