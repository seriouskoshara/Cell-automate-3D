using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class SandboxState
{
    public CurrentSettings currents = CurrentSettings.Default;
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
    internal bool mapRequested, settingsRequested, hideRequested;

    internal HealthPanel health;
    Vector2 scrollPos;
    RuleEditor editor;
    bool pendingTables;
    int pendingBrush = -1;
    string editorError;
    internal string EditorError => editorError;
    bool showWarnings = true;
    bool showCurrents, showStats;

    internal void DrawCurrents(ref CurrentSettings o, bool gridOnly, bool hasPlayer = true)
    {
        if (gridOnly && MenuControls.Button((showCurrents ? "▼ " : "▶ ") + "Воздействие течения  ·  " +
            (o.enabled ? "вкл." : "выкл."))) showCurrents = !showCurrents;
        if (gridOnly && !showCurrents) return;
        o.enabled = MenuControls.Toggle(o.enabled, "Включить воздействие течения");
        bool wasEnabled = GUI.enabled;
        GUI.enabled = wasEnabled && o.enabled;
        o.inertia = MenuControls.Toggle(o.inertia, "Инерция потока");
        o.vortices = MenuControls.Toggle(o.vortices, "Завихрения у препятствий");
        o.powder = MenuControls.Toggle(o.powder, "Перенос сыпучих материалов");
        o.gas = MenuControls.Toggle(o.gas, "Перенос газов");
        o.effects = MenuControls.Toggle(o.effects, "Перенос эффектов");
        if (!gridOnly)
        {
            o.bodies = MenuControls.Toggle(o.bodies, "Снос и поворот тел");
            o.cloth = MenuControls.Toggle(o.cloth, "Отклонение ткани");
            if (hasPlayer) o.player = MenuControls.Toggle(o.player, "Снос игрока");
            o.particles = MenuControls.Toggle(o.particles, "Перенос частиц");
            GUILayout.Label("Изменения мира");
            o.erosion = MenuControls.Toggle(o.erosion, "Размывание грунта");
            o.pressure = MenuControls.Toggle(o.pressure, "Разрушение напором");
            o.uproot = MenuControls.Toggle(o.uproot, "Отрыв растений");
        }
        GUI.enabled = wasEnabled;
    }

    public bool RulesOpen => editor != null && editor.isActiveAndEnabled;
    public bool Typing
    {
        get
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            return selected != null && selected.TryGetComponent<TMP_InputField>(out var input) && input.isFocused;
        }
    }

    public void OpenRules(MaterialLibrary library, int selected = 1) => OpenEditor(library, selected, false);
    public void OpenMaterials(MaterialLibrary library, int selected = 1) => OpenEditor(library, selected, true);

    void OpenEditor(MaterialLibrary library, int selected, bool materials)
    {
        if (library == null || RulesOpen) return;
        if (editor == null)
            editor = RuleEditor.Create(() => pendingTables = true, id => pendingBrush = id, out editorError);
        if (editor != null) editor.Open(library, selected, materials);
    }

    // События uGUI забирает Update после JoinSimulation. Количество вызовов
    // OnGUI в кадре не должно влиять на применение правок или выбор кисти.
    public bool ConsumeEditorChanges(ref byte selected) =>
        ConsumeEditorChanges(ref selected, out bool stains) || stains;

    public bool ConsumeEditorChanges(ref byte selected, out bool stains)
    {
        stains = editor != null && editor.TakeStainChanges();
        if (pendingBrush > 0) selected = (byte)pendingBrush;
        pendingBrush = -1;
        bool rebuild = pendingTables;
        pendingTables = false;
        return rebuild;
    }

    public void CloseRules()
    {
        if (editor != null) editor.Close();
    }

    public void Dispose()
    {
        CloseRules();
        if (editor != null) Object.Destroy(editor.gameObject);
        editor = null;
        XenoMenu.Release();
    }

    public bool OverUI(Vector2 mp, float uiScale, bool panelVisible = true)
    {
        return RulesOpen || (panelVisible && mp.x <= panel.xMax * uiScale) ||
               (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
    }

    float Slider(string label, float v, float a, float b, float step=0)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(126));
        float before = v;
        v = MenuControls.Slider(v, a, b);
        if (v != before && step>0) v=Mathf.Clamp(Mathf.Round(v/step)*step,a,b);
        GUILayout.Label(v.ToString("0.###"), GUILayout.Width(46));
        GUILayout.EndHorizontal();
        return v;
    }

    internal void DrawPowerLines(PowerLineSettings lines, MaterialLibrary library)
    {
        lines.enabled=MenuControls.Toggle(lines.enabled,"Строить ЛЭП");
        if (lines.enabled)
        {
            int Cells(string name,int value,int min,int max) => Mathf.RoundToInt(Slider(name,value,min,max,1));
            lines.height=Cells("Высота, кл.",lines.height,PowerLineSettings.MinHeight,PowerLineSettings.MaxHeight);
            lines.followPlots=MenuControls.Toggle(lines.followPlots,"По границам участков");
            if (!lines.followPlots)
                lines.step=Cells("Шаг опор, кл.",lines.step,PowerLineSettings.MinStep,PowerLineSettings.MaxStep);
            lines.count=Cells("Проводов",lines.count,1,PowerLineSettings.MaxWires);
            if (lines.count>1)
                lines.spacing=Cells("Интервал, кл.",lines.spacing,1,PowerLineSettings.MaxSpacing);
            lines.minSag=Slider("Мин. провис, %",lines.minSag,0,lines.maxSag,.1f);
            lines.maxSag=Slider("Макс. провис, %",lines.maxSag,lines.minSag,PowerLineSettings.MaxSag,.1f);
            lines.wireId=Pick("Провод",lines.wireId,MatKind.Cloth);
            lines.poleId=Pick("Опора",lines.poleId,MatKind.Solid);
            lines.insulatorId=Pick("Изолятор",lines.insulatorId,MatKind.Solid);
        }
        GUILayout.Label("Изменения применятся при перегенерации мира (R).");

        int Pick(string label,int id,MatKind kind)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label,GUILayout.Width(83));
            int direction=MenuControls.Button("◀",GUILayout.Width(28)) ? -1 : 0;
            bool valid=PowerLineSettings.Matches(library,id,kind);
            string name=valid ? library.materials[id].name : "Выберите";
            if (MenuControls.Button(name))
            {
                if (valid) OpenMaterials(library,id);
                else direction=1;
            }
            if (MenuControls.Button("▶",GUILayout.Width(28))) direction=1;
            GUILayout.EndHorizontal();
            if (direction==0) return id;
            int n=library.materials.Count;
            for (int i=1;i<=n;i++)
            {
                int next=(Mathf.Clamp(id,0,n-1)+direction*i+n)%n;
                if (PowerLineSettings.Matches(library,next,kind)) return next;
            }
            return id;
        }
    }

    public void Draw(SandboxState s, MaterialLibrary library, MaterialRegistry reg, CellOperations ops,
        bool liquidControls = false,float top=0)
    {
        regenRequested = mapRequested = settingsRequested = hideRequested = false;
        if (RulesOpen) return;
        int n = reg.n;

        using var theme=new XenoMenu.Scope(GUI.skin);
        var previousMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s.uiScale, s.uiScale, 1f));
        panel.y = 10 + top/s.uiScale;
        panel.height = (Screen.height-top) / s.uiScale - 20f;
        XenoMenu.Frame(panel,GunPaint.Mint,56);
        XenoMenu.Title(panel.x+16,panel.y+5,200,"Песочница",XenoMenu.Words.sandbox,GunPaint.Mint,19);
        GunPaint.Label(panel.xMax-125,panel.y,108,56,s.paused?"ПАУЗА":$"{s.stepsPerSecond:0.#} тик/с",
            s.paused?GunPaint.Gold:GunPaint.Ice,14,true,TextAnchor.MiddleRight);
        GUILayout.BeginArea(new Rect(panel.x+10,panel.y+63,panel.width-20,panel.height-75));
        scrollPos = GUILayout.BeginScrollView(scrollPos);

        if (!liquidControls)
        {
            GUILayout.BeginHorizontal();
            settingsRequested = MenuControls.Button("Настройки  (F4)", GUILayout.Height(28));
            mapRequested = MenuControls.Button("Карта мира  (M)", GUILayout.Height(28));
            GUILayout.EndHorizontal();
            hideRequested = MenuControls.Button("Скрыть интерфейс  (F1)");
            health?.Controls(s.selected,reg.surfaces);
        }
        s.paused = MenuControls.Toggle(s.paused, "Пауза (Esc)");
        s.stepsPerSecond = Slider("Тиков в секунду", s.stepsPerSecond, 5f, 120f);
        s.brush = Mathf.RoundToInt(Slider("Радиус кисти, кл.", s.brush, 1, 10));
        if (liquidControls)
        {
            s.flowDamping = Slider("Скорость переноса", s.flowDamping, 0.1f, 1f);
            s.minMass = Slider("Порог слияния", s.minMass, 0.005f, 0.15f);
            DrawCurrents(ref s.currents, true);
        }
        if (MenuControls.Button("Перегенерировать мир (R)")) regenRequested = true;
        if (MenuControls.Button("Редактор материалов (" + (library.materials.Count - 1) + ")", GUILayout.Height(32)))
        {
            GUI.FocusControl(null);
            OpenMaterials(library, s.selected);
        }
        if (MenuControls.Button("Конструктор реакций (" + library.rules.Count + ")", GUILayout.Height(32)))
        {
            GUI.FocusControl(null);
            OpenRules(library, s.selected);
        }
        if (!string.IsNullOrEmpty(editorError)) GUILayout.Label(editorError);
        showStats=MenuControls.Choice(showStats,showStats?"−  Скрыть статистику":"+  Семя мира и статистика");
        if(showStats)
        {
            GUILayout.Label(s.seedLabel);
            GUILayout.Label($"Отсечено массы {ops.removedMass:0.00}  ·  клеток {ops.removedCells}");
        }

        if (reg.warnings.Count > 0)
        {
            var oldc = GUI.contentColor;
            GUI.contentColor = new Color(1f, 0.8f, 0.2f);
            if (MenuControls.Button((showWarnings ? "v " : "> ") + "Предупреждения библиотеки (" + reg.warnings.Count + ")"))
                showWarnings = !showWarnings;
            if (showWarnings)
                for (int wi = 0; wi < reg.warnings.Count && wi < 12; wi++)
                    GUILayout.Label(reg.warnings[wi]);
            GUI.contentColor = oldc;
        }

        GUILayout.Space(6);
        var header=GUILayoutUtility.GetRect(1,32,GUILayout.ExpandWidth(true));
        XenoMenu.Section(header,"Материалы",GunPaint.Gold);
        GunPaint.Label(header.xMax-152,header.y,148,header.height,"1–0   ·   Z / X листать",GunPaint.Soft,13,false,TextAnchor.MiddleRight);
        var mt = library.materials;
        Rect row=default;
        for (int i=1;i<n;i++)
        {
            int col=(i-1)%2;
            if(col==0)row=GUILayoutUtility.GetRect(1,36,GUILayout.ExpandWidth(true));
            float step=(row.width+4)*.5f;
            var cell=new Rect(row.x+col*step,row.y+2,step-4,32);
            if(MenuControls.Key(cell,"",i==s.selected))s.selected=(byte)i;
            GunPaint.Box(cell.x+9,cell.y+7,12,18,RuleWidgets.Opaque(mt[i].color));
            string name=(i<=10?i%10+"  ":"")+mt[i].name;
            GunPaint.Label(cell.x+27,cell.y,cell.width-31,cell.height,name,
                i==s.selected?GunPaint.Gold:GunPaint.Text,13,i==s.selected);
        }

        if (s.selected >= mt.Count) s.selected = 1;

        GUILayout.EndScrollView();
        GUILayout.EndArea();
        GUI.matrix = previousMatrix;
    }
}
