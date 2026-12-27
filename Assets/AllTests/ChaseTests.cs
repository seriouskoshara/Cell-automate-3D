using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Размеры стенда такие же, как в TestAI. Проёмы повторяют размеры генератора.
    void CheckChases(StringBuilder report)
    {
        const float dt=1f/60;
        var saved=hero;
        var built=new List<int>();
        void Build(int x,int y,int z,byte id)
        {
            int k=world.Idx(x,y,z);
            if(world.g[k]!=0) throw new InvalidOperationException("С11 стенд занят");
            ops.Create(k,id);built.Add(k);
        }
        try
        {
            foreach(var scene in new[]{"Улица","Калитка","Дом","Берег","Группа"})
            {
                if(scene=="Калитка" || scene=="Дом")
                {
                    int width=scene=="Дом"?HouseLayout.DoorWidth:HouseFurniture.WicketWidth;
                    for(int z=24;z<=72;z++)
                    for(int y=5;y<23;y++)
                        if(z<48-width/2 || z>=48-width/2+width || y>=5+HouseLayout.DoorHeight)
                            Build(36,y,z,1);
                }
                if(scene=="Берег")
                    for(int x=27;x<=42;x++)
                    for(int z=41;z<=55;z++)
                    for(int y=5;y<9;y++) Build(x,y,z,6);
                foreach(var weapon in village.data.weapons)
                {
                    if(weapon.id<=ToolKind.Rifle) continue;
                    hero=new PlayerController(world,registry,cameraTarget:true,vitals:new VitalSettings {maxHP=100})
                        {radius=2.5f*vs,height=12*vs,pos=new Vector3(53.5f,5,48.5f)*vs};
                    var combat=new ActorCombat(world,ops,registry,vs,hero,null,new VitalSettings()){population=this};
                    Creature Walker(int id,int offset)
                    {
                        var start=new Vector3(18.5f,5,48.5f+offset)*vs;
                        var enemy=new Creature {kind=Species.Human,id=id,root=id,position=start,
                            spawn=start,target=hero,visible=true,facing=Vector3.right,
                            resident=new Resident {settings=village.data},tool=new Implement(1,weapon.id,start)};
                        Size(enemy);
                        enemy.body=CreateBody(enemy);
                        enemy.body.pos=start;active.Add(enemy);
                        return enemy;
                    }
                    var c=Walker(1,0);
                    var body=c.body;
                    try
                    {
                        if(scene=="Группа") { Walker(2,-5);Walker(3,5); }
                        hero.Step(dt,-90,vs,0,0,false);
                        void Chase()
                        {
                            foreach(var person in active)
                            {
                                person.body.walkSpeed=WalkSpeed(person);
                                var wish=Flat(hero.pos-person.position).normalized;
                                AnimalMotion(person,ref wish,dt);
                                person.position=person.body.pos;
                            }
                        }
                        int frames=0;
                        while(!CanReach(c,hero) && frames<360) { Chase();frames++; }
                        if(!CanReach(c,hero)) throw new InvalidOperationException($"С11 {scene} {weapon.title} застрял {body.pos/vs}");
                        float gap=Flat(hero.pos-body.pos).magnitude-hero.radius-body.radius;
                        float cooldown=0;
                        body.Strike(dt,hero,true,ref cooldown,c.attackDelay,Windup(c),StrikeDot(c));
                        if(!body.Strike(Windup(c)+dt,hero,true,ref cooldown,c.attackDelay,Windup(c),StrikeDot(c)))
                            throw new InvalidOperationException("С11 нет удара "+weapon.title);
                        HitOpponent(c,hero,dt);
                        float loss=100-hero.life.HP;
                        Same(loss,weapon.damage,"С11 первый контакт "+weapon.title);
                        // Повтор сближения с ответным пинком, шагом назад и заряжанием.
                        hero.life.Reset();
                        body.pos=c.position=hero.pos-Vector3.right*(body.radius+hero.radius+.15f);
                        body.BreakStrike();c.drive=default;
                        hero.BeginKick();
                        for(int i=0;i<10;i++) combat.TickKick(dt);
                        if(body.life.Last.source!="Пинок") throw new InvalidOperationException("С11 пинок "+weapon.title);
                        var shotgun=new Shotgun();
                        shotgun.Reload();
                        bool dodge=false;
                        int hits=0;
                        float delay=0;
                        for(int i=0;shotgun.Remaining>0;i++)
                        {
                            hero.Step(dt,-90,vs,0,-1,false,dodge:i==18);
                            dodge|=hero.Dodging;
                            combat.TickKick(dt);
                            shotgun.Tick(dt);
                            delay-=dt;
                            if(!CanReach(c,hero)) Chase();
                            if(body.Strike(dt,hero,CanReach(c,hero)&&delay<=0,ref delay,c.attackDelay,Windup(c),StrikeDot(c)))
                            { HitOpponent(c,hero,dt);hits++; }
                        }
                        if(!dodge || hero.life.Dead || !shotgun.Fire(out _))
                            throw new InvalidOperationException($"С11 не вышел из контакта {scene} {weapon.title} • шаг {dodge}, HP {hero.life.HP}");
                        report.AppendLine($"CHASE {scene} {weapon.title} • подход {frames*dt:F2} с • зазор {gap:F2} м • урон {loss:F0} • ответных {hits} • HP {hero.life.HP}");
                    }
                    finally
                    {
                        foreach(var a in active) a.body.Dispose();
                        active.Clear();
                        hero.Dispose();
                    }
                }
                foreach(int k in built) ops.Clear(k);
                built.Clear();
            }
            report.AppendLine("PASS С11 шесть инструментов × пять ситуаций • пинок, шаг и перезарядка");
        }
        finally
        {
            hero=saved;
            foreach(int k in built) ops.Clear(k);
        }
    }
}
