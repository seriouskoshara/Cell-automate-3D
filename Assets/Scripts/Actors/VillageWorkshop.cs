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
        internal bool WeaponOnly => component || fixedPart!=GunPart.None;
        internal string Title => fixedPart!=GunPart.None ? WeaponText :
            slot ? "Третий слот" : split ? "Митоз" : kind switch
        {
            Mutation.Strength=>"Сила",Mutation.Vitality=>"Плотность",Mutation.Haste=>"Ускорение",
            Mutation.Reflex=>"Реакция",Mutation.Armor=>"Броня",Mutation.Heat=>"Огнестойкость",
            Mutation.Insulation=>"Изоляция",Mutation.Recovery=>"Регенерация",Mutation.Detonation=>component?"Взрыв":"Детонация",
            Mutation.BlastGuard=>"Взрывозащита", Mutation.ChemicalGuard=>"Химзащита",Mutation.Weight=>"Масса",
            Mutation.Breath=>"Дыхание",Mutation.Proliferation=>"Пролиферация",_=>"Эмиттер"
        };
        internal string WeaponText => Part switch
        {
            GunPart.Power=>"Сила +1 на каждый патрон", GunPart.Slot=>"Третий слот",
            GunPart.Blast=>"Карта взрыва", GunPart.Timer=>"Карта таймера · 0,3 с",
            GunPart.Split=>"Делитель · 4 × 25% урона", GunPart.Reload=>"Ускоритель · 0,75 с",
            GunPart.Shield=>"Щит от обломков", GunPart.Cold=>"Обычная зарядка в огне",
            GunPart.Reserve=>"После ранения −0,3 с / 8 с", GunPart.Brace=>"Упор · толчки ×0,5 с Shift",
            GunPart.Trail=>"След вещества", GunPart.Scope=>"Дальний прицел",
            GunPart.Stock=>"Стабилизатор", GunPart.Sample=>"Слепок", GunPart.Mark=>"Зарубка",
            GunPart.Fork=>"Развилка", _=>"Урон +10% от базового"
        };
        internal string HeroText => split ? "+20 HP и к максимуму" : kind switch
        {
            Mutation.Armor=>"Броня +10 п. п.", Mutation.Heat=>"От огня +20 п. п.",
            Mutation.Insulation=>"От тока +20 п. п.", Mutation.BlastGuard or Mutation.Detonation=>"От взрыва +20 п. п.",
            Mutation.ChemicalGuard=>"От химии +20 п. п.", Mutation.Breath=>"От удушья +20 п. п.",
            Mutation.Reflex or Mutation.Haste=>"Ходьба +0,4 м/с",Mutation.Recovery=>"+1 HP в секунду",
            Mutation.Weight=>"Толчки −25%", Mutation.Emitter=>"Смыть покрытие", _=>"+20 HP и к максимуму"
        };
    }

    sealed class HeroBonuses
    {
        internal readonly VitalSettings vitals;
        internal float speed, impulse, hp;
        internal int recovery;
        internal bool wash,coated;
        internal HeroBonuses(VillagePopulation p)
        {
            var life=p.hero.life;
            vitals=life.settings.Copy();
            hp=life.HP; impulse=life.impulseScale; speed=p.hero.walkSpeed; recovery=p.recovery;
            for(int i=1;i<256;i++) if(life.surface[i]>0) { coated=true; break; }
        }
        static bool Add(ref float v,float delta=.2f,float max=.9f)
        {
            if(v>=max) return false;
            v=Mathf.Min(max,v+delta);
            return true;
        }
        internal bool Add(Relic item)
        {
            if(item.WeaponOnly) return false;
            switch(item.kind)
            {
                case Mutation.Armor:return Add(ref vitals.physical,.1f,.8f);
                case Mutation.Heat:return Add(ref vitals.fire);
                case Mutation.Insulation:return Add(ref vitals.electric);
                case Mutation.BlastGuard:case Mutation.Detonation:return Add(ref vitals.blast);
                case Mutation.ChemicalGuard:return Add(ref vitals.chemical);
                case Mutation.Breath:return Add(ref vitals.suffocation);
                case Mutation.Reflex:case Mutation.Haste:return Add(ref speed,.4f,8);
                case Mutation.Recovery:recovery++;return true;
                case Mutation.Weight:
                    if(impulse<1) return false;
                    impulse=.75f;return true;
                case Mutation.Emitter:
                    if(!coated || wash) return false;
                    wash=true;return true;
                default:vitals.maxHP+=20;hp+=20;return true;
            }
        }
        internal void Install(VillagePopulation p)
        {
            var life=p.hero.life;
            life.settings=vitals;
            life.Heal(hp-life.HP);
            life.impulseScale=impulse;
            if(wash) life.surface.Clear();
            p.hero.walkSpeed=speed;
            p.recovery=recovery;
        }
    }

    // Примерку повторяем от исходного состояния. Никаких записей в мир из OnGUI.
    internal sealed class Draft
    {
        readonly VillagePopulation p;
        readonly Relic[] items;
        readonly RunParts original;
        internal readonly byte[] choices; // 0 в сумке, 1 оружие, 2 герой, 3 лечение
        internal RunParts parts;
        internal RunLoadout build;
        internal readonly Shotgun preview;
        HeroBonuses bonuses;
        internal bool dirty;
        internal int Count => items.Length;
        internal Relic Item(int index) => items[index];
        internal string HeroSummary => $"HP {bonuses.hp:0}/{bonuses.vitals.maxHP:0}   Ходьба {bonuses.speed:0.0} м/с   Броня {bonuses.vitals.physical:P0}   +{bonuses.recovery} HP/с";

        internal Draft(VillagePopulation population)
        {
            p=population;
            items=p.bag.ToArray();
            choices=new byte[items.Length];
            original=p.parts;
            parts=original.Copy();
            bonuses=new HeroBonuses(p);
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
            var hero=new HeroBonuses(p);
            for(int i=0;i<items.Length;i++)
            {
                var item=items[i];
                int choice=i==index ? value : choices[i];
                if(choice==1 && !next.Unlock(item) || choice==2 && !hero.Add(item)) return false;
                if(choice==3)
                {
                    if(item.WeaponOnly || hero.hp>=hero.vitals.maxHP) return false;
                    hero.hp=Mathf.Min(hero.vitals.maxHP,hero.hp+10);
                }
            }
            if(!apply) return true;
            if(index>=0)
            {
                choices[index]=(byte)value;
                if(value==1) build.Equip(items[index].Part,items[index].substance);
            }
            bonuses=hero;
            parts=next;
            Refresh();
            return true;
        }

        internal bool Allowed(int i,int to) => Replay(i,to,false);
        internal bool Choose(int i,int to)
        {
            if(i<0 || i>=Count || to<0 || to>3 || choices[i]==to) return false;
            if(to==3 && (Allowed(i,1) || Allowed(i,2))) return false;
            return Replay(i,to,true);
        }

        internal void BreachPair()
        {
            for(int i=0;i<Count;i++) if(items[i].component && choices[i]==0) Choose(i,1);
            build.Automatic(parts);
            Array.Clear(build.blocks,0,build.blocks.Length);
            Refresh();
        }

        internal bool Commit(Shotgun gun)
        {
            if(!dirty || p.parts!=original || items.Length!=p.bag.Count || p.Ended) return false;
            for(int i=0;i<Count;i++) if(items[i]!=p.bag[i]) return false;
            if(!Replay(-1,0,true)) return false;
            bonuses.Install(p);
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
    int recovery;
    internal void Apply(Relic item,bool player)
    {
        if(player)
        {
            var bonuses=new HeroBonuses(this);
            if(bonuses.Add(item)) bonuses.Install(this);
        }
        else if(parts.Unlock(item)) loadout.Equip(item.Part,item.substance);
    }
    internal void Assemble(Shotgun gun) => loadout.Install(parts,gun);
}
