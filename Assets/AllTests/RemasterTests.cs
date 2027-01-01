using System;
using UnityEngine;
using K=GunGraph.Kind;
using Op=GunGraph.Op;
using P=GunGraph.Port;

public static class RemasterTests
{
    public enum Suite { All, Programs, Contact, Targets, Breach }
    static void Check(bool ok,string field)
    {
        if(!ok)throw new InvalidOperationException("Ремастер · "+field);
    }
    public static void Run(MaterialLibrary lib,Suite suite=Suite.All)
    {
        var original=UnityEngine.Random.state;
        try
        {
            var reg=new MaterialRegistry();
            reg.Build(lib,30);
            if(suite is Suite.All or Suite.Programs)
            {
                DensityRefresh(lib,reg);
                Progress(new NodeWeapon(lib,reg));
                Sandbox(lib,reg);
                GraphCardTests.Run(lib,reg);
            }
            if(suite is Suite.All or Suite.Contact)
            {
                Geometry(lib,reg);
                GraphCompressionTests.Run(lib,reg);
                GuidanceTests.Run(lib,reg);
            }
            if(suite is Suite.All or Suite.Targets)Range(lib,reg);
            if(suite is Suite.All or Suite.Breach)
            {
                using var catalog=new HouseCatalog(lib,null);
                var report=new System.Text.StringBuilder();
                foreach(int seed in new[]{777,778,790})
                    RunTests.Escape(new VillagePlan(catalog,lib,seed,true,55),lib,report,RunTests.Pair.Nodes);
                Debug.Log(report.ToString());
            }
            Debug.Log("REMASTER PASS · "+suite);
        }
        finally {UnityEngine.Random.state=original;}
    }
    static void DensityRefresh(MaterialLibrary lib,MaterialRegistry reg)
    {
        var copy=UnityEngine.Object.Instantiate(lib);
        try
        {
            var gun=new NodeWeapon(copy,reg);
            var first=gun.barrels[0].program;
            float density=copy.materials[first.material].density;
            Check(gun.Pull(),"спуск до смены плотности");
            float remaining=gun.Remaining;
            copy.materials[first.material].density=density*2;
            gun.RefreshMaterials(copy,reg);
            var next=gun.barrels[0].program;
            Check(gun.Remaining==remaining && gun.Next<0 && gun.barrels[0].spentGraph==first.graph &&
                Mathf.Approximately(first.mass*9,density) && Mathf.Approximately(next.mass,2*first.mass),
                "плотность обновляется для следующих спусков без изменения идущей перезарядки");
        }
        finally{UnityEngine.Object.DestroyImmediate(copy);}
    }

    internal static NodeWeapon Breach(VillagePopulation campaign,MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new NodeWeapon(lib,reg);
        foreach(var item in campaign.assignments)
        {
            if(!item.essential || item.collected || item.carrier!=0 || item.furniture.HasValue || item.lot!=0)continue;
            Check(gun.Collect(item.id) && !gun.Collect(item.id),"повторный подбор на маршруте");
            if(gun.Points==3)break;
        }
        BuyBreach(gun);
        Check(gun.Points==0,"остаток после покупки");
        return gun;
    }

    internal static void BuyBreach(NodeWeapon gun)
    {
        Check(gun.Buy(K.Cube) && gun.Buy(K.Power) && gun.Buy(K.Power),"три находки без боя");
        var g=GunGraph.Basic(K.Cube,false);
        g.Find(3).value=8;
        var a=g.Add(K.Power,26,266);
        var b=g.Add(K.Power,221,266);
        a.value=b.value=4;b.links[0]=a.id;g.Find(2).links[2]=b.id;
        Check(gun.Apply(0,g)==null && gun.barrels[0].program.power==512,"сборка для прохода");
    }

