using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class EvolutionSettings
{
    public bool tissueGrowth=true;
    [Tooltip("Повреждение вокселей и потеря функций вместо общих ХП у противников деревни")]
    public bool voxelDamage=true;
    internal EvolutionSettings Snapshot()
    {
        var copy=(EvolutionSettings)MemberwiseClone();
        copy.minutes=(float[])minutes?.Clone();
        copy.pool=(Mutation[])pool?.Clone();
        copy.appearance=(MorphBinding[])appearance?.Clone();
        copy.substances=(string[])substances?.Clone();
        return copy;
    }

    [Tooltip("Интервалы в минутах. Последнее значение повторяется.")]
    public float[] minutes={1,2,4,8};
    [Min(0)] public float warningSeconds=12;
    public string[] substances={"Water","Sand","Oil","Fire","Acid"};
    [Min(0)] public float rate=3,refill=2;
    [Tooltip("Пул мутаций. Повторы увеличивают вес варианта.")]
    public Mutation[] pool=(Mutation[])Enum.GetValues(typeof(Mutation));
    [Tooltip("Как уровни мутаций изменяют тело жителя. Не меняет боевые характеристики.")]
    public MorphBinding[] appearance=MorphBinding.Default();
    [Tooltip("Базовый шанс за импульс. Ранение удваивает шанс, утрата части тела утраивает его.")]
    [Range(0,1)] public float mutationChance=.12f;
    [Tooltip("Шанс поглощения землёй за цикл для обездвиженного или ползущего врага")]
    [Range(0,1)] public float burialChance=.35f;
    [Tooltip("Митоз разыгрывается один раз, только при срабатывании мутации")]
    [Range(0,1)] public float division=.01f,perLevel=.005f,adaptation=.30f;
}

internal sealed class EvolutionClock
{
    readonly double[] steps;
    internal double elapsed,next;
    internal int cycle;
    internal double Remaining => Math.Max(0,next-elapsed);
    internal float FractionLeft => (float)(Remaining/steps[Math.Min(cycle,steps.Length-1)]);
    internal EvolutionClock(float[] minutes)
    {
        if(minutes==null || minutes.Length==0) throw new ArgumentException("Нужен интервал эволюции");
        steps=new double[minutes.Length];
        for(int i=0;i<steps.Length;i++)
        {
            if(!(minutes[i]>0) || float.IsInfinity(minutes[i])) throw new ArgumentException("Некорректный интервал эволюции");
            steps[i]=Math.Round(minutes[i]*60d,5);
            if(steps[i]<.01) throw new ArgumentException("Минимальный шаг 0,01 секунды");
        }
        next=steps[0];
    }
    internal void Advance(double seconds,Action<int> impulse)
    {
        if(seconds<0 || double.IsInfinity(seconds) || double.IsNaN(seconds)) throw new ArgumentOutOfRangeException();
        elapsed+=seconds;
        while(elapsed>=next)
        {
            cycle++;
            next+=steps[Math.Min(cycle,steps.Length-1)];
            impulse(cycle);
        }
    }
}

internal sealed partial class VillagePopulation
{
    internal EvolutionClock clock;
    EvolutionSettings config;
    internal float PulseWarning => clock==null || config.warningSeconds<=0 ? 0 :
        Mathf.InverseLerp(Mathf.Min(10,config.warningSeconds),0,(float)clock.Remaining);
    internal bool advance;
    float flash;
    int warned=-1;
    internal void Configure(EvolutionSettings settings)
    {
        config=(settings ?? new EvolutionSettings()).Snapshot();
        morphRules=MorphBinding.Compile(config.appearance);
        try { clock=new EvolutionClock(config.minutes); }
        catch(ArgumentException error)
        {
            Debug.LogError(error.Message+". Использованы интервалы 1, 2, 4, 8.");
            clock=new EvolutionClock(new float[]{1,2,4,8});
        }
    }

    void TimeStep(float dt)
    {
        flash=Mathf.Max(0,flash-dt);
        clock.Advance(advance && !village.ImpactMode ? clock.Remaining : dt,ScheduleImpulse);
        advance=false;
        if(growthEnabled && config.tissueGrowth && !Processing && clock.Remaining<=config.warningSeconds)
            WarmGrowth();
        if(clock.Remaining<=config.warningSeconds && warned!=clock.cycle)
        {
            warned=clock.cycle;
            world?.sound?.Cue("Pulse",.62f,1.25f);
        }
    }

