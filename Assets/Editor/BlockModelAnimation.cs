using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    [SerializeField] int studio, clipIndex;
    float cursor;
    double lastUpdate;
    bool playing;
    string markerTitle = "Выстрел", lastMarker = "";
    Vector2 motionScroll;
    readonly System.Collections.Generic.Dictionary<int,Vector3> sampled = new System.Collections.Generic.Dictionary<int,Vector3>();
    bool Unrecorded()
    {
        if (Clip == null || playing) return false;
        Clip.Sample(model, cursor, sampled);
        foreach (var p in model.parts)
        {
            angles.TryGetValue(p.id, out var current);
            sampled.TryGetValue(p.id, out var saved);
            if (current != saved) return true;
        }
        return false;
    }

    void RenameRole(string oldName, string newName)
    {
        if (model.idleClip == oldName) model.idleClip = newName;
        if (model.walkClip == oldName) model.walkClip = newName;
        if (model.jumpClip == oldName) model.jumpClip = newName;
        if (model.shotClip == oldName) model.shotClip = newName;
        if (model.reloadClip == oldName) model.reloadClip = newName;
    }
    BlockMotion Clip => model && model.motions.Count > 0 ?
        model.motions[Mathf.Clamp(clipIndex, 0, model.motions.Count - 1)] : null;

    void Seek(float time)
    {
        playing = false;
        lastMarker = "";
        cursor = Mathf.Clamp(time, 0, Clip.duration);
        Clip.Sample(model, cursor, angles);
        Repaint();
    }

    void Update()
    {
        if (studio == 5 && model && model.rig != null) TickRig();
        if (!playing || studio != 2 || Clip == null) return;
        double now = EditorApplication.timeSinceStartup;
        cursor = Clip.Advance(cursor, Mathf.Min(.25f, (float)(now - lastUpdate)), s => lastMarker = s);
        lastUpdate = now;
        Clip.Sample(model, cursor, angles);
        if (!Clip.loop && cursor >= Clip.duration) playing = false;
        Repaint();
    }

    void MotionControls()
    {
        motionScroll = GUILayout.BeginScrollView(motionScroll);
        if (GUILayout.Button("+ Новый клип", GUILayout.Height(24)))
        {
            RecordModel("Создание клипа");
            int n = model.motions.Count + 1;
            while (model.motions.Exists(m => m.name == "Клип " + n)) n++;
            clipIndex = model.motions.Count;
            model.motions.Add(new BlockMotion { name = "Клип " + n });
            playing = false;
            cursor = 0;
            GUIUtility.ExitGUI();
        }
        if (Clip != null) EditClip();
        else EditorGUILayout.HelpBox("Создайте клип. В начале и конце запишите разные позы и нажмите «Пуск».", MessageType.Info);
        GUILayout.EndScrollView();
    }

    void EditClip()
    {
        int selected = EditorGUILayout.Popup(Mathf.Clamp(clipIndex,0,model.motions.Count-1), model.motions.ConvertAll(m => m.name).ToArray());
        if (clipIndex != selected) { clipIndex = selected; Seek(0); }
        var clip = Clip;
        EditorGUIUtility.labelWidth = 100;
        using (new EditorGUI.DisabledScope(playing))
        {
            string title = EditorGUILayout.DelayedTextField("Название", clip.name).Trim();
            float seconds = Mathf.Max(.01f, EditorGUILayout.DelayedFloatField("Длина, с", clip.duration));
            GUILayout.BeginHorizontal();
            bool loop = GUILayout.Toggle(clip.loop, "Цикл");
            bool smooth = GUILayout.Toggle(clip.smooth, "Плавно");
            GUILayout.EndHorizontal();
            if (title != clip.name || seconds != clip.duration || loop != clip.loop || smooth != clip.smooth)
            {
                RecordModel("Свойства клипа");
                if (title.Length > 0 && !model.motions.Exists(m => m != clip && m.name == title))
                {
                    RenameRole(clip.name, title);
                    clip.name = title;
                }
                else ShowNotification(new GUIContent("Нужно уникальное имя"));
                clip.loop = loop;
                clip.smooth = smooth;
                if (seconds != clip.duration)
                {
                    cursor *= seconds / clip.duration;
                    clip.Resize(seconds);
                }
            }
            GUILayout.Space(6);
            if (model.parts.Count > 0)
            {
                int i = Mathf.Max(0, model.parts.FindIndex(p => p.id == activePart));
                var part = model.parts[EditorGUILayout.Popup("Деталь", i, model.parts.ConvertAll(p => p.name + " #" + p.id).ToArray())];
                activePart = part.id;
                JointControls(part, false);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Копировать позу")) clipboardPose = model.Capture("", angles);
                using (new EditorGUI.DisabledScope(clipboardPose == null))
                    if (GUILayout.Button("Вставить")) model.Restore(clipboardPose, angles);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Ключ всей позы", GUILayout.Height(26))) WriteKey(0);
                if (GUILayout.Button("Ключ детали", GUILayout.Height(26))) WriteKey(part.id);
                GUILayout.EndHorizontal();
                var key = clip.At(cursor);
                GUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(key == null || !key.joints.Exists(j => j.id == part.id)))
                    if (GUILayout.Button("Снять ключ детали"))
                    {
                        RecordModel("Удаление ключа детали");
                        key.joints.RemoveAll(j => j.id == part.id);
                        if (key.joints.Count == 0) clip.keys.Remove(key);
                        Seek(cursor);
                    }
                using (new EditorGUI.DisabledScope(key == null))
                    if (GUILayout.Button("Удалить кадр"))
                    {
                        RecordModel("Удаление кадра");
                        clip.keys.Remove(key);
                        Seek(cursor);
                    }
                GUILayout.EndHorizontal();
                PoseControls();
            }
            else GUILayout.Label("Сначала создайте деталь из выделения.", EditorStyles.wordWrappedLabel);
            GUILayout.Label("События", EditorStyles.boldLabel);
            markerTitle = EditorGUILayout.TextField(markerTitle);
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(markerTitle)))
                if (GUILayout.Button("Добавить событие на курсоре"))
                {
                    RecordModel("Событие клипа");
                    clip.events.Add(new BlockMotion.Marker { time = cursor, name = markerTitle.Trim() });
                    clip.events.Sort((a,b) => a.time.CompareTo(b.time));
                    GUIUtility.ExitGUI();
                }
            foreach (var marker in clip.events)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"{marker.time:0.###} с   {marker.name}")) Seek(marker.time);
                if (GUILayout.Button("×", GUILayout.Width(27)))
                {
                    RecordModel("Удаление события");
                    clip.events.Remove(marker);
                    GUIUtility.ExitGUI();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(10);
            if (GUILayout.Button("Удалить клип") && EditorUtility.DisplayDialog("Удаление клипа",
                "Удалить клип «" + clip.name + "» со всеми ключами?", "Удалить", "Отмена"))
            {
                RecordModel("Удаление клипа");
                RenameRole(clip.name,"");
                model.motions.Remove(clip);
                clipIndex = 0;
                if (Clip != null) Seek(0);
                GUIUtility.ExitGUI();
            }
        }
    }

    void WriteKey(int id)
    {
        RecordModel("Запись ключа");
        Clip.SetKey(cursor, model.Capture("", angles), id);
        if (id == 0) Seek(cursor);
        else Repaint();
    }

    void DrawTimeline(Rect rect)
    {
        var clip = Clip;
        GUILayout.BeginArea(rect, EditorStyles.helpBox);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("В начало")) Seek(0);
        if (GUILayout.Button("Назад")) Seek(clip.keys.FindLast(k => k.time < cursor - .0001f)?.time ?? 0);
        if (GUILayout.Button(playing ? "Пауза" : "Пуск"))
        {
            if (cursor >= clip.duration) Seek(0);
            playing = !playing;
            lastUpdate = EditorApplication.timeSinceStartup;
            if (playing && cursor == 0)
                foreach (var marker in clip.events) if (marker.time == 0) lastMarker = marker.name;
        }
        if (GUILayout.Button("Вперёд")) Seek(clip.keys.Find(k => k.time > cursor + .0001f)?.time ?? clip.duration);
        if (GUILayout.Button("В конец")) Seek(clip.duration);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Секунды", GUILayout.Width(62));
        EditorGUI.BeginChangeCheck();
        float t = EditorGUILayout.DelayedFloatField(cursor, GUILayout.Width(72));
        if (EditorGUI.EndChangeCheck()) Seek(t);
        GUILayout.Label(Unrecorded() ? "Есть углы без ключа. Запишите позу." :
            $"/ {clip.duration:0.###}      Кадров {clip.keys.Count}      {lastMarker}");
        GUILayout.EndHorizontal();
        var track = GUILayoutUtility.GetRect(100, 54, GUILayout.ExpandWidth(true));
        float X(float time) => track.x + 98 + (track.width - 110) * time / clip.duration;
        var e = Event.current;
        if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 &&
            track.Contains(e.mousePosition) && e.mousePosition.x >= X(0) - 5)
        {
            float time = Mathf.InverseLerp(X(0), X(clip.duration), e.mousePosition.x) * clip.duration;
            foreach (var k in clip.keys) if (Mathf.Abs(X(k.time)-e.mousePosition.x) <= 4) time = k.time;
            Seek(time);
            e.Use();
        }
        if (e.type == EventType.Repaint)
        {
            EditorGUI.DrawRect(track, new Color(.105f,.125f,.15f));
            var style = new GUIStyle(EditorStyles.miniLabel);
            style.normal.textColor = Color.white;
            for (int row = 0; row < 3; row++)
                GUI.Label(new Rect(track.x+6,track.y+row*18,92,18), new[]{"Все ключи","Деталь","События"}[row], style);
            void Tick(float time, int row, Color color) =>
                EditorGUI.DrawRect(new Rect(X(time)-3, track.y + 5 + row*18, 7, 9), color);
            foreach (var k in clip.keys)
            {
                Tick(k.time,0,Color.cyan);
                if (k.joints.Exists(j => j.id == activePart)) Tick(k.time,1,Color.green);
            }
            foreach (var m in clip.events) Tick(m.time,2,new Color(1,.65f,.2f));
            EditorGUI.DrawRect(new Rect(X(cursor),track.y,2,54), Color.white);
        }
        GUILayout.EndArea();
    }
}