    static void Range(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new NodeWeapon(lib,reg);
        var panel=new GraphPanel(gun);
        using var range=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Timber,0);
        range.UseNodes(panel.Snapshot());
        var random=UnityEngine.Random.state;
        Check(range.Shoot() && range.shots.GraphCount==9,"залп на полигоне");
        for(int i=0;i<12;i++)range.Tick(.05f);
        Check(range.shots.GraphContacts>0 && range.Nodes.Next<0 && gun.Next==0 &&
            UnityEngine.Random.state.Equals(random),"попадание и изоляция полигона");
        range.Reload();
        for(int i=0;i<22;i++)range.Tick(.1f);
        Check(range.Nodes.Next==0 && range.View(false) && range.View(true),"срезы и ручная R");
        gun.Collect(1);
        Check(gun.Grow(),"второй ствол на полигоне");
        range.UseNodes(gun);
        Check(range.Shoot() && range.Shoot(),"два последовательных спуска");
        range.UseNodes(range.BeforeTrigger,true);
        Check(range.Nodes.Next==1 && range.Nodes.Pending==1 && range.Shoot(),"повтор именно второго ствола");
        float hp=0;
        foreach(var type in new[]{WeaponRange.Target.Dummy,WeaponRange.Target.Armor})
        {
            using var target=new WeaponRange(lib,reg,new Shotgun(lib,reg),type,0);
            target.UseNodes(panel.Snapshot());
            float start=target.Life.HP;
            Check(target.Shoot(),"выстрел по манекену");
            for(int i=0;i<12;i++)target.Tick(.05f);
            Check(target.Hits>0 && target.Life.HP<start,"попадание в "+type);
            if(type==WeaponRange.Target.Armor)Check(target.Life.HP>hp,"защита цели");
            hp=target.Life.HP;
        }
        using var resident=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Resident,0);
        resident.UseNodes(panel.Snapshot());
        var bounds=resident.Tissue.Outside;
        TissueTests.CheckShotGeometry(resident.Tissue.actor);
        var combat=resident.particles.combat;
        bool grazing=false;
        float startX=bounds.min.x/WeaponRange.Unit-2;
        var delta=Vector3.right*(bounds.size.x/WeaponRange.Unit+4);
        for(float z=bounds.min.z/WeaponRange.Unit-.4f;!grazing && z<=bounds.max.z/WeaponRange.Unit+.5f;z+=.25f)
        {
            var start=new Vector3(startX,resident.aim.y,z);
            combat.FirstTissue(start,start+delta,0,out var ray);
            if(ray.body!=null)continue;
            var side=combat.FirstActor(start,delta,Vector3.one,Quaternion.identity,false);
            grazing=side.body!=null && side.sample!=0 && resident.Tissue.Part(side.point*WeaponRange.Unit)!=0;
        }
        Check(grazing,"край фигуры задел ткань при свободной оси");
        // Даже минимальное служебное HP не должно убить жителя от потери хвата.
        resident.Life.settings.maxHP=1;
        resident.Life.Reset();
        Check(resident.Shoot(),"выстрел по предплечью");
        for(int i=0;i<12;i++)resident.Tick(.05f);
        Check(resident.Hits>0 && resident.Tissue.Removed>0 && !resident.Tissue.Pending &&
            resident.Tissue.Alive && resident.Tissue.Hands==1 && resident.Life.HP==1,
            "ранение предплечья с потерей хвата без списания HP");
        var starter=new NodeWeapon(lib,reg);
        foreach(float yaw in new[]{-90f,0f,90f,180f})TissueTests.CheckChestShot(lib,reg,yaw,starter);
    }

    static void UpgradeMap(NodeWeapon gun)
    {
        var book=new XenoUpgrades(null,gun);
        var seen=new System.Collections.Generic.HashSet<K>();
        var colors=new System.Collections.Generic.HashSet<Color32>();
        Check(book.all.Length==GunGraph.Families.Length,"все категории каталога");
        for(int i=0;i<book.all.Length;i++)
        {
            var branch=book.all[i];
            Color hue=GraphGuide.Hue(i);
            Check(hue.a==1 && colors.Add(hue),"повтор цвета "+branch.title);
            Check(branch.title==GunGraph.Families[i] && branch.selected!=null &&
                branch.nodes.Contains(branch.selected),"выбор в категории "+branch.title);
            foreach(var node in branch.nodes)
            {
                Check(node.weight>0 && seen.Add(node.key),"карта в двух ветках или без цены "+node.name);
                Check(node.host==null && node.options.Count==0 && GunGraph.Family(node.key)==i,
                    "скрытая карта или неверная категория "+node.name);
                Check((gun.Requirement(node.key)==null)==node.Ready && node.owned==(gun.Owned(node.key)>0),
                    "доступность покупки "+node.name);
            }
        }
        int expected=gun.materials.entries.Count;
        foreach(var pair in GunGraph.Catalog)
        {
            if(pair.Key>=K.Water || pair.Value.weight==0)continue;
            expected++;
            Check(seen.Contains(pair.Key),"нет карты "+pair.Value.name);
        }
        foreach(var pair in gun.materials.entries)Check(seen.Contains(pair.Key),"нет вещества "+pair.Value.def.name);
        Check(seen.Count==expected && book.points==gun.Points,"состав игровой прокачки");
        var types=new System.Collections.Generic.HashSet<string>();
        foreach(P type in Enum.GetValues(typeof(P)))
        {
            if(type==P.None)continue;
            string title=GunGraph.PortName(type);
            var search=new GraphGuide.Query(title.ToLowerInvariant());
            Check(!string.IsNullOrEmpty(title) && types.Add(title) && search.type==type,"имя порта "+type);
            int sources=0,consumers=0;
            foreach(var k in seen)
            {
                var d=gun.Definition(k);
                bool produces=Array.IndexOf(d.outputs,type)>=0;
                Check((search.Rank(k,d.name,d.hint)>=0)==produces,"поиск выхода "+title+" · "+d.name);
                if(produces && GunGraph.Family(k)==GraphGuide.FirstFamily(type))sources++;
                bool consumes=Array.IndexOf(d.inputs,type)>=0;
                Check((search.Rank(k,d.name,d.hint,byInput:true)>=0)==consumes,"поиск входа "+title+" · "+d.name);
                if(consumes)consumers++;
            }
            Check(sources>0 && consumers>0,"источники и получатели "+title);
        }
        Debug.Log($"Типы РО · {types.Count} типов с источниками и получателями, {colors.Count} разных цветов");
        Debug.Log($"Каталог РО · категорий {book.all.Length}, карт {seen.Count-gun.materials.entries.Count}, веществ {gun.materials.entries.Count}");
    }

    static void Sandbox(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new NodeWeapon(lib,reg);
        var lab=gun.OpenSandbox(i=>gun.barrels[i].graph);
        var initial=gun.barrels[0];
        var original=initial.program;
        Check(gun.Requirement(K.Mud)!=null && lab.Requirement(K.Mud)==null,"раздельные рецепты");
        var catalog=new XenoUpgrades(lib,lab);
        int cards=0;
        foreach(var branch in catalog.all)
            foreach(var n in branch.nodes)
            {
                Check(n.Ready && lab.stock.Contains(n.key),"карта в песочнице "+n.name);
                cards++;
            }
        Check(cards==lab.stock.Count && lab.Grow() && lab.Points==0,"второй ствол без очков");
        var g=GunGraph.Basic(K.Cross,false);
        var fire=g.Find(2);
        var mul=g.Add(K.Multiply,42,66);
        var blast=g.Add(K.Blast,0,0);
        fire.links[2]=mul.id;fire.links[3]=g.Add(K.Mud,0,0).id;
        blast.links[0]=fire.id;blast.links[1]=g.Find(3).id;
        blast.Link(blast.Def.settings[0].input,mul.Wire(1));
        blast.operations[blast.Def.settings[0].input]=Op.Add;
        g.arranged=true;
        Check(g.Weight>7 && lab.Apply(0,g)==null && lab.Apply(1,g)==null,"вес и копии в песочнице");
        var saved=WeaponBlueprint.Capture("Крест ×2",1,lab,i=>lab.barrels[i].graph);
        var disk=JsonUtility.FromJson<WeaponBlueprint>(JsonUtility.ToJson(saved));
        var restored=disk.Restore(new NodeWeapon(lib,reg));
        var second=restored[1].graph;
        int port=blast.Def.settings[0].input;
        Check(disk.title=="Крест ×2" && disk.selected==1 && restored.Length==2 && restored[1].program!=null &&
            second.arranged && second.Find(mul.id).pos==mul.pos && second.Find(blast.id).links[port]==mul.Wire(1) &&
            second.Find(blast.id).operations[port]==Op.Add,"сохранение и восстановление параметров, выходов и операций");
        int newId=second.Add(K.Number,0,0).id;
        Check(second.Find(newId).kind==K.Number && lab.barrels[1].graph.Find(newId)==null,"новые номера после загрузки");
        disk.plans[1].cards[1].links[1]=0;
        Check(disk.Restore(gun)[1].program==null,"незавершённая программа хранится как черновик");
        Array.Find(disk.plans[1].cards,c=>c.kind=="Mud").material="Удалённое вещество";
        bool refused=false;
        try{disk.Restore(gun);}catch(System.IO.InvalidDataException){refused=true;}
        Check(refused,"отсутствующее вещество не подменяется");
        var copy=lab.Preview(0,null);
        copy.barrels[1].graph.Find(2).links[1]=0;
        Check(gun.ImportSandbox(copy)!=null && gun.barrels.Count==1 && initial.capacity==7 &&
            initial.program==original && gun.Owned(K.Cross)==0 && gun.stock.Count==4,"ошибка второго ствола без частичного импорта");
        Check(gun.Pull() && gun.Pending==1,"перед импортом есть разряженный ствол");
        float remaining=gun.Remaining;
        Check(gun.ImportSandbox(lab)==null && gun.Points==0 && gun.earned==0 && gun.paid==0 &&
            gun.Pending==1 && gun.Remaining==remaining && gun.barrels[0]==initial &&
            initial.spentGraph==original.graph && gun.Next==1,"бесплатный импорт сохраняет перезарядку");
        Check(gun.barrels.Count==2 && gun.Owned(K.Cross)==2 && gun.Owned(K.Mud)==2 &&
            gun.Owned(K.Water)==0 && gun.Owned(K.Ball)==1 && gun.Requirement(K.Mud)==null &&
            gun.Requirement(K.Steam)!=null && !gun.Buy(K.Fan),"импорт только необходимых карт");
        int stock=gun.stock.Count;
        Check(gun.ImportSandbox(lab)==null && gun.Owned(K.Cross)==2 && gun.stock.Count==stock,"повторный импорт без дубликатов");
        foreach(var b in gun.barrels)
        {
            var imported=b.graph;
            Check(b.capacity==g.Weight && imported.arranged && imported.Find(mul.id).pos==mul.pos &&
                imported.Find(blast.id).operations[blast.Def.settings[0].input]==Op.Add &&
                gun.Check(gun.barrels.IndexOf(b),imported,out _)==null,"координаты, операции и владение");
        }
        lab.barrels[0].graph.Find(mul.id).value=5;
        Check(initial.graph.Find(mul.id).value==2,"импорт не связан с черновиком");
        gun.Collect(100);gun.Collect(101);gun.Collect(102);
        Check(gun.Expand(0) && gun.Grow(),"покупки в забеге после импорта");
        var extra=gun.barrels[2];
        Check(gun.ImportSandbox(lab)==null && gun.barrels.Count==3 && gun.barrels[2]==extra &&
            gun.Points==1 && gun.paid==2 && initial.capacity==g.Weight+1,"остаток очков, лимит и дополнительный ствол");
        Debug.Log($"PASS РО · песочница, карт {cards}, импорт при нуле, сохранение перезарядки и повторный импорт");
    }

    static void Progress(NodeWeapon gun)
    {
        UpgradeMap(gun);
        Parameters(gun);
        SharedGroups(gun);
        Modifiers(gun);
        var a=gun.barrels[0];
        var g=a.graph.Copy();
        Check(g.Weight==5 && a.capacity==7 && a.program.count==9 && Mathf.Abs(a.program.power*9-32)<.001f,"дробовик");
        var first=a.program;
        var pellet=first.baked[2][0];
        var empty=g.Copy();
        empty.Find(2).links[3]=0;
        Check(gun.Apply(0,empty)?.Contains("Вещество")==true && a.program==first && gun.Next==0 &&
            gun.Pending==0,"без вещества схема отклоняется до расхода ствола");
        Check(pellet.material==gun.ids[K.Sand] && Mathf.Approximately(pellet.volume*9,1) &&
            Mathf.Approximately(pellet.mass*9,gun.materials.density[pellet.material]),"сумма объёма и массы дроби");
        Check(Mathf.Approximately(pellet.power*9,32) && Mathf.Approximately(pellet.damage*9,100),
            "деление энергии и урона по HP");
        g.Remove(g.Find(4));
        Check(gun.Apply(0,g)==null && a.program.count==1 && a.program.power==32 && a.program.mass==gun.materials.density[gun.ids[K.Sand]] && a.program.spread==0,"снятие деления");
        Check(!gun.Buy(K.Power) && gun.paid==0,"нехватка очков");
        Check(gun.Collect(1) && !gun.Collect(1) && gun.Kill(1) && !gun.Kill(1),"одноразовые награды");
        for(int i=2;i<=20;i++)gun.Collect(i);
        Check(!gun.Buy(K.Mud) && gun.Buy(K.Water) && !gun.Buy(K.Mud) && gun.Buy(K.Dirt) && gun.Buy(K.Mud),"рецепт воды и земли");
        Check(gun.Buy(K.Power) && gun.Grow() && gun.Grow() && gun.Grow() && gun.barrels.Count==4,"рост");
        var boosted=GunGraph.Basic(K.Ball,false);
        boosted.Find(2).links[2]=boosted.Add(K.Power,0,0).id;
        Check(gun.Apply(1,boosted)==null && gun.Apply(0,boosted)!=null,"копия занята вторым");
        Check(gun.Buy(K.Power) && gun.Apply(0,boosted)==null,"вторая копия");
        var extra=boosted.Add(K.Power,0,0);
        extra.links[0]=boosted.Find(2).links[2];boosted.Find(2).links[2]=extra.id;
        Check(gun.Buy(K.Power) && gun.Apply(0,boosted)==null && gun.barrels[0].program.power==128,"силовая сборка");
        boosted.Add(K.Divide,0,0);
        Check(gun.Check(0,boosted,out _)!=null && gun.Expand(0) && gun.Check(0,boosted,out _)==null &&
            gun.barrels[1].capacity==7,"вес отключённой ноды и независимая вместимость");
        Check(gun.Buy(K.Queue),"покупка очереди");
        g=GunGraph.Basic();
        var queue=g.Add(K.Queue,0,0);queue.links[0]=1;g.Find(2).links[0]=queue.id;
        Check(gun.Apply(0,g)==null,"установка очереди");
        int total=0;
        gun.launch=p=>total+=p.count;
        float cost=a.program.seconds;
        Check(gun.Pull() && !gun.Pull() && gun.Pending==1 && gun.Reload(),"серия и ранняя R");
        Check(gun.Apply(0,GunGraph.Basic(K.Ball,false))==null && a.remaining==cost,"снимок цены");
        gun.Step(.15f);
        Check(total==18 && !gun.Pull() && !gun.Reloading,"клик в середине");
        gun.Step(.15f);
        Check(total==36 && gun.Reloading && gun.fired==1,"версия серии");
        gun.Step(50);
        Check(gun.Next==0 && gun.Pull() && gun.Pull() && gun.Pull() && gun.Pull() && !gun.Pull(),"четыре ствола");
        gun.Step(50);
        Check(!gun.Reloading && gun.Next<0 && gun.Reload() && !gun.Pull(),"нет автоматической зарядки");
        gun.Step(a.remaining+.1f);
        float left=gun.barrels[1].remaining;
        Check(gun.Pull() && !gun.Reloading && gun.barrels[1].remaining==left && gun.Pending==4,"прерывание");
        gun.Step(1);
        Check(gun.barrels[1].remaining==left && gun.Reload(),"замороженная R");
        gun.Step(99);
        Check(gun.Next==0 && gun.Pending==0,"цикл");
        var invalid=GunGraph.Basic();
        invalid.Find(2).links[1]=1;
        Check(invalid.Validate()!=null,"тип порта");
        invalid=GunGraph.Basic();
        invalid.Find(4).links[0]=5;
        Check(invalid.Validate()!=null,"цикл");
        Check(first.count==9 && first.graph.Weight==5,"неизменность снимка");
    }

    static void Parameters(NodeWeapon gun)
    {
        BarrelProgram Compile(GunGraph draft)
        {
            string error=BarrelProgram.Compile(draft,gun.materials,out var plan);
            Check(error==null,error);return plan;
        }
        int Value(BarrelProgram p,GunGraph.Node n,int i=0)=>
            new GunValues(new GunFrame{plan=p}).Set(p.graph.Find(n.id),i);
        int parameters=0,outputs=0;
        // Один и тот же числовой провод на все ползунки каталога.
        // Готовая базовая программа даёт контекст без запуска самих действий.
        var catalog=GunGraph.Basic(K.Ball,false);
        var shared=catalog.Add(K.Multiply,0,0);
        foreach(var entry in GunGraph.Catalog)
        {
            var d=entry.Value;
            if(d.parameterOp!=Op.Auto)
            {
                Check(d.output==GunGraph.Port.Options && d.outputs[1]==GunGraph.Port.Number &&
                    d.settings[0].input>=0,"выход настройки "+d.name);
                outputs++;
            }
            GunGraph.Node consumer=null;
            foreach(var s in d.settings)if(s.input>=0)
            {
                Check(d.inputs[s.input]==GunGraph.Port.Number && d.Optional(s.input) && s.choices==null,
                    "числовой вход "+d.name+" / "+s.title);
                consumer??=catalog.Add(entry.Key,0,0);
                Check(consumer.links[s.input]==0,"повторный вход "+d.name+" / "+s.title);
                consumer.Link(s.input,shared.Wire(1));
                parameters++;
            }
        }
        var check=new GunValues(new GunFrame{plan=Compile(catalog)});
        foreach(var n in check.g.nodes)
        for(int i=0;i<n.Def.settings.Count;i++)
        {
            var s=n.Def.settings[i];
            if(s.input<0 || n.links[s.input]==0)continue;
            Check(check.Set(n,i)==Mathf.Clamp(s.start*2,s.min,s.max),n.Def.name+" · ×2 для "+s.title);
        }
        var g=GunGraph.Basic(K.Ball,false);
        var fire=g.Find(2);
        var copies=g.Add(K.Multiply,0,0);
        var blast=g.Add(K.Blast,0,0);
        blast.links[0]=fire.id;
        int radius=blast.Def.settings[0].input,force=blast.Def.settings[1].input;
        fire.links[2]=copies.id;
        var before=Compile(g);
        blast.Link(radius,copies.Wire(1));
        var both=Compile(g);
        Check(g.Weight==7 && both.count==2 && both.power==32 && both.seconds>before.seconds &&
            Value(before,blast)==4 && Value(both,blast)==8 && both.baked.ContainsKey(fire.id),
            "одна карта для полных копий и радиуса");
        blast.Link(force,copies.Wire(1));
        blast.operations[force]=Op.Add;
        var fork=Compile(g);
        Check(Value(fork,blast)==8 && Value(fork,blast,1)==202,"разные операции одного выхода");
        var arithmetic=g.Add(K.Arithmetic,0,0);arithmetic.value=2;
        arithmetic.links[0]=arithmetic.links[1]=copies.Wire(1);
        blast.Link(radius,arithmetic.id);
        Check(Value(Compile(g),blast)==4,"арифметика получает два исходных коэффициента");
        g.Remove(arithmetic);blast.Link(radius,copies.Wire(1));
        fire.links[2]=0;
        copies.value=3;
        var only=Compile(g);
        Check(only.count==1 && Value(only,blast)==10 && Value(both,blast)==8,"только радиус, ограничение и снимок");
        var scalar=g.Add(K.Number,0,0);scalar.value=2;
        blast.Link(radius,scalar.id);
        foreach(var (op,expected) in new[]{(Op.Auto,2),(Op.Set,2),(Op.Add,6),(Op.Subtract,2),
            (Op.Multiply,8),(Op.Divide,2),(Op.Min,2),(Op.Max,4)})
        {
            blast.operations[radius]=op;
            Check(Value(Compile(g),blast)==expected,"операция "+op);
        }
        blast.operations[radius]=Op.Divide;scalar.value=0;
        Check(Value(Compile(g),blast)==1,"деление на ноль и нижний предел");
        scalar.value=15;scalar.interval=1;blast.operations[radius]=Op.Multiply;
        Check(Value(Compile(g),blast)==6,"дробный коэффициент до округления");
        var speed=g.Add(K.Speed,0,0);speed.value=3;
        copies.links[0]=speed.id;fire.links[2]=copies.id;
        blast.Link(radius,copies.Wire(1));
        copies.Link(1,speed.Wire(1));
        var chained=Compile(g);
        Check(chained.count==3 && chained.speed==480 && Value(chained,blast)==10,"характеристика питает оператор");
        g.Remove(copies);
        Check(fire.links[2]==speed.id && blast.links[radius]==0 && blast.links[force]==0 &&
            blast.operations[force]==Op.Auto && Compile(g).count==1 && Value(fork,blast,1)==202,
            "снятие карты замыкает только группу и не меняет готовый снимок");
        var split=g.Add(K.Divide,0,0);split.value=4;
        fire.links[2]=split.id;blast.Link(radius,split.Wire(1));blast.value=8;
        var divided=Compile(g);
        Check(divided.count==4 && divided.power==8 && Value(divided,blast)==2,"делитель и распределение силы");
        var queue=g.Add(K.Queue,0,0);queue.links[0]=1;fire.links[0]=queue.id;
        queue.Link(queue.Def.settings[0].input,speed.Wire(1));
        var timed=Compile(g);
        Check(timed.ticks==3 && timed.maxShots==12,"число тактов быстрой очереди");
        split.Link(1,queue.Wire(1));
        var varying=Compile(g);
        Check(varying.variable && !varying.baked.ContainsKey(fire.id) && varying.maxShots==9 &&
            varying.highPower>=16,"резерв переменного делителя и силы");
        queue.Link(queue.Def.settings[0].input,0);queue.value=12;
        Check(BarrelProgram.Compile(g,gun.materials,out _)?.Contains("128")==true,"лимит спуска с переменным делителем");
        split.Link(1,g.Add(K.Probe,0,0).id);
        Check(g.Validate()?.Contains("касание")==true,"датчик будущего касания через оператор");
        split.Link(1,split.Wire(1));
        Check(g.Validate()?.Contains("замкнутая")==true,"цикл числовых выходов");
        Debug.Log($"Параметры РО · {parameters} входов · {outputs} карт с выходом настройки");
    }

    static void SharedGroups(NodeWeapon gun)
    {
        var kinds=new System.Collections.Generic.HashSet<GunGraph.Port>();
        int outputs=0;
        foreach(var entry in GunGraph.Catalog)
        {
            var node=new GunGraph().Add(entry.Key,0,0);
            for(int j=0;j<node.Def.outputs.Length;j++)
            {
                var port=node.Def.outputs[j];
                Check(node.Output(node.Wire(j))==port,"адрес выхода "+node.Def.name);
                if(port is GunGraph.Port.None or GunGraph.Port.Signal)continue;
                Check(GunGraph.Shared(port),"общий выход "+node.Def.name);
                kinds.Add(port);outputs++;
            }
        }
        Check(kinds.Count==Enum.GetValues(typeof(P)).Length-2 && !GunGraph.Shared(P.Signal),"типы общих выходов");
        var guided=GunGraph.Basic(K.Ball,false);
        var compress=guided.Add(K.Compress,0,0);compress.links[0]=2;
        var guide=guided.Add(K.GuideBody,0,0);guide.links[0]=compress.id;
        var fallback=guided.Add(K.Blast,0,0);fallback.links[0]=guide.id;fallback.links[2]=guide.Wire(1);
        Check(guided.Validate()!=null,"самонаведению требуется тело");
        guide.Link(1,compress.Wire(2));
        Check(guided.Validate()!=null,"центр сжатия не подходит ко входу тела");
        guide.Link(1,compress.Wire(3));
        Check(guide.Def.inputs[1]==P.Body && guided.Validate()==null,
            "самонаведение по телу и взрыв в точке при отсутствии цели");
        BarrelProgram Compile(GunGraph g)
        {
            string error=BarrelProgram.Compile(g,gun.materials,out var p);Check(error==null,error);return p;
        }
        var merged=GunGraph.Basic();
        var fuse=merged.Add(K.Fuse,0,0);
        fuse.links[0]=merged.Find(2).links[2];
        merged.Find(2).links[2]=fuse.id;
        var bullet=Compile(merged).baked[2][0];
        Check(Mathf.Approximately(bullet.damage,100) && Mathf.Approximately(bullet.power,32),
            "слияние дроби возвращает энергию цельной пули");
        var g=GunGraph.Basic(K.Cross,false);
        var trail=g.Add(K.Trail,0,0);trail.links[1]=g.Add(K.Water,0,0).id;trail.links[2]=3;
        var divide=g.Add(K.Divide,0,0);divide.links[0]=trail.id;divide.value=4;
        var split=g.Add(K.Split,0,0);split.links[0]=divide.id;
        var boost=g.Add(K.Power,0,0);boost.links[0]=split.id;
        var join=g.Add(K.Join,0,0);join.links[0]=boost.id;join.links[1]=split.id;
        var all=g.Add(K.Join,0,0);all.links[0]=join.id;all.links[1]=split.Wire(1);
        var fire=g.Find(2);fire.links[2]=all.id;
        var group=Compile(g).baked[2];
        Check(group.Count==6 && group[0].power==16 && group[1].power==16 &&
            group[2].power==8 && group[3].power==8 && group[4].power==8 && group[5].power==8,
            "усиление одной копии выхода А не меняет ни сам А, ни Б");
        Check(group.TrueForAll(p=>p.trails[0].shape==p.Shape && p.trails[0].amount==.25f) &&
            group[0].trails!=group[2].trails,"общая геометрия, раздельные дозы следа");
        var pair=g.Add(K.Both,0,0);pair.links[0]=1;fire.links[0]=pair.id;
        var launch=g.Add(K.Launch,0,0);launch.links[0]=pair.Wire(1);launch.links[1]=3;launch.links[2]=all.id;
        Check(BarrelProgram.Compile(g,gun.materials,out _)?.Contains("Вещество")==true,"вторичный выстрел без вещества");
        launch.links[3]=fire.links[3];
        var plan=Compile(g);
        Check(plan.maxShots==12 && plan.baked[2][0].Shape==plan.baked[launch.id][0].Shape &&
            plan.baked[2][0].fire!=plan.baked[launch.id][0].fire,"два запуска общей группы");
        var queue=g.Add(K.Queue,0,0);queue.links[0]=1;queue.value=10;pair.links[0]=queue.id;
        Check(Compile(g).maxShots==120,"общая группа учитывается в каждом запуске серии");
        queue.value=11;
        Check(BarrelProgram.Compile(g,gun.materials,out _)?.Contains("128")==true,"132 снаряда сверх лимита");
        queue.value=10;g.Find(3).value=5;
        Check(BarrelProgram.Compile(g,gun.materials,out _)?.Contains("2048")==true,"суммарный предел участков");
        queue.value=2;
        var step=g.Add(K.Remember,0,0);step.links[0]=fire.id;step.links[1]=divide.Wire(1);
        var other=g.Add(K.Remember,0,0);other.links[0]=launch.id;other.links[1]=step.Wire(1);
        Check(g.Validate()?.Contains("ещё нет данных")==true,"результат другой ветви недоступен");
        other.links[1]=divide.Wire(1);other.links[0]=step.links[0];
        Check(g.Validate()?.Contains("Обе ветви")==true,"явная развилка команд");
        g.Remove(step);g.Remove(other);
        var probe=g.Add(K.Probe,0,0);g.Find(3).links[0]=probe.id;
        var blast=g.Add(K.Blast,0,0);blast.links[0]=fire.id;blast.links[1]=3;
        Check(g.Validate()?.Contains("касание")==true,"общая фигура не получает данные будущего контакта");
        g.Find(3).links[0]=0;
        var shift=g.Add(K.Shift,0,0);shift.links[0]=3;fire.links[1]=launch.links[1]=blast.links[1]=shift.id;
        shift.links[0]=shift.id;
        Check(g.Validate()?.Contains("замкнутая")==true,"цикл общей формы");
        g.Remove(shift);
        Check(fire.links[1]==0 && launch.links[1]==0 && blast.links[1]==0 && trail.links[2]==3,
            "снятие общей формы очищает только её связи");
        var recipe=GunGraph.Basic(K.Cross,false);
        var timer=recipe.Add(K.Timer,0,0);timer.links[0]=recipe.Find(2).Wire(1);
        var store=recipe.Add(K.StoreShape,0,0);store.links[0]=timer.id;store.links[1]=timer.Wire(3);
        var effect=recipe.Add(K.Blast,0,0);effect.links[0]=store.id;effect.links[1]=3;
        float price=Compile(recipe).seconds;
        effect.links[1]=store.Wire(1);
        Check(Mathf.Approximately(price,Compile(recipe).seconds),"цена формы через таймер и память");
        recipe.Remove(effect);
        var child=recipe.Add(K.Launch,0,0);child.links[0]=store.id;child.links[1]=store.Wire(1);child.links[3]=recipe.Find(2).links[3];
        var nine=recipe.Add(K.Multiply,0,0);nine.value=9;child.links[2]=nine.id;
        Check(Compile(recipe).maxShots==10,"резерв известного сечения у девяти дочерних выстрелов");
        Debug.Log($"Общие выходы РО · {GunGraph.Catalog.Count} карт, {outputs} выходов, {kinds.Count} типов данных · разделение и повторное объединение");
    }

    static void Modifiers(NodeWeapon gun)
    {
        BarrelProgram Compile(GunGraph g)
        {
            string error=BarrelProgram.Compile(g,gun.materials,out var p);
            Check(error==null,error);
            return p;
        }
        BarrelProgram One(K kind)
        {
            var g=GunGraph.Basic(K.Ball,false);
            g.Find(2).links[2]=g.Add(kind,0,0).id;
            return Compile(g);
        }
        var plain=Compile(GunGraph.Basic(K.Ball,false));
        var damage=One(K.Damage);
        var pierce=One(K.Penetration);
        var power=One(K.Power);
        Check(damage.seconds-plain.seconds>=.039f && damage.seconds<power.seconds &&
            pierce.graph.Weight<power.graph.Weight && pierce.seconds<power.seconds &&
            pierce.power==power.power,"цена специализированных усилений");
        Check(plain.baked[2][0].gravity==8 && One(K.Gravity).baked[2][0].gravity==24,"тяжесть при установке");
        var graph=GunGraph.Basic(K.Ball,false);
        var fire=graph.Find(2);
        var first=graph.Add(K.Gravity,0,0);
        var second=graph.Add(K.Gravity,0,0);
        first.value=-12;second.links[0]=first.id;fire.links[2]=second.id;
        var plan=Compile(graph);
        Check(plan.overrides.Count==1 && plan.overrides.ContainsKey(first.id) &&
            plan.baked[2][0].gravity==second.value,"пометка заменённого ускорения");
        var a=graph.Add(K.Sine,0,0);a.links[0]=second.id;
        var b=graph.Add(K.Spiral,0,0);b.links[0]=a.id;fire.links[2]=b.id;
        Check(Compile(graph).overrides.ContainsKey(a.id),"общий параметр колебаний и спирали");
        graph.Remove(b);graph.Remove(a);
        var split=graph.Add(K.Split,0,0);split.links[0]=graph.Add(K.Divide,0,0).id;
        first.links[0]=split.id;second.links[0]=split.Wire(1);
        var join=graph.Add(K.Join,0,0);join.links[0]=first.id;join.links[1]=second.id;
        fire.links[2]=join.id;
        Check(Compile(graph).overrides.Count==0,"разные ветви не замещают друг друга");
        first.links[0]=0;split.links[0]=first.id;
        join.links[0]=split.id;join.links[1]=split.Wire(1);
        second.links[0]=join.id;fire.links[2]=second.id;
        Check(Compile(graph).overrides.ContainsKey(first.id),"замена после слияния с пустой ветвью А");
        var scale=graph.Add(K.Scale,0,0);scale.links[0]=3;
        var turn=graph.Add(K.Rotate,0,0);turn.links[0]=scale.id;
        fire.links[1]=turn.id;
        graph.Remove(scale);
        Check(turn.links[0]==3 && Compile(graph).Shape.Volume==1,"снятие масштаба сохраняет форму");
        graph.Remove(join);
        Check(second.links[0]==0,"нельзя произвольно выбирать вход объединения");
    }

    static void Geometry(MaterialLibrary lib,MaterialRegistry reg)
    {
        var gun=new NodeWeapon(lib,reg);
        var w=new VoxelWorld(64,32,32);
        var ops=new CellOperations(w){previewOnly=true};
        ops.SetKinds(reg.kind);
        var fp=new FreeParticles(w,ops,reg,1024);fp.SetLibrary(lib);
        var shots=new Projectiles(w,reg,fp,ops,lib);
        byte wood=gun.ids[K.Wood],stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        int At(int x,int y=16,int z=16)=>w.Idx(x,y,z);
        var center=new Vector3(12.5f,16.5f,16.5f);
        var target=center+Vector3.right*8;
        BarrelProgram Compile(GunGraph g)
        {
            string e=BarrelProgram.Compile(g,gun.materials,out var p);Check(e==null,e);return p;
        }
        void Clear()
        {
            shots.Clear();fp.Clear();fp.SetLibrary(lib);
            for(int i=0;i<w.Length;i++)if(w.g[i]!=0)ops.Clear(i);
        }
        void Wall(byte id,int depth=1)
        {
            for(int x=17;x<17+depth;x++)for(int y=8;y<=24;y++)for(int z=8;z<=24;z++)ops.Create(At(x,y,z),id);
        }
        void Fire(BarrelProgram plan)
        {
            shots.LaunchGraph(gun,plan,center,target);
            shots.Step(.05f);
        }
        void SharedActions(BarrelProgram cross,BarrelProgram cube)
        {
            // Сравниваем каждую клетку стены с ожидаемым рисунком, без вызова
            // методов геометрии из проверяемого кода.
            void Pattern(Func<int,int,bool> removed)
            {
                for(int y=-8;y<=8;y++)for(int z=-8;z<=8;z++)
                    Check((w.g[At(17,16+y,16+z)]==0)==removed(y,z),$"рисунок взрыва ({y}, {z})");
            }
            var g=GunGraph.Basic(K.Cross,false);
            var fire=g.Find(2);
            var shift=g.Add(K.Move,0,0);shift.value=5;shift.links[0]=g.Find(1).Wire(1);shift.links[1]=g.Find(1).Wire(2);
            var roll=g.Add(K.Rotate,0,0);roll.links[0]=3;
            var inside=g.Add(K.Inside,0,0);
            var count=g.Add(K.Count,0,0);
            var woodOnly=g.Add(K.Filter,0,0);woodOnly.links[0]=g.Add(K.Wood,0,0).id;
            var mask=g.Add(K.Combine,0,0);mask.links[0]=inside.id;mask.links[1]=woodOnly.id;
            for(int i=0;i<24;i++)
            {
                int previous=mask.id;
                mask=g.Add(K.Combine,0,0);mask.links[0]=mask.links[1]=previous;
            }
            var before=g.Add(K.Remember,0,0);before.value=1;before.links[0]=fire.id;before.links[1]=count.id;
            var blast=g.Add(K.Blast,0,0);blast.links[0]=before.id;blast.values[2]=0;
            var after=g.Add(K.Remember,0,0);after.value=2;after.links[0]=blast.id;after.links[1]=count.id;
            var radius=g.Add(K.Remember,0,0);radius.value=3;radius.links[0]=after.id;radius.links[1]=blast.Wire(2);
            fire.links[2]=g.Add(K.Radius,0,0).id;
            void Use(int wire)=>fire.links[1]=count.links[0]=inside.links[0]=blast.links[1]=wire;
            Use(roll.id);
            count.links[1]=inside.links[1]=blast.links[2]=shift.id;
            count.links[2]=blast.links[3]=mask.id;
            Wall(wood);
            ops.Transform(At(17,17,17),stone);
            Fire(Compile(g));
            Check(shots.GraphBlasts==1 && gun.bank.numbers[1]==8 && gun.bank.numbers[2]==0 &&
                gun.bank.numbers[3]==6,"общая форма, вложенный отбор и повторное измерение после взрыва");
            int holes=0;
            for(int y=-8;y<=8;y++)for(int z=-8;z<=8;z++)
            {
                bool hole=w.g[At(17,16+y,16+z)]==0;
                if(hole)holes++;
                if(Math.Abs(y)==Math.Abs(z) && Math.Abs(y)<=1 && (y!=1 || z!=1))Check(hole,"диагональ креста");
                if(Math.Abs(y)>2 || Math.Abs(z)>2)Check(!hole,"предел повёрнутого креста");
            }
            Check(holes==8,"девять клеток повёрнутого креста за вычетом камня");
            Check(w.g[At(17,17,17)]==stone,"камень вне отбора");
            var push=g.Add(K.Push,0,0);push.links[0]=radius.id;push.links[2]=blast.Wire(1);push.values[3]=1;
            var fromMuzzle=g.Add(K.Direction,0,0);fromMuzzle.links[0]=g.Find(1).Wire(1);fromMuzzle.links[1]=push.Wire(1);
            var offset=g.Add(K.Remember,0,0);offset.value=4;offset.links[0]=push.id;offset.links[1]=fromMuzzle.Wire(1);
            var reach=g.Add(K.Remember,0,0);reach.value=5;reach.links[0]=offset.id;reach.links[1]=push.Wire(2);
            Clear();Wall(wood);
            var read=g.Add(K.FromPrint,0,0);read.value=2;read.links[0]=3;
            Use(read.id);
            var program=Compile(g);
            gun.bank.shapes[2]=cross.Shape;
            shots.LaunchGraph(gun,program,center,target);
            gun.bank.shapes[2]=cube.Shape;
            shots.Step(.05f);
            Pattern((y,z)=>y*z==0 && Math.Abs(y+z)<=2);
            Check(gun.bank.numbers[1]==9,"форма летящего снаряда переживает перезапись памяти");
            Check(!gun.bank.numbers.ContainsKey(4),"поле ещё действует");
            shots.Step(.02f);
            Check(Mathf.Abs(gun.bank.numbers[4]-5)<.001f && Mathf.Abs(gun.bank.numbers[5]-7.5f)<.001f,
                "центр взрыва передан полю, после его завершения доступны центр и радиус с усилением");
            gun.bank.numbers.Remove(4);gun.bank.numbers.Remove(5);
            Clear();Wall(wood);
            Fire(program);
            Pattern((y,z)=>Math.Abs(y)<=2 && Math.Abs(z)<=2);
            Check(gun.bank.numbers[1]==25,"следующий запуск читает обновлённый куб");
            gun.bank.shapes.Remove(2);
            Clear();
            var scan=GunGraph.Basic(K.Cube,false);scan.Find(3).value=4;
            var boundary=scan.Add(K.Inside,0,0);boundary.value=1;boundary.links[0]=3;
            var sample=scan.Add(K.Scan,0,0);sample.links[0]=3;sample.links[2]=boundary.id;
            var imprint=scan.Add(K.StoreShape,0,0);imprint.links[0]=2;imprint.links[1]=sample.id;
            Wall(wood);Fire(Compile(scan));
            Check(gun.bank.shapes[1].Volume==12,"сканирование границы чётного куба на плоскости");
            gun.bank.shapes.Remove(1);Clear();
            var events=GunGraph.Basic(K.Cross,false);
            events.Find(2).links[2]=events.Add(K.Size,0,0).id;
            var path=events.Add(K.Distance,0,0);path.value=2;path.links[0]=events.Find(2).Wire(1);
            var store=events.Add(K.StoreShape,0,0);store.links[0]=path.id;store.links[1]=path.Wire(4);
            var second=events.Add(K.StoreShape,0,0);second.value=2;second.links[0]=store.id;second.links[1]=store.Wire(1);
            var timer=events.Add(K.Timer,0,0);timer.value=1;timer.links[0]=path.links[0];
            var third=events.Add(K.StoreShape,0,0);third.value=3;third.links[0]=timer.id;third.links[1]=timer.Wire(3);
            Fire(Compile(events));
            var shapes=gun.bank.shapes;
            Check(shapes[1].Volume==72 && shapes[1]==shapes[2] && shapes[1]==shapes[3],
                "таймер, расстояние и запись получают один увеличенный крест");
            Clear();
            var emit=GunGraph.Basic(K.Ball,false);
            var both=emit.Add(K.Both,0,0);both.links[0]=2;
            var water=emit.Add(K.Water,0,0);var fill=emit.Add(K.Fill,0,0);
            for(int i=0;i<2;i++)
            {
                var drop=emit.Add(K.Emit,0,0);drop.links[0]=both.Wire(i);
                drop.links[1]=water.id;drop.links[2]=fill.id;
                var record=emit.Add(K.Remember,0,0);record.value=4;record.values[2]=1;
                record.links[0]=drop.id;record.links[1]=drop.Wire(1);
                var copy=emit.Add(K.Remember,0,0);copy.value=5;copy.links[0]=record.id;copy.links[1]=record.Wire(1);
            }
            Wall(wood);Fire(Compile(emit));
            Check(fp.count==8 && gun.bank.numbers[4]==8 && gun.bank.numbers[5]==8,"одна раскладка и один материал в двух ветвях");
            for(int i=0;i<fp.count;i++)Check(fp.GraphMaterial(i)==gun.ids[K.Water],"вода в каждой капле");
            for(int i=1;i<=5;i++){gun.bank.shapes.Remove(i);gun.bank.numbers.Remove(i);}
            Clear();
            var material=GunGraph.Basic(K.Ball,false);
            var choice=material.Add(K.ChooseMatter,0,0);
            choice.links[0]=material.Add(K.Recall,0,0).Wire(1);
            choice.links[1]=material.Add(K.Dirt,0,0).id;choice.links[2]=material.Add(K.Water,0,0).id;
            material.Find(2).links[3]=choice.id;
            var distance=material.Add(K.Distance,0,0);distance.value=2;distance.links[0]=material.Find(2).Wire(1);
            var release=material.Add(K.Emit,0,0);release.links[0]=distance.id;release.links[1]=choice.id;
            var plan=Compile(material);
            float waterDensity=reg.dens[gun.ids[K.Water]],earthDensity=reg.dens[gun.ids[K.Dirt]];
            Check(plan.lowMass==Mathf.Min(waterDensity,earthDensity) && plan.highMass==Mathf.Max(waterDensity,earthDensity),
                "прогноз массы по обеим ветвям выбора вещества");
            shots.LaunchGraph(gun,plan,center,target);gun.bank.numbers[0]=1;shots.Step(.03f);
            Check(fp.count==4 && fp.GraphMaterial(0)==gun.ids[K.Water],"выбранное при запуске вещество в событии пути");
            Clear();Fire(plan);
            Check(fp.count==4 && fp.GraphMaterial(0)==gun.ids[K.Dirt],"новое вещество в следующем выстреле");
            gun.bank.numbers.Remove(0);Clear();
            Debug.Log($"Общие выходы РО · {g.nodes.Count} карт, 25 уровней фильтра · 8, 9 и 25 клеток стены · 72 клетки в полёте · 8 капель");
        }
        void WallGrowth()
        {
            void Generation(){shots.Step(.05f);shots.Step(.05f);}
            var g=GunGraph.Basic(K.Ball,false);
            var grow=g.Add(K.Grow,0,0);
            grow.value=1;
            grow.links[0]=2;grow.links[1]=3;grow.links[2]=g.Add(K.Wood,0,0).id;
            var record=g.Add(K.Remember,0,0);record.value=7;
            record.links[0]=grow.id;record.links[1]=grow.Wire(1);
            Wall(stone);Fire(Compile(g));
            Check(w.g[At(16)]==0,"рост ждёт первое поколение");
            Generation();
            Check(w.g[At(16)]==wood && w.g[At(17)]==stone && gun.bank.numbers.TryGetValue(7,out var created) && created==1,
                "рост одной клетки на внешней грани стены");
            Clear();Wall(stone);
            grow.links[1]=g.Add(K.Cube,0,0).id;grow.value=2;
            Fire(Compile(g));Generation();Generation();
            Check(gun.bank.numbers[7]==6 && w.g[At(15)]==wood && w.g[At(16,17)]==wood &&
                w.g[At(17)]==stone && w.g[At(14)]==0,"два поколения и неизменная стена");
            Clear();Wall(stone);
            grow.links[4]=g.Find(1).Wire(1);grow.value=1;
            Fire(Compile(g));Generation();
            Check(w.g[At(12)]==wood && w.g[At(16)]==0,"заданный центр роста имеет приоритет");
            Clear();Wall(stone);
            grow.links[4]=0;grow.links[1]=g.Add(K.Cross,0,0).id;grow.value=4;
            Fire(Compile(g));Generation();Generation();Generation();Generation();
            Check(gun.bank.numbers[7]==9 && w.g[At(16,18)]==wood && w.g[At(17,18)]==stone,
                "рост плоского креста вдоль стены до исчерпания свободных клеток");
            Clear();Wall(stone);
            var filter=g.Add(K.Filter,0,0);filter.interval=stone;
            grow.links[1]=3;grow.links[3]=filter.id;grow.value=1;
            Fire(Compile(g));Generation();
            Check(gun.bank.numbers[7]==1 && w.g[At(16)]==wood,"сосед по фильтру на грани стены");
            Clear();Wall(wood);
            Fire(Compile(g));Generation();
            Check(gun.bank.numbers[7]==0 && w.g[At(16)]==0,"фильтр не допускает другое основание");
            gun.bank.numbers.Remove(7);Clear();
        }
        void AlternatingShots()
        {
            var lab=gun.OpenSandbox(i=>gun.barrels[i].graph);
            var g=GunGraph.Basic(K.Ball,false);
            var delay=g.Add(K.Delay,0,0);delay.links[0]=1;
            var alt=g.Add(K.Alternate,0,0);alt.links[0]=delay.id;
            g.Find(2).links[0]=alt.id;
            var other=g.Add(K.Launch,0,0);other.links[0]=alt.Wire(1);other.links[1]=3;other.links[3]=g.Find(2).links[3];
            other.links[2]=g.Add(K.Power,0,0).id;
            g.Remove(delay);
            Check(alt.links[0]==1 && lab.Apply(0,g)==null,"снятие задержки не обрывает спуск");
            float Pull(NodeWeapon source)
            {
                float power=0;
                source.discharged=(_,_,round,_)=>power=round.power;
                source.launch=p=>shots.LaunchGraph(source,p,center,target);
                Check(source.Pull() && source.Reload(),"спуск с перезарядкой");
                source.Step(10);Clear();
                return power;
            }
            Check(Pull(lab)==32,"чередование начинается с А");
            var replay=lab.Preview(0,null,true);
            Check(Pull(replay)==64 && Pull(lab)==64 && Pull(lab)==32,"А-Б-А через R и независимый повтор Б");
            Check(lab.Apply(0,g)==null && Pull(lab)==32,"после замены схемы снова А");
            alt.value=0;
            var queue=g.Add(K.Queue,0,0);queue.links[0]=1;queue.value=2;alt.links[0]=queue.id;
            Check(lab.Apply(0,g)==null && Pull(lab)==64 && Pull(lab)==64,"сброс по спуску и два такта А-Б");
            g.Remove(alt);
            Check(g.Find(2).links[0]==0 && other.links[0]==0,"снятие развилки не дублирует сигнал");
            var invalid=GunGraph.Basic(K.Ball,false);
            var move=invalid.Add(K.Move,0,0);move.value=100;
            invalid.Find(2).links[5]=move.id;
            Check(lab.Apply(0,invalid)==null && Pull(lab)==0 && lab.lastIssue?.Contains("старт")==true,
                "причина сорванного запуска доступна в бою");
            Check(lab.Apply(0,GunGraph.Basic())==null && lab.lastIssue==null,"сброс предупреждения при замене схемы");
        }
        void SharedSeries()
        {
            var g=GunGraph.Basic(K.Cross,false);
            var queue=g.Add(K.Queue,0,0);queue.links[0]=1;queue.value=10;
            var both=g.Add(K.Both,0,0);both.links[0]=queue.id;
            var factor=g.Add(K.Multiply,0,0);factor.value=6;
            var launch=g.Add(K.Launch,0,0);
            foreach(var fire in new[]{g.Find(2),launch})
            {
                fire.links[0]=both.Wire(fire==launch?1:0);fire.links[1]=3;fire.links[2]=factor.id;fire.links[3]=g.Find(2).links[3];
                var path=g.Add(K.Distance,0,0);path.value=2;path.links[0]=fire.Wire(1);
                var tally=g.Add(K.Counter,0,0);tally.links[0]=path.id;tally.value=6;tally.values[3]=200;
            }
            shots.LaunchGraph(gun,Compile(g),center,target);
            gun.Step(1);
            Check(shots.GraphCount==120,"10 тактов по два запуска шести крестов");
            shots.Step(.02f);
            Check(gun.bank.numbers[6]==120,"отдельное событие пути у каждой из 120 траекторий");
            gun.bank.numbers.Remove(6);Clear();
            foreach(var n in g.nodes)if(n.kind==K.Distance)n.interval=6;
            Check(BarrelProgram.Compile(g,gun.materials,out _)?.Contains("1024")==true,"суммарный предел событий общей группы");
            Debug.Log("Общие выходы РО · выпущено 120 снарядов, получено 120 событий пути");
        }
        try
        {
            var cross=Compile(GunGraph.Basic(K.Cross,false));
            var cube=Compile(GunGraph.Basic(K.Cube,false));
            foreach(var rotation in new[]{Quaternion.Euler(0,0,45),Quaternion.Euler(23,37,51),Quaternion.Euler(90,0,0)})
            {
                var mask=new GraphShape.Mask(cube.Shape,rotation);
                Check(mask.offsets.Count==125 && new System.Collections.Generic.HashSet<Vector3Int>(mask.offsets).Count==125 &&
                    mask.offsets.TrueForAll(p=>mask.Accept(p,0) && !mask.Accept(p,2)),"объём куба и совпадение фильтра после поворота");
            }
            var plate=GunGraph.Basic(K.Block,false);
            plate.Find(3).value=plate.Find(3).interval=7;plate.Find(3).values[2]=1;
            var flat=Compile(plate).Shape;
            foreach(int angle in new[]{15,30,45,60,90})
            {
                var mask=new GraphShape.Mask(flat,Quaternion.AngleAxis(angle,Vector3.forward));
                Check(mask.offsets.Count==49 && mask.offsets.TrueForAll(p=>p.z==0),"плоский отпечаток 7×7 после поворота");
            }
            WallGrowth();
            AlternatingShots();
            SharedActions(cross,cube);
            SharedSeries();
            var ring=Compile(GunGraph.Basic(K.Ring,false));
            Check(cross.seconds<cube.seconds && cross.power==cube.power,"цена охвата");
            ops.Create(At(17,16,18),wood);
            Fire(cross);
            Check(shots.GraphContacts==1 && w.g[At(17,16,18)]==0,"боковой луч");
            Clear();
            ops.Create(At(17),stone);
            Fire(ring);Check(shots.GraphContacts==0 && w.g[At(17)]==stone,"столб в просвете");
            Clear();Wall(wood);
            Fire(ring);Check(w.g[At(17)]==wood && w.g[At(17,16,19)]==0,"кольцо в стене");
            Clear();Wall(wood);
            Fire(cube);Check(w.g[At(17,18,18)]==0 && w.g[At(17,16,19)]==wood,"угол куба");
            Clear();Wall(wood);
            Fire(cross);Check(w.g[At(17,18,18)]==wood && w.g[At(17,16,18)]==0,"крест на тонкой стене");
            Clear();Wall(wood,2);
            shots.LaunchGraph(gun,cross,center,target+Vector3.forward*8);
            shots.Step(.05f);
            Check(w.g[At(17,16,21)]==0 && w.g[At(17,16,16)]==wood && w.g[At(17,18,18)]==wood,
                "косой удар сохраняет ось полёта");
            Clear();Wall(wood);
            var turn=GunGraph.Basic(K.Cross,false);
            var rotate=turn.Add(K.Rotate,0,0);rotate.links[0]=3;turn.Find(2).links[1]=rotate.id;
            Fire(Compile(turn));Check(w.g[At(17,17,17)]==0 && w.g[At(17,16,19)]==wood,"поворот креста");
            Clear();Wall(wood,6);
            Fire(cross);shots.Step(.05f);
            Check(w.g[At(20)]==0 && w.g[At(21)]==wood,"4 слоя дерева");
            Clear();Wall(stone,3);Fire(cross);
            Check(w.g[At(17)]==0 && w.g[At(18)]==stone && fp.dmg[At(18)]==Mathf.CeilToInt(7/25f*255),"остаток 7");
            Clear();Wall(fp.hull,2);
            for(int i=0;i<5;i++)Fire(cross);
            Check(w.g[At(17)]==fp.hull && fp.dmg[At(17)]==0,"порог оболочки");
            Clear();Wall(stone,3);
            var g=GunGraph.Basic(K.Cross,false);
            var boom=g.Add(K.Blast,0,0);boom.links[0]=2;
            shots.LaunchGraph(gun,Compile(g),center,target);boom.links[0]=0;
            shots.Step(.05f);Check(shots.GraphBlasts==1 && shots.GraphContacts==1,"взрыв до пересборки");
            Clear();Wall(stone,2);Fire(Compile(g));Check(shots.GraphBlasts==0 && fp.dmg[At(18)]>0,"отключение взрыва");
            Clear();Wall(stone,3);
            var both=g.Add(K.Both,0,0);both.links[0]=2;
            boom.links[0]=-both.id;g.Add(K.Direct,0,0).links[0]=both.id;
            Fire(Compile(g));Check(shots.GraphBlasts==1,"явная развилка");
            Clear();
            var wet=GunGraph.Basic(K.Cross,false);
            wet.Find(2).links[3]=wet.Add(K.Water,0,0).id;
            ops.Create(At(17,16,18),gun.ids[K.FireMatter]);
            Fire(Compile(wet));
            Check(w.g[At(17,16,18)]==gun.ids[K.Steam] && shots.GraphContacts==0,"вода и огонь на боковом луче");
            Clear();Wall(stone,1);
            var memory=GunGraph.Basic(K.Cross,false);
            var write=memory.Add(K.Remember,0,0);
            write.links[0]=2;write.links[1]=memory.Add(K.Probe,0,0).id;
            shots.LaunchGraph(gun,Compile(memory),center,target);
            Check(gun.memory==0,"память до касания");
            shots.Step(.05f);
            Check(gun.memory==stone && w.g[At(17)]==0,"память до разрушения и стандартный удар");
            Clear();Wall(wood,2);
            var conditional=GunGraph.Basic(K.Ball,false);
            var test=conditional.Add(K.If,0,0);test.links[0]=2;
            var compare=conditional.Add(K.Greater,0,0);test.links[1]=compare.id;
            compare.links[0]=conditional.Add(K.Recall,0,0).id;
            var zero=conditional.Add(K.Number,0,0);zero.value=0;compare.links[1]=zero.id;
            var later=conditional.Add(K.Delay,0,0);later.links[0]=test.id;
            conditional.Add(K.Blast,0,0).links[0]=later.id;
            conditional.Add(K.Direct,0,0).links[0]=-test.id;
            Fire(Compile(conditional));
            Check(w.g[At(17)]==wood && shots.GraphBlasts==0,"ожидание взрыва");
            for(int i=0;i<8;i++)shots.Step(.05f);
            Check(shots.GraphBlasts==1 && w.g[At(17)]==0,"отложенное действие по условию");
            Clear();Wall(wood,1);
            var emit=GunGraph.Basic(K.Ball,false);
            var outflow=emit.Add(K.Emit,0,0);
            outflow.links[0]=2;outflow.links[1]=emit.Add(K.Water,0,0).id;
            outflow.links[2]=emit.Add(K.Fill,0,0).id;
            var filter=emit.Add(K.Filter,0,0);outflow.links[3]=filter.id;
            var material=emit.Add(K.Dirt,0,0);filter.links[0]=material.id;
            Fire(Compile(emit));
            Check(fp.count==0 && w.g[At(17)]==wood,"фильтр выпуска");
            material.kind=K.Wood;
            Fire(Compile(emit));
            Check(fp.count==4 && w.g[At(17)]==wood,"россыпь воды при контакте");
            var push=GunGraph.Basic(K.Ball,false);
            push.Add(K.Push,0,0).links[0]=2;
            var before=fp.Position(1);
            Fire(Compile(push));
            Check(fp.Velocity(1).magnitude>2 && fp.Position(1)==before,"импульс поля");
            var trail=GunGraph.Basic();
            trail.Find(4).value=4;
            var acid=trail.Add(K.Trail,0,0);
            acid.links[1]=trail.Add(K.Acid,0,0).id;
            trail.Find(4).links[0]=acid.id;
            var pre=Compile(trail);
            trail.Find(4).links[0]=0;
            acid.links[0]=5;trail.Find(2).links[2]=acid.id;
            var post=Compile(trail);
            Check(pre.trails[0].amount==.25f && post.trails[0].amount==1 && pre.seconds<post.seconds,"след до и после деления");
            var multiply=trail.Add(K.Multiply,0,0);
            multiply.links[0]=acid.id;trail.Find(2).links[2]=multiply.id;
            var copies=Compile(trail);
            Check(copies.count==8 && copies.power==post.power && copies.seconds>post.seconds &&
                copies.Axis(2,Vector3.forward)==post.Axis(1,Vector3.forward) &&
                copies.Axis(3,Vector3.forward)==post.Axis(1,Vector3.forward),"умножение после разброса");
            Clear();
            var dual=GunGraph.Basic(K.Ball,false);
            var factor=dual.Add(K.Multiply,0,0);
            dual.Find(2).links[2]=factor.id;
            var explosion=dual.Add(K.Blast,0,0);explosion.links[0]=2;
            int radius=explosion.Def.settings[0].input;
            ops.Create(At(17),wood);ops.Create(At(17,16,22),wood);ops.Create(At(17,16,25),wood);
            Fire(Compile(dual));
            Check(shots.GraphBlasts>0 && w.g[At(17,16,22)]==wood,"копии сами по себе не меняют радиус");
            Clear();
            ops.Create(At(17),wood);ops.Create(At(17,16,22),wood);ops.Create(At(17,16,25),wood);
            explosion.Link(radius,factor.Wire(1));
            shots.LaunchGraph(gun,Compile(dual),center,target);
            Check(shots.GraphCount==2,"две выпущенные копии");
            shots.Step(.05f);
            Check(shots.GraphBlasts>0 && w.g[At(17,16,22)]==0 && w.g[At(17,16,25)]==wood,
                "увеличенный взрыв достигает шести клеток, но не девяти");
            Clear();
            var recall=dual.Add(K.Recall,0,0);recall.value=3;
            factor.Link(1,recall.id);
            gun.bank.numbers[3]=2;
            ops.Create(At(17),wood);ops.Create(At(17,16,22),wood);
            shots.LaunchGraph(gun,Compile(dual),center,target);
            gun.bank.numbers[3]=1;
            shots.Step(.05f);
            Check(w.g[At(17,16,22)]==0,"взрыв помнит множитель залпа после смены ячейки");
            gun.bank.numbers.Remove(3);dual.Remove(recall);
            Clear();
            var pulse=dual.Add(K.Queue,0,0);pulse.links[0]=1;pulse.value=3;
            dual.Find(2).links[0]=pulse.id;factor.Link(1,pulse.Wire(1));
            shots.LaunchGraph(gun,Compile(dual),center,target);
            Check(shots.GraphCount==1,"первый такт ×1");
            gun.Step(.11f);Check(shots.GraphCount==3,"второй такт ×2");
            gun.Step(.11f);Check(shots.GraphCount==6,"третий такт ×3");
            Clear();
            var events=GunGraph.Basic(K.Ball,false);
            var distance=events.Add(K.Distance,0,0);distance.links[0]=events.Find(2).Wire(1);
            var repeats=events.Add(K.Multiply,0,0);repeats.value=3;
            distance.value=2;distance.Link(distance.Def.settings[1].input,repeats.Wire(1));
            var log=events.Add(K.Remember,0,0);log.value=4;
            log.links[0]=distance.id;log.links[1]=distance.Wire(3);
            Fire(Compile(events));
            Check(gun.bank.numbers.TryGetValue(4,out float lastDistance) && lastDistance==6 &&
                shots.GraphCount==1,"множитель только на число отметок пути");
            gun.bank.numbers.Remove(4);
            Clear();
            var burst=GunGraph.Basic(K.Ball,false);
            var series=burst.Add(K.Queue,0,0);
            series.links[0]=1;burst.Find(2).links[0]=series.id;
            var length=burst.Add(K.Recall,0,0);length.value=5;
            series.Link(series.Def.settings[0].input,length.id);
            gun.bank.numbers[5]=3;
            var live=Compile(burst);
            Check(live.queue==null && live.maxShots==12,"динамическая очередь не запекается");
            shots.LaunchGraph(gun,live,center,target);
            gun.bank.numbers[5]=7;
            gun.Step(1);
            Check(shots.GraphCount==3 && !gun.Busy,"длина очереди фиксируется на старте");
            gun.bank.numbers.Remove(5);
            Clear();
            var sculpt=GunGraph.Basic(K.Cube,false);
            var cut=sculpt.Add(K.Subtract,0,0);
            cut.links[0]=3;cut.links[1]=sculpt.Add(K.Cross,0,0).id;
            var scale=sculpt.Add(K.Scale,0,0);scale.links[0]=cut.id;
            sculpt.Find(2).links[1]=scale.id;
            Check(Compile(sculpt).lanes.Length==64,"вычитание и масштаб");
            Clear();
            ops.Create(At(17),wood);ops.Create(At(17,17),wood);ops.Create(At(17,18),wood);
            var scanner=GunGraph.Basic(K.Ball,false);
            scanner.Add(K.Print,0,0).links[0]=2;
            var copy=GunGraph.Basic(K.Ball,false);
            var read=copy.Add(K.FromPrint,0,0);read.links[0]=3;copy.Find(2).links[1]=read.id;
            for(int i=0;i<3;i++)gun.Collect(i);
            Check(gun.Grow() && gun.Buy(K.Print) && gun.Buy(K.FromPrint) &&
                gun.Apply(0,scanner)==null && gun.Apply(1,copy)==null,"два ствола с общей памятью");
            BarrelProgram last=null;
            gun.launch=p=>{last=p;shots.LaunchGraph(gun,p,center,target);};
            Check(gun.Pull() && gun.Pull() && last.sphere && gun.print==null,"запасная форма до попадания");
            shots.Step(.05f);
            Check(gun.print?.Length==3 && w.g[At(17)]==0 && last.sphere,"слепок до разрушения");
            gun.Reload();gun.Step(20);
            Check(gun.Pull() && gun.Pull() && !last.sphere && last.lanes.Length==3,"чтение слепка вторым стволом");
            Clear();Wall(wood,1);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var profile=Compile(GunGraph.Basic());
            long bytes=UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            for(int i=0;i<24;i++)
            {
                shots.LaunchGraph(gun,profile,center,target);
                for(int s=0;s<15;s++)shots.Step(.05f);
            }
            bytes=UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()-bytes;
            timer.Stop();
            Debug.Log($"Профиль РО · 24 залпа по 9 дробин, 360 шагов на сетке 64 × 32 × 32 · {timer.Elapsed.TotalMilliseconds:0.00} мс · изменение занятой кучи Mono {bytes} байт");
        }
        finally{shots.Dispose();fp.Dispose();}
    }
}

