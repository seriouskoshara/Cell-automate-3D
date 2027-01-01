using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using K=GunGraph.Kind;

// Рендер IMGUI в отдельную текстуру, без зависимости от размеров пристыкованного Game View.
public sealed class LootBenchView : EditorWindow
{
    FieldWorkshop bench;
    DebrisRange range;
    VillagePopulation.Inspector inspector;
    string screen;
    int w,h;
    bool captured;
    bool input;
    bool graph;
    static void CheckMaterials(MaterialLibrary lib)
    {
        var reg=new MaterialRegistry();
        var copy=Instantiate(lib);
        void Require(bool ok,string s){if(!ok)throw new InvalidOperationException(s);}
        try
        {
            int id=copy.materials.Count;
            copy.materials.Add(new MatDef{id=id,name="Продукт проверки"});
            var rule=new CellRules.Rule{materialX="Stone",materialY="Dirt"};
            rule.sets.Add(new CellRules.ResultSet{results={new CellRules.RuleResult{material=copy.materials[id].name}}});
            copy.rules.Add(rule);
            reg.Build(copy,30);
            var gun=new NodeWeapon(copy,reg);
            var tree=gun.materials;
            int allowed=0,paths=0;
            for(int i=1;i<reg.n;i++)
            {
                var m=copy.materials[i];
                if(m.kind==MatKind.Empty || m.indestructible || m.name is "Air" or "Bedrock" or "Hull" || string.IsNullOrWhiteSpace(m.name))continue;
                allowed++;
                Require(tree.ids.ContainsValue((byte)i),"Нет карты "+m.name);
            }
            Require(tree.ordered.Count==allowed,"Состав карты веществ");
            foreach(var item in tree.ordered)
            {
                Require(item.Base || item.paths.Exists(p=>p.Ready(gun)) || gun.Requirement(item.key)!=null,"Ранний доступ к "+item.def.name);
                foreach(var path in item.paths)
                {
                    paths++;
                    Require(path.Active(gun)==Array.FindAll(path.inputs,e=>e.key==tree.startMaterial).Length,"Доступные исходные вещества");
                    foreach(var src in path.inputs)Require(src.children.Contains(item),"Нет обратной ссылки");
                }
            }
            for(int i=0;i<allowed+5;i++)gun.Collect(i);
            K Key(string name)=>tree.ordered.Find(e=>copy.materials[tree.ids[e.key]].name==name).key;
            var product=Key("Продукт проверки");
            Require(!gun.Buy(product) && gun.Buy(Key("Stone")) && !gun.Buy(product) && gun.Buy(K.Dirt) && gun.Buy(product),"Две нити нового рецепта");
            var g=GunGraph.Basic();
            g.Find(2).links[3]=g.Add(product,22,55).id;
            Require(gun.Apply(0,g)==null && gun.barrels[0].program.material==id,"Установка нового вещества");
            Require(!gun.Buy(Key("Ash")) && gun.Buy(K.FireMatter) && gun.Buy(K.Wood) && gun.Buy(K.BurningWood) && gun.Buy(Key("Ash")),"Цепочка горения до золы");
            Require(!gun.Buy(Key("LeafWater")) && gun.Buy(Key("Leaves")) && gun.Buy(K.Water) && gun.Buy(Key("LeafWater")),"Реакция листьев");
            Require(tree.entries[K.Steam].paths.Count>1 && gun.Buy(K.Steam),"Альтернативы пара");
            foreach(var item in tree.ordered)if(gun.Owned(item.key)==0 && !item.Base)
                Require(gun.Requirement(item.key)==null || !gun.Buy(item.key),"Обход запрета");
            var all=new NodeWeapon(copy,reg);
            var order=new System.Collections.Generic.List<MaterialTree.Entry>(tree.ordered);
            order.Sort((a,b)=>a.level.CompareTo(b.level));
            foreach(var item in order)
            {
                all.Collect((int)item.key);
                Require(all.Buy(item.key),"Недостижимо "+item.def.name);
            }
            foreach(var item in order)foreach(var path in item.paths)Require(path.Ready(all),"Погасшая нить после открытия всех карт");
            rule.enabled=false;
            reg.Build(copy,30);gun.RefreshMaterials(copy,reg);
            Require(gun.materials.entries[product].paths.Count==0 && gun.Owned(product)==1,"Отключение правила и сохранение покупки");
            Debug.Log($"PASS РО · дерево с пробным рецептом · карт {allowed}, путей {paths}");
        }
        finally{Destroy(copy);reg.Build(lib,30);}
    }
    static void CheckPorts(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new Shotgun(lib,reg){nodes=new NodeWeapon(lib,reg)};
        var g=GunGraph.Basic(K.Cross,false);
        var queue=g.Add(K.Queue,0,0);
        queue.value=3;queue.interval=20;
        var trail=g.Add(K.Trail,0,0);
        var power=g.Add(K.Penetration,0,0);
        var factor=g.Add(K.Multiply,0,0);
        var scatter=g.Add(K.Scatter,0,0);
        trail.links[1]=g.Add(K.Water,0,0).id;
        trail.links[2]=3;
        queue.links[0]=1;g.Find(2).links[0]=queue.id;
        power.links[0]=trail.id;
        factor.links[0]=power.id;
        g.Find(2).links[2]=scatter.id;
        gun.nodes.RememberExperiment(new[]{g},0);
        var field=new FieldWorkshop(null,gun,null,lib,reg,null);
        var w=CreateInstance<LootBenchView>();
        try
        {
            w.graph=true;w.bench=field;w.position=new Rect(0,0,2020,1140);w.ShowUtility();
            w.Capture(1440,810,"RO-PortsStart");
            w.Click(1420,27);w.Capture(1440,810,"RO-PortsOpen");
            var panel=field.TestGraph;
            Vector2 Pin(K key,int port)=>panel.TestPin(key,port);
            void Drag(Vector2 start,Vector2 end)=>w.Drag(start.x,start.y,end.x,end.y);
            void Click(Vector2 p)=>w.Click(p.x,p.y);
            void Check(bool ok,string msg)
            {
                if(ok)return;
                w.Capture(1440,810,"RO-PortsError");
                throw new InvalidOperationException(msg+" · "+panel.error);
            }
            Drag(Pin(K.Queue,-2),Pin(K.Multiply,0));
            Check(panel.TestWire(K.Penetration,0,K.Multiply,0),"несовместимый разъём изменил связь");
            Drag(Pin(K.Multiply,1),Pin(K.Queue,-2));
            Check(panel.TestWire(K.Queue,1,K.Multiply,1),"вход коэффициента → номер");
            Click(Pin(K.Multiply,-1));Click(Pin(K.Scatter,0));
            Check(panel.TestWire(K.Multiply,0,K.Scatter,0),"две точки группы");
            w.Click(Pin(K.Scatter,0).x,Pin(K.Scatter,0).y,1);
            Check(!panel.TestWire(K.Multiply,0,K.Scatter,0),"ПКМ по входу");
            Drag(Pin(K.Multiply,-1),Pin(K.Scatter,0));
            Check(panel.TestWire(K.Multiply,0,K.Scatter,0),"выход группы → вход разброса");
            Drag(panel.NodePoint(K.Multiply),panel.NodePoint(K.Scatter));
            Check(panel.ChoosingRoute,"явный выбор пары разъёмов");
            w.Capture(1440,810,"RO-Route");
            field.RequestClose();
            Check(!panel.ChoosingRoute && panel.TestWire(K.Multiply,0,K.Scatter,0),"отмена выбора");
            w.Click(740,25);
            Click(panel.NodePoint(K.Multiply));
            w.Capture(860,650,"RO-Ports");
            w.Capture(1440,810,"RO-Ports");
            var sample=panel.Snapshot();
            Check(sample!=null,"программа очереди");
            using var range=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Timber,0);
            range.UseNodes(sample);
            Check(range.Shoot() && range.shots.GraphCount==1,"первый такт креста");
            range.Nodes.Step(.21f);
            Check(range.shots.GraphCount==3,"второй такт креста");
            range.Nodes.Step(.21f);
            Check(range.shots.GraphCount==6,"третий такт креста");
            Debug.Log("PASS РО · разъёмы на поле в обе стороны, отказ для разных типов, очередь крестов 1 + 2 + 3");
        }
        finally{field.Dispose();w.Close();}
    }

    static void CheckSandbox(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new Shotgun(lib,reg){nodes=new NodeWeapon(lib,reg)};
        var nodes=gun.nodes;
        var field=new FieldWorkshop(null,gun,null,lib,reg,null);
        var window=CreateInstance<LootBenchView>();
        string folder=Path.Combine(Application.temporaryCachePath,"WeaponTests-"+Guid.NewGuid().ToString("N"));
        GraphPanel Panel()=>field.TestGraph;
        Vector2 Tree(K key)=>Panel().TreePoint(key);
        Vector2 Card(K key)=>Panel().NodePoint(key);
        Vector2 Port(int i)=>Panel().SocketPoint(i);
        void Click(Vector2 p)=>window.Click(p.x,p.y);
        void Drag(Vector2 start,Vector2 end,bool through=false)=>
            window.Drag(start.x,start.y,end.x,end.y,through,false);
        void Save(string page)=>window.Capture(1440,810,"RO-Free"+page);
        void Expect(bool ok,string s)
        {
            if(ok)return;
            Save("Error");
            throw new InvalidOperationException("Песочница · "+s+" · "+Panel().error);
        }
        try
        {
            window.graph=true;
            window.bench=field;
            window.position=new Rect(0,0,2020,1140);
            window.ShowUtility();
            Vector2 shop=new(380,27),lab=new(1420,27),run=new(1290,27),import=new(1360,80),
                stock=new(119,500),first=new(76,80),add=new(1140,80),buy=new(1520,878);
            Save("Start");
            Click(Card(K.Ball));Click(new(1685,346));
            Expect(Panel().dirty,"черновик забега");
            Click(lab);Save("Graph");
            Click(shop);Save("Catalog");
            Expect(Panel().Sandbox && Panel().TestCatalog.TestLayout(false)>100,"вход в каталог");
            Drag(Tree(K.Multiply),Card(K.Fire),true);
            Click(Card(K.Fire));Click(Port(3));Click(Panel().ChoicePoint(K.Mud));
            var sample=Panel().Snapshot();
            Expect(sample!=null && sample.barrels[0].program.material==nodes.ids[K.Mud] &&
                sample.barrels[0].graph.Weight>7,"закрытый материал и превышение обычного лимита");
            Click(shop);Click(Tree(K.Cross));Click(buy);
            Expect(Panel().SelectedKind==K.Cross,"добавление из каталога");
            Drag(Card(K.Cross),Card(K.Fire));Drag(Card(K.Ball),stock);
            Click(shop);Drag(Tree(K.Blast),Panel().TestPin(K.Fire,-1),true);
            Click(Card(K.Blast));Click(Port(3));Click(Panel().ChoicePoint(K.Inside));
            Click(import);
            Expect(!field.Confirming && !field.CanOpenRange,"незавершённый фильтр");
            Click(Port(0));Click(Panel().ChoicePoint(K.Cross,true));
            Click(Card(K.Blast));Click(Port(1));Click(Panel().ChoicePoint(K.Cross,true));
            Expect(Panel().TestWire(K.Cross,0,K.Fire,1) && Panel().TestWire(K.Cross,0,K.Blast,1) &&
                Panel().TestWire(K.Cross,0,K.Inside,0) && field.CanOpenRange,"единая форма для трёх входов");
            Click(run);
            Expect(!Panel().Sandbox && Panel().dirty && nodes.Owned(K.Cross)==0 && nodes.barrels.Count==1,
                "сохранён черновик забега");
            Click(lab);Click(add);
            Click(shop);Drag(Tree(K.Cross),Card(K.Fire),true);
            Drag(Card(K.Ball),stock);
            Click(first);Click(new(1540,946));
            Expect(Panel().Snapshot()?.barrels.Count==1 && Panel().TestWire(K.Cross,0,K.Fire,1) &&
                nodes.barrels.Count==1 && !Panel().TestWire(K.Cross,0,K.Blast,1),"убрали первый ствол только в песочнице");
            Click(new(939,29));Click(Card(K.Cross));Save("Build");
            sample=Panel().Snapshot();
            Expect(sample?.barrels.Count==2,"два ствола");
            using(var range=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Timber,0))
            {
                range.UseNodes(sample);
                Expect(range.Shoot() && range.shots.GraphCount==18 && nodes.Pending==0,"залп на полигоне");
            }
            Vector2 shelf=new(1600,80),save=new(1135,302),load=new(890,415),yes=new(1010,541);
            Panel().shelfFolder=folder;
            Click(shelf);
            Panel().buildName="Штормовой крест";
            Click(save);
            Expect(!field.Confirming && Directory.GetFiles(folder,"*.json").Length==1,"сохранение под именем");
            Click(import);
            window.Capture(860,650,"RO-FreeImport");
            Save("Import");
            Expect(field.Confirming && !field.CanOpenRange,"подтверждение замены");
            field.RequestClose();
            Expect(!field.Confirming && nodes.barrels.Count==1 && nodes.Owned(K.Mud)==0,"отмена импорта");
            Click(import);Click(new(1080,623));Save("Imported");
            Expect(!Panel().Sandbox && !Panel().dirty && nodes.Points==0 && nodes.paid==0 &&
                nodes.barrels.Count==2 && nodes.Owned(K.Cross)==2 && nodes.Owned(K.Mud)==1 &&
                nodes.Owned(K.Water)==0 && nodes.barrels[0].capacity==sample.barrels[0].graph.Weight &&
                nodes.barrels[0].program.material==nodes.ids[K.Mud],"импорт всей сборки при нуле");
            Click(lab);Click(add);Click(new(939,29));
            Expect(Panel().Snapshot()?.barrels.Count==2,"отмена добавления ствола");
            Click(add);
            Drag(Card(K.Ball),stock);
            Click(first);
            Expect(!field.CanOpenRange,"незавершённый соседний ствол");
            field.Dispose();
            field=window.bench=new FieldWorkshop(null,gun,null,lib,reg,null);
            Save("Reopen");Click(lab);Save("Resume");
            Expect(!field.CanOpenRange && Panel().Snapshot()==null && nodes.barrels.Count==2,
                "незавершённый черновик после закрытия");
            Click(new(314,80));Drag(Panel().StockPoint(K.Ball),Card(K.Fire));
            Expect(Panel().Snapshot()?.barrels.Count==3 && nodes.barrels.Count==2,"исправление третьего ствола");
            Click(add);Click(new(1120,27));
            Expect(Panel().weapon.barrels.Count==3 && !field.CanOpenRange,"сброс состава песочницы");
            Click(new(314,80));Drag(Panel().StockPoint(K.Ball),Card(K.Fire));
            for(int i=0;i<5;i++)Click(add);
            Click(import);Save("Many");
            Expect(field.Confirming && Panel().weapon.barrels.Count==8 && nodes.barrels.Count==2,"список восьми стволов");
            field.Dispose();
            gun=new Shotgun(lib,reg){nodes=new NodeWeapon(lib,reg)};
            nodes=gun.nodes;
            field=window.bench=new FieldWorkshop(null,gun,null,lib,reg,null);
            Save("NewRun");Click(lab);Save("NewLab");
            Panel().shelfFolder=folder;
            Click(shelf);Save("Shelf");
            Expect(field.Confirming && !field.CanOpenRange,"окно сборок");
            Click(load);
            Expect(Panel().Snapshot()?.barrels.Count==2 && Panel().TestWire(K.Cross,0,K.Inside,0) &&
                nodes.barrels.Count==1 && nodes.Owned(K.Cross)==0,"загрузка в другой забег");
            Click(new(939,29));
            Expect(Panel().Snapshot()?.barrels.Count==1,"отмена загрузки");
            Click(shelf);Click(load);Click(add);Click(shelf);Click(save);
            Expect(field.Confirming,"подтверждение замены");
            Click(yes);
            Expect(!field.Confirming && Directory.GetFiles(folder,"*.json").Length==1,"обновление сборки");
            Click(shelf);Click(load);Click(import);Save("ShelfImport");Click(new(1080,643));
            Expect(!Panel().Sandbox && nodes.barrels.Count==3 && nodes.barrels[0].program.count==18 &&
                nodes.Points==0 && nodes.Owned(K.Cross)==2,"импорт после редактирования в другом забеге");
            Click(lab);Click(shelf);Click(new(1050,415));Panel().buildName="Три ствола";Click(new(1090,300));
            Expect(WeaponBlueprint.Read(folder,out _)[0].title=="Три ствола","переименование");
            Click(new(1190,415));Click(yes);
            Expect(Directory.GetFiles(folder,"*.json").Length==0 && nodes.barrels.Count==3,"удаление только из библиотеки");
            Directory.Delete(folder);
            Debug.Log("PASS РО · библиотека сборок, новый забег, отмена, перезапись, бесплатный импорт, переименование и удаление");
            Debug.Log("PASS РО · песочница через интерфейс, залп из 18 снарядов, отмена, импорт и повторный вход");
        }
        finally{field.Dispose();window.Close();}
    }
    internal static void CheckGraph(MaterialLibrary lib)
    {
        CheckMaterials(lib);
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        CheckPorts(lib,reg);
        CheckSandbox(lib,reg);
        var gun=new Shotgun(lib,reg){nodes=new NodeWeapon(lib,reg)};
        var nodes=gun.nodes;
        for(int i=1;i<=12;i++)nodes.Collect(i);
        var field=new FieldWorkshop(null,gun,null,lib,reg,null);
        var window=CreateInstance<LootBenchView>();
        void Expect(bool ok,string s)
        {
            if(ok)return;
            window.Capture(1280,820,"RO-Error");
            throw new InvalidOperationException(s+" · очки "+nodes.Points);
        }
        try
        {
            window.graph=true;
            window.bench=field;
            window.position=new Rect(0,0,2020,1140);
            window.ShowUtility();
            var editor=field.TestGraph;
            Vector2 Tree(K key)=>editor.TreePoint(key);
            Vector2 Card(K key)=>editor.NodePoint(key);
            Vector2 Port(int i)=>editor.SocketPoint(i);
            void Click(Vector2 p)=>window.Click(p.x,p.y);
            void Drag(Vector2 start,Vector2 end,bool through=false,bool cancel=false)=>
                window.Drag(start.x,start.y,end.x,end.y,through,cancel);
            void Save(string page)=>window.Capture(1440,810,"RO-"+page);
            Vector2 shop=new(380,27),build=new(208,27),buy=new(1520,878),apply=new(1540,946),
                undo=new(939,29),reset=new(1500,895),stock=new(119,500),footer=new(864,948),
                materials=new(530,27),first=new(76,80),second=new(182,80);
            Save("Graph");
            editor.TestPicker();
            Click(shop);
            var catalog=editor.TestCatalog;
            void Key(KeyCode key,bool shift=false)
            {
                window.input=true;
                try{window.SendEvent(new Event{type=EventType.KeyDown,keyCode=key,shift=shift});}
                finally{window.input=false;}
            }
            Save("Tree");
            int cards=catalog.TestLayout(false);
            window.Capture(1440,720,"RO-Wide");
            Expect(catalog.TestLayout(false)==cards,"Широкое окно прокачки");
            window.Capture(860,650,"RO-Tree");
            Expect(catalog.TestLayout(false)==cards,"Малое окно прокачки");
            Save("Overview");
            for(int i=0;i<GunGraph.Families.Length;i++)
            {
                Click(catalog.TestHeading(i));
                Expect(catalog.TestCategory(i),"Переход по заголовку "+(i+1));
                Key(KeyCode.Alpha0);
                Key(KeyCode.Alpha1+i%9,i>=9);
                Expect(catalog.TestCategory(i),"Быстрый переход "+(i+1));
                Key(KeyCode.Alpha0);
            }
            foreach(var kind in new[]{K.Fan,K.Vortex,K.Inside,K.If,K.Distance,K.Compress,K.GuideBody,K.ChooseMatter})
            {
                Click(Tree(kind));
                Expect(catalog.TestSelection==kind,"Выбор на обзоре "+kind);
                if(kind==K.Compress)Save("Compression");
            }
            Click(catalog.TestMaterials);
            Expect(catalog.TestLayout(true)==nodes.materials.entries.Count,"Переход из категории к веществам");
            Click(shop);
            Expect(!catalog.OnMaterials && catalog.TestSelection==K.ChooseMatter,"Возврат к выбранной карте материи");
            catalog.Search("вода");
            Expect(catalog.OnMaterials && catalog.TestSelection==K.Water,"Поиск вещества");
            Click(build);
            Click(new Vector2(115,896));
            Expect(!catalog.OnMaterials && catalog.TestSelection==K.ChooseMatter && catalog.Percent==100,
                "Кнопка «Купить карты» возвращает к обзору категорий");
            Click(materials);
            Expect(catalog.OnMaterials && catalog.TestSelection==K.Water,"Повторный выбор вещества");
            catalog.Search("силовые поля");
            Expect(!catalog.OnMaterials && GunGraph.Family(catalog.TestSelection)==GunGraph.Family(K.Vortex),"Поиск категории");
            catalog.Search("вихрь");
            Expect(catalog.TestSelection==K.Vortex,"Точное совпадение названия");
            catalog.Search(GunGraph.PortName(GunGraph.Port.Body));
            Expect(catalog.TestMatches==1 && catalog.TestSelection==K.Compress,"Поиск источника тела для самонаведения");
            catalog.Search("фильтр");
            Expect(catalog.TestMatches==4 && catalog.TestSelection==K.Filter,"Поиск по типу фильтра");
            catalog.Search("Фильтры");
            Expect(catalog.TestMatches==4 && catalog.TestSelection==K.Filter,"Поиск категории фильтров");
            catalog.Search("Число");
            Expect(catalog.TestMatches>7 && catalog.TestSelection==K.Number,"Имя и тип числового выхода");
            Click(shop);
            Click(Tree(K.TestPoint));
            Click(new Vector2(1580,463));
            Expect(catalog.TestMatches==4 && catalog.TestSelection==K.Filter,"Поиск из входа «Проверить точку»");
            Save("Find");
            Click(shop);
            Debug.Log($"PASS РО · {GunGraph.Families.Length} категорий, {cards} карт, {nodes.materials.entries.Count} веществ, поиск и клавиши");
            Drag(Tree(K.Cross),new(500,104));
            Expect(nodes.Points==12,"Отмена покупки");
            Drag(Tree(K.Cross),Card(K.Fire),true,true);
            Expect(nodes.Points==12,"Esc во время покупки через вкладку");
            Drag(Tree(K.Cross),Port(3),true);
            Expect(nodes.Points==12,"Нет списания при сбросе на чужой разъём");
            Drag(Tree(K.Multiply),Card(K.Fire),true);
            Expect(nodes.Points==12,"Отказ при превышении веса");
            Click(Tree(K.Cross));Click(buy);
            Drag(Tree(K.Cross),footer);
            Drag(Tree(K.Cross),footer);
            Expect(nodes.Owned(K.Cross)==3 && nodes.stock.FindAll(k=>k==K.Cross).Count==1,"Стопка из трёх крестов");
            Click(build);
            Click(editor.StockPoint(K.Cross));
            Save("Stacks");
            Drag(editor.StockPoint(K.Cross),Card(K.Fire));
            Click(apply);
            Expect(nodes.barrels[0].program.lanes.Length==9,"Из стопки на вход формы");
            Drag(editor.StockPoint(K.Cross),new(400,181));
            Drag(editor.TestSelectedPoint,stock);
            Click(apply);
            Expect(nodes.barrels[0].graph.nodes.Count==7,"Вернуть одну копию в стопку");
            Drag(Card(K.Divide),stock);
            Click(apply);
            Expect(nodes.barrels[0].program.count==1,"Снятие деления");
            Drag(Port(1),Card(K.Ball));
            Click(apply);
            Expect(nodes.barrels[0].program.sphere,"Провод от входа к выходу");
            Click(Card(K.Cross));
            Drag(Port(-1),Card(K.Fire));
            Click(apply);
            Expect(nodes.barrels[0].program.lanes.Length==9,"Провод от выхода ко входу");
            Click(reset);Click(apply);
            Expect(nodes.barrels[0].program.count==9 && nodes.barrels[0].program.sphere,"Восстановление дробовика");
            window.Capture(860,650,"RO-Graph");
            Click(Card(K.Divide));
            Save("Split");
            Drag(new(1500,346),new(1650,346));
            Click(apply);
            Expect(nodes.barrels[0].program.count==20,"Ползунок числа дробин");
            Click(reset);Click(apply);
            Click(Card(K.Divide));Click(new(1520,846));
            Click(new(1605,27));
            Expect(field.RangeRequested,"Переход на полигон");
            using var source=new WeaponRange(lib,reg,gun,WeaponRange.Target.Timber,0);
            using var range=new DebrisRange(lib,reg,source.particles);
            field.OpenRange(range);
            range.RequestShot();range.StepWeapon(.1f);
            Expect(range.bench.shots.GraphCount==1 && nodes.barrels[0].program.count==9,"Изоляция черновика");
            Click(undo);
            Click(materials);
            Click(Tree(K.Mud));
            Save("Locked");
            Click(buy);
            Expect(nodes.Points==9 && !nodes.Buy(K.Mud),"Грязь без рецепта");
            var path=nodes.materials.entries[K.Mud].paths[0];
            Drag(Tree(K.Water),footer);
            Click(Tree(K.Mud));
            Save("Water");
            Expect(path.Active(nodes)==1 && nodes.Owned(K.Water)==1 && !nodes.Buy(K.Mud),"Первая нить к грязи");
            Drag(Tree(K.Dirt),footer);
            Click(Tree(K.Mud));
            Save("Matter");
            Expect(path.Active(nodes)==2 && nodes.Requirement(K.Mud)==null,"Обе нити к грязи");
            Click(Tree(K.Steam));
            Save("Links");
            Drag(Tree(K.Mud),Port(3),true);
            Click(apply);
            Expect(nodes.Points==6 && nodes.barrels[0].program.material==nodes.ids[K.Mud],"Из дерева прямо на вход материала");
            Save("Installed");
            Click(shop);
            Drag(new(1360,80),first);
            Expect(nodes.barrels.Count==2,"Второй ствол");
            Drag(new(1130,80),second);
            Expect(nodes.barrels[0].capacity==7 && nodes.barrels[1].capacity==8,"Покупка вместимости для другого ствола");
            Click(build);
            Drag(Card(K.Mud),second);
            Expect(nodes.barrels[0].program.material!=0 && nodes.barrels[1].graph.nodes.Count==3,"Перенос до применения");
            Click(undo);
            Drag(Card(K.Mud),second);
            Click(apply);
            Expect(nodes.barrels[0].program.material==0 && nodes.barrels[1].graph.nodes.Exists(n=>n.kind==K.Mud),"Перенос между стволами после отмены и повторения");
            Drag(editor.StockPoint(K.Dirt),first);
            Click(apply);
            Expect(nodes.barrels[0].graph.nodes.Exists(n=>n.kind==K.Dirt),"Из стопки в указанный ствол");
            Click(second);Click(shop);
            window.Click(101,946);
            Click(Tree(K.Blast));
            Drag(buy,Port(-1),true);
            Click(apply);
            Expect(nodes.barrels[1].program.contact?.kind==K.Blast,"С кнопки покупки прямо на выход «Удар»");
            Click(materials);
            Click(Tree(K.Steam));
            Drag(Tree(K.FireMatter),footer);
            Expect(nodes.Owned(K.FireMatter)==1 && nodes.Requirement(K.Steam)==null,"Открытие пара");
            Click(build);
            Drag(Card(K.Mud),stock);
            Expect(nodes.Buy(K.Multiply),"Покупка множителя");
            Drag(editor.StockPoint(K.Multiply),Card(K.Fire));
            Drag(Port(-2),Card(K.Blast));
            int radius=GunGraph.Schema(K.Blast).settings[0].input;
            Click(Port(radius));
            int Radius(NodeWeapon snapshot)
            {
                var plan=snapshot.barrels[1].program;
                return new GunValues(new GunFrame{plan=plan}).Set(plan.contact,0);
            }
            var dual=editor.Snapshot();
            Expect(dual!=null && dual.barrels[1].program.count==2 && Radius(dual)==8,
                "Один множитель на группу и радиус через два выхода");
            window.Capture(860,650,"RO-Dual");
            Save("Dual");
            Click(editor.OperationPoint(GunGraph.Op.Add));
            Expect(Radius(editor.Snapshot())==6,"Операция на принимающем входе");
            Click(undo);
            Expect(Radius(editor.Snapshot())==8,"Отмена операции");
            Click(apply);
            Expect(nodes.barrels[1].program.count==2 && Radius(nodes)==8,"Сохранение двух связей");
            Click(Card(K.Multiply));
            Save("Factor");
            int balance=nodes.Points;
            Click(Card(K.Blast));Click(Port(3));
            Expect(editor.Picking && editor.ChoiceCount==4,"По входу фильтра предложены четыре карты");
            foreach(var key in new[]{K.Filter,K.Target,K.Inside,K.Combine})editor.ChoicePoint(key);
            window.Capture(860,650,"RO-Filters");
            Save("Filters");
            Click(editor.ChoicePoint(K.Inside));
            Expect(nodes.Points==balance-1 && editor.SelectedKind==K.Inside,"Покупка и установка фильтра из подбора");
            Click(undo);
            Click(Card(K.Blast));Click(Port(3));Click(editor.ChoicePoint(K.Inside));
            Expect(nodes.Points==balance-1 && editor.SelectedKind==K.Inside,"Повторная установка из стопки");
            Click(Port(0));Click(editor.ChoicePoint(K.Ball,true));
            Expect(editor.Snapshot()!=null && nodes.Points==balance-1,"Выбор уже установленной формы");
            Click(undo);
            Debug.Log("PASS РО · четыре фильтра, покупка с разъёма, возврат из стопки и подключение готового выхода");
            Click(Card(K.Ball));
            Click(new(1685,346));
            Drag(Port(-1),Card(K.Blast));
            Click(Card(K.Ball));
            Drag(Port(-1),Card(K.Inside));
            bool Shared(NodeWeapon state,bool withBlast)
            {
                if(state==null)return false;
                var graph=state.barrels[1].graph;
                var ball=graph.nodes.Find(n=>n.kind==K.Ball);
                var blast=graph.nodes.Find(n=>n.kind==K.Blast);
                return ball.value==1 && graph.Weight==7 && graph.nodes.Find(n=>n.kind==K.Fire).links[1]==ball.id &&
                    blast.links[1]==(withBlast?ball.id:0) && graph.Find(blast.links[3])?.links[0]==ball.id;
            }
            Expect(Shared(editor.Snapshot(),true),"Одна форма на снаряд, область и фильтр");
            Click(Card(K.Ball));
            window.Capture(860,650,"RO-Shared");
            Save("Shared");
            Click(editor.ReceiverPoint(2));
            Expect(editor.SelectedKind==K.Inside,"Переход от выхода к выбранному получателю");
            Click(Card(K.Ball));
            Click(editor.ReceiverPoint(1,true));
            Expect(Shared(editor.Snapshot(),false),"Отключение только области взрыва");
            Click(undo);
            Expect(Shared(editor.Snapshot(),true),"Отмена снятия одной из трёх связей");
            Click(apply);
            Expect(Shared(nodes,true),"Применение общей формы");
            Debug.Log("PASS РО · форма на три входа, снятие одной связи, отмена и применение");
            Drag(Card(K.Multiply),stock);
            for(int i=13;i<=16;i++)nodes.Collect(i);
            Expect(nodes.Buy(K.Queue),"Покупка очереди");
            Drag(editor.StockPoint(K.Queue),editor.TestPin(K.Fire,0));
            Expect(editor.ChoosingRoute,"Выбор между тактом и концом очереди");
            Save("QueuePorts");
            Click(new(773,448));
            var burst=editor.Snapshot()?.barrels[1].program;
            Expect(burst?.ticks==4 && burst.maxShots==4 && burst.contact?.kind==K.Blast,
                "Очередь вставлена до выстрела, взрыв остался после");
            Click(undo);
            Expect(nodes.Buy(K.Timer) && nodes.Buy(K.Both) && nodes.Buy(K.Direct),"Покупка наблюдателя и развилки");
            Drag(editor.StockPoint(K.Timer),editor.TestPin(K.Fire,-2));
            Drag(editor.StockPoint(K.Both),editor.TestPin(K.Fire,-1));
            Drag(editor.StockPoint(K.Direct),Port(-2));
            var split=editor.Snapshot()?.barrels[1].program;
            Expect(split?.contact?.kind==K.Both && split.graph.Next(split.contact.id)?.kind==K.Blast &&
                split.graph.Next(split.contact.Wire(1))?.kind==K.Direct && split.graph.Find(2).links[1]==3 &&
                split.graph.nodes.Find(n=>n.kind==K.Timer).links[0]==split.graph.Find(2).Wire(1),
                "Сохранение старой ветви и формы при добавлении таймера и развилки");
            Debug.Log("PASS РО · наблюдатель и развилка с сохранением прежних проводов");
            nodes.Collect(17);
            Click(shop);Click(Tree(K.Vortex));Click(buy);
            Expect(nodes.Owned(K.Vortex)==1 && nodes.Points==0,"Покупка вихря с общего экрана");
            Click(build);Click(first);Click(reset);
            Click(Card(K.Ball));Click(Port(0));
            Click(editor.ChoicePoint(K.Count,index:1));
            Expect(editor.Picking && nodes.Owned(K.Count)==0,"Запрет покупки без очков");
            nodes.Collect(18);
            Click(editor.ChoicePoint(K.Count,index:1));
            Expect(editor.TestWire(K.Count,1,K.Ball,0),"Выбран числовой выход «Доля», а не «Счёт»");
            Click(undo);
            nodes.Collect(19);
            Click(Card(K.Ball));Click(Port(-1));
            Click(editor.ChoicePoint(K.Union,index:1));
            Expect(editor.TestWire(K.Ball,0,K.Union,1),"Выбран вход Б объединения");
            Debug.Log("PASS РО · выбор второго выхода и второго входа одного типа, отказ без очков");
            Debug.Log("PASS РО · стопки, отмена покупки, перетаскивание карт и проводов, две нити, покупка на поле");
        }
        finally{field.Dispose();window.Close();}
    }
    void Drag(float x,float y,float a,float b,bool throughTab=false,bool cancel=false)
    {
        Vector2 At(float px,float py)=>GraphPoint(px,py);
        input=true;
        try
        {
            var start=At(x,y);
            var end=At(a,b);
            SendEvent(new Event{type=EventType.MouseDown,mousePosition=start,button=0,clickCount=1});
            if(throughTab)
            {
                var tab=At(208,28);
                SendEvent(new Event{type=EventType.MouseDrag,mousePosition=tab,delta=tab-start,button=0});
                start=tab;
            }
            SendEvent(new Event{type=EventType.MouseDrag,mousePosition=end,delta=end-start,button=0});
            if(cancel && !bench.Back())throw new InvalidOperationException("Esc не принят во время переноса");
            SendEvent(new Event{type=EventType.MouseUp,mousePosition=end,button=0});
        }
        finally{input=false;}
    }
    internal static void Check(FieldWorkshop field,VillagePopulation population)
    {
        if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)
            throw new InvalidOperationException("Для снимков требуется графика");
        var window=CreateInstance<LootBenchView>();
        try
        {
            window.bench=field;
            window.position=new Rect(0,0,1440,1000);
            window.ShowUtility();
            window.Capture(1040,740,"Inventory");
            window.Click(476,30);
            field.CheckBenchInput(1,0);
            window.Click(198,318);
            field.CheckBenchInput(1,1);
            window.Click(380,581);
            field.CheckBenchInput(1,1,true);
            window.Capture(1040,740,"Shot");
            window.Click(1060,30);
            window.Click(262,30);
            window.Click(764,130);
            field.CheckBenchInput(0,0);
            Debug.Log("PASS Верстак · выбор ствола, выноска, расчёт и возврат");
            window.Capture(704,958,"Inventory");
            using var inspector=new VillagePopulation.Inspector(population,false,true);
            window.inspector=inspector;
            inspector.CheckResidentGraph();
            window.Capture(1360,790,"Player");
            window.Capture(1360,790,"Contacts");
            window.Capture(1360,790,"Village");
            window.Capture(1360,790,"Profiler");
        }
        finally{window.Close();}
    }

    Vector2 GraphPoint(float x,float y)
    {
        float s=Mathf.Min(w/1728f,h/900f);
        var center=new Vector2(864,Mathf.Clamp(h/s,900,1152)*.5f);
        return (new Vector2(w,h)*.5f+(new Vector2(x,y)-center)*s)/EditorGUIUtility.pixelsPerPoint;
    }
    void Click(float x,float y,int button=0)
    {
        float s=Mathf.Min(w/1172f,h/748f);
        var point=graph?GraphPoint(x,y):(new Vector2(w,h)*.5f+(new Vector2(x,y)-new Vector2(580,368))*s)/EditorGUIUtility.pixelsPerPoint;
        input=true;
        try
        {
            SendEvent(new Event{type=EventType.MouseDown,mousePosition=point,button=button,clickCount=1});
            SendEvent(new Event{type=EventType.MouseUp,mousePosition=point,button=button,clickCount=1});
        }
        finally{input=false;}
    }

    void Capture(int width,int height,string page)
    {
        screen=page;
        w=width;h=height;
        captured=false;
        SendEvent(new Event{type=EventType.Repaint});
        if(!captured)throw new InvalidOperationException("Не удалось получить кадр "+screen);
    }

    void OnGUI()
    {
        if(input)
        {
            using var skin=new XenoMenu.Scope(GUI.skin);
            bench.Draw(new Rect(Vector2.zero,new Vector2(w,h)/EditorGUIUtility.pixelsPerPoint));
            return;
        }
        if(bench==null || w==0 || captured || Event.current.type!=EventType.Repaint)return;
        var before=RenderTexture.active;
        bool srgb=GL.sRGBWrite;
        var rt=RenderTexture.GetTemporary(w,h,24);
        var read=new Texture2D(w,h,TextureFormat.RGB24,false);
        GL.PushMatrix();
        try
        {
            RenderTexture.active=rt;
            GL.sRGBWrite=false;
            GL.Clear(true,true,graph?XenoKit.Ink:Color.black);
            GL.LoadPixelMatrix(0,w,h,0);
            float scale=EditorGUIUtility.pixelsPerPoint;
            using var theme=new XenoMenu.Scope(GUI.skin);
            var area=new Rect(0,0,w/scale,h/scale);
            if(graph)Event.current.mousePosition=new Vector2(-1,-1);
            if(range!=null)range.Draw(area);
            else if(inspector==null)bench.Draw(area,new Vector2(-1,-1));
            else inspector.TestNetworkView(area,screen);
            read.ReadPixels(new Rect(0,0,w,h),0,0);
            read.Apply();
            File.WriteAllBytes(Path.GetFullPath($"{screen}-{w}.png"),read.EncodeToPNG());
            Debug.Log($"PASS Л12 · {screen} {w} × {h}");
            captured=true;
        }
        finally
        {
            GL.PopMatrix();
            RenderTexture.active=before;
            GL.sRGBWrite=srgb;
            RenderTexture.ReleaseTemporary(rt);
            DestroyImmediate(read);
        }
    }
}
