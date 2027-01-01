using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        // Пересчитываем вместе с массой, а не при каждом повороте.
        internal float inertia=1;
    }

    // В одном цикле возможно несколько событий. В расчёт входит одна операция
    // на ключ (характеристика, мутация) с общим уровнем, независимо от порядка событий.
    readonly struct CreatureStats
    {
        internal readonly float health,force,speed,mass,period,physical,fire,blast,chemical,electric,suffocation;

        internal CreatureStats(Creature c,List<StatStep> steps=null)
        {
            var p=c.profile;
            int g=c.generation;
            int Level(Mutation mutation) => c.GlobalLevel(mutation);
            StatValue Base(Stat id,float value) =>
                StatValue.Start(id,value,steps,StatSource.Species,(int)p.kind);
            // У людей и собак типовая комплекция соответствует остатку 1.
            bool variant=steps!=null && (p.kind is Species.Human or Species.Dog) && c.root%3!=1;
            var standard=variant ? new CreatureProfile(p.kind,1) : p;
            StatValue Build(Stat id,float normal,float actual)
            {
                var v=Base(id,normal);
                return variant ? v.Apply(StatSource.Build,StatOp.Set,actual,c.root%3) : v;
            }

            if(steps!=null)
            {
                var diameter=Build(Stat.Diameter,standard.diameter,p.diameter);
                var height=Build(Stat.Height,standard.height,p.height);
                if(c.resident?.hasLook==true)
                {
                    height=height.Apply(StatSource.Personal,StatOp.Add,c.resident.look.heightOffset*(ResidentLook.WorldScale/16f));
                    if(c.morph.extra!=0)height=height.Apply(StatSource.Body,StatOp.Add,c.morph.extra*(ResidentLook.WorldScale/16f),(int)Stat.Height);
                }
                if(c.sizeFactor!=1)
                {
                    diameter.Apply(StatSource.Body,StatOp.Multiply,c.sizeFactor,(int)Stat.Diameter);
                    height.Apply(StatSource.Body,StatOp.Multiply,c.sizeFactor,(int)Stat.Height);
                }
            }
            health=Build(Stat.Health,standard.health,p.health).Generation(g,.70f)
                .Trait(Mutation.Vitality,Level(Mutation.Vitality),.35f).AtLeast(1).value;
            force=Build(Stat.Force,standard.force,p.force).Generation(g,.80f)
                .Trait(Mutation.Strength,Level(Mutation.Strength),.3f).value;
            var movement=Build(Stat.Speed,standard.speed,p.speed);
            if(c.resident?.settings!=null)
                movement=movement.Apply(StatSource.Infected,StatOp.Set,VillageCatalog.ByBuild(c.resident.settings.pace,c.root),c.root%3);
            if(c.resident!=null && c.Weapon!=ToolKind.Fists)
                movement=movement.Apply(StatSource.Equipment,StatOp.Multiply,c.Gear.speed,(int)c.Weapon);
            speed=movement.Generation(g,1.1f)
                .Trait(Mutation.Haste,Level(Mutation.Haste),.2f).value;
            mass=Build(Stat.Mass,standard.mass,p.mass).Generation(g,.65f)
                .Trait(Mutation.Weight,Level(Mutation.Weight),.4f).AtLeast(CreatureProfile.MinMass).value;
            if(c.effects!=null)
            {
                var weight=new StatValue(Stat.Mass,mass,steps)
                    .Apply(StatSource.Body,StatOp.Multiply,c.effects.tissueMass,(int)Stat.Mass);
                if(c.effects.volumeScale!=1)
                    weight=weight.Apply(StatSource.Body,StatOp.Multiply,c.effects.volumeScale,(int)Stat.Height);
                mass=weight.value;
                speed=new StatValue(Stat.Speed,speed,steps)
                    .Apply(StatSource.Body,StatOp.Multiply,c.effects.pace,(int)Stat.Speed)
                    .Apply(StatSource.Body,StatOp.Multiply,c.effects.mobility,(int)Stat.Mass).value;
                force=new StatValue(Stat.Force,force,steps).Apply(StatSource.Body,StatOp.Multiply,c.effects.power,(int)Stat.Force).value;
            }
            var cycle=Base(Stat.Period,CreatureProfile.Period);
            if(c.tool!=null) cycle=cycle.Apply(StatSource.Equipment,StatOp.Set,c.Gear.period,(int)c.Weapon);
            if(c.effects!=null)cycle=cycle.Apply(StatSource.Body,StatOp.Multiply,c.effects.period,(int)Stat.Period);
            period=cycle
                .Trait(Mutation.Reflex,Level(Mutation.Reflex),.25f,StatOp.DivideByRate).value;

            float Resist(Stat stat,float start,Mutation mutation,float increment=.2f) =>
                Base(stat,start).Trait(mutation,Level(mutation),increment,StatOp.Add).value;
            physical=Resist(Stat.Physical,p.physical,Mutation.Armor,.14f);
            fire=Resist(Stat.Fire,p.fire,Mutation.Heat,.25f);
            blast=Resist(Stat.Blast,0,Mutation.BlastGuard);
            chemical=Resist(Stat.Chemical,0,Mutation.ChemicalGuard);
            electric=Resist(Stat.Electric,0,Mutation.Insulation);
            suffocation=Resist(Stat.Suffocation,0,Mutation.Breath);
        }

        internal void ApplyMotion(Creature c)
        {
            c.force=force;
            c.life.settings.walkSpeed=speed;
            c.life.bodyMass=mass;
            // Сила мышц растёт как площадь сечения, масса — как объём.
            // Для геометрически подобных тел удвоение роста вдвое замедляет разгон.
            float reference=Mathf.Max(CreatureProfile.MinMass,c.profile.mass);
            c.inertia=mass>reference?Mathf.Pow(reference/mass,1f/3):1;
            c.attackDelay=period;
        }
    }

    static void Stats(Creature c)
    {
        var next=new CreatureStats(c);
        float fraction=c.life.HP/c.life.Max;
        var s=c.life.settings;
        if(!c.life.UsesTissue)s.maxHP=next.health;
        c.life.SetFraction(fraction);
        next.ApplyMotion(c);
        s.physical=next.physical;
        s.fire=next.fire;
        s.blast=next.blast;
        s.chemical=next.chemical;
        s.electric=next.electric;
        s.suffocation=next.suffocation;
    }

    static float Sight(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.Sight,c.profile.sight,steps,StatSource.Species,(int)c.kind);
        if(c.effects!=null)v=v.Apply(StatSource.Body,StatOp.Multiply,c.effects.senses,(int)Stat.Sight);
        if(c.Person && c.skill==Skill.Hunter)
            v=v.Apply(StatSource.Skill,StatOp.Add,5,(int)c.skill);
        if(c.resident?.traits.Contains("trait.keen")==true)
            v=v.Apply(StatSource.Personal,StatOp.Add,3);
        if(c.life?.tissue is TissueBody t && t.reaction.face>0)
            v=v.Times(StatSource.Body,1-.28f*t.reaction.face,StatCondition.Coated);
        return v.value;
    }

    internal static float Spread(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.Spread,Training(c).spread,steps,StatSource.Skill,(int)c.skill);
        if(c.motor!=null)v=v.Apply(StatSource.Body,StatOp.Multiply,1+2*(1-c.motor.gripQuality)+(c.motor.braced?0:.45f),(int)Stat.Force);
        if(c.effects!=null)v=v.Apply(StatSource.Body,StatOp.Multiply,c.effects.focus,(int)Stat.Spread);
        if(c.life?.tissue is TissueBody t && t.reaction.AimLoss>0)
            v=v.Apply(StatSource.Body,StatOp.Add,t.reaction.AimLoss,(int)Stat.Spread,condition:StatCondition.Coated);
        if(c.alcohol>0) v=v.Apply(StatSource.Alcohol,StatOp.Add,3*c.alcohol,level:c.alcohol,seconds:c.soberIn);
        return v.value;
    }

    static float MemoryDuration(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.Memory,CreatureProfile.Memory,steps);
        if(c.effects!=null)v=v.Apply(StatSource.Body,StatOp.Multiply,c.effects.memory,(int)Stat.Memory);
        return c.furious ? v.Times(StatSource.Fury,2,StatCondition.Furious).value : v.value;
    }

    static float Recovery(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.Recovery,0,steps);
        if(c.effects?.healing>0)v=v.Apply(StatSource.Body,StatOp.Add,c.effects.healing,(int)Stat.Recovery);
        int level=c.Level(Mutation.Recovery);
        if(level>0 && c.memory<=0)
            v=v.Apply(StatSource.Trait,StatOp.Add,level,(int)Mutation.Recovery,level,StatCondition.NoTargetMemory);
        return v.value;
    }

    static float WalkSpeed(Creature c,List<StatStep> steps=null)
    {
        // Продолжение Speed после эволюции, до выбора шага и тарана.
        var v=new StatValue(Stat.Speed,c.speed,steps);
        if(c.resident?.traits.Contains("trait.limp")==true)
            v=v.Apply(StatSource.Personal,StatOp.Multiply,.94f);
        if(c.alcohol>0) v=v.Apply(StatSource.Alcohol,StatOp.Multiply,Mathf.Pow(.97f,c.alcohol),level:c.alcohol,seconds:c.soberIn);
        if(c.anger>0) v=v.Times(StatSource.Anger,1.6f,StatCondition.Angry,c.anger);
        else if(c.furious) v=v.Times(StatSource.Fury,1.12f,StatCondition.Furious);
        if(c.intent==Intent.Patrol) v=v.Times(StatSource.Patrol,.42f,StatCondition.Patrolling);
        float support=c.body!=null ? c.LegPace : c.storedPace;
        if(support!=1) v=v.Apply(StatSource.Body,StatOp.Multiply,support,(int)Stat.WalkFactor);
        return v.value;
    }

    static float ChargeSpeed(float speed,float seconds,List<StatStep> steps=null) =>
        new StatValue(Stat.Speed,speed,steps)
            .Times(StatSource.Charge,CreatureProfile.ChargeFactor,StatCondition.Charging,seconds).value;

    static float ContactDamage(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.ContactDamage,c.force,steps,StatSource.Body,(int)Stat.Force);
        if(c.profile.CanDive) return v.value;
        // У оружия свой базовый урон. Наследуем изменения силы от поколения и мутаций.
        if(c.tool!=null) v=v.Apply(StatSource.Equipment,StatOp.Multiply,c.Gear.damage/c.profile.force,(int)c.Weapon);
        if(c.life?.tissue is TissueBody t && t.reaction.hands>0 && (c.motor==null || c.effects?.handStrike==true))
            v=v.Times(StatSource.Body,1-.32f*t.reaction.hands,StatCondition.Coated);
        if(c.anger>0) v=v.Times(StatSource.Anger,1.8f,StatCondition.Angry,c.anger);
        int count=c.friends;
        if(count>0) v=v.Apply(StatSource.Friends,StatOp.Percent,.1f*count,
            level:count,condition:StatCondition.Nearby);
        return v.value;
    }

    static float Reach(Creature c,List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.Reach,c.body.radius,steps,StatSource.Body,(int)Stat.Diameter);
        if(c.extraReach>0)v=v.Apply(StatSource.Body,StatOp.Add,c.extraReach,(int)Stat.Reach);
        if(c.target!=null) v=v.Apply(StatSource.Target,StatOp.Add,c.target.radius);
        return c.tool!=null ? v.Apply(StatSource.Equipment,StatOp.Add,c.Gear.reach,(int)c.Weapon).value :
            v.Apply(StatSource.Species,StatOp.Add,CreatureProfile.Reach,(int)c.kind).value;
    }

    static float Handling(Creature c,Stat stat,Vector3 rates,List<StatStep> steps=null)
    {
        var v=StatValue.Start(stat,VillageCatalog.ByBuild(rates,c.root),steps,StatSource.Build,c.root%3);
        return c.inertia==1?v.value:v.Apply(StatSource.Body,StatOp.Multiply,c.inertia,(int)Stat.Mass).value;
    }

    static float DiveSpeed(Creature c,List<StatStep> steps=null) =>
        StatValue.Start(Stat.DiveSpeed,c.speed,steps,StatSource.Body,(int)Stat.Speed)
            .AtLeast(CreatureProfile.DiveMinSpeed).value;

    static float DivePause(Creature c,List<StatStep> steps=null) =>
        StatValue.Start(Stat.DiveRecovery,CreatureProfile.DiveRecovery,steps,StatSource.Species,(int)c.kind)
            .Apply(StatSource.Body,StatOp.Add,c.attackDelay,(int)Stat.Period).value;

    // Снимок для одного ID. Вызывающий переиспользует список. Не меняем HP, таймеры,
    // решение ИИ или случайное состояние, не создаём тело у выгруженного существа.
    internal void Explain(Creature c,List<StatStep> steps)
    {
        steps.Clear();
        _=new CreatureStats(c,steps);
        Sight(c,steps);
        MemoryDuration(c,steps);
        Recovery(c,steps);
        StatValue.Start(Stat.CallPeriod,c.profile.CallPeriod,steps,StatSource.Species,(int)c.kind);
        if(config!=null)
        {
            Chance(c,steps);
            if(c.substance!=0)
            {
                Accumulation(c,1,steps);
                StatValue.Start(Stat.Refill,config.refill,steps,StatSource.Run);
            }
        }
        ContactDamage(c,steps);
        if(c.profile.CanDive)
        {
            DiveSpeed(c,steps);
            DivePause(c,steps);
            return;
        }

        Windup(c,steps);
        Push(c,steps,c.target?.life);
        if(c.CanCharge)
            StatValue.Start(Stat.ChargeTime,CreatureProfile.ChargeDuration,steps,StatSource.Species,(int)c.kind);
        bool armed=c.profile.CanShoot && c.rifle!=null;
        if(armed)
        {
            var gun=Training(c);
            Spread(c,steps);
            StatValue.Start(Stat.ReloadTime,gun.reload,steps,StatSource.Skill,(int)c.skill);
            StatValue.Start(Stat.Lead,gun.lead,steps,StatSource.Skill,(int)c.skill);
            RifleRange(c,steps);
            float distance=c.target==null ? 0 : (c.target.pos-c.position).magnitude;
            ShotInterval(c,distance,steps);
        }
        c.life.surface.ExplainFactors(steps,c.profile.JumpsObstacles,armed);
        if(c.profile.JumpsObstacles && c.effects!=null)
            new StatValue(Stat.JumpFactor,c.life.surface.Jump,steps)
                .Apply(StatSource.Body,StatOp.Multiply,c.effects.jump,(int)Stat.JumpFactor);
        if(c.body==null || !c.Alive) return;
        if(c.resident?.settings is VillageCatalog data)
        {
            Handling(c,Stat.Acceleration,data.acceleration,steps);
            Handling(c,Stat.Braking,data.braking,steps);
            Handling(c,Stat.Turn,data.turnDegrees,steps);
        }
        Reach(c,steps);
        float speed=WalkSpeed(c,steps);
        if(c.CanCharge && c.charge>0) speed=ChargeSpeed(speed,c.charge,steps);
        c.body.GroundSpeed(speed,steps);
    }
}
