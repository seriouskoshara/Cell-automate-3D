using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    string poseTitle = "Поза 1";
    int poseIndex;
    bool showLimits;
    BlockModel.SavedPose clipboardPose;

    void RecordModel(string action)
    {
        Undo.RegisterCompleteObjectUndo(model, action);
        EditorUtility.SetDirty(model);
    }

    void JointControls(BlockModel.Part part, bool editLimits)
    {
        if (editLimits && (showLimits = EditorGUILayout.Foldout(showLimits, "Пределы и парная деталь", true)))
        {
            GUILayout.Label("Ось       Минимум, °           Максимум, °", EditorStyles.miniLabel);
            var low = part.lower;
            var high = part.upper;
            for (int i = 0; i < 3; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("XYZ"[i].ToString(), GUILayout.Width(18));
                low[i] = Mathf.Clamp(EditorGUILayout.DelayedFloatField(low[i]), -180, 0);
                high[i] = Mathf.Clamp(EditorGUILayout.DelayedFloatField(high[i]), 0, 180);
                GUILayout.EndHorizontal();
            }
            var ids = new List<int> { 0 };
            var names = new List<string> { "Нет" };
            foreach (var other in model.parts)
                if (other != part) { ids.Add(other.id); names.Add(other.name + " #" + other.id); }
            int pair = ids[EditorGUILayout.Popup("Пара", Mathf.Max(0, ids.IndexOf(part.mirrorId)), names.ToArray())];
            if (pair != part.mirrorId || low != part.lower || high != part.upper)
            {
                RecordModel("Ограничения сустава");
                part.lower = low;
                part.upper = high;
                if (pair != part.mirrorId)
                {
                    foreach (var p in model.parts)
                        if (p.mirrorId == part.id || (pair != 0 && p.mirrorId == pair)) p.mirrorId = 0;
                    part.mirrorId = pair;
                    if (pair != 0) model.GetPart(pair).mirrorId = part.id;
                }
            }
        }
        angles.TryGetValue(part.id, out var value);
        value = part.Limit(value);
        using (new EditorGUI.DisabledScope(pickingPivot))
        {
            for (int i = 0; i < 3; i++)
            {
                GUILayout.BeginHorizontal();
                var rect = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18));
                EditorGUI.DrawRect(new Rect(rect.x, rect.y + 16, 14, 2), AxisColors[i]);
                GUI.Label(rect, "XYZ"[i].ToString());
                if (part.lower[i] == part.upper[i]) GUILayout.Label("Заблокировано");
                else value[i] = EditorGUILayout.Slider(value[i], part.lower[i], part.upper[i]);
                if (GUILayout.Button("0°", GUILayout.Width(35))) value[i] = 0;
                GUILayout.EndHorizontal();
            }
        }
        angles[part.id] = value;
    }

    void PoseControls()
    {
        GUILayout.BeginVertical(EditorStyles.helpBox);
        GUILayout.Label("Позы всей модели", EditorStyles.boldLabel);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Сбросить")) angles.Clear();
        if (GUILayout.Button("Отразить X")) model.Restore(model.Capture("", angles), angles, true);
        GUILayout.EndHorizontal();
        if (model.savedPoses.Count > 0)
        {
            poseIndex = EditorGUILayout.Popup(Mathf.Clamp(poseIndex, 0, model.savedPoses.Count-1),
                model.savedPoses.ConvertAll(p => p.name).ToArray());
            var selected = model.savedPoses[poseIndex];
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Загрузить")) model.Restore(selected, angles);
            if (GUILayout.Button("Обновить"))
            {
                RecordModel("Обновление позы");
                model.savedPoses[poseIndex] = model.Capture(selected.name, angles);
            }
            if (GUILayout.Button("Удалить"))
            {
                RecordModel("Удаление позы");
                model.savedPoses.RemoveAt(poseIndex);
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
        }
        poseTitle = EditorGUILayout.TextField(poseTitle);
        using (new EditorGUI.DisabledScope(model.parts.Count == 0 || string.IsNullOrWhiteSpace(poseTitle) ||
            model.savedPoses.Exists(p => p.name == poseTitle.Trim())))
            if (GUILayout.Button("Сохранить позу"))
            {
                RecordModel("Создание позы");
                poseIndex = model.savedPoses.Count;
                model.savedPoses.Add(model.Capture(poseTitle.Trim(), angles));
                poseTitle = "Поза " + (poseIndex + 2);
            }
        GUILayout.EndVertical();
    }
}
