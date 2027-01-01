using System;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed class Relic
    {
        internal Vector3 position;
        internal bool collected;
        internal int id,lot=-1,carrier;
        internal Vector3Int? furniture;
        internal Vector3 size;
        internal bool essential;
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
        internal GunArtifact Plate()=>Part switch
        {
            GunPart.Artifact=>artifact ?? throw new InvalidOperationException("Пустая пластина"),
            GunPart.Timer=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Timer),new GunStep(GunOp.Guide)),
            GunPart.Split=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Split,4),new GunStep(GunOp.Fan)),
            GunPart.Trail when substance!=0=>new GunArtifact(GunNode.Barrel,new GunStep(GunOp.Trail,substance),new GunStep(GunOp.Wave)),
            GunPart.Boost or GunPart.Trail=>new GunArtifact(GunNode.Receiver,new GunStep(GunOp.Damage,1.1f),new GunStep(GunOp.Stability,1.25f)),
            >=GunPart.Reload and <=GunPart.Reserve=>new GunArtifact(GunNode.Mechanism,
                new GunStep(GunOp.Reload+(Part-GunPart.Reload))),
            _=>null
        };
        internal string Title=>WeaponText;
        internal string WeaponText => Part switch
        {
            GunPart.Power=>"Пара усилителей", GunPart.Slot=>"Третий слот",
            GunPart.Blast=>"Оболочка · взрыв", GunPart.Timer=>"Таймер + доведение",
            GunPart.Converter=>"Превращатель", GunPart.Substance=>GunStep.MaterialName(substanceName),
            GunPart.Artifact=>artifact.title??(artifact.node==GunNode.Barrel ? "Пластина дула" : "Пластина колодки"),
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
        readonly RunParts original;
        readonly int revision;
        internal readonly RunParts parts;
        internal readonly RunLoadout build;
        internal readonly Shotgun preview;
        internal bool dirty;
        internal bool IsNew(int key)=>p.unread.Contains(key);
        internal void Seen(int key)=>p.unread.Remove(key);
        internal int Unread=>p.unread.Count;

        internal Draft(VillagePopulation population)
        {
            p=population;
            initialShards=p.loadout.rack.shards;
            initialItems=p.loadout.rack.items.Count;
            revision=p.inventoryRevision;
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
            if(p.shooter?.RunGun.relic==build.rare)
            {
                preview.sample=p.shooter.RunGun.sample;
                preview.secondSide=p.shooter.RunGun.secondSide;
            }
        }

        internal bool Mount(int id,GunNode node,int side,int slot)
        {
            if(side<0 || side>1 || slot<0 || slot>=ArtifactRack.Slots ||
                node==GunNode.Mechanism || node==GunNode.Receiver && slot>=parts.Slots ||
                id< -1 || id>=Rack.items.Count || id>=0 && Rack.items[id].node!=node ||
                Rack.At(node,side,slot)==id) return false;
            build.manual=true;
            Rack.Put(node,side,slot,id);
            Refresh();
            return true;
        }

        internal void BreachPair()
        {
            if(build.rare==GunRelic.Exchange) build.rare=GunRelic.None;
            build.Automatic(parts);
            Refresh();
        }

        internal bool Commit(Shotgun gun)
        {
            if(!dirty || p.parts!=original || revision!=p.inventoryRevision || p.Ended ||
                initialShards!=p.loadout.rack.shards || initialItems!=p.loadout.rack.items.Count) return false;
            p.parts=parts;
            p.loadout=build.Copy();
            p.inventoryRevision++;
            p.Assemble(gun);
            p.world?.sound?.Cue("Arc",.42f);
            dirty=false;
            return true;
        }
    }

    RunParts parts=new();
    RunLoadout loadout=new();
    int inventoryRevision;
    readonly System.Collections.Generic.HashSet<int> unread=new();
    // Порядковый номер пластины в стойке постоянен. У карт и деталей отдельные диапазоны.
    internal static int PartKey(GunPart part)=>-10000-(int)part;
    internal static int BodyKey(GunCard body)=>-20000-(int)body;
    internal static int ShellKey(GunCard shell)=>-30000-(int)shell;
    internal int UnreadCount=>unread.Count;

    internal bool Apply(Relic item)
    {
        if(item.collected)return false;
        item.collected=true;
        if(shooter?.RunGun.nodes is NodeWeapon nodes)return nodes.Collect(item.id);
        var rack=loadout.rack;
        int first=rack.items.Count;
        var bundle=item.Plate();
        if(bundle!=null)rack.Add(bundle);
        else if(item.Part==GunPart.Power && parts.power>=ArtifactRack.Slots)
            loadout.UnlockPair(ArtifactRack.Slots);
        else
        {
            if(!parts.Unlock(item))return false;
            if(item.Part==GunPart.Power)loadout.UnlockPair(parts.power-1);
            else if(item.Part==GunPart.Substance)unread.Add(BodyKey(GunMaterial.Body(item.substance)));
            else if(RunParts.Shell(item.Part)!=GunCard.Empty)unread.Add(ShellKey(RunParts.Shell(item.Part)));
            else unread.Add(PartKey(item.Part));
            if(!loadout.manual && item.Part is GunPart.Slot or GunPart.Power or GunPart.Blast)
                loadout.Automatic(parts);
        }
        for(int i=first;i<rack.items.Count;i++)unread.Add(i);
        inventoryRevision++;
        if(shooter!=null)Assemble(shooter.RunGun);
        return true;
    }
    internal void Assemble(Shotgun gun)
    {
        if(gun.nodes==null)loadout.Install(parts,gun);
    }
}
