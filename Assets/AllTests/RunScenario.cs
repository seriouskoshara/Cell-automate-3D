#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections.Generic;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
#endif
using UnityEngine;

// Стенд в реальной сцене. Вызывается только из HouseCheck.Campaign в отдельном процессе.
public sealed class RunScenario
{
    int muzzle;
    VillagePopulation.Creature pinned;
    readonly List<double> frames=new();
    int previous=-1;
    double last;
    VillagePopulation original;
#if ENABLE_INPUT_SYSTEM
    Keyboard keys;
    Mouse mouse;
    bool inputDelivered;
    void ObserveButtons()
    {
        if(InputState.currentUpdateType==InputUpdateType.Dynamic &&
           mouse.leftButton.isPressed && mouse.rightButton.isPressed && keys.leftCtrlKey.isPressed)
            inputDelivered=true;
    }
    InputSettings originalInput;
#endif
    public bool Tick(WorldController owner,double seconds)
    {
        if(previous==Time.frameCount) return false;
        previous=Time.frameCount;
        owner.JoinSimulation();
        var p=owner.Population;
        if(p==null || !p.Run) throw new InvalidOperationException("Нет забега");
        if(original!=p)
        {
            var actor=owner.Player.Actor;
            var resident=p.residents[0];
            if(!actor || !actor.model.residentGrid || actor.model.name!=resident.fullName ||
                !Mathf.Approximately(owner.Player.height,resident.look.Height/16f*actor.ModelUnit) ||
                !Mathf.Approximately(actor.ModelUnit,1.2f*owner.voxelSize) ||
                !new WeaponMount(actor).Ready || p.all.Any(c=>c.root==0))
                throw new InvalidOperationException("Управляемый житель, рост, оружие или двойник");
            Debug.Log($"PASS Игрок из переписи двора 0 • {resident.fullName}, {resident.look.build}, ТОЗ закреплён");
        }
        if(original==null)
        {
            original=p;
            var report=new System.Text.StringBuilder();
            foreach(RunTests.Pair mode in Enum.GetValues(typeof(RunTests.Pair)))
                RunTests.Escape(owner.TestVillage,owner.library,report,mode);
            p.TestAI(report);
            p.CheckLooks(report);
            Debug.Log(report.ToString());
            p.Scenario(owner.TestParticles);
            last=seconds;
            return false;
        }
        frames.Add((seconds-last)*1000);
        last=seconds;
        if(frames.Count==32)
        {
            var sample=p.active.First(a=>a.body!=null);
            owner.Inspect(true);
            var b=sample.body.Bounds;
            var selected=owner.inspector.Pick(new Ray(b.center+Vector3.up*30,Vector3.down));
            if(selected==null) throw new InvalidOperationException("С04 наведение");
            owner.inspector.Select(selected);
            owner.inspector.Refresh("",2);
            owner.inspector.CheckRoster();
            if(!VillagePopulation.Inspector.Matches(selected,new[]{"#"+selected.id,"дом="+selected.lot}) ||
                VillagePopulation.Inspector.Matches(selected,new[]{"#-2"})) throw new InvalidOperationException("С05 фильтр");
            owner.inspector.freeze=true;
        }
        if(frames.Count==38)
        {
            if(!owner.paused || owner.inspector.Focus==null || Time.timeScale!=0)
                throw new InvalidOperationException("С04 закрепление и пауза");
            int count=p.active.Count;
            owner.CheckSessionMenu();
            owner.Inspect(false);
            if(owner.Inspecting || owner.paused || Time.timeScale!=1 || p.active.Count!=count)
                throw new InvalidOperationException("С04 выход");
            Debug.Log($"PASS С04 Выбор лучом, закрепление, пауза и выход, тел {count}");
            Debug.Log("PASS С05 Отбор и сортировка");
        }
        if(frames.Count==120)
        {
#if ENABLE_INPUT_SYSTEM
            // Пакетный редактор не даёт фокус Game View. Только на стенде
            // направляем синтетические события в обновление игры.
            originalInput=InputSystem.settings;
            // При замене InputManager удаляет собственный временный объект.
            if(originalInput.hideFlags==HideFlags.HideAndDontSave)
            {
                originalInput=UnityEngine.Object.Instantiate(originalInput);
                originalInput.hideFlags=HideFlags.HideAndDontSave;
            }
            var input=UnityEngine.Object.Instantiate(originalInput);
            input.hideFlags=HideFlags.HideAndDontSave;
            input.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings=input;
            keys=InputSystem.AddDevice<Keyboard>();
            mouse=InputSystem.AddDevice<Mouse>();
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.F8));
#else
            owner.Inspect(true);
#endif
        }
