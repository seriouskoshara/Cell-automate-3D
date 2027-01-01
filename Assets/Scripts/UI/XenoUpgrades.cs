using System;
using System.Collections.Generic;
using K=GunGraph.Kind;

// В забеге дерево — навигация по каталогу. Доступ и цены определяет NodeWeapon.
// Учебная прогрессия применяется только при запуске отдельного стенда.
internal sealed class XenoUpgrades
{
    internal sealed class Node
    {
        internal readonly string name,hint;
        internal readonly K key;
        internal readonly int tier,weight;
        internal string substance,materialType,impact,density;
        internal Node host;
        internal Node Anchor=>host??this;
        internal readonly List<Node> options=new();
        internal string family;
        internal readonly List<Node[]> routes=new();
        internal bool initial,owned,reverse;
        internal bool? available;
        internal Node(K key,string name,string hint,int tier,int weight=0)
        {
            this.key=key;this.name=name;this.hint=hint;this.tier=tier;this.weight=weight;
        }
        // Все входы одного пути нужны одновременно. Из нескольких путей достаточно одного.
        internal Node[] Inputs
        {
            get
            {
                if(reverse)return Array.Empty<Node>();
                Node[] best=Array.Empty<Node>();
                int min=int.MaxValue;
                foreach(var path in routes)
                {
                    int missing=0;
                    foreach(var item in path)if(!item.owned)missing++;
                    if(missing<min){best=path;min=missing;}
                }
                return best;
            }
        }
        internal bool Ready
        {
            get
            {
                if(available.HasValue)return available.Value;
                foreach(var input in Inputs)if(!input.owned)return false;
                return true;
            }
        }
    }

    internal sealed class Branch
    {
        internal readonly string title,script;
        internal readonly List<Node> nodes=new();
        internal int tiers;
        internal Node selected;
        internal Branch(string title,string word)
        {
            this.title=title;
            script=XenoText.Encode(word,false);
        }
        internal int Opened()
        {
            int n=0;
            foreach(var item in nodes)if(item.owned)n++;
            return n;
        }
        internal Node Add(K key,int tier,bool initial,string title,string hint,int weight,params Node[] parents)
        {
            var node=new Node(key,title,hint,tier,weight){initial=initial,owned=initial};
            nodes.Add(node);
            if(parents.Length>0)node.routes.Add(parents);
            tiers=Math.Max(tiers,tier+1);
            return node;
        }
        internal Node Card(K k,int tier,bool initial,params Node[] parents)
        {
            var d=GunGraph.Catalog[k];
            var n=Add(k,tier,initial,d.name,d.hint,d.weight,parents);
            n.family=GunGraph.Families[GunGraph.Family(k)];
            return n;
        }
        internal void Inside(K key,params K[] kinds)
        {
            var parent=nodes.Find(n=>n.key==key);
            foreach(var k in kinds)
            {
                var child=Card(k,parent.tier,false,parent);
                child.host=parent;
                parent.options.Add(child);
            }
        }
        internal Node Tech(int tier,bool initial,string title,string hint,params Node[] parents)
            =>Add(default,tier,initial,title,hint,0,parents);
    }

    internal static readonly int Matter=GunGraph.Family(K.Water);
    internal readonly Branch[] all;
    static Branch[] BenchBranches()=>new Branch[]{
        new("Стволы","kanoiak"),new("Вместимость","edukiera"),new("Форма","forma"),new("Полёт","hegaldia"),
        new("Материалы","gaiak"),new("Контакт","ukipena"),new("Условия","baldintzak"),new("Копии","kopiak")
    };
    internal int points;
    readonly Stack<Node> purchases=new();
    internal bool CanUndo=>purchases.Count>0;
    internal void Buy(Node node)
    {
        if(points==0 || node.owned || !node.Ready)return;
        node.owned=true;
        points--;
        purchases.Push(node);
    }
    internal void Undo()
    {
        if(!CanUndo)return;
        purchases.Pop().owned=false;
        points++;
    }
    internal void Reset()
    {
        purchases.Clear();
        points=12;
        foreach(var b in all)
        {
            foreach(var n in b.nodes)n.owned=n.initial;
            b.selected=b.nodes.Find(n=>!n.owned && n.Ready && n.tier>0)
                ??b.nodes.Find(n=>!n.owned && n.Ready)??b.nodes[0];
        }
    }

