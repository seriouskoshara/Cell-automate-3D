using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Прогонщик тестов: Tools / Cell Automate 3D / Прогонщик тестов.
// Сканирует папку AllTests, показывает найденные тесты с чекбоксами и запускает выбранные.
// Поддерживаются два вида тестов:
//  1) статический класс с методом Run(StringBuilder, ...), параметры подставляются по типу;
//  2) компонент на сцене (MonoBehaviour) с методом RunAll() или Run() без параметров.
public class TestRunnerWindow : EditorWindow
{
    class Entry
    {
        public string name;
        public Type type;
        public MethodInfo method;
        public bool component;
        public bool needsLog;
        public bool selected;
        public string result = "";
        public bool failed;
    }

    const string PrefPrefix = "CA3D.TestRunner.";

    static readonly string[] Order =
    {
        "SimTestRunner", "SimMassTest", "ChunkTest", "GoldenTests", "LevelTests", "SleepTests", "PlayerTests",
        "ColumnTests", "RingTests", "AdaptiveTests", "WaterSurfaceTests", "WaterScaleSweepTests"
    };

    string folder = "Assets/AllTests";
    readonly List<Entry> entries = new List<Entry>();
    readonly List<string> lines = new List<string>();
    string fullReport = "";
    string reportPath = "";
    string status = "";
    Vector2 scrollList, scrollOut;
    bool showSettings;
    bool useSceneSettings = true;
    float sps = 30f;
    int seed = 777;
    int idStone = 1, idSand = 3, idWater = 6;

    [MenuItem("Tools/Cell Automate 3D/Прогонщик тестов")]
    static void Open()
    {
        var w = GetWindow<TestRunnerWindow>("Тесты");
        w.minSize = new Vector2(560, 420);
        w.Show();
    }

    void OnEnable()
    {
        folder = EditorPrefs.GetString(PrefPrefix + "folder", folder);
        Scan();
    }

