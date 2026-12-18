using UnityEngine;

public class SandboxState
{
    public bool paused;
    public float stepsPerSecond = 30f;
    public int brush = 3;
    public float flowDamping = 0.5f;
    public float minMass = 0.03f;
    public byte selected = 1;
    public float uiScale = 1f;
    public string seedLabel = "";
}

public class SandboxUI
{
    public Rect panel = new Rect(10, 10, 340, 0);
    public bool regenRequested;
    public bool tablesChanged;

    Vector2 scrollPos;
    bool showRules;
    bool showWarnings = true;
    int renSel = -1;
    string renLast = "";
    static readonly string[] kindNames = { "Воздух", "Газ", "Эффект", "Жидкость", "Порошок", "Твёрдое" };

    public bool OverUI(Vector2 mp, float uiScale)
    {
        return mp.x <= panel.xMax * uiScale;
    }

    float Slider(string label, float v, float a, float b)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(110));
        v = GUILayout.HorizontalSlider(v, a, b);
        GUILayout.Label(v.ToString("0.###"), GUILayout.Width(46));
        GUILayout.EndHorizontal();
        return v;
    }

    static bool NameTaken(System.Collections.Generic.List<MatDef> mt, string nm, int self)
    {
        for (int j = 0; j < mt.Count; j++)
            if (j != self && mt[j].name == nm) return true;
        return false;
    }

    // Переименование материала: правим все ссылки на старое имя
    static void Cascade(MaterialLibrary lib, string from, string to)
    {
        if (string.IsNullOrEmpty(from) || from == to) return;
        foreach (var m in lib.materials)
            if (m.decayInto == from) m.decayInto = to;
        foreach (var r in lib.rules)
        {
            if (r.a == from) r.a = to;
            if (r.b == from) r.b = to;
            if (r.resultA == from) r.resultA = to;
            if (r.resultB == from) r.resultB = to;
        }
    }

    public void Draw(SandboxState s, MaterialLibrary library, MaterialRegistry reg, CellOperations ops)
    {
        regenRequested = false;
        tablesChanged = false;
        int n = reg.n;

        GUI.matrix = Matrix4x4.Scale(new Vector3(s.uiScale, s.uiScale, 1f));
        panel.height = Screen.height / s.uiScale - 20f;
        GUI.Box(panel, "");
        GUILayout.BeginArea(new Rect(panel.x + 8, panel.y + 8, panel.width - 16, panel.height - 16));
        scrollPos = GUILayout.BeginScrollView(scrollPos);

        s.paused = GUILayout.Toggle(s.paused, " Пауза (Space)");
        s.stepsPerSecond = Slider("Шагов в секунду", s.stepsPerSecond, 5f, 120f);
        s.brush = Mathf.RoundToInt(Slider("Кисть", s.brush, 1, 10));
        if (GUILayout.Button("Перегенерировать мир (R)")) regenRequested = true;
        GUILayout.Label(s.seedLabel);
        GUILayout.Label("Отсечено массы: " + ops.removedMass.ToString("0.00") + " (клеток: " + ops.removedCells + ")");

        if (reg.warnings.Count > 0)
        {
            var oldc = GUI.contentColor;
            GUI.contentColor = new Color(1f, 0.8f, 0.2f);
            if (GUILayout.Button((showWarnings ? "v " : "> ") + "Предупреждения библиотеки (" + reg.warnings.Count + ")"))
                showWarnings = !showWarnings;
            if (showWarnings)
                for (int wi = 0; wi < reg.warnings.Count && wi < 12; wi++)
                    GUILayout.Label(reg.warnings[wi]);
            GUI.contentColor = oldc;
        }

        GUILayout.Space(6);
        GUILayout.Label("Материалы (клавиши 1-0, Z/X - листать):");
        var mt = library.materials;
        for (int i = 1; i < n; i++)
        {
            if ((i - 1) % 3 == 0) GUILayout.BeginHorizontal();
            var old = GUI.backgroundColor;
            GUI.backgroundColor = mt[i].color;
            string key = i <= 9 ? i.ToString() : (i == 10 ? "0" : "");
            string label = (key != "" ? key + ": " : "") + mt[i].name;
            if (GUILayout.Button((i == s.selected ? "> " : "") + label)) s.selected = (byte)i;
            GUI.backgroundColor = old;
            if ((i - 1) % 3 == 2 || i == n - 1) GUILayout.EndHorizontal();
        }

        if (s.selected >= n) s.selected = 1;
        var d = mt[s.selected];
        if (renSel != s.selected) { renSel = s.selected; renLast = d.name; }

        GUILayout.Space(6);
        GUILayout.Label("Свойства: " + d.name + " (ID " + d.id + ")");
        GUI.changed = false;
        d.name = GUILayout.TextField(d.name ?? "");
        if (!string.IsNullOrEmpty(d.name) && d.name != renLast && !NameTaken(mt, d.name, s.selected))
        {
            Cascade(library, renLast, d.name);
            renLast = d.name;
        }
        d.kind = (MatKind)GUILayout.SelectionGrid((int)d.kind, kindNames, 3);
        Color c = d.color;
        c.r = Slider("Цвет R", c.r, 0f, 1f);
        c.g = Slider("Цвет G", c.g, 0f, 1f);
        c.b = Slider("Цвет B", c.b, 0f, 1f);
        d.color = c;
        d.colorVariation = Slider("Разброс цвета", d.colorVariation, 0f, 1f);
        d.density = Slider("Плотность", d.density, 0f, 12f);
        d.viscosity = Slider("Вязкость", d.viscosity, 0f, 1f);
        d.buoyancy = Slider("Подъём (газ)", d.buoyancy, 0f, 1f);
        d.flowRange = Mathf.RoundToInt(Slider("Растекание", d.flowRange, 1, 8));
        if (d.kind == MatKind.Liquid)
        {
            GUILayout.Label("Жидкость: 0 = значение по умолчанию (Inspector WorldController)");
            d.flowDamping = Slider("Течение", d.flowDamping, 0f, 1f);
            d.minMass = Slider("Мин. масса", d.minMass, 0f, 0.15f);
        }
        // [прочность]
        if (d.kind == MatKind.Solid)
        {
            GUILayout.Label("Прочность: 0 = по умолчанию из таблицы (Stone 25, Wood 8 ...)");
            d.strength = Slider("Прочность", d.strength, 0f, 60f);
            d.indestructible = GUILayout.Toggle(d.indestructible, " Неразрушаем");
        }
        d.lifetime = Slider("Время жизни, с", d.lifetime, 0f, 30f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Затем в:", GUILayout.Width(110));
        d.decayInto = GUILayout.TextField(d.decayInto ?? "");
        GUILayout.EndHorizontal();
        d.size = Slider("Размер вокселя", d.size, 0.2f, 1f);
        d.glow = Slider("Свечение", d.glow, 0f, 3f);
        bool changed = GUI.changed;

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Новый материал"))
        {
            mt.Add(new MatDef
            {
                id = mt.Count,
                name = "Material" + mt.Count, kind = MatKind.Powder,
                color = new Color(Random.value, Random.value, Random.value), density = 2f
            });
            s.selected = (byte)(mt.Count - 1);
            changed = true;
        }
        if (GUILayout.Button("Клонировать"))
        {
            var cp = JsonUtility.FromJson<MatDef>(JsonUtility.ToJson(d));
            cp.id = mt.Count;
            cp.name = d.name + "Copy";
            mt.Add(cp);
            s.selected = (byte)(mt.Count - 1);
            changed = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(8);
        if (GUILayout.Button((showRules ? "v " : "> ") + "Матрица взаимодействий (" + library.rules.Count + ")"))
            showRules = !showRules;

        if (showRules)
        {
            GUILayout.Label("A + B → A' + B'. Пусто = без изменений, Air = исчезает.");
            GUI.changed = false;
            int del = -1;
            for (int ri = 0; ri < library.rules.Count; ri++)
            {
                var r = library.rules[ri];
                GUILayout.BeginHorizontal();
                r.a = GUILayout.TextField(r.a ?? "", GUILayout.Width(62));
                GUILayout.Label("+", GUILayout.Width(10));
                r.b = GUILayout.TextField(r.b ?? "", GUILayout.Width(62));
                GUILayout.Label("→", GUILayout.Width(16));
                r.resultA = GUILayout.TextField(r.resultA ?? "", GUILayout.Width(62));
                GUILayout.Label("+", GUILayout.Width(10));
                r.resultB = GUILayout.TextField(r.resultB ?? "", GUILayout.Width(62));
                if (GUILayout.Button("x", GUILayout.Width(22))) del = ri;
                GUILayout.EndHorizontal();
                r.chance = Slider("   шанс/тик", r.chance, 0f, 1f);
            }
            if (del >= 0)
            {
                library.rules.RemoveAt(del);
                GUI.changed = true;
            }
            if (GUILayout.Button("Добавить правило"))
            {
                library.rules.Add(new RuleDef { a = "Water", b = "Sand", resultA = "", resultB = "", chance = 0.1f });
                GUI.changed = true;
            }
            changed |= GUI.changed;
        }

        tablesChanged = changed;

        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }
}