    internal XenoUpgrades(MaterialLibrary library,NodeWeapon weapon=null)
    {
        if(weapon==null)
        {
            all=BenchBranches();
            Cards();
            Specializations();
            Materials(library,null);
            Mechanism();
            Reset();
            return;
        }
        // В игре группировку и названия задаёт каталог. Вещества со своими
        // рецептами берём из текущей библиотеки, включая добавленные игроком.
        all=Array.ConvertAll(GunGraph.Families,title=>new Branch(title,"arma"));
        foreach(var pair in GunGraph.Catalog)
        {
            if(pair.Key>=K.Water || pair.Value.weight==0)continue;
            all[GunGraph.Family(pair.Key)].Card(pair.Key,0,false);
        }
        Materials(library,weapon.materials);
        Sync(weapon);
        foreach(var b in all)
            b.selected=b.nodes.Find(n=>n.materialType==null && !n.owned && n.Ready)??b.nodes[0];
    }

    internal void Sync(NodeWeapon weapon)
    {
        points=weapon.Points;
        foreach(var b in all)
        foreach(var n in b.nodes)
        {
            n.owned=weapon.Owned(n.key)>0;
            n.available=weapon.Requirement(n.key)==null;
        }
    }

    void Mechanism()
    {
        var b=all[0];
        var bore=b.Tech(0,true,"Первый ствол","Основной канал выстрела с отдельной программой.");
        var extra=b.Tech(1,true,"Второй ствол","Добавляет ствол, форму «Шар» и стартовое вещество.",bore);
        var shell=b.Tech(1,false,"Кожух","Изолирует механизм соседнего ствола.",bore);
        var joint=b.Tech(2,false,"Спаренный спуск","Запускает два готовых ствола одним нажатием.",extra);
        var vent=b.Tech(2,false,"Отвод тепла","Сокращает задержку после серии.",shell);
        var third=b.Tech(3,false,"Третий ствол","Открывает ещё одну независимую программу.",joint,vent);
        b.Tech(4,false,"Залп","Все готовые стволы стреляют одновременно.",third);
        b.Tech(4,false,"Ротация","Передаёт спуск следующему свободному стволу.",third);

        b=all[1];
        var baseWeight=b.Tech(0,true,"Лимит 7","Стартовый предел веса одного ствола.");
        var eight=b.Tech(1,true,"Лимит 8","Увеличивает вместимость ствола на единицу.",baseWeight);
        var nine=b.Tech(2,true,"Лимит 9","Дополнительная единица веса под карты.",eight);
        var light=b.Tech(2,false,"Облегчение","Первая карта формы занимает на единицу меньше.",eight);
        var ten=b.Tech(3,false,"Лимит 10","Повышает предел веса выбранного ствола.",nine);
        var link=b.Tech(3,false,"Общий резерв","Открывает запас под вспомогательную карту.",light);
        b.Tech(4,false,"Усиленная рама","Даёт две дополнительные единицы веса.",ten,link);

        b=all[7];
        var stack=b.Tech(0,true,"Слепок карты","Открывает повторную печать изученных карт.");
        var shape=b.Tech(1,true,"Копия формы","Дополнительный экземпляр карты формы.",stack);
        var flight=b.Tech(1,false,"Копия полёта","Вторая карта параметров снаряда.",stack);
        var a=b.Tech(2,false,"Копия вещества","Повторно используйте материал в одном стволе.",shape);
        var c=b.Tech(2,false,"Копия контакта","Назначьте действие на ещё одно касание.",flight);
        var pair=b.Tech(3,false,"Двойной оттиск","Печатает связанную пару карт.",a,c);
        b.Tech(4,false,"Тираж","Повторяет набор для другого ствола.",pair);
    }

