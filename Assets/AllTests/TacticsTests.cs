using System;
using System.Text;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Учитываем только окончательное действие за кадр. Поворот измеряем
    // по фактическому смещению, отбрасывая остановки и дрожание на месте.
    internal sealed class MotionTrace
    {
        Intent last;
        Vector3 origin,direction;
        double since,sample;
        internal int changes,shortActions,reversals;
        bool started;

        internal void Record(Creature c,double now)
        {
            if(!started)
            {
                started=true;
                last=c.intent;
                since=sample=now;
                origin=c.position;
                return;
            }
            if(last!=c.intent)
            {
                if(changes>0 && now-since<.35) shortActions++;
                changes++;
                last=c.intent;
                since=now;
            }
            if(now-sample<.0999) return;
            var delta=Flat(c.position-origin);
            var heading=delta.sqrMagnitude>.04f*.04f ? delta.normalized : default;
            if(Vector3.Dot(heading,direction)<0) reversals++;
            direction=heading;
            sample=now;
            origin=c.position;
        }
    }

    void CheckTactics(StringBuilder report,ActorCombat combat)
    {
        const float dt=.025f;
        var saved=hero.pos;
        var savedRefresh=refresh;
        Vector3 Pos(int x,int z)=>new Vector3(x+.5f,5,z+.5f)*vs;
        void Check(bool ok,string detail)
        {
            if(!ok) throw new InvalidOperationException("Тактика • "+detail);
        }
        void ClearStand()
        {
            while(active.Count>0) Sleep(active.Count-1);
            ProcessRoutes();
            hero.pos=Pos(63,48);
            hero.life.Reset();
        }
        Creature AddFighter(int id,int x,int z,Species kind=Species.Dog)
        {
            var a=new Creature {id=id,root=id,kind=kind,position=Pos(x,z),spawn=Pos(x,z),facing=Vector3.right};
            Size(a);
            Wake(a);
            Check(a.body!=null,"место участника "+id);
            Sense(a,dt);
            return a;
        }
        void Wall(bool solid)
        {
            for(int y=5;y<21;y++)
            for(int z=24;z<=49;z++)
            {
                int k=world.Idx(44,y,z);
                if(solid) ops.Create(k,1);
                else ops.Clear(k);
            }
        }
        try
        {
            ClearStand();
            var rotation=hero.Visual.rotation;
            try
            {
                var options=new RenderOptions();
                hero.Visual.forward=Vector3.left;
                var sight=new PlayerSight(hero,options);
                ObserveLamp(sight,options,1);
                var hunter=AddFighter(2,30,48,Species.Human);
                Check(hunter.body.HiddenFromPlayer,"при загрузке ждём первой проверки видимости");
                combat.UpdateVisibility(sight);
                Check(!hunter.body.HiddenFromPlayer && hunter.visible,"начало погони в луче");
                var heading=Vector3.right;
                hunter.intent=Intent.Pursue;
                for(int x=29;x<=38;x++)
                for(int y=5;y<21;y++) ops.Create(world.Idx(x,y,52),1);
                try
                {
                    EvadeSight(hunter,dt,8,Reach(hunter),ref heading);
                    Check(heading==Vector3.right,"нет рывка от короткого взмаха");
                    EvadeSight(hunter,Reaction(hunter),8,Reach(hunter),ref heading);
                    Check(heading.z<0 && heading.x>0,"свободная сторона при стене справа");
                    Check(FailedSide(hunter,-1) && hunter.decision.side==1,"память о неудачной стороне");
                }
                finally
                {
                    for(int x=29;x<=38;x++)
                    for(int y=5;y<21;y++) ops.Clear(world.Idx(x,y,52));
                    hunter.tactics=default;
                }
                ClearStand();
                hunter=AddFighter(2,30,48,Species.Human);
                combat.UpdateVisibility(sight);
                float exit=-1;
                bool resumed=false;
                for(int i=1;i<=280 && hero.life.HP==hero.life.Max;i++)
                {
                    Tick(dt);
                    combat.UpdateVisibility(sight);
                    if(exit<0 && hunter.body.HiddenFromPlayer && hunter.visible &&
                        hunter.intent==Intent.EvadeSight) exit=i*dt;
                    if(exit>0 && hunter.decision.cause==DecisionCause.Resume &&
                        hunter.intent==Intent.Pursue && hunter.decision.plan==Intent.Pursue) resumed=true;
                }
                Check(exit>0 && resumed && hero.life.HP<hero.life.Max,"выход из конуса с возвратом к погоне и ударом");
                report.AppendLine($"PASS Уход из поля зрения через {exit:F2} с, затем удар по герою");

                ClearStand();
                var rifleman=AddFighter(4,38,65,Species.Human);
                rifleman.rifle=new Rifle(1,rifleman.position){holder=rifleman.id,rounds=2};
                rifleman.skill=Skill.Farmer;
                rifleman.strafeSide=1; // Привычный шаг привёл бы ближе к оси луча.
                combat.UpdateVisibility(sight);
                var goal=hero.pos;
                Strafe(rifleman,Vector3.Distance(hero.pos,rifleman.position),ref goal);
                var shoulder=Shoulder(rifleman.body)+goal-rifleman.position;
                Check(!rifleman.body.HiddenFromPlayer && rifleman.intent==Intent.Strafe &&
                    !sight.Contains(shoulder) && FireLane(rifleman,shoulder,rifleman.aimPoint),
                    "стрелок выбрал выход за край с линией огня");
                report.AppendLine("PASS Запасная сторона у стены, стрелок уходит за край с линией огня");

                // На симметричном участке шаг в другую сторону даёт лишь
                // небольшую прибавку. После удержания он снова допустим.
                heroSight=default;
                int chosen=rifleman.decision.side;
                rifleman.strafeSide=-chosen;
                rifleman.tacticTime=0;
                Strafe(rifleman,Vector3.Distance(hero.pos,rifleman.position),ref goal);
                Check(chosen!=0 && rifleman.decision.side==chosen,"нет мгновенного разворота стрелка");
                AdvanceDecision(rifleman,Commitment(rifleman)+.1f);
                rifleman.strafeSide=-chosen;
                rifleman.tacticTime=0;
                Strafe(rifleman,Vector3.Distance(hero.pos,rifleman.position),ref goal);
                Check(rifleman.decision.side==-chosen,"разрешено заменить сторону после удержания");
                report.AppendLine("PASS ИИ03 устойчивый шаг стрелка при близких оценках позиций");

                ClearStand();
                var gunner=AddFighter(27,30,48,Species.Human);
                gunner.rifle=new Rifle(1,gunner.position){holder=gunner.id};
                gunner.skill=Skill.Hunter;
                AdvanceDecision(gunner,1);
                var startGun=gunner.position;
                float gunRange=(hero.pos-startGun).magnitude;
                // Как у стола на улице: преграда исключает все точки для
                // выстрела, но вдоль неё есть место для бокового шага.
                for(int y=5;y<21;y++)
                for(int z=24;z<=72;z++) ops.Create(world.Idx(47,y,z),1);
                try
                {
                    goal=Destination(gunner,dt);
                    Armed(gunner,gunRange,ref goal);
                    var step=goal;
                    Check(gunner.intent==Intent.Strafe && step!=startGun && gunner.shots==0,
                        "боковой шаг при закрытой линии");
                    gunner.body.pos=gunner.position=Vector3.MoveTowards(startGun,step,.55f);
                    for(int i=0;i<20;i++)
                    {
                        TickRifle(gunner,dt);
                        AdvanceDecision(gunner,dt);
                        ChooseApproach(gunner);
                        goal=Destination(gunner,dt);
                        if(i%2==0) Armed(gunner,gunRange,ref goal);
                        else Armed(gunner,100,ref goal);
                        Check(goal==step && gunner.intent==Intent.Strafe &&
                            gunner.decision.plan==Intent.Strafe && gunner.shots==0,
                            "не возвращаться к месту неудачного поиска на границе дальности");
                    }
                    Check(gunner.decision.remaining<Commitment(gunner)-.4f,"удержание не продлевается каждый кадр");
                }
                finally
                {
                    for(int y=5;y<21;y++)
                    for(int z=24;z<=72;z++) ops.Clear(world.Idx(47,y,z));
                }
                gunner.tacticTime=0;
                RifleMove(gunner,gunRange,true,true,ref goal);
                Check(gunner.intent==Intent.Reposition,"выход на доступную линию огня");
                var reached=goal;
                gunner.body.pos=gunner.position=reached;
                RifleMove(gunner,gunRange,true,true,ref goal);
                gunner.body.pos=gunner.position=reached+Vector3.forward*.6f;
                RifleMove(gunner,gunRange,true,false,ref goal);
                Check(!gunner.decision.firePoint.HasValue && goal==gunner.position,
                    "сдвиг после достижения точки не возвращает к ней");
                TickRifle(gunner,.7f);
                gunner.rifle.rounds=1;
                gunner.cooldown=dt;
                RifleMove(gunner,gunRange,true,false,ref goal);
                Check(gunner.intent==Intent.Reposition && goal==gunner.position,
                    "не начинать боковой шаг за кадр до второго выстрела");
                gunner.cooldown=0;
                RifleMove(gunner,gunRange,true,false,ref goal);
                Check(gunner.intent==Intent.Strafe && goal!=reached,"после завершения разрешён следующий шаг");
                gunner.rifle.rounds=2;
                ForgetSight(gunner);
                Check(!gunner.decision.firePoint.HasValue && gunner.tacticTime==0,"забыть шаг вместе с целью");
                report.AppendLine("PASS ИИ07 одна точка стрелка, закрытая линия, сдвиг, повторный выбор и потеря цели");

                gunner.position=gunner.body.pos=startGun;
                gunner.think=0;
                Sense(gunner,dt);
                AdvanceDecision(gunner,1);
                gunner.intent=Intent.Pursue;
                var lastContact=gunner.lastSeen;
                Wall(true);
                try
                {
                    hero.pos+=Vector3.right;
                    Sense(gunner,gunner.think+dt);
                    Behave(gunner,dt);
                    Check(!gunner.visible && gunner.target==null && gunner.intent==Intent.Pursue &&
                        gunner.goal==lastContact && gunner.shots==0,
                        $"сближение по отметке • видит {gunner.visible}, {gunner.intent}, цель {gunner.goal}, отметка {lastContact}");
                }
                finally { Wall(false); }
                Sense(gunner,.2f);
                Behave(gunner,dt);
                Check(gunner.visible && gunner.decision.delay>0 && gunner.intent==Intent.Pursue &&
                    gunner.shots==0,"оценка на ходу без преждевременного выстрела");
                AdvanceDecision(gunner,1);
                RifleMove(gunner,gunRange,true,false,ref goal);
                var priorPoint=goal;
                Wall(true);
                try
                {
                    Sense(gunner,gunner.think+dt);
                    Behave(gunner,dt);
                    Check(!gunner.visible && gunner.target==null && gunner.goal==priorPoint &&
                        gunner.intent==Intent.Strafe && gunner.shots==0,"за преградой завершаем только известный шаг");
                    Sense(gunner,.4f);
                    Behave(gunner,dt);
                    Check(gunner.intent==Intent.Investigate && !gunner.decision.firePoint.HasValue &&
                        gunner.shots==0,"не продолжаем боковой ход без контакта");
                }
                finally { Wall(false); }
                // Низкие барьеры поперёк обоих боковых выходов. Над ними
                // свободно, но до дальней точки за один шаг не добраться.
                for(int x=20;x<=32;x++)
                for(int y=5;y<=7;y++)
                foreach(int z in new[]{44,52}) ops.Create(world.Idx(x,y,z),1);
                try
                {
                    Check(!FindPosition(gunner,true,ref goal),"не прыгать через ограду ради короткой перезарядки");
                }
                finally
                {
                    for(int x=20;x<=32;x++)
                    for(int y=5;y<=7;y++)
                    foreach(int z in new[]{44,52}) ops.Clear(world.Idx(x,y,z));
                }
                gunner.rifle.rounds=0;
                gunner.plannedGoal=startGun+Vector3.forward*3;
                gunner.passage.action=Intent.Climb;
                BeginRifleStep(gunner,Intent.Cover,gunner.plannedGoal,.8f,ref goal);
                ReloadMove(gunner,ref goal);
                Check(gunner.intent==Intent.Reload && goal==gunner.position && !gunner.decision.firePoint.HasValue,
                    "не начинать перелезание с открытым ружьём");
                var crossing=AddFighter(8,45,48,Species.Human);
                var from=gunner.body.Bounds.center;
                var to=from+Vector3.right*8;
                crossing.body.pos=crossing.position=gunner.position+Vector3.right*4+
                    Vector3.forward*(crossing.body.radius+.32f);
                crossing.drive=Vector3.back*4;
                Check(FireLane(gunner,from,to) && !FireLane(gunner,from,to,.15f),
                    "товарищ ещё не перекрыл линию, но уже шагает в неё");
                crossing.drive=Vector3.forward*4;
                Check(FireLane(gunner,from,to,.15f),"уходящий от линии не мешает выстрелу");
                ClearStand();
                var boxer=AddFighter(6,54,48,Species.Human);
                AdvanceDecision(boxer,1);
                boxer.cooldown=.7f;
                for(int i=0;i<20;i++)
                {
                    boxer.position=boxer.body.pos=hero.pos-Vector3.right*(Reach(boxer)+(i%2==0?.02f:-.02f));
                    Behave(boxer,dt);
                    Check(!boxer.body.Striking && boxer.intent==Intent.Pursue,"ложный удар на границе досягаемости");
                }
                boxer.cooldown=0;
                boxer.position=boxer.body.pos=hero.pos-Vector3.right*(Reach(boxer)-.02f);
                Behave(boxer,dt);
                Check(boxer.body.Striking && boxer.intent==Intent.Strike,"замах при готовности");
                report.AppendLine("PASS ИИ07 краткая потеря обзора без слепого огня, граница удара и настоящий замах");

                ClearStand();
                var guard=AddFighter(9,46,48,Species.Human);
                hero.Visual.forward=Vector3.left;
                var fixedBeam=new PlayerSight(hero,options);
                ObserveLamp(fixedBeam,options,1);
                combat.UpdateVisibility(fixedBeam);
                guard.tactics.reserve=true;
                SpaceOut(guard,4.25f);
                Check(guard.tactics.holding,"резерв в полосе ожидания");
                AdvanceDecision(guard,1);
                guard.position=guard.body.pos=guard.position+Vector3.forward*.35f;
                Behave(guard,dt);
                Check(guard.goal==guard.waypoint && guard.goal==guard.position,"не возвращаемся по инерции к старой точке");
                int evadingFrames=0;
                for(int i=0;i<200;i++)
                {
                    guard.intent=Intent.Hold;
                    var move=Vector3.zero;
                    EvadeSight(guard,dt,4.25f,Reach(guard),ref move);
                    if(move!=default) evadingFrames++;
                }
                Check(evadingFrames>0 && evadingFrames<70 && guard.decision.reserveSteps==2 && guard.intent==Intent.Hold,
                    "резерв прекращает бесплодный уход при непрерывной засветке");
                guard.lastSeen+=Vector3.right*3;
                var nextStep=Vector3.zero;
                EvadeSight(guard,dt,7.25f,Reach(guard),ref nextStep);
                Check(nextStep!=default && guard.decision.reserveSteps==1,"новая отметка допускает повторный уход");
                guard.wing=1;
                guard.lastSeen=hero.pos;
                foreach(float range in new[]{4f,3.2f,3.1f,3.3f,3.05f})
                {
                    goal=Destination(guard,dt);
                    Intercept(guard,range,ref goal);
                    Check(guard.intent==Intent.Flank,"не срывать обход при колебаниях дальности");
                }
                foreach(float range in new[]{2.85f,3.2f,3.4f})
                {
                    goal=Destination(guard,dt);
                    Intercept(guard,range,ref goal);
                    Check(guard.intent==Intent.Pursue,"не начинать новый фланг на границе сближения");
                }
                report.AppendLine("PASS ИИ08 завершение шага без слепой стрельбы, резерв под светом и пороги обхода");

                int turns=0,changes=0,brief=0,hits=0;
                float seconds=0;
                // Игрок поводит лучом поперёк курса преследователя. Сравниваем
                // разные периоды, чтобы результат не зависел от фазы одного таймера.
                for(int trial=0;trial<6;trial++)
                {
                    ClearStand();
                    var runnerInLight=AddFighter(2,22,48,Species.Human);
                    var trace=new MotionTrace();
                    int steps=0;
                    while(steps<400 && hero.life.HP==hero.life.Max)
                    {
                        float angle=steps/(12+5*trial)%2==0?25:-25;
                        hero.Visual.forward=Quaternion.AngleAxis(angle,Vector3.up)*Flat(runnerInLight.position-hero.pos);
                        var beam=new PlayerSight(hero,options);
                        ObserveLamp(beam,options,1);
                        combat.UpdateVisibility(beam);
                        Tick(dt);
                        trace.Record(runnerInLight,++steps*dt);
                    }
                    if(hero.life.HP<hero.life.Max) hits++;
                    seconds+=steps*dt;
                    turns+=trace.reversals;
                    changes+=trace.changes;
                    brief+=trace.shortActions;
                }
                report.AppendLine($"Повороты луча • 6 погонь • смен {changes}, коротких {brief}, разворотов {turns}, ударов {hits}, время {seconds:F2} с");
                Check(hits==6 && turns<=12,"устойчивая сторона при поворотах луча и все шесть атак");
                report.AppendLine("PASS ИИ03–ИИ04 инерция направления, возврат к погоне и удар");
            }
            finally
            {
                hero.Visual.rotation=rotation;
                heroSight=default;
                noticeRange=lightDelay=0;
                ClearStand();
            }
            var steady=AddFighter(8,33,48,Species.Human);
            steady.resident=new Resident {settings=village.data,temper="Упрямый"};
            steady.skill=Skill.Farmer;
            steady.drive=Vector3.right*4;
            steady.life.impulse=Vector3.left*8;
            Check(ResidentMotion(steady,Vector3.right,4,dt)==Vector3.zero && steady.life.impulse==Vector3.left*8,
                "сильный толчок гасит шаг, физический импульс остаётся");
            steady.life.impulse=Vector3.zero;
            float restart=ResidentMotion(steady,Vector3.right,4,dt).x;
            Check(restart>0 && restart<1,"после толчка разгоняемся заново");
            float normal=Reaction(steady),stubborn=Commitment(steady);
            steady.resident.temper="Пугливый";
            Check(Reaction(steady)<normal && Commitment(steady)<stubborn,"характер и инерция");
            steady.alcohol=2;
            Check(Reaction(steady)>normal,"опьянение и первый ответ");
            steady.alcohol=0;
            steady.traits.Add(Mutation.Reflex);
            Check(Reaction(steady)<normal/1.25f,"реакция с мутацией");
            steady.wing=1;
            ChooseApproach(steady);
            KeepSide(steady,1);
            float hold=steady.decision.remaining;
            steady.intent=Intent.EvadeSight;
            AdvanceDecision(steady,.6f);
            steady.wing=-1;
            ChooseApproach(steady);
            Check(steady.decision.remaining==hold && steady.wing==1 && SidePreference(steady,1)>SidePreference(steady,-1),
                "прежний фланг во время временного ухода");
            steady.intent=Intent.Flank;
            AdvanceDecision(steady,hold+.1f);
            steady.wing=-1;
            ChooseApproach(steady);
            Check(steady.wing==-1 && steady.decision.wing==-1,"пересмотр после удержания");
            RememberFailure(steady,-1);
            Check(FailedSide(steady,-1) && SidePreference(steady,-1)<0,"штраф за неудачу");
            AdvanceDecision(steady,1.7f);
            Check(!FailedSide(steady,-1),"возможность повторить манёвр после паузы");
            KeepSide(steady,-1);
            ForgetSight(steady);
            Check(steady.decision.plan==Intent.Idle && steady.decision.sideTime==0 &&
                steady.decision.delay==0,"сброс при потере цели");
            report.AppendLine("PASS ИИ02–ИИ04 характер, опьянение, рефлекс, удержание фланга, память неудач, сброс");
            ClearStand();
            var lead=AddFighter(10,48,48);
            for(int i=1;i<=5;i++) AddFighter(i,38,33+5*i);
            foreach(var a in active) ChooseTactic(a,dt);
            Check(!lead.tactics.reserve && active.FindAll(a=>a.tactics.reserve).Count==3,"первая тройка");
            active.Reverse();
            foreach(var a in active) ChooseTactic(a,.5f);
            Check(!lead.tactics.reserve && active.FindAll(a=>a.tactics.reserve).Count==3,"порядок группы");
            var waiting=active.Find(a=>a.tactics.reserve);
            AdvanceDecision(waiting,.5f);
            Behave(waiting,dt);
            Check(waiting.intent==Intent.Hold && (waiting.goal-hero.pos).magnitude>3,"дистанция резерва");
            SetAction(lead,Intent.Retreat,lead.position-Vector3.right*3,2);
            foreach(var a in active) ChooseTactic(a,.5f);
            Check(active.FindAll(a=>a.tactics.reserve).Count==2,"замена отступившего");
            report.AppendLine("PASS П11 трое из шести, ожидание, перестановка и замена");

            ClearStand();
            var dog=AddFighter(1,59,48);
            float start=dog.position.x;
            for(int i=0;i<30;i++) Tick(dt);
            Check(hero.life.HP<hero.life.Max && dog.position.x<start-.2f,"укус и отскок");
            ClearStand();
            var man=AddFighter(4,36,48,Species.Human);
            man.resident=new Resident {settings=village.data,temper="Пугливый"};
            man.life.SetFraction(.2f);
            UpdateMorale(man,dt);
            ChooseTactic(man,dt);
            Check(man.tactics.action==Intent.Flee && man.tactics.point.x<man.position.x,"паника");
            ChooseTactic(man,7);
            Check(man.morale.fleeing && man.tactics.Withdrawing,"видимая угроза не даёт возобновить бой по таймеру");
            man.morale=default;
            man.tactics=default;
            man.resident.temper="Безрассудный";
            ChooseTactic(man,dt);
            Check(!man.tactics.Withdrawing,"безрассудный");
            man.resident.temper="Осторожный";
            man.tactics=default;
            ChooseTactic(man,dt);
            Check(man.tactics.action==Intent.Retreat,"временный отход без паники");
            ChooseTactic(man,7);
            Check(!man.tactics.Withdrawing && man.tactics.retry>0,"ограничение временного отхода");
            man.tactics=default;
            var friend=AddFighter(7,22,48,Species.Human);
            friend.company=man.company=2;
            ChooseTactic(man,dt);
            Check(man.tactics.action==Intent.Regroup && man.tactics.point==friend.position,"отход к своим");
            man.anger=2;
            ChooseTactic(man,dt);
            Check(!man.tactics.Withdrawing,"ярость прерывает отход");
            report.AppendLine("PASS П07–П09 характер, временный отход, помощь, ярость, укус и отскок");

            ClearStand();
            AddFighter(1,51,48);
            var runner=AddFighter(2,40,44);
            ChooseTactic(runner,dt);
            Check(runner.wing!=0,"обход до зарядки");
            shooter.RunGun.Reload();
            Sense(runner,.3f);
            ChooseTactic(runner,.3f);
            Check(runner.tactics.sawReload && runner.wing==0,"сближение при видимой зарядке");
            shooter.RunGun.Tick(10);
            runner.substance=6;
            runner.emission=Emission.Jet;
            runner.traits.Add(Mutation.Haste);
            ChooseTactic(runner,.3f);
            Check(runner.tactics.spacing==Intent.KeepRange && runner.tactics.lead>.75f,"ускорение и струя");
            runner.traits.Add(Mutation.Detonation);
            ChooseTactic(runner,.3f);
            Check(runner.tactics.rush && runner.tactics.spacing==Intent.Idle,"рывок с детонацией");
            report.AppendLine("PASS П12 видимая перезарядка, ускорение, дистанция струи и детонация");

            ClearStand();
            int sentryId=12;
            while(VoxelRenderer.Hash(village.Seed,sentryId,0)>=.85f) sentryId++;
            var sentry=AddFighter(sentryId,33,48,Species.Human);
            sentry.resident=new Resident {settings=village.data,temper="Осторожный"};
            hero.pos+=Vector3.right*.75f;
            Sense(sentry,.2f);
            var mark=sentry.lastSeen;
            Wall(true);
            hero.pos+=Vector3.back*2;
            Sense(sentry,.2f);
            Check(!sentry.visible && sentry.target==null && sentry.lastSeen==mark &&
                sentry.tactics.direction.x>0,"направление по последнему наблюдению");
            sentry.searchTime=dt;
            Check(Destination(sentry,dt).x>mark.x,"проверка направления");
            sentry.searchTime=0;
            ChooseTactic(sentry,dt);
            Check(sentry.tactics.action==Intent.Ambush && sentry.tactics.point==sentry.position,"засада за углом");
            var at=sentry.position;
            for(int i=0;i<24;i++) Tick(dt);
            Check(sentry.position==at && sentry.intent==Intent.Ambush && sentry.tactics.breath>0 &&
                sentry.inCover && sentry.body.Crouching && Vector3.Dot(sentry.facing,sentry.tactics.edge)>.4f,
                "приседание лицом к краю укрытия");
            ChooseTactic(sentry,sentry.tactics.left+.1f);
            Check(sentry.tactics.action==Intent.Idle,"конец ожидания без повторной засады");
            SetAction(sentry,Intent.Ambush,at,5);
            Wall(false);
            sentry.think=0;
            Tick(dt);
            Check(sentry.visible && !sentry.inCover && sentry.tactics.action==Intent.Idle && sentry.cooldown>0,"выход после пролома");
            sentry.rifle=new Rifle(1,at){holder=sentry.id,rounds=0,reload=1};
            var reloadAt=sentry.position;
            Wall(true);
            sentry.think=0;
            Tick(dt);
            Check(sentry.inCover && sentry.intent==Intent.Cover && sentry.position==reloadAt,
                $"перезарядка за стеной • {sentry.intent}, смещение {(sentry.position-reloadAt).magnitude}");
            // С другой стороны края цель снова видна. Решение о контакте
            // сброшено, но прежняя защита ещё существует.
            var oldMark=sentry.lastSeen;
            ForgetSight(sentry);
            sentry.lastSeen=at+Vector3.forward*3;
            var shelterGoal=at;
            sentry.inCover=false;
            ReloadMove(sentry,ref shelterGoal);
            Check(sentry.inCover && sentry.intent==Intent.Cover && shelterGoal==sentry.position,
                "сохраняем приседание при кратком открытии линии");
            TickRifle(sentry,.7f);
            sentry.inCover=false;
            ReloadMove(sentry,ref shelterGoal);
            Check(sentry.shelterTime==0 && !sentry.inCover,"не сидим под огнём после обхода");
            sentry.lastSeen=oldMark;
            ReloadMove(sentry,ref shelterGoal);
            Check(sentry.inCover,"вернулись за стену до пролома");
            Wall(false);
            sentry.think=0;
            Tick(dt);
            Check(!sentry.inCover && sentry.intent==Intent.Reload,"заряжание на открытом месте");
            sentry.rifle=null;
            ForgetSight(sentry);
            Alert(sentry,mark,8);
            ChooseTactic(sentry,dt);
            Check(sentry.tactics.action==Intent.Idle,"нет засады на пустой улице");
            SetAction(sentry,Intent.Ambush,at,1);
            Sleep(active.IndexOf(sentry));
            Check(sentry.tactics.action==Intent.Idle && !sentry.tactics.reserve &&
                sentry.decision.plan==Intent.Idle && sentry.decision.cause==DecisionCause.None,"выгрузка");
            report.AppendLine("PASS П10 направление поиска, край стены, дыхание, пролом, выход и выгрузка");

            ClearStand();
            var scared=AddFighter(11,37,48,Species.Human);
            var mate=AddFighter(12,31,56,Species.Human);
            var blind=AddFighter(13,54,40,Species.Human);
            scared.resident=new Resident {settings=village.data,temper="Пугливый",home=Pos(14,48)};
            mate.resident=new Resident {settings=village.data,temper="Осторожный"};
            blind.resident=new Resident {settings=village.data,temper="Упрямый"};
            scared.company=mate.company=blind.company=17;
            var place=hero.pos;
            var startZone=Danger(place,Threat.Chase);
            RememberDanger(scared,startZone);
            RememberDanger(mate,startZone);
            Check(Unsafe(scared,place) && !Unsafe(blind,place),"опасность известна только участникам");
            Check(!Refuge(scared,Pos(40,48)) && Refuge(scared,scared.resident.home),
                "дом в зоне исключён, дальний дом доступен");
            HeardDanger(mate,Danger(place+Vector3.right,Threat.Shot),Threat.Shot,false);
            HeardDanger(mate,Danger(place,Threat.Shot),Threat.Shot,false);
            Check(mate.morale.fear==10 && mate.morale.zones.Count==1 &&
                mate.morale.zones[0].center==place && Unsafe(mate,scared.resident.home) &&
                !Unsafe(scared,scared.resident.home),"события расширяют только известную зону, очередь не множит страх");
            RememberDanger(mate,Danger(place+Vector3.forward*24,Threat.Blast));
            Check(mate.morale.zones.Count==2 && mate.morale.zones[1].radius==40,"бой сместился, старый центр остался");
            dangerTime+=61;
            Check(!Unsafe(mate,place),"срок опасности");
            report.AppendLine("PASS ИИ10 личная память, граница убежища, эскалация, смещение и затухание зон");

            scared.rifle=new Rifle(1,scared.position){holder=scared.id};
            Check(PanicThreshold(scared)==40,"оружие повышает порог");
            scared.alcohol=2;
            Check(PanicThreshold(scared)==50,"опьянение повышает порог");
            scared.alcohol=0;
            mate.morale.fear=40;
            Wall(true);
            try
            {
                Scare(scared,60,place);
                UpdateMorale(scared,dt);
                ChooseTactic(scared,dt);
                Check(scared.morale.fleeing && scared.tactics.action==Intent.Flee &&
                    scared.tactics.point.x<scared.position.x,"выход от угрозы");
                Check(!EscapePassage(scared,scared.resident.home,place+Vector3.right*12),
                    "не пересекать зону на пути к безопасной точке");
                var beforeRun=scared.body.pos;
                Behave(scared,dt);
                Check(scared.shots==0 && scared.intent==Intent.Flee && scared.body.pos.x<beforeRun.x,
                    "стрелок убегает без выстрела");
                dangerTime+=.2;
                DeliverPanic();
                Check(mate.morale.fear==40,"нет мгновенной волны");
                dangerTime+=1.1;
                DeliverPanic();
                DeliverPanic();
                Check(mate.morale.fear==55 && blind.morale.fear==0,"одна реакция товарища, стена скрывает бегство");
                UpdateMorale(mate,dt);
                Check(mate.morale.fleeing,"вторая волна паники");
            }
            finally { Wall(false); }
            ForgetSight(scared);
            scared.memory=0;
            scared.position=scared.body.pos=scared.tactics.point;
            scared.spawn=scared.resident.home;
            ChooseTactic(scared,dt);
            Check(scared.morale.hiding && scared.tactics.action==Intent.Hide,"за пределами зоны скрывается");
            scared.morale.fear=0;
            dangerTime+=2;
            ChooseTactic(scared,dt);
            Check(scared.morale.fleeing,"минимальная длительность и тишина");
            dangerTime+=31;
            ChooseTactic(scared,dt);
            Check(!scared.morale.fleeing && scared.memory==0 && scared.tactics.action==Intent.Idle,
                "успокоение без возобновления погони");
            report.AppendLine("PASS ИИ11–ИИ14 пороги, бегство стрелка, реакция группы, преграда и завершение боя");
            ClearStand();
            alarms.Clear();
            var escaping=AddFighter(17,37,48,Species.Human);
            escaping.resident=new Resident {settings=village.data,temper="Пугливый",home=Pos(14,48)};
            escaping.rifle=new Rifle(1,escaping.position){holder=escaping.id};
            escaping.spawn=escaping.resident.home;
            RememberDanger(escaping,Danger(hero.pos,Threat.Chase));
            Scare(escaping,60,hero.pos);
            Wall(true);
            try
            {
                escaping.think=0;
                for(int i=0;i<240 && !escaping.morale.hiding;i++) Tick(dt);
                Check(escaping.morale.hiding && !Unsafe(escaping,escaping.position) &&
                    Flat(escaping.position-escaping.resident.home).magnitude<1 &&
                    escaping.shots==0 && escaping.intent==Intent.Hide,"уйти домой по реальному маршруту");
                report.AppendLine("PASS ИИ13 побег с перемещением до безопасного дома и укрытием");
            }
            finally { Wall(false); }
            ClearStand();
            var survivor=AddFighter(18,18,58,Species.Human);
            survivor.resident=new Resident {settings=village.data,temper="Пугливый"};
            var downhill=Pos(23,58)+Vector3.up*vs*3;
            var uphill=Pos(23,58)-Vector3.up*vs*2;
            Check(EscapeFloor(survivor,ref downhill) && EscapeFloor(survivor,ref uphill) &&
                downhill==Pos(23,58) && uphill==downhill,"точка выхода на спуске и подъёме");
            ForgetSight(survivor);
            survivor.morale.fleeing=true;
            survivor.morale.threat=hero.pos;
            survivor.morale.quietSince=dangerTime;
            RememberDanger(survivor,Danger(hero.pos,Threat.Chase));
            SetAction(survivor,Intent.Flee,survivor.position,0);
            ChooseTactic(survivor,dt);
            Check(survivor.morale.hiding && survivor.morale.exposed,"в чистом поле ждёт без ложного укрытия");
            Wall(true);
            try
            {
                dangerTime+=1;
                ChooseTactic(survivor,dt);
                Check(survivor.morale.hiding,"не меняет позицию каждый такт");
                dangerTime+=4;
                ChooseTactic(survivor,dt);
                var shelter=survivor.tactics.point;
                Check(survivor.morale.seekingCover && Screened(survivor,shelter) &&
                    !Unsafe(survivor,shelter) && EscapePassage(survivor,survivor.position,shelter),
                    "выбрано закрытое место вне зоны");
                survivor.position=survivor.body.pos=shelter;
                ChooseTactic(survivor,dt);
                Check(survivor.morale.hiding && !survivor.morale.exposed,"укрытие подтверждено на месте");
            }
            finally { Wall(false); }
            dangerTime+=1.1;
            ChooseTactic(survivor,dt);
            Check(survivor.morale.exposed && survivor.morale.hiding,"разрушенная стена больше не защищает");
            survivor.morale.hiding=false;
            survivor.position=survivor.body.pos=Pos(18,44);
            survivor.morale.exitStep=true;
            survivor.morale.reviewAt=0;
            survivor.morale.progressAt=dangerTime+2;
            SetAction(survivor,Intent.Flee,Pos(18,84),0);
            Check(Flat(survivor.tactics.point-survivor.position).sqrMagnitude>81,
                "стенд длинного обхода");
            ChooseTactic(survivor,dt);
            Check(!survivor.morale.blocked && Flat(survivor.tactics.point-survivor.position).magnitude<=6.01f,
                "не возвращаться к далёкой промежуточной точке за стеной");
            report.AppendLine("PASS ИИ13 ожидание в поле, выбор укрытия, проверка после разрушения");
            ClearStand();
            var traveller=AddFighter(51,60,48,Species.Human);
            traveller.resident=new Resident {settings=village.data,home=Pos(-120,48)};
            traveller.morale.threat=Pos(75,48);
            Check(HomeLeg(traveller,out var leg) && Loaded(leg) && leg.x<traveller.position.x,
                "дальний дом, только загруженный участок");
            RememberDanger(traveller,Danger(traveller.resident.home,Threat.Shot));
            Check(!HomeLeg(traveller,out _),"не вести к опасному дому за границей окна");
            var explosion=Danger(hero.pos,Threat.Blast);
            HeardDanger(traveller,explosion,Threat.Blast,false);
            HeardDanger(traveller,explosion,Threat.Blast,false);
            Check(traveller.morale.fear==25,"повтор одного события");
            var companion=AddFighter(52,40,48,Species.Human);
            traveller.company=companion.company=12;
            Withdraw(traveller);
            Check(traveller.tactics.action!=Intent.Regroup,"не собираться в зоне взрыва");
            report.AppendLine("PASS ИИ09–ИИ13 дальний дом, опасная перегруппировка и повтор взрыва");
            ClearStand();
            alarms.Clear();
            var caller=AddFighter(53,39,48,Species.Human);
            var listener=AddFighter(54,50,48,Species.Human);
            var distant=AddFighter(55,84,83,Species.Human);
            caller.company=listener.company=17;
            listener.resident=new Resident {settings=village.data};
            caller.morale.threshold=40;
            caller.morale.fear=60;
            Wall(true);
            try
            {
                SpreadPanic(caller);
                SpreadPanic(caller);
                dangerTime+=1.3;
                DeliverPanic();
                Check(listener.morale.fear==15 && caller.morale.cried && distant.morale.fear==0,
                    "один крик за стеной");
                dangerTime+=3;
                SpreadPanic(caller);
                dangerTime+=1.3;
                DeliverPanic();
                Check(listener.morale.fear==30,"повтор после паузы");
            }
            finally { Wall(false); }
            report.AppendLine("PASS ИИ14 крик, повторная волна и защита от наложения");
            ClearStand();
            var escort=AddFighter(62,31,48,Species.Human);
            var relative=AddFighter(63,55,48,Species.Human);
            escort.resident=new Resident {settings=village.data};
            relative.resident=new Resident {settings=village.data};
            escort.tool=new Implement(1,ToolKind.Axe,escort.position);
            escort.spouse=relative.root;
            escort.visible=true;
            escort.memory=5;
            escort.lastSeen=hero.pos;
            Check(SelectTask(escort,new Situation(escort),dt)==Purpose.Protect && escort.ward==relative,
                "защита близкого общим выбором задачи");
            var lastMark=escort.lastSeen;
            ForgetSight(escort);
            hero.pos+=Vector3.forward*3;
            var snapshot=new Situation(escort);
            Check(SelectTask(escort,snapshot,dt)==Purpose.Investigate && snapshot.mark==lastMark &&
                escort.ward==null,"потеря контакта прерывает защиту без чтения новой позиции");
            escort.memory=0;
            Check(SelectTask(escort,new Situation(escort),dt)==Purpose.Routine,"завершение поиска");
            report.AppendLine("PASS ИИ15 защита близкого, поиск по памяти и возврат");
            ClearStand();
            var keeper=AddFighter(56,35,48);
            var master=AddFighter(57,42,48,Species.Human);
            keeper.owner=master.root;
            master.morale.fleeing=true;
            keeper.memory=5;
            keeper.visible=true;
            keeper.lastSeen=hero.pos;
            Check(SelectTask(keeper,new Situation(keeper),dt)==Purpose.Protect && keeper.ward==master,
                "пёс прикрывает хозяина");
            keeper.morale.fear=100;
            UpdateMorale(keeper,dt);
            ChooseTactic(keeper,dt);
            Check(SelectTask(keeper,new Situation(keeper),dt)==Purpose.Survive &&
                keeper.ward==null && keeper.tactics.action==Intent.Flee,"паника прерывает защиту");
            var cub=AddFighter(58,30,58,Species.Piglet);
            var bull=AddFighter(59,50,62,Species.Bull);
            Check(PanicThreshold(cub)<PanicThreshold(bull),"видовой порог");
            bull.morale.fear=100;
            bull.charge=.4f;
            UpdateMorale(bull,dt);
            Check(!bull.morale.fleeing,"завершить таран");
            bull.charge=0;
            UpdateMorale(bull,dt);
            Check(bull.morale.fleeing,"спасение после тарана");
            cub.traits.Add(Mutation.Detonation);
            cub.morale.fear=100;
            UpdateMorale(cub,dt);
            Check(!cub.morale.fleeing,"детонация сохраняет натиск");
            keeper.pen=new VillagePlan.Pen(Shelter.Kennel,new[]{Species.Dog},default,
                new Vector3Int(30,4,39),Vector3Int.right,Vector3Int.forward);
            Check(Tethered(keeper,out var anchor) && ExitStep(keeper,false,out var tiedPoint) &&
                Flat(tiedPoint-anchor).magnitude<=17*vs && !Refuge(keeper,Pos(12,48)),
                "привязь ограничивает и шаг, и убежище");
            report.AppendLine("PASS ИИ15–ИИ16 охрана, прерывание, вид, таран, мутация");
            ClearStand();
            alarms.Clear();

            // Сначала обычная перестрелка, затем несколько детонаций одного залпа.
            // Тела стоят на месте, все слышат одно и то же и видят героя.
            for(int i=0;i<6;i++)
            {
                var fighter=AddFighter(60+i,38,28+i*8,Species.Human);
                fighter.company=71;
                fighter.resident=new Resident {settings=village.data,temper=i%2==0?"Осторожный":"Агрессивный"};
                Check(fighter.visible,"свидетель не увидел героя");
            }
            void Salvo(Threat kind,int count)
            {
                for(int j=0;j<count;j++)
                {
                    var zone=Danger(hero.pos,kind);
                    foreach(var a in active) HeardDanger(a,zone,kind,false);
                    foreach(var a in active)
                    {
                        CountCompany(a);
                        UpdateMorale(a,dt);
                    }
                    dangerTime+=kind==Threat.Shot?1.05:dt;
                    DeliverPanic();
                }
            }
            Salvo(Threat.Shot,10);
            int fled=active.FindAll(a=>a.morale.fleeing).Count;
            Salvo(Threat.Blast,4);
            int panicked=active.FindAll(a=>a.morale.fleeing).Count;
            report.AppendLine($"ИИ18 • бегут после 10 выстрелов {fled}/6, после залпа из 4 взрывов {panicked}/6");
            Check(fled==0 && panicked==0,"стрельба и один залп не рассеивают здоровую группу");
            Salvo(Threat.Blast,1);
            Check(active.TrueForAll(a=>a.morale.fear==45),"один вклад от нескольких детонаций залпа");
            dangerTime+=1;
            Salvo(Threat.Blast,1);
            Check(active.Exists(a=>a.morale.fleeing) && active.Exists(a=>!a.morale.fleeing),
                "повторная угроза различает характеры");
            ClearStand();
            alarms.Clear();

            // Снаружи кармана ровная площадка. У точки за стеной есть опора,
            // но к ней нельзя пройти, не приблизившись к видимой угрозе.
            void Pocket(bool solid)
            {
                for(int y=5;y<25;y++)
                for(int x=53;x<=66;x++)
                for(int z=42;z<=54;z++)
                {
                    if(x!=53 && z!=42 && z!=54) continue;
                    int k=world.Idx(x,y,z);
                    if(solid) ops.Create(k,1);
                    else ops.Clear(k);
                }
            }
            foreach(int distance in new[]{6,16})
            {
                hero.pos=Pos(57+distance,48);
                var trapped=AddFighter(7,57,48,Species.Human);
                trapped.resident=new Resident {settings=village.data,temper="Пугливый"};
                Pocket(true);
                try
                {
                    Check(trapped.visible,"контакт в тупике");
                    Scare(trapped,90,hero.pos);
                    var movement=new MotionTrace();
                    int blocked=0;
                    for(int i=0;i<160;i++)
                    {
                        Tick(dt);
                        movement.Record(trapped,dangerTime);
                        if(trapped.morale.blocked) blocked++;
                    }
                    report.AppendLine($"ИИ18 • тупик {distance*vs:F1} м, 4 с, заблокирован {blocked}/160, разворотов {movement.reversals}, урон игроку {hero.life.Max-hero.life.HP:F1}");
                    Check(blocked>140 && movement.reversals==0 && trapped.Objective==Purpose.Survive,
                        "удержание тупика без метаний");
                    Check((hero.life.HP<hero.life.Max)==(distance==6),"самооборона только в радиусе удара");
                }
                finally { Pocket(false); }
                var release=trapped.position;
                for(int i=0;i<100;i++) Tick(dt);
                report.AppendLine($"ИИ18 • после пролома смещение от угрозы {release.x-trapped.position.x:F2} м");
                Check(!trapped.morale.blocked && release.x-trapped.position.x>.8f,"выход после пролома");
                ClearStand();
                alarms.Clear();
            }
            hero.pos=Pos(73,48);
            var cornerRifle=AddFighter(7,57,48,Species.Human);
            cornerRifle.rifle=new Rifle(1,cornerRifle.position){holder=cornerRifle.id,rounds=2};
            cornerRifle.skill=Skill.Hunter;
            Pocket(true);
            try
            {
                Scare(cornerRifle,90,hero.pos);
                UpdateMorale(cornerRifle,dt);
                ChooseTactic(cornerRifle,dt);
                Behave(cornerRifle,dt);
                ProcessRoutes();
                Check(cornerRifle.morale.blocked && cornerRifle.visible && cornerRifle.shots==0,
                    "стрелок проверяет выход до самообороны");
                var ally=AddFighter(8,65,48,Species.Human);
                Behave(cornerRifle,dt);
                Check(cornerRifle.shots==0,"товарищ в створе даже в тупике");
                Sleep(active.IndexOf(ally));
                Behave(cornerRifle,dt);
                Check(cornerRifle.shots==1 && cornerRifle.rifle.rounds==1 &&
                    cornerRifle.Objective==Purpose.Survive && cornerRifle.goal==cornerRifle.position,
                    "ответный выстрел с места без смены задачи");
            }
            finally { Pocket(false); shooter.Clear(); }
            dangerTime+=1.1;
            ChooseTactic(cornerRifle,1.1f);
            cornerRifle.cooldown=0;
            Behave(cornerRifle,dt);
            Check(!cornerRifle.morale.blocked && cornerRifle.intent==Intent.Flee && cornerRifle.shots==1,
                "прекратить огонь при появлении выхода");
            report.AppendLine("PASS ИИ18 • в тупике стреляет только по свободной линии, после пролома уходит");
            ClearStand();
            CheckTacticCost(report,combat);
        }
        finally
        {
            Wall(false);
            ClearStand();
            hero.pos=saved;
            refresh=savedRefresh;
        }
    }

    // Раздельно измеряем выбор тактики, видимость и реакцию на обзор.
    void CheckTacticCost(StringBuilder report,ActorCombat combat)
    {
        const int count=100;
        for(int i=0;i<count;i++)
        {
            var delta=new Vector3(i%10-5.5f,0,i/10-4.5f)*1.5f;
            var a=new Creature {id=i+1,root=i+1,kind=Species.Dog,visible=true,memory=8,target=hero,
                lastSeen=hero.pos,position=hero.pos+delta,facing=-delta.normalized};
            Size(a);
            a.body=new PlayerController(world,registry){pos=a.position,radius=a.diameter*.5f*vs,height=a.height*vs};
            active.Add(a);
        }
        try
        {
            var samples=new double[300];
            var watch=new System.Diagnostics.Stopwatch();
            for(int i=-60;i<samples.Length;i++)
            {
                watch.Restart();
                foreach(var a in active)
                {
                    AdvanceDecision(a,1f/60);
                    ChooseTactic(a,1f/60);
                }
                watch.Stop();
                if(i>=0) samples[i]=watch.Elapsed.TotalMilliseconds;
            }
            Array.Sort(samples);
            report.AppendLine($"П13 выбор тактики • 100 преследователей, 300 кадров • медиана {samples[150]:F3} мс, p95 {samples[284]:F3} мс, пик {samples[^1]:F3} мс");
            var options=new RenderOptions();
            var rotation=hero.Visual.rotation;
            try
            {
                for(int i=-60;i<samples.Length;i++)
                {
                    hero.Visual.rotation=Quaternion.Euler(0,i*1.2f,0);
                    watch.Restart();
                    combat.UpdateVisibility(new PlayerSight(hero,options));
                    watch.Stop();
                    if(i>=0) samples[i]=watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(samples);
                report.AppendLine($"Обзор героя • 100 целей, поворот на 360° за 300 кадров • медиана {samples[150]:F3} мс, p95 {samples[284]:F3} мс, пик {samples[^1]:F3} мс");

                // Сохраняем 50 спокойных наблюдателей на всём прогоне, чтобы
                // после первых вспышек не замерять пустую очередь проверок.
                long allocated=0;
                int reactions=0,moves=0;
                for(int i=-60;i<samples.Length;i++)
                {
                    hero.Visual.rotation=Quaternion.Euler(0,i*1.2f,0);
                    var view=new PlayerSight(hero,options);
                    combat.UpdateVisibility(view);
                    foreach(var a in active)
                    {
                        a.visible=a.id%2==0;
                        AdvanceDecision(a,1f/60);
                        a.target=a.visible ? hero : null;
                        a.memory=a.visible ? 8 : 0;
                        a.intent=a.visible ? Intent.Pursue : Intent.Idle;
                        a.lightClue=LightClue.None;
                    }
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    watch.Restart();
                    ObserveLamp(view,options,1);
                    CheckLamp(1f/60);
                    foreach(var a in active)
                    {
                        if(!a.visible) continue;
                        var dir=a.facing;
                        EvadeSight(a,1f/60,(hero.pos-a.position).magnitude,Reach(a),ref dir);
                    }
                    watch.Stop();
                    if(i<0) continue;
                    allocated+=GC.GetAllocatedBytesForCurrentThread()-before;
                    samples[i]=watch.Elapsed.TotalMilliseconds;
                    int noticed=0;
                    foreach(var a in active)
                    {
                        if(a.lightClue!=LightClue.None) noticed++;
                        if(a.intent==Intent.EvadeSight) moves++;
                    }
                    if(noticed>ObserversPerSweep) throw new InvalidOperationException("Превышен лимит наблюдателей фонаря");
                    reactions+=noticed;
                }
                if(reactions==0 || moves==0) throw new InvalidOperationException("В замере нет реакции на свет или манёвра");
                Array.Sort(samples);
                report.AppendLine($"Свет и манёвр • 50 наблюдателей и 50 преследователей, 300 кадров • медиана {samples[150]:F3} мс, p95 {samples[284]:F3} мс, пик {samples[^1]:F3} мс, выделено {allocated} Б, замечен свет {reactions} раз");
                // Неподвижные тела, синхронный испуг. Включены очереди,
                // выбор выхода и повторная оценка. Без физики и A*.
                foreach(var a in active)
                {
                    a.kind=Species.Human;
                    Size(a);
                    a.body.radius=a.diameter*.5f*vs;
                    a.body.height=a.height*vs;
                    a.resident=new Resident {settings=village.data};
                    a.visible=false;
                    a.memory=0;
                    a.morale=default;
                    a.morale.hp=a.life.HP;
                    a.tactics=default;
                    a.company=1;
                }
                long initial=0;
                allocated=0;
                double burst=0;
                int queued=0;
                for(int i=-1;i<samples.Length;i++)
                {
                    dangerTime+=1d/60;
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    watch.Restart();
                    DeliverPanic();
                    batchEscape=true;
                    foreach(var a in active)
                    {
                        if(i<0) Scare(a,95,hero.pos);
                        UpdateMorale(a,1f/60);
                        ChooseTactic(a,1f/60);
                        SelectTask(a,a.situation,1f/60);
                    }
                    ProcessEscapes();
                    watch.Stop();
                    long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
                    if(i<0) { burst=watch.Elapsed.TotalMilliseconds;initial=bytes;queued=alarms.Count;continue; }
                    samples[i]=watch.Elapsed.TotalMilliseconds;
                    allocated+=bytes;
                }
                if(queued>count || alarms.Count!=0 || active.Exists(a=>!a.morale.fleeing || a.morale.pendingStep))
                    throw new InvalidOperationException("Массовый испуг, очередь или потеря задачи");
                Array.Sort(samples);
                report.AppendLine($"PASS ИИ17 паника • 100 тел, вход {burst:F3} мс, {initial} Б, сигналов {queued}, 300 кадров • медиана {samples[150]:F3} мс, p95 {samples[284]:F3} мс, пик {samples[^1]:F3} мс, выделено {allocated} Б");
            }
            finally
            {
                hero.Visual.rotation=rotation;
                heroSight=default;
                noticeRange=lightDelay=0;
                nextObserver=0;
            }
        }
        finally
        {
            batchEscape=false;
            escapeQueue.Clear();
            foreach(var a in active) a.body.Dispose();
            active.Clear();
        }
    }
}