    // ---------- поиск тестов ----------
    void Scan()
    {
        entries.Clear();
        if (!AssetDatabase.IsValidFolder(folder))
        {
            string[] found = AssetDatabase.FindAssets("AllTests t:Folder");
            for (int i = 0; i < found.Length; i++)
            {
                string p = AssetDatabase.GUIDToAssetPath(found[i]);
                if (Path.GetFileName(p) == "AllTests") { folder = p; break; }
            }
        }
        if (!AssetDatabase.IsValidFolder(folder))
        {
            status = "Папка не найдена: " + folder;
            return;
        }
        EditorPrefs.SetString(PrefPrefix + "folder", folder);

        string[] guids = AssetDatabase.FindAssets("t:MonoScript", new[] { folder });
        var seen = new HashSet<string>();
        for (int i = 0; i < guids.Length; i++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[i]);
            string name = Path.GetFileNameWithoutExtension(path);
            if (!seen.Add(name)) continue;
            Type t = FindType(name);
            if (t == null) continue;
            bool comp;
            MethodInfo m = FindRun(t, out comp);
            if (m == null) continue;

            var e = new Entry();
            e.name = name;
            e.type = t;
            e.method = m;
            e.component = comp;
            if (!comp)
            {
                foreach (var p in m.GetParameters())
                    if (p.ParameterType == typeof(string)) e.needsLog = true;
            }
            e.selected = EditorPrefs.GetBool(PrefPrefix + name, name != "PerfBench");
            entries.Add(e);
        }
        entries.Sort(CompareEntries);
        status = "Найдено тестов: " + entries.Count + " в " + folder;
    }

    static int Rank(string name)
    {
        if (name == "PerfBench") return 1000;
        int k = Array.IndexOf(Order, name);
        return k >= 0 ? k : 100;
    }

    static int CompareEntries(Entry a, Entry b)
    {
        int c = Rank(a.name).CompareTo(Rank(b.name));
        return c != 0 ? c : string.CompareOrdinal(a.name, b.name);
    }

    static Type FindType(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!asm.GetName().Name.StartsWith("Assembly-CSharp")) continue;
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }
            foreach (var t in types)
                if (t != null && t.Name == name) return t;
        }
        return null;
    }

    static MethodInfo FindRun(Type t, out bool component)
    {
        component = false;
        if (typeof(MonoBehaviour).IsAssignableFrom(t))
        {
            component = true;
            var m = t.GetMethod("RunAll", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (m == null) m = t.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            return m;
        }
        if (t.IsAbstract && t.IsSealed)
        {
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Run") continue;
                var ps = m.GetParameters();
                if (ps.Length > 0 && ps[0].ParameterType == typeof(StringBuilder)) return m;
            }
        }
        return null;
    }

    // ---------- интерфейс ----------
    void OnGUI()
    {
        EditorGUILayout.Space(4);
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Папка тестов", GUILayout.Width(90));
        folder = EditorGUILayout.TextField(folder);
        if (GUILayout.Button("Найти заново", GUILayout.Width(110))) Scan();
        EditorGUILayout.EndHorizontal();

        showSettings = EditorGUILayout.Foldout(showSettings, "Настройки стенда", true);
        if (showSettings)
        {
            EditorGUI.indentLevel++;
            useSceneSettings = EditorGUILayout.Toggle("Брать из AllTests на сцене", useSceneSettings);
            using (new EditorGUI.DisabledScope(useSceneSettings))
            {
                sps = EditorGUILayout.FloatField("Тиков в секунду", sps);
                seed = EditorGUILayout.IntField("Seed", seed);
                idStone = EditorGUILayout.IntField("ID камня", idStone);
                idSand = EditorGUILayout.IntField("ID песка", idSand);
                idWater = EditorGUILayout.IntField("ID воды", idWater);
            }
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.LabelField(status, EditorStyles.miniLabel);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Выбрать все", GUILayout.Width(110))) SetAll(true);
        if (GUILayout.Button("Снять все", GUILayout.Width(110))) SetAll(false);
        GUILayout.FlexibleSpace();
        int selCount = 0;
        for (int i = 0; i < entries.Count; i++) if (entries[i].selected) selCount++;
        using (new EditorGUI.DisabledScope(selCount == 0))
        {
            if (GUILayout.Button("Запустить выбранные (" + selCount + ")", GUILayout.Width(210), GUILayout.Height(24)))
            {
                var list = new List<Entry>();
                for (int i = 0; i < entries.Count; i++) if (entries[i].selected) list.Add(entries[i]);
                RunList(list);
            }
        }
        EditorGUILayout.EndHorizontal();

        scrollList = EditorGUILayout.BeginScrollView(scrollList, GUILayout.MinHeight(140), GUILayout.MaxHeight(position.height * 0.45f));
        var okStyle = new GUIStyle(EditorStyles.miniLabel);
        okStyle.normal.textColor = new Color(0.45f, 0.85f, 0.45f);
        var badStyle = new GUIStyle(EditorStyles.miniLabel);
        badStyle.normal.textColor = new Color(1f, 0.45f, 0.45f);
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            EditorGUILayout.BeginHorizontal();
            bool now = EditorGUILayout.ToggleLeft(e.name + (e.component ? "  [сцена]" : ""), e.selected, GUILayout.Width(300));
            if (now != e.selected)
            {
                e.selected = now;
                EditorPrefs.SetBool(PrefPrefix + e.name, now);
            }
            if (GUILayout.Button("▶", GUILayout.Width(28)))
            {
                RunList(new List<Entry> { e });
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.LabelField(e.result, e.failed ? badStyle : okStyle);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Результаты", EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();
        using (new EditorGUI.DisabledScope(fullReport.Length == 0))
        {
            if (GUILayout.Button("Копировать отчёт", GUILayout.Width(140))) EditorGUIUtility.systemCopyBuffer = fullReport;
            if (GUILayout.Button("Показать файл", GUILayout.Width(120)) && reportPath.Length > 0) EditorUtility.RevealInFinder(reportPath);
        }
        EditorGUILayout.EndHorizontal();

        scrollOut = EditorGUILayout.BeginScrollView(scrollOut);
        var lineOk = new GUIStyle(EditorStyles.label) { wordWrap = true };
        var lineBad = new GUIStyle(EditorStyles.label) { wordWrap = true };
        lineBad.normal.textColor = new Color(1f, 0.45f, 0.45f);
        var lineHead = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
        for (int i = 0; i < lines.Count; i++)
        {
            string s = lines[i];
            GUIStyle st = s.StartsWith("===") || s.StartsWith(">>>") ? lineHead
                : (s.Contains("FAIL") || s.Contains("ОШИБКА") || s.Contains("[ERROR]")) ? lineBad : lineOk;
            EditorGUILayout.LabelField(s, st);
        }
        EditorGUILayout.EndScrollView();
    }

    void SetAll(bool v)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            entries[i].selected = v;
            EditorPrefs.SetBool(PrefPrefix + entries[i].name, v);
        }
    }

    // ---------- запуск ----------
    void RunList(List<Entry> selected)
    {
        var run = new List<Entry>(selected);
        bool needLog = false;
        for (int i = 0; i < run.Count; i++) if (run[i].needsLog) needLog = true;
        if (needLog)
        {
            var runner = entries.Find(x => x.name == "SimTestRunner");
            if (runner != null && !run.Contains(runner)) run.Insert(0, runner);
        }

        MaterialLibrary lib = null;
        float s = sps;
        int sd = seed;
        byte bStone = (byte)idStone, bSand = (byte)idSand, bWater = (byte)idWater;
        var at = UnityEngine.Object.FindFirstObjectByType<AllTests>();
        if (useSceneSettings && at != null)
        {
            lib = at.library;
            s = at.stepsPerSecond;
            sd = at.seed;
            bStone = at.idStone;
            bSand = at.idSand;
            bWater = at.idWater;
        }
        if (lib == null)
        {
            var wc = UnityEngine.Object.FindFirstObjectByType<WorldController>();
            if (wc != null) lib = wc.library;
        }

        var sb = new StringBuilder();
        var captured = new StringBuilder();
        Application.LogCallback handler = (cond, stack, type) =>
        {
            if (type == LogType.Log) captured.AppendLine(cond);
            else if (type == LogType.Warning) captured.AppendLine("[WARN] " + cond);
            else captured.AppendLine("[ERROR] " + cond);
        };

        sb.AppendLine("##### TEST RUNNER " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | Unity " + Application.unityVersion
            + " | " + (Application.isPlaying ? "Play" : "Edit") + " #####");
        sb.AppendLine();

        try
        {
            lib = MaterialRegistry.Prepare(lib);
            var reg = new MaterialRegistry();
            reg.Build(lib, s);
            var fix = new TestFixture(reg, sd, bStone, bSand, bWater, s);

            for (int k = 0; k < run.Count; k++)
            {
                var e = run[k];
                EditorUtility.DisplayProgressBar("Тесты", e.name, (float)k / run.Count);
                int start = sb.Length;
                sb.AppendLine("=== " + e.name + " ===");
                var sw = Stopwatch.StartNew();
                try
                {
                    if (e.component)
                    {
                        var obj = UnityEngine.Object.FindFirstObjectByType(e.type);
                        if (obj == null)
                        {
                            sb.AppendLine("ОШИБКА: компонент " + e.name + " не найден на сцене");
                        }
                        else
                        {
                            int before = captured.Length;
                            Application.logMessageReceived += handler;
                            try { e.method.Invoke(obj, null); }
                            finally { Application.logMessageReceived -= handler; }
                            sb.Append(captured.ToString(before, captured.Length - before));
                        }
                    }
                    else
                    {
                        object[] args = BuildArgs(e.method.GetParameters(), sb, fix, lib, reg, captured.ToString(), s, sd, bStone, bSand, bWater);
                        e.method.Invoke(null, args);
                    }
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    sb.AppendLine("ОШИБКА ТЕСТА " + inner.GetType().Name + ": " + inner.Message);
                }
                sw.Stop();
                sb.AppendLine();

                string seg = sb.ToString(start, sb.Length - start);
                int p = Count(seg, "PASS"), f = Count(seg, "FAIL"), er = Count(seg, "ОШИБКА") + Count(seg, "[ERROR]");
                e.failed = f > 0 || er > 0;
                e.result = "PASS " + p + ", FAIL " + f + (er > 0 ? ", ошибок " + er : "") + ", " + sw.ElapsedMilliseconds + " мс";
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("ОШИБКА ЗАПУСКА " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        string text = sb.ToString();
        int pass = Count(text, "PASS"), fail = Count(text, "FAIL"), err = Count(text, "ОШИБКА") + Count(text, "[ERROR]");
        text += ">>> ИТОГ: PASS " + pass + ", FAIL " + fail + ", ошибок " + err
            + (fail == 0 && err == 0 ? " => ВСЁ В ПОРЯДКЕ" : " => ЕСТЬ ПРОБЛЕМЫ") + "\n";

        fullReport = text;
        EditorGUIUtility.systemCopyBuffer = text;
        try
        {
            reportPath = Path.Combine(Application.persistentDataPath, "TestRunnerReport.txt");
            File.WriteAllText(reportPath, text, Encoding.UTF8);
            status = "Отчёт скопирован в буфер обмена и записан: " + reportPath;
        }
        catch (Exception ex)
        {
            status = "Отчёт скопирован в буфер обмена. Файл не записан: " + ex.Message;
        }

        BuildLines(text);
        Repaint();
    }

    static object[] BuildArgs(ParameterInfo[] ps, StringBuilder sb, TestFixture fix, MaterialLibrary lib, MaterialRegistry reg,
        string captured, float sps, int seed, byte idStone, byte idSand, byte idWater)
    {
        var args = new object[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            Type t = ps[i].ParameterType;
            string n = (ps[i].Name ?? "").ToLowerInvariant();
            if (t == typeof(StringBuilder)) args[i] = sb;
            else if (t == typeof(TestFixture)) args[i] = fix;
            else if (t == typeof(MaterialLibrary)) args[i] = lib;
            else if (t == typeof(MaterialRegistry)) args[i] = reg;
            else if (t == typeof(string)) args[i] = captured;
            else if (t == typeof(float)) args[i] = sps;
            else if (t == typeof(int)) args[i] = seed;
            else if (t == typeof(byte)) args[i] = n.Contains("stone") ? idStone : (n.Contains("sand") ? idSand : idWater);
            else if (t.IsValueType) args[i] = Activator.CreateInstance(t);
            else args[i] = null;
        }
        return args;
    }

    void BuildLines(string text)
    {
        lines.Clear();
        string[] all = text.Split('\n');
        for (int i = 0; i < all.Length; i++)
        {
            string s = all[i].TrimEnd('\r');
            if (s.Length == 0) continue;
            bool keep = s.StartsWith("===") || s.Contains("PASS") || s.Contains("FAIL") || s.Contains("ОШИБКА")
                || s.Contains("[ERROR]") || s.Contains("ИТОГ");
            if (!keep) continue;
            if (s.Length > 260) s = s.Substring(0, 260) + "...";
            lines.Add(s);
        }
    }

    static int Count(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
        return n;
    }
}