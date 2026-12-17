using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen.EditorTools
{
    // Окно правил наполнения (FillSet): одно место, где редактируется логика расстановки объектов.
    // Открывается из меню CellGame/Правила наполнения, кнопкой «Открыть» в генераторе мира
    // или кнопкой в инспекторе ассета FillSet.
    public class FillSetWindow : EditorWindow
    {
        FillSet fill;
        int tab;
        Vector2 scroll;
        readonly HashSet<int> open = new HashSet<int>();
        readonly List<string> errors = new List<string>();
        readonly List<string> warnings = new List<string>();
        static readonly string[] Tabs = { "Общие", "Поля шума", "Пятна пола", "Объекты", "Постройки", "Проверка" };

        // превью полей шума
        int previewSeed = 12345;
        int previewSpan = 512;
        readonly Dictionary<int, Texture2D> previews = new Dictionary<int, Texture2D>();
        readonly Dictionary<int, string> previewKeys = new Dictionary<int, string>();

        // превью построек (пример генератора)
        readonly Dictionary<int, Texture2D> bPreviews = new Dictionary<int, Texture2D>();
        readonly Dictionary<int, string> bPreviewKeys = new Dictionary<int, string>();
        readonly Dictionary<int, int> bPreviewSeed = new Dictionary<int, int>();
        readonly Dictionary<int, MapGrid> bPreviewGrid = new Dictionary<int, MapGrid>();

        [MenuItem("CellGame/Правила наполнения")]
        static void OpenMenu() { Open(null); }

        public static void Open(FillSet f)
        {
            var w = GetWindow<FillSetWindow>("Правила наполнения");
            w.minSize = new Vector2(560, 480);
            if (f != null) w.fill = f;
            w.Repaint();
        }

        void OnEnable() { Undo.undoRedoPerformed += Repaint; }
        void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            foreach (var t in bPreviews.Values) if (t != null) DestroyImmediate(t);
            bPreviews.Clear();
            bPreviewKeys.Clear();
            foreach (var t in previews.Values) if (t != null) DestroyImmediate(t);
            previews.Clear();
            previewKeys.Clear();
        }

        void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            fill = (FillSet)EditorGUILayout.ObjectField("FillSet", fill, typeof(FillSet), false);
            if (GUILayout.Button("Создать", GUILayout.Width(80))) CreateAsset();
            EditorGUILayout.EndHorizontal();
            if (fill == null)
            {
                EditorGUILayout.HelpBox("Выберите или создайте ассет FillSet (правила наполнения).", MessageType.Info);
                return;
            }

            var t = Event.current.type;
            if (t != EventType.Layout && t != EventType.Repaint) Undo.RecordObject(fill, "FillSet");

            tab = GUILayout.Toolbar(tab, Tabs);
            EditorGUILayout.Space();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case 0: DrawCommon(); break;
                case 1: DrawFields(); break;
                case 2: DrawFeatures(FeatureKind.Patch); break;
                case 3: DrawFeatures(FeatureKind.Object); break;
                case 4: DrawFeatures(FeatureKind.Building); break;
                case 5: DrawValidation(); break;
            }
            EditorGUILayout.EndScrollView();

            if (GUI.changed) EditorUtility.SetDirty(fill);
        }

        void CreateAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject("Новый FillSet", "MainFillSet", "asset", "");
            if (string.IsNullOrEmpty(path)) return;
            var a = CreateInstance<FillSet>();
            var es = AssetDatabase.FindAssets("t:ElementSet");
            if (es.Length > 0) a.elements = AssetDatabase.LoadAssetAtPath<ElementSet>(AssetDatabase.GUIDToAssetPath(es[0]));
            a.CreateTestRules(a.elements);
            AssetDatabase.CreateAsset(a, path);
            AssetDatabase.SaveAssets();
            fill = a;
        }

        // ---------- выбор по id ----------
        MaterialDef Mat(int id) { return fill.elements != null ? fill.elements.Find(id) : null; }

        int MatPopup(string label, int id, bool substrate, bool surface, string none)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add(none);
            if (fill.elements != null)
                foreach (var m in fill.elements.materials)
                {
                    bool sub = m.layer == MatLayer.Substrate, sur = m.layer == MatLayer.Surface;
                    if (!(sub && substrate) && !(sur && surface)) continue;
                    ids.Add(m.id);
                    string pre = substrate && surface ? (sub ? "Подложка/" : "Поверхность/") : "";
                    names.Add(pre + m.name + (sub && !m.walkable ? "  [непроходимо]" : ""));
                }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        int FieldPopup(string label, int id)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add("(без проверки)");
            foreach (var f in fill.fields) { ids.Add(f.id); names.Add(f.name); }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        string MatName(int id) { var m = Mat(id); return m != null ? m.name : "-"; }

        // ---------- вкладки ----------
        void DrawCommon()
        {
            EditorGUIUtility.labelWidth = 260;
            fill.elements = (ElementSet)EditorGUILayout.ObjectField("ElementSet (материалы)", fill.elements, typeof(ElementSet), false);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Общие правила для всех комнат", EditorStyles.boldLabel);
            fill.corridorWidth = EditorGUILayout.IntField("Ширина прохода от входа к центру", fill.corridorWidth);
            fill.maxObjectsPerRoom = EditorGUILayout.IntField("Макс. объектов в комнате", fill.maxObjectsPerRoom);
            fill.placeTries = EditorGUILayout.IntField("Попыток поставить объект", fill.placeTries);
            EditorGUIUtility.labelWidth = 0;

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Порядок работы правил:\n" +
                "1. Пол сектора.\n" +
                "2. Пятна пола по порядку списка (вкладка Пятна): где поле шума в диапазоне и пол подходит - пол меняется.\n" +
                "3. Объекты комнаты по шагам: Крупное, Здания, Растительность, Детали. Каждый объект проверяет пол в своём центре " +
                "(с учётом пятен и уже поставленных объектов и подсыпки), поле шума, зазор от стены и пересечения.\n" +
                "4. Подсыпка объекта (например, газон под кустом, песок вокруг пруда) меняет пол вокруг него.\n" +
                "Проход от входов к центру комнаты всегда свободен.", MessageType.None);

            EditorGUILayout.Space();
            if (GUILayout.Button("Заполнить тестовыми правилами"))
            {
                if (EditorUtility.DisplayDialog("Тестовые правила",
                    "Все поля и объекты этого FillSet будут перезаписаны. Ссылки секторов на старые объекты станут недействительными.",
                    "Перезаписать", "Отмена"))
                    fill.CreateTestRules(fill.elements);
            }
        }

        void DrawFields()
        {
            EditorGUILayout.HelpBox("Поле шума - плавная карта 0..1 по миру. На поля ссылаются пятна пола и проверки объектов. " +
                                    "Белое - 1, чёрное - 0. Превью показывает квадрат мира.", MessageType.None);
            EditorGUILayout.BeginHorizontal();
            previewSeed = EditorGUILayout.IntField("Seed превью", previewSeed);
            previewSpan = Mathf.Clamp(EditorGUILayout.IntField("Размер превью, клеток", previewSpan), 64, 4096);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space();

            int remove = -1, dup = -1;
            for (int i = 0; i < fill.fields.Count; i++)
            {
                var f = fill.fields[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                f.name = EditorGUILayout.TextField("#" + f.id, f.name);
                if (GUILayout.Button("Копия", GUILayout.Width(56))) dup = i;
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = i;
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.BeginVertical();
                EditorGUIUtility.labelWidth = 170;
                f.scale = Mathf.Max(4f, EditorGUILayout.FloatField("Размер пятен, клеток", f.scale));
                f.octaves = EditorGUILayout.IntSlider("Октав", f.octaves, 1, 5);
                f.persistence = EditorGUILayout.Slider("Вклад октав", f.persistence, 0f, 1f);
                f.warp = Mathf.Max(0f, EditorGUILayout.FloatField("Искажение, клеток", f.warp));
                f.contrast = Mathf.Max(0.1f, EditorGUILayout.FloatField("Контраст", f.contrast));
                EditorGUIUtility.labelWidth = 0;
                EditorGUILayout.EndVertical();
                var tex = Preview(f);
                Rect r = GUILayoutUtility.GetRect(128, 128, GUILayout.Width(128), GUILayout.Height(128));
                if (tex != null) GUI.DrawTexture(r, tex);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
            }
            if (dup >= 0)
            {
                var src = fill.fields[dup];
                var n = fill.AddField(src.name + " копия");
                n.scale = src.scale; n.octaves = src.octaves; n.persistence = src.persistence; n.warp = src.warp; n.contrast = src.contrast;
            }
            if (remove >= 0) fill.fields.RemoveAt(remove);
            if (GUILayout.Button("+ Поле шума")) fill.AddField("Поле " + fill.nextId);
        }

        Texture2D Preview(NoiseField f)
        {
            string key = f.scale + "|" + f.octaves + "|" + f.persistence + "|" + f.warp + "|" + f.contrast + "|" + previewSeed + "|" + previewSpan;
            Texture2D tex;
            string old;
            if (previews.TryGetValue(f.id, out tex) && tex != null && previewKeys.TryGetValue(f.id, out old) && old == key) return tex;
            const int N = 128;
            if (tex == null)
            {
                tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.hideFlags = HideFlags.HideAndDontSave;
            }
            var px = new Color32[N * N];
            float step = previewSpan / (float)N;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float v = GenNoise.Field(f, previewSeed, x * step, y * step);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * N + x] = new Color32(b, b, b, 255);
                }
            tex.SetPixels32(px);
            tex.Apply(false);
            previews[f.id] = tex;
            previewKeys[f.id] = key;
            return tex;
        }

        void DrawFeatures(FeatureKind kind)
        {
            if (kind == FeatureKind.Patch)
                EditorGUILayout.HelpBox("Пятно пола меняет подложку там, где поле шума в диапазоне и текущий пол из списка. " +
                                        "Пятна применяются по порядку этого списка, следующее видит результат предыдущего. " +
                                        "Какие пятна есть в секторе - задаётся в генераторе мира, вкладка Секторы.", MessageType.None);
            else if (kind == FeatureKind.Building)
                EditorGUILayout.HelpBox("Постройка ставится в комнату первой, до остальных объектов. Источник - генератор по типу " +
                                        "или список заготовок, нарисованных в редакторе карт (CellGame/Редактор карт). " +
                                        "Первый вход постройки поворачивается к центру комнаты, от входа к центру остаётся свободный проход. " +
                                        "Где и сколько построек - вид комнаты сектора (доля и «макс. в комнате»).", MessageType.None);
            else
                EditorGUILayout.HelpBox("Объект ставится в комнату, если в его центре подходит пол, поле шума и зазор от стены. " +
                                        "Какие объекты и с какой долей стоят в комнатах - вид комнаты сектора. " +
                                        "Сколько и какого размера - кольцо (плотность и масштаб).", MessageType.None);

            int remove = -1, dup = -1, up = -1, down = -1;
            for (int i = 0; i < fill.features.Count; i++)
            {
                var f = fill.features[i];
                if (f.kind != kind) continue;
                EditorGUILayout.BeginHorizontal();
                bool o = open.Contains(f.id);
                string head = kind == FeatureKind.Building
                    ? f.name + "   [" + (f.generator != BuildingGen.None ? MapGen.Name(f.generator) + ", " + MatName(f.materialId) : "заготовок: " + (f.maps != null ? f.maps.Count : 0)) + "]"
                    : f.name + "   [" + (kind == FeatureKind.Object ? StepName(f.step) + ", " : "") + MatName(f.materialId) + "]";
                bool now = EditorGUILayout.Foldout(o, head, true);
                if (now != o) { if (now) open.Add(f.id); else open.Remove(f.id); }
                if (GUILayout.Button("↑", GUILayout.Width(24))) up = i;
                if (GUILayout.Button("↓", GUILayout.Width(24))) down = i;
                if (GUILayout.Button("Копия", GUILayout.Width(56))) dup = i;
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = i;
                EditorGUILayout.EndHorizontal();
                if (!now) continue;
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                DrawFeature(f);
                EditorGUILayout.EndVertical();
                EditorGUILayout.Space();
            }

            if (up >= 0) Swap(up, -1, kind);
            if (down >= 0) Swap(down, 1, kind);
            if (dup >= 0)
            {
                var c = fill.features[dup].Clone();
                c.id = fill.nextId++;
                c.name += " копия";
                fill.features.Insert(dup + 1, c);
            }
            if (remove >= 0)
            {
                if (EditorUtility.DisplayDialog("Удалить", "Удалить \"" + fill.features[remove].name + "\"? Ссылки секторов на него станут недействительными.", "Удалить", "Отмена"))
                    fill.features.RemoveAt(remove);
            }
            if (GUILayout.Button(kind == FeatureKind.Patch ? "+ Пятно пола" : kind == FeatureKind.Building ? "+ Постройка" : "+ Объект"))
            {
                var n = fill.AddFeature(kind == FeatureKind.Patch ? "Пятно" : kind == FeatureKind.Building ? "Постройка" : "Объект", kind);
                if (kind == FeatureKind.Patch) { n.rotation = PlaceRotation.AlongRoom; n.wallGapMin = 0f; }
                open.Add(n.id);
            }
        }

        // Сдвиг на одну позицию среди элементов того же вида.
        void Swap(int i, int dir, FeatureKind kind)
        {
            int j = i + dir;
            while (j >= 0 && j < fill.features.Count && fill.features[j].kind != kind) j += dir;
            if (j < 0 || j >= fill.features.Count) return;
            var a = fill.features[i]; fill.features[i] = fill.features[j]; fill.features[j] = a;
        }

        static string StepName(FillStep s)
        {
            switch (s)
            {
                case FillStep.Large: return "1 крупное";
                case FillStep.Buildings: return "2 постройки";
                case FillStep.Vegetation: return "3 растительность";
                default: return "4 детали";
            }
        }

        static readonly string[] StepNames = { "1. Крупное (валуны, пруды, ящики)", "2. Постройки (ставятся первыми)", "3. Растительность", "4. Детали (щебень, мусор)" };
        static readonly FillStep[] StepValues = { FillStep.Large, FillStep.Buildings, FillStep.Vegetation, FillStep.Details };
        static readonly string[] RotNames = { "Без поворота", "Случайный на весь объект", "Вдоль комнаты (по дуге)", "Поперёк комнаты (по радиусу)" };
        static readonly string[] ShapeNames = { "Пятно (неровный круг)", "Блок (прямоугольник)", "Рамка с проёмом", "Россыпь" };

        void DrawFeature(FeatureDef f)
        {
            if (f.kind == FeatureKind.Building) { DrawBuilding(f); return; }
            bool obj = f.kind == FeatureKind.Object;
            EditorGUIUtility.labelWidth = 220;
            f.name = EditorGUILayout.TextField("Название", f.name);
            if (obj)
            {
                int si = System.Array.IndexOf(StepValues, f.step);
                if (si < 0) si = 0;
                f.step = StepValues[EditorGUILayout.Popup("Шаг расстановки", si, StepNames)];
            }

            EditorGUILayout.LabelField("Что ставить", EditorStyles.boldLabel);
            f.materialId = MatPopup("Материал", f.materialId, true, obj, "(не выбран)");
            if (obj)
            {
                f.shape = (FillShape)EditorGUILayout.Popup("Форма", (int)f.shape, ShapeNames);
                EditorGUILayout.BeginHorizontal();
                f.sizeMin = Mathf.Max(1, EditorGUILayout.IntField("Размер от", f.sizeMin));
                EditorGUIUtility.labelWidth = 30;
                f.sizeMax = Mathf.Max(f.sizeMin, EditorGUILayout.IntField("до", f.sizeMax));
                EditorGUIUtility.labelWidth = 220;
                EditorGUILayout.EndHorizontal();
                if (f.shape == FillShape.Scatter)
                    f.scatterDensity = EditorGUILayout.Slider("Доля клеток россыпи", f.scatterDensity, 0.02f, 1f);
            }
            f.rotation = (PlaceRotation)EditorGUILayout.Popup("Поворот узора", (int)f.rotation, RotNames);

            EditorGUILayout.LabelField("Где можно", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(obj ? "Только на полах (пусто - на любом, проверяется центр объекта):" : "Только поверх полов (пусто - на любом):");
            int remove = -1;
            for (int j = 0; j < f.onFloors.Count; j++)
            {
                EditorGUILayout.BeginHorizontal();
                f.onFloors[j] = MatPopup("   пол", f.onFloors[j], true, false, "(не выбран)");
                if (GUILayout.Button("X", GUILayout.Width(24))) remove = j;
                EditorGUILayout.EndHorizontal();
            }
            if (remove >= 0) f.onFloors.RemoveAt(remove);
            if (GUILayout.Button("+ Пол", GUILayout.Width(80))) f.onFloors.Add(-1);

            f.fieldId = FieldPopup("Поле шума", f.fieldId);
            if (f.fieldId > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Диапазон поля " + f.fieldMin.ToString("0.00") + " - " + f.fieldMax.ToString("0.00"), GUILayout.Width(216));
                EditorGUILayout.MinMaxSlider(ref f.fieldMin, ref f.fieldMax, 0f, 1f);
                EditorGUILayout.EndHorizontal();
            }
            if (obj)
            {
                EditorGUILayout.BeginHorizontal();
                f.wallGapMin = Mathf.Max(0f, EditorGUILayout.FloatField("Зазор от стены от", f.wallGapMin));
                EditorGUIUtility.labelWidth = 30;
                f.wallGapMax = Mathf.Max(0f, EditorGUILayout.FloatField("до", f.wallGapMax));
                EditorGUIUtility.labelWidth = 220;
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.LabelField("   (до = 0 - без верхней границы; больше 0 - объект жмётся к стене)", EditorStyles.miniLabel);
                var m = Mat(f.materialId);
                using (new EditorGUI.DisabledScope(m != null && m.layer == MatLayer.Substrate))
                    f.avoidOthers = EditorGUILayout.Toggle("Не пересекаться с другими", f.avoidOthers);

                EditorGUILayout.LabelField("Подсыпка (пол вокруг объекта)", EditorStyles.boldLabel);
                f.underlayId = MatPopup("Материал подсыпки", f.underlayId, true, false, "(нет)");
                if (f.underlayId > 0)
                {
                    f.underlayMargin = Mathf.Max(0f, EditorGUILayout.FloatField("Кайма, клеток", f.underlayMargin));
                    f.underlayJitter = Mathf.Max(0f, EditorGUILayout.FloatField("Неровность каймы, клеток", f.underlayJitter));
                    var um = Mat(f.underlayId);
                    if (um != null && !um.walkable)
                        EditorGUILayout.HelpBox("Подсыпка непроходима: в проходе комнаты она не кладётся.", MessageType.None);
                }
            }
            EditorGUIUtility.labelWidth = 0;
        }

        // ---------- постройки ----------
        static readonly BuildingGen[] GenValues = { BuildingGen.None, BuildingGen.House, BuildingGen.Ruin, BuildingGen.Pen, BuildingGen.Camp };
        static readonly string[] GenNames = { "Заготовки из списка", "Генератор: дом", "Генератор: руина", "Генератор: загон", "Генератор: лагерь" };

        void DrawBuilding(FeatureDef f)
        {
            EditorGUIUtility.labelWidth = 220;
            f.name = EditorGUILayout.TextField("Название", f.name);
            f.step = FillStep.Buildings;

            EditorGUILayout.LabelField("Что ставить", EditorStyles.boldLabel);
            int gi = System.Array.IndexOf(GenValues, f.generator);
            if (gi < 0) gi = 0;
            f.generator = GenValues[EditorGUILayout.Popup("Источник", gi, GenNames)];

            if (f.generator != BuildingGen.None)
            {
                f.materialId = MatPopup("Материал стен", f.materialId, false, true, "(не выбран)");
                f.genFloorId = MatPopup("Пол внутри", f.genFloorId, true, false, "(не трогать - пол комнаты)");
                f.genDetailId = MatPopup("Детали (обломки, ящики)", f.genDetailId, false, true, "(нет)");
                EditorGUILayout.BeginHorizontal();
                f.sizeMin = Mathf.Max(10, EditorGUILayout.IntField("Размер от, клеток", f.sizeMin));
                EditorGUIUtility.labelWidth = 30;
                f.sizeMax = Mathf.Max(f.sizeMin, EditorGUILayout.IntField("до", f.sizeMax));
                EditorGUIUtility.labelWidth = 220;
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.LabelField("   (размер умножается на масштаб наполнения кольца; игрок - 4 клетки)", EditorStyles.miniLabel);
                f.doorWidth = Mathf.Clamp(EditorGUILayout.IntField("Ширина входа, клеток", f.doorWidth), 4, 32);
                DrawBuildingPreview(f);
            }
            else
            {
                EditorGUILayout.LabelField("Заготовки (выбирается случайная):");
                if (f.maps == null) f.maps = new List<MapData>();
                int remove = -1;
                for (int j = 0; j < f.maps.Count; j++)
                {
                    EditorGUILayout.BeginHorizontal();
                    f.maps[j] = (MapData)EditorGUILayout.ObjectField("   заготовка", f.maps[j], typeof(MapData), false);
                    using (new EditorGUI.DisabledScope(f.maps[j] == null))
                        if (GUILayout.Button("Открыть", GUILayout.Width(70))) MapEditorWindow.Open(f.maps[j]);
                    if (GUILayout.Button("X", GUILayout.Width(24))) remove = j;
                    EditorGUILayout.EndHorizontal();
                }
                if (remove >= 0) f.maps.RemoveAt(remove);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("+ Заготовка", GUILayout.Width(110))) f.maps.Add(null);
                if (GUILayout.Button("Новая в редакторе карт", GUILayout.Width(180)))
                {
                    var md = CreateMapAsset(null, f.name);
                    if (md != null) { f.maps.Add(md); MapEditorWindow.Open(md); }
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.LabelField("Как ставить", EditorStyles.boldLabel);
            f.allowRotate = EditorGUILayout.Toggle("Можно поворачивать на 90°", f.allowRotate);
            f.allowMirror = EditorGUILayout.Toggle("Можно отражать", f.allowMirror);
            f.wallGapMin = Mathf.Max(0f, EditorGUILayout.FloatField("Зазор от стен комнаты, клеток", f.wallGapMin));

            EditorGUILayout.LabelField("Где можно", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Только на полах (пусто - на любом, проверяется центр):");
            int rem = -1;
            for (int j = 0; j < f.onFloors.Count; j++)
            {
                EditorGUILayout.BeginHorizontal();
                f.onFloors[j] = MatPopup("   пол", f.onFloors[j], true, false, "(не выбран)");
                if (GUILayout.Button("X", GUILayout.Width(24))) rem = j;
                EditorGUILayout.EndHorizontal();
            }
            if (rem >= 0) f.onFloors.RemoveAt(rem);
            if (GUILayout.Button("+ Пол", GUILayout.Width(80))) f.onFloors.Add(-1);
            f.fieldId = FieldPopup("Поле шума", f.fieldId);
            if (f.fieldId > 0)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Диапазон поля " + f.fieldMin.ToString("0.00") + " - " + f.fieldMax.ToString("0.00"), GUILayout.Width(216));
                EditorGUILayout.MinMaxSlider(ref f.fieldMin, ref f.fieldMax, 0f, 1f);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUIUtility.labelWidth = 0;
        }

        void DrawBuildingPreview(FeatureDef f)
        {
            int seed;
            if (!bPreviewSeed.TryGetValue(f.id, out seed)) seed = 1;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Пример генератора, вариант " + seed, GUILayout.Width(216));
            if (GUILayout.Button("Другой", GUILayout.Width(70))) seed++;
            bPreviewSeed[f.id] = seed;
            MapGrid g;
            bPreviewGrid.TryGetValue(f.id, out g);
            using (new EditorGUI.DisabledScope(g == null))
                if (GUILayout.Button("Сохранить пример как заготовку", GUILayout.Width(220)) && g != null)
                {
                    var md = CreateMapAsset(g, f.name + " " + seed);
                    if (md != null) MapEditorWindow.Open(md);
                }
            EditorGUILayout.EndHorizontal();

            string key = seed + "|" + f.generator + "|" + f.materialId + "|" + f.genFloorId + "|" + f.genDetailId + "|" + f.sizeMin + "|" + f.sizeMax + "|" + f.doorWidth;
            Texture2D tex;
            bPreviews.TryGetValue(f.id, out tex);
            string old;
            bPreviewKeys.TryGetValue(f.id, out old);
            if (tex == null || old != key)
            {
                var rng = new GenRng(seed, f.id, 777);
                int size = f.sizeMin + rng.Range(f.sizeMax - f.sizeMin + 1);
                g = MapGen.Build(f.generator, f.materialId, f.genFloorId, f.genDetailId, size, f.doorWidth, ref rng);
                bPreviewGrid[f.id] = g;
                if (g != null)
                {
                    int pf = -1;
                    if (fill.elements != null)
                        foreach (var m in fill.elements.materials) if (m.layer == MatLayer.Substrate && m.walkable) { pf = m.id; break; }
                    tex = MapPreview.Render(g, fill.elements, pf, tex);
                    bPreviews[f.id] = tex;
                }
                bPreviewKeys[f.id] = key;
            }
            if (tex == null || g == null) { EditorGUILayout.HelpBox("Генератор ничего не построил: проверьте материал стен.", MessageType.Warning); return; }
            float scale = Mathf.Max(1f, Mathf.Floor(256f / Mathf.Max(tex.width, tex.height)));
            var r = GUILayoutUtility.GetRect(tex.width * scale, tex.height * scale, GUILayout.ExpandWidth(false));
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, false);
            foreach (var e in g.entrances)
                EditorGUI.DrawRect(new Rect(r.x + e.x * scale, r.y + (g.height - 1 - e.y) * scale, scale, scale), new Color(1f, 0.85f, 0.1f, 0.9f));
            EditorGUILayout.LabelField("   " + g.width + " x " + g.height + " клеток, жёлтое - вход. Пол «не трогать» в превью - первый проходимый пол набора.", EditorStyles.miniLabel);
        }

        MapData CreateMapAsset(MapGrid g, string name)
        {
            string dir = "Assets";
            string fp = AssetDatabase.GetAssetPath(fill);
            if (!string.IsNullOrEmpty(fp)) dir = System.IO.Path.GetDirectoryName(fp).Replace('\\', '/');
            string path = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + name + ".asset");
            var md = CreateInstance<MapData>();
            md.elements = fill.elements;
            if (g != null) md.grid = g.Clone();
            else { md.grid = new MapGrid(); md.grid.Ensure(); }
            AssetDatabase.CreateAsset(md, path);
            AssetDatabase.SaveAssets();
            return md;
        }

        void DrawValidation()
        {
            errors.Clear(); warnings.Clear();
            fill.Validate(errors, warnings);
            if (errors.Count == 0 && warnings.Count == 0) EditorGUILayout.HelpBox("Ошибок нет.", MessageType.Info);
            foreach (var e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
        }
    }

    // Инспектор ассета FillSet: кнопка открытия окна правил и стандартные поля.
    [CustomEditor(typeof(FillSet))]
    public class FillSetInspector : Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Открыть окно правил наполнения", GUILayout.Height(26)))
                FillSetWindow.Open((FillSet)target);
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }
    }
}