    // Only the world update owns the paused presentation and publication barrier.
    // Direct clock consumers (including the existing scenario runner) are synchronous.
    void ScheduleImpulse(int cycle)
    {
        if(!growthEnabled || !config.tissueGrowth){Impulse(cycle);return;}
        pulses.Enqueue(cycle);
    }

    void Impulse(int cycle)
    {
        flash=.65f;
        world?.sound?.Cue("Pulse",.91f,.72f);
        Mutate(cycle);
    }

    int Living
    {
        get { int count=0; foreach(var c in all) if(c.Alive) count++; return count; }
    }

    internal void Draw(float top=0)
    {
        if(clock==null) return;
        var color=GUI.color;
        if(flash>0)
        {
            GUI.color=new Color(.2f,1,.65f,.24f*flash);
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
        }
        if(Run) { GUI.color=color; return; }
        GUI.color=color;
        var tint=clock.Remaining<=config.warningSeconds ? GunPaint.Red : GunPaint.Gold;
        int left=(int)Math.Ceiling(clock.Remaining);
        float x=Screen.width*.5f-160;
        XenoMenu.Banner(new Rect(x-22,top+40,364,28),$"Цикл {clock.cycle}    •    Импульс через {left/60:00}:{left%60:00}    •    Враги {Living}",tint,13);
        if(!village.ImpactMode && MenuControls.Key(new Rect(x+65,top+72,190,27),"Следующий импульс")) advance=true;
    }
}

public enum Mutation
{
    Strength, Vitality, Haste, Reflex, Weight, Armor, Heat, Insulation, Breath, Recovery,
    Proliferation, Emitter, Detonation, BlastGuard, ChemicalGuard
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal readonly List<Mutation> traits=new();
        internal int cycle;
        internal float attackDelay;
        internal Mutation? exposure;
        internal int Level(Mutation mutation)
        {
            int n=0;
            foreach(var m in traits) if(m==mutation) n++;
            return n;
        }
    }

    void Observe(Creature c)
    {
        c.life.Damaged+=_=>c.hurt=true;
        c.life.Damaged+=type=>c.exposure=type switch
        {
            DamageType.Fire=>Mutation.Heat, DamageType.Electric=>Mutation.Insulation,
            DamageType.Chemical=>Mutation.ChemicalGuard, DamageType.Suffocation=>Mutation.Breath,
            DamageType.Blast=>Mutation.BlastGuard,_=>Mutation.Armor
        };
    }

    Mutation Choose(Creature c,SimRandom random)
    {
        if(c.exposure.HasValue && random.Rf()<config.adaptation) return c.exposure.Value;
        if(config.pool==null || config.pool.Length==0) return Mutation.Strength;
        return config.pool[random.Ri(config.pool.Length)];
    }


    internal static bool LostPart(Creature c)=>c.missing!=0 || c.missingAnimal!=0 || c.cuts.Count!=0;

    static bool NeedsRecovery(Creature c)
    {
        if(c.Wounded || LostPart(c) || c.life.HP<c.life.Max)return true;
        if(c.anatomy!=null)
        {
            foreach(var n in c.anatomy.nodes.Values)if(n.present && n.injury>0)return true;
        }
        else foreach(var state in c.condition.Values)if(state.injury>0)return true;
        return false;
    }

    internal float PulseChance(Creature c)=>
        Mathf.Clamp01(config.mutationChance*(LostPart(c)?3:NeedsRecovery(c)?2:1));

    // Independent stream: a missed pulse cannot perturb any other actor or
    // the program, placement and division rolls of a successful pulse.
    internal bool ReceivesPulse(Creature c,int cycle) =>
        GrowthCatalog.Seed(village.Seed,c.id,cycle,17)<2147483648d*PulseChance(c);

    internal void Mutate(int cycle)
    {
        var random=new SimRandom((uint)village.Seed);
        foreach(var c in all)
        {
            if(!c.Alive || c.cycle>=cycle || !village.InZone(c.position/vs)) continue;
            if(!ReceivesPulse(c,cycle))continue;
            random.Seed(cycle*2,c.id);
            var change=Choose(c,random);
            c.traits.Add(change);
            c.rights.Add(((long)c.id<<32)|(uint)cycle);
            if(change==Mutation.Emitter) SetEmitter(c,random);
            c.exposure=null;
            c.cycle=cycle;
            Stats(c);
            UpdateShape(c);
            random.Seed(cycle*2+1,c.id);
            bool split=random.Rf()<Chance(c);
            if(split) dividing.Add((c,null));
            if(c.body!=null) world?.sound?.MutationAt(c.position,split);
        }
        Divide();
    }
}