    void Cards()
    {
        var b=all[2];
        var ball=b.Card(K.Ball,0,true);
        var cross=b.Card(K.Cross,1,true,ball);
        var cube=b.Card(K.Cube,1,true,ball);
        var ring=b.Card(K.Ring,2,false,cross);
        var rotate=b.Card(K.Rotate,2,false,cross,cube);
        var scale=b.Card(K.Scale,2,false,cube);
        var wave=b.Card(K.Wave,3,false,ring);
        var combine=b.Card(K.Union,3,false,rotate);
        b.Card(K.Subtract,3,false,scale);
        b.Card(K.FromPrint,4,false,wave,combine);

        b=all[3];
        var divide=b.Card(K.Divide,0,true);
        var scatter=b.Card(K.Scatter,1,true,divide);
        var speed=b.Card(K.Speed,1,true,divide);
        var multiple=b.Card(K.Multiply,2,false,scatter);
        var mass=b.Card(K.Mass,2,false,speed);
        var sine=b.Card(K.Sine,2,false,speed);
        var power=b.Card(K.Power,3,false,multiple,mass);
        var trail=b.Card(K.Trail,3,false,sine);
        b.Card(K.Queue,4,false,power,trail);

        b=all[5];
        var direct=b.Card(K.Direct,0,true);
        var blast=b.Card(K.Blast,1,true,direct);
        var emit=b.Card(K.Emit,1,false,direct);
        var push=b.Card(K.Push,2,false,blast);
        var delay=b.Card(K.Delay,2,false,blast,emit);
        var print=b.Card(K.Print,2,false,emit);
        var both=b.Card(K.Both,3,false,push,delay);
        var remember=b.Card(K.Remember,3,false,print);
        b.Card(K.If,4,false,both,remember);

        b=all[6];
        var probe=b.Card(K.Probe,0,true);
        var match=b.Card(K.Match,1,false,probe);
        var number=b.Card(K.Number,1,true,probe);
        var filter=b.Card(K.Filter,2,false,match);
        var add=b.Card(K.Add,2,false,number);
        var test=b.Card(K.Greater,3,false,filter,add);
        b.Card(K.Fill,4,false,test);
        b.Card(K.Recall,4,false,test);
    }

    // Внутренние карты показываются в самом узле при приближении. У каждой своё
    // условие и цена. Семейство и параметры по-прежнему определяет каталог игры.
    void Specializations()
    {
        var b=all[2];
        b.Inside(K.Ball,K.Hemisphere,K.Disc,K.Size);
        b.Inside(K.Cross,K.Branch,K.Cone);
        b.Inside(K.Cube,K.Block,K.Cylinder,K.Volume);
        b.Inside(K.Ring,K.Torus,K.Hollow,K.Radius);
        b.Inside(K.Wave,K.Frequency);
        b.Inside(K.Rotate,K.Shift);
        b.Inside(K.Scale,K.Surface);
        b.Inside(K.Union,K.Intersect);
        b.Inside(K.FromPrint,K.StoreShape);

        b=all[3];
        b.Inside(K.Divide,K.Split,K.Join,K.Fuse);
        b.Inside(K.Scatter,K.Fan,K.Circle,K.Converge);
        b.Inside(K.Multiply,K.Launch);
        b.Inside(K.Power,K.Damage,K.Penetration,K.Through);
        b.Inside(K.Speed,K.Gravity,K.Stabilize,K.Kick);
        b.Inside(K.Mass,K.Durability,K.Elasticity);
        b.Inside(K.Sine,K.Spiral,K.Return,K.Seek);
        b.Inside(K.Trail,K.Coating,K.Duration);
        b.Inside(K.Queue,K.Sequence,K.Timer);

        b=all[5];
        b.Inside(K.Direct,K.Contact,K.Rebound,K.Bounce);
        b.Inside(K.Blast,K.Grow,K.Compress,K.GuideBody);
        b.Inside(K.Emit,K.Replace,K.ChooseMatter,K.BySample);
        b.Inside(K.Both,K.Alternate);
        b.Inside(K.If,K.Distance,K.Stop);
        b.Inside(K.Push,K.Pull,K.Vortex,K.Front);
        b.Inside(K.Remember,K.Counter);
        b.Inside(K.Print,K.Scan);

        b=all[6];
        b.Inside(K.Probe,K.Sample,K.FindTarget,K.Count);
        b.Inside(K.Match,K.TestPoint,K.Compare);
        b.Inside(K.Number,K.Random,K.Remap);
        b.Inside(K.Filter,K.Target,K.Inside,K.Combine);
        b.Inside(K.Add,K.Arithmetic,K.Direction,K.Move);
        b.Inside(K.Greater,K.And,K.Or,K.Not);
        b.Inside(K.Fill,K.Filling,K.Layers);
    }

