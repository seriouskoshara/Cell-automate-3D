using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public partial class BlockModelWindow
{
    bool furniturePicking, furniturePreview, furniturePlaying;
    double furnitureTime, furnitureAccumulator;
    Vector2 furnitureScroll;
    ClothSimulation furnitureSim;
    Mesh furnitureMesh;
    readonly ClothSurface furnitureSurface = new ClothSurface();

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
                : "Ткань отключит петлю. Настройки сохранятся.", MessageType.Info);
        if (GUILayout.Button(door ? (active ? "Снять петлю" : "Добавить петлю")
                                  : (active ? "Отключить ткань" : "Включить ткань")))
        {
            RecordModel(door ? "Петля створки" : "Ткань");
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
    bool pickingLock, previewLocked;
    float doorPreviewAngle, doorPreviewSpeed;

    void DoorControls()
    {
        const BlockModel.FurnitureKind kind = BlockModel.FurnitureKind.Door;
        if (!EnableMechanism(kind)) return;
        doorScroll = GUILayout.BeginScrollView(doorScroll);
        var old = model.door ?? new BlockModel.DoorDefinition();
        EditorGUI.BeginChangeCheck();
        Vector3 pivotPoint = EditorGUILayout.Vector3Field("Точка оси", old.pivot);
        var axis = DirectionField("Ось", old.axis);
        float lower = EditorGUILayout.Slider("Нижняя петля", old.lowerHinge, 0, 1);
        float upper = EditorGUILayout.Slider("Верхняя петля", old.upperHinge, lower, 1);
        GUILayout.Label("Высоты вдоль оси от 0 до 1. Совместите точки для одной петли.", EditorStyles.wordWrappedMiniLabel);
        bool both = EditorGUILayout.ToggleLeft("Открывается в обе стороны", old.bothWays);
        float angle = EditorGUILayout.Slider("Упор, °", old.openAngle, -160, 160);
        float buttonSpeed = EditorGUILayout.Slider("Толчок U, °/с", old.buttonSpeed, 0, 300);
        GUILayout.Label("0 отключает открывание по U. Толчок при ходьбе остаётся.", EditorStyles.wordWrappedMiniLabel);
        float damping = EditorGUILayout.Slider("Трение", old.damping, 0, 5);
        float closer = EditorGUILayout.Slider("Доводчик", old.closer, 0, 4);
        GUILayout.Label(both ? "Упоры симметричны. Доводчик 0 оставляет свободный ход."
            : "Знак угла выбирает сторону. Доводчик 0 оставляет свободный ход.", EditorStyles.wordWrappedMiniLabel);
        var type = (BlockModel.DoorLock)EditorGUILayout.EnumPopup("Замок", old.lockType);
        bool startLocked = old.startLocked, custom = old.customLock;
        string key = old.keyId;
        Vector3 point = old.lockPoint;
        if (type != BlockModel.DoorLock.None)
        {
            startLocked = EditorGUILayout.ToggleLeft("Заперта при установке", startLocked);
            if (type == BlockModel.DoorLock.Key)
            {
                key = EditorGUILayout.TextField("Ключ", key);
                GUILayout.Label("Ключи персонажа задаются в BodyManager → Door Keys.", EditorStyles.wordWrappedMiniLabel);
            }
            custom = EditorGUILayout.ToggleLeft("Задать положение замка", custom);
            if (custom)
            {
                if (!old.customLock) point = old.LockPosition(FurnitureBounds());
                point = EditorGUILayout.Vector3Field("Блок замка", point);
            }
        }
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(model, "Параметры двери");
            model.door = new BlockModel.DoorDefinition
            {
                pivot = pivotPoint, axis = axis, lowerHinge = lower, upperHinge = upper,
                openAngle = angle, bothWays = both, buttonSpeed = buttonSpeed, damping = damping, closer = closer,
                lockType = type, startLocked = startLocked, customLock = custom, keyId = key, lockPoint = point
            };
            EditorUtility.SetDirty(model);
            furniturePicking = false;
            ResetFurniturePreview();
        }
        if (GUILayout.Button("Ось по габаритам"))
        {
            Undo.RecordObject(model, "Точка петли");
            FitFurnitureBounds(kind);
            EditorUtility.SetDirty(model);
            ResetFurniturePreview();
        }
        if (GUILayout.Button(furniturePicking && !pickingLock ? "Отмена выбора оси" : "Указать ось на блоке"))
            BeginDoorPick(false);
        if (type != BlockModel.DoorLock.None &&
            GUILayout.Button(furniturePicking && pickingLock ? "Отмена выбора замка" : "Указать замок на блоке"))
            BeginDoorPick(true);
        if (Mathf.Abs(angle) < 1f) EditorGUILayout.HelpBox("Задайте ненулевой угол открытия.", MessageType.Warning);
        if (type == BlockModel.DoorLock.Key && string.IsNullOrWhiteSpace(key))
            EditorGUILayout.HelpBox("Укажите идентификатор ключа.", MessageType.Warning);
        if (model.blocks.Count == 0) EditorGUILayout.HelpBox("Добавьте блоки створки на вкладке «Модель».", MessageType.Info);
        else if (model.door != null && model.door.Valid) DoorPreview(model.door);
        GUILayout.EndScrollView();
    }

    void BeginDoorPick(bool forLock)
    {
        furniturePicking = !furniturePicking || pickingLock != forLock;
        pickingLock = forLock;
        ResetFurniturePreview();
    }

    void DoorPreview(BlockModel.DoorDefinition d)
    {
        if (GUILayout.Toggle(furniturePreview, "Проверить ход", "Button") != furniturePreview)
        {
            bool enable = !furniturePreview;
            ResetFurniturePreview();
            furniturePreview = enable;
            furniturePicking = false;
            previewLocked = d.lockType != BlockModel.DoorLock.None && d.startLocked;
        }
        if (!furniturePreview) return;
        GUILayout.Label($"Угол {doorPreviewAngle:F1}°   ·   {d.MinAngle:F0}° … {d.MaxAngle:F0}°", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(previewLocked))
        {
            EditorGUI.BeginChangeCheck();
            doorPreviewAngle = EditorGUILayout.Slider("Положение", doorPreviewAngle, d.MinAngle, d.MaxAngle);
            if (EditorGUI.EndChangeCheck()) { doorPreviewSpeed = 0; furniturePlaying = false; }
            GUILayout.BeginHorizontal();
            float impulse = d.buttonSpeed > 0 ? d.buttonSpeed : 100;
            if (GUILayout.Button("Толчок −")) { doorPreviewSpeed = -impulse; furniturePlaying = true; }
            if (GUILayout.Button("Толчок +")) { doorPreviewSpeed = impulse; furniturePlaying = true; }
            GUILayout.EndHorizontal();
        }
        GUILayout.BeginHorizontal();
        if (d.lockType != BlockModel.DoorLock.None)
            using (new EditorGUI.DisabledScope(!BlockModel.DoorDefinition.CanLock(doorPreviewAngle, doorPreviewSpeed)))
                if (GUILayout.Button(previewLocked ? "Отпереть" : "Запереть"))
                {
                    previewLocked = !previewLocked;
                    doorPreviewAngle = doorPreviewSpeed = 0;
                    furniturePlaying = false;
                }
        if (GUILayout.Button("Сброс"))
        {
            doorPreviewAngle = doorPreviewSpeed = 0;
            furniturePlaying = false;
            previewLocked = d.lockType != BlockModel.DoorLock.None && d.startLocked;
        }
        GUILayout.EndHorizontal();
        GUILayout.Label("Проба без препятствий. В игре идите в створку или нажмите U рядом. K управляет замком.", EditorStyles.wordWrappedMiniLabel);
    }

    void ClothControls()
    {
        const BlockModel.FurnitureKind kind = BlockModel.FurnitureKind.Cloth;
        if (!EnableMechanism(kind)) return;
        furnitureScroll = GUILayout.BeginScrollView(furnitureScroll);
        var old = model.cloth ?? new BlockModel.ClothDefinition();
        EditorGUI.BeginChangeCheck();
        bool generate = model.blocks.Count == 0;
        Vector3 corner = generate ? EditorGUILayout.Vector3Field("Верхний угол", old.corner) : old.corner;
        var u = DirectionField("Направление ширины", old.widthAxis);
        var v = DirectionField("Направление высоты", old.downAxis);
        float width = old.width, height = old.height;
        if (generate)
        {
            width = Mathf.Max(.01f,EditorGUILayout.FloatField("Ширина", width));
            height = Mathf.Max(.01f,EditorGUILayout.FloatField("Высота", height));
        }
        var pins = (BlockModel.ClothPins)EditorGUILayout.Popup("Крепления", (int)old.pins,
            new[] { "Верхний край", "Углы", "Выбранные кубы" });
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
                pins = pins, iterations = iterations,
                windScale = wind, materialId = materialId
            };
            EditorUtility.SetDirty(model);
            ReleaseFurniturePreview();
        }
        if (generate && model.library && model.cloth != null && model.cloth.ValidAxes)
        {
            var fabric = model.library.materials.Find(m => m.id == materialId);
            if (fabric != null)
            {
                int d = model.cloth.Divisions(fabric);
                GUILayout.Label($"Куб 1/{d} клетки. После создания редактируйте блоки на вкладке «Модель».", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button("Создать кубы из размеров"))
                {
                    var cubes = model.cloth.Generate(fabric);
                    if (cubes == null) ShowNotification(new GUIContent("Проверьте материал и лимит 8192 кубов"));
                    else
                    {
                        RecordModel("Создать кубы ткани");
                        model.blocks.AddRange(cubes);
                        brush = d;
                        this.materialId = materialId;
                        EditorUtility.SetDirty(model);
                        ResetFurniturePreview();
                        Frame();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }
        else if (!generate)
        {
            GUILayout.Label($"Кубов в модели — {model.blocks.Count}. Размер и материал задаёт каждый блок. Выбранный материал ткани можно заменить при установке.", EditorStyles.wordWrappedMiniLabel);
            if (pins == BlockModel.ClothPins.Selected) FurniturePickButton();
            else furniturePicking = false;
        }
        string error = ClothError();
        bool valid = error == null;
        if (!valid)
        {
            furniturePreview = false;
            EditorGUILayout.HelpBox(error,MessageType.Warning);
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

    string ClothError()
    {
        var c = model.cloth;
        if (c == null || !c.ValidAxes) return "Направления должны быть перпендикулярны.";
        if (!model.library) return "Выберите библиотеку материалов.";
        if (model.blocks.Count == 0)
        {
            var m = model.library.materials.Find(mat => mat.id == c.materialId);
            if (m == null || m.kind != MatKind.Cloth) return "Выберите материал ткани.";
            int d = c.Divisions(m);
            if ((long)Mathf.Max(1,Mathf.RoundToInt(c.width*d))*Mathf.Max(1,Mathf.RoundToInt(c.height*d)) >
                BlockModel.ClothDefinition.Limit) return "Уменьшите размеры до 8192 кубов.";
        }
        if (model.blocks.Count > BlockModel.ClothDefinition.Limit) return "Допускается до 8192 кубов.";
        if (model.blocks.Exists(b => b.IsWedge)) return "Замените клинья кубами.";
        if (model.blocks.Exists(b => b.materialId <= 0 || b.materialId >= model.library.materials.Count))
            return "Проверьте материалы блоков.";
        if (c.pins == BlockModel.ClothPins.Selected && !model.blocks.Exists(b => b.clothPin))
            return "Создайте кубы и отметьте хотя бы одно крепление.";
        return null;
    }

    void StandControls()
    {
        if (model.furnitureKind == BlockModel.FurnitureKind.None) return;
        bool door = model.furnitureKind == BlockModel.FurnitureKind.Door;
        GUILayout.Label(door ? "Дверь · H поставить · U открыть · K замок" : "Ткань на стене · J", EditorStyles.boldLabel);
        bool valid = door ? model.blocks.Count > 0 && model.door != null && model.door.Valid
                          : ClothError() == null;
        if (!valid) EditorGUILayout.HelpBox(door ? "Проверьте блоки, угол петли и ключ." : ClothError(), MessageType.Warning);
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
            furniturePicking ? "Отмена выбора" : "Изменить крепление куба", "Button");
        if (furniturePicking) { furniturePreview = false; furniturePlaying = false; }
        GUILayout.Label("Щелчок по кубу ставит или снимает крепление.", EditorStyles.wordWrappedMiniLabel);
    }

    void PickFurniturePoint(BlockModel.Block block, Vector3 contact)
    {
        Undo.RecordObject(model, "Точка крепления");
        var b = block.Box;
        if (model.furnitureKind == BlockModel.FurnitureKind.Door && pickingLock)
        {
            model.door.customLock = true;
            model.door.lockPoint = b.center;
        }
        else if (model.furnitureKind == BlockModel.FurnitureKind.Door)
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
            int index = model.blocks.IndexOf(block);
            if (index >= 0)
            {
                block.clothPin = !block.clothPin;
                model.blocks[index] = block;
            }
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
        return Matrix4x4.TRS(d.pivot, Quaternion.AngleAxis(doorPreviewAngle, BlockModel.Axis(d.axis)),
            Vector3.one) * Matrix4x4.Translate(-d.pivot);
    }

    void ResetFurniturePreview()
    {
        furniturePreview = furniturePlaying = false;
        doorPreviewAngle = doorPreviewSpeed = 0f;
        ReleaseFurniturePreview();
    }

    void ReleaseFurniturePreview()
    {
        if (furnitureMesh) DestroyImmediate(furnitureMesh);
        furnitureMesh = null; furnitureSim = null;
        furnitureTime = furnitureAccumulator = 0;
    }

    void EnsureFurnitureCloth()
    {
        if (furnitureSim != null || !model || model.cloth == null || !model.cloth.ValidAxes) return;
        var c = model.cloth;
        furnitureSim = ClothSimulation.Create(c,model.blocks,model.library,null,1,Quaternion.identity,Vector3.zero);
        if (furnitureSim == null) return;
        furnitureMesh = new Mesh { name = "Предпросмотр ткани", hideFlags = HideFlags.HideAndDontSave };
        furnitureMesh.MarkDynamic();
        UpdateFurnitureMesh();
    }

    void UpdateFurnitureMesh()
    {
        if (furnitureMesh && furnitureSim != null)
            furnitureSurface.Build(furnitureMesh, furnitureSim, Vector3.zero);
    }

    void FurnitureUpdate()
    {
        if (!ActiveMechanism || !furniturePreview || !furniturePlaying) { furnitureTime = 0; return; }
        double now = EditorApplication.timeSinceStartup;
        if (furnitureTime == 0) furnitureTime = now;
        furnitureAccumulator += System.Math.Min(.067, now - furnitureTime);
        furnitureTime = now;
        if (studio == 6)
        {
            var d = model.door;
            const float dt = 1f / 120;
            while (furnitureAccumulator >= dt)
            {
                doorPreviewSpeed -= dt * (d.closer * d.closer * doorPreviewAngle + (d.damping + 2 * d.closer) * doorPreviewSpeed);
                doorPreviewAngle = Mathf.Clamp(doorPreviewAngle + dt * doorPreviewSpeed, d.MinAngle, d.MaxAngle);
                if (doorPreviewAngle <= d.MinAngle || doorPreviewAngle >= d.MaxAngle) doorPreviewSpeed = 0;
                furnitureAccumulator -= dt;
            }
            if (Mathf.Abs(doorPreviewSpeed) < .05f && (d.closer == 0 || Mathf.Abs(doorPreviewAngle) < .1f))
            {
                furniturePlaying = false;
                doorPreviewSpeed = 0;
            }
            Repaint();
            return;
        }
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
        for (int i=0; i<furnitureSurface.Materials.Count; i++)
        {
            props.SetColor("_Color",furnitureSurface.Materials[i].color);
            preview.DrawMesh(furnitureMesh, Matrix4x4.identity, solid, i, props);
        }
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
            var bounds = FurnitureBounds();
            Vector3 axis = BlockModel.Axis(d.axis) * Mathf.Max(1f, bounds.extents.magnitude);
            Handles.color = Color.yellow;
            Handles.DrawAAPolyLine(2f, Project(d.pivot-axis), Project(d.pivot+axis));
            Handles.DrawSolidDisc(Project(d.Mount(bounds, d.lowerHinge)), Vector3.forward, 5);
            Handles.DrawSolidDisc(Project(d.Mount(bounds, d.upperHinge)), Vector3.forward, 5);
            if (d.lockType != BlockModel.DoorLock.None)
            {
                Handles.color = (furniturePreview ? previewLocked : d.startLocked) ? Color.red : Color.cyan;
                Handles.DrawSolidDisc(Project(FurniturePose().MultiplyPoint3x4(d.LockPosition(bounds))), Vector3.forward, 6);
            }
        }
        else if (model.furnitureKind == BlockModel.FurnitureKind.Cloth && model.cloth != null && model.cloth.ValidAxes)
        {
            var c = model.cloth;
            Handles.color = Color.cyan;
            if (model.blocks.Count > 0)
            {
                if (c.pins == BlockModel.ClothPins.Selected)
                    foreach (var b in model.blocks)
                        if (b.clothPin) Handles.DrawSolidDisc(Project(b.Box.center),Vector3.forward,5);
            }
            else Handles.DrawAAPolyLine(2f, Project(c.Point(0,0)), Project(c.Point(1,0)), Project(c.Point(1,1)),
                Project(c.Point(0,1)), Project(c.Point(0,0)));
        }
        Handles.color = previous;
        Handles.EndGUI();
        GUI.EndGroup();
    }
}
