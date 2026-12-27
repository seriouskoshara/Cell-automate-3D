using System.Collections.Generic;
using UnityEngine;

internal enum Stat
{
    Health, Diameter, Height, Mass, Speed, Force, Period, Recovery,
    Physical, Fire, Blast, Electric, Chemical, Suffocation,
    Sight, Memory, CallPeriod, Windup, ContactDamage, Push, Reach,
    Spread, ReloadTime, Range, Lead, ShotInterval,
    ChargeTime, DiveSpeed, DiveRecovery, Division, EmissionRate, Refill,
    WalkFactor, JumpFactor, ReloadFactor, Acceleration, Braking, Turn
}

internal enum StatSource
{
    Species, Build, Generation, Trait, Floor, Skill, Anger, Fury, Patrol,
    Friends, Charge, Cover, Shrub, Net, Coating, Water, Body, Target, Run, Cartridge, Common,
    Personal, Alcohol, Infected, Equipment
}

// Проценты одного источника складываются до применения. Отдельные Multiply независимы.
internal enum StatOp { Set, Add, Percent, Multiply, DivideByRate, AtLeast, AtMost }
internal enum StatCondition { Always, NoTargetMemory, Angry, Furious, Patrolling, Nearby, Charging,
    Supporting, InShrub, InNet, Coated, Immersed }

internal readonly struct StatStep
{
    internal readonly Stat stat;
    internal readonly StatSource source;
    // Внутри источника ключом служит номер вида, комплекции, мутации, навыка или материала.
    internal readonly int key,level;
    internal readonly StatOp op;
    internal readonly StatCondition condition;
    internal readonly float operand,before,after,seconds; // -1 до смены состояния

    internal StatStep(Stat stat,StatSource source,int key,int level,StatOp op,float operand,
        float before,float after,StatCondition condition,float seconds)
    {
        this.stat=stat; this.source=source; this.key=key; this.level=level; this.op=op;
        this.operand=operand; this.before=before; this.after=after;
        this.condition=condition; this.seconds=seconds;
    }
}

// Расчёт в стеке. Только при явном запросе записываем шаги в переданный буфер.
internal readonly struct StatValue
{
    readonly Stat stat;
    readonly List<StatStep> steps;
    internal readonly float value;

    internal StatValue(Stat stat,float value,List<StatStep> steps)
    {
        this.stat=stat;
        this.value=value;
        this.steps=steps;
    }

    internal static StatValue Start(Stat stat,float value,List<StatStep> steps,
        StatSource source=StatSource.Common,int key=0)
    {
        steps?.Add(new StatStep(stat,source,key,1,StatOp.Set,value,0,value,StatCondition.Always,-1));
        return new StatValue(stat,value,steps);
    }

    internal StatValue Apply(StatSource source,StatOp op,float operand,int key=0,int level=1,
        StatCondition condition=StatCondition.Always,float seconds=-1)
    {
        float next=op switch
        {
            StatOp.Set=>operand,
            StatOp.Add=>value+operand,
            StatOp.Percent=>value*(1+operand),
            StatOp.Multiply=>value*operand,
            StatOp.DivideByRate=>value/(1+operand),
            StatOp.AtLeast=>Mathf.Max(operand,value),
            StatOp.AtMost=>Mathf.Min(operand,value),
            _=>throw new System.ArgumentOutOfRangeException(nameof(op))
        };
        steps?.Add(new StatStep(stat,source,key,level,op,operand,value,next,condition,seconds));
        return new StatValue(stat,next,steps);
    }

    internal StatValue Times(StatSource source,float factor,StatCondition condition,float seconds=-1) =>
        Apply(source,StatOp.Multiply,factor,condition:condition,seconds:seconds);

    internal StatValue AtLeast(float bound) => Apply(StatSource.Floor,StatOp.AtLeast,bound);

    internal StatValue Generation(int count,float factor) => count==0 ? this :
        Apply(StatSource.Generation,StatOp.Multiply,Mathf.Pow(factor,count),level:count);

    internal StatValue Trait(Mutation mutation,int level,float increment,StatOp op=StatOp.Percent) =>
        level==0 ? this : Apply(StatSource.Trait,op,increment*level,(int)mutation,level);
}
