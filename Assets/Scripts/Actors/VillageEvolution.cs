using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class EvolutionSettings
{
    internal EvolutionSettings Snapshot()
    {
        var copy=(EvolutionSettings)MemberwiseClone();
        copy.minutes=(float[])minutes?.Clone();
        copy.pool=(Mutation[])pool?.Clone();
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
    [Range(0,1)] public float division=.05f,perLevel=.05f,adaptation=.30f;
}

internal sealed class EvolutionClock
{
    readonly double[] steps;
    internal double elapsed,next;
    internal int cycle;
    internal double Remaining => Math.Max(0,next-elapsed);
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
    internal bool advance;
    float flash;
    int warned=-1;
    internal void Configure(EvolutionSettings settings)
    {
        config=(settings ?? new EvolutionSettings()).Snapshot();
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
        clock.Advance(advance && !village.ImpactMode ? clock.Remaining : dt,Impulse);
        advance=false;
        if(clock.Remaining<=config.warningSeconds && warned!=clock.cycle)
        {
            warned=clock.cycle;
            world?.sound?.Cue("Pulse",.62f,1.25f);
        }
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

    internal void Draw()
    {
        if(clock==null) return;
        var color=GUI.color;
        if(flash>0)
        {
            GUI.color=new Color(.2f,1,.65f,.24f*flash);
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
        }
        GUI.color=clock.Remaining<=config.warningSeconds ? new Color(1,.65f,.35f) : color;
        int left=(int)Math.Ceiling(clock.Remaining);
        float x=Screen.width*.5f-160;
        GUI.Box(new Rect(x,44,320,25),$"Цикл {clock.cycle}    •    Импульс через {left/60:00}:{left%60:00}    •    Враги {Living}");
        GUI.color=color;
        if(!village.ImpactMode && GUI.Button(new Rect(x+65,70,190,24),"Следующий импульс")) advance=true;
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
        internal float attackDelay=1.2f;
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

    static void Stats(Creature c)
    {
        float old=c.life.HP/c.life.Max;
        var s=c.life.settings;
        float baseline=c.baseHealth*Mathf.Pow(.70f,c.generation);
        s.maxHP=Mathf.Max(1,baseline*(1+.35f*c.Level(Mutation.Vitality)));
        c.life.SetFraction(old);
        c.force=c.baseForce*Mathf.Pow(.80f,c.generation)*(1+.3f*c.Level(Mutation.Strength));
        c.speed=Mathf.Min(8,c.baseSpeed*Mathf.Pow(1.1f,c.generation)*(1+.2f*c.Level(Mutation.Haste)));
        c.mass=Mathf.Max(.12f,c.baseMass*Mathf.Pow(.65f,c.generation)*(1+.4f*c.Level(Mutation.Weight)));
        c.attackDelay=1.2f/(1+.25f*c.Level(Mutation.Reflex));
        s.physical=Mathf.Min(.85f,(c.kind==Species.Boar?.25f:0)+.14f*c.Level(Mutation.Armor));
        s.fire=Mathf.Min(.9f,(c.kind is Species.Sheep or Species.Ram?-.5f:0)+.25f*c.Level(Mutation.Heat));
        s.blast=Mathf.Min(.9f,.2f*c.Level(Mutation.BlastGuard));
        s.chemical=Mathf.Min(.9f,.2f*c.Level(Mutation.ChemicalGuard));
        s.electric=Mathf.Min(.9f,.2f*c.Level(Mutation.Insulation));
        s.suffocation=Mathf.Min(.9f,.2f*c.Level(Mutation.Breath));
    }

    internal void Mutate(int cycle)
    {
        var random=new SimRandom((uint)village.Seed);
        foreach(var c in all)
        {
            if(!c.Alive || c.cycle>=cycle || !village.InZone(c.position/vs)) continue;
            random.Seed(cycle*2,c.id);
            var change=Choose(c,random);
            c.traits.Add(change);
            c.rights.Add(((long)c.id<<32)|(uint)cycle);
            if(change==Mutation.Emitter) SetEmitter(c,random);
            c.exposure=null;
            c.cycle=cycle;
            Stats(c);
            random.Seed(cycle*2+1,c.id);
            if(random.Rf()<Chance(c)) dividing.Add(c);
        }
        Divide();
    }
}
