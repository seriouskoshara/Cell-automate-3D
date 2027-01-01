using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal Inspector debug;

    internal sealed partial class Inspector : IDisposable
    {
        readonly VillagePopulation pop;
        readonly List<StatStep> steps=new();
        readonly HashSet<Stat> expanded=new();
        readonly Dictionary<int,Queue<string>> events=new();
        internal bool freeze;
        Page tab;
        readonly CreaturePreview preview=new();
        public void Dispose()
        {
            preview.Dispose();
            ReleaseNetwork();
        }
        Vector2 scroll;
        Creature pinned,hover;
        internal Creature Focus => pinned ?? hover;
        internal bool paths;
        bool vision,hearing,reach=true,speed=true,memory=true,meeting,links;
        internal float measured;
        int measuredId;
        Vector3 velocity;
        float interval;
        internal Inspector(VillagePopulation pop,bool paths,bool paused)
        {
            this.pop=pop;
            this.paths=paths;
            freeze=paused;
        }

        static readonly string[] species={"Человек","Пёс","Кот","Курица","Петух","Цыплёнок","Утка","Гусь","Кролик",
            "Свинья","Поросёнок","Коза","Козёл","Козлёнок","Овца","Баран","Ягнёнок","Корова","Телёнок","Бык",
            "Лошадь","Волк","Кабан","Лиса","Ворона"};
        internal static readonly string[] intents={"Покой","Обход","Домой","Проверка","Поиск","Погоня","Удар","За оружием",
            "Смещение","Заряжание","Манёвр","Укрытие","Зов","Защита","Фланг",
            "Перехват","Ожидание","Отход","Бегство","К своим","Отскок","Засада","Дистанция",
            "Открывает дверь","Перелезает","Рубит проход","Ищет обход","Уход из поля зрения","Оценивает угрозу","Скрывается",
            "Уходит из опасной зоны","Сбивает пламя"};
        static readonly string[] statNames={"Макс. здоровье","Диаметр, кл.","Высота, кл.","Масса","Скорость, м/с","Сила","Период атаки, с",
            "Лечение, ед/с","Физическая защита","Огонь","Взрыв","Ток","Химия","Удушье","Обзор, м","Память, с","Интервал окрика, с",
            "Замах, с","Урон","Импульс","Дистанция удара, м","Разброс, °","Заряжание, с","Дальность, м","Упреждение","Интервал выстрела, с",
            "Таран, с","Пикирование, м/с","Отлёт и пауза, с","Шанс деления","Выделение, ед/с","Запас, ед/с","Темп ходьбы","Высота прыжка","Темп перезарядки",
            "Разгон, м/с²","Торможение, м/с²","Поворот, °/с"};
        static readonly string[] sources={"Вид","Комплекция","Поколение","Мутация","Ограничение","Навык","Гнев","Ярость",
            "Патруль","Товарищи","Таран","Прикрытие","Куст","Сетка","Покрытие","Вода","Тело","Цель","Забег","Патрон","Общее",
            "Особенность","Опьянение","Заражение"};
        static readonly string[] purposes={"Обычный обход","Проверить отметку","Вести бой","Защитить своих","Выжить"};
        static readonly string[] causes={"Обычное поведение","Замечена цель","Контакт потерян","Роль в группе",
            "Ближняя угроза","Перезарядка","Нет прохода или линии огня","Попал в поле зрения",
            "Возврат к манёвру","Дистанция до цели","Выбор оружия","Проверка отметки",
            "Преодоление преграды","Завершена оценка угрозы","Ранение"};
        static string Side(int side)=>side<0?"Слева":"Справа";
        static readonly string[] skillNames={"Опытный охотник","Базовая подготовка","Новичок","В опьянении"};
        static readonly string[] builds={"Лёгкая","Средняя","Крупная"};
        static string Years(int age)
        {
            string word=age%100 is >=11 and <=14?"лет":(age%10) switch {1=>"год",2 or 3 or 4=>"года",_=>"лет"};
            return $"{age} {word}";
        }
        static string Equipment(Creature c)=>c.rifle!=null?"Ружьё ТОЗ":c.tool!=null?c.Gear.title:
            c.Person?"Кулаки":c.profile.CanDive?"Пикирование":c.profile.CanCharge?"Удар и таран":"Удар";
        static string Title(Creature c) => $"#{c.id}  {c.name??species[(int)c.kind]}";
        static string State(Creature c)
        {
            bool female=c.resident?.woman==true;
            if(c.excluded)return "За оболочкой";
            if(c.retired)return female?"Разделилась":"Разделился";
            if(c.life.Dead)return female?"Погибла":"Погиб";
            if(c.body==null)return "Вне сцены";
            return female?"Активна":"Активен";
        }
        static string Place(Creature c) => c.meeting?.pier==true?"Мостки":c.meeting!=null?$"Улица у №{c.meeting.near}":c.pack<0?"Лес":c.visiting>=0?$"Гость • двор {c.visiting}":$"Двор {c.lot}";

        internal void Log(Creature c,string reason)
        {
            if(!events.TryGetValue(c.id,out var q)) events[c.id]=q=new Queue<string>();
            if(q.Count>=16) q.Dequeue();
            q.Enqueue($"{pop.clock?.elapsed:0.00} с  #{c.id}  {reason}");
        }

        internal void Record(Creature c,Intent prior,Vector3 start,float dt)
        {
            if(prior!=c.intent)
                Log(c,intents[(int)c.intent]+" • "+causes[(int)c.decision.cause]+" • "+
                    (c.visible?"видит цель":c.memory>0?"помнит цель":"нет контакта"));
            if(c!=Focus || dt<=0) return;
            if(measuredId!=c.id || interval>=.5f)
            {
                interval=0;
                measuredId=c.id;
                velocity=default;
            }
            velocity+=Flat(c.position-start);
            interval+=dt;
            measured=velocity.magnitude/interval;
        }

        internal Creature Pick(Ray ray)
        {
            float best=float.PositiveInfinity;
            Creature hit=null;
            foreach(var c in pop.active)
                if(c.body!=null && c.body.Bounds.IntersectRay(ray,out float d) &&
                    (d<best || d==best && c.id<hit.id)) { hit=c; best=d; }
            return hit;
        }

        internal void Select(Creature c)
        {
            pinned=c;
            preview.Select(c);
            measuredId=0;
            scroll=default;
            if(c!=null) Log(c,"Выбор");
        }

        static void Jump(int id,Inspector ui,string suffix="")
        {
            if(id<=0) return;
            var target=ui.pop.all.Find(a=>a.id==id) ?? ui.pop.archive.Find(a=>a.id==id);
            if(target!=null && ui.Button(Title(target)+suffix)) { ui.Select(target); ui.tab=Page.Overview; }
        }

        string Source(StatStep s)
        {
            string label=s.source switch
            {
                StatSource.Species=>species[s.key],StatSource.Skill=>skillNames[s.key],
                StatSource.Trait=>new Relic {kind=(Mutation)s.key}.Title,
                StatSource.Coating when s.key>0=>pop.registry.surfaces.names[s.key],
                StatSource.Body when s.condition==StatCondition.Coated=>"Состояние покровов",
                StatSource.Equipment=>pop.village.data.Weapon((ToolKind)s.key).title,
                StatSource.Body when s.stat==Stat.Speed && s.key==(int)Stat.WalkFactor=>"Опора на конечности",
                StatSource.Body when s.stat==Stat.Mass && s.key==(int)Stat.Height=>"Масштаб тела в кубе",
                StatSource.Body when s.stat==Stat.Mass=>"Объём и плотность тканей",
                StatSource.Body when s.stat is Stat.Acceleration or Stat.Braking or Stat.Turn=>"Инерция тела",
                StatSource.Body when s.stat==Stat.Push && s.key==(int)Stat.Mass=>"Масса до увеличения",
                StatSource.Body when s.stat==Stat.Push && s.key==(int)Stat.Height=>"Рост гиганта",
                StatSource.Target when s.stat==Stat.Push=>"Обратная масса цели",
                StatSource.Body when s.key==(int)Stat.Mass=>"Нагрузка на тело",
                StatSource.Body when s.stat==Stat.Speed=>"Мышцы, органы и опоры",
                StatSource.Body when s.stat==Stat.Force=>"Сила конечностей и укуса",
                StatSource.Body when s.key==(int)Stat.JumpFactor=>"Толчок и нагрузка",
                StatSource.Build=>$"{builds[s.key]} комплекция",_=>sources[(int)s.source]
            };
            if(s.level>1) label+=" ×"+s.level;
            if(s.seconds>=0) label+=$" ({s.seconds:0.00} с)";
            return label;
        }

        static readonly (string title, Stat[] stats)[] sections={
            ("Телосложение и здоровье",new[]{Stat.Health,Stat.Recovery,Stat.Height,Stat.Diameter,Stat.Mass}),
            ("Движение",new[]{Stat.Speed,Stat.Acceleration,Stat.Braking,Stat.Turn,Stat.WalkFactor,Stat.JumpFactor}),
            ("Восприятие",new[]{Stat.Sight,Stat.Memory,Stat.CallPeriod}),
            ("Ближний бой",new[]{Stat.Force,Stat.ContactDamage,Stat.Period,Stat.Windup,Stat.Push,Stat.Reach,
                Stat.ChargeTime,Stat.DiveSpeed,Stat.DiveRecovery}),
            ("Стрельба",new[]{Stat.Spread,Stat.Range,Stat.Lead,Stat.ShotInterval,Stat.ReloadTime,Stat.ReloadFactor}),
            ("Сопротивление урону",new[]{Stat.Physical,Stat.Fire,Stat.Blast,Stat.Electric,Stat.Chemical,Stat.Suffocation}),
            ("Эволюция",new[]{Stat.Division,Stat.EmissionRate,Stat.Refill})
        };

        static string Value(Stat stat,float v,bool exact=false)
        {
            if(stat is >=Stat.Physical and <=Stat.Suffocation or Stat.Division or Stat.WalkFactor or Stat.JumpFactor or Stat.ReloadFactor)return $"{v*100:0.##}%";
            return v.ToString(exact?"0.####":"0.##");
        }

        static string Operation(StatStep s)=>s.op switch {
            StatOp.Set=>"= "+Value(s.stat,s.operand,true),
            StatOp.Add=>(s.operand<0?"− ":"+ ")+Value(s.stat,Mathf.Abs(s.operand),true),
            StatOp.Percent=>$"{s.operand*100:+0.##;-0.##;0}%",
            StatOp.Multiply=>$"× {s.operand:0.####}",
            StatOp.DivideByRate=>$"÷ {1+s.operand:0.####}",
            StatOp.AtLeast=>"минимум "+Value(s.stat,s.operand,true),
            _=>"максимум "+Value(s.stat,s.operand,true)
        };

        void StatsPage(Creature c)
        {
            pop.Explain(c,steps);
            Row("Выберите строку, чтобы увидеть расчёт.");
            var groups=steps.ToLookup(s=>s.stat);
            foreach(var section in sections)
            {
                bool started=false;
                foreach(var stat in section.stats)
                {
                    if(c.life.UsesTissue && stat is Stat.Health or Stat.Recovery)continue;
                    if(!groups.Contains(stat))continue;
                    if(!started)Heading(section.title);
                    started=true;
                    var group=groups[stat];
                    bool open=expanded.Contains(stat);
                    if(Detail(statNames[(int)stat],Value(stat,group.Last().after,open),open))
                    {
                        if(open)expanded.Remove(stat);else expanded.Add(stat);
                    }
                    if(!open)continue;
                    foreach(var s in group)
                    {
                        string result=s.op==StatOp.Set?"":"  →  "+Value(stat,s.after,true);
                        Row($"    {Source(s)}   {Operation(s)}{result}");
                    }
                }
            }
        }

        void Overview(Creature c,bool live)
        {
            if(c.resident is Resident person)
            {
                Heading("О жителе");
                Row($"{person.AgeGroup}  ·  {person.temper}  ·  {c.Condition}");
                var labels=person.traits.Concat(person.interests).Select(id=>pop.village.data.Get(id).label);
                string traits=string.Join(", ",labels);
                if(traits.Length!=0)Row(traits);
                Detail("Занятие",c.activity??"Дома");
                Detail("Навык стрельбы",skillNames[(int)c.skill]);
            }
            Heading("Состояние");
            Detail("Способ атаки",Equipment(c));
            if(c.ToolGrafted)Detail("Живая рукоять",c.GraftTitle);
            if(c.effects?.CanAnchor==true)
            {
                string attack=c.effects.wallNode==0?"Гряда шипов":c.effects.groundNode==0?"Стеновой гарпун":"Шипы и гарпун";
                Detail("Врастание",c.anchor.Active?(c.anchor.wall?"Стена":"Земля")+
                    (c.anchor.fired?" · удар":$" · {c.anchor.Progress:P0}"):attack);
            }
            if(live)
            {
                Detail("Скорость сейчас",measuredId==c.id?$"{measured:0.00} м/с  ·  за {interval:0.00} с":
                    freeze?"На паузе":"Идёт замер");
                if(c.anger>0 || c.furious)Detail("Реакция",c.anger>0?$"Гнев ещё {c.anger:0.0} с":"Ярость");
            }
            else if(!c.excluded)Detail("Последняя запись",$"{c.asleepSince:0.00} с");
            Detail("Координаты",$"X {c.position.x:0.0}   Z {c.position.z:0.0} м");
            Detail("Исходное существо",$"#{c.root}");
            if(c.retired)
            {
                Heading("Потомки");
                foreach(var a in pop.all.Where(a=>a.ancestors.Contains(c.id)))Jump(a.id,this);
            }
            Heading("Места");
            if(Button("Хозяйство в текущей точке"))ChooseYard(Vector3Int.FloorToInt(c.position/pop.vs));
            if(c.meeting!=null && !c.meeting.pier && Button("Место встречи"))VisitYard(c.meeting.near,true);
        }

        void Card(Creature c)
        {
            bool live=c.body!=null && c.Alive;
            switch(tab)
            {
                case Page.Overview: Overview(c,live); break;
                case Page.Stats: StatsPage(c); break;
                case Page.Attack:
                    Heading(Equipment(c));
                    if(c.rifle!=null)
                    {
                        Detail("Двор",$"№{c.rifle.lot}");
                        Detail("Патроны",$"{c.rifle.rounds} из 2");
                        Detail("Осталось заряжать",$"{c.rifle.reload:0.00} с");
                        Detail("Навык стрельбы",skillNames[(int)c.skill]);
                        Detail("Выстрелов",c.shots.ToString());
                    }
                    else if(c.tool!=null)Detail($"Инструмент №{c.tool.id}",$"Двор №{c.tool.lot}");
                    Detail("Сила",Value(Stat.Force,c.force));
                    Detail("До следующей атаки",$"{Mathf.Max(0,c.cooldown):0.00} с");
                    if(live)Detail("Фаза",c.diving?"Снижение":c.charge>0?"Разбег":c.body.WindingUp?"Замах":"Ожидание");
                    break;
                case Page.Behaviour:
                    if(!live) { Row("Поведение доступно только для активных существ."); break; }
                    Heading("Решение");
                    var decision=c.decision;
                    Detail("Намерение",purposes[(int)c.Objective]);
                    if(c.taskHold>0) Detail("До пересмотра",$"{c.taskHold:0.00} с");
                    if(c.ward!=null) Detail("Под защитой",$"№{c.ward.id}");
                    if(decision.plan!=Intent.Idle)
                        Detail("Манёвр",intents[(int)decision.plan]+(decision.wing==0?"":" • "+Side(decision.wing)));
                    Detail("Действие",intents[(int)c.intent]);
                    {
                        Detail("Страх / порог",$"{c.morale.fear:0.0} / {PanicThreshold(c):0}");
                        if(c.morale.zones!=null)
                            foreach(var zone in c.morale.zones)
                                if(zone.until>pop.dangerTime)
                                    Detail($"Опасность • {zone.radius:0} м",$"{zone.center.x:0}, {zone.center.z:0} • {zone.until-pop.dangerTime:0} с");
                        if(c.morale.fleeing)
                        {
                            Detail("Спасение",c.morale.hiding?(c.morale.exposed?"Ждёт на открытом месте":"За укрытием"):
                                c.morale.blocked?"Путь перекрыт":c.morale.seekingCover?"К укрытию":"Бежит");
                            Detail("Куда",c.tactics.point.ToString("F1"));
                            if(c.morale.homeLeg) Detail("Дальний путь","К дому по участкам");
                            if(c.morale.cried) Detail("Тревога","Крик о помощи");
                            if(c.detour!=default && c.path.Count>0) Detail("Маршрут","Обход преграды");
                        }
                    }
                    Detail("Причина",causes[(int)decision.cause]);
                    if(decision.delay>0) Detail("До ответа",$"{decision.delay:0.00} с");
                    if(decision.remaining>0) Detail("Удержание манёвра",$"{decision.remaining:0.00} с");
                    if(decision.sideTime>0) Detail("Сторона шага",$"{Side(decision.side)} • {decision.sideTime:0.00} с");
                    if(FailedSide(c,decision.failedSide)) Detail("Преграда",$"{Side(decision.failedSide)} • {decision.failedTime:0.00} с");
                    Heading("Наблюдение");
                    Detail("Цель",c.target==null?"Нет":c.target==pop.hero?"Герой":"Противник");
                    Detail("Видит цель",c.visible?"Да":"Нет");
                    Detail("Герой видит существо",c.body.HiddenFromPlayer?"Нет":"Да");
                    if(c.lightClue!=LightClue.None)
                        Detail("Заметил свет",c.lightClue==LightClue.Lens?"Линза фонаря":"Свет на поверхности");
                    Detail("Память о цели",$"{c.memory:0.0} с");
                    if(c.memory>0)Detail("Последняя отметка",c.lastSeen.ToString("F1"));
                    Detail("Точек маршрута",c.path.Count.ToString());
                    Heading("Взаимодействие");
                    Detail("Товарищей рядом",c.friends.ToString());
                    Detail("До следующего зова",$"{Mathf.Max(0,c.callTimer):0.0} с");
                    if(c.heard!=0) Row($"Окрик {c.heard} от #{c.caller} • {c.callReason} • {c.heardAt:0.0} с • {c.callOrigin}");
                    break;
                case Page.Relations:
                    if(c.resident!=null)
                    {
                        Heading("Житель");
                        Row($"{c.resident.origin}  ·  В деревне {Years(c.resident.years)}");
                        if(c.resident.hasLook)
                        {
                            var personLook=c.resident.look;
                            Row($"{personLook.build} • рост {c.height:0.####} кл. • разброс {personLook.heightOffset*(ResidentLook.WorldScale/16f):+0.###;-0.###;0} кл.");
                            Row($"{personLook.top} • {personLook.upper} / {personLook.bottom} • {personLook.lower}");
                            var shape=c.morph;
                            if(shape.torso+shape.lungs+shape.legs+shape.extra>0)
                                Row($"Корпус +{shape.torso*.1f:0.#}% • лёгкие +{shape.lungs*.1f:0.#}%\nНоги +{shape.legs*.1f:0.#}% • длина +{shape.extra}/16");
                            if(c.resizing && live)Row("Изменение тела ожидает свободного места или завершения деления");
                        }
                        Heading("Семья");
                        if(Button("Семья и знакомые в сети жителей"))OpenTree(c.resident);
                        foreach(var r in pop.Kin(c.resident))
                        {
                            if(r.present && r.id>0)Jump(r.id,this,$"   ·   Дом №{r.lot}");
                            else Row($"{r.fullName} • {(r.present?"Герой":r.origin)}");
                        }
                    }
                    Heading("Окружение");
                    if(!c.Person && c.owner==0 && c.pack==0 && c.company==0)Row("Связи не отмечены.");
                    if(c.spouse!=0)Detail("Супруг",$"#{c.spouse}");
                    if(c.owner!=0)Detail("Хозяин",$"#{c.owner}");
                    if(c.company!=0)Detail("Компания",c.company.ToString());
                    if(c.pack!=0)Detail("Группа",c.pack.ToString());
                    if(c.resident!=null && c.lot>=0 && Button("Знакомые и встречи на карте"))
                        ShowNetwork(c.resident);
                    foreach(var g in pop.groups.Where(g=>g.members.Contains(c.root)))
                        Row($"{g.title} • {g.roles[c.root]} • {(g.place.pier?"мостки":"у №"+g.place.near)} • {g.from}–{g.to}");
                    foreach(var pair in pop.ties.Where(t=>t.Key.from==c.root))
                    {
                        var t=pair.Value;
                        pop.ties.TryGetValue((pair.Key.to,c.root),out var back);
                        Row($"→ {pop.residents[pair.Key.to].fullName} • {string.Join(", ",t.reasons)}\nДоверие {t.trust} ← {back?.trust} • помощь {t.help} • {Years(t.years)}");
                        Jump(pair.Key.to,this);
                    }
                    foreach(var a in pop.all.Where(a=>Related(c,a))) Jump(a.id,this);
                    break;
                case Page.Evolution:
                    Heading("Рост тканей");
                    Detail(c.Person?"Человечность":"Сохранность вида",c.humanity+" / 100");
                    if(pop.config!=null)
                    {
                        Detail("Мутация за цикл",$"{pop.PulseChance(c)*100:0.##}%");
                        Detail("Митоз при мутации",$"{Mathf.Clamp01(pop.Chance(c))*100:0.##}%");
                    }
                    if(c.humanity<=GrowthRecipe.UnrestrictedH)Row("Открыты межвидовые мутации");
                    if(c.motor!=null)
                    {
                        var m=c.motor;
                        Detail("Хват",$"#{m.hand} • {m.gripQuality:P0} • вторая #{m.supportHand}");
                        Row(m.reason);
                        Detail("Перезарядка",m.canReload?"Доступна":"Нет доступа");
                        Detail("Опоры",$"{m.supports} • запас {m.margin:0.00} • наклон {m.angle:0}°");
                    }
                    if(Button("Испытать копию"))WorldController.TestGrowth(c,-1);
                    for(int i=c.history.Count-1;i>=0;i--)
                    {
                        var e=c.history[i];
                        if(Button($"Цикл {e.cycle}   •   {e.Rule.title}   •   {e.before} → {e.after}"))
                            WorldController.TestGrowth(c,i);
                        Row($"#{e.actor}   часть {e.part}   •   {GrowthCatalog.errors[(int)e.error]}   •   {e.tick} тактов");
                        if(e.divided)Row(e.side==0?$"Митоз   #{e.childA} и #{e.childB}":
                            e.side<0?"Унаследована левая половина":"Унаследована правая половина");
                        if(e.donor!=0)Row($"Донор #{e.donor} • {e.result}");
                        if(e.failed)Row(e.result);
                    }
                    if(c.changes.Count>0)Heading("Изменения между импульсами");
                    for(int i=c.changes.Count-1;i>=0;i--)Row(c.changes[i]);
                    Heading("Происхождение");
                    Detail("Поколение",c.generation.ToString());
                    if(c.parent!=0)Detail("Родитель",$"#{c.parent}");
                    Detail("Цикл",c.cycle.ToString());
                    Heading("Мутации");
                    if(c.traits.Count==0)Row("Мутаций пока нет.");
                    foreach(var m in c.traits.Distinct()) Row($"{new Relic{kind=m}.Title} ×{c.Level(m)}");
                    if(c.substance!=0) Row($"{c.emission} • запас {c.reserve:0.00}");
                    break;
                case Page.Surface:
                    var surface=c.life.surface;
                    if(c.life.tissue is TissueBody tissue)
                    {
                        var r=tissue.reaction;
                        Heading("Участки покрова");
                        Detail("Горят / обуглены",$"{r.burning} / {r.scorched}");
                        Detail("Промокли / в кислоте",$"{r.soaked} / {r.corroding}");
                        Detail("Боль / тяжесть воды",$"{r.pain:P0} / {r.load:P0}");
                        Detail("Руки / ноги / голова",$"{r.hands:P0} / {r.legs:P0} / {r.face:P0}");
                        if(c.rifle!=null)Detail("Добавка к разбросу",$"+{r.AimLoss:0.0}°");
                    }
                    Heading("Влияние на действия");
                    Detail("Ходьба",$"× {surface.Walk:0.00}");
                    Detail("Прыжок",$"× {surface.Jump:0.00}");
                    Detail("Перезарядка",$"× {surface.Reload:0.00}");
                    Heading("На поверхности тела");
                    bool clean=true;
                    for(int i=1;i<pop.registry.n;i++)
                        if(surface[i]>0) { clean=false; Detail(pop.registry.surfaces.names[i],$"{surface[i]:P1}"); }
                    if(clean)Row("Нет покрытий.");
                    break;
                case Page.Events:
                    Heading("Последние события");
                    if(events.TryGetValue(c.id,out var q)) foreach(var e in q.Reverse()) Row(e);
                    else Row("С момента открытия профайлера событий не было.");
                    break;
            }
        }

        static bool Related(Creature c,Creature a) => a!=c && (a.root==c.spouse || a.root==c.owner ||
            a.owner==c.root || c.company!=0 && a.company==c.company || c.pack!=0 && a.pack==c.pack);

        // Координаты IMGUI отсчитываются от верхнего края. Панель оставляет
        // событие кнопкам и полям, выбор в мире потребляет только ЛКМ.
        internal bool Pointer(Camera cam,Vector2 point,bool press)
        {
            if(tab==Page.Tree || point.y<GameTabs.Height || Panel.Contains(point)) { hover=null;return false; }
            var ray=cam.ScreenPointToRay(new Vector2(point.x,Screen.height-point.y));
            hover=Pick(ray);
            if(!press) return false;
            if(tab==Page.Yard)
            {
                // Взгляд вдоль склона может пересечь старую плоскость
                // далеко за выбранным двором. Ищем первый участок грунта.
                var p=ray.origin/pop.vs;
                var step=ray.direction;
                float reach=cam.farClipPlane/pop.vs;
                for(int i=0;i<reach;i++,p+=step)
                {
                    int x=Mathf.FloorToInt(p.x),z=Mathf.FloorToInt(p.z);
                    if((uint)x>=VoxelWorld.MapSide || (uint)z>=VoxelWorld.MapSide) break;
                    if(p.y>VoxelWorld.MapHeight && step.y>=0) break;
                    if(p.y>pop.village.GroundAt(x,z)+1) continue;
                    ChooseYard(new Vector3Int(x,Mathf.FloorToInt(p.y),z));
                    break;
                }
            }
            else
            {
                Select(hover);
                if(hover!=null && (tab==Page.Population || tab==Page.Markers))tab=Page.Overview;
            }
            return true;
        }

        internal void Draw(Camera cam)
        {
            if(tab==Page.Tree) { DrawTree(GameTabs.Body);return; }
            var panel=Panel;
            var e=Event.current;
            if(GUIUtility.hotControl==0 && Pointer(cam,e.mousePosition,e.type==EventType.MouseDown && e.button==0)) e.Use();
            if(paths) pop.DrawBehaviour(cam);
            if(tab==Page.Yard) YardOverlay(cam);
            if(Focus!=null) Overlay(cam,Focus);
            if(hover!=null && hover!=Focus) Mark(cam,hover,Color.yellow);
            if(pop.hero!=null && cam.WorldToScreenPoint(pop.hero.pos).z>0)
            {
                var center=ScreenPoint(cam,pop.hero.Bounds.center);
                var top=ScreenPoint(cam,pop.hero.Bounds.max);
                float radius=Mathf.Clamp(Mathf.Abs(top.y-center.y)+8,22,72);
                TargetBrackets(new Rect(center.x-radius,center.y-radius,radius*2,radius*2),playerColor);
                XenoMenu.Banner(new Rect(center.x-45,center.y-radius-29,90,25),"ИГРОК",playerColor);
            }
            DrawPanel(panel);
        }

        static Vector2 ScreenPoint(Camera cam,Vector3 point)
        {
            var v=cam.WorldToScreenPoint(point);
            return new Vector2(v.x,Screen.height-v.y);
        }
        static void Mark(Camera cam,Creature c,Color color)
        {
            if(c.body==null || cam.WorldToScreenPoint(c.position).z<=0) return;
            var pt=ScreenPoint(cam,c.body.Bounds.center);
            XenoMenu.Banner(new Rect(pt.x-30,pt.y-15,60,30),"#"+c.id,color);
        }

        void Overlay(Camera cam,Creature c)
        {
            if(Event.current.type!=EventType.Repaint || c.body==null) return;
            Mark(cam,c,Color.cyan);
            var matrix=GUI.matrix;
            var color=GUI.color;
            void Line(Vector3 a,Vector3 b,Color tint)
            {
                var p=ScreenPoint(cam,a);
                var d=ScreenPoint(cam,b)-p;
                GUI.color=tint;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,p);
                GUI.DrawTexture(new Rect(p.x,p.y,d.magnitude,2),Texture2D.whiteTexture);
                GUI.matrix=matrix;
            }
            void Circle(float radius,Color tint)
            {
                var d=Vector3.right*radius;
                for(int i=1;i<=48;i++)
                {
                    var next=Quaternion.Euler(0,7.5f*i,0)*Vector3.right*radius;
                    Line(c.position+d,c.position+next,tint); d=next;
                }
            }
            if(vision) Circle(Sight(c),Color.green);
            if(hearing && lastNoise.TryGetValue(c.id,out var noise)) Line(c.position,noise,Color.magenta);
            if(memory && c.memory>0) Line(c.position,c.lastSeen,Color.yellow);
            if(reach && c.tool!=null)
            {
                var heading=c.body.Striking?c.body.StrikeHeading:c.facing;
                float arc=c.Gear.arc;
                float inner=c.body.radius+c.Gear.inner;
                float outer=c.body.radius+c.Gear.reach;
                var prev=Quaternion.AngleAxis(-arc*.5f,Vector3.up)*heading;
                Line(c.position+prev*inner,c.position+prev*outer,Color.red);
                for(int i=1;i<=32;i++)
                {
                    var dir=Quaternion.AngleAxis(arc*(i/32f-.5f),Vector3.up)*heading;
                    Line(c.position+prev*outer,c.position+dir*outer,Color.red);
                    Line(c.position+prev*inner,c.position+dir*inner,Color.yellow);
                    prev=dir;
                }
                Line(c.position+prev*inner,c.position+prev*outer,Color.red);
            }
            else if(reach && !c.profile.CanDive) Circle(Reach(c),Color.red);
            if(reach && c.diving) Line(c.diveStart,c.diveEnd,Color.red);
            if(speed && measuredId==c.id && interval>0) Line(c.position,c.position+velocity/interval,Color.cyan);
            if(meeting && c.meeting!=null) Line(c.position,(Vector3)c.meeting.Top*pop.vs,Color.white);
            if(links) foreach(var a in pop.active)
            {
                if(a.root==c.root) continue;
                var t=pop.Opinion(c,a);
                if(t!=null || Related(c,a)) Line(c.position,a.position,
                    pop.CloseTo(c,a)?Color.green:t!=null && t.trust<25?Color.red:Color.yellow);
            }
            GUI.color=color;
        }
        internal readonly Dictionary<int,Vector3> lastNoise=new();
    }
}