#if UNITY_EDITOR
// Координаты нужны для прогона реальных событий IMGUI в LootBenchView.
internal sealed partial class FieldWorkshop
{
    internal GraphPanel TestGraph=>graph;
}

internal sealed partial class GraphPanel
{
    internal XenoWeapons TestCatalog=>map;
    internal Vector2 TreePoint(K key)=>map.TestPoint(key);
    internal Vector2 NodePoint(K key)=>CardRect(draft.nodes.Find(n=>n.kind==key)).center;
    internal Vector2 TestPin(K key,int port)=>PinPoint(draft.nodes.Find(n=>n.kind==key),port);
    internal Vector2 TestSelectedPoint=>CardRect(selected).center;
    internal Vector2 StockPoint(K key)=>new Vector2(118,Top+118+weapon.stock.IndexOf(key)*50-stockScroll);
    internal Vector2 SocketPoint(int i)=>new Vector2(Left+110,Details.y+PortY(selected,i)+15-settingsScroll);
    internal Vector2 ChoicePoint(K kind,bool installed=false,int index=0)
    {
        if(socket==null)throw new InvalidOperationException("Не выбран разъём "+kind);
        float total=CollectChoices();
        int i=choices.FindIndex(c=>c.kind==kind && (c.installed!=null)==installed && c.index==index);
        if(i<0)throw new InvalidOperationException("Не предложена карта "+kind+" · "+index);
        float y=choices[i].y+40;
        if(y-pickerScroll<0 || y-pickerScroll>=PickerList.height)
            pickerScroll=Mathf.Clamp(y-PickerList.height/2,0,total-PickerList.height);
        return new Vector2(PickerList.x+152,PickerList.y+y-pickerScroll);
    }
    internal int ChoiceCount {get {CollectChoices();return choices.Count;}}
    internal bool Picking=>socket!=null;
    internal bool TestWire(K from,int output,K to,int input)
    {
        var src=draft.nodes.Find(n=>n.kind==from);
        return src!=null && draft.nodes.Find(n=>n.kind==to)?.links[input]==src.Wire(output);
    }
    internal void TestPicker()
    {
        var requests=new System.Collections.Generic.HashSet<(bool,P)>();
        var probe=new GunGraph();
        try
        {
            foreach(var pair in GunGraph.Catalog)
            {
                socket=probe.Add(pair.Key,0,0);
                for(socketIndex=-Outputs(socket);socketIndex<socket.links.Length;socketIndex++)
                {
                    var type=SocketType;
                    bool source=socketIndex>=0;
                    if(!requests.Add((source,type)))continue;
                    pickerQuery=GunGraph.PortName(type);
                    CollectChoices();
                    var expected=new System.Collections.Generic.HashSet<(K,int)>();
                    foreach(var branch in map.Categories)
                    foreach(var card in branch.nodes)
                    {
                        var d=weapon.Definition(card.key);
                        var ports=source?d.outputs:d.inputs;
                        for(int i=0;i<ports.Length;i++)if(ports[i]==type)expected.Add((card.key,i));
                    }
                    if(expected.Count==0)throw new InvalidOperationException("Нет карт для "+type);
                    foreach(var choice in choices)
                        if(choice.installed==null && !expected.Remove((choice.kind,choice.index)))
                            throw new InvalidOperationException("Лишний разъём "+choice.kind+" "+type);
                    if(expected.Count!=0)throw new InvalidOperationException("Не все разъёмы для "+type);
                }
            }
            if(requests.Count!=2*(Enum.GetValues(typeof(P)).Length-1))throw new InvalidOperationException("Не все типы");
            Debug.Log($"PASS РО · подбор для {requests.Count/2} типов в обоих направлениях");
        }
        finally{socket=null;pickerQuery="";choices.Clear();}
    }
    internal K? SelectedKind=>selected?.kind;
    internal Vector2 ReceiverPoint(int index,bool remove=false)=>new(Left+(remove?Inner-18:100),
        Details.y+PortY(selected,-Outputs(selected))+PortHeight*(index+1)+LabelHeight+15-settingsScroll);
    internal Vector2 OperationPoint(Op op)=>new(Left+((int)op-.5f)*(Inner+3)/(symbols.Length-1),
        Details.y+SettingHeight+12-settingsScroll);
}

