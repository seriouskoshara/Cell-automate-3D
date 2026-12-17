using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using CellGame.Elements;
using CellGame.Play;

namespace CellGame.WorldGen.EditorTools
{
    // Окно настроек генератора мира. Предпросмотра нет: настройки, проверка и кнопка генерации,
    // результат смотрится в сцене на объекте WorldGenView.
    public class WorldGenWindow : EditorWindow
    {
        WorldGenSet set;
        int tab;
        int templateK = 3;
        Vector2 scroll;
        readonly HashSet<int> openRings = new HashSet<int>();
        readonly HashSet<long> openKinds = new HashSet<long>();
        readonly HashSet<int> openSectorRooms = new HashSet<int>();
        readonly List<string> errors = new List<string>();
        readonly List<string> warnings = new List<string>();
        string lastReport = "";
        static readonly string[] Tabs = { "Мир", "Кольца", "Секторы", "Проверка" };

        [MenuItem("CellGame/Генератор мира")]
        static void Open()
        {
            var w = GetWindow<WorldGenWindow>("Генератор мира");
            w.minSize = new Vector2(560, 480);
        }

        void OnEnable() { Undo.undoRedoPerformed += Repaint; }
        void OnDisable() { Undo.undoRedoPerformed -= Repaint; }

        void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            set = (WorldGenSet)EditorGUILayout.ObjectField("WorldGenSet", set, typeof(WorldGenSet), false);
            if (GUILayout.Button("Создать", GUILayout.Width(80))) CreateAsset();
            EditorGUILayout.EndHorizontal();
            if (set == null)
            {
                EditorGUILayout.HelpBox("Выберите или создайте ассет WorldGenSet.", MessageType.Info);
                return;
            }

            var t = Event.current.type;
            if (t != EventType.Layout && t != EventType.Repaint) Undo.RecordObject(set, "WorldGenSet");

            tab = GUILayout.Toolbar(tab, Tabs);
            EditorGUILayout.Space();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case 0: DrawWorld(); break;
                case 1: DrawRings(); break;
                case 2: DrawSectors(); break;
                case 3: DrawValidation(); break;
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            DrawGenerate();

            if (GUI.changed) EditorUtility.SetDirty(set);
        }

