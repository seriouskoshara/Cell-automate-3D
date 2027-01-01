using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

public partial class BlockModelWindow : EditorWindow
{
    [SerializeField] BlockModel model;
    [SerializeField] Finish propColor;
    byte PropColor=>model&&model.houseRole!=BlockModel.HouseRole.None?(byte)propColor:(byte)0;
    [SerializeField] int brush = 2, manualGrid = 8, tool, materialId = 1;
    [SerializeField] float layerY, layerX, layerZ;
    [SerializeField] int mirror;
    [SerializeField] float mirrorPlane;
    [SerializeField] bool autoGrid = true;
    [SerializeField] float yaw = 35, pitch = 28, zoom = 5;
    [SerializeField] Vector3 pivot = Vector3.up * 2;
    Vector2 scroll;
    PreviewRenderUtility preview;
    Mesh cube;
    Material solid;
    MaterialPropertyBlock props;
    readonly Dictionary<int, Color> colors = new Dictionary<int, Color>();
    int Grid => autoGrid ? brush : manualGrid;
    [SerializeField] BlockShapes.Shape shape;
    [SerializeField] int planeAxis = 1;
    Vector3? anchor;
    int heightSteps;
    readonly List<Vector3Int> cells = new List<Vector3Int>();
    readonly List<BlockModel.Block> pending = new List<BlockModel.Block>();
    readonly HashSet<Vector3Int> occupied = new HashSet<Vector3Int>();

    [MenuItem("Tools/Cell Automate 3D/Редактор моделей")]
    static void Open() => GetWindow<BlockModelWindow>("Модели");

    void OnEnable()
    {
        minSize = new Vector2(810, 510);
        wantsMouseMove = true;
        Undo.undoRedoPerformed += AfterUndo;
        EditorApplication.update += FurnitureUpdate;
    }

    void AfterUndo()
    {
        ResetFurniturePreview();
        furniturePicking = false;
        ClearSelection();
        ReleaseMeshes();
        if (studio == 2 && Clip != null) Seek(cursor);
    }

    void OnDisable()
    {
        playing = false;
        EndStroke();
        ReleaseMeshes();
        Undo.undoRedoPerformed -= AfterUndo;
        EditorApplication.update -= FurnitureUpdate;
        ReleaseFurniturePreview();
        ReleasePortrait();
        preview?.Cleanup();
        preview = null;
        if (solid) DestroyImmediate(solid);
        if (wedgeMesh) DestroyImmediate(wedgeMesh);
    }

    void CreateModel()
    {
        string path = EditorUtility.SaveFilePanelInProject("Новая модель", "BlockModel", "asset", "");
        if (string.IsNullOrEmpty(path)) return;
        var asset = CreateInstance<BlockModel>();
        asset.library = AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        AssetDatabase.CreateAsset(asset, path);
        model = asset;
        Frame();
    }

    Bounds? frameBox;

