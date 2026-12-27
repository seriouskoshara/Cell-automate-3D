using System;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed class Relic
    {
        internal Vector3 position;
        internal Mutation kind;
        internal GunPart fixedPart;
        internal byte substance;
        internal string substanceName;
        internal GunArtifact artifact;
        internal bool slot,split,component;
        internal GunPart Part => fixedPart!=GunPart.None ? fixedPart : slot ? GunPart.Slot :
            split ? GunPart.Split : kind switch
        {
            Mutation.Strength=>GunPart.Power, Mutation.Detonation=>component ? GunPart.Blast : GunPart.Timer,
            Mutation.Emitter=>GunPart.Trail, Mutation.Proliferation=>GunPart.Split,
            Mutation.Armor=>GunPart.Shield, Mutation.Reflex=>GunPart.Reload,
            Mutation.Weight=>GunPart.Brace, Mutation.Recovery=>GunPart.Reserve, Mutation.Heat=>GunPart.Cold,
            _=>GunPart.Boost
        };
        internal string Title=>WeaponText;
        internal string WeaponText => Part switch
        {
            GunPart.Power=>"Пара усилителей", GunPart.Slot=>"Третий слот",
            GunPart.Blast=>"Оболочка · взрыв", GunPart.Timer=>"Таймер + доведение",
            GunPart.Converter=>"Превращатель", GunPart.Substance=>substanceName,
            GunPart.Artifact=>artifact.node==GunNode.Barrel ? "Дуло" : "Колодка",
            GunPart.Split=>"Деление ×4 + веер", GunPart.Reload=>"Ускоритель · 0,75 с",
            GunPart.Shield=>"Щит от обломков", GunPart.Cold=>"Обычная зарядка в огне",
            GunPart.Reserve=>"После ранения −0,3 с / 8 с", GunPart.Brace=>"Упор · толчки ×0,5 с ПКМ",
            GunPart.Trail=>"След вещества", GunPart.Scope=>"Дальний прицел",
            GunPart.Stock=>"Стабилизатор", GunPart.Sample=>"Слепок", GunPart.Mark=>"Зарубка",
            GunPart.Fork=>"Развилка", GunPart.Exchange=>"Пространственный обменник", GunPart.LongScope=>"Оптика ×3", GunPart.Damper=>"Амортизатор",
            >=GunPart.Spray and <=GunPart.Reflector=>GunNames.Shell(RunParts.Shell(Part)),
            _=>"Урон и стабилизация"
        };
    }

    // Примерку повторяем от исходного состояния. Никаких записей в мир из OnGUI.
    internal sealed class Draft
    {
        readonly VillagePopulation p;
        readonly int initialShards, initialItems;
        internal ArtifactRack Rack=>build.rack;
        internal int CreateArtifact(GunNode node)
        {
            if(Rack.shards<ArtifactRack.Cost) return -1;
            var item=GunArtifact.Generate(p.village.Seed,Rack.items.Count,node,p.library);
            Rack.shards-=ArtifactRack.Cost;
            dirty=true;
            return Rack.Add(item);
        }
        readonly Relic[] items;
        readonly RunParts original;
        internal readonly byte[] choices; // 0 в сумке, 1 оружие
        internal RunParts parts;
        internal RunLoadout build;
        internal readonly Shotgun preview;
        internal bool dirty;
        internal int Count => items.Length;
        internal Relic Item(int index) => items[index];

        internal Draft(VillagePopulation population)
        {
            p=population;
            initialShards=p.loadout.rack.shards;
            initialItems=p.loadout.rack.items.Count;
            items=p.bag.ToArray();
            choices=new byte[items.Length];
            original=p.parts;
            parts=original.Copy();
            build=p.loadout.Copy();
            preview=new Shotgun(p.library,p.registry);
            Refresh(false);
        }

        internal void Refresh(bool changed=true)
        {
            dirty|=changed;
            build.Install(parts,preview);
            if(p.shooter?.RunGun.relic==build.rare) preview.sample=p.shooter.RunGun.sample;
        }

        bool Replay(int index,int value,bool apply)
        {
            var next=original.Copy();
            for(int i=0;i<items.Length;i++)
            {
                var item=items[i];
                int choice=i==index ? value : choices[i];
                if(choice==1 && !next.Unlock(item)) return false;
            }
            if(!apply) return true;
            if(index>=0)
            {
                choices[index]=(byte)value;
                if(value==1) build.Equip(items[index].Part);
            }
            parts=next;
            if(!build.manual && index>=0 && items[index].Part==GunPart.Blast) build.Automatic(parts);
            Refresh();
            return true;
        }

        internal bool Allowed(int i,int to) => to>=0 && to<=1 && Replay(i,to,false);
        internal bool Choose(int i,int to)
        {
            if(i<0 || i>=Count || to<0 || to>1 || choices[i]==to) return false;
            return Replay(i,to,true);
        }

        internal void BreachPair()
        {
            for(int i=0;i<Count;i++) if(items[i].component && choices[i]==0) Choose(i,1);
            if(build.rare==GunRelic.Exchange) build.rare=GunRelic.None;
            build.Automatic(parts);
            Refresh();
        }

        internal bool Commit(Shotgun gun)
        {
            if(!dirty || p.parts!=original || items.Length!=p.bag.Count || p.Ended ||
                initialShards!=p.loadout.rack.shards || initialItems!=p.loadout.rack.items.Count) return false;
            for(int i=0;i<Count;i++) if(items[i]!=p.bag[i]) return false;
            if(!Replay(-1,0,true)) return false;
            p.parts=parts;
            p.loadout=build.Copy();
            for(int i=Count-1;i>=0;i--) if(choices[i]!=0) p.bag.RemoveAt(i);
            p.Assemble(gun);
            p.world?.sound?.Cue("Arc",.42f);
            dirty=false;
            return true;
        }
    }

    RunParts parts=new();
    RunLoadout loadout=new();
    internal void Apply(Relic item)
    {
        if(!parts.Unlock(item)) return;
        if(item.Part==GunPart.Power) loadout.UnlockPair(parts.power-1);
        loadout.Equip(item.Part);
        if(!loadout.manual && item.Part is GunPart.Slot or GunPart.Power or GunPart.Blast)
            loadout.Automatic(parts);
    }
    internal void Assemble(Shotgun gun) => loadout.Install(parts,gun);
}
