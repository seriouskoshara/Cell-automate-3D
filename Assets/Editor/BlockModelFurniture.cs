using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public partial class BlockModelWindow
{
    bool furniturePicking, furniturePreview, furniturePlaying;
    float furnitureDoorFraction;
    double furnitureTime, furnitureAccumulator;
    Vector2 furnitureScroll;
    ClothSimulation furnitureSim;
    Mesh furnitureMesh;
    Vector3[] furnitureVertices;
    bool furnitureMeshReady;

    static Vector3[] ClothCorners(BlockModel.ClothDefinition c) => new[]
    {
        c.Point(0,0), c.Point(1,0), c.Point(0,1), c.Point(1,1)
    };

    Bounds FurnitureBounds() => model && model.blocks.Count > 0
        ? BlockModelActor.ModelBounds(model) : new Bounds(Vector3.zero, new Vector3(4,6,1));

    void SetFurnitureDefaults(BlockModel.FurnitureKind kind)
    {
        var b = FurnitureBounds();
        if (kind == BlockModel.FurnitureKind.Door)
            model.door = new BlockModel.DoorDefinition
            {
                pivot = new Vector3(b.min.x, b.center.y, b.center.z),
                axis = BlockModel.Direction.PositiveY, openAngle = 105f
            };
        if (kind == BlockModel.FurnitureKind.Cloth)
        {
            model.cloth = new BlockModel.ClothDefinition
            {
                corner = new Vector3(b.min.x, b.max.y, b.center.z),
                width = Mathf.Max(.01f, b.size.x), height = Mathf.Max(.01f, b.size.y),
                materialId = model.library ? model.library.materials.Find(m => m.kind == MatKind.Cloth)?.id ?? 1 : 1
            };
        }
    }

    void FitFurnitureBounds(BlockModel.FurnitureKind kind)
    {
        var b = FurnitureBounds();
        if (kind == BlockModel.FurnitureKind.Door)
        {
            if (model.door == null) model.door = new BlockModel.DoorDefinition();
            Vector3 axis = BlockModel.Axis(model.door.axis), p = b.center;
            int along = Mathf.Abs(axis.x) > .5f ? 0 : Mathf.Abs(axis.y) > .5f ? 1 : 2;
            int first = (along + 1) % 3, second = (along + 2) % 3;
            int edge = b.size[first] >= b.size[second] ? first : second;
            p[edge] = b.min[edge];
            model.door.pivot = p;
        }
        else
        {
            if (model.cloth == null) model.cloth = new BlockModel.ClothDefinition();
            var c = model.cloth;
            if (!c.ValidAxes) return;
            Vector3 u = BlockModel.Axis(c.widthAxis), v = BlockModel.Axis(c.downAxis), p = b.center;
            for (int i = 0; i < 3; i++)
                if (Mathf.Abs(u[i]) > .5f) { p[i] = u[i] > 0 ? b.min[i] : b.max[i]; c.width = Mathf.Max(.01f,b.size[i]); }
                else if (Mathf.Abs(v[i]) > .5f) { p[i] = v[i] > 0 ? b.min[i] : b.max[i]; c.height = Mathf.Max(.01f,b.size[i]); }
            c.corner = p;
        }
    }

    bool ActiveMechanism => model && ((studio == 6 && model.furnitureKind == BlockModel.FurnitureKind.Door)
        || (studio == 7 && model.furnitureKind == BlockModel.FurnitureKind.Cloth));

    bool EnableMechanism(BlockModel.FurnitureKind kind)
    {
        bool door = kind == BlockModel.FurnitureKind.Door;
        bool active = model.furnitureKind == kind;
        if (!active && model.furnitureKind != BlockModel.FurnitureKind.None)
            EditorGUILayout.HelpBox(door ? "Петля отключит ткань. Настройки сохранятся."
                : "Полотно отключит петлю. Настройки сохранятся.", MessageType.Info);
        if (GUILayout.Button(door ? (active ? "Снять петлю" : "Добавить петлю")
                                  : (active ? "Отключить ткань" : "Создать полотно")))
        {
            RecordModel(door ? "Петля створки" : "Полотно");
            if (!active && !(door ? model.doorConfigured : model.clothConfigured)) SetFurnitureDefaults(kind);
            model.doorConfigured |= door || model.furnitureKind == BlockModel.FurnitureKind.Door;
            model.clothConfigured |= !door || model.furnitureKind == BlockModel.FurnitureKind.Cloth;
            model.furnitureKind = active ? BlockModel.FurnitureKind.None : kind;
            furniturePicking = false;
            ResetFurniturePreview();
            Frame();
            GUIUtility.ExitGUI();
        }
        if (active) GUILayout.Label("Назначение на стенд — вкладка «5 Игра».", EditorStyles.wordWrappedMiniLabel);
        return active;
    }

    Vector2 doorScroll;
    void DoorControls()
    {
        const BlockModel.FurnitureKind kind = BlockModel.FurnitureKind.Door;
        if (!EnableMechanism(kind)) return;
        doorScroll = GUILayout.BeginScrollView(doorScroll);
        var old = model.door ?? new BlockModel.DoorDefinition();
        EditorGUI.BeginChangeCheck();
        Vector3 pivotPoint = EditorGUILayout.Vector3Field("Точка оси", old.pivot);
        var axis = DirectionField("Ось", old.axis);
        float angle = EditorGUILayout.Slider("Угол открытия", old.openAngle, -160f, 160f);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(model, "Параметры петли");
            model.door = new BlockModel.DoorDefinition { pivot = pivotPoint, axis = axis, openAngle = angle };
            EditorUtility.SetDirty(model);
        }
        if (GUILayout.Button("По габаритам"))
        {
            Undo.RecordObject(model, "Точка петли");
            FitFurnitureBounds(kind); EditorUtility.SetDirty(model);
        }
        FurniturePickButton();
        if (Mathf.Abs(angle) < 1f) EditorGUILayout.HelpBox("Задайте ненулевой угол открытия.", MessageType.Warning);
        if (model.blocks.Count == 0) EditorGUILayout.HelpBox("Добавьте блоки створки на вкладке «Модель».", MessageType.Info);
        furniturePreview = GUILayout.Toggle(furniturePreview, "Проверить поворот", "Button");
        if (furniturePreview) furniturePicking = false;
        if (furniturePreview)
            furnitureDoorFraction = EditorGUILayout.Slider("Открытие", furnitureDoorFraction, 0f, 1f);
        GUILayout.EndScrollView();
    }

    void ClothControls()
    {
        const BlockModel.FurnitureKind kind = BlockModel.FurnitureKind.Cloth;
        if (!EnableMechanism(kind)) return;
        furnitureScroll = GUILayout.BeginScrollView(furnitureScroll);
        var old = model.cloth ?? new BlockModel.ClothDefinition();
        EditorGUI.BeginChangeCheck();
        Vector3 corner = EditorGUILayout.Vector3Field("Верхний угол", old.corner);
        var u = DirectionField("Направление ширины", old.widthAxis);
        var v = DirectionField("Направление высоты", old.downAxis);
        float width = Mathf.Max(.01f, EditorGUILayout.FloatField("Ширина", old.width));
        float height = Mathf.Max(.01f, EditorGUILayout.FloatField("Высота", old.height));
        int columns = EditorGUILayout.IntSlider("Столбцы", old.columns, 2, 32);
        int rows = EditorGUILayout.IntSlider("Строки", old.rows, 2, 48);
        var pins = (BlockModel.ClothPins)EditorGUILayout.Popup("Крепления", (int)old.pins,
            new[] { "Верхний край", "Углы" });
        int iterations = EditorGUILayout.IntSlider("Итерации", old.iterations, 1, 16);
        float wind = Mathf.Max(0f, EditorGUILayout.FloatField("Сила ветра", old.windScale));
        int materialId = old.materialId;
        if (model.library != null && model.library.materials.Count > 0)
        {
            var ids = new System.Collections.Generic.List<int>();
            var labels = new System.Collections.Generic.List<string>();
            foreach (var m in model.library.materials)
                if (m != null && m.kind == MatKind.Cloth) { ids.Add(m.id); labels.Add(m.name); }
            if (ids.Count > 0)
            {
                int index = EditorGUILayout.Popup("Материал ткани", Mathf.Max(0, ids.IndexOf(materialId)), labels.ToArray());
                if (materialId != ids[index]) GUI.changed = true;
                materialId = ids[index];
            }
            else EditorGUILayout.HelpBox("Добавьте материал типа Ткань в библиотеку.", MessageType.Warning);
        }
        else materialId = EditorGUILayout.IntField("ID материала", materialId);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(model, "Параметры ткани");
            model.cloth = new BlockModel.ClothDefinition
            {
                corner = corner, widthAxis = u, downAxis = v, width = width, height = height,
                columns = columns, rows = rows, pins = pins, iterations = iterations,
                windScale = wind, materialId = materialId
            };
            EditorUtility.SetDirty(model);
            ReleaseFurniturePreview();
        }
        if (GUILayout.Button("По габаритам"))
        {
            Undo.RecordObject(model, "Размер ткани");
            FitFurnitureBounds(kind); EditorUtility.SetDirty(model);
            ReleaseFurniturePreview(); Frame();
        }
        FurniturePickButton();
        bool valid = model.cloth != null && model.cloth.ValidAxes;
        if (!valid)
        {
            furniturePreview = false;
            EditorGUILayout.HelpBox("Направления ширины и высоты должны быть перпендикулярны.", MessageType.Warning);
        }
        using (new EditorGUI.DisabledScope(!valid))
            furniturePreview = GUILayout.Toggle(furniturePreview, "Проверить ткань", "Button");
        if (furniturePreview) furniturePicking = false;
        if (furniturePreview)
        {
            GUILayout.BeginHorizontal();
            furniturePlaying = GUILayout.Toggle(furniturePlaying, furniturePlaying ? "Пауза" : "Пуск", "Button");
            if (GUILayout.Button("Сброс")) { ReleaseFurniturePreview(); furniturePlaying = false; }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    void StandControls()
    {
        if (model.furnitureKind == BlockModel.FurnitureKind.None) return;
        bool door = model.furnitureKind == BlockModel.FurnitureKind.Door;
        GUILayout.Label(door ? "Створка на петле · H / U" : "Ткань на стене · J", EditorStyles.boldLabel);
        bool valid = door ? model.blocks.Count > 0 && model.door != null && Mathf.Abs(model.door.openAngle) >= 1
                          : model.cloth != null && model.cloth.ValidAxes;
        if (!valid) EditorGUILayout.HelpBox(door ? "Проверьте блоки и угол петли." : "Проверьте направления ткани.", MessageType.Warning);
        using (new EditorGUI.DisabledScope(!valid || Application.isPlaying || !sceneWorld))
            if (GUILayout.Button("Назначить на стенд")) AssignFurniture();
    }

    static BlockModel.Direction DirectionField(string label, BlockModel.Direction value)
    {
        return (BlockModel.Direction)EditorGUILayout.Popup(label, (int)value,
            new[] { "+X", "−X", "+Y", "−Y", "+Z", "−Z" });
    }

    void FurniturePickButton()
    {
        furniturePicking = GUILayout.Toggle(furniturePicking,
            furniturePicking ? "Отмена выбора" : "Указать точку на блоке", "Button");
        if (furniturePicking) { furniturePreview = false; furniturePlaying = false; }
        GUILayout.Label("Выберите точку щелчком по видимому блоку.", EditorStyles.wordWrappedMiniLabel);
    }

    void PickFurniturePoint(BlockModel.Block block, Vector3 contact)
    {
        Undo.RecordObject(model, "Точка крепления");
        var b = block.Box;
        if (model.furnitureKind == BlockModel.FurnitureKind.Door)
        {
            if (model.door == null) model.door = new BlockModel.DoorDefinition();
            Vector3 axis = BlockModel.Axis(model.door.axis), p = b.center;
            for (int i = 0; i < 3; i++)
                if (Mathf.Abs(axis[i]) < .5f) p[i] = contact[i] < b.center[i] ? b.min[i] : b.max[i];
            p.x = Mathf.Clamp(contact.x, b.min.x, b.max.x) * Mathf.Abs(axis.x) + p.x * (1f - Mathf.Abs(axis.x));
            p.y = Mathf.Clamp(contact.y, b.min.y, b.max.y) * Mathf.Abs(axis.y) + p.y * (1f - Mathf.Abs(axis.y));
            p.z = Mathf.Clamp(contact.z, b.min.z, b.max.z) * Mathf.Abs(axis.z) + p.z * (1f - Mathf.Abs(axis.z));
            model.door.pivot = p;
        }
        else if (model.furnitureKind == BlockModel.FurnitureKind.Cloth)
        {
            if (model.cloth == null) model.cloth = new BlockModel.ClothDefinition();
            int face = 0;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < 3; i++)
            {
                float d = Mathf.Min(Mathf.Abs(contact[i] - b.min[i]), Mathf.Abs(contact[i] - b.max[i]));
                if (d < closest) { closest = d; face = i; }
            }
            Vector3 p = contact;
            for (int i = 0; i < 3; i++) p[i] = Mathf.Clamp(Mathf.Round(p[i] * Grid) / Grid, b.min[i], b.max[i]);
            p[face] = contact[face] < b.center[face] ? b.min[face] : b.max[face];
            model.cloth.corner = p;
        }
        EditorUtility.SetDirty(model);
        furniturePicking = false;
        ReleaseFurniturePreview();
    }

    void AssignFurniture()
    {
        BodyManager manager = null;
        foreach (var candidate in FindObjectsByType<BodyManager>(FindObjectsInactive.Exclude))
            if (candidate.gameObject.scene == sceneWorld.gameObject.scene) { manager = candidate; break; }
        if (!manager)
        {
            if (!FindAnyObjectByType<WorldController>())
            {
                ShowNotification(new GUIContent("Откройте сцену с WorldController"));
                return;
            }
            var go = new GameObject("BodyManager");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, sceneWorld.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, "Менеджер тел");
            manager = Undo.AddComponent<BodyManager>(go);
        }
        Undo.RecordObject(manager, "Модель на стенде");
        if (model.furnitureKind == BlockModel.FurnitureKind.Door) manager.doorModel = model;
        else manager.clothModel = model;
        PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
        EditorUtility.SetDirty(manager);
        EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
        ShowNotification(new GUIContent("Модель назначена. Сохраните сцену."));
    }

    Matrix4x4 FurniturePose()
    {
        if (!furniturePreview || model.furnitureKind != BlockModel.FurnitureKind.Door || model.door == null)
            return Matrix4x4.identity;
        var d = model.door;
        return Matrix4x4.TRS(d.pivot, Quaternion.AngleAxis(d.openAngle * furnitureDoorFraction, BlockModel.Axis(d.axis)),
            Vector3.one) * Matrix4x4.Translate(-d.pivot);
    }

    void ResetFurniturePreview()
    {
        furniturePreview = furniturePlaying = false;
        furnitureDoorFraction = 0f;
        ReleaseFurniturePreview();
    }

    void ReleaseFurniturePreview()
    {
        if (furnitureMesh) DestroyImmediate(furnitureMesh);
        furnitureMesh = null; furnitureSim = null; furnitureVertices = null;
        furnitureMeshReady = false;
        furnitureTime = furnitureAccumulator = 0;
    }

    int[] previewTriangles;
    int previewHoles;

    void EnsureFurnitureCloth()
    {
        if (furnitureSim != null || !model || model.cloth == null || !model.cloth.ValidAxes) return;
        var c = model.cloth;
        int cols = Mathf.Clamp(c.columns, 2, 32), rows = Mathf.Clamp(c.rows, 2, 48);
        furnitureSim = new ClothSimulation(cols, rows, Mathf.Max(.01f,c.width) / (cols - 1),
            Mathf.Max(.01f,c.height) / (rows - 1), c.corner, BlockModel.Axis(c.widthAxis), BlockModel.Axis(c.downAxis));
        if (model.library) furnitureSim.Configure(model.library.materials.Find(m => m.id == c.materialId));
        if (c.pins == BlockModel.ClothPins.Corners)
            for (int x = 1; x < cols - 1; x++) furnitureSim.SetPinned(x, false);
        furnitureVertices = new Vector3[furnitureSim.Count * 2];
        var triangles = new int[(cols - 1) * (rows - 1) * 12];
        int t = 0, n = furnitureSim.Count;
        for (int y = 0; y < rows - 1; y++)
            for (int x = 0; x < cols - 1; x++)
            {
                int i = y * cols + x;
                triangles[t++] = i; triangles[t++] = i + cols; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + cols; triangles[t++] = i + cols + 1;
                triangles[t++] = i + n; triangles[t++] = i + 1 + n; triangles[t++] = i + cols + n;
                triangles[t++] = i + 1 + n; triangles[t++] = i + cols + 1 + n; triangles[t++] = i + cols + n;
            }
        furnitureMesh = new Mesh { name = "Предпросмотр ткани", hideFlags = HideFlags.HideAndDontSave };
        furnitureMesh.MarkDynamic();
        UpdateFurnitureMesh();
        previewHoles = 0;
        furnitureMesh.triangles = previewTriangles = triangles;
        furnitureMeshReady = true;
        furnitureMesh.RecalculateNormals();
        furnitureMesh.RecalculateBounds();
    }

    void UpdateFurnitureMesh()
    {
        if (furnitureMesh == null || furnitureSim == null) return;
        for (int i = 0; i < furnitureSim.Count; i++)
            furnitureVertices[i] = furnitureVertices[i + furnitureSim.Count] = furnitureSim.Position(i);
        furnitureMesh.vertices = furnitureVertices;
        if (furnitureMeshReady)
        {
            if (previewHoles != furnitureSim.Holes)
            {
                previewHoles = furnitureSim.Holes;
                int n = furnitureSim.Count;
                var visible = new System.Collections.Generic.List<int>();
                var t = previewTriangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (furnitureSim.Torn(t[i] % n) || furnitureSim.Torn(t[i+1] % n) || furnitureSim.Torn(t[i+2] % n)) continue;
                    visible.Add(t[i]); visible.Add(t[i+1]); visible.Add(t[i+2]);
                }
                furnitureMesh.SetTriangles(visible, 0);
            }
            furnitureMesh.RecalculateNormals();
            furnitureMesh.RecalculateBounds();
        }
    }

    void FurnitureUpdate()
    {
        if (studio != 7 || !furniturePreview || !furniturePlaying || !model ||
            model.furnitureKind != BlockModel.FurnitureKind.Cloth) { furnitureTime = 0; return; }
        double now = EditorApplication.timeSinceStartup;
        if (furnitureTime == 0) furnitureTime = now;
        furnitureAccumulator += System.Math.Min(.067, now - furnitureTime);
        furnitureTime = now;
        EnsureFurnitureCloth();
        if (furnitureSim == null) return;
        while (furnitureAccumulator >= 1.0 / 60.0)
        {
            furnitureSim.Step(1f / 60f, Vector3.down * 39.24f, model.cloth.iterations,
                wind: new Vector3(1.2f, 0, .6f) * model.cloth.windScale);
            furnitureAccumulator -= 1.0 / 60.0;
        }
        UpdateFurnitureMesh();
        Repaint();
    }

    void DrawFurnitureCloth()
    {
        EnsureFurnitureCloth();
        if (furnitureMesh == null) return;
        props.SetColor("_Color", colors.TryGetValue(model.cloth.materialId, out var color) ? color : new Color(.55f,.23f,.14f));
        preview.DrawMesh(furnitureMesh, Matrix4x4.identity, solid, 0, props);
    }

    void DrawFurnitureGuides(Rect rect, Camera cam, float unit)
    {
        Vector2 Project(Vector3 p)
        {
            Vector3 d = p - pivot;
            return rect.size * .5f + new Vector2(Vector3.Dot(d,cam.transform.right), -Vector3.Dot(d,cam.transform.up)) / unit;
        }
        if (!model) return;
        GUI.BeginGroup(rect);
        Handles.BeginGUI();
        var previous = Handles.color;
        if (model.furnitureKind == BlockModel.FurnitureKind.Door && model.door != null)
        {
            var d = model.door;
            Vector3 axis = BlockModel.Axis(d.axis) * Mathf.Max(1f, FurnitureBounds().extents.magnitude);
            Handles.color = Color.yellow;
            Handles.DrawAAPolyLine(3f, Project(d.pivot-axis), Project(d.pivot+axis));
        }
        else if (model.furnitureKind == BlockModel.FurnitureKind.Cloth && model.cloth != null && model.cloth.ValidAxes)
        {
            var c = model.cloth;
            Handles.color = Color.cyan;
            Handles.DrawAAPolyLine(2f, Project(c.Point(0,0)), Project(c.Point(1,0)), Project(c.Point(1,1)),
                Project(c.Point(0,1)), Project(c.Point(0,0)));
        }
        Handles.color = previous;
        Handles.EndGUI();
        GUI.EndGroup();
    }
}