#if ENABLE_INPUT_SYSTEM
        if(frames.Count==122) InputSystem.QueueStateEvent(keys,new KeyboardState());
#endif
        if(frames.Count==125)
        {
            if(!owner.Inspecting) throw new InvalidOperationException("С04 клавиша F8");
            pinned=p.active.First(c=>c.body!=null);
            owner.inspector.Select(pinned);
            muzzle=owner.TestGun.Next;
            if(owner.inspector.Pointer(owner.TestCamera,new Vector2(30,40),true) || owner.inspector.Focus!=pinned)
                throw new InvalidOperationException("С04 клик по панели снял выбор");
            var point=new Vector2(Screen.width-3,Screen.height*.5f);
            var expected=owner.inspector.Pick(owner.TestCamera.ScreenPointToRay(point));
            if(!owner.inspector.Pointer(owner.TestCamera,point,true) || owner.inspector.Focus!=expected)
                throw new InvalidOperationException("С04 клик в мире");
            owner.inspector.Select(pinned);
#if ENABLE_INPUT_SYSTEM
            InputSystem.onAfterUpdate+=ObserveButtons;
            InputSystem.QueueStateEvent(mouse,new MouseState {position=new Vector2(30,Screen.height-40)}
                .WithButton(MouseButton.Left).WithButton(MouseButton.Right));
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftCtrl,Key.L));
#endif
        }
        if(frames.Count==128)
        {
#if ENABLE_INPUT_SYSTEM
            InputSystem.onAfterUpdate-=ObserveButtons;
            if(!inputDelivered)
                throw new InvalidOperationException($"С04 ввод не дошёл до устройств {mouse.leftButton.isPressed}, {mouse.rightButton.isPressed}, {keys.leftCtrlKey.isPressed}");
            InputSystem.QueueStateEvent(keys,new KeyboardState());
#endif
            if(owner.TestGun.Next!=muzzle || owner.Player.Dodging || owner.Player.KickStarted ||
               owner.inspector.Focus!=pinned || owner.TestGun.Remaining>0)
                throw new InvalidOperationException("С04 боевое действие сквозь профайлер");
            Debug.Log("PASS С04 клик в мире, панель, блокировка боевого ввода");
        }
        if(frames.Count==210)
        {
            double Sample(int offset)=>frames.Skip(offset).Take(80).OrderBy(t=>t).ElementAt(75);
            Debug.Log($"SCENE 80 frames p95 closed={Sample(39):F2} ms, F8={Sample(129):F2} ms, active={p.active.Count}, total={p.all.Count}, heap={GC.GetTotalMemory(false)/1048576} MiB");
#if ENABLE_INPUT_SYSTEM
            InputSystem.QueueStateEvent(keys,new KeyboardState(Key.Escape));
#else
            owner.Inspect(false);
#endif
        }
        if(frames.Count==213)
        {
            if(owner.Inspecting || owner.TestGun.Next!=muzzle || owner.Player.Dodging)
                throw new InvalidOperationException("С04 возврат с нажатой кнопкой");
#if ENABLE_INPUT_SYSTEM
            InputSystem.QueueStateEvent(mouse,new MouseState());
#endif
        }
        if(frames.Count==215)
        {
#if ENABLE_INPUT_SYSTEM
            InputSystem.RemoveDevice(mouse);
            InputSystem.RemoveDevice(keys);
            InputSystem.settings=originalInput;
            Debug.Log("PASS С04 Input System • F8 и Escape");
#endif
            if(owner.Inspecting || owner.paused) throw new InvalidOperationException("С04 клавиша Escape");
            owner.Player.life.Hit(new ActorHit(100000,DamageType.Physical,"Завершение проверки"));
        }
        if(frames.Count==217)
        {
            if(!p.Ended || !owner.paused) throw new InvalidOperationException("Попытка продолжается после смерти");
            owner.TestRestart();
        }
        if(frames.Count<220) return false;
        if(p==original || p.Ended || owner.paused || p.clock.cycle!=0 || p.bag.Count!=0 ||
            p.RunShards!=0 || p.RunArtifacts!=0 ||
            owner.Player.life.Max!=owner.playerVitals.maxHP || owner.Player.life.HP!=owner.Player.life.Max)
            throw new InvalidOperationException("Сброс попытки");
        Debug.Log("PASS Смерть, сброс таймера, добычи, здоровья и реестра");
        return true;
    }
}

