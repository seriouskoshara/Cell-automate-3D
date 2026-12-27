using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal Inspector debug;

    internal sealed partial class Inspector
    {
        readonly VillagePopulation pop;
        readonly List<StatStep> steps=new();
        readonly HashSet<Stat> expanded=new();
        readonly Dictionary<int,Queue<string>> events=new();
        internal bool close,freeze;
        int tab;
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
        static readonly string[] intents={"Покой","Обход","Домой","Проверка","Поиск","Погоня","Удар","За ружьём",
            "Смещение","Заряжание","Манёвр","Укрытие","Зов","Защита","Фланг"};
        static readonly string[] statNames={"Максимум HP","Диаметр, кл.","Высота, кл.","Масса","Скорость, м/с","Сила","Период, с",
            "Лечение, HP/с","Физическая защита","Огонь","Взрыв","Ток","Химия","Удушье","Обзор, м","Память, с","Окрик, с",
            "Замах, с","Урон","Импульс","Контакт, м","Разброс, °","Заряжание, с","Дальность, м","Упреждение","Выстрел, с",
            "Таран, с","Пикирование, м/с","Отлёт и пауза, с","Деление","Выделение, ед/с","Запас, ед/с","Шаг","Прыжок","Заряжание",
            "Разгон, м/с²","Торможение, м/с²","Поворот, °/с"};
        static readonly string[] sources={"Вид","Комплекция","Поколение","Мутация","Минимум","Навык","Гнев","Ярость",
            "Патруль","Товарищи","Таран","Прикрытие","Куст","Сетка","Покрытие","Вода","Тело","Цель","Забег","Патрон","Общее",
            "Особенность","Опьянение","Заражение"};
        static readonly string[] operations={"=","+","доля +","×","÷ (1 +","минимум","максимум"};
        static string Title(Creature c) => $"#{c.id}  {c.name??species[(int)c.kind]}";
        static string State(Creature c) => c.excluded?"За оболочкой":c.retired?"Разделился":c.life.Dead?"Погиб":c.body==null?"Выгружен":"Активен";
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
                Log(c,intents[(int)c.intent]+" • "+(c.visible?"видит цель":c.memory>0?"помнит цель":"нет контакта"));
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
            measuredId=0;
            scroll=default;
            if(c!=null) Log(c,"Выбор");
        }

        static void Row(string s) => GUILayout.Label(s);
        static void Jump(int id,Inspector ui)
        {
            if(id<=0) return;
            var target=ui.pop.all.Find(a=>a.id==id) ?? ui.pop.archive.Find(a=>a.id==id);
            if(target!=null && GUILayout.Button(Title(target))) { ui.Select(target); ui.tab=0; }
        }

        string Source(StatStep s)
        {
            string label=s.source switch
            {
                StatSource.Species=>species[s.key],StatSource.Skill=>((Skill)s.key).ToString(),
                StatSource.Trait=>new Relic {kind=(Mutation)s.key}.Title,
                StatSource.Coating when s.key>0=>pop.registry.surfaces.names[s.key],
                StatSource.Equipment=>pop.village.data.Weapon((ToolKind)s.key).title,
                StatSource.Build=>$"Комплекция {s.key}",_=>sources[(int)s.source]
            };
            if(s.level>1) label+=" ×"+s.level;
            if(s.seconds>=0) label+=$" ({s.seconds:0.00} с)";
            return label;
        }

        void StatsPage(Creature c)
        {
            pop.Explain(c,steps);
            foreach(var group in steps.GroupBy(s=>s.stat))
            {
                bool open=expanded.Contains(group.Key);
                if(GUILayout.Button($"{(open?"−":"+")}  {statNames[(int)group.Key]}     {group.Last().after:0.####}"))
                {
                    if(open) expanded.Remove(group.Key); else expanded.Add(group.Key);
                }
                if(!open) continue;
                foreach(var s in group)
                {
                    var op=operations[(int)s.op]+$" {s.operand:0.####}"+(s.op==StatOp.DivideByRate?")":"");
                    Row($"   {Source(s)}  {op}   →   {s.after:0.####}");
                }
            }
        }

        void Card(Creature c)
        {
            bool live=c.body!=null && c.Alive;
            Row($"{Title(c)}   •   {State(c)}   •   HP {c.life.HP:0.#} / {c.life.Max:0.#}");
            if(GUILayout.Button("Показать на карте")) mapTarget=c;
            if(c.lot>=0 && GUILayout.Button("Дом и хозяйство")) VisitYard(c.lot,false);
            if(GUILayout.Button("По текущей позиции"))
                ChooseYard(Vector3Int.FloorToInt(c.position/pop.vs));
            if(c.meeting!=null && !c.meeting.pier && GUILayout.Button("Место встречи"))
                VisitYard(c.meeting.near,true);
            if(c.resident is Resident person)
            {
                Row($"{person.AgeGroup} • {pop.village.data.Get(person.role).label} • {person.temper}");
                Row($"{c.Condition} • {c.activity??"дома"} • стрельба {c.skill}");
                Row(string.Join(", ",person.traits.Concat(person.interests).Select(id=>pop.village.data.Get(id).label)));
            }
            Row($"Дом {(c.pack<0?"—":c.lot.ToString())}   •   {Place(c)}   •   корень #{c.root}");
            Row($"X {c.position.x:0.0}   Z {c.position.z:0.0} м   •   "+(live?intents[(int)c.intent]:"ИИ недоступен"));
            Row((live && measuredId==c.id?$"Измерено {measured:0.00} м/с за {interval:0.00} с":"Измерение недоступно")+
                (c.anger>0?$"   •   гнев {c.anger:0.0} с":c.furious?"   •   ярость":""));
            if(!live) Row($"Последняя запись в {c.asleepSince:0.00} с");
            if(c.retired)
                foreach(var a in pop.all.Where(a=>a.ancestors.Contains(c.id))) Jump(a.id,this);
            switch(tab)
            {
                case 0: StatsPage(c); break;
                case 1:
                    Row(c.rifle!=null?$"ТОЗ • двор {c.rifle.lot} • {c.rifle.rounds}/2, зарядка {c.rifle.reload:0.00} с":
                        c.tool!=null?$"{c.Gear.title} №{c.tool.id} • из двора {c.tool.lot}":
                        c.Person?"Кулаки":c.profile.CanDive?"Пикирование":c.profile.CanCharge?"Удар и таран":"Удар");
                    Row($"Пауза {Mathf.Max(0,c.cooldown):0.00} с • сила {c.force:0.##}");
                    if(c.rifle!=null) Row($"Навык {c.skill} • выстрелов {c.shots}");
                    if(live) Row(c.diving?"Снижение":c.charge>0?"Разбег":c.body.WindingUp?"Замах":"Ожидание");
                    break;
                case 2:
                    if(!live) { Row("Нет активного тела"); break; }
                    Row($"Цель {(c.target==null?"—":c.target==pop.hero?"герой":"противник")} • видимость {(c.visible?"да":"нет")}");
                    if(c.heard!=0) Row($"Окрик {c.heard} • #{c.caller} • {c.callReason} • {c.heardAt:0.0} с • {c.callOrigin}");
                    Row($"Память {c.memory:0.0} с • отметка {c.lastSeen} • путь {c.path.Count} точек");
                    Row($"Товарищей рядом {c.friends} • зов через {Mathf.Max(0,c.callTimer):0.0} с");
                    break;
                case 3:
                    if(c.resident!=null)
                    {
                        Row($"{c.name}, {c.resident.age} • {c.resident.origin} • в деревне {c.resident.years} лет");
                        if(c.resident.hasLook)
                        {
                            var personLook=c.resident.look;
                            Row($"{personLook.build} • рост {c.height:0.####} кл. • разброс {personLook.heightOffset:+0;-0;0}/16");
                            Row($"{personLook.top} • {personLook.upper} / {personLook.bottom} • {personLook.lower}");
                            var shape=c.morph;
                            if(shape.torso+shape.lungs+shape.legs+shape.extra>0)
                                Row($"Корпус +{shape.torso*.1f:0.#}% • лёгкие +{shape.lungs*.1f:0.#}%\nНоги +{shape.legs*.1f:0.#}% • длина +{shape.extra}/16");
                            if(c.resizing && live)Row("Изменение тела ожидает свободного места или завершения деления");
                        }
                        if(GUILayout.Button("Семейное дерево"))
                        { familyMode=true;selectedPerson=c.resident;query="";scroll=default;tab=7; }
                        foreach(var r in pop.Kin(c.resident))
                        {
                            Row($"{r.fullName} • {(r.present?"№"+r.lot:r.origin)}");
                            if(r.present) Jump(r.id,this);
                        }
                    }
                    Row($"Супруг #{c.spouse} • хозяин #{c.owner} • компания {c.company} • стая {c.pack}");
                    if(c.resident!=null && c.lot>=0 && GUILayout.Button("Знакомые и встречи на карте"))
                        ShowNetwork(c.resident);
                    foreach(var g in pop.groups.Where(g=>g.members.Contains(c.root)))
                        Row($"{g.title} • {g.roles[c.root]} • {(g.place.pier?"мостки":"у №"+g.place.near)} • {g.from}–{g.to}");
                    foreach(var pair in pop.ties.Where(t=>t.Key.from==c.root))
                    {
                        var t=pair.Value;
                        pop.ties.TryGetValue((pair.Key.to,c.root),out var back);
                        Row($"→ {pop.residents[pair.Key.to].fullName} • {string.Join(", ",t.reasons)}\nДоверие {t.trust} ← {back?.trust} • помощь {t.help} • {t.years} лет");
                        Jump(pair.Key.to,this);
                    }
                    foreach(var a in pop.all.Where(a=>Related(c,a))) Jump(a.id,this);
                    break;
                case 4:
                    Row($"Поколение {c.generation} • родитель #{c.parent} • цикл {c.cycle}");
                    foreach(var m in c.traits.Distinct()) Row($"{new Relic{kind=m}.Title} ×{c.Level(m)}");
                    if(c.substance!=0) Row($"{c.emission} • запас {c.reserve:0.00}");
                    break;
                case 5:
                    var surface=c.life.surface;
                    Row($"Шаг ×{surface.Walk:0.00} • прыжок ×{surface.Jump:0.00} • зарядка ×{surface.Reload:0.00}");
                    for(int i=1;i<pop.registry.n;i++)
                        if(surface[i]>0) Row($"{pop.registry.surfaces.names[i]}  {surface[i]:P1}");
                    break;
                case 6:
                    if(events.TryGetValue(c.id,out var q)) foreach(var e in q.Reverse()) Row(e);
                    break;
            }
        }

        static bool Related(Creature c,Creature a) => a!=c && (a.root==c.spouse || a.root==c.owner ||
            a.owner==c.root || c.company!=0 && a.company==c.company || c.pack!=0 && a.pack==c.pack);

        static readonly string[] tabs={"Параметры","Атака","ИИ","Связи","Эволюция","Слои","События","Население","Хозяйства"};
        static Rect Panel=>new(8,8,Mathf.Min(412,Screen.width-16),Screen.height-16);

        // Координаты IMGUI отсчитываются от верхнего края. Панель оставляет
        // событие кнопкам и полям, выбор в мире потребляет только ЛКМ.
        internal bool Pointer(Camera cam,Vector2 point,bool press)
        {
            if(Panel.Contains(point)) { hover=null;return false; }
            var ray=cam.ScreenPointToRay(new Vector2(point.x,Screen.height-point.y));
            hover=Pick(ray);
            if(!press) return false;
            if(tab==8 && new Plane(Vector3.up,-VillagePlan.Ground*pop.vs).Raycast(ray,out var distance))
                ChooseYard(Vector3Int.FloorToInt(ray.GetPoint(distance)/pop.vs));
            else Select(hover);
            return true;
        }

        internal void Draw(Camera cam)
        {
            var panel=Panel;
            var e=Event.current;
            if(Pointer(cam,e.mousePosition,e.type==EventType.MouseDown && e.button==0)) e.Use();
            if(paths) pop.DrawBehaviour(cam);
            if(tab==8) YardOverlay(cam);
            if(Focus!=null) Overlay(cam,Focus);
            if(hover!=null && hover!=Focus) Mark(cam,hover,Color.yellow);
            var color=GUI.color;
            GUI.color=new Color(.055f,.085f,.105f,.97f);
            GUI.DrawTexture(panel,Texture2D.whiteTexture);
            GUI.color=color;
            GUILayout.BeginArea(panel,GUI.skin.box);
            GUILayout.BeginHorizontal();
            Row("F8  /  СУЩЕСТВА");
            freeze=GUILayout.Toggle(freeze,"Пауза","button");
            if(GUILayout.Button("Снять")) Select(null);
            if(GUILayout.Button("Закрыть")) close=true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            vision=GUILayout.Toggle(vision,"Обзор"); hearing=GUILayout.Toggle(hearing,"Шум");
            memory=GUILayout.Toggle(memory,"Память"); paths=GUILayout.Toggle(paths,"Путь");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            reach=GUILayout.Toggle(reach,"Удар"); speed=GUILayout.Toggle(speed,"Ход");
            links=GUILayout.Toggle(links,"Связи"); meeting=GUILayout.Toggle(meeting,"Сбор");
            GUILayout.EndHorizontal();
            int next=GUILayout.SelectionGrid(tab,tabs,4);
            if(next!=tab) { tab=next; scroll=default; }
            scroll=GUILayout.BeginScrollView(scroll);
            if(tab==8) YardPage();
            else if(tab==7) PopulationPage();
            else if(Focus!=null) Card(Focus);
            else Row("Наведите на тело. ЛКМ закрепляет выбор.");
            GUILayout.EndScrollView();
            GUILayout.EndArea();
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
            var saved=GUI.color;
            GUI.color=color;
            GUI.Box(new Rect(pt.x-30,pt.y-15,60,30),"#"+c.id);
            GUI.color=saved;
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
