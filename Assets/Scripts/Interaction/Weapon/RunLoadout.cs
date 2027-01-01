using System;
using System.Collections.Generic;
using Relic = VillagePopulation.Relic;

// Каталог переживает смену конфигурации, но не перезапуск попытки.
internal enum GunPart { None, Slot, Power, Blast, Timer, Split, Trail, Reload, Shield, Cold, Brace,
    Reserve, Scope, Stock, Sample, Mark, Fork, Exchange, Boost, Converter, Substance, Artifact,
    Spray, Generator, Displacer, Absorber, Compressor, Replicator, Reflector, LongScope, Damper }

internal sealed class RunParts
{
    internal int power;
    internal readonly HashSet<GunPart> owned=new();
    internal readonly List<GunCard> bodies=new(){GunCard.Stone,GunCard.Water,GunCard.Oil,GunCard.Sand};
    internal int Slots=>Has(GunPart.Slot) ? 3 : 2;
    internal bool Has(GunPart p)=>owned.Contains(p);
    internal bool CanBreach=>Slots==3 && (power>=3 || power>=2 && Has(GunPart.Blast));
    internal bool BreachReady(FreeParticles particles)=>CanBreach &&
        particles.HullDamage(Has(GunPart.Blast)?144:108)>0;
    internal string Missing=>Slots<3 ? "Нужно третье гнездо" : power<2 ?
        $"Нужны усилители ×{2-power}" : CanBreach ? "" : "Нужен усилитель или взрыв";

    internal static GunCard Shell(GunPart part)=>part switch
    {
        GunPart.Blast=>GunCard.Blast, GunPart.Converter=>GunCard.Convert,
        >=GunPart.Spray and <=GunPart.Reflector=>GunCard.Spray+(part-GunPart.Spray),
        _=>GunCard.Empty
    };
    internal bool CanLoad(GunCard shell)
    {
        if(shell is GunCard.Buckshot or GunCard.Deposit or GunCard.Open) return true;
        foreach(var part in owned) if(Shell(part)==shell && shell!=GunCard.Empty) return true;
        return false;
    }

    internal RunParts Copy()
    {
        var result=new RunParts {power=power};
        result.owned.UnionWith(owned);
        result.bodies.Clear();
        result.bodies.AddRange(bodies);
        return result;
    }

    internal bool Unlock(Relic item)
    {
        if(item.Part==GunPart.Substance)
        {
            var body=GunMaterial.Body(item.substance);
            if(item.substance==0 || bodies.Contains(body)) return false;
            bodies.Add(body);
            return true;
        }
        if(item.Part==GunPart.Power)
        {
            if(power>=3) return false;
            power++;
            return true;
        }
        return owned.Add(item.Part);
    }
}

internal sealed class RunLoadout
{
    internal ArtifactRack rack=new();
    internal bool manual;
    internal GunPart scope,stock;
    internal GunRelic rare;
    internal int bypassRound=-1,bypassBlock=-1;
    internal GunCard[] bases={GunCard.Stone,GunCard.Stone};
    internal GunCard[] shells={GunCard.Buckshot,GunCard.Buckshot};
    int[] boosters=new int[6];

    internal RunLoadout Copy()
    {
        var copy=(RunLoadout)MemberwiseClone();
        copy.rack=rack.Copy();
        copy.bases=(GunCard[])bases.Clone();
        copy.shells=(GunCard[])shells.Clone();
        copy.boosters=(int[])boosters.Clone();
        return copy;
    }

    internal void UnlockPair(int pair)
    {
        for(int i=0;i<2;i++)
        {
            int id=rack.Add(new GunArtifact(GunNode.Receiver,
                new GunStep(GunOp.Power,1.5f),new GunStep(GunOp.Impulse,1.1f)));
            if(pair<ArtifactRack.Slots)boosters[2*pair+i]=id;
        }
    }

    internal void Automatic(RunParts parts)
    {
        manual=false;
        rack.Clear();
        for(int i=0;i<2;i++)
        {
            bases[i]=GunCard.Stone;
            bool blast=i==1 && parts.Has(GunPart.Blast);
            // Для пролома нужен неделимый заряд. До сборки комплекта оставляем дробь.
            shells[i]=blast ? GunCard.Blast : parts.power>=3 && parts.Slots>=3 ? GunCard.Deposit : GunCard.Buckshot;
            int n=Math.Min(parts.power,parts.Slots-(blast ? 1 : 0));
            for(int j=0;j<n;j++) rack.Put(GunNode.Receiver,i,j,boosters[2*j+i]);
        }
    }

    internal void Equip(GunPart part)
    {
        switch(part)
        {
            case GunPart.Scope: case GunPart.LongScope: scope=part;break;
            case GunPart.Stock: case GunPart.Damper: stock=part;break;
            case GunPart.Sample when rare==GunRelic.None: rare=GunRelic.Sample;break;
            case GunPart.Mark when rare==GunRelic.None: rare=GunRelic.Mark;break;
            case GunPart.Exchange when rare==GunRelic.None: rare=GunRelic.Exchange;break;
            case GunPart.Fork when rare==GunRelic.None: rare=GunRelic.Fork;break;
        }
    }

    internal bool SetShell(RunParts parts,int i,GunCard shell)
    {
        if(!parts.CanLoad(shell)) return false;
        shells[i]=shell;
        manual=true;
        return true;
    }

    internal void Install(RunParts parts,Shotgun gun)
    {
        for(int i=0;i<2;i++) if(!parts.CanLoad(shells[i])) shells[i]=GunCard.Deposit;
        if(!parts.Has(scope)) scope=GunPart.None;
        if(!parts.Has(stock)) stock=GunPart.None;
        if(rare==GunRelic.Sample && !parts.Has(GunPart.Sample) ||
           rare==GunRelic.Mark && !parts.Has(GunPart.Mark) ||
           rare==GunRelic.Exchange && !parts.Has(GunPart.Exchange) ||
           rare==GunRelic.Fork && !parts.Has(GunPart.Fork)) rare=GunRelic.None;
        if(rare!=GunRelic.Fork) bypassRound=bypassBlock=-1;
        gun.rack=rack;
        gun.Resize(2,1);
        for(int i=0;i<2;i++) gun.programs[i][0]=bases[i];
        gun.shells=(GunCard[])shells.Clone();
        Array.Clear(gun.effects,0,gun.effects.Length);
        gun.blocks=Array.Empty<BarrelBlock>();
        if(gun.relic!=rare) gun.Forget();
        gun.relic=rare;
        gun.bypassRound=bypassRound;
        gun.bypassBlock=bypassBlock;
        gun.fastReload=rack.Active(GunOp.Reload);
        gun.shield=rack.Active(GunOp.Shield);
        gun.scope=scope!=GunPart.None;
        gun.longScope=scope==GunPart.LongScope;
        gun.precision=stock==GunPart.Stock;
        gun.damper=stock==GunPart.Damper;
        gun.reserve=rack.Active(GunOp.Reserve);
        gun.coldGrip=rack.Active(GunOp.Cold);
        gun.brace=rack.Active(GunOp.Brace);
    }
}
