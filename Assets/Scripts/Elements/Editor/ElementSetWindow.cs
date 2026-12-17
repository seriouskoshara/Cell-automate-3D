using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CellGame.Elements.EditorTools
{
    public class ElementSetWindow : EditorWindow
    {
        ElementSet set;
        int tab;
        int selMat = -1;
        int selBase = -1, selTop = -1;
        int selA = -1, selB = -1;
        bool showPhysics;
        Vector2 scrollList, scrollDetail, scrollMatrix, scrollTrans;
        static readonly string[] Tabs = { "Материи", "Поддержка", "Реакции", "Переходы", "Проверка" };

        [MenuItem("CellGame/Редактор элементов")]
        static void Open()
        {
            var w = GetWindow<ElementSetWindow>("Элементы");
            w.minSize = new Vector2(760, 460);
        }

        void OnGUI()
        {
            set = (ElementSet)EditorGUILayout.ObjectField("ElementSet", set, typeof(ElementSet), false);
            if (set == null)
            {
                EditorGUILayout.HelpBox("Выберите ассет ElementSet.", MessageType.Info);
                return;
            }

            var t = Event.current.type;
            if (t != EventType.Layout && t != EventType.Repaint)
                Undo.RecordObject(set, "ElementSet");

            tab = GUILayout.Toolbar(tab, Tabs);
            EditorGUILayout.Space();

            switch (tab)
            {
                case 0: DrawMaterials(); break;
                case 1: DrawSupport(); break;
                case 2: DrawReactions(); break;
                case 3: DrawTransitions(); break;
                case 4: DrawValidation(); break;
            }

            if (GUI.changed) EditorUtility.SetDirty(set);
        }

        void OnEnable() { Undo.undoRedoPerformed += Repaint; }
        void OnDisable() { Undo.undoRedoPerformed -= Repaint; }

        int MatPopup(string label, int id, bool any, System.Func<MaterialDef, bool> filter, string anyLabel = "(любой)")
        {
            var ids = new List<int>();
            var names = new List<string>();
            if (any) { ids.Add(-1); names.Add(anyLabel); }
            foreach (var m in set.materials)
            {
                if (filter != null && !filter(m)) continue;
                ids.Add(m.id);
                names.Add(m.name + " [" + m.layer + "]");
            }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = label == null
                ? EditorGUILayout.Popup(idx, names.ToArray())
                : EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        void DrawPhysicsSettings()
        {
            if (set.physics == null) set.physics = new PhysicsSettings();
            var p = set.physics;
            EditorGUIUtility.labelWidth = 200;
            p.blastImpulse = EditorGUILayout.FloatField("Импульс от энергии", p.blastImpulse);
            p.maxSpeed = EditorGUILayout.Slider("Макс. скорость", p.maxSpeed, 0.1f, 8f);
            p.stopSpeed = EditorGUILayout.FloatField("Скорость остановки", p.stopSpeed);
            p.frictionScale = EditorGUILayout.FloatField("Масштаб трения", p.frictionScale);
            p.impactDamage = EditorGUILayout.FloatField("Урон от удара", p.impactDamage);
            p.gasPush = EditorGUILayout.FloatField("Выталкивание газа", p.gasPush);
            p.maxParticles = Mathf.Max(16, EditorGUILayout.IntField("Лимит частиц", p.maxParticles));
            p.landRadius = EditorGUILayout.IntSlider("Поиск места", p.landRadius, 0, 8);
            p.landWaitTicks = Mathf.Max(1, EditorGUILayout.IntField("Ожидание места (тики)", p.landWaitTicks));
            EditorGUIUtility.labelWidth = 0;
        }

        void DrawMaterials()
        {
            showPhysics = EditorGUILayout.Foldout(showPhysics, "Общие настройки физики (частицы, взрыв)", true);
            if (showPhysics) DrawPhysicsSettings();
            ElementLookEditor.DrawLightSettings(set);

            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.BeginVertical(GUILayout.Width(230));
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Добавить"))
            {
                var m = set.AddMaterial("Новая материя", MatLayer.Surface, MatCategory.Solid);
                selMat = m.id;
            }
            GUI.enabled = set.Find(selMat) != null;
            if (GUILayout.Button("Копия"))
            {
                var src = set.Find(selMat);
                var copy = JsonUtility.FromJson<MaterialDef>(JsonUtility.ToJson(src));
                copy.id = set.nextId++;
                copy.name = src.name + " копия";
                set.materials.Add(copy);
                selMat = copy.id;
            }
            if (GUILayout.Button("Удалить"))
            {
                int links = set.CountLinks(selMat);
                string msg = "Удалить '" + set.NameOf(selMat) + "'?";
                if (links > 0) msg += "\nСвязанных правил и записей поддержки: " + links + ". Они тоже будут удалены.";
                if (EditorUtility.DisplayDialog("Удаление материи", msg, "Удалить", "Отмена"))
                {
                    set.RemoveMaterial(selMat);
                    selMat = -1;
                    GUIUtility.ExitGUI();
                }
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Перенести слои (старый → новый)"))
            {
                int n = set.MigrateLayers();
                EditorUtility.DisplayDialog("Перенос слоёв", "Материй перенесено: " + n, "OK");
            }

            scrollList = EditorGUILayout.BeginScrollView(scrollList, GUILayout.Width(230));
            foreach (var m in set.materials)
            {
                var style = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleLeft };
                if (m.id == selMat) style.fontStyle = FontStyle.Bold;
                var old = GUI.backgroundColor;
                GUI.backgroundColor = m.id == selMat ? Color.cyan : Color.white;
                if (GUILayout.Button("#" + m.id + "  " + m.name + "  [" + m.layer + "]", style)) selMat = m.id;
                GUI.backgroundColor = old;
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical();
            scrollDetail = EditorGUILayout.BeginScrollView(scrollDetail);
            var cur = set.Find(selMat);
            if (cur == null)
            {
                EditorGUILayout.HelpBox("Выберите материю слева.", MessageType.None);
            }
            else
            {
                int selfId = cur.id;
                EditorGUILayout.LabelField("ID (постоянный)", cur.id.ToString());
                cur.name = EditorGUILayout.TextField("Имя", cur.name);
                cur.category = (MatCategory)EditorGUILayout.EnumPopup("Категория", cur.category);
                cur.layer = (MatLayer)EditorGUILayout.EnumPopup("Слой", cur.layer);
                EditorGUILayout.Space();
                cur.hp = EditorGUILayout.IntField("Прочность (HP на клетку)", cur.hp);
                cur.density = Mathf.Max(1, EditorGUILayout.IntField("Масса клетки", cur.density));
                cur.pierceCost = EditorGUILayout.FloatField("Стоимость пробития", cur.pierceCost);

                cur.flammable = EditorGUILayout.Toggle("Горючесть", cur.flammable);
                if (cur.flammable)
                {
                    cur.burnResultId = MatPopup("Во что сгорает", cur.burnResultId, true,
                        m => m.id != selfId && m.layer != MatLayer.Substrate, "(исчезает)");
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Время жизни", EditorStyles.boldLabel);
                cur.lifetimeTicks = Mathf.Max(0, EditorGUILayout.IntField("Время жизни (тики, 0 = вечно)", cur.lifetimeTicks));
                if (cur.lifetimeTicks > 0)
                {
                    EditorGUILayout.LabelField("   при 30 тиках в секунду", (cur.lifetimeTicks / 30f).ToString("0.0") + " с");
                    cur.lifetimeJitter = EditorGUILayout.Slider("Разброс", cur.lifetimeJitter, 0f, 1f);
                    cur.lifetimeResultId = MatPopup("Во что превращается", cur.lifetimeResultId, true,
                        m => m.id != selfId && m.layer != MatLayer.Substrate, "(исчезает)");
                }

                if (cur.layer == MatLayer.Liquid)
                {
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("Жидкость", EditorStyles.boldLabel);
                    cur.fluidCapacity = EditorGUILayout.IntSlider("Средняя глубина (мягкий лимит)", cur.fluidCapacity, 2, 30);
                    cur.fluidTension = EditorGUILayout.IntSlider("Натяжение (глубина края)", cur.fluidTension, 0, 6);
                    cur.fluidCohesion = EditorGUILayout.Slider("Сцепление", cur.fluidCohesion, 0f, 1f);
                    cur.fluidDrainPull = EditorGUILayout.Slider("Тяга к стоку", cur.fluidDrainPull, 0f, 1f);
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Физика", EditorStyles.boldLabel);
                if (cur.layer == MatLayer.Substrate)
                {
                    cur.friction = EditorGUILayout.Slider("Трение (тормозит частицы)", cur.friction, 0f, 1f);
                }
                else
                {
                    if (cur.layer == MatLayer.Liquid)
                        cur.friction = EditorGUILayout.Slider("Трение (тормозит частицы над ней)", cur.friction, 0f, 1f);
                    else
                        cur.friction = EditorGUILayout.Slider("Трение (о стену)", cur.friction, 0f, 1f);
                    bool movable = cur.layer == MatLayer.Liquid || (cur.layer == MatLayer.Surface && cur.category != MatCategory.Solid);
                    if (cur.layer == MatLayer.Surface && cur.category == MatCategory.Solid)
                        EditorGUILayout.LabelField("   Твёрдое не поднимается взрывом: только урон. Тела будут на этапе 2.", EditorStyles.miniLabel);
                    if (movable)
                    {
                        cur.moveThreshold = Mathf.Max(0f, EditorGUILayout.FloatField("Порог сдвига (импульс)", cur.moveThreshold));
                        cur.restitution = EditorGUILayout.Slider("Упругость (отскок)", cur.restitution, 0f, 1f);
                        if (cur.layer == MatLayer.Surface)
                        {
                            var curLayer = cur.layer;
                            cur.fragmentResultId = MatPopup("Во что раскалывается при ударе", cur.fragmentResultId, true,
                                m => m.id != selfId && m.layer == curLayer, "(не раскалывается)");
                        }
                    }
                }

                EditorGUILayout.Space();
                cur.walkable = EditorGUILayout.Toggle("Проходимо для игрока", cur.walkable);
                cur.blocksBullets = EditorGUILayout.Toggle("Блокирует пули", cur.blocksBullets);
                cur.blocksLiquid = EditorGUILayout.Toggle("Блокирует жидкость и газ", cur.blocksLiquid);
                cur.blocksLight = EditorGUILayout.Toggle("Блокирует свет", cur.blocksLight);
                ElementLookEditor.DrawMaterialLook(set, cur);
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        void DrawSupport()
        {
            set.defaultSupport = (SupportBehavior)EditorGUILayout.EnumPopup("Поведение по умолчанию (нет записи)", set.defaultSupport);
            EditorGUILayout.LabelField("Строки: основание (слой ниже). Столбцы: материя сверху (слой выше). Берётся запись от ближайшего нижнего слоя.", EditorStyles.miniLabel);

            var bases = set.materials.Where(m => m.layer != MatLayer.Effect)
                .OrderBy(m => ElementSet.LayerOrder(m.layer)).ThenBy(m => m.id).ToList();
            var tops = set.materials.Where(m => m.layer != MatLayer.Substrate)
                .OrderBy(m => ElementSet.LayerOrder(m.layer)).ThenBy(m => m.id).ToList();

            scrollMatrix = EditorGUILayout.BeginScrollView(scrollMatrix, GUILayout.Height(position.height * 0.5f));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(150));
            foreach (var tp in tops) GUILayout.Label(Short(tp.name, 11), EditorStyles.miniBoldLabel, GUILayout.Width(80));
            EditorGUILayout.EndHorizontal();
            foreach (var bs in bases)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(Short(bs.name, 22), GUILayout.Width(150));
                foreach (var tp in tops)
                {
                    if (ElementSet.LayerOrder(tp.layer) <= ElementSet.LayerOrder(bs.layer))
                    {
                        GUILayout.Label("", GUILayout.Width(80));
                        continue;
                    }
                    var e = set.FindSupport(bs.id, tp.id);
                    string txt = e != null ? e.behavior.ToString() : "·" + set.defaultSupport;
                    var old = GUI.backgroundColor;
                    if (bs.id == selBase && tp.id == selTop) GUI.backgroundColor = Color.cyan;
                    else if (e == null) GUI.backgroundColor = new Color(1f, 1f, 1f, 0.6f);
                    if (GUILayout.Button(Short(txt, 11), GUILayout.Width(80))) { selBase = bs.id; selTop = tp.id; }
                    GUI.backgroundColor = old;
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();

            if (set.Find(selBase) == null || set.Find(selTop) == null) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(set.NameOf(selBase) + "  →  " + set.NameOf(selTop), EditorStyles.boldLabel);
            var cur = set.FindSupport(selBase, selTop);
            if (cur == null)
            {
                EditorGUILayout.LabelField("Записи нет, действует поведение по умолчанию: " + set.defaultSupport);
                if (GUILayout.Button("Создать запись"))
                    set.support.Add(new SupportEntry { baseId = selBase, topId = selTop, behavior = set.defaultSupport });
            }
            else
            {
                cur.behavior = (SupportBehavior)EditorGUILayout.EnumPopup("Поведение", cur.behavior);
                if (cur.behavior == SupportBehavior.Converts)
                    cur.resultId = MatPopup("Результат", cur.resultId, false, null);
                if (cur.behavior == SupportBehavior.Absorbs || cur.behavior == SupportBehavior.Sinks || cur.behavior == SupportBehavior.Converts)
                    cur.rate = EditorGUILayout.Slider("Скорость", cur.rate, 0f, 1f);
                if (GUILayout.Button("Удалить запись (вернуть по умолчанию)"))
                    set.support.Remove(cur);
            }
        }

        void DrawReactions()
        {
            EditorGUILayout.LabelField("Строка A, столбец B. Направление учитывается. Столбец '(любой)' для правил с любым участником B. В ячейке число правил.", EditorStyles.miniLabel);
            var list = set.materials.Where(m => m.layer != MatLayer.Substrate)
                .OrderBy(m => ElementSet.LayerOrder(m.layer)).ThenBy(m => m.id).ToList();
            var cols = new List<int>();
            cols.Add(-1);
            foreach (var m in list) cols.Add(m.id);

            scrollMatrix = EditorGUILayout.BeginScrollView(scrollMatrix, GUILayout.Height(position.height * 0.4f));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(100));
            foreach (var c in cols) GUILayout.Label(Short(c < 0 ? "(любой)" : set.NameOf(c), 10), EditorStyles.miniBoldLabel, GUILayout.Width(60));
            EditorGUILayout.EndHorizontal();
            foreach (var a in list)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(Short(a.name, 16), GUILayout.Width(100));
                foreach (var c in cols)
                {
                    int n = CountContact(a.id, c);
                    var old = GUI.backgroundColor;
                    if (a.id == selA && c == selB) GUI.backgroundColor = Color.cyan;
                    if (GUILayout.Button(n > 0 ? n.ToString() : "·", GUILayout.Width(60))) { selA = a.id; selB = c; }
                    GUI.backgroundColor = old;
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();

            if (set.Find(selA) == null) return;
            if (selB != -1 && set.Find(selB) == null) return;

            EditorGUILayout.LabelField(set.NameOf(selA) + "  на  " + set.NameOf(selB), EditorStyles.boldLabel);
            if (GUILayout.Button("Добавить правило"))
                set.rules.Add(new ElementRule { evt = RuleEvent.Contact, aId = selA, bId = selB });

            scrollTrans = EditorGUILayout.BeginScrollView(scrollTrans);
            for (int i = 0; i < set.rules.Count; i++)
            {
                var r = set.rules[i];
                if (r.evt != RuleEvent.Contact && r.evt != RuleEvent.OnSubstrate) continue;
                if (r.aId != selA || r.bId != selB) continue;
                if (DrawRule(r)) { set.rules.RemoveAt(i); GUIUtility.ExitGUI(); }
            }
            EditorGUILayout.EndScrollView();
        }

        void DrawTransitions()
        {
            if (GUILayout.Button("Добавить переход"))
                set.rules.Add(new ElementRule { name = "Новый переход", evt = RuleEvent.Periodic });

            scrollTrans = EditorGUILayout.BeginScrollView(scrollTrans);
            for (int i = 0; i < set.rules.Count; i++)
            {
                var r = set.rules[i];
                if (r.evt == RuleEvent.Contact || r.evt == RuleEvent.OnSubstrate) continue;
                if (DrawRule(r)) { set.rules.RemoveAt(i); GUIUtility.ExitGUI(); }
            }
            EditorGUILayout.EndScrollView();
        }

        bool DrawRule(ElementRule r)
        {
            bool delete = false;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            r.name = EditorGUILayout.TextField(r.name);
            if (GUILayout.Button("Удалить правило", GUILayout.Width(120))) delete = true;
            EditorGUILayout.EndHorizontal();

            r.evt = (RuleEvent)EditorGUILayout.EnumPopup("Событие", r.evt);
            r.aId = MatPopup("Участник A", r.aId, false, null);
            r.bId = MatPopup("Участник B", r.bId, true, null);
            r.chance = EditorGUILayout.Slider("Вероятность", r.chance, 0f, 1f);
            r.delayTicks = Mathf.Max(0, EditorGUILayout.IntField("Задержка (тики)", r.delayTicks));
            r.priority = EditorGUILayout.IntField("Приоритет", r.priority);
            r.stopAfter = EditorGUILayout.Toggle("Остановить список после срабатывания", r.stopAfter);

            EditorGUILayout.LabelField("Действия", EditorStyles.boldLabel);
            for (int k = 0; k < r.actions.Count; k++)
            {
                var a = r.actions[k];
                EditorGUILayout.BeginHorizontal();
                a.type = (ActionType)EditorGUILayout.EnumPopup(a.type, GUILayout.Width(150));
                bool needMat = a.type == ActionType.ReplaceSelf || a.type == ActionType.ReplaceOther || a.type == ActionType.SpawnByproduct;
                bool needAmt = a.type == ActionType.ChangeAmountSelf || a.type == ActionType.ChangeAmountOther;
                if (needMat) a.materialId = MatPopup(null, a.materialId, false, null);
                if (needAmt)
                {
                    a.amount = EditorGUILayout.IntField(a.amount, GUILayout.Width(60));
                    GUILayout.Label("(поверхность: урон HP, жидкость/газ: объём)", EditorStyles.miniLabel);
                }
                if (a.type == ActionType.Explode)
                {
                    GUILayout.Label("радиус", GUILayout.Width(45));
                    a.amount = Mathf.Max(1, EditorGUILayout.IntField(a.amount, GUILayout.Width(40)));
                    GUILayout.Label("сила", GUILayout.Width(32));
                    a.power = Mathf.Max(0f, EditorGUILayout.FloatField(a.power, GUILayout.Width(50)));
                    GUILayout.Label("заливка", GUILayout.Width(50));
                    a.materialId = MatPopup(null, a.materialId, true, null, "(нет)");
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("X", GUILayout.Width(24))) { r.actions.RemoveAt(k); GUIUtility.ExitGUI(); }
                EditorGUILayout.EndHorizontal();
            }
            if (GUILayout.Button("+ действие", GUILayout.Width(100))) r.actions.Add(new RuleAction());
            EditorGUILayout.EndVertical();
            return delete;
        }

        void DrawValidation()
        {
            var errors = new List<string>();
            var warnings = new List<string>();
            set.Validate(errors, warnings);
            scrollDetail = EditorGUILayout.BeginScrollView(scrollDetail);
            if (errors.Count == 0 && warnings.Count == 0)
                EditorGUILayout.HelpBox("Ошибок и предупреждений нет.", MessageType.Info);
            foreach (var e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            EditorGUILayout.EndScrollView();
        }

        int CountContact(int a, int b)
        {
            int n = 0;
            foreach (var r in set.rules)
                if ((r.evt == RuleEvent.Contact || r.evt == RuleEvent.OnSubstrate) && r.aId == a && r.bId == b) n++;
            return n;
        }

        static string Short(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }
    }
}