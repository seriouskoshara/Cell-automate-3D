using System;
using System.Collections.Generic;
using Relic = VillagePopulation.Relic;

// Каталог переживает смену конфигурации, но не перезапуск попытки.
internal enum GunPart { None, Slot, Power, Blast, Timer, Split, Trail, Reload, Shield, Cold, Brace,
    Reserve, Scope, Stock, Sample, Mark, Fork, Boost }

internal sealed class RunParts
{
    internal int power, boosts;
    internal readonly HashSet<GunPart> owned = new();
    internal readonly List<byte> trails = new();
    internal int Slots => Has(GunPart.Slot) ? 3 : 2;
    internal bool Has(GunPart p) => owned.Contains(p);
    internal bool CanBreach => Slots == 3 && (power >= 3 || power >= 2 && Has(GunPart.Blast));
    internal string Missing => Slots < 3 ? "Нужен третий слот" : power < 2 ?
        $"Нужна сила ×{2-power}" : CanBreach ? "" : "Нужна ещё сила или взрыв";

    internal RunParts Copy()
    {
        var result = new RunParts { power=power, boosts=boosts };
        result.owned.UnionWith(owned);
        result.trails.AddRange(trails);
        return result;
    }

    internal bool Unlock(Relic item)
    {
        switch(item.Part)
        {
            case GunPart.Power: if(power>=3) return false; power++; return true;
            case GunPart.Boost: boosts++; return true;
            case GunPart.Trail:
                if(item.substance==0 || trails.Contains(item.substance)) return false;
                trails.Add(item.substance);
                return true;
            default: return owned.Add(item.Part);
        }
    }
}

// Отделяем выбранные карты от Next, текущего перелома и вылетевших снарядов.
internal sealed class RunLoadout
{
    internal bool manual, fast, shield, scope, stock;
    internal GunRelic rare;
    internal int bypassRound=-1, bypassBlock=-1;
    internal GunCard[][] cards = {
        new[] {GunCard.Stone,GunCard.Empty,GunCard.Empty,GunCard.Empty},
        new[] {GunCard.Stone,GunCard.Empty,GunCard.Empty,GunCard.Empty}
    };
    internal byte[] effects = new byte[2];
    internal BarrelBlock[] blocks = new BarrelBlock[3];

    internal RunLoadout Copy()
    {
        var copy=(RunLoadout)MemberwiseClone();
        copy.cards=new[]{(GunCard[])cards[0].Clone(),(GunCard[])cards[1].Clone()};
        copy.effects=(byte[])effects.Clone();
        copy.blocks=(BarrelBlock[])blocks.Clone();
        return copy;
    }

    internal void Automatic(RunParts parts)
    {
        manual=false;
        for(int i=0;i<2;i++)
        {
            cards[i][0]=GunCard.Stone;
            effects[i]=0;
            for(int j=1;j<=3;j++) cards[i][j]=j<=parts.power && j<=parts.Slots ? GunCard.Power : GunCard.Empty;
        }
        if(parts.Has(GunPart.Blast)) cards[1][parts.Slots]=GunCard.Blast;
    }

    internal void Equip(GunPart part,byte material)
    {
        switch(part)
        {
            case GunPart.Reload: fast=true; break;
            case GunPart.Shield: shield=true; break;
            case GunPart.Scope: scope=true; break;
            case GunPart.Stock: stock=true; break;
            case GunPart.Split:
            case GunPart.Trail:
                int empty=Array.IndexOf(blocks,BarrelBlock.Empty);
                if(empty>=0) blocks[empty]=part==GunPart.Split ? BarrelBlock.Split : GunMaterial.Trail(material);
                break;
            case GunPart.Sample when rare==GunRelic.None: rare=GunRelic.Sample; break;
            case GunPart.Mark when rare==GunRelic.None: rare=GunRelic.Mark; break;
            case GunPart.Fork when rare==GunRelic.None: rare=GunRelic.Fork; break;
        }
    }

    // Перенос уникальной карты работает и между разными патронами.
    internal bool SetCard(RunParts parts,int i,int j,GunCard card)
    {
        if(j<1 || j>parts.Slots) return false;
        if(card==GunCard.Blast && !parts.Has(GunPart.Blast) ||
           card==GunCard.Timer && !parts.Has(GunPart.Timer)) return false;
        var old=cards[i][j];
        if(card==old) return false;
        if(card==GunCard.Power && Array.FindAll(cards[i],v=>v==GunCard.Power).Length>=parts.power)
            return false;
        if(card is GunCard.Blast or GunCard.Timer)
        {
            for(int k=0;k<2;k++)
            {
                int pos=Array.IndexOf(cards[k],card);
                if(pos>0) cards[k][pos]=k==i ? old : GunCard.Empty;
            }
        }
        if(card is GunCard.Blast or GunCard.Deposit)
            for(int n=1;n<=parts.Slots;n++)
                if(cards[i][n] is GunCard.Blast or GunCard.Deposit) cards[i][n]=GunCard.Empty;
        cards[i][j]=card;
        manual=true;
        return true;
    }

    internal void Normalize(RunParts parts)
    {
        if(!manual) Automatic(parts);
        else for(int i=0;i<2;i++)
        {
            int power=0;
            for(int j=1;j<=3;j++)
            {
                var c=cards[i][j];
                if(j>parts.Slots || c==GunCard.Power && ++power>parts.power ||
                   c==GunCard.Blast && !parts.Has(GunPart.Blast) ||
                   c==GunCard.Timer && !parts.Has(GunPart.Timer)) cards[i][j]=GunCard.Empty;
            }
        }
        scope &= parts.Has(GunPart.Scope);
        stock &= parts.Has(GunPart.Stock);
        fast &= parts.Has(GunPart.Reload);
        shield &= parts.Has(GunPart.Shield);
        for(int j=0;j<blocks.Length;j++)
        {
            var b=blocks[j];
            if(b==BarrelBlock.Split && !parts.Has(GunPart.Split) ||
                (int)b<0 && !parts.trails.Contains((byte)-(int)b)) blocks[j]=BarrelBlock.Empty;
        }
        if(rare==GunRelic.Sample && !parts.Has(GunPart.Sample) ||
           rare==GunRelic.Mark && !parts.Has(GunPart.Mark) ||
           rare==GunRelic.Fork && !parts.Has(GunPart.Fork)) rare=GunRelic.None;
        if(rare!=GunRelic.Fork || bypassBlock<0 || blocks[bypassBlock]==BarrelBlock.Empty)
            bypassRound=bypassBlock=-1;
    }

    internal void Install(RunParts parts, Shotgun gun)
    {
        Normalize(parts);
        if(gun.programs[0].Length!=parts.Slots+1) gun.Resize(2,parts.Slots+1);
        for(int i=0;i<2;i++) Array.Copy(cards[i],gun.programs[i],parts.Slots+1);
        effects.CopyTo(gun.effects,0);
        blocks.CopyTo(gun.blocks,0);
        if(gun.relic!=rare) gun.Forget();
        gun.relic=rare;
        gun.bypassRound=bypassRound;
        gun.bypassBlock=bypassBlock;
        gun.fastReload=fast;
        gun.shield=shield;
        gun.scope=scope;
        gun.precision=stock;
        gun.reserve=parts.Has(GunPart.Reserve);
        gun.coldGrip=parts.Has(GunPart.Cold);
        gun.brace=parts.Has(GunPart.Brace);
        gun.runDamage=1+.1f*parts.boosts;
    }
}