public partial class WorldController
{
    internal void CheckSessionMenu()
    {
        var saved=inspector;
        var person=saved.Focus;
        saved.CheckResidentGraph();
        OpenMap();
        if(!MapOpen || !WorldBlocked || Population.debug!=null || Time.timeScale!=0)
            throw new InvalidOperationException("Переход из дерева на карту");
        CloseMap();
        if(!Inspecting || inspector!=saved)throw new InvalidOperationException("Возврат с карты");
        SwitchMenu(MenuPage.Workshop);
        if(fieldWorkshop==null || !paused)throw new InvalidOperationException("Полевая мастерская");
        requestedPage=MenuPage.Settings;
        HandleMenu();
        if(!SettingsOpen || !paused || fieldWorkshop!=null)throw new InvalidOperationException("Переход в настройки");
        SwitchMenu(MenuPage.Residents);
        if(inspector!=saved || Population.debug!=saved || saved.Focus!=person || !saved.freeze || Time.timeScale!=0)
            throw new InvalidOperationException("Вкладки сбросили выбор или паузу");
        Debug.Log("PASS Меню • дерево, карта и возврат, мастерская, настройки и выбор жителя");
    }
}

public partial class PlayerController
{
    internal bool KickStarted=>kickTime<KickPeriod;
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        internal void CheckResidentGraph()
        {
            OpenTree();
            if(tree.nodes.Count!=pop.residents.Count || !tree.nodes.ContainsKey(0) ||
                tree.edges.Any(e=>e.a==e.b) || tree.nodes[0].edges.Any(e=>e.Family || e.social=="Родня"))
                throw new InvalidOperationException("Перепись или ложное родство с героем");
            void Layout(bool whole,int count)
            {
                tree.Layout(whole,1.65f);
                if(tree.visible.Count!=count || tree.visible.Distinct().Count()!=count)
                    throw new InvalidOperationException("Пропуск или повтор жителя");
                foreach(var n in tree.visible)
                foreach(var other in tree.visible)
                {
                    var delta=n.at-other.at;
                    if(n!=other && Mathf.Abs(delta.x)<ResidentGraph.CardWidth && Mathf.Abs(delta.y)<ResidentGraph.CardHeight)
                        throw new InvalidOperationException("Наложение узлов дерева");
                }
            }
            Layout(true,pop.residents.Count);
            foreach(var pair in pop.ties)
            {
                var from=tree.nodes[pair.Key.from];
                var e=from.edges.Single(edge=>edge.Touches(tree.nodes[pair.Key.to]));
                if((e.a==from?e.ab:e.ba)!=pair.Value)throw new InvalidOperationException("Направление доверия");
            }
            foreach(var n in tree.nodes.Values)
            {
                if(n.person.parents.Any(id=>tree.nodes[id].at.y>=n.at.y))throw new InvalidOperationException("Поколения");
                var family=n.edges.Where(e=>e.Family).Select(e=>e.Other(n).person);
                if(!new HashSet<Resident>(family).SetEquals(pop.Kin(n.person)))throw new InvalidOperationException("Родство");
            }
            foreach(var n in tree.nodes.Values)
            {
                tree.focus=n;
                Layout(false,n.edges.Count+1);
            }
            Debug.Log($"PASS Дерево • жителей {tree.nodes.Count}, пар {tree.edges.Count}, направленных связей {pop.ties.Count}");
        }

