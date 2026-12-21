using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    BlockModel.Attachment point;
    BlockModel guestModel;
    int guestIndex;
    bool placingPoint;
    readonly Dictionary<int, Color> guestColors = new Dictionary<int, Color>();

    void AttachmentControls()
    {
        GUILayout.Space(8);
        GUILayout.Label("Точки крепления", EditorStyles.boldLabel);
        if (point == null || point.partId != activePart || !model.attachments.Contains(point))
        {
            point = model.attachments.Find(p => p.partId == activePart);
            placingPoint = false;
            guestModel = null;
        }
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && placingPoint)
        {
            placingPoint = false;
            Event.current.Use();
        }
        if (GUILayout.Button("+ Добавить точку"))
        {
            int n = 1;
            while (model.attachments.Exists(p => p.name == "Точка " + n)) n++;
            Undo.RegisterCompleteObjectUndo(model, "Создание крепления");
            point = new BlockModel.Attachment {
                partId = activePart, name = "Точка " + n, key = System.Guid.NewGuid().ToString("N"),
                position = model.GetPart(activePart)?.pivot ?? Vector3.zero
            };
            model.attachments.Add(point);
            EditorUtility.SetDirty(model);
            pickingPivot = false;
            placingPoint = true;
            guestModel = null;
            GUIUtility.ExitGUI();
        }
        if (point == null) return;
        var options = model.attachments.FindAll(p => p.partId == activePart);
        int selected = EditorGUILayout.Popup(options.IndexOf(point), options.ConvertAll(p => p.name).ToArray());
        if (options[selected] != point)
        {
            point = options[selected];
            placingPoint = false;
            guestModel = null;
            GUI.FocusControl(null);
        }
        EditorGUI.BeginChangeCheck();
        string title = EditorGUILayout.DelayedTextField("Имя точки", point.name).Trim();
        GUILayout.Label("Положение в исходной позе");
        var pos = EditorGUILayout.Vector3Field(GUIContent.none, point.position);
        GUILayout.Label("Поворот в градусах");
        var rotation = EditorGUILayout.Vector3Field(GUIContent.none, point.euler);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(model, "Настройка крепления");
            if (title.Length == 0 || model.attachments.Exists(p => p != point && p.name == title))
                ShowNotification(new GUIContent("Нужно уникальное имя точки"));
            else point.name = title;
            point.position = pos;
            point.euler = rotation;
            EditorUtility.SetDirty(model);
        }
        using (new EditorGUI.DisabledScope(pickingPivot))
            placingPoint = GUILayout.Toggle(placingPoint, placingPoint ? "Отменить выбор грани" : "Поставить на грань", "Button");
        GUILayout.Label("Сборка", EditorStyles.boldLabel);
        if (point.mounted)
        {
            bool found = point.Resolve(out var saved);
            GUILayout.Label("Закреплено: " + point.mounted.name, EditorStyles.boldLabel);
            if (found) GUILayout.Label(saved == null ? "Начало модели" : saved.name);
            else EditorGUILayout.HelpBox("Точка второй модели отсутствует. Выберите её заново.", MessageType.Warning);
            if (GUILayout.Button("Отсоединить"))
            {
                Undo.RecordObject(model, "Отсоединение модели");
                point.mounted = null;
                point.socketName = point.socketKey = "";
                guestModel = null;
                EditorUtility.SetDirty(model);
            }
        }
        GUILayout.Label("Примерить модель");
        var guest = (BlockModel)EditorGUILayout.ObjectField(guestModel, typeof(BlockModel), false);
        if (guest != guestModel) { guestModel = guest; guestIndex = 0; }
        if (guestModel)
        {
            var labels = new List<string> { "Начало модели" };
            foreach (var socket in guestModel.attachments) labels.Add(socket.name);
            guestIndex = EditorGUILayout.Popup("Совместить с", Mathf.Clamp(guestIndex, 0, labels.Count - 1), labels.ToArray());
        }
        if (guestModel)
        {
            bool allowed = model.CanMount(guestModel);
            if (!allowed) EditorGUILayout.HelpBox("Модель нельзя вложить в саму себя.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(!allowed))
                if (GUILayout.Button(point.mounted ? "Заменить крепление" : "Закрепить в сборке"))
                {
                    var socket = guestIndex == 0 ? null : guestModel.attachments[guestIndex - 1];
                    Undo.RecordObject(model, "Крепление модели");
                    point.mounted = guestModel;
                    point.socketName = socket?.name ?? "";
                    point.socketKey = socket?.key ?? "";
                    showAssembly = true;
                    EditorUtility.SetDirty(model);
                    guestModel = null;
                }
            if (GUILayout.Button("Отменить примерку")) guestModel = null;
        }
        if (GUILayout.Button("Удалить точку"))
        {
            Undo.RegisterCompleteObjectUndo(model, "Удаление крепления");
            model.attachments.Remove(point);
            EditorUtility.SetDirty(model);
            point = null;
            placingPoint = false;
            GUIUtility.ExitGUI();
        }
        GUILayout.Space(8);
    }

    void PlaceAttachment(int hit, Ray ray, float distance)
    {
        if (hit < 0 || model.blocks[hit].partId != activePart)
        {
            ShowNotification(new GUIContent("Выберите грань активной детали"));
            return;
        }
        var box = model.blocks[hit].Box;
        var contact = PickingRay(ray, activePart).GetPoint(distance);
        var delta = contact - box.center;
        int axis = Mathf.Abs(delta.x) > Mathf.Abs(delta.y) ? 0 : 1;
        if (Mathf.Abs(delta.z) > Mathf.Abs(delta[axis])) axis = 2;
        Undo.RecordObject(model, "Установка крепления");
        var block = model.blocks[hit];
        point.PlaceOnFace(box, axis, contact);
        point.position = block.FaceCenter(axis, contact);
        if (block.OnSlope(contact))
            point.euler = Quaternion.LookRotation(block.slope, Vector3.up).eulerAngles;
        EditorUtility.SetDirty(model);
        placingPoint = false;
        Event.current.Use();
        Repaint();
    }

    Matrix4x4 OwnerPose => poses.TryGetValue(activePart, out var pose) ? pose : Matrix4x4.identity;

    readonly HashSet<BlockModel> assemblyPath = new HashSet<BlockModel>();

    bool showAssembly = true;
    void VisitAssembly(bool measuring)
    {
        if (cutMode != 0 || (tool == 4 && (placingPoint || pickingPivot))) return;
        assemblyPath.Clear();
        assemblyPath.Add(model);
        foreach (var host in model.attachments)
        {
            if (!PartVisible(host.partId)) continue;
            var pose = tool == 4 && poses.TryGetValue(host.partId, out var matrix) ? matrix : Matrix4x4.identity;
            if (tool == 4 && host == point && guestModel && guestIndex <= guestModel.attachments.Count && model.CanMount(guestModel))
            {
                var socket = guestIndex == 0 ? null : guestModel.attachments[guestIndex - 1];
                VisitGuest(guestModel, host.Mount(pose, socket), measuring);
            }
            else if (showAssembly && host.Resolve(out var saved)) VisitGuest(host.mounted, host.Mount(pose, saved), measuring);
        }
    }

    void VisitGuest(BlockModel guest, Matrix4x4 mount, bool measuring)
    {
        if (!assemblyPath.Add(guest)) return;
        guestColors.Clear();
        if (guest.library)
            foreach (var m in guest.library.materials)
                if (m != null) guestColors[m.id] = m.color;
        foreach (var b in guest.blocks)
        {
            if (measuring) { IncludeBlock(b, mount); continue; }

            DrawBlock(b, guestColors.TryGetValue(b.materialId, out var c) ? c : Color.magenta, mount);
        }
        foreach (var host in guest.attachments)
            if (host.Resolve(out var child)) VisitGuest(host.mounted, host.Mount(mount, child), measuring);
        assemblyPath.Remove(guest);
    }

    void DrawAttachment(Rect rect, Camera cam, float unit)
    {
        if (point == null || pickingPivot) return;
        var frame = OwnerPose * point.Rest;
        Vector2 Project(Vector3 v) => new Vector2(Vector3.Dot(v, cam.transform.right), -Vector3.Dot(v, cam.transform.up)) / unit;
        Vector2 origin = rect.center + Project(frame.MultiplyPoint3x4(Vector3.zero) - pivot);
        if (!rect.Contains(origin)) return;
        GUI.BeginGroup(rect);
        origin -= rect.position;
        Color old = Handles.color;
        for (int i = 0; i < 3; i++)
        {
            var axis = Vector3.zero;
            axis[i] = unit * 34;
            Handles.color = AxisColors[i];
            Handles.DrawAAPolyLine(3f, (Vector3)origin, (Vector3)(origin + Project(frame.MultiplyVector(axis))));
        }
        Handles.color = old;
        EditorGUI.DrawRect(new Rect(origin.x - 3, origin.y - 3, 6, 6), Color.white);
        GUI.Box(new Rect(Mathf.Clamp(origin.x + 10, 0, rect.width - 146),
            Mathf.Clamp(origin.y + 10, 0, rect.height - 23), 146, 23), point.name);
        GUI.EndGroup();
    }
}