internal sealed partial class XenoWeapons
{
    internal K TestSelection=>Selected.key;
    internal int TestMatches=>matches.Count;
    internal Vector2 TestMaterials=>MaterialLink.center;
    internal Vector2 TestHeading(int index)=>Heading(order[index]).center;
    internal bool TestCategory(int index)=>current==order[index] && !OnMaterials && zoom>1;
    internal int TestLayout(bool materials)
    {
        if(OnMaterials!=materials || zoom!=1)throw new InvalidOperationException("Неверная страница прокачки");
        var rects=new System.Collections.Generic.List<Rect>();
        void CheckRect(Rect r,string name)
        {
            if(r.xMin<View.xMin || r.yMin<View.yMin || r.xMax>View.xMax || r.yMax>View.yMax ||
                r.height<26 || r.width<70 || rects.Exists(other=>other.Overlaps(r)))
                throw new InvalidOperationException($"Прокачка · границы или наложение {name} {r}");
            rects.Add(r);
        }
        if(!materials)
        {
            foreach(int i in order)CheckRect(Heading(i),book.all[i].title);
            CheckRect(MaterialLink,"Вещества и реакции");
        }
        int count=0;
        foreach(var b in book.all)
        foreach(var n in b.nodes)
        {
            if((n.materialType!=null)!=materials)continue;
            var r=Bounds(n,places[n]);
            CheckRect(r,n.name);
            if(Under(r.center)!=n)throw new InvalidOperationException("Не выбирается "+n.name);
            count++;
        }
        return count;
    }
    internal Vector2 TestPoint(K key)
    {
        foreach(var pair in places)
            if(pair.Key.key==key && Visible(pair.Key))return Bounds(pair.Key,pair.Value).center;
        throw new InvalidOperationException("Не видна карта "+key);
    }
}
#endif
