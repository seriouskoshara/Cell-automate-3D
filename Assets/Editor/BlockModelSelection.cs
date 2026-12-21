using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    readonly HashSet<int> selection = new HashSet<int>();
    readonly List<BlockModel.Block> groupPreview = new List<BlockModel.Block>();
    Vector3Int shiftSteps, turns;
    bool duplicate, groupValid, draggingSelection;
    Vector2 dragOrigin, selectionScroll;
    int startHit;

    bool Transforming => duplicate || shiftSteps != Vector3Int.zero || turns != Vector3Int.zero;

    void ResetTransform()
    {
        shiftSteps = turns = Vector3Int.zero;
        duplicate = groupValid = false;
        groupPreview.Clear();
        Repaint();
    }

    void ClearSelection()
    {
        anchor = null;
        draggingSelection = false;
        selection.Clear();
        ResetTransform();
    }

    void SelectionControls()
    {
        var e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Delete &&
            !EditorGUIUtility.editingTextField && !draggingSelection && !Transforming && selection.Count > 0)
        {
            DeleteSelection();
            e.Use();
        }
        selectionScroll = GUILayout.BeginScrollView(selectionScroll);
        GUILayout.Label($"Выбрано {selection.Count} из {model.blocks.Count}", EditorStyles.boldLabel);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Все"))
        {
            ClearSelection();
            for (int i = 0; i < model.blocks.Count; i++) if (Visible(model.blocks[i])) selection.Add(i);
        }
        if (GUILayout.Button("Снять")) ClearSelection();
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Показать всю модель")) Frame();
        using (new EditorGUI.DisabledScope(selection.Count == 0 || Transforming))
        {
            if (GUILayout.Button("Создать деталь")) CreatePart();
            if (model.parts.Count > 0 && GUILayout.Button("Перенести в деталь…")) AssignmentMenu();
        }
        using (new EditorGUI.DisabledScope(selection.Count == 0 || Transforming))
            if (GUILayout.Button("Удалить выделенное  (Del)")) DeleteSelection();
        using (new EditorGUI.DisabledScope(selection.Count == 0))
        {
            duplicate = EditorGUILayout.Toggle("Создать копию", duplicate);
            if (autoGrid) brush = Mathf.Max(1, EditorGUILayout.DelayedIntField("Шаг по кисти  1 /", brush));
            else manualGrid = Mathf.Max(1, EditorGUILayout.DelayedIntField("Шаг сетки  1 /", manualGrid));
            GUILayout.Label("Сдвиг в шагах сетки", EditorStyles.boldLabel);
            for (int i = 0; i < 3; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("XYZ"[i].ToString(), GUILayout.Width(18));
                if (GUILayout.Button("−", GUILayout.Width(36))) shiftSteps[i]--;
                shiftSteps[i] = EditorGUILayout.IntField(shiftSteps[i]);
                if (GUILayout.Button("+", GUILayout.Width(36))) shiftSteps[i]++;
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Поворот вокруг центра группы", EditorStyles.boldLabel);
            for (int i = 0; i < 3; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("XYZ"[i] + "  " + turns[i] * 90 + "°", GUILayout.Width(65));
                if (GUILayout.Button("−90°")) turns[i] = (turns[i] - 1) % 4;
                if (GUILayout.Button("+90°")) turns[i] = (turns[i] + 1) % 4;
                GUILayout.EndHorizontal();
            }
            if (Event.current.type == EventType.Repaint || Event.current.type == EventType.MouseUp)
                groupValid = Transforming && model.PreviewGroup(selection, (Vector3)shiftSteps / Grid,
                    turns, duplicate, groupPreview) && groupPreview.TrueForAll(Visible);
            GUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!groupValid))
                if (GUILayout.Button("Применить")) ApplyGroup();
            if (GUILayout.Button("Сбросить")) ResetTransform();
            GUILayout.EndHorizontal();
            GUILayout.Label(Transforming && !groupValid ? "Пересечение или выход из слоя" : "", EditorStyles.boldLabel);
        }
        GUILayout.EndScrollView();
    }

    void DeleteSelection()
    {
        Undo.RegisterCompleteObjectUndo(model, "Удаление выделения");
        int index = 0;
        model.blocks.RemoveAll(_ => selection.Contains(index++));
        EditorUtility.SetDirty(model);
        ClearSelection();
    }

    void ApplyGroup()
    {
        if (!model.PreviewGroup(selection, (Vector3)shiftSteps / Grid, turns, duplicate, groupPreview) || !groupPreview.TrueForAll(Visible)) return;
        Undo.RecordObject(model, duplicate ? "Копирование блоков" : "Преобразование блоков");
        if (duplicate)
        {
            int first = model.blocks.Count;
            model.blocks.AddRange(groupPreview);
            selection.Clear();
            for (int i = first; i < model.blocks.Count; i++) if (Visible(model.blocks[i])) selection.Add(i);
        }
        else
        {
            int index = 0;
            foreach (int i in selection) model.blocks[i] = groupPreview[index++];
        }
        EditorUtility.SetDirty(model);
        ResetTransform();
    }

    Rect SelectionRect(Vector2 end)
    {
        Vector2 a = Vector2.Min(dragOrigin, end), b = Vector2.Max(dragOrigin, end);
        return new Rect(a, b - a);
    }

    bool SelectInView(Rect rect, Vector3 target, Camera cam, float unit, int hit)
    {
        var e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            if (draggingSelection) draggingSelection = false;
            else if (Transforming) ResetTransform();
            else ClearSelection();
        }
        else if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
        {
            GUI.FocusControl(null);
            if (Transforming)
            {
                ShowNotification(new GUIContent("Примените изменения или нажмите Esc"));
                return true;
            }
            dragOrigin = e.mousePosition;
            startHit = hit;
            draggingSelection = true;
        }
        else if (draggingSelection && e.type == EventType.MouseUp && e.button == 0)
        {
            draggingSelection = false;
            if (!e.shift && !e.control) selection.Clear();
            Rect area = SelectionRect(e.mousePosition);
            bool single = area.size.sqrMagnitude < 16;
            for (int i = 0; i < model.blocks.Count; i++)
            {
                if (!Visible(model.blocks[i])) continue;
                if (single)
                {
                    if (i != startHit) continue;
                }
                else
                {
                    var delta = model.blocks[i].Centroid - target;
                    var screen = e.mousePosition + new Vector2(Vector3.Dot(delta, cam.transform.right),
                        -Vector3.Dot(delta, cam.transform.up)) / unit;
                    if (!area.Contains(screen)) continue;
                }
                if (e.control) selection.Remove(i);
                else selection.Add(i);
            }
        }
        else if (!draggingSelection || e.type != EventType.MouseDrag) return false;
        e.Use();
        Repaint();
        return true;
    }
}


