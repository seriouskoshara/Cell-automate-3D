using System.Collections.Generic;
using UnityEngine;
using Target=WeaponRange.Target;

// Примеры собираются теми же картами и пластинами, что и патроны верстака.
// Они существуют только в локальном экземпляре ружья.
internal sealed class RangeCatalog
{
    internal enum Page { Shell, Flight, Trigger, Property, Special, Creature }
    internal enum Source { Player, Rifle, Jet, Projectile, Pulse, Trail, Continuous, Wound, Death, Pickup, Shield, Touch }
    internal sealed class Item
    {
        internal readonly string label;
        internal readonly GunCard shell;
        internal readonly GunStep[] steps;
        internal GunCard trigger,modifier,body=GunCard.Stone;
        internal bool Pair=>relic is GunRelic.Exchange or GunRelic.Mark or GunRelic.Sample or GunRelic.Fork || trigger==GunCard.Remote;
        internal bool eject;
        internal GunRelic relic;
        internal Target target=Target.Timber;
        internal Source source;
        internal string help;
        internal byte coating;
        internal Item(string label,GunCard shell,params GunStep[] steps)
        {this.label=label;this.shell=shell;this.steps=steps;}
    }

    internal static readonly string[] Titles={"Оболочки","Полёт","Запуск","Свойства","Особые","Существа"};
    internal readonly List<Item>[] pages=new List<Item>[Titles.Length];
    readonly MaterialLibrary lib;
    readonly MaterialRegistry reg;

    internal RangeCatalog(MaterialLibrary lib,MaterialRegistry reg)
    {
        this.lib=lib;this.reg=reg;
        for(int i=0;i<pages.Length;i++)pages[i]=new List<Item>();
        foreach(var shell in new[]{GunCard.Empty,GunCard.Buckshot,GunCard.Blast,GunCard.Deposit,GunCard.Open,
            GunCard.Convert,GunCard.Spray,GunCard.Generator,GunCard.Displacer,GunCard.Absorber,
            GunCard.Compressor,GunCard.Replicator,GunCard.Reflector,GunCard.Exchange})
        {
            var item=new Item(GunNames.Shell(shell),shell)
            {
                body=shell switch {
                    GunCard.Spray or GunCard.Generator or GunCard.Open or GunCard.Blast=>GunCard.Water,
                    GunCard.Displacer=>GunCard.Sand,_=>GunCard.Stone
                },
                relic=shell==GunCard.Exchange?GunRelic.Exchange:GunRelic.None,
                help=GunNames.Help(shell)
            };
            pages[(int)Page.Shell].Add(item);
        }

        void Flight(string name,params GunStep[] steps)=>
            pages[(int)Page.Flight].Add(new Item(name,GunCard.Deposit,steps));
        Flight("Волна",new GunStep(GunOp.Wave));
        Flight("Доведение",new GunStep(GunOp.Guide));
        Flight("След",new GunStep(GunOp.Trail,reg.surfaces.water));
        Flight("Боковой след",new GunStep(GunOp.SideTrail,reg.surfaces.water));
        Flight("Рикошет",new(GunOp.Strength,4),new(GunOp.Elasticity,3),new(GunOp.Bounce));
        Flight("Пробитие",new(GunOp.Strength,8),new(GunOp.Pierce),new(GunOp.Pierce),new(GunOp.Pierce));
        Flight("Возврат",new GunStep(GunOp.Return));
        Flight("Поиск цели",new GunStep(GunOp.Seek,GunMaterial.Resolve(GunCard.Water,lib,reg)));
        pages[(int)Page.Flight][^1].target=Target.Pool;
        Flight("Деление",new GunStep(GunOp.Split,4));
        Flight("Копии",new GunStep(GunOp.Multiply,4));
        Flight("Слияние",new(GunOp.Multiply,4),new(GunOp.Merge));
        foreach(var op in new[]{GunOp.Fan,GunOp.Converge,GunOp.Spiral,GunOp.Ring,GunOp.Sequence,GunOp.Jitter,
            GunOp.Rotate,GunOp.Mirror,GunOp.Alternate,GunOp.RandomSubset})
        {
            var step=new GunStep(op);
            var first=new GunStep(GunOp.Multiply,8);
            if(op is GunOp.Alternate or GunOp.RandomSubset)Flight(step.Title(lib),first,step,new(GunOp.Wave));
            else if(op==GunOp.Mirror)Flight(step.Title(lib),first,new(GunOp.Rotate),step,new(GunOp.Spiral));
            else Flight(step.Title(lib),first,step);
        }

        foreach(var trigger in new[]{GunCard.Contact,GunCard.Timer,GunCard.Expiry,GunCard.Immediate,GunCard.Remote})
            pages[(int)Page.Trigger].Add(new Item(GunNames.Trigger(new GunRound{trigger=trigger}),GunCard.Blast)
                {trigger=trigger,help=trigger==GunCard.Remote?"Следующий выстрел активирует предыдущий заряд.":"Срабатывание взрывной оболочки."});
        pages[(int)Page.Trigger].Add(new Item("При ударе",GunCard.Blast,new(GunOp.OnImpact),new(GunOp.Multiply,5),new(GunOp.Fan)));
        pages[(int)Page.Trigger].Add(new Item("Повтор",GunCard.Deposit,new(GunOp.Split,2),new(GunOp.Repeat)));
        pages[(int)Page.Trigger].Add(new Item("Усиление",GunCard.Blast,new(GunOp.Amplify),new(GunOp.Radius,1.35f)));

        foreach(var op in new[]{GunOp.Speed,GunOp.Gravity,GunOp.Power,GunOp.Damage,GunOp.Radius,GunOp.Volume,
            GunOp.Impulse,GunOp.Size,GunOp.Mass,GunOp.Strength,GunOp.Elasticity,GunOp.Stability,GunOp.Coating,GunOp.Rate,GunOp.Duration})
        {
            var step=new GunStep(op,op==GunOp.Volume?16:op==GunOp.Gravity?12:2);
            var shell=op switch {
                GunOp.Rate or GunOp.Duration=>GunCard.Generator,
                GunOp.Volume or GunOp.Impulse=>GunCard.Spray,
                GunOp.Strength or GunOp.Elasticity=>GunCard.Reflector,
                GunOp.Radius or GunOp.Power=>GunCard.Blast,_=>GunCard.Deposit
            };
            pages[(int)Page.Property].Add(new Item(step.Title(lib),shell,step) {
                target=op is GunOp.Damage or GunOp.Coating?Target.Armor:Target.Timber,
                coating=op==GunOp.Coating?reg.surfaces.fire:(byte)0,
                body=shell is GunCard.Spray or GunCard.Generator?GunCard.Water:GunCard.Stone
            });
        }
        var properties=pages[(int)Page.Property];
        properties.Add(new Item("Свечение",GunCard.Deposit){modifier=GunCard.Glow});
        properties.Add(new Item("Малый калибр",GunCard.Deposit){modifier=GunCard.Small});
        var extra=pages[(int)Page.Special];
        extra.Add(new Item("Образец",GunCard.Deposit){relic=GunRelic.Sample,target=Target.Pool,help="Первый выстрел берёт образец, второй использует его."});
        extra.Add(new Item("Метка",GunCard.Deposit){relic=GunRelic.Mark,help="Второй патрон наводится на точку первого попадания."});
        extra.Add(new Item("Пропуск",GunCard.Deposit,new GunStep(GunOp.Wave)){relic=GunRelic.Fork,help="Первый ствол пропускает волну, второй её применяет."});
        extra.Add(new Item("Подбор",GunCard.Empty){source=Source.Pickup,help="Перенос вещества от точки подбора к игроку."});
        extra.Add(new Item("Щит",GunCard.Empty){source=Source.Shield,help="Отражение летящих к стрелку частиц."});
        extra.Add(new Item("Стекло",GunCard.Buckshot){target=Target.Glass});
        extra.Add(new Item("Попадание в цель",GunCard.Deposit){target=Target.Resident});
        extra.Add(new Item("Огнемёт",GunCard.Open,new GunStep(GunOp.Volume,12)){body=GunCard.Oil,coating=reg.surfaces.fire});
        extra.Add(new Item("Кислота",GunCard.Blast){body=Named("Acid",GunCard.Water)});
        extra.Add(new Item("Горящий камень",GunCard.Deposit){coating=reg.surfaces.fire});
        extra.Add(new Item("Выброс гильзы",GunCard.Buckshot){eject=true,help="После первого выстрела ружьё переламывается и выбрасывает гильзу."});
        var foes=pages[(int)Page.Creature];
        void Enemy(string name,Source source)=>foes.Add(new Item(name,GunCard.Empty)
            {source=source,body=source==Source.Rifle?GunCard.Stone:GunCard.Water});
        Enemy("Ружьё жителя",Source.Rifle);
        Enemy("Снаряд",Source.Projectile);
        Enemy("Струя",Source.Jet);
        Enemy("Импульс",Source.Pulse);
        Enemy("След",Source.Trail);
        Enemy("Выделение",Source.Continuous);
        Enemy("Ранение",Source.Wound);
        Enemy("Гибель",Source.Death);
        foes.Add(new Item("Касание",GunCard.Empty){source=Source.Touch,target=Target.Dummy,
            body=GunCard.Water,help="Существо наносит вещество на цель. Доля покрытия показана под сценой."});
    }

