using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    readonly HashSet<int> hiddenParts = new HashSet<int>();
    int soloPart = -1;
    int cutMode;
    bool fillMode;
    readonly HashSet<int> region = new HashSet<int>();

    bool PartVisible(int id) => soloPart >= 0 ? soloPart == id : !hiddenParts.Contains(id);

    bool Visible(BlockModel.Block b)
    {
        if (!PartVisible(b.partId)) return false;
        if (cutMode == 0) return true;
        float start = b.min[planeAxis] - Layers[planeAxis];
        float eps = Mathf.Min(b.Size, 1f / Grid) * .0001f;
        if (cutMode == 1) return start < 1f / Grid - eps && start + b.Size > eps;
        return cutMode == 2 ? start < 1f / Grid - eps : start + b.Size > eps;
    }

    void ResetVisibility()
    {
        hiddenParts.Clear();
        soloPart = -1;
        cutMode = 0;
        ClearSelection();
    }

    void VisibilityControls()
    {
        if (model.attachments.Exists(p => p.mounted != null))
            using (new EditorGUI.DisabledScope(cutMode != 0))
                showAssembly = GUILayout.Toggle(showAssembly, cutMode == 0 ? "Показывать сборку (только просмотр)" : "Сборка скрыта в сечении");
        bool filtered = cutMode != 0 || hiddenParts.Count > 0 || soloPart >= 0;
        GUILayout.BeginHorizontal();
        int mode = EditorGUILayout.Popup(cutMode, new[] { "Без сечения", "Один слой", "До слоя", "От слоя" });
        using (new EditorGUI.DisabledScope(!filtered))
            if (GUILayout.Button("Показать всё", GUILayout.Width(108)))
            {
                ResetVisibility();
                mode = 0;
            }
        GUILayout.EndHorizontal();
        if (mode != cutMode) { cutMode = mode; ClearSelection(); }
        if (cutMode != 0)
        {
            GUILayout.BeginHorizontal();
            int axis = EditorGUILayout.Popup(planeAxis, PlaneNames, GUILayout.Width(55));
            if (axis != planeAxis) { SelectPlane(axis); ClearSelection(); }
            GUILayout.Label(AxisName.ToString(), GUILayout.Width(16));
            float value = EditorGUILayout.DelayedFloatField(Layers[planeAxis]);
            if (GUILayout.Button("−", GUILayout.Width(26))) value -= 1f / Grid;
            if (GUILayout.Button("+", GUILayout.Width(26))) value += 1f / Grid;
            GUILayout.EndHorizontal();
            if (value != Layers[planeAxis])
            {
                if (planeAxis == 0) layerX = value;
                else if (planeAxis == 1) layerY = value;
                else layerZ = value;
                ClearSelection();
            }
        }
        if (soloPart >= 0) GUILayout.Label("Изоляция: " + (model.GetPart(soloPart)?.name ?? "Основа"));
        else if (hiddenParts.Count > 0) GUILayout.Label("Скрыто деталей: " + hiddenParts.Count);
    }

    void PartVisibilityButtons(int id)
    {
        if (GUILayout.Button(PartVisible(id) ? "Скрыть" : "Вернуть", GUILayout.Width(65)))
        {
            if (soloPart == id) { soloPart = -1; hiddenParts.Add(id); }
            else if (!PartVisible(id)) { soloPart = -1; hiddenParts.Remove(id); }
            else hiddenParts.Add(id);
            ClearSelection();
        }
        if (GUILayout.Button(soloPart == id ? "Выйти" : "Изол.", GUILayout.Width(53)))
        {
            soloPart = soloPart == id ? -1 : id;
            activePart = id;
            ClearSelection();
        }
    }

    // Work on original material IDs, then apply both mirrored regions in one undo step.
    void CollectRegion(int seed)
    {
        if (seed < 0 || !Visible(model.blocks[seed]) || !region.Add(seed)) return;
        var source = model.blocks[seed];
        var remaining = new List<int>();
        for (int i = 0; i < model.blocks.Count; i++)
        {
            var b = model.blocks[i];
            if (b.materialId == source.materialId && b.houseFinish==source.houseFinish && b.partId == source.partId &&
                !region.Contains(i) && Visible(b)) remaining.Add(i);
        }
        var queue = new Queue<int>();
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            var current = model.blocks[queue.Dequeue()];
            for (int j = remaining.Count - 1; j >= 0; j--)
            {
                int i = remaining[j];
                if (!BlockModel.TouchingFace(current, model.blocks[i])) continue;
                region.Add(i);
                queue.Enqueue(i);
                remaining[j] = remaining[remaining.Count - 1];
                remaining.RemoveAt(remaining.Count - 1);
            }
        }
    }

    void FillRegion(int hit)
    {
        region.Clear();
        CollectRegion(hit);
        if (mirror != 0)
            CollectRegion(model.FindVolume(model.blocks[hit].Reflected(mirror - 1, mirrorPlane)));
        if (region.Count == 0) return;
        Undo.RegisterCompleteObjectUndo(model, "Заливка материалом");
        foreach (int i in region)
        {
            var b = model.blocks[i];
            b.materialId = materialId;
            b.houseFinish=PropColor;
            model.blocks[i] = b;
        }
        EditorUtility.SetDirty(model);
        Repaint();
    }
}
