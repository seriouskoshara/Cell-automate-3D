using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    string filter = "";
    static readonly int[] sizes = { 1, 2, 4, 8, 16 };

    void DrawHeader()
    {
        GUILayout.BeginArea(new Rect(8, 6, position.width - 16, 26));
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Создать", GUILayout.Width(76))) CreateModel();
        var chosen = (BlockModel)EditorGUILayout.ObjectField(model, typeof(BlockModel), false, GUILayout.MinWidth(150));
        if (chosen != model) { model = chosen; Frame(); }
        using (new EditorGUI.DisabledScope(!model))
            if (GUILayout.Button("Сохранить", GUILayout.Width(90)))
            {
                AssetDatabase.SaveAssetIfDirty(model);
                ShowNotification(new GUIContent(studio == 2 && Unrecorded()
                    ? "Файл сохранён. Поза без ключа остаётся временной." : "Модель сохранена"));
            }
        if (model) GUILayout.Label($"Блоков {model.blocks.Count}    Деталей {model.parts.Count}    Сетка 1/{Grid}", GUILayout.Width(235));
        if (GUILayout.Button("Справка", GUILayout.Width(85))) BlockModelGuide.OpenAt(studio > 0 ? 7 + studio : tool);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    void DrawCameraBar()
    {
        GUILayout.BeginArea(new Rect(412, 71, position.width - 420, 28));
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("3D", GUILayout.Height(26))) { yaw = 35; pitch = 28; }
        if (GUILayout.Button("Сверху", GUILayout.Height(26))) SetPlaneView(1);
        if (GUILayout.Button("Спереди", GUILayout.Height(26))) SetPlaneView(2);
        if (GUILayout.Button("Сбоку", GUILayout.Height(26))) SetPlaneView(0);
        if (GUILayout.Button("Вписать", GUILayout.Height(26))) Frame();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    void BrushDestination()
    {
        var labels = new string[model.parts.Count + 1];
        labels[0] = "Основа";
        int index = 0;
        for (int i = 0; i < model.parts.Count; i++)
        {
            var p = model.parts[i];
            labels[i + 1] = p.name + " #" + p.id;
            if (p.id == activePart) index = i + 1;
        }
        index = EditorGUILayout.Popup("Рисовать в", index, labels);
        activePart = index == 0 ? 0 : model.parts[index - 1].id;
    }

    void BrushSize()
    {
        brush = Mathf.Max(1, EditorGUILayout.DelayedIntField("Ребро блока   1 /", brush));
        GUILayout.BeginHorizontal();
        foreach (int n in sizes)
            if (GUILayout.Toggle(brush == n, "1/" + n, EditorStyles.miniButton)) brush = n;
        GUILayout.EndHorizontal();
    }

    string ToolHint()
    {
        switch (tool)
        {
            case 1: return fillMode ? "Заливка меняет соседние по грани блоки того же материала и детали. Скрытые блоки защищены." : "Выберите материал и проведите по блокам. Меняется только внешний вид.";
            case 2: return "За один штрих снимается видимый слой. Отпустите ЛКМ для следующего слоя.";
            case 3: return Transforming ? "Зелёный — можно применить. Красный — блоки пересекаются. Esc сбрасывает изменения." :
                "Выделите блоки, затем переместите их или создайте деталь. Рамка выбирает насквозь только показанные слои.";
            case 4: return "Щёлкните по детали в окне или дереве. Родитель увлекает дочерние детали при повороте. Углы служат для проверки.";
            default: return shape == BlockShapes.Shape.Single ?
                "Проведите по сетке или грани. Голубой блок можно поставить, красный пересекает модель." :
                "Первый щелчок задаёт начало, второй создаёт фигуру. Ctrl + колесо двигает вторую точку перпендикулярно сетке.";
        }
    }

    Ray PickingRay(Ray ray, int id)
    {
        if (tool != 4 || pickingPivot || !poses.TryGetValue(id, out var matrix)) return ray;
        var inverse = matrix.inverse;
        return new Ray(inverse.MultiplyPoint3x4(ray.origin), inverse.MultiplyVector(ray.direction));
    }
}