    GunCard Named(string name,GunCard fallback)
    {
        int id=lib.materials.FindIndex(m=>m.name==name);
        return id>0 && id<reg.n?GunMaterial.Body((byte)id):fallback;
    }

    internal Shotgun Build(Item item,byte basis=0,byte coating=0)
    {
        var gun=new Shotgun(lib,reg){handControl=true,relic=item.relic,rack=new ArtifactRack()};
        gun.blocks=System.Array.Empty<BarrelBlock>();
        if(item.relic==GunRelic.Fork)gun.bypassRound=gun.bypassBlock=0;
        var body=basis>0?GunMaterial.Body(basis):item.body;
        for(int side=0;side<2;side++)
        {
            gun.programs[side]=new[]{body,item.modifier,item.trigger,item.shell};
            gun.effects[side]=coating;
            void Mount(GunNode node,int slot,GunStep[] steps)
            {
                int id=gun.rack.Add(new GunArtifact(node,steps));
                gun.rack.Put(node,side,slot,id);
            }
            if(item.steps.Length>0)Mount(GunNode.Barrel,0,item.steps);
            if(item.shell is GunCard.Spray or GunCard.Generator or GunCard.Absorber or GunCard.Displacer or GunCard.Deposit &&
                item.steps.Length==0 && item.relic==GunRelic.None)
                Mount(GunNode.Receiver,0,new[]{new GunStep(GunOp.Volume,item.shell==GunCard.Spray?24:4)});
        }
        return gun;
    }
}
