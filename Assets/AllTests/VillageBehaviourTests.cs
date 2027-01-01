using System;
using System.Text;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal void TestAI(StringBuilder report,MaterialLibrary lib=null)
    {
        if(!lib) lib=library;
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        CheckFarLight(report,reg);
        // A chase or kick can leave physical material in the flight path.
        // Tactics tests need a fresh stand with an unobstructed line of fire.
        RunStand((pop,combat,_) =>
        {
            pop.CheckNeighbors(report);
            pop.CheckPlayerSight(report,combat);
            pop.CheckDistance(report);
            pop.CheckPace(report);
            pop.CheckModifiers(report);
            pop.CheckTools(report);
            pop.CheckChases(report);
            pop.CheckDives(report,combat);
            pop.CheckObstacles(report);
        });
        RunStand((pop,combat,extra) =>
        {
            pop.CheckTactics(report,combat);
            pop.CheckDecisions(report,extra);
        });

        void RunStand(Action<VillagePopulation,ActorCombat,PlayerController> run)
        {
            var e=new TestFixture(reg,777,1,3,6,30).Make(96,48,96);
            var w=e.w;
            for(int x=0;x<w.sx;x++)
            for(int z=0;z<w.sz;z++) e.ops.Create(w.Idx(x,4,z),1);
            var fp=new FreeParticles(w,e.ops,reg,64);
            fp.SetLibrary(lib);
            var player=new PlayerController(w,reg){height=12*vs,radius=2.5f*vs};
            var extra=new PlayerController(w,reg){height=12*vs,radius=2.5f*vs};
            using var pop=new VillagePopulation(village,vs);
            pop.all.Clear();
            pop.rifles.Clear();
            pop.Configure(new EvolutionSettings());
            var gun=new Shooter(w,reg,fp,player,null,e.ops,lib);
            fp.combat=new ActorCombat(w,e.ops,reg,vs,player,null,new VitalSettings()){population=pop};
            pop.Connect(w,reg,e.ops,player,human,lib,gun);
            try { run(pop,fp.combat,extra); }
            finally { gun.Dispose();player.Dispose();extra.Dispose(); }
        }
    }

    void CheckNeighbors(StringBuilder report)
    {
        var list=new System.Collections.Generic.List<Creature>();
        var grid=new Neighbors();
        for(int i=0;i<129;i++)
            list.Add(new Creature{id=i,body=hero,position=new Vector3(i%15*2-14,0,i/15*3-12)});
        grid.Begin(list);
        void Compare(Vector3 at,float radius)
        {
            var found=grid.Query(list,at,radius);
            int next=0;
            foreach(var c in list)
            {
                if(next<found.Count && found[next]==c)next++;
                else if((c.position-at).sqrMagnitude<=radius*radius)
                    throw new InvalidOperationException("Сетка пропустила соседа "+c.id);
            }
            if(next!=found.Count)throw new InvalidOperationException("Порядок соседей или повтор");
        }
        Compare(Vector3.zero,4);
        list[127].position=new Vector3(-4,0,-8);
        grid.Move(list[127],127);
        list.Add(new Creature{id=129,body=hero,position=list[127].position});
        grid.Add(list[^1]);
        Compare(list[127].position,0);
        Compare(new Vector3(-4.01f,0,-8),5);
        Compare(Vector3.zero,100);
        report.AppendLine("PASS Соседи на границе ячеек, движение, добавление и порядок перебора");
    }

    void CheckFarLight(StringBuilder report,MaterialRegistry reg)
    {
        var env=new TestFixture(reg,777,1,3,6,30).Make(32,32,208);
        var w=env.w;
        for(int z=0;z<w.sz;z++)
        for(int x=0;x<w.sx;x++) env.ops.Create(w.Idx(x,4,z),1);
        var player=new PlayerController(w,reg){height=12*vs,radius=2.5f*vs,pos=new Vector3(16.5f,5,16.5f)*vs};
        using var field=new VillagePopulation(village,vs);
        field.Connect(w,reg,env.ops,player,null,null,null);
        var pos=player.pos+Vector3.forward*40;
        var c=new Creature {kind=Species.Human,id=1,root=1,facing=Vector3.back,position=pos,spawn=pos};
        Size(c);
        field.Wake(c);
        var options=new RenderOptions();
        void Check(bool ok,string label)
        {
            if(!ok) throw new InvalidOperationException("Свет • "+label);
        }
        void Scan(float night=1)
        {
            field.ObserveLamp(new PlayerSight(player,options),options,night);
            field.Sense(c,.25f);
            field.CheckLamp(.25f);
        }
        void Screen(int z,int bottom,bool solid,byte material=1)
        {
            for(int y=bottom;y<24;y++)
            for(int x=10;x<22;x++)
            {
                int k=w.Idx(x,y,z);
                if(solid) env.ops.Create(k,material);
                else env.ops.Clear(k);
            }
        }
        try
        {
            options.chestLight=false;
            var camera=new GameObject("Проверка обзора улицы").AddComponent<Camera>();
            try
            {
                camera.enabled=false;
                camera.aspect=1.5f;
                camera.fieldOfView=60;
                camera.farClipPlane=42;
                camera.transform.position=player.pos+Vector3.up*(player.height*.9f);
                var eyes=new PlayerSight(player,options,camera);
                Check(!new PlayerSight(player,options).Sees(c.body,w,reg,vs) &&
                    !eyes.Illuminates(c.body.Bounds.center) && eyes.Sees(c.body,w,reg,vs),
                    "дальняя цель видна из глаз за концом выключенного фонаря");
                field.ObserveLamp(eyes,options,1);
                Check(!field.InSightSector(c.body),"дальняя цель не реагирует на короткий луч");
                Screen(78,5,true);
                Check(!eyes.Sees(c.body,w,reg,vs),"дальняя цель за стеной");
                Screen(78,5,false);
                camera.farClipPlane=32;
                Check(!new PlayerSight(player,options,camera).Sees(c.body,w,reg,vs),"за дальней плоскостью");
                camera.farClipPlane=42;
                camera.transform.forward=Vector3.back;
                Check(!new PlayerSight(player,options,camera).Sees(c.body,w,reg,vs) &&
                    eyes.Sees(c.body,w,reg,vs),"поворот и неизменяемый снимок обзора");
                report.AppendLine("PASS Первое лицо • цель в 40 единицах, короткий луч, стена, поворот и дальняя плоскость");
            }
            finally { UnityEngine.Object.Destroy(camera.gameObject); }
            Scan();
            Check(c.memory==0 && !c.visible,"выключен");
            options.chestLight=true;
            options.beamBrightness=5;
            Scan();
            Check(c.memory==0,"тусклая линза");
            options.beamBrightness=55;
            Scan(0);
            Check(c.memory==0,"дневной контраст");
            c.facing=Vector3.forward;
            Scan();
            Check(c.memory==0,"дальний свет за спиной");
            c.facing=Vector3.back;
            // Первое окно на пути к полу, второе между пятном и наблюдателем.
            var sight=new PlayerSight(player,options);
            Check(sight.TryLightSpot(w,reg,vs,out var floor),"точка на открытом полу");
            w.panes=new WindowPanes(w,new[]{new BoundsInt(10,5,24,12,19,1),new BoundsInt(10,5,66,12,19,1)});
            w.panes.Refresh();
            Screen(26,5,true,reg.glass);
            Check(sight.TryLightSpot(w,reg,vs,out var through) && through==floor &&
                !SightLine.Clear(w,reg,vs,sight.origin,floor,out _,bullet:true),
                "свет проходит через лист и блоки стекла, пуля встречает преграду");
            Screen(78,5,true);
            Scan();
            Check(c.memory==0,"преграда закрывает и пятно, и источник");
            Screen(78,5,false);
            // Балка закрывает линзу, но луч проходит под ней и освещает пол.
            Screen(28,12,true);
            Scan();
            Check(c.lightClue==LightClue.Spot && c.target==null && !c.visible && c.lastSeen.z>player.pos.z+4,
                "свет на полу у скрытого героя");
            var mark=c.lastSeen;
            Screen(28,12,false);
            Scan();
            Check(c.lastSeen==mark,"свет не перезаписывает ориентир");
            c.memory=0;
            Scan();
            var goal=field.Destination(c,.1f);
            Check(c.lightClue==LightClue.Lens && c.intent==Intent.Investigate && c.target==null &&
                !c.visible && goal!=player.pos && goal.z<mark.z,"линза за пределами обычного зрения");
            w.panes=null;
            Screen(26,5,false);
            player.pos+=Vector3.forward*20;
            Scan();
            Check(c.visible && c.target==player && c.lightClue==LightClue.None,"подтверждение цели обычным зрением");
            field.ForgetSight(c);
            c.memory=0;
            c.facing=Vector3.forward;
            player.pos+=Vector3.forward*10;
            options.lampNoticeRange=0;
            Scan();
            Check(c.memory==0 && !c.visible,"реакция отключена в настройках");
            options.lampNoticeRange=65;
            Scan();
            Check(!c.visible && c.target==null && c.lightClue==LightClue.Lens,"попадание луча в спину на 10 м");
            report.AppendLine("PASS Фонарь на 40 м • яркость, день, направление, стена, пятно и линза через стекло, обычный контакт и свет в спину на 10 м");

            // За стеной оба луча проходят большую часть дистанции до преграды.
            player.pos-=Vector3.forward*30;
            c.memory=0;
            c.lightClue=LightClue.None;
            c.facing=Vector3.back;
            for(int i=1;i<2*ObserversPerSweep;i++)
            {
                var at=pos+new Vector3((i+1)%4-1,0,i/4)*1.5f;
                var a=new Creature {kind=Species.Human,id=i+1,root=i+1,facing=Vector3.back,position=at,spawn=at};
                Size(a);
                field.Wake(a);
            }
            Check(field.active.Count==2*ObserversPerSweep,"две группы наблюдателей");
            options.beamBrightness=100;
            field.ObserveLamp(new PlayerSight(player,options),options,1);
            Screen(52,5,true);
            var watch=new System.Diagnostics.Stopwatch();
            var samples=new double[300];
            for(int i=-60;i<samples.Length;i++)
            {
                watch.Restart();
                field.CheckLamp(SweepPeriod);
                watch.Stop();
                if(i>=0) samples[i]=watch.Elapsed.TotalMilliseconds;
            }
            int Noticed()=>field.active.FindAll(a=>a.lightClue==LightClue.Lens).Count;
            foreach(var a in field.active) Check(a.memory==0,"дальний свет за стеной");
            Screen(52,5,false);
            field.CheckLamp(SweepPeriod);
            Check(Noticed()==ObserversPerSweep,"первая группа после пролома");
            field.CheckLamp(.02f);
            Check(Noticed()==ObserversPerSweep,"выдержка между группами");
            field.CheckLamp(SweepPeriod);
            Check(Noticed()==field.active.Count,"вторая группа после пролома");
            Array.Sort(samples);
            report.AppendLine($"PASS Дальний свет за стеной • две группы по {ObserversPerSweep}, 300 проверок по одной группе • медиана {samples[150]:F3} мс, p95 {samples[284]:F3} мс, пик {samples[^1]:F3} мс");
        }
        finally { player.Dispose(); }
    }

    void CheckPlayerSight(StringBuilder report,ActorCombat combat)
    {
        void Check(bool ok,string label)
        {
            if(!ok) throw new InvalidOperationException("Обзор героя • "+label);
        }
        var saved=hero.pos;
        var rotation=hero.Visual.rotation;
        var panes=world.panes;
        var options=new RenderOptions {beamTilt=0};
        void Wall(int top)
        {
            for(int x=44;x<=52;x++)
            for(int y=5;y<23;y++)
            {
                int cell=world.Idx(x,y,34);
                if(world.g[cell]!=0) ops.Clear(cell);
                if(y<top) ops.Create(cell,1);
            }
        }
        try
        {
            hero.pos=new Vector3(48.5f,5,20.5f)*vs;
            hero.Visual.forward=Vector3.forward;
            var sight=new PlayerSight(hero,options);
            var edge=sight.origin+Quaternion.Euler(0,38,0)*Vector3.forward*8;
            Check(sight.Contains(edge) && !sight.Contains(sight.origin+new Vector3(8,0,8)) &&
                !sight.Contains(sight.origin+Vector3.forward*15),"границы и дальность");
            Check(sight.Overlaps(new Bounds(edge,Vector3.one*.01f),0) &&
                !sight.Overlaps(new Bounds(edge,Vector3.one*.01f),0,true) &&
                sight.Overlaps(new Bounds(edge,new Vector3(4,1,1)),0,true) &&
                !sight.Overlaps(new Bounds(sight.origin-Vector3.forward*6,Vector3.one),0),"габариты на краю луча");
            options.sightMargin=0;
            Check(!new PlayerSight(hero,options).Contains(edge),"настройка запаса");
            options.sightMargin=7;
            var high=sight.origin+new Vector3(0,7,5);
            hero.Aim(high-sight.origin,high);
            Check(!sight.Contains(high) && new PlayerSight(hero,options).Contains(high),"наведение вверх");
            hero.Aim(Vector3.zero);

            var pos=new Vector3(48.5f,5,48.5f)*vs;
            var c=new Creature {kind=Species.Human,id=1,root=1,position=pos,facing=Vector3.back,
                rifle=new Rifle(1,pos){holder=1}};
            Size(c);
            Wake(c);
            var body=c.body;
            bool Drawn()=>Array.Exists(body.Visual.GetComponentsInChildren<Renderer>(),r=>r.enabled && !r.forceRenderingOff);
            options.chestLight=false;
            combat.UpdateVisibility(new PlayerSight(hero,options));
            Check(!body.HiddenFromPlayer && Drawn(),"фонарь выключен");
            hero.Visual.forward=Vector3.back;
            var behind=hero.pos+Vector3.up*hero.height+Vector3.forward*2;
            options.sightRadius=2;
            var circle=new PlayerSight(hero,options);
            Check(circle.Contains(behind) && !circle.Illuminates(behind) &&
                !circle.Contains(behind+Vector3.forward*.01f),"круг от центра игрока, без света");
            options.sightRadius=0;
            Check(!new PlayerSight(hero,options).Contains(behind),"отключение круга");
            options.sightRadius=8;
            circle=new PlayerSight(hero,options);
            combat.UpdateVisibility(circle);
            Check(Drawn(),"круг за спиной без фонаря");
            Wall(23);
            combat.UpdateVisibility(circle);
            Check(!Drawn(),"круг не проходит сквозь стену");
            Wall(5);
            options.sightRadius=2.5f;
            Sense(c,.3f);
            combat.UpdateVisibility(new PlayerSight(hero,options));
            Check(c.visible && c.target==hero && body.HiddenFromPlayer && !Drawn() &&
                body.Visual.gameObject.activeInHierarchy,"независимое зрение врага за спиной");
            Check(!combat.Aim(new Ray(body.Bounds.center+Vector3.up*6,Vector3.down),out _,out _) &&
                combat.HasTarget(body.Bounds.center/vs,0),"нет автоприцеливания, физическая цель остаётся");
            if(body.Actor)
            {
                body.Actor.Rebuild();
                Check(!Drawn() && body.Actor.Surfaces.Count>0,"скрытая модель после пересборки");
            }
            hero.Visual.forward=Vector3.forward;
            Wall(23);
            combat.UpdateVisibility(sight);
            Check(!Drawn(),"сплошная стена");
            c.poseDelay=.125f;
            c.skippedMovement=Vector3.forward*.2f;
            Wall(14);
            combat.UpdateVisibility(sight);
            Check(Drawn() && c.poseDelay==0 && c.skippedMovement==Vector3.zero,
                "голова над укрытием и поза в первый видимый кадр");
            Wall(5);
            combat.UpdateVisibility(sight);
            Check(!body.HiddenFromPlayer && Drawn(),"снятие преграды");
            world.panes=new WindowPanes(world,new[]{new BoundsInt(44,5,34,9,18,1)});
            world.panes.Refresh();
            options.sightRadius=8;
            var unlit=new PlayerSight(hero,options);
            combat.UpdateVisibility(unlit);
            Check(!Drawn(),"целое стекло без света");
            combat.UpdateVisibility(sight);
            Check(Drawn(),"фонарь освещает цель через целое стекло");
            world.panes.Break(world.panes.active[0],null,Vector3.zero);
            combat.UpdateVisibility(unlit);
            Check(Drawn(),"выбитое стекло");
            report.AppendLine("PASS Обзор героя • круг, конус, наклон, стена, стекло, смена модели, прицел и независимость ИИ");
        }
        finally
        {
            world.panes=panes;
            Wall(5);
            while(active.Count>0) Sleep(active.Count-1);
            hero.Aim(Vector3.zero);
            hero.pos=saved;
            hero.Visual.rotation=rotation;
        }
    }

    void CheckDistance(StringBuilder report)
    {
        var saved=hero.pos;
        double time=clock.elapsed;
        try
        {
            SetActivity(1,null);
            var c=new Creature {kind=Species.Dog,id=1,root=1,intent=Intent.Return};
            Size(c);
            Vector3 Point(int x)=>new Vector3(x,5,45)*vs;
            hero.pos=Point(8);
            c.position=Point(24);
            if(DistanceBand(c)!=0) throw new InvalidOperationException("Ближняя зона");
            c.position=Point(48);
            if(DistanceBand(c)!=1) throw new InvalidOperationException("Средняя зона");
            c.position=Point(72);
            if(DistanceBand(c)!=2) throw new InvalidOperationException("Дальняя зона");
            Wake(c);
            c.position=c.body.pos=Point(120);
            c.path.Add(Point(122));
            c.path.Add(Point(121));
            Sleep(active.IndexOf(c));
            clock.elapsed+=vs*1.5f/WalkSpeed(c);
            Travel(c);
            if(Mathf.Abs(c.position.x-121.5f*vs)>.001f || c.path.Count!=1 || c.body!=null)
                throw new InvalidOperationException("Потерян маршрут при выгрузке");
            Alert(c,Point(42),10);
            clock.elapsed+=.5;
            Travel(c);
            if(c.path.Count!=0 || Mathf.Abs(c.position.x-121.5f*vs)>.001f)
                throw new InvalidOperationException("Старая цель после тревоги");
            c.intent=Intent.Pursue;
            c.memory=.5f*vs/WalkSpeed(c);
            c.asleepSince=clock.elapsed;
            c.path.Add(Point(122));
            c.path.Add(Point(121));
            clock.elapsed+=1;
            Travel(c);
            if(c.path.Count!=0 || Mathf.Abs(c.position.x-121*vs)>.001f)
                throw new InvalidOperationException("Движение после окончания поиска");
            report.AppendLine("Зоны NPC, сохранение пути, отмена по шуму и таймеру => PASS");
        }
        finally
        {
            SetActivity(-1,null);
            hero.pos=saved;
            clock.elapsed=time;
        }
    }

    void CheckTools(StringBuilder report)
    {
        var saved=hero.pos;
        foreach(var weapon in village.data.weapons)
        {
            if(weapon.id<=ToolKind.Rifle) continue;
            var origin=new Vector3(24.5f,5,44.5f)*vs;
            var c=new Creature {kind=Species.Human,id=1,root=1,position=origin,target=hero,
                visible=true,resident=new Resident {settings=village.data},
                tool=new Implement(1,weapon.id,origin)};
            Size(c);
            var b=c.body=CreateBody(c);
            try
            {
                b.pos=origin;
                hero.life.Reset();
                hero.pos=origin+Vector3.right*(b.radius+hero.radius+(weapon.inner+weapon.reach)*.5f);
                if(!CanReach(c,hero)) throw new InvalidOperationException("С14 нет контакта "+weapon.id);
                if(b.Actor && b.Actor.model.rig?.MainPoint(b.Actor.model)?.mounted!=ToolModel(weapon.id))
                    throw new InvalidOperationException("С13 хват "+weapon.id);
                float delay=0;
                bool Step(float dt)=>b.Strike(dt,hero,CanReach(c,hero),ref delay,c.attackDelay,Windup(c),StrikeDot(c));
                if(Step(.02f) || !b.WindingUp || !Step(weapon.windup+.23f) || Step(.1f))
                    throw new InvalidOperationException("С14 фаза "+weapon.id);
                HitOpponent(c,hero,.02f);
                Same(hero.life.LastLoss,weapon.damage,"С14 урон");
                Same(hero.life.impulse.x,weapon.push,"С14 импульс");
                b.BreakStrike();
                delay=0;
                Step(.02f);
                // Преграда на линии удара, в том числе когда цель ниже нападающего.
                var cell=Vector3Int.FloorToInt((b.Bounds.center+hero.Bounds.ClosestPoint(b.Bounds.center))*.5f/vs);
                int idx=world.Idx(cell.x,cell.y,cell.z);
                ops.Create(idx,1);
                bool blocked=Step(weapon.windup+.03f);
                ops.Clear(idx);
                if(blocked) throw new InvalidOperationException("С14 через стену "+weapon.id);
                int Put(Vector3 point,string material)
                {
                    var p=Vector3Int.FloorToInt(point/vs);
                    int k=world.Idx(p.x,p.y,p.z);
                    ops.Create(k,(byte)library.materials.FindIndex(m=>m.name==material));
                    return k;
                }
                var offset=Vector3.right*(b.radius+(weapon.inner+weapon.reach)*.5f);
                if(c.Weapon==ToolKind.Axe)
                {
                    b.BreakStrike();
                    c.memory=2;c.lastSeen=hero.pos;c.intent=Intent.Pursue;
                    var from=Vector3Int.RoundToInt(b.pos/vs-NodeOffset(c));
                    b.pos=c.position=CellCenter(c,from);
                    c.cut=c.passage=new Passage { action=Intent.Chop,from=from,axis=Vector3Int.right };
                    var point=((Vector3)Front(from,Vector3Int.right,Width(c),Width(c)/2)+Vector3.one*.5f)*vs;
                    point.y+=Mathf.Floor(b.height/vs)*vs;
                    int wood=Put(point,"Wood");
                    ResetSurvey();
                    delay=0;
                    b.Strike(.01f,null,false,ref delay,c.attackDelay,Windup(c),StrikeDot(c),ChopDestination(c));
                    if(!b.WindingUp || world.g[wood]==0) throw new InvalidOperationException("С16 нет замаха");
                    b.Strike(weapon.windup+.01f,null,false,ref delay,c.attackDelay);
                    if(!b.ContactFrame) throw new InvalidOperationException("С16 нет контакта");
                    HitLandscape(c);
                    if(world.g[wood]!=0) throw new InvalidOperationException("С16 дерево");
                    int stone=Put(point,"Stone");
                    HitLandscape(c);
                    if(world.g[stone]==0) throw new InvalidOperationException("С16 камень");
                    ops.Clear(stone);
                }
                if(c.Weapon==ToolKind.Scythe)
                {
                    int grass=Put(b.pos+offset,"Grass");
                    HitLandscape(c);
                    if(world.g[grass]!=0) throw new InvalidOperationException("С16 трава");
                }
            }
            finally { b.Dispose(); hero.life.Reset(); hero.pos=saved; }
        }
        report.AppendLine("PASS С14 шесть контактов, импульс, низкая частота кадров и преграда");
        var table=new VillagePlan.StreetPlace {center=new Vector3Int(22,4,36),approach=new Vector3Int(33,4,43)};
        var group=new Company {place=table,id=-1,from=0,to=24};
        groups.Add(group);
        var top=table.Top;
        int target=world.Idx(top.x,top.y,top.z);
        ops.Create(target,(byte)library.materials.FindIndex(m=>m.name=="Wood"));
        CheckMeetings();
        if(group.cancelled) throw new InvalidOperationException("С16 стол недоступен");
        ops.Clear(target);
        CheckMeetings();
        groups.Remove(group);
        if(!group.cancelled) throw new InvalidOperationException("С16 встреча без стола");
        report.AppendLine("PASS С16 топор, дерево, камень, трава под косой и разрушение стола");
    }

    void CheckDives(StringBuilder report,ActorCombat combat)
    {
        void Check(bool ok,string label)
        {
            if(!ok) throw new InvalidOperationException("Вороны • "+label);
        }
        var start=new Vector3(48.5f,5,40.5f)*vs;
        const float dt=.02f;
        Creature Bird(int id,Vector3 direction,bool legacy=false)
        {
            var bird=new Creature {kind=Species.Crow,id=id,root=id,facing=-direction,legacyDamage=legacy,
                position=start+direction*5+Vector3.up*5};
            Size(bird);
            bird.spawn=bird.position;
            Wake(bird);
            Sense(bird,dt);
            return bird;
        }
        void Reset()
        {
            while(active.Count>0) Sleep(active.Count-1);
            while(corpses.Count>0) UnloadCorpse(corpses.Count-1);
            hero.life.Reset();
            hero.pos=start;
            diveDelay=0;
            refresh=0;
        }
        Reset();
        var first=Bird(1,Vector3.forward);
        var second=Bird(2,Vector3.right);
        for(int i=0;i<30;i++) Tick(dt);
        Check(first.diving && !second.diving && hero.life.HP==hero.life.Max,"очерёдность стаи");
        hero.pos+=Vector3.right*2;
        for(int i=0;i<55;i++) Tick(dt);
        Check(hero.life.HP==hero.life.Max && first.climb>0 && first.position.y>start.y+3,
            "уход с линии и набор высоты после промаха");
        Reset();
        first=Bird(3,Vector3.forward);
        for(int i=0;i<85;i++) Tick(dt);
        Check(hero.life.HP==hero.life.Max-first.force && !first.diving && first.climb>0,
            "один контакт за пролёт");
        Reset();
        // The HP fixture still requires a lethal kick. With voxel wounds the
        // same boot can hit peripheral tissue without destroying the core.
        first=Bird(4,Vector3.forward,legacy:true);
        for(int i=0;i<30;i++) combat.Step(dt);
        hero.BeginKick();
        for(int i=0;i<20;i++) combat.Step(dt);
        Check(first.life.Dead && first.life.Last.source=="Пинок" && hero.life.HP==hero.life.Max,
            "пинок во время снижения");
        Reset();
        first=Bird(4,Vector3.forward);
        for(int i=0;i<30;i++)combat.Step(dt);
        hero.BeginKick();
        for(int i=0;i<20;i++)combat.Step(dt);
        Check(first.life.UsesTissue && first.life.Last.source=="Пинок" && first.life.LastLoss>0 &&
            first.life.HitVersion==1 && hero.life.HP==hero.life.Max,"пинок по тканям во время снижения");
        Reset();
        first=Bird(5,Vector3.forward);
        Scare(first,80,hero.pos);
        for(int i=0;i<20;i++) Tick(dt);
        Check(first.morale.fleeing && !first.diving && first.position.y>start.y+3 &&
            first.Objective==Purpose.Survive,"побег в воздухе без пикирования");
        Reset();
        report.AppendLine("PASS ИИ16 спасение вороны в полёте");
        foreach(var kind in new[]{Species.Cat,Species.Dog,Species.Bull,Species.Cow,Species.Horse})
        {
            var animal=new Creature {kind=kind,id=1,root=1,position=start+Vector3.forward*4};
            Size(animal);
            Wake(animal);
            var b=animal.body;
            var size=Vector3.Scale(BlockModelActor.ModelBounds(b.Actor.model).size,b.Visual.localScale)*b.Actor.ModelUnit;
            Check(Mathf.Abs(size.y-b.height)<.001f && size.x<=2*b.radius+.001f && size.z>size.y &&
                (kind!=Species.Cat || size.y<=hero.height*.2f) &&
                (kind!=Species.Bull || size.y<hero.height && size.z>hero.height),"габариты "+kind);
            Reset();
        }
        report.AppendLine("PASS Пикирование по одному, отлёт после удара и промаха, пинок и габариты животных");
    }

    void CheckDecisions(StringBuilder report,PlayerController extra)
    {
        void Check(bool ok,string label)
        {
            if(!ok) throw new InvalidOperationException("Поведение • "+label);
        }
        Vector3 Pos(int x,int z) => new Vector3(x+.5f,5,z+.5f)*vs;
        void Wall(int x,int z0,int z1,int height)
        {
            for(int z=z0;z<=z1;z++)
            for(int y=5;y<21;y++)
            {
                int i=world.Idx(x,y,z);
                if(world.g[i]!=0) ops.Clear(i);
                if(y<5+height) ops.Create(i,1);
            }
        }
        hero.pos=Pos(64,40);
        var c=new Creature {kind=Species.Human,id=1,root=1,skill=Skill.Hunter,position=Pos(33,40)};
        Size(c);
        c.spawn=c.position;
        all.Add(c);
        Wake(c);
        Check(c.body!=null,"Старт наблюдателя");
        extra.pos=Pos(33,54);
        opponents.Add(extra);
        Sense(c,.3f);
        Check(c.target==extra,"Ближняя цель");
        extra.life.Hit(new ActorHit(1000,DamageType.Physical,"Стенд"));
        Sense(c,.01f);
        Check(c.target==hero,"Выбор после смерти цели");
        var remembered=c.lastSeen;
        Wall(42,30,50,16);
        hero.pos=Pos(69,44);
        Sense(c,.25f);
        Check(!c.visible && c.lastSeen==remembered && c.target==null,"Память за стеной");
        Noise(Pos(48,39),20);
        Check(c.lastSeen==Pos(48,39),"Шум");
        Destination(c,.1f);
        Sense(c,c.memory+.01f);
        Check(c.memory==0,"нет продления без продвижения");
        Noise(Pos(48,39),20);
        Destination(c,.1f);
        c.position=c.body.pos=Pos(39,39);
        Sense(c,c.memory+.01f);
        Check(c.memory>1.5f && c.memory<=1.6f && c.target==null && c.lastSeen==Pos(48,39),
            "дойти до прежней отметки без обнаружения игрока за стеной");
        Sense(c,1.7f);
        Check(c.memory==0,"подход продлён только один раз");
        c.position=c.body.pos=c.spawn;
        report.AppendLine("PASS ИИ04 подход к шуму только при продвижении и без продления по кругу");
        Alert(c,c.position,8);
        Destination(c,.1f);
        Check(c.intent==Intent.Search,"Осмотр последней точки");
        Sense(c,10);
        Destination(c,.1f);
        Check(c.intent==Intent.Idle,"Завершение поиска");

        // П-образная преграда. Первый полезный шаг отдаляет от цели.
        for(int x=27;x<42;x++) { Wall(x,30,30,16);Wall(x,50,50,16); }
        c.goal=Pos(56,40);
        Plan(c);
        Check(c.path.Count>0 && c.path.Exists(p=>p.x<Pos(27,40).x) &&
            (c.path[0]-c.goal).magnitude<vs,"Выход из тупика, длина "+c.path.Count);
        var origin=c.position;
        void Move(int frames)
        {
            for(int i=0;i<frames;i++)
            {
                ProcessRoutes();
                c.routeDelay-=.025f;
                var dir=Steer(c,c.goal,.025f,false);
                c.body.Step(.025f,0,vs,dir.x,dir.z,false);
                c.position=c.body.pos;
                if((c.position-c.goal).magnitude<.15f) break;
            }
        }
        Move(440);
        Check((c.position-c.goal).magnitude<.3f,"Физический обход тупика, позиция "+c.position/vs);
        c.body.pos=c.position=origin;
        Plan(c);
        var length=c.path.Count;
        Wall(42,37,43,0);
        c.routeDelay=0;
        Move(150);
        Check((c.position-c.goal).magnitude<.3f && length>30,"Сокращение пути после пролома");
        c.body.pos=c.position=origin;
        for(int x=27;x<42;x++) { Wall(x,30,30,0);Wall(x,50,50,0); }
        Wall(42,0,95,16);
        Wall(42,39,41,0);
        Plan(c);
        Check(!c.path.Exists(p=>p.x>=42*vs),"Слишком узкая щель");
        var chick=new Creature {kind=Species.Chick,id=2,root=2,position=Pos(25,40),goal=Pos(56,40)};
        Size(chick);
        Wake(chick);
        Plan(chick);
        Check(chick.path.Count>0 && (chick.path[0]-chick.goal).magnitude<vs,"Проход цыплёнка");
        Sleep(active.IndexOf(chick));
        Wall(42,0,95,1);
        Plan(c);
        Check(c.path.Exists(p=>p.y>origin.y+.5f*vs) && c.path[0].x>42*vs,"Ступень");
        Wall(42,0,95,0);
        report.AppendLine("PASS Выбор цели, потеря контакта, слух, поиск, тупик, размер прохода, ступень, пролом");

        c.rifle=new Rifle(1,c.position){holder=c.id};
        c.mount?.SetVisible(true);
        // Цель должна пережить оба выстрела до проверки ухода в укрытие и перезарядки.
        hero.life.settings.maxHP=300;
        hero.life.Reset();
        hero.pos=Pos(64,40);
        c.think=0;
        Sense(c,.15f);
        var goal=hero.pos;
        void FireFor(float time)
        {
            for(int i=0;i<Mathf.RoundToInt(time*50);i++)
            {
                TickRifle(c,.02f);
                AdvanceDecision(c,.02f);
                c.cooldown-=.02f;
                Armed(c,(hero.pos-c.position).magnitude,ref goal);
                shooter.Shots.Step(.02f);
            }
        }
        Wall(42,25,55,16);
        FireFor(.36f);
        Check(c.shots==0,"Выстрел сквозь появившуюся стену");
        Check(shooter.Shots.FlashCount==0,"Вспышка без выстрела");
        Wall(42,25,55,0);
        var ally=new Creature {kind=Species.Human,id=4,root=4,position=Pos(49,40)};
        Size(ally);
        Wake(ally);
        c.tacticTime=0;
        FireFor(.8f);
        Check(c.shots==0 && c.intent==Intent.Reposition,"Союзник в створе");
        c.goal=goal;
        Move(50);
        Check(Flat(c.position-origin).magnitude>.8f && FireLane(c,Shoulder(c.body),c.aimPoint),
            "Смена позиции не открыла линию огня");
        c.body.pos=c.position=origin;
        c.body.Step(0,0,vs,0,0,false);
        Sleep(active.IndexOf(ally));
        FireFor(.02f);
        Check(c.shots==1 && c.rifle.rounds==1,"Задержка первого выстрела");
        Check(shooter.Shots.FlashCount==1,"Вспышка стрелка");
        FireFor(.88f);
        Check(c.shots==2 && c.rifle.rounds==0 && c.rifle.reload>0 && hero.life.HP is 200 or 100,
            $"Два выстрела и урон, выстрелов {c.shots}, HP {hero.life.HP}, намерение {c.intent}");
        // Высокий простенок сбоку от линии огня. За ним есть защищённое место.
        Wall(40,28,37,16);
        Wall(40,43,52,16);
        c.tacticTime=0;
        FireFor(.02f);
        Check(c.intent==Intent.Cover && !Clear(c.aimPoint,goal+Vector3.up*(c.body.height*.55f),true),
            "Нет укрытия при перезарядке");
        Wall(40,28,37,0);
        Wall(40,43,52,0);
        FireFor(.98f);
        Check(c.shots==2 && c.rifle.rounds==0,"Третий выстрел без перезарядки");
        FireFor(1.05f);
        Check(c.shots==3 && c.rifle.rounds==1,"Завершение перезарядки");
        hero.life.settings.maxHP=100;
        hero.life.Reset();
        report.AppendLine("PASS Выстрел после освобождения линии, запрет через стену, союзник в створе, попадание, два ствола и перезарядка");
        CompareTraining(c,report);
        c.requested=true;
        requests.Enqueue(c);
        Sleep(active.IndexOf(c));
        ProcessRoutes();
        Check(!c.requested && c.target==null && c.path.Count==0 && !c.visible,"Ссылки после выгрузки");
        Wake(c);
        c.memory=0;
        c.rest=0;
        Destination(c,.1f);
        Destination(c,.1f);
        Check(c.intent==Intent.Patrol,"Обход в покое");
        report.AppendLine("PASS Укрытие при заряжании, сброс пути при выгрузке и обход в покое");

        Sleep(active.IndexOf(c));
        hero.pos=Pos(65,40);
        Creature Member(Species kind,int id,int x,int z)
        {
            var a=new Creature {kind=kind,id=id,root=id,pack=7,position=Pos(x,z)};
            Size(a);
            a.spawn=a.position;
            Wake(a);
            Check(a.body!=null,"Место для "+kind);
            a.facing=Vector3.right;
            Sense(a,.1f);
            AdvanceDecision(a,.6f);
            return a;
        }
        var caller=Member(Species.Human,101,12,40);
        var listener=Member(Species.Human,102,76,40);
        var copy=Member(Species.Human,103,20,40);
        copy.root=listener.root;
        caller.company=listener.company=copy.company=4;
        all.Add(listener);
        listener.visible=false;listener.target=null;listener.memory=0;
        CountCompany(caller);
        Check(caller.friends==1,"Двойной счёт одного знакомого");
        Wall(41,32,49,16);
        Signal(caller);
        Check(listener.heard==0,"Дальний окрик за стеной");
        Wall(41,32,49,0);
        Signal(caller);
        Check(listener.heard!=0 && listener.lastSeen==caller.position && !listener.visible &&
            listener.target==null,"Окрик передал цель");
        all.Clear();
        while(active.Count>0) Sleep(active.Count-1);
        report.AppendLine("PASS С15 окрик, изоляция, один товарищ в двух телах");
        var leader=Member(Species.Wolf,11,30,40);
        var left=Member(Species.Wolf,12,30,32);
        var right=Member(Species.Wolf,13,30,48);
        Formation(leader);Formation(left);Formation(right);
        Behave(leader,.02f);
        Behave(left,.02f);
        Behave(right,.02f);
        Check(leader.intent==Intent.Pursue && left.intent==Intent.Flank && right.intent==Intent.Flank &&
            (left.goal.z-hero.pos.z)*(right.goal.z-hero.pos.z)<0,"Фланги волков");
        while(active.Count>0) Sleep(active.Count-1);
        var cow=Member(Species.Cow,21,30,40);
        var calf=Member(Species.Calf,22,44,40);
        Behave(cow,.02f);
        Check(cow.intent==Intent.Guard && cow.goal.x>calf.position.x && cow.goal.x<hero.pos.x,"Защита телёнка");
        Wall(53,22,58,16);
        hero.pos=Pos(65,47);
        Sense(cow,.2f);
        Sense(calf,.2f);
        Behave(cow,.02f);
        Check(!cow.visible && !calf.visible && cow.lastSeen!=hero.pos && calf.lastSeen!=hero.pos,
            "Стадо следит через стену");
        report.AppendLine("PASS Вожак и два фланга, защита телёнка и потеря видимости стада");

        // Единый прогон без ручного вызова Sense/Armed и задания ролей.
        while(active.Count>0) Sleep(active.Count-1);
        all.Clear();
        Wall(53,22,58,0);
        shooter.Clear();
        hero.life.settings.maxHP=2000;
        hero.life.Reset();
        hero.pos=Pos(66,48);
        Creature Fighter(Species kind,int id,int x,int z)
        {
            var a=new Creature {kind=kind,id=id,root=id,position=Pos(x,z),
                facing=Vector3.right,skill=Skill.Hunter};
            Size(a);
            a.spawn=a.position;
            if(a.Person) a.rifle=new Rifle(id,a.position){holder=id};
            all.Add(a);
            return a;
        }
        var first=Fighter(Species.Human,40,26,38);
        var second=Fighter(Species.Human,42,26,58);
        var dog=Fighter(Species.Dog,43,23,48);
        dog.owner=first.root;
        Wall(32,45,51,16);
        int shotsInMotion=0,coverFire=0,bites=0;
        int firstShot=-1,secondShot=-1;
        bool passed=false,split=false,contact=false,hit=false;
        float firstPath=0,secondPath=0;
        const float delta=.025f;
        for(int frame=0;frame<240;frame++)
        {
            var before=first.position;
            var other=second.position;
            int n=first.shots,m=second.shots;
            hero.pos=Pos(66,48)+Vector3.forward*(Mathf.Sin(frame*delta*1.6f)*1.5f);
            float hp=hero.life.HP;
            Tick(delta);
            if(n!=first.shots && first.rifle.rounds==0)
                Check(first.intent is Intent.Reload or Intent.Cover,"второй выстрел сразу переводит к зарядке");
            if(hero.life.HP<hp && hero.life.Last.source=="Атака заражённого") bites++;
            hp=hero.life.HP;
            shooter.Shots.Step(delta);
            if(hero.life.HP<hp && hero.life.Last.source=="Пуля") hit=true;
            float walk=Flat(first.position-before).magnitude,strafe=Flat(second.position-other).magnitude;
            firstPath+=walk;
            secondPath+=strafe;
            if(frame==0) Check(first.shots==0 && second.shots==0,"выстрел в кадре обнаружения");
            if(firstShot<0 && first.shots>0) firstShot=frame;
            if(secondShot<0 && second.shots>0) secondShot=frame;
            contact|=!dog.visible && dog.memory>0 && dog.caller==first.id &&
                dog.lastSeen==dog.callOrigin && dog.lastSeen!=hero.pos;
            if(frame>0 && n!=first.shots && walk>.02f) shotsInMotion++;
            if(frame>0 && m!=second.shots && strafe>.02f) shotsInMotion++;
            if(m!=second.shots && first.rifle.rounds==0) coverFire++;
            if(first.position.z<first.spawn.z-.6f && second.position.z>second.spawn.z+.6f) split=true;
            if(dog.position.x>36*vs && dog.visible) passed=true;
        }
        string stats=$"БОЙ 6 с — выстрелы {first.shots}+{second.shots}, на ходу после первого такта {shotsInMotion}, прикрытие {coverFire}, путь {firstPath:F1}/{secondPath:F1}, укусы {bites}, сигнал {contact}, обход {passed}, разошлись {split}, попадание {hit}";
        report.AppendLine(stats);
        Check(firstShot*delta>=Reaction(first) && firstShot*delta<.5f &&
            secondShot*delta>=Reaction(second) && secondShot*delta<.5f,
            $"задержки первого выстрела {firstShot*delta:F3} с и {secondShot*delta:F3} с");
        report.AppendLine($"PASS ИИ02 первый выстрел через {firstShot*delta:F3} с и {secondShot*delta:F3} с");
        Check(contact && passed && bites>0,"Взаимодействие пса с хозяином. "+stats);
        Check(split && shotsInMotion>=2 && coverFire>0 && hit && firstPath>3 && secondPath>3,
            "Взаимодействие стрелков. "+stats);
        var victim=first.body;
        var rifle=first.rifle;
        first.life.Hit(new ActorHit(5000,DamageType.Physical,"Стенд"));
        Tick(delta);
        Check(first.body==null && !second.support && second.wing==0,"Потеря прикрываемого");
        Check(!active.Contains(first) && first.fallen.Visible && rifle.holder==0 &&
            (!victim.Actor || victim.Actor.WeaponHidden),"Тело осталось в бою или с ружьём");
        for(int i=0;i<100 && !first.fallen.Sleeping;i++) Tick(delta);
        float bottom=float.PositiveInfinity;
        if(!victim.Actor)bottom=victim.Visual.GetComponent<Renderer>().bounds.min.y;
        else foreach(var part in victim.Actor.Surfaces.Values)
        {
            if(!part || !part.sharedMesh || !part.gameObject.activeSelf)continue;
            var box=part.sharedMesh.bounds;
            var m=part.transform.localToWorldMatrix;
            var e=box.extents;
            bottom=Mathf.Min(bottom,m.MultiplyPoint3x4(box.center).y-
                Mathf.Abs(m.m10)*e.x-Mathf.Abs(m.m11)*e.y-Mathf.Abs(m.m12)*e.z);
        }
        Check(first.fallen.Resting && first.fallen.Center.y<5*vs+victim.height*.42f &&
            Mathf.Abs(bottom-5*vs)<.002f,$"Тело на земле, низ {bottom}, центр {first.fallen.Center}");
        UnloadCorpse(corpses.IndexOf(first));
        refresh=0;
        Tick(delta);
        Check(first.fallen.Visible && first.body==null && !active.Contains(first) && corpses.Count==1,
            "Повторная загрузка тела без оживления");
        report.AppendLine("PASS Вспышка стрелка, падение, освобождение ружья и повторная загрузка тела");
        report.AppendLine("PASS Бой с движущейся целью, связь, обход, стрельба на ходу, прикрытие, потеря товарища");
    }

    void CompareTraining(Creature c,StringBuilder report)
    {
        // Одинаковая дистанция 9 м и поперечное движение со скоростью 4 м/с.
        int hunter=0,drunk=0;
        var start=Shoulder(c.body);
        foreach(Skill skill in Enum.GetValues(typeof(Skill)))
        {
            c.skill=skill;
            int hits=0;
            for(int i=0;i<64;i++)
            {
                c.shots=i;
                shooter.Clear();
                hero.life.Reset();
                hero.pos=c.position+Vector3.right*9;
                c.aimPoint=hero.Bounds.center;
                c.observedSpeed=Vector3.forward*(i%2==0?4:-4);
                var estimated=Lead(c,start,out _);
                var launch=Scatter(c,(estimated-start).normalized,village.Seed);
                shooter.EnemyShot(c.id,start/vs,default,launch,estimated/vs);
                for(int step=0;step<40 && shooter.Shots.Count>0;step++)
                {
                    hero.pos+=c.observedSpeed*.01f;
                    shooter.Shots.Step(.01f);
                }
                if(hero.life.Dead) hits++;
                else if(hero.life.HP<hero.life.Max) throw new InvalidOperationException("Неполный урон патрона жителя");
            }
            if(skill==Skill.Hunter) hunter=hits;
            if(skill==Skill.Drunk) drunk=hits;
            report.AppendLine($"Стрельба {skill} — {hits}/64 по движущейся мишени");
        }
        hero.life.Reset();
        if(hunter<=drunk || hunter<45) throw new InvalidOperationException("Упреждение и разброс");
        report.AppendLine("PASS Упреждение и разброс на движущейся мишени");
    }
}