        internal void CheckRoster()
        {
            var displayed=sections.SelectMany(group=>group.stats).OrderBy(s=>s);
            if(!displayed.SequenceEqual(Enum.GetValues(typeof(Stat)).Cast<Stat>()))
                throw new InvalidOperationException("С05 пропуск или повтор характеристики");
            foreach(var size in new[]{new Vector2(800,480),new Vector2(1280,720),new Vector2(1920,1080),new Vector2(3840,2160)})
            {
                var area=PanelRect(size.x,size.y);
                if(area.xMin<0 || area.yMin<0 || area.yMax>size.y || area.xMax>size.x*.6f)
                    throw new InvalidOperationException("С04 размер профайлера "+size);
            }
            if(rows.Count!=pop.all.Count+pop.archive.Count || rows.Select(c=>c.id).Distinct().Count()!=rows.Count ||
                !rows.Any(c=>c.retired) || !rows.Any(c=>c.life.Dead) || !rows.Any(c=>c.Alive && c.body==null))
                throw new InvalidOperationException("С05 неполный реестр после митоза");
            var sample=Focus;
            float prior=float.PositiveInfinity;
            foreach(var c in rows)
            {
                if(c.speed>prior) throw new InvalidOperationException("С05 порядок скорости");
                prior=c.speed;
                var body=c.body;
                Select(c);
                pop.Explain(Focus,steps);
                if(c.body!=body || Focus.id!=c.id || !steps.Any(t=>t.stat==Stat.Health) ||
                    steps.Any(t=>string.IsNullOrEmpty(Source(t)) || string.IsNullOrEmpty(statNames[(int)t.stat])))
                    throw new InvalidOperationException("С05 отчёт "+c.id);
            }
            Refresh("#"+sample.id,0);
            if(rows.Count!=1 || rows[0]!=sample) throw new InvalidOperationException("С05 поиск по ID");
            Select(sample);
            Refresh("",0);
            if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                CheckPortraits(sample);
            Debug.Log($"PASS С05 все карточки {rows.Count}, архив {pop.archive.Count}, виды {rows.Select(c=>c.kind).Distinct().Count()}");
        }