    void IncludeBlock(BlockModel.Block block, Matrix4x4 matrix)
    {
        var center = matrix.MultiplyPoint3x4(block.Box.center);
        var size = Vector3.zero;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++) size[i] += Mathf.Abs(matrix[i, j]) * block.Size;
        var bounds = new Bounds(center, size);
        if (frameBox.HasValue) bounds.Encapsulate(frameBox.Value);
        frameBox = bounds;
    }

    void Frame()
    {
        frameBox = null;
        if (model)
        {
            if (tool == 4) UpdatePoses();
            foreach (var b in model.blocks)
                if (Visible(b)) IncludeBlock(b, studio == 6 ? FurniturePose() : tool == 4 && poses.TryGetValue(b.partId, out var pose)
                    ? pose : Matrix4x4.identity);
            if (studio < 6) VisitAssembly(true);
            if (studio == 6 && model.furnitureKind == BlockModel.FurnitureKind.Door && model.door != null)
            {
                var bounds = new Bounds(model.door.pivot, Vector3.zero);
                if (frameBox.HasValue) bounds.Encapsulate(frameBox.Value);
                frameBox = bounds;
            }
            if (studio == 7 && model.blocks.Count == 0 && model.furnitureKind == BlockModel.FurnitureKind.Cloth && model.cloth != null && model.cloth.ValidAxes)
                foreach (var p in ClothCorners(model.cloth))
                {
                    var bounds = new Bounds(p, Vector3.zero);
                    if (frameBox.HasValue) bounds.Encapsulate(frameBox.Value);
                    frameBox = bounds;
                }
        }
        var box = frameBox ?? new Bounds(Vector3.up * 2, Vector3.one * 4);
        pivot = box.center;
        float width = position.width - Mathf.Clamp(position.width * .30f, 294, 360) - 8;
        zoom = Mathf.Max(0.1f, box.extents.magnitude * 1.25f * Mathf.Max(1, (position.height - 125) / Mathf.Max(width, 1)));
    }

    void OnGUI()
    {
        if (studio == 8) { CharacterPage(); return; }
        var oldModel = model;
        var oldShape = shape;
        int oldBrush = brush;
        if (anchor.HasValue && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
        {
            anchor = null;
            Event.current.Use();
            Repaint();
        }
        if (furniturePicking && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
        {
            furniturePicking = false;
            Event.current.Use();
            Repaint();
        }
        EditorGUIUtility.labelWidth = 125;
        DrawHeader();
        if (!model && GUI.Button(new Rect(36, 152, 270, 27), "Создать пример с анимациями")) ExampleAsset();
        if (!model && GUI.Button(new Rect(316, 152, 270, 27), "Собрать персонажа")) { EnterCharacters(); return; }
        if (model != oldModel)
        {
            furniturePicking = false;
            ResetFurniturePreview();
            ResetVisibility();
            point = null;
            guestModel = null;
            activePart = 0;
            angles.Clear();
            pickingPivot = placingPoint = false;
            showAssembly = true;
            Frame();
        }
        if (!model)
        {
            GUI.Box(new Rect(16, 60, position.width - 32, 130), "");
            GUI.Label(new Rect(36, 80, 650, 26), "Начните с модели", EditorStyles.boldLabel);
            GUI.Label(new Rect(36, 108, 700, 70), "Нажмите «Создать» и сохраните файл в Assets или выберите существующий BlockModel в верхнем поле.\nЗатем выберите материал и проведите кистью по сетке. Кнопка «Справка» открывает пошаговое руководство.");
            return;
        }
        var library = model.library;
        int previous = tool;
        int oldPage = studio;
        studio = GUI.Toolbar(new Rect(8, 39, position.width - 16, 26), studio,
            studioPages);
        if (studio == 8) { EnterCharacters(); return; }
        if (oldPage != studio)
        {
            tool = studio == 0 ? 0 : studio >= 6 ? 5 : 4;
            furniturePicking = false;
            ResetFurniturePreview();
        }
        if (studio == 0)
        {
            tool = GUI.Toolbar(new Rect(8, 71, 394, 27), tool, new[] {"Кисть", "Цвет", "Ластик", "Выбор", "Детали"});
            if (tool == 4) studio = 1;
        }
        else GUI.Label(new Rect(12, 72, 390, 24), studio == 1 ? "Детали, суставы и крепления" : studio == 2 ? "Ключевые кадры и события" : studio == 3 ? "Геометрия модели" : studio == 4 ? "Подключение к сцене" : studio == 6 ? "Петля створки" : studio == 7 ? "Полотно и крепления" : "Обратная кинематика и движение", EditorStyles.boldLabel);
        DrawCameraBar();
        float sidebar = Mathf.Clamp(position.width * .30f, 294, 360);
        GUILayout.BeginArea(new Rect(8, 106, sidebar - 16, position.height - 114));
        EditorGUILayout.HelpBox(studio == 6 ? "Жёлтым отмечены ось и петли. Голубая точка — открытый замок, красная — запертый." : studio == 7 ? "Ткань состоит из кубов. Связи образуются между соседями с общей гранью." : studio == 5 ? "IK сгибает цепочку суставов к цели. Настройте конечности и проверьте шаг, хват и прицел." : studio == 4 ? "Назначьте персонажа или добавьте отдельный объект. Сохраните сцену перед запуском. Изменения можно отменить через Ctrl+Z." : studio == 3 ? "Внутренние грани удалены внутри каждой детали. Сечение показывает исходные блоки. Экспорт создаёт отдельную копию." : studio == 2 ? "Выберите время, настройте суставы и запишите ключ. Смена времени загружает позу из клипа." : ToolHint(), MessageType.None);
        if (previous != tool || oldPage != studio || oldModel != model)
        {
            anchor = null;
            ClearSelection();
            pickingPivot = placingPoint = false;
            playing = false;
            guestModel = null;
            point = null;
            if (oldModel != model) { clipIndex = 0; cursor = 0; clipboardPose = null; }
            ReleaseMeshes();
            if (studio == 2 && Clip != null) Seek(cursor);
            if (studio == 4) angles.Clear();
        }
        VisibilityControls();
        if (tool == 3 && selection.RemoveWhere(i => i >= model.blocks.Count || !Visible(model.blocks[i])) != 0)
            ResetTransform();
        if (tool >= 3)
        {
            colors.Clear();
            if (library)
                foreach (var m in library.materials)
                    if (m != null && m.id > 0) colors[m.id] = m.color;
            if (tool == 3) SelectionControls();
            else if (studio == 2) MotionControls();
            else if (studio == 3) MeshControls();
            else if (studio == 4) SceneControls();
            else if (studio == 5) RigControls();
            else if (studio == 6) DoorControls();
            else if (studio == 7) ClothControls();
            else PartControls();
        }
        else
        {
            scroll = GUILayout.BeginScrollView(scroll);
            if (tool == 1) fillMode = GUILayout.Toolbar(fillMode ? 1 : 0, new[] {"Покраска", "Заливка"}) == 1;
            if (tool == 0) BrushDestination();
            if (tool == 0)
            {
                shape = (BlockShapes.Shape)EditorGUILayout.Popup("Рисовать", (int)shape,
                    new[] { "Блок", "Параллелепипед", "Сфера", "Цилиндр", "Линия" });
                if (shape == BlockShapes.Shape.Cylinder)
                    SelectPlane(EditorGUILayout.Popup("Ось цилиндра", planeAxis, new[] {"X", "Y", "Z"}));
                BlockGeometryControls();
                BrushSize();
                if (tool != 0 || shape != oldShape || brush != oldBrush) anchor = null;
                autoGrid = EditorGUILayout.Toggle("Сетка по кисти", autoGrid);
                using (new EditorGUI.DisabledScope(autoGrid))
                {
                    int value = EditorGUILayout.DelayedIntField("Шаг сетки          1 /", Grid);
                    if (!autoGrid) manualGrid = Mathf.Max(1, value);
                }
                PlaneControls();
                if (!PartVisible(activePart)) EditorGUILayout.HelpBox("Выберите видимую деталь в поле «Рисовать в».", MessageType.Warning);
            }
            GUILayout.Space(6);
            mirror = EditorGUILayout.Popup("Симметрия", mirror, new[] { "Нет", "X", "Y", "Z" });
            if (mirror != 0)
                mirrorPlane = EditorGUILayout.DelayedFloatField("Плоскость (клетки)", mirrorPlane);
            GUILayout.Space(8);
            colors.Clear();
            if (tool != 2)
            {
                if(model.houseRole!=BlockModel.HouseRole.None){
                    using var line=new EditorGUILayout.HorizontalScope();
                    propColor=(Finish)EditorGUILayout.EnumPopup("Отделка",propColor);
                    var swatch=GUILayoutUtility.GetRect(22,18,GUILayout.Width(22));
                    if(propColor!=Finish.Raw)EditorGUI.DrawRect(swatch,VillagePalette.Color(propColor));
                }
                GUILayout.Label("Материалы мира", EditorStyles.boldLabel);
                library = (MaterialLibrary)EditorGUILayout.ObjectField(library, typeof(MaterialLibrary), false);
                if (library != model.library)
                {
                    Undo.RecordObject(model, "Палитра");
                    model.library = library;
                    EditorUtility.SetDirty(model);
                }
                filter = EditorGUILayout.TextField(filter, EditorStyles.toolbarSearchField);
            }
            if (library)
            {
                foreach (var mat in library.materials)
                {
                    if (mat == null || mat.id <= 0) continue;
                    colors[mat.id] = mat.color;
                    if (tool == 2 || (filter.Length > 0 && (mat.name ?? "").IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    GUILayout.BeginHorizontal();
                    EditorGUI.DrawRect(GUILayoutUtility.GetRect(22, 20, GUILayout.Width(22)), mat.color);
                    if (GUILayout.Toggle(materialId == mat.id, mat.name, "Button")) materialId = mat.id;
                    GUILayout.EndHorizontal();
                }
            }
            if (tool != 2 && !colors.ContainsKey(materialId))
                GUILayout.Label("Выберите материал из палитры.");
            GUILayout.EndScrollView();
        }
        GUILayout.EndArea();
        var view = new Rect(sidebar, 106, position.width - sidebar - 8, position.height - 156);
        if (studio == 2 && Clip != null)
        {
            view.height -= 120;
            DrawTimeline(new Rect(sidebar, view.yMax + 46, view.width, 120));
        }
        GUI.Label(new Rect(view.x + 4, view.yMax + 3, view.width, 44), studio >= 3 ? "ПКМ — вращение   •   СКМ — сдвиг   •   Колесо — масштаб" : studio == 2 ? "Выберите деталь на модели. Щелчок по шкале перемещает курсор." : tool == 1 && fillMode ? "ЛКМ — залить связную область текущим материалом" : tool == 4 && placingPoint ?
            "ЛКМ по грани выбранной детали — поставить крепление\nСиняя ось направлена наружу. Esc — отменить" : tool == 4 && pickingPivot ?
            "ЛКМ — поставить шарнир в центр грани\nНа время выбора показана исходная поза" : tool == 4 ?
            "Жёлтый крест — точка вращения\nДля записи углов нажмите «Сохранить позу»" : tool == 3 ?
            "ЛКМ — блок или рамка насквозь   •   Shift — добавить\nCtrl — вычесть   •   Esc — отменить" : anchor.HasValue ?
            $"ЛКМ — построить   •   Esc — отменить\nCtrl + колесо — смещение по {AxisName} ({heightSteps})" :
            tool == 0 && shape != BlockShapes.Shape.Single ?
            "ЛКМ — первая точка   •   Shift — на слой\nСфера — от центра, цилиндр — от центра основания" :
            "Зажмите ЛКМ для штриха   •   ПКМ — вращение   •   СКМ — сдвиг\nКолесо — масштаб   •   Shift — ставить на слой   •   Ctrl+Z — отмена");
        View(view);
    }

    void DrawBox(Vector3 center, Vector3 size, Color color)
    {
        props.SetColor("_Color", color);
        preview.DrawMesh(cube, Matrix4x4.TRS(center, Quaternion.identity, size), solid, 0, props);
    }

    void View(Rect rect)
    {
        if (preview == null)
        {
            preview = new PreviewRenderUtility();
            cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            solid = new Material(Shader.Find("Standard")) { hideFlags = HideFlags.HideAndDontSave };
            props = new MaterialPropertyBlock();
            preview.lights[0].intensity = 1.2f;
            preview.lights[0].transform.rotation = Quaternion.Euler(45, 35, 0);
            preview.ambientColor = Color.gray;
        }
        var e = Event.current;
        int strokeId = GUIUtility.GetControlID(FocusType.Passive);
        bool inside = rect.Contains(e.mousePosition);
        if (strokeControl != 0 && (e.type == EventType.ScrollWheel ||
            (e.type == EventType.MouseDrag && e.button != 0))) { e.Use(); return; }
        var cam = preview.camera;
        float unit = 2 * zoom / rect.height;
        if (inside && e.type == EventType.ScrollWheel)
        {
            if (anchor.HasValue && e.control) heightSteps -= (int)Mathf.Sign(e.delta.y);
            else zoom = Mathf.Clamp(zoom * Mathf.Exp(e.delta.y * .04f), .001f, 500);
            e.Use();
        }
        if (inside && e.type == EventType.MouseDrag && e.button != 0)
        {
            if (e.button == 1)
            {
                yaw += e.delta.x * .5f;
                pitch = Mathf.Clamp(pitch + e.delta.y * .5f, -89, 89);
            }
            else pivot += cam.transform.rotation * new Vector3(-e.delta.x, e.delta.y, 0) * unit;
            e.Use();
        }
        if (e.type == EventType.MouseMove || e.type == EventType.Used) Repaint();
        cam.orthographic = true;
        cam.orthographicSize = zoom;
        cam.nearClipPlane = .01f;
        cam.farClipPlane = 4000;
        cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0);
        cam.transform.position = pivot - cam.transform.forward * 1000;
        Vector2 offset = e.mousePosition - rect.center;
        Vector3 target = pivot + cam.transform.rotation * new Vector3(offset.x, -offset.y, 0) * unit;
        Ray ray = new Ray(target - cam.transform.forward * (zoom + 32), cam.transform.forward);
        if (ContinueStroke(ray, inside, unit)) return;
        if (tool == 4) UpdatePoses();
        int hit = -1;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < model.blocks.Count; i++)
            if (Visible(model.blocks[i]) && model.blocks[i].Hit(PickingRay(ray, model.blocks[i].partId), out float d) && d < nearest)
            { nearest = d; hit = i; }

        float layer = anchor.HasValue ? anchor.Value[planeAxis] : Layers[planeAxis];
        bool onPlane = IntersectLayer(ray, planeAxis, layer, out float dist);
        bool surface = hit >= 0 && (tool != 0 || (!e.shift && !planeOnly && !anchor.HasValue));
        var next = BlockModel.At(ray.GetPoint(surface ? nearest : dist), Grid, brush, materialId);
        next.partId = tool == 0 ? activePart : 0;
        next.houseFinish=PropColor;
        next.slope = useWedge ? wedgeNormal : Vector3Int.zero;
        int faceAxis = planeAxis;
        if (surface)
        {
            var b = model.blocks[hit];
            Vector3 local = ray.GetPoint(nearest) - b.Box.center;
            int axis = Mathf.Abs(local.x) > Mathf.Abs(local.y) ? 0 : 1;
            if (Mathf.Abs(local.z) > Mathf.Abs(local[axis])) axis = 2;
            faceAxis = axis;
            if (tool == 0 && useWedge && b.divisions == brush && b.OnSlope(ray.GetPoint(nearest)))
            {
                next.min = b.min;
                faceAxis = planeAxis;
            }
            else next.min[axis] = b.min[axis] + (local[axis] > 0 ? b.Size : -next.Size);
        }
        else next.min[planeAxis] = layer;
        bool mirrored = mirror != 0;
        int mirrorAxis = mirror - 1;
        if (tool == 3 && SelectInView(rect, target, cam, unit, hit)) return;
        bool drawing = tool == 0 && shape != BlockShapes.Shape.Single;
        bool click = inside && e.type == EventType.MouseDown && e.button == 0;
        if (tool == 5 && click && furniturePicking && hit >= 0)
        {
            PickFurniturePoint(model.blocks[hit], ray.GetPoint(nearest));
            e.Use();
            Repaint();
            return;
        }
        if (tool == 4 && click)
        {
            if (placingPoint) PlaceAttachment(hit, ray, nearest);
            else if (pickingPivot && hit >= 0) PickPivot(hit, faceAxis, ray.GetPoint(nearest));
            else if (!pickingPivot && hit >= 0)
            {
                GUI.FocusControl(null);
                activePart = model.blocks[hit].partId;
                e.Use();
                Repaint();
            }
            return;
        }
        if (click && tool == 1 && fillMode)
        {
            if (hit >= 0 && colors.ContainsKey(materialId)) FillRegion(hit);
            e.Use();
            return;
        }
        if (click && !drawing && tool < 3 && (tool == 2 || colors.ContainsKey(materialId)) &&
            (tool != 0 || surface || onPlane))
        {
            BeginStroke(strokeId, ray, faceAxis, surface ? ray.GetPoint(nearest) : ray.GetPoint(dist), next);
            return;
        }
        if (!click && e.type != EventType.Repaint) return;
        int partner = -1;
        if (mirrored && (tool == 1 || tool == 2) && hit >= 0)
        {
            partner = model.FindVolume(model.blocks[hit].Reflected(mirrorAxis, mirrorPlane));
            if (partner == hit) partner = -1;
        }
        bool valid = hit >= 0;
        bool oversized = false;
        pending.Clear();
        if (strokeControl == 0 && tool == 0 && inside && (surface || onPlane))
        {
            Vector3Int end = Vector3Int.zero;
            if (anchor.HasValue)
            {
                end = Vector3Int.RoundToInt((next.min - anchor.Value) * brush);
                end[planeAxis] += heightSteps;
                next.min = anchor.Value;
            }
            oversized = !BlockShapes.Generate(shape, end, planeAxis, cells);
            valid = !oversized && BlockShapes.Build(model, next, cells, mirrorAxis, mirrorPlane, pending, occupied) && pending.TrueForAll(Visible);
        }
        else if (tool == 0) valid = false;
        valid &= tool == 2 || colors.ContainsKey(materialId);
        if (click && drawing && !anchor.HasValue && (surface || onPlane) && colors.ContainsKey(materialId))
        {
            anchor = next.min;
            heightSteps = 0;
            GUI.FocusControl(null);
            e.Use();
            Repaint();
            return;
        }
        if (click && drawing && valid)
        {
            Undo.RecordObject(model, "Редактирование блоков");
            model.blocks.AddRange(pending);
            anchor = null;
            EditorUtility.SetDirty(model);
            e.Use();
            Repaint();
        }
        if (e.type != EventType.Repaint) return;
        preview.BeginPreview(rect, GUIStyle.none);
        if (studio == 5) DrawRigFloor();
        else DrawWorkGrid(rect, unit, planeAxis, layer, true);
        if (studio != 5 && allPlanes)
            for (int axis = 0; axis < 3; axis++)
                if (axis != planeAxis) DrawWorkGrid(rect, unit, axis, Layers[axis], false);
        bool merged = FastResidentPreview() || studio == 3 && !compareOriginal && cutMode == 0 && surfaceMaterial;
        if (merged)
        {
            DrawBaked();
            if (inside && (tool == 1 || tool == 2) && strokeControl == 0 && hit >= 0)
                DrawBlock(model.blocks[hit], tool == 2 ? Color.red : Color.cyan, Matrix4x4.identity);
        }
        bool clothPreview = tool == 5 && furniturePreview && model.furnitureKind == BlockModel.FurnitureKind.Cloth;
        var sourceSize=FurnitureFinish.SourceSize(model);
        for (int i = 0; !merged && !clothPreview && i < model.blocks.Count; i++)
        {
            var b = model.blocks[i];
            if (!Visible(b)) continue;
            if (!colors.TryGetValue(b.materialId, out Color c)) c = Color.magenta;
            var finish=FurnitureFinish.Source(model,b,sourceSize);
            if(finish!=Finish.Raw)c=VillagePalette.Color(finish);
            if (tool == 4)
            {
                if (studio < 3 && b.partId == activePart) c = Color.Lerp(c, Color.cyan, .45f);

                var pose = poses.TryGetValue(b.partId, out var matrix) ? matrix : Matrix4x4.identity;
                DrawBlock(b, c, pose);
                continue;
            }
            if (tool == 3 && selection.Contains(i))
            {
                if (Transforming && !duplicate) continue;
                c = Color.Lerp(c, Color.cyan, .65f);
            }
            else if (strokeControl == 0 && inside && (tool != 0 && tool != 5 || furniturePicking) && (hit == i || partner == i)) c = tool == 2 ? Color.red : Color.cyan;
            DrawBlock(b, c, tool == 5 ? FurniturePose() : Matrix4x4.identity);
        }
        foreach (var b in pending)
            DrawBlock(b, valid ? Color.cyan : Color.red, Matrix4x4.identity);
        if (tool == 3 && Transforming)
            foreach (var b in groupPreview)
                DrawBlock(b, groupValid ? Color.green : Color.red, Matrix4x4.identity);
        if (tool != 5) VisitAssembly(false);
        if (clothPreview) DrawFurnitureCloth();
        preview.Render();
        GUI.DrawTexture(rect, preview.EndPreview());
        if (tool == 5 && ActiveMechanism && (!furniturePreview || studio == 6)) DrawFurnitureGuides(rect, cam, unit);
        if (tool == 0)
        {
            string label = $"{PlaneNames[planeAxis]}    {AxisName} = {layer:0.####}";
            if (anchor.HasValue && shape == BlockShapes.Shape.Cylinder)
                label += $"    Длина: {Mathf.Abs(heightSteps) + 1} бл.";
            GUI.Box(new Rect(rect.x + 8, rect.yMax - 31, 245, 23), label);
        }
        if (tool == 4)
        {
            if (studio < 3 && PartVisible(activePart)) DrawPivot(rect, cam, unit);
            if (PartVisible(activePart)) DrawAttachment(rect, cam, unit);
        }
        if (tool == 3 && draggingSelection)
            EditorGUI.DrawRect(SelectionRect(e.mousePosition), new Color(0, .8f, 1, .25f));
        if (drawing && inside && anchor.HasValue)
            GUI.Box(new Rect(rect.x + 8, rect.y + 8, 280, 24), oversized ?
                $"Лимит фигуры — {BlockShapes.Limit} блоков" :
                valid ? $"Добавится блоков: {pending.Count}" : "Установка невозможна");
    }
}