        void CreateAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject("Новый WorldGenSet", "MainWorldGenSet", "asset", "");
            if (string.IsNullOrEmpty(path)) return;
            var a = CreateInstance<WorldGenSet>();
            var es = AssetDatabase.FindAssets("t:ElementSet");
            if (es.Length > 0) a.elements = AssetDatabase.LoadAssetAtPath<ElementSet>(AssetDatabase.GUIDToAssetPath(es[0]));
            a.CreateTestSettings();
            AssetDatabase.CreateAsset(a, path);
            set = a;
            EnsureFillAsset();
            AssetDatabase.SaveAssets();
        }

        // ---------- выбор материалов по id ----------
        int MatPopup(string label, int id, MatLayer layer, bool solidOnly)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add("(не выбран)");
            if (set.elements != null)
                foreach (var m in set.elements.materials)
                {
                    if (m.layer != layer) continue;
                    if (solidOnly && m.category != MatCategory.Solid) continue;
                    ids.Add(m.id);
                    names.Add(m.name + (solidOnly ? "  [HP " + m.hp + "]" : ""));
                }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        // Правила наполнения, созданные в памяти (тестовые настройки), сохраняются ассетом рядом с WorldGenSet.
        void EnsureFillAsset()
        {
            if (set.fill == null || AssetDatabase.Contains(set.fill)) return;
            string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(set));
            if (string.IsNullOrEmpty(dir)) dir = "Assets";
            string path = AssetDatabase.GenerateUniqueAssetPath(dir.Replace('\\', '/') + "/MainFillSet.asset");
            AssetDatabase.CreateAsset(set.fill, path);
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
        }

        // Объект или пятно из правил наполнения по id.
        int FeaturePopup(string label, int id, FeatureKind kind, params GUILayoutOption[] opts)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add("(не выбран)");
            if (set.fill != null)
                foreach (var f in set.fill.features)
                {
                    // для объектов комнаты показываем и постройки (тоже ставятся по доле)
                    bool ok = f.kind == kind || (kind == FeatureKind.Object && f.kind == FeatureKind.Building);
                    if (!ok) continue;
                    ids.Add(f.id);
                    names.Add(kind == FeatureKind.Object ? (f.kind == FeatureKind.Building ? "Постройки/" : "Объекты/") + f.name : f.name);
                }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = string.IsNullOrEmpty(label) ? EditorGUILayout.Popup(idx, names.ToArray(), opts) : EditorGUILayout.Popup(label, idx, names.ToArray(), opts);
            return ids[idx];
        }

        // ---------- вкладки ----------
        void DrawWorld()
        {
            EditorGUIUtility.labelWidth = 230;
            set.elements = (ElementSet)EditorGUILayout.ObjectField("ElementSet (материалы)", set.elements, typeof(ElementSet), false);
            set.seed = EditorGUILayout.IntField("Seed", set.seed);
            EditorGUILayout.LabelField("Секторов X", set.sectors.Count + " (задаётся списком на вкладке Секторы)");
            set.zones = EditorGUILayout.IntField("Зон основного пути Y", set.zones);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Правила толщины стен", EditorStyles.boldLabel);
            var w = set.wallRules;
            w.radialInSector = (WallWeight)EditorGUILayout.EnumPopup("Радиальная внутри сектора", w.radialInSector);
            w.radialSectorBorder = (WallWeight)EditorGUILayout.EnumPopup("Граница секторов", w.radialSectorBorder);
            w.arcInZone = (WallWeight)EditorGUILayout.EnumPopup("Дуговая внутри зоны", w.arcInZone);
            w.arcZoneBorder = (WallWeight)EditorGUILayout.EnumPopup("Граница зоны и сейв-кольца", w.arcZoneBorder);
            w.arcOuter = (WallWeight)EditorGUILayout.EnumPopup("Внешняя граница и центр", w.arcOuter);
            set.minWall = EditorGUILayout.IntField("Мин. толщина стены (диаметр игрока)", set.minWall);
            set.minPassage = EditorGUILayout.IntField("Мин. проход", set.minPassage);
            set.gateWidth = EditorGUILayout.IntField("Проём ворот (0 = весь край)", set.gateWidth);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Насыщенность лабиринта (общее правило)", EditorStyles.boldLabel);
            var sr = set.saturationRules;
            sr.openAtZero = EditorGUILayout.Slider("Убрать стен при 0", sr.openAtZero, 0f, 1f);
            sr.openAtOne = EditorGUILayout.Slider("Убрать стен при 1", sr.openAtOne, 0f, 1f);
            set.arcFactor = EditorGUILayout.FloatField("Макс. дуга клетки / ширина кольца", set.arcFactor);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Центр и зона старта", EditorStyles.boldLabel);
            set.centerRadius = EditorGUILayout.IntField("Радиус центра", set.centerRadius);
            set.centerFloorId = MatPopup("Пол центра", set.centerFloorId, MatLayer.Substrate, false);
            set.fieldMargin = EditorGUILayout.IntField("Ширина зоны старта", set.fieldMargin);
            set.fieldFloorId = MatPopup("Пол зоны старта", set.fieldFloorId, MatLayer.Substrate, false);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Наполнение комнат", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            set.fill = (FillSet)EditorGUILayout.ObjectField("Правила наполнения (FillSet)", set.fill, typeof(FillSet), false);
            using (new EditorGUI.DisabledScope(set.fill == null))
                if (GUILayout.Button("Открыть", GUILayout.Width(70))) FillSetWindow.Open(set.fill);
            EditorGUILayout.EndHorizontal();
            if (set.fill == null)
            {
                if (GUILayout.Button("Создать FillSet с тестовыми правилами"))
                {
                    set.fill = CreateInstance<FillSet>();
                    set.fill.CreateTestRules(set.elements);
                    EnsureFillAsset();
                }
            }
            else
                EditorGUILayout.HelpBox("Как ставятся объекты (проход, проверки, шаги, подсыпка, поворот) - в FillSet. " +
                                        "Какие объекты и пятна у сектора - вкладка Секторы. Сколько и какого размера - вкладка Кольца.", MessageType.None);
            int legacy = 0;
            foreach (var sd in set.sectors) if (sd.rooms != null) foreach (var rk in sd.rooms) if (rk.items != null) legacy += rk.items.Count;
            if (legacy > 0)
            {
                EditorGUILayout.HelpBox("В секторах есть предметы старого формата: " + legacy + ". Их можно перенести в FillSet как объекты.", MessageType.Warning);
                using (new EditorGUI.DisabledScope(set.fill == null))
                    if (GUILayout.Button("Перенести старые предметы в FillSet"))
                    {
                        Undo.RecordObject(set.fill, "Миграция наполнения");
                        int n = set.MigrateItemsToFill();
                        EditorUtility.SetDirty(set.fill);
                        lastReport = "Перенесено предметов: " + n;
                    }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Статистика пробития", EditorStyles.boldLabel);
            set.holeWidth = EditorGUILayout.IntField("Ширина пролома", set.holeWidth);
            set.hpPerSchemeCell = EditorGUILayout.FloatField("HP за клетку схемы", set.hpPerSchemeCell);

            EditorGUILayout.Space();
            if (GUILayout.Button("Заполнить тестовыми настройками (X=6, Y=4, K=3)"))
            {
                if (EditorUtility.DisplayDialog("Тестовые настройки", "Все настройки этого ассета будут перезаписаны.", "Перезаписать", "Отмена"))
                {
                    if (set.fill != null) Undo.RecordObject(set.fill, "Тестовые правила");
                    set.CreateTestSettings();
                    EnsureFillAsset();
                    EditorUtility.SetDirty(set.fill);
                }
            }
            EditorGUIUtility.labelWidth = 0;
        }

        void DrawRings()
        {
            EditorGUILayout.HelpBox("Кольца перечислены снаружи внутрь. Первое и последнее кольцо - сейв-кольца. " +
                                    "Подряд идущие кольца лабиринта образуют одну зону.", MessageType.None);
            EditorGUILayout.BeginHorizontal();
            templateK = Mathf.Max(1, EditorGUILayout.IntField("Колец в зоне K", templateK));
            if (GUILayout.Button("Собрать по шаблону: Y зон x K колец"))
            {
                if (EditorUtility.DisplayDialog("Шаблон колец", "Список колец будет пересобран. Параметры возьмутся из первого сейв-кольца и первого кольца лабиринта.", "Собрать", "Отмена"))
                    set.BuildRingTemplate(templateK);
            }
            EditorGUILayout.EndHorizontal();

            int total = 0;
            foreach (var r in set.rings) total += Mathf.Max(0, r.width);
            EditorGUILayout.LabelField("Колец " + set.rings.Count + ", зон " + set.CountRingZones() +
                                       ", радиус " + (set.centerRadius + total) + " клеток");
            EditorGUILayout.Space();

            int remove = -1, up = -1, down = -1, dup = -1;
            for (int i = 0; i < set.rings.Count; i++)
            {
                var r = set.rings[i];
                EditorGUILayout.BeginHorizontal();
                bool open = openRings.Contains(i);
                string head = (i + 1) + ". " + r.name + "   [" + (r.role == RingRole.Safe ? "сейв" : "лабиринт") + ", " + r.width + "]";
                bool now = EditorGUILayout.Foldout(open, head, true);
                if (now != open) { if (now) openRings.Add(i); else openRings.Remove(i); }
                if (GUILayout.Button("↑", GUILayout.Width(24))) up = i;
                if (GUILayout.Button("↓", GUILayout.Width(24))) down = i;
                if (GUILayout.Button("Копия", GUILayout.Width(56))) dup = i;
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = i;
                EditorGUILayout.EndHorizontal();
                if (!now) continue;

                EditorGUI.indentLevel++;
                EditorGUIUtility.labelWidth = 220;
                r.name = EditorGUILayout.TextField("Название", r.name);
                r.role = (RingRole)EditorGUILayout.EnumPopup("Роль", r.role);
                r.width = EditorGUILayout.IntField("Ширина кольца", r.width);
                r.thinWall = EditorGUILayout.IntField("Тонкая стена", r.thinWall);
                r.thickWall = EditorGUILayout.IntField("Толстая стена", r.thickWall);
                r.thinAmplitude = EditorGUILayout.FloatField("Амплитуда тонкой", r.thinAmplitude);
                r.thickAmplitude = EditorGUILayout.FloatField("Амплитуда толстой", r.thickAmplitude);
                r.wavelength = EditorGUILayout.FloatField("Длина волны", r.wavelength);
                using (new EditorGUI.DisabledScope(r.role == RingRole.Safe))
                    r.saturation = EditorGUILayout.Slider("Насыщенность лабиринта", r.saturation, 0f, 1f);
                r.fillDensity = EditorGUILayout.Slider("Плотность наполнения комнат", r.fillDensity, 0f, 0.6f);
                r.fillSize = EditorGUILayout.Slider("Масштаб размера объектов", r.fillSize, 0.25f, 3f);
                EditorGUIUtility.labelWidth = 0;
                EditorGUI.indentLevel--;
                EditorGUILayout.Space();
            }

            if (up > 0) { var a = set.rings[up]; set.rings[up] = set.rings[up - 1]; set.rings[up - 1] = a; openRings.Clear(); }
            if (down >= 0 && down < set.rings.Count - 1) { var a = set.rings[down]; set.rings[down] = set.rings[down + 1]; set.rings[down + 1] = a; openRings.Clear(); }
            if (dup >= 0) { set.rings.Insert(dup + 1, set.rings[dup].Clone()); openRings.Clear(); }
            if (remove >= 0) { set.rings.RemoveAt(remove); openRings.Clear(); }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Сейв-кольцо")) set.rings.Add(WorldGenSet.DefaultSafe());
            if (GUILayout.Button("+ Кольцо лабиринта")) set.rings.Add(WorldGenSet.DefaultMaze());
            EditorGUILayout.EndHorizontal();
        }

        void DrawSectors()
        {
            EditorGUILayout.HelpBox("Сектор задаёт, из чего и как выглядит локация: пол, стены и цвет на схеме. " +
                                    "Число секторов X - длина списка.", MessageType.None);
            int remove = -1;
            for (int i = 0; i < set.sectors.Count; i++)
            {
                var s = set.sectors[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                s.name = EditorGUILayout.TextField((i + 1) + ".", s.name);
                s.schemeColor = EditorGUILayout.ColorField(s.schemeColor, GUILayout.Width(60));
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = i;
                EditorGUILayout.EndHorizontal();
                s.floorId = MatPopup("Пол", s.floorId, MatLayer.Substrate, false);
                s.wallId = MatPopup("Стены", s.wallId, MatLayer.Surface, true);
                DrawPatches(s);
                DrawRoomKinds(i, s);
                EditorGUILayout.EndVertical();
            }
            if (remove >= 0) set.sectors.RemoveAt(remove);
            if (GUILayout.Button("+ Сектор"))
            {
                var n = set.sectors.Count > 0 ? set.sectors[set.sectors.Count - 1].Clone() : new SectorDef();
                n.name = "Биом " + (set.sectors.Count + 1);
                n.schemeColor = Color.HSVToRGB((set.sectors.Count * 0.618f) % 1f, 0.55f, 0.78f);
                set.sectors.Add(n);
            }
        }

        // Пятна пола сектора (газон, песок): какие правила-пятна из FillSet действуют в секторе.
        void DrawPatches(SectorDef s)
        {
            if (s.patches == null) s.patches = new List<int>();
            EditorGUILayout.LabelField("Пятна пола (порядок применения - как в FillSet)", EditorStyles.miniBoldLabel);
            int remove = -1;
            for (int j = 0; j < s.patches.Count; j++)
            {
                EditorGUILayout.BeginHorizontal();
                s.patches[j] = FeaturePopup("  Пятно", s.patches[j], FeatureKind.Patch);
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = j;
                EditorGUILayout.EndHorizontal();
            }
            if (remove >= 0) s.patches.RemoveAt(remove);
            using (new EditorGUI.DisabledScope(set.fill == null))
                if (GUILayout.Button("+ Пятно", GUILayout.Width(100))) s.patches.Add(-1);
        }

        // Виды комнат сектора: что стоит в комнатах. Сколько предметов, решает кольцо (плотность наполнения).
        void DrawRoomKinds(int si, SectorDef s)
        {
            bool open = openSectorRooms.Contains(si);
            bool now = EditorGUILayout.Foldout(open, "Виды комнат: " + s.rooms.Count, true);
            if (now != open) { if (now) openSectorRooms.Add(si); else openSectorRooms.Remove(si); }
            if (!now) return;

            EditorGUI.indentLevel++;
            int removeKind = -1, dupKind = -1;
            for (int k = 0; k < s.rooms.Count; k++)
            {
                var rk = s.rooms[k];
                long key = ((long)si << 32) | (uint)k;
                EditorGUILayout.BeginHorizontal();
                bool ko = openKinds.Contains(key);
                bool kn = EditorGUILayout.Foldout(ko, rk.name + "   [вес " + rk.weight.ToString("0.##") + ", объектов " + (rk.uses != null ? rk.uses.Count : 0) + "]", true);
                if (kn != ko) { if (kn) openKinds.Add(key); else openKinds.Remove(key); }
                if (GUILayout.Button("Копия", GUILayout.Width(56))) dupKind = k;
                if (GUILayout.Button("X", GUILayout.Width(24))) removeKind = k;
                EditorGUILayout.EndHorizontal();
                if (!kn) continue;

                EditorGUI.indentLevel++;
                rk.name = EditorGUILayout.TextField("Название", rk.name);
                rk.weight = Mathf.Max(0f, EditorGUILayout.FloatField("Вес выбора", rk.weight));
                if (rk.uses == null) rk.uses = new List<FeatureUse>();
                int removeUse = -1;
                for (int j = 0; j < rk.uses.Count; j++)
                {
                    var u = rk.uses[j];
                    EditorGUILayout.BeginHorizontal();
                    u.featureId = FeaturePopup("Объект", u.featureId, FeatureKind.Object);
                    EditorGUIUtility.labelWidth = 40;
                    u.share = Mathf.Max(0f, EditorGUILayout.FloatField("доля", u.share, GUILayout.Width(110)));
                    EditorGUIUtility.labelWidth = 34;
                    u.max = Mathf.Max(0, EditorGUILayout.IntField("макс", u.max, GUILayout.Width(80)));
                    EditorGUIUtility.labelWidth = 0;
                    if (GUILayout.Button("X", GUILayout.Width(24))) removeUse = j;
                    EditorGUILayout.EndHorizontal();
                }
                if (removeUse >= 0) rk.uses.RemoveAt(removeUse);
                using (new EditorGUI.DisabledScope(set.fill == null))
                    if (GUILayout.Button("+ Объект или постройка")) rk.uses.Add(new FeatureUse());
                if (rk.items != null && rk.items.Count > 0)
                    EditorGUILayout.HelpBox("Старых предметов: " + rk.items.Count + " (перенос - кнопкой на вкладке Мир)", MessageType.Warning);
                EditorGUI.indentLevel--;
            }
            if (dupKind >= 0) { s.rooms.Insert(dupKind + 1, s.rooms[dupKind].Clone()); openKinds.Clear(); }
            if (removeKind >= 0) { s.rooms.RemoveAt(removeKind); openKinds.Clear(); }
            if (GUILayout.Button("+ Вид комнаты")) s.rooms.Add(new RoomKindDef());
            EditorGUI.indentLevel--;
        }

        void DrawValidation()
        {
            errors.Clear(); warnings.Clear();
            set.Validate(errors, warnings);
            if (errors.Count == 0 && warnings.Count == 0) EditorGUILayout.HelpBox("Ошибок нет.", MessageType.Info);
            foreach (var e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            if (!string.IsNullOrEmpty(lastReport))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Последняя генерация", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(lastReport, MessageType.None);
            }
        }

        // ---------- генерация ----------
        WorldGenView FindOrCreateView()
        {
            var v = Object.FindAnyObjectByType<WorldGenView>();
            if (v != null) return v;
            var go = new GameObject("WorldGenView");
            Undo.RegisterCreatedObjectUndo(go, "Создать WorldGenView");
            v = go.AddComponent<WorldGenView>();
            return v;
        }

        void DrawGenerate()
        {
            var v = Object.FindAnyObjectByType<WorldGenView>();
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Сгенерировать", GUILayout.Height(28))) Run(false);
            if (GUILayout.Button("Новый seed и сгенерировать", GUILayout.Height(28))) Run(true);
            EditorGUILayout.EndHorizontal();
            using (new EditorGUI.DisabledScope(v == null || v.Raster == null))
            {
                EditorGUILayout.BeginHorizontal();
                if (v != null) v.detailCenter = EditorGUILayout.Vector2IntField("Центр участка", v.detailCenter);
                if (GUILayout.Button("Участок в клетках", GUILayout.Width(150)))
                {
                    v.GenerateDetail(v.detailCenter);
                    lastReport = v.Report;
                    FrameScene(new Bounds(new Vector3(v.detailCenter.x, v.detailCenter.y, 0) + v.transform.position, Vector3.one * v.detailSize));
                }
                EditorGUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Игровая локация в сцене (запуск кнопкой Play)")) CreateLocation();
            if (!string.IsNullOrEmpty(lastReport) && tab != 3)
                EditorGUILayout.HelpBox(lastReport, MessageType.None);
        }

        void Run(bool newSeed)
        {
            if (newSeed)
            {
                Undo.RecordObject(set, "Новый seed");
                set.seed = System.Environment.TickCount & 0x7fffffff;
                EditorUtility.SetDirty(set);
            }
            var v = FindOrCreateView();
            Undo.RecordObject(v, "WorldGenView");
            v.settings = set;
            bool ok = v.Generate(set.seed);
            lastReport = v.Report;
            if (!ok) { tab = 3; return; }
            EditorUtility.SetDirty(v);
            FrameScene(new Bounds(v.transform.position, Vector3.one * v.Raster.Size));
        }

        // Создаёт или находит объект Location с LocationRunner и назначает ему текущий WorldGenSet.
        void CreateLocation()
        {
            var lr = Object.FindAnyObjectByType<LocationRunner>();
            if (lr == null)
            {
                var go = new GameObject("Location");
                Undo.RegisterCreatedObjectUndo(go, "Создать игровую локацию");
                lr = go.AddComponent<LocationRunner>();
            }
            Undo.RecordObject(lr, "LocationRunner");
            lr.settings = set;
            EditorUtility.SetDirty(lr);
            Selection.activeGameObject = lr.gameObject;
            var v = Object.FindAnyObjectByType<WorldGenView>();
            if (v != null && v.gameObject.activeSelf)
                lastReport = "Объект Location готов. WorldGenView в сцене можно выключить, чтобы не мешал в игре.";
            else
                lastReport = "Объект Location готов. Нажмите Play.";
        }

        static void FrameScene(Bounds b)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null) return;
            sv.in2DMode = true;
            sv.Frame(b, false);
            sv.Repaint();
        }
    }
}