        void CheckPortraits(Creature live)
        {
            var prior=RenderTexture.active;
            var pixels=new Texture2D(128,160,TextureFormat.RGBA32,false);
            try
            {
                foreach(var c in new[]{live,rows.First(a=>a.body==null && a.Person),rows.First(a=>a.body==null && !a.Person)})
                {
                    var body=c.body;
                    var model=c.dressed;
                    var position=c.position;
                    preview.Select(c);
                    var frame=preview.Render(pop,pixels.width,pixels.height);
                    if(!frame || RenderTexture.active!=prior || body!=c.body || model!=c.dressed || c.position!=position)
                        throw new InvalidOperationException("С04 предпросмотр изменил состояние #"+c.id);
                    RenderTexture.active=frame;
                    pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0);
                    RenderTexture.active=prior;
                    var image=pixels.GetPixels32();
                    if(!image.Any(p=>p.a==0) || image.Count(p=>p.a>0)<100)
                        throw new InvalidOperationException("С04 пустой кадр #"+c.id);
                }
                Debug.Log("PASS С04 3D-просмотр активного существа, выгруженного жителя и животного");
            }
            finally
            {
                RenderTexture.active=prior;
                UnityEngine.Object.Destroy(pixels);
                preview.Select(live);
            }
        }
    }

    internal void CheckLooks(System.Text.StringBuilder report)
    {
        int blocks=human.blocks.Count;
        var people=all.Where(c=>c.Person).ToArray();
        var variants=people.Select(FacingModel).Distinct().ToList();
        if(variants.Count<2 || variants.Contains(human) || human.blocks.Count!=blocks ||
            people.Any(c=>!c.dressed || Mathf.Abs(BlockModelActor.ModelBounds(c.dressed).size.y*1.2f-c.height)>.001f ||
                Mathf.Abs(c.resident.look.heightOffset)>5))
            throw new InvalidOperationException("С10 модели");
        report.AppendLine($"PASS С10 Внешность, рост и независимость от героя • вариантов {variants.Count}");
        foreach(ToolKind kind in Enum.GetValues(typeof(ToolKind)))
        {
            if(kind<=ToolKind.Rifle) continue;
            var tool=ToolModel(kind);
            if(tool.blocks.Count==0 || !tool.attachments.Any(a=>a.key=="edge") ||
                !tool.attachments.Any(a=>a.key=="handle") || kind!=ToolKind.Knife && !tool.attachments.Any(a=>a.key=="front"))
                throw new InvalidOperationException("С13 "+kind);
        }
        foreach(var humanBody in all.Where(c=>c.Person).GroupBy(c=>c.root%3).Select(g=>g.First()))
        foreach(ToolKind kind in Enum.GetValues(typeof(ToolKind)))
        {
            if(kind<=ToolKind.Rifle) continue;
            var stand=new Creature {kind=Species.Human,id=humanBody.id,root=humanBody.root,resident=humanBody.resident,
                tool=new Implement(humanBody.lot,kind,humanBody.position)};
            Size(stand);
            for(int i=0;i<2;i++)
            {
                var actor=CreateBody(stand);
                try
                {
                    if(!actor.Actor || actor.Actor.model.rig?.MainPoint(actor.Actor.model)?.mounted!=ToolModel(kind))
                        throw new InvalidOperationException("С13 повторная сборка "+kind);
                    if(i==1 && kind==ToolKind.Knife)
                    {
                        stand.body=actor;
                        var knife=stand.tool;
                        knife.holder=stand.id;
                        if(!Detach(stand,ResidentLimbs.Joint.RightElbow,out var fragment))
                            throw new InvalidOperationException("Отделение предплечья");
                        try
                        {
                            if(!fragment.blocks.Any(b=>b.partId==13) || fragment.blocks.Any(b=>b.partId!=11 && b.partId!=13) ||
                                stand.dressed.blocks.Any(b=>b.partId is 11 or 13) || stand.tool!=null || knife.holder!=0 ||
                                TakeTool(stand,knife) || Detach(stand,ResidentLimbs.Joint.RightElbow,out _))
                                throw new InvalidOperationException("Повторное отделение или хват");
                            ReleaseLook(stand);
                            stand.morph=ResidentMorph.Preview(stand.resident.look,null,1,1);
                            ChangeModel(stand);
                            if(stand.dressed.blocks.Any(b=>b.partId is 11 or 13))
                                throw new InvalidOperationException("Потеря повреждения при изменении формы");
                        }
                        finally {ResidentModel.Release(fragment);stand.body=null;}
                    }
                }
                finally { actor.Dispose(); }
            }
            ReleaseLook(stand);
        }
        report.AppendLine("PASS Отделение предплечья, однократное освобождение хвата и сохранение повреждения");
        report.AppendLine("PASS С13 шесть инструментов, хват и кромка, повторная сборка на трёх комплекциях");
    }
    internal void Scenario(FreeParticles fp)
    {
        void Assert(bool ok,string name)
        {
            if(!ok) throw new InvalidOperationException(name);
        }
        // Перенос пары во двор героя сокращает время до проверки.
        var husband=all.First(c=>c.spouse!=0 && c.rifle!=null);
        var partner=all.First(c=>c.root==husband.spouse);
        for(int i=active.Count-1;i>=0;i--) Sleep(i);
        // Ищем два свободных соседних места в пределах прямой видимости.
        var start=Vector3Int.FloorToInt(hero.pos/vs);
        bool paired=false;
        for(int z=-40;z<=40 && !paired;z+=8)
        for(int x=-40;x<=32 && !paired;x+=8)
        {
            var a=new Vector3(start.x+x+.5f,VillagePlan.Ground+1,start.z+z+.5f)*vs;
            var b=a+Vector3.right*(8*vs);
            if(!Loaded(a) || !Loaded(b) || !hero.Fits(a,vs) || !hero.Fits(b,vs) ||
                hero.Fits(a-Vector3.up*vs,vs) || hero.Fits(b-Vector3.up*vs,vs) ||
                !Clear(b+Vector3.up*(6*vs),a+Vector3.up*vs)) continue;
            husband.position=a;
            partner.position=b;
            Wake(husband);
            Wake(partner);
            paired=husband.body!=null && partner.body!=null &&
                Clear(partner.body.Bounds.center,husband.position+Vector3.up*vs);
            if(!paired) while(active.Count>0) Sleep(active.Count-1);
        }
        Assert(paired,"Пара не разместилась на стенде");
        var gun=husband.rifle;
        var end=husband.position+Vector3.up*vs;
        var eye=partner.body.Bounds.center;
        var mid=Vector3Int.FloorToInt(Vector3.Lerp(eye,end,.5f)/vs);
        int block=world.Idx(mid.x,mid.y,mid.z);
        Assert(world.g[block]==0,"Контрольная точка видимости");
        ops.Create(block,1);
        Assert(!Clear(eye,end),"Видимость сквозь камень");
        partner.visible=false;
        Noise(husband.position,10);
        Assert(partner.memory>0 && partner.lastSeen==husband.position,"Память шума");
        ops.Clear(block);
        Assert(Clear(eye,end),"Видимость после разрушения");
        Debug.Log("PASS Укрытие, слышимость выстрела и видимость после пролома");
        husband.life.Hit(new ActorHit(10,DamageType.Physical,"Проверка"));
        husband.life.surface.Coat(6,.25f);
        var saved=husband.position;
        for(int n=0;n<2;n++)
        {
            Sleep(active.IndexOf(husband));
            Wake(husband);
            Assert(husband.body!=null && husband.position==saved && husband.life.HP==husband.life.Max-10 &&
                husband.life.surface[6]==.25f && husband.rifle==gun,"Возврат раненого");
        }
        var center=husband.body.Bounds.center/vs;
        Assert(!fp.combat.Projectile(center,Vector3.forward,new GunRound {damage=1},1,0,husband.id),"Самопопадание");
        Assert(fp.combat.Projectile(center,Vector3.forward,new GunRound {damage=1},1,0,partner.id),"Попадание союзника");
        Assert(husband.life.HP==husband.life.Max-40,"Прямой урон");
        float mass=fp.InFlightMass();
        husband.traits.Add(Mutation.Emitter);
        husband.rights.Add(-1);
        husband.substance=(byte)library.materials.FindIndex(m=>m.name=="Water");
        husband.emission=Emission.Pulse;
        husband.accumulator=6;
        Emit(husband,0,false);
        Assert(emitted>0 && Mathf.Approximately(fp.InFlightMass()-mass,emitted) &&
            Mathf.Approximately(husband.reserve,12-emitted),"Баланс источника");
        Debug.Log($"PASS Две выгрузки, позиция, покрытие, ТОЗ, дружественный огонь, эмиттер воды {emitted}");
        husband.life.Hit(new ActorHit(10000,DamageType.Physical,"Проверка смерти"));
        int previousShards=loadout.rack.shards;
        Death(husband);
        Assert(loadout.rack.shards==previousShards+1 && !AwardShard(husband.id),"Повтор осколка за гибель");
        var forge=new Draft(this);
        int item=forge.CreateArtifact(GunNode.Barrel);
        Assert(item>=0,"Создание за осколок");
        forge.build.manual=true;
        forge.Rack.Put(GunNode.Barrel,0,0,item);
        forge.Rack.Flip(item);
        forge.Refresh();
        Assert(forge.Commit(shooter.RunGun) && shooter.RunGun.rack.Reversed(item) && shooter.RunGun.rack.At(GunNode.Barrel,0,0)==item,"Переворот в забеге");
        Assert(partner.furious && gun.holder==0,"Ярость супруга или освобождение ружья");
        Sleep(active.IndexOf(husband));
        var opts=new EvolutionSettings { division=1,pool=new[]{Mutation.Vitality} };
        Configure(opts);
        int before=all.Count;
        clock.Advance(60,Impulse);
        Assert(loadout.rack.shards==previousShards,"Митоз начислил осколки");
        Debug.Log("PASS Гибель → осколок → создание → переворот, митоз без повторной платы");
        Assert(all.Count==before*2-1 && husband.cycle==0,"Митоз погибшего");
        refresh=0;
        Tick(.01f);
        Assert(active.Exists(c=>c.root==partner.root && c.growing>0),"Активная ветвь после митоза");
        hero.life.settings=hero.life.settings.Copy();
        hero.life.settings.maxHP+=20;
        bag.Add(new Relic {kind=Mutation.Armor});
        Debug.Log("PASS Ярость супруга, гибель, пропуск погибшего, митоз активной модели");
    }
}
// В отличие от лабораторного боя, состав двора, оружие, заборы и двери
// берутся из генератора. Переставляем только героя к входу в жилой дом.
public sealed class StreetFight
{
    int frame=-1,frames,movingShots,totalShots;
    double start;
    float hp;
    bool struck;
    public bool standard;
    double firstHit=-1;
    Vector3Int entry;
    bool started;
    readonly Dictionary<int,(Vector3 at,int shots)> samples=new();
    public bool Tick(WorldController owner)
    {
        if(frame==Time.frameCount) return false;
        frame=Time.frameCount;
        owner.JoinSimulation();
        var p=owner.Population;
        var hero=owner.Player;
        float vs=owner.voxelSize;
        if(entry==default)
        {
            var resident=p.all.Where(a=>a.Person && a.rifle!=null && a.lot>0 && a.visiting<0)
                .OrderBy(a=>(hero.pos-a.position).sqrMagnitude).First();
            entry=owner.TestVillage.houses[resident.lot].entry;
            Debug.Log($"СХВАТКА дом {resident.lot}, житель {resident.id}, вход {entry}, игрок {hero.pos/vs}, загружено {p.active.Count}");
            hero.life.settings.maxHP=standard?100:2000;
        }
        if(!started)
        {
            var grid=owner.Grid;
            if(!grid.ContainsXZ(entry.x-12,entry.z-12) || !grid.ContainsXZ(entry.x+12,entry.z+12))
            {
                int x=Mathf.Clamp(entry.x,grid.MinX+24,grid.MaxX-24);
                hero.pos=new Vector3(x+.5f,VillagePlan.Ground+1,owner.TestVillage.RouteZ(x)+.5f)*vs;
                return false;
            }
            hero.houseSpawn=entry;
            hero.Respawn(vs);
            started=true;
        }
        frames++;
        if(frames==20)
        {
            start=p.clock.elapsed;
            hp=hero.life.HP;
            p.Noise(hero.pos,48);
            Debug.Log($"СХВАТКА сигнал с {hero.pos/vs}, активны {p.active.Count}");
        }
        if(frames<20) return false;
        foreach(var a in p.active)
        {
            if(samples.TryGetValue(a.id,out var prev) && a.shots>prev.shots)
            {
                totalShots++;
                if((prev.at-a.position).sqrMagnitude>.000001f) movingShots++;
            }
            samples[a.id]=(a.position,a.shots);
        }
        if(hero.life.HP<hp && (hero.life.Last.source is "Пуля" or "Атака заражённого" ||
            owner.TestVillage.data.weapons.Any(w=>w.id>ToolKind.Rifle && w.title==hero.life.Last.source))) struck=true;
        if(struck && firstHit<0) firstHit=p.clock.elapsed-start;
        if(p.clock.elapsed-start<15 && !(standard && hero.life.Dead)) return false;
        if(standard)
        {
            Debug.Log($"Бой 100 HP • вход в дом • без движения • первый урон {firstHit:F2} с • прошло {p.clock.elapsed-start:F2} с • осталось {hero.life.HP:F1}");
            if(hp!=100 || !struck || totalShots==0) throw new InvalidOperationException("С18 бой 100 HP");
            return true;
        }
        foreach(var a in p.active.Where(a=>a.Person || a.kind==Species.Dog).Take(12))
            Debug.Log($"СХВАТКА {a.id} {a.kind} сдвиг {Vector3.Distance(a.spawn,a.position):F2}, {a.intent}, цель {a.visible}, ружьё {a.rifle!=null}, выстрелов {a.shots}, до героя {Vector3.Distance(hero.pos,a.position):F1}, путь {a.path.Count}");
        Debug.Log($"СХВАТКА 15 с, шагов {frames-19}, активны {p.active.Count}, выстрелов {totalShots}, в движении {movingShots}, потеря HP {hp-hero.life.HP}, урон от заражённых {struck}");
        if(movingShots==0 || !struck) throw new InvalidOperationException("Нет боя у жилого дома");
        Debug.Log("PASS Уличный бой в сгенерированной деревне");
        return true;
    }
}
#endif
