using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    WorldController sceneWorld;
    Vector2 gameScroll;
    Vector3 sceneCells;
    float sceneCellSize = .25f, playerWidth = 5;
    int startIndex;
    bool useCenter = true;

    void ExampleAsset()
    {
        string path = EditorUtility.SaveFilePanelInProject("Сохранить пример", "Механик", "asset", "");
        if (string.IsNullOrEmpty(path)) return;
        var source = BlockModelExample.Create(AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
        AssetDatabase.CreateAsset(source, AssetDatabase.GenerateUniqueAssetPath(path));
        AssetDatabase.AddObjectToAsset(source.attachments[0].mounted, source);
        EditorUtility.SetDirty(source);
        AssetDatabase.SaveAssetIfDirty(source);
        model = source;
        studio = 5;
        tool = 4;
        clipIndex = 0;
        playing = pickingPivot = placingPoint = false;
        guestModel = null;
        point = null;
        activePart = 0;
        angles.Clear();
        ResetVisibility();
        Frame();
        GUIUtility.ExitGUI();
    }

    void SceneControls()
    {
        gameScroll = GUILayout.BeginScrollView(gameScroll);
        if (!sceneWorld) sceneWorld = FindAnyObjectByType<WorldController>();
        sceneWorld = (WorldController)EditorGUILayout.ObjectField("Мир", sceneWorld, typeof(WorldController), true);
        GUILayout.Label("Наполнение дома", EditorStyles.boldLabel);
        var role = (BlockModel.HouseRole)EditorGUILayout.EnumPopup("Роль", model.houseRole);
        int variant = Mathf.Max(0, EditorGUILayout.IntField("Номер варианта", model.houseVariant));
        if (role != model.houseRole || variant != model.houseVariant)
        {
            RecordModel("Назначение предмета в доме");
            model.houseRole = role;
            model.houseVariant = variant;
        }
        if (role != BlockModel.HouseRole.None)
        {
            GUILayout.Label(HouseFurniture.Hint(role), EditorStyles.wordWrappedLabel);
            if (sceneWorld && !Application.isPlaying && EditorUtility.IsPersistent(model) &&
                System.Array.IndexOf(sceneWorld.houseModels, model) < 0 && GUILayout.Button("Добавить в каталог домов"))
            {
                Undo.RecordObject(sceneWorld, "Добавить вариант предмета");
                ArrayUtility.Add(ref sceneWorld.houseModels, model);
                EditorUtility.SetDirty(sceneWorld);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(sceneWorld.gameObject.scene);
            }
        }
        StandControls();
        if (sceneWorld) sceneCellSize = sceneWorld.voxelSize;
        using (new EditorGUI.DisabledScope(sceneWorld))
            sceneCellSize = Mathf.Max(.0001f,EditorGUILayout.FloatField("Размер клетки", sceneCellSize));
        var bounds = BlockModelActor.ModelBounds(model);
        GUILayout.Label($"Размер в клетках   {bounds.size.x:0.##} × {bounds.size.y:0.##} × {bounds.size.z:0.##}");
        GUILayout.Space(6);
        GUILayout.Label("Персонаж игрока", EditorStyles.boldLabel);
        playerWidth = EditorGUILayout.Slider("Диаметр, клеток", playerWidth, 4, 6);
        GUILayout.Label("Рост 12 клеток. Центр нижней грани модели совмещается со стопами.", EditorStyles.wordWrappedLabel);
        if (model.motions.Count > 0)
        {
            var names = model.motions.ConvertAll(c => c.name);
            names.Insert(0,"Нет");
            string Choose(string label, string current)
            {
                int i = Mathf.Max(0,names.IndexOf(current));
                int choice = EditorGUILayout.Popup(label,i,names.ToArray());
                return choice == i ? current : choice == 0 ? "" : names[choice];
            }
            string idle = Choose("Покой",model.idleClip);
            string walk = Choose("Ходьба",model.walkClip);
            string jump = Choose("Прыжок",model.jumpClip);
            string shot = Choose("Выстрел",model.shotClip);
            string reload = Choose("Перезарядка",model.reloadClip);
            if (idle != model.idleClip || walk != model.walkClip || jump != model.jumpClip || shot != model.shotClip || reload != model.reloadClip)
            {
                RecordModel("Клипы игрока");
                model.idleClip = idle; model.walkClip = walk; model.jumpClip = jump; model.shotClip = shot;
                model.reloadClip = reload;
            }
            if (model.motions.Exists(c => c.name == shot && c.loop))
                EditorGUILayout.HelpBox("Снимите «Цикл» у выстрела. Зацикленный выстрел не запускается.",MessageType.Warning);
            if (model.motions.Exists(c => c.name == reload && c.loop))
                EditorGUILayout.HelpBox("Для перезарядки нужен клип без цикла.",MessageType.Warning);
        }
        using (new EditorGUI.DisabledScope(Application.isPlaying))
        {
            if (!sceneWorld) GUILayout.Label("Нужен WorldController в открытой сцене.", EditorStyles.wordWrappedLabel);
            else
            {
                GUILayout.Label("Сейчас: " + (!sceneWorld.useBlockPlayer ? "Капсула" :
                    sceneWorld.playerModel ? sceneWorld.playerModel.name : "Демонстрационный механик"));
                using (new EditorGUI.DisabledScope(model.blocks.Count == 0))
                    if (GUILayout.Button("Назначить игроку", GUILayout.Height(26))) AssignPlayer(true);
                if (GUILayout.Button("Вернуть капсулу")) AssignPlayer(false);
            }
            GUILayout.Space(10);
            GUILayout.Label("Отдельный объект сцены", EditorStyles.boldLabel);
            useCenter = EditorGUILayout.Toggle("Центр вида Scene",useCenter);
            if (!useCenter) sceneCells = EditorGUILayout.Vector3Field("Координаты в клетках",sceneCells);
            var choices = model.motions.ConvertAll(c => c.name);
            choices.Insert(0,"Без анимации");
            startIndex = EditorGUILayout.Popup("При запуске", Mathf.Clamp(startIndex,0,choices.Count-1),choices.ToArray());
            using (new EditorGUI.DisabledScope(model.blocks.Count == 0))
                if (GUILayout.Button("Добавить в сцену", GUILayout.Height(26)))
                {
                    Vector3 pos = useCenter && SceneView.lastActiveSceneView ?
                        SceneView.lastActiveSceneView.pivot : sceneCells * sceneCellSize;
                    var go = new GameObject(model.name);
                    go.transform.position = pos;
                    var actor = go.AddComponent<BlockModelActor>();
                    actor.model = model;
                    actor.cellSize = sceneCellSize;
                    actor.startClip = startIndex == 0 ? "" : choices[startIndex];
                    Undo.RegisterCreatedObjectUndo(go, "Новый объект модели");
                    actor.Rebuild();
                    Selection.activeGameObject = go;
                    SceneView.RepaintAll();
                }
        }
        if (GUILayout.Button("Обновить модели в сцене"))
        {
            foreach (var actor in FindObjectsByType<BlockModelActor>(FindObjectsInactive.Exclude))
                actor.Rebuild();
            SceneView.RepaintAll();
        }
        if (GUILayout.Button("Создать пример с анимациями")) ExampleAsset();
        GUILayout.EndScrollView();
    }

    void AssignPlayer(bool enabledModel)
    {
        Undo.RecordObject(sceneWorld, "Вид игрока");
        sceneWorld.playerEnabled = true;
        sceneWorld.useBlockPlayer = enabledModel;
        if (enabledModel)
        {
            sceneWorld.playerModel = model;
            sceneWorld.playerDiameterCells = playerWidth;
        }
        PrefabUtility.RecordPrefabInstancePropertyModifications(sceneWorld);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(sceneWorld.gameObject.scene);
        ShowNotification(new GUIContent("Сохраните сцену и запустите Play"));
    }
}
