using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen.EditorTools
{
    // Редактор карт: рисование заготовок построек (MapData) по клеткам материалами набора ElementSet.
    // Подложка рисуется в пол, поверхность - в поверхность. Маска - клетки, которые принадлежат постройке:
    // любое рисование включает маску, ластик её снимает. Входы - отдельные клетки, первый вход генератор
    // поворачивает к центру комнаты. Координаты: (0, 0) - левый нижний угол, вход принято рисовать внизу.
    public class MapEditorWindow : EditorWindow
    {
        enum Tool { Brush, Rect, Frame, Fill, Erase, Entrance, Pick }
        static readonly string[] ToolNames = { "Кисть", "Прямоуг.", "Рамка", "Заливка", "Ластик", "Вход", "Пипетка" };

        const int ClearSurf = -10;   // особый пункт: очистить поверхность
        const int KeepFloor = -11;   // особый пункт: пол «не трогать» (пол комнаты)

        MapData map;
        Tool tool = Tool.Brush;
        int paintId = -1;
        int rot;
        int brush = 2;
        bool autoFrameRot = true;
        int zoom = 6;
        bool showGrid = true;
        bool showMask = true;
        int previewFloorId = -1;
        int newW = 32, newH = 24;

        Vector2 leftScroll, canvasScroll;
        Texture2D tex;
        bool dirty = true;
        bool dragging;
        Vector2Int dragStart, dragNow;
        readonly List<string> errors = new List<string>();
        readonly List<string> warnings = new List<string>();

        [MenuItem("CellGame/Редактор карт")]
        static void OpenMenu() { Open(null); }

        public static void Open(MapData md)
        {
            var w = GetWindow<MapEditorWindow>("Редактор карт");
            w.minSize = new Vector2(760, 480);
            if (md != null) w.SetMap(md);
            w.Repaint();
        }

        void SetMap(MapData md)
        {
            map = md;
            dirty = true;
            if (map != null)
            {
                if (map.grid == null) map.grid = new MapGrid();
                map.grid.Ensure();
                newW = map.grid.width; newH = map.grid.height;
                if (map.elements == null)
                {
                    var g = AssetDatabase.FindAssets("t:ElementSet");
                    if (g.Length > 0) map.elements = AssetDatabase.LoadAssetAtPath<ElementSet>(AssetDatabase.GUIDToAssetPath(g[0]));
                }
            }
        }

        void OnEnable() { Undo.undoRedoPerformed += OnUndo; }
        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndo;
            if (tex != null) DestroyImmediate(tex);
            tex = null;
        }
        void OnUndo() { dirty = true; Repaint(); }

        ElementSet ES { get { return map != null ? map.elements : null; } }

        // ---------- GUI ----------
        void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            var nm = (MapData)EditorGUILayout.ObjectField("Заготовка", map, typeof(MapData), false);
            if (nm != map) SetMap(nm);
            if (GUILayout.Button("Создать", GUILayout.Width(80))) CreateAsset();
            EditorGUILayout.EndHorizontal();
            if (map == null)
            {
                EditorGUILayout.HelpBox("Выберите или создайте заготовку постройки (MapData). Её потом можно добавить в постройку " +
                                        "правил наполнения: CellGame/Правила наполнения, вкладка Постройки, источник «Заготовки из списка».", MessageType.Info);
                return;
            }
            var g = map.grid;
            g.Ensure();
            HandleKeys();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(270));
            leftScroll = EditorGUILayout.BeginScrollView(leftScroll, GUILayout.Width(270));
            DrawPanel(g);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical();
            canvasScroll = EditorGUILayout.BeginScrollView(canvasScroll);
            DrawCanvas(g);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        void HandleKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown) return;
            if (e.keyCode == KeyCode.R) { rot = (rot + 1) & 3; e.Use(); Repaint(); }
            else if (e.keyCode == KeyCode.B) { tool = Tool.Brush; e.Use(); Repaint(); }
            else if (e.keyCode == KeyCode.E) { tool = Tool.Erase; e.Use(); Repaint(); }
        }

        void DrawPanel(MapGrid g)
        {
            EditorGUIUtility.labelWidth = 110;
            Undo.RecordObject(map, "Заготовка");
            var es = (ElementSet)EditorGUILayout.ObjectField("Материалы", map.elements, typeof(ElementSet), false);
            if (es != map.elements) { map.elements = es; dirty = true; }
            map.note = EditorGUILayout.TextField("Заметка", map.note);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Инструмент", EditorStyles.boldLabel);
            tool = (Tool)GUILayout.SelectionGrid((int)tool, ToolNames, 4);
            paintId = PaintPopup("Материал", paintId);
            brush = EditorGUILayout.IntSlider("Кисть / рамка", brush, 1, 16);
            EditorGUILayout.BeginHorizontal();
            rot = EditorGUILayout.IntSlider("Поворот узора", rot, 0, 3);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.LabelField("   R - повернуть, B - кисть, E - ластик", EditorStyles.miniLabel);
            autoFrameRot = EditorGUILayout.Toggle("Рамка: узор по сторонам", autoFrameRot);
            DrawToolHelp();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Вид", EditorStyles.boldLabel);
            zoom = EditorGUILayout.IntSlider("Масштаб, px", zoom, 2, 16);
            showGrid = EditorGUILayout.Toggle("Сетка", showGrid);
            showMask = EditorGUILayout.Toggle("Показать маску", showMask);
            int pf = MatPopup("Пол предпросмотра", previewFloorId, true, false, "(серый)");
            if (pf != previewFloorId) { previewFloorId = pf; dirty = true; }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Размер: " + g.width + " x " + g.height + " клеток", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("   (игрок - 4 клетки, экран 480 x 270)", EditorStyles.miniLabel);
            newW = Mathf.Clamp(EditorGUILayout.IntField("Ширина", newW), 4, 512);
            newH = Mathf.Clamp(EditorGUILayout.IntField("Высота", newH), 4, 512);
            if (GUILayout.Button("Применить размер (по центру)"))
            {
                g.Resize(newW, newH, true);
                Changed();
            }
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Заполнить маску"))
            {
                for (int i = 0; i < g.Count; i++) g.mask[i] = 1;
                Changed();
            }
            if (GUILayout.Button("Очистить"))
            {
                if (EditorUtility.DisplayDialog("Очистить", "Очистить всю заготовку?", "Очистить", "Отмена"))
                {
                    g.Clear();
                    Changed();
                }
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Входы: " + g.entrances.Count, EditorStyles.boldLabel);
            int rem = -1;
            for (int i = 0; i < g.entrances.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField((i == 0 ? "   главный " : "   вход ") + g.entrances[i].x + ", " + g.entrances[i].y);
                if (GUILayout.Button("X", GUILayout.Width(24))) rem = i;
                EditorGUILayout.EndHorizontal();
            }
            if (rem >= 0) { g.entrances.RemoveAt(rem); Changed(); }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Проверка", EditorStyles.boldLabel);
            errors.Clear(); warnings.Clear();
            g.Validate(map.elements, map.name, errors, warnings);
            if (errors.Count == 0 && warnings.Count == 0) EditorGUILayout.HelpBox("Ошибок нет.", MessageType.Info);
            foreach (var e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
            foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
            EditorGUIUtility.labelWidth = 0;
            if (GUI.changed) EditorUtility.SetDirty(map);
        }

        void DrawToolHelp()
        {
            string s;
            switch (tool)
            {
                case Tool.Brush: s = "ЛКМ - рисовать квадратом размера кисти."; break;
                case Tool.Rect: s = "Протянуть - залить прямоугольник."; break;
                case Tool.Frame: s = "Протянуть - рамка толщиной кисти (стены дома)."; break;
                case Tool.Fill: s = "Залить связную область одинаковых клеток."; break;
                case Tool.Erase: s = "Снять клетки с постройки (маска 0): там остаётся комната."; break;
                case Tool.Entrance: s = "Клик - поставить или убрать вход. Первый вход - главный."; break;
                default: s = "Клик - взять материал и поворот клетки."; break;
            }
            EditorGUILayout.HelpBox(s, MessageType.None);
        }

        // ---------- выбор материала ----------
        int PaintPopup(string label, int id)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add("(только маска)");
            ids.Add(ClearSurf); names.Add("Очистить поверхность");
            ids.Add(KeepFloor); names.Add("Пол: не трогать");
            if (ES != null)
                foreach (var m in ES.materials)
                {
                    if (m.layer == MatLayer.Substrate) { ids.Add(m.id); names.Add("Подложка/" + m.name + (m.walkable ? "" : "  [непроходимо]")); }
                    else if (m.layer == MatLayer.Surface) { ids.Add(m.id); names.Add("Поверхность/" + m.name); }
                }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        int MatPopup(string label, int id, bool substrate, bool surface, string none)
        {
            var ids = new List<int>();
            var names = new List<string>();
            ids.Add(-1); names.Add(none);
            if (ES != null)
                foreach (var m in ES.materials)
                {
                    bool sub = m.layer == MatLayer.Substrate, sur = m.layer == MatLayer.Surface;
                    if (!(sub && substrate) && !(sur && surface)) continue;
                    ids.Add(m.id); names.Add(m.name);
                }
            int idx = ids.IndexOf(id);
            if (idx < 0) { ids.Add(id); names.Add("<нет #" + id + ">"); idx = ids.Count - 1; }
            idx = EditorGUILayout.Popup(label, idx, names.ToArray());
            return ids[idx];
        }

        // ---------- холст ----------
        void DrawCanvas(MapGrid g)
        {
            if (dirty || tex == null || tex.width != g.width || tex.height != g.height)
            {
                tex = MapPreview.Render(g, ES, previewFloorId, tex);
                dirty = false;
            }
            var r = GUILayoutUtility.GetRect(g.width * zoom, g.height * zoom, GUILayout.ExpandWidth(false), GUILayout.ExpandHeight(false));
            var e = Event.current;

            if (e.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, false);
                if (showMask)
                    for (int y = 0; y < g.height; y++)
                        for (int x = 0; x < g.width; x++)
                            if (g.mask[g.Index(x, y)] != 0 && !Masked(g, x - 1, y) || g.mask[g.Index(x, y)] != 0 && !Masked(g, x + 1, y)
                                || g.mask[g.Index(x, y)] != 0 && !Masked(g, x, y - 1) || g.mask[g.Index(x, y)] != 0 && !Masked(g, x, y + 1))
                                EditorGUI.DrawRect(CellRect(r, g, x, y), new Color(0.3f, 0.8f, 1f, 0.35f));
                if (showGrid && zoom >= 4)
                {
                    var c = new Color(0f, 0f, 0f, 0.18f);
                    var c4 = new Color(0f, 0f, 0f, 0.4f);
                    for (int x = 0; x <= g.width; x++)
                        EditorGUI.DrawRect(new Rect(r.x + x * zoom, r.y, 1, r.height), x % 8 == 0 ? c4 : c);
                    for (int y = 0; y <= g.height; y++)
                        EditorGUI.DrawRect(new Rect(r.x, r.y + r.height - y * zoom, r.width, 1), y % 8 == 0 ? c4 : c);
                }
                for (int i = 0; i < g.entrances.Count; i++)
                {
                    var en = g.entrances[i];
                    EditorGUI.DrawRect(CellRect(r, g, en.x, en.y), i == 0 ? new Color(1f, 0.85f, 0.1f, 0.95f) : new Color(1f, 0.55f, 0.1f, 0.9f));
                }
                if (dragging && (tool == Tool.Rect || tool == Tool.Frame))
                {
                    int x0 = Mathf.Min(dragStart.x, dragNow.x), x1 = Mathf.Max(dragStart.x, dragNow.x);
                    int y0 = Mathf.Min(dragStart.y, dragNow.y), y1 = Mathf.Max(dragStart.y, dragNow.y);
                    var a = CellRect(r, g, x0, y1);
                    var b = CellRect(r, g, x1, y0);
                    var box = new Rect(a.x, a.y, b.xMax - a.x, b.yMax - a.y);
                    var lc = new Color(1f, 1f, 1f, 0.9f);
                    EditorGUI.DrawRect(new Rect(box.x, box.y, box.width, 1), lc);
                    EditorGUI.DrawRect(new Rect(box.x, box.yMax - 1, box.width, 1), lc);
                    EditorGUI.DrawRect(new Rect(box.x, box.y, 1, box.height), lc);
                    EditorGUI.DrawRect(new Rect(box.xMax - 1, box.y, 1, box.height), lc);
                }
            }

            int mx, my;
            bool inside = ToCell(r, g, e.mousePosition, out mx, out my);
            if (e.type == EventType.MouseDown && e.button == 0 && inside)
            {
                Undo.RecordObject(map, "Рисование");
                dragging = true;
                dragStart = dragNow = new Vector2Int(mx, my);
                switch (tool)
                {
                    case Tool.Brush: Stamp(g, mx, my, false); Changed(); break;
                    case Tool.Erase: Stamp(g, mx, my, true); Changed(); break;
                    case Tool.Fill: Flood(g, mx, my); Changed(); break;
                    case Tool.Entrance: ToggleEntrance(g, mx, my); Changed(); break;
                    case Tool.Pick: Pick(g, mx, my); break;
                }
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && e.button == 0 && dragging)
            {
                mx = Mathf.Clamp(mx, 0, g.width - 1);
                my = Mathf.Clamp(my, 0, g.height - 1);
                dragNow = new Vector2Int(mx, my);
                if (tool == Tool.Brush) { Stamp(g, mx, my, false); Changed(); }
                else if (tool == Tool.Erase) { Stamp(g, mx, my, true); Changed(); }
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp && e.button == 0 && dragging)
            {
                dragging = false;
                if (tool == Tool.Rect || tool == Tool.Frame)
                {
                    Undo.RecordObject(map, tool == Tool.Rect ? "Прямоугольник" : "Рамка");
                    Box(g, dragStart, dragNow, tool == Tool.Frame);
                    Changed();
                }
                e.Use();
            }

            string info = inside ? CellInfo(g, mx, my) : " ";
            EditorGUILayout.LabelField(info, EditorStyles.miniLabel);
        }

        static bool Masked(MapGrid g, int x, int y) { return g.In(x, y) && g.mask[g.Index(x, y)] != 0; }

        Rect CellRect(Rect r, MapGrid g, int x, int y)
        {
            return new Rect(r.x + x * zoom, r.y + (g.height - 1 - y) * zoom, zoom, zoom);
        }

        bool ToCell(Rect r, MapGrid g, Vector2 p, out int x, out int y)
        {
            x = Mathf.FloorToInt((p.x - r.x) / zoom);
            y = g.height - 1 - Mathf.FloorToInt((p.y - r.y) / zoom);
            return r.Contains(p) && g.In(x, y);
        }

        string CellInfo(MapGrid g, int x, int y)
        {
            int i = g.Index(x, y);
            if (g.mask[i] == 0) return x + ", " + y + ": вне постройки";
            return x + ", " + y + ": пол " + Name(g.floor[i], "не трогать") + " (" + g.floorRot[i] + "), поверхность " + Name(g.surf[i], "пусто") + " (" + g.surfRot[i] + ")";
        }

        string Name(int id, string none)
        {
            if (id <= 0) return none;
            var m = ES != null ? ES.Find(id) : null;
            return m != null ? m.name : "#" + id;
        }

        // ---------- операции ----------
        void Changed()
        {
            dirty = true;
            EditorUtility.SetDirty(map);
            Repaint();
        }

        void PaintCell(MapGrid g, int x, int y, bool erase, int r)
        {
            if (!g.In(x, y)) return;
            int i = g.Index(x, y);
            if (erase)
            {
                g.mask[i] = 0; g.floor[i] = 0; g.surf[i] = 0; g.floorRot[i] = 0; g.surfRot[i] = 0;
                return;
            }
            g.mask[i] = 1;
            if (paintId == ClearSurf) { g.surf[i] = 0; g.surfRot[i] = 0; return; }
            if (paintId == KeepFloor) { g.floor[i] = 0; g.floorRot[i] = 0; return; }
            if (paintId <= 0) return;
            var m = ES != null ? ES.Find(paintId) : null;
            if (m == null) return;
            if (m.layer == MatLayer.Substrate) { g.floor[i] = paintId; g.floorRot[i] = (byte)r; }
            else if (m.layer == MatLayer.Surface) { g.surf[i] = paintId; g.surfRot[i] = (byte)r; }
        }

        void Stamp(MapGrid g, int cx, int cy, bool erase)
        {
            int x0 = cx - (brush - 1) / 2, y0 = cy - (brush - 1) / 2;
            for (int y = y0; y < y0 + brush; y++)
                for (int x = x0; x < x0 + brush; x++)
                    PaintCell(g, x, y, erase, rot);
        }

        void Box(MapGrid g, Vector2Int a, Vector2Int b, bool frame)
        {
            int x0 = Mathf.Min(a.x, b.x), x1 = Mathf.Max(a.x, b.x);
            int y0 = Mathf.Min(a.y, b.y), y1 = Mathf.Max(a.y, b.y);
            int t = Mathf.Max(1, brush);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!frame) { PaintCell(g, x, y, false, rot); continue; }
                    bool horiz = y - y0 < t || y1 - y < t;
                    bool vert = x - x0 < t || x1 - x < t;
                    if (!horiz && !vert) continue;
                    int r = rot;
                    if (autoFrameRot) r = horiz ? 0 : 1;
                    PaintCell(g, x, y, false, r);
                }
        }

        void Flood(MapGrid g, int sx, int sy)
        {
            int si = g.Index(sx, sy);
            byte m0 = g.mask[si]; int f0 = g.floor[si], s0 = g.surf[si];
            var seen = new bool[g.Count];
            var q = new Queue<int>();
            q.Enqueue(si); seen[si] = true;
            var cells = new List<int>();
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                cells.Add(i);
                int x = i % g.width, y = i / g.width;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!g.In(nx, ny)) continue;
                    int j = g.Index(nx, ny);
                    if (seen[j] || g.mask[j] != m0 || g.floor[j] != f0 || g.surf[j] != s0) continue;
                    seen[j] = true;
                    q.Enqueue(j);
                }
            }
            foreach (var i in cells) PaintCell(g, i % g.width, i / g.width, false, rot);
        }

        void ToggleEntrance(MapGrid g, int x, int y)
        {
            var p = new Vector2Int(x, y);
            int k = g.entrances.IndexOf(p);
            if (k >= 0) g.entrances.RemoveAt(k);
            else g.entrances.Add(p);
        }

        void Pick(MapGrid g, int x, int y)
        {
            int i = g.Index(x, y);
            if (g.mask[i] == 0) return;
            if (g.surf[i] > 0) { paintId = g.surf[i]; rot = g.surfRot[i]; }
            else if (g.floor[i] > 0) { paintId = g.floor[i]; rot = g.floorRot[i]; }
            else paintId = KeepFloor;
            tool = Tool.Brush;
            Repaint();
        }

        void CreateAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject("Новая заготовка", "Building", "asset", "");
            if (string.IsNullOrEmpty(path)) return;
            var md = CreateInstance<MapData>();
            md.grid = new MapGrid();
            md.grid.Ensure();
            AssetDatabase.CreateAsset(md, path);
            AssetDatabase.SaveAssets();
            SetMap(md);
        }
    }
}
