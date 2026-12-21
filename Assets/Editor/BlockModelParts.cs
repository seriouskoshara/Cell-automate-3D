using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    int activePart;
    bool pickingPivot;
    Vector2 partScroll;
    readonly Dictionary<int, Vector3> angles = new Dictionary<int, Vector3>();
    readonly Dictionary<int, Matrix4x4> poses = new Dictionary<int, Matrix4x4>();

    void CreatePart()
    {
        Undo.RegisterCompleteObjectUndo(model, "Новая деталь");
        var bounds = model.blocks[System.Linq.Enumerable.First(selection)].Box;
        foreach (int i in selection) bounds.Encapsulate(model.blocks[i].Box);
        int id = model.AllocatePartId();
        model.parts.Add(new BlockModel.Part { id = id, name = "Деталь " + id, pivot = bounds.center });
        model.AssignPart(selection, id);
        hiddenParts.Remove(id);
        if (soloPart >= 0) soloPart = id;
        EditorUtility.SetDirty(model);
        activePart = id;
        angles.Remove(id);
        ClearSelection();
        studio = 1;
        tool = 4;
        GUIUtility.ExitGUI();
    }

    void AssignmentMenu()
    {
        var menu = new GenericMenu();
        void Item(int id, string label)
        {
            menu.AddItem(new GUIContent(label), false, () =>
            {
                Undo.RegisterCompleteObjectUndo(model, "Назначение детали");
                model.AssignPart(selection, id);
                hiddenParts.Remove(id);
                if (soloPart >= 0) soloPart = id;
                activePart = id;
                EditorUtility.SetDirty(model);
                Repaint();
            });
        }
        Item(0, "Основа");
        foreach (var p in model.parts) Item(p.id, p.name + " #" + p.id);
        menu.ShowAsContext();
    }

    void PartControls()
    {
        if (model.GetPart(activePart) == null) activePart = 0;
        if (activePart == 0) pickingPivot = false;
        partScroll = GUILayout.BeginScrollView(partScroll);
        GUILayout.Label("Иерархия", EditorStyles.boldLabel);
        DrawPartTree(0, "Основа", 0);
        GUILayout.Space(8);
        PoseControls();
        var part = model.GetPart(activePart);
        if (part != null)
        {
            EditorGUI.BeginChangeCheck();
            GUILayout.Label("Свойства детали", EditorStyles.boldLabel);
            string title = EditorGUILayout.DelayedTextField("Название", part.name);
            var ids = new List<int> { 0 };
            var labels = new List<string> { "Основа" };
            foreach (var candidate in model.parts)
                if (model.CanParent(activePart, candidate.id))
                {
                    ids.Add(candidate.id);
                    labels.Add(candidate.name + " #" + candidate.id);
                }
            EditorGUIUtility.labelWidth = 75;
            int parent = EditorGUILayout.Popup("Родитель", Mathf.Max(0, ids.IndexOf(part.parentId)), labels.ToArray());
            GUILayout.Label("Центр вращения в клетках мира");
            Vector3 center = EditorGUILayout.Vector3Field(GUIContent.none, part.pivot);

            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(model, "Настройка детали");
                if (!string.IsNullOrWhiteSpace(title)) part.name = title.Trim();
                part.pivot = center;

                part.parentId = ids[parent];
                EditorUtility.SetDirty(model);
            }
            GUILayout.Label("Проверка сустава", EditorStyles.boldLabel);
            pickingPivot = GUILayout.Toggle(pickingPivot, pickingPivot ?
                "Отмена выбора грани" : "Указать центр на грани", "Button");
            if (pickingPivot) placingPoint = false;
            JointControls(part, true);
            EditorGUIUtility.labelWidth = 142;
            if (GUILayout.Button("Разобрать без удаления блоков"))
            {
                Undo.RegisterCompleteObjectUndo(model, "Разобрать деталь");
                hiddenParts.Remove(activePart);
                if (soloPart == activePart) soloPart = part.parentId;
                model.DissolvePart(activePart);
                angles.Remove(activePart);
                activePart = part.parentId;
                EditorUtility.SetDirty(model);
                GUIUtility.ExitGUI();
            }
        }
        AttachmentControls();
        if (GUILayout.Button("Выделить блоки в редакторе"))
        {
            ClearSelection();
            for (int i = 0; i < model.blocks.Count; i++)
                if (model.blocks[i].partId == activePart && Visible(model.blocks[i])) selection.Add(i);
            studio = 0;
            tool = 3;
            GUIUtility.ExitGUI();
        }


        if (model.parts.Count == 0)
            GUILayout.Label("В режиме «Выбор» выделите блоки и нажмите «Создать деталь».", EditorStyles.wordWrappedLabel);
        GUILayout.EndScrollView();
    }

    void DrawPartTree(int id, string label, int depth)
    {
        if (depth > model.parts.Count) return;
        GUILayout.BeginHorizontal();
        GUILayout.Space(10 * depth);
        if (GUILayout.Toggle(activePart == id, label, "Button") && activePart != id)
        {
            GUI.FocusControl(null);
            pickingPivot = false;
            activePart = id;
        }
        PartVisibilityButtons(id);
        GUILayout.EndHorizontal();
        foreach (var child in model.parts)
            if (child.parentId == id) DrawPartTree(child.id, child.name + " #" + child.id, depth + 1);
    }

    void UpdatePoses()
    {
        poses.Clear();
        if (studio == 5 && model.rig != null) { PreviewRig(); return; }
        foreach (var part in model.parts)
            poses[part.id] = pickingPivot ? Matrix4x4.identity : model.JointPose(part.id, angles);
    }

    void PickPivot(int hit, int axis, Vector3 contact)
    {
        var part = model.GetPart(activePart);
        if (!pickingPivot || part == null || hit < 0) return;
        var center = model.blocks[hit].FaceCenter(axis, contact);
        Undo.RecordObject(model, "Точка вращения");
        part.pivot = center;
        EditorUtility.SetDirty(model);
        pickingPivot = false;
        Event.current.Use();
        Repaint();
    }

    void DrawPivot(Rect rect, Camera cam, float unit)
    {
        var part = model.GetPart(activePart);
        if (part == null) return;
        Vector3 delta = poses[activePart].MultiplyPoint3x4(part.pivot) - pivot;
        Vector2 point = rect.center + new Vector2(Vector3.Dot(delta, cam.transform.right),
            -Vector3.Dot(delta, cam.transform.up)) / unit;
        if (!rect.Contains(point)) return;
        EditorGUI.DrawRect(new Rect(point.x - 8, point.y - 1, 17, 3), Color.yellow);
        EditorGUI.DrawRect(new Rect(point.x - 1, point.y - 8, 3, 17), Color.yellow);
    }
}