    // Достаточно снимка контактов и распада. Полный MaterialRegistry.Build меняет
    // общую таблицу прочности, поэтому стенд не вызывает его даже в Play Mode.
    static MaterialTree Reactions(MaterialLibrary lib)
    {
        int n=Math.Min(lib.materials.Count,255);
        var reg=new MaterialRegistry{n=n,decay=new byte[n],hasRule=new bool[n],
            kind=new MatKind[n],stateKind=new StateKind[n]};
        var ids=new Dictionary<string,int>();
        for(int i=0;i<n;i++)
        {
            var m=lib.materials[i];
            if(!string.IsNullOrEmpty(m.name))ids[m.name]=i;
            reg.kind[i]=m.kind;
            reg.stateKind[i]=m.stateKind;
        }
        for(int i=0;i<n;i++)
            if(ids.TryGetValue(lib.materials[i].decayInto??"",out int id))reg.decay[i]=(byte)id;
        CellRules.RuleBook.Build(lib,reg,ids);
        return new MaterialTree(lib,reg);
    }

    void Materials(MaterialLibrary library,MaterialTree live)
    {
        var b=all[Matter];
        if(live==null && (!library || library.materials==null || library.materials.Count<2))
        {
            SampleMaterials(b);
            return;
        }
        var tree=live??Reactions(library);
        var map=new Dictionary<MaterialTree.Entry,Node>();
        foreach(var e in tree.ordered)
        {
            bool free=e.Base && !e.children.Exists(child=>!child.Base);
            int level=free?-1:e.level;
            var m=library?library.materials[tree.ids[e.key]]:null;
            string kind=e.kind switch
            {
                MatKind.Gas=>"Газ", MatKind.Effect=>"Эффект", MatKind.Liquid=>"Жидкость",
                MatKind.Powder=>"Порошок", MatKind.Plant=>"Растение", MatKind.Cloth=>"Ткань",
                _=>"Твёрдое вещество"
            };
            string impact=m?.ShotDamage.ToString("0.##")??"—",density=m?.density.ToString("0.###")??"—";
            var node=b.Add(e.key,level,e.key is K.Water or K.FireMatter or K.Wood,e.def.name,e.def.hint,e.def.weight);
            node.substance=m?.name;
            node.materialType=kind;
            node.impact=impact;
            node.density=density;
            map.Add(e,node);
        }
        foreach(var pair in map)
        {
            if(pair.Key.Base && live==null)continue;
            pair.Value.reverse=pair.Key.Base;
            foreach(var path in pair.Key.paths)
            {
                var route=Array.ConvertAll(path.inputs,e=>map[e]);
                pair.Value.routes.Add(route);
            }
        }
        // Расположение реагентов по соседству уменьшает число пересечений.
        int Order(Node n)=>n.key switch{
            K.Wood or K.BurningWood=>0,K.FireMatter=>1,K.Water or K.Steam=>2,K.Mud or K.Dirt=>4,
            K.Sand or K.WetSand=>5,K.Ice or K.FrozenWater=>6,_=>n.substance=="Smoke"?1:3};
        b.nodes.Sort((a,c)=>a.tier!=c.tier?a.tier.CompareTo(c.tier):
            Order(a)!=Order(c)?Order(a).CompareTo(Order(c)):a.key.CompareTo(c.key));
        if(b.tiers<1 && live==null)SampleMaterials(b);
    }

    // Урезанная библиотека в тестовом проекте может не содержать реакций.
    static void SampleMaterials(Branch b)
    {
        b.nodes.Clear();
        b.tiers=0;
        var wood=b.Card(K.Wood,0,true);
        var fire=b.Card(K.FireMatter,0,true);
        var water=b.Card(K.Water,0,true);
        var dirt=b.Card(K.Dirt,0,false);
        b.Card(K.BurningWood,1,false,wood,fire);
        b.Card(K.Steam,1,false,fire,water);
        b.Card(K.Mud,1,false,water,dirt);
    }
}
