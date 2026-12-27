using System;
using System.Collections.Generic;
using System.IO;
using CellRules;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using static RuleWidgets;

// Модальное окно живёт отдельно от IMGUI. Оно меняет только библиотеку, не таблицы симуляции.
internal sealed class RuleEditor : MonoBehaviour
{
    RuleWidgets ui;
    RuleCard card;
    TMP_FontAsset ownedFont;
    Action notify;
    Action<int> selectBrush;
    MaterialLibrary library;
    Rule selected;
    string filter;
    TMP_InputField search;
    ScrollRect materials, rules, detail;
    TMP_Text ruleCount, materialFilter;
    TMP_Text heading, materialTab, ruleTab, addRule, addMaterial, materialCount, kindFilter;
    Image selectedSwatch;
    bool editingMaterials, materialDirty;
    int materialIndex, kindIndex;
    TMP_Text fileStatus;
    readonly Dictionary<int, TMP_Text> entries = new Dictionary<int, TMP_Text>();
    bool collapsed;
    GameObject ownedEvents;
    InputSystemUIInputModule input;
    BaseInputModule previous;

    internal static RuleEditor Create(Action notify, Action<int> selectBrush, out string error)
    {
        error = null;
        if (TMP_Settings.instance == null)
        {
            error = "Нужны ресурсы текста. В Unity выберите Window > TextMeshPro > Import TMP Essential Resources.";
            return null;
        }
        var font = TMP_Settings.defaultFontAsset;
        TMP_FontAsset dynamicFont = null;
        if (font == null || !font.HasCharacter('Я', true, true))
        {
            bool mac = Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer;
            dynamicFont = TMP_FontAsset.CreateFontAsset(mac ? "Arial" : "Segoe UI", "Regular", 48)
                       ?? TMP_FontAsset.CreateFontAsset(mac ? "Segoe UI" : "Arial", "Regular", 48);
            font = dynamicFont;
        }
        if (font == null || !font.HasCharacter('Я', true, true))
        {
            error = "Назначьте шрифт TMP с кириллицей в Project Settings > TextMesh Pro.";
            Destroy(dynamicFont);
            return null;
        }

        var root = new GameObject("Материалы и реакции", typeof(RectTransform), typeof(Canvas));
        root.SetActive(false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = new Vector2(1152, 700);
        root.AddComponent<GraphicRaycaster>();
        var editor = root.AddComponent<RuleEditor>();
        editor.ownedFont = dynamicFont;
        editor.notify = notify;
        editor.selectBrush = selectBrush;
        editor.ui = new RuleWidgets(root.transform, font);
        editor.BuildWindow();
        return editor;
    }

    void BuildWindow()
    {
        var shade = Node(transform, "Затемнение");
        Fill(shade);
        shade.gameObject.AddComponent<Image>().color = new Color(.015f, .03f, .06f, .83f);
        var frame = ui.Box(shade, Background, 16, 12);
        Fill(frame, 24, 20);
        var top = Row(frame, 12);
        heading = ui.Label(top, "", 0, Ink, 25, true);
        materialTab = ui.Button(top, "Материалы", () => Switch(true), 128);
        ruleTab = ui.Button(top, "Реакции", () => Switch(false), 112);
        ui.Button(top, "Библиотека", Files, 122);
        ui.Button(top, "Закрыть   ×", Close, 112);
        fileStatus = ui.Message(frame);
        ShowError(fileStatus, "");
        var body = Row(frame, 14);
        Size(body, 0, -1);
        var nav = ui.Box(body, Panel, 12, 9);
        Size(nav, 274, -1);
        search = ui.Input(nav, "", "Поиск материалов и правил");
        search.onValueChanged.AddListener(_ =>
        {
            RefreshMaterials();
            if (!editingMaterials) RefreshRules();
            materials.content.anchoredPosition = rules.content.anchoredPosition = Vector2.zero;
        });
        materialFilter = ui.Button(nav, "Все материалы", () => Filter(null), 0, Selected, Accent, left: true);
        kindFilter = ui.Button(nav, "Все типы", PickKind, 0, Selected, Accent, left: true);
        materialCount = ui.Label(nav, "", 0, Muted, 16, true);
        materials = ui.Scroll(nav, -1, 4);
        ruleCount = ui.Label(nav, "Правила", 0, Muted, 16, true);
        rules = ui.Scroll(nav, -2);
        addRule = ui.Button(nav, "+  Новое правило", AddRule, 0, Accent, Background, 38);
        addMaterial = ui.Button(nav, "+  Новый материал", () => InsertMaterial(null), 0, Accent, Background, 38);
        detail = ui.Scroll(body, -1, 12);
        card = new RuleCard(ui, detail, Changed, DrawCard);
    }

    void Files()
    {
        string path = Path.Combine(Application.persistentDataPath, "materials-v1.json");
        ui.Pick("Библиотека материалов и реакций", new[] { "Сохранить JSON", "Загрузить JSON" }, -1, index =>
        {
            bool load = index == 1;
            if (!load && !File.Exists(path)) { Transfer(path, false); return; }
            ui.Pick(load ? "Заменить текущую библиотеку?" : "Перезаписать сохранение?",
                new[] { load ? "Загрузить" : "Сохранить", "Отмена" }, -1,
                choice => { if (choice == 0) Transfer(path, load); });
        });
    }

    void Transfer(string path, bool load)
    {
        try
        {
            if (load)
            {
                library.ImportJson(File.ReadAllText(path));
                selected = library.rules.Find(r => r != null);
                Switch(editingMaterials);
                notify();
            }
            else
            {
                string temp = path + ".tmp";
                File.WriteAllText(temp, library.ExportJson());
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            fileStatus.color = Accent;
            ShowError(fileStatus, (load ? "Загружено: " : "Сохранено: ") + path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is FormatException || ex is NotSupportedException)
        {
            fileStatus.color = Danger;
            ShowError(fileStatus, ex.Message);
        }
    }

    void EnableEvents()
    {
        var events = EventSystem.current;
        if (events == null)
        {
            if (ownedEvents == null)
            {
                ownedEvents = new GameObject("События конструктора", typeof(EventSystem), typeof(InputSystemUIInputModule));
                ownedEvents.transform.SetParent(transform, false);
            }
            ownedEvents.SetActive(true);
            return;
        }
        if (events.gameObject == ownedEvents) return;
        previous = events.currentInputModule;
        input = events.GetComponent<InputSystemUIInputModule>();
        if (previous == input) previous = null;
        if (previous != null) previous.enabled = false;
        if (input == null) input = events.gameObject.AddComponent<InputSystemUIInputModule>();
        else if (!input.enabled) input.enabled = true;
        else input = null; // Модуль сцены уже был включён, при закрытии не трогаем.
    }

    internal void Open(MaterialLibrary source, int brush, bool showMaterials)
    {
        library = source;
        materialIndex = Mathf.Clamp(brush, 1, Mathf.Min(255, library.materials.Count) - 1);
        if (selected == null || !library.rules.Contains(selected)) selected = library.rules.Find(r => r != null);
        gameObject.SetActive(true);
        EnableEvents();
        ShowError(fileStatus, "");
        Switch(showMaterials);
    }

    void Switch(bool showMaterials, string related = null)
    {
        editingMaterials = showMaterials;
        heading.text = showMaterials ? "Редактор материалов" : "Конструктор реакций";
        void Tab(TMP_Text label, bool active)
        {
            label.color = active ? Accent : Ink;
            label.GetComponentInParent<Button>().image.color = active ? Selected : Control;
        }
        Tab(materialTab, showMaterials);
        Tab(ruleTab, !showMaterials);
        materialFilter.transform.parent.gameObject.SetActive(!showMaterials);
        ruleCount.gameObject.SetActive(!showMaterials);
        rules.gameObject.SetActive(!showMaterials);
        addRule.transform.parent.gameObject.SetActive(!showMaterials);
        kindFilter.transform.parent.gameObject.SetActive(showMaterials);
        materialCount.gameObject.SetActive(showMaterials);
        addMaterial.transform.parent.gameObject.SetActive(showMaterials);
        ((TMP_Text)search.placeholder).text = showMaterials ? "Поиск материалов" : "Поиск материалов и правил";
        ResetFilter();
        if (showMaterials) ShowMaterial(materialIndex);
        else if (related != null)
        {
            Filter(related);
            ShowRule(library.rules.Find(r => Uses(r, related)));
        }
        else ShowRule(selected ?? library.rules.Find(r => r != null));
    }

    internal void Close()
    {
        if (!isActiveAndEnabled) return;
        var events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null &&
            events.currentSelectedGameObject.transform.IsChildOf(transform))
            events.SetSelectedGameObject(null);
        FlushMaterial();
        ui.Dismiss();
        if (ownedEvents != null) ownedEvents.SetActive(false);
        if (input != null) input.enabled = false;
        if (previous != null) previous.enabled = true;
        input = null;
        previous = null;
        gameObject.SetActive(false);
    }

    void Update()
    {
        // При перетаскивании меняется образец, но таблицы и меши мира
        // перестраиваются один раз при отпускании бегунка.
        if (materialDirty && (Mouse.current == null || !Mouse.current.leftButton.isPressed)) FlushMaterial();
    }

    // Пока мир читает ввод в Update, редактор ещё открыт и Esc не переключит паузу.
    void LateUpdate()
    {
        if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
        var focus = EventSystem.current?.currentSelectedGameObject;
        if (focus != null && focus.TryGetComponent<TMP_InputField>(out var field))
        {
            if (field.isFocused) return;
            if (field.wasCanceled)
            {
                EventSystem.current.SetSelectedGameObject(null);
                return;
            }
        }
        if (!ui.Dismiss()) Close();
    }

    void OnDestroy()
    {
        ui?.Dispose();
        if (ownedFont != null)
        {
            foreach (var atlas in ownedFont.atlasTextures) Destroy(atlas);
            Destroy(ownedFont.material);
            Destroy(ownedFont);
        }
    }

    bool Matches(string value) => (value ?? "").IndexOf(search.text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

    void ResetFilter()
    {
        search.SetTextWithoutNotify("");
        filter = null;
        kindIndex = 0;
        kindFilter.text = "Все типы";
        materialFilter.text = "Все материалы";
        if (!editingMaterials) RefreshMaterials();
        materials.content.anchoredPosition = rules.content.anchoredPosition = Vector2.zero;
    }

    void FlushMaterial()
    {
        if (!materialDirty) return;
        materialDirty = false;
        notify();
    }

    void PickKind()
    {
        var kinds = new string[MaterialCard.Kinds.Length + 1];
        kinds[0] = "Все типы";
        MaterialCard.Kinds.CopyTo(kinds, 1);
        ui.Pick("Тип материала", kinds, kindIndex, i =>
        {
            kindIndex = i;
            kindFilter.text = i == 0 ? kinds[i] : "Тип: " + kinds[i];
            RefreshMaterials();
            materials.content.anchoredPosition = Vector2.zero;
        });
    }

    void ShowMaterial(int index)
    {
        materialIndex = index;
        detail.StopMovement();
        detail.content.anchoredPosition = Vector2.zero;
        RefreshMaterials();
        DrawMaterial();
        if (selectedSwatch == null) return;
        selectBrush(index);
        Canvas.ForceUpdateCanvases();
        var row = (RectTransform)selectedSwatch.transform.parent;
        float y = -row.anchoredPosition.y;
        float top = materials.content.anchoredPosition.y;
        float height = materials.viewport.rect.height;
        materials.StopMovement();
        materials.content.anchoredPosition = new Vector2(0, Mathf.Max(0, Mathf.Clamp(top,
            y + row.rect.height * .5f - height, y - row.rect.height * .5f)));
    }

    void DrawMaterial()
    {
        Clear(detail.content);
        if (materialIndex < 1 || materialIndex >= library.materials.Count)
        {
            ui.Label(detail.content, "Добавьте первый материал", size: 20, bold: true);
            return;
        }
        var mat = library.materials[materialIndex];
        var view = new MaterialCard(ui, library, mat, () => materialDirty = true,
            DrawMaterial, RefreshMaterials, color => { if (selectedSwatch != null) selectedSwatch.color = color; });
        view.Build(detail.content, () => InsertMaterial(mat), () => Switch(false, mat.name),
            library.rules.FindAll(r => Uses(r, mat.name)).Count);
    }

    void InsertMaterial(MatDef original)
    {
        int id = library.materials.Count;
        if (id >= 255) return;
        var mat = original == null
            ? new MatDef { density = 2f, color = Color.HSVToRGB((id * .618034f) % 1, .55f, .9f) }
            : JsonUtility.FromJson<MatDef>(JsonUtility.ToJson(original));
        mat.id = id;
        if (original != null) { mat.exposure = original.Contact; mat.exposure.custom = true; }
        string stem = original == null ? "Material" + id : original.name + "Copy";
        mat.name = stem;
        for (int suffix = 2; library.materials.Exists(m => m.name == mat.name); suffix++)
            mat.name = stem + suffix;
        library.materials.Add(mat);
        ResetFilter();
        ShowMaterial(id);
        notify();
    }

    void Filter(string name)
    {
        filter = name;
        materialFilter.text = filter == null ? "Все материалы" : "×   Фильтр: " + filter;
        RefreshMaterials();
        RefreshRules();
        rules.content.anchoredPosition = Vector2.zero;
    }

    void RefreshMaterials()
    {
        Clear(materials.content);
        selectedSwatch = null;
        int count = 0;
        int limit = Mathf.Min(255, library.materials.Count);
        for (int i = editingMaterials ? 1 : 0; i < limit; i++)
        {
            int index = i;
            var mat = library.materials[i];
            if (!Matches(mat.name) || (kindIndex != 0 && (int)mat.kind != kindIndex)) continue;
            count++;
            bool active = editingMaterials ? i == materialIndex : filter == mat.name;
            var row = Row(materials.content);
            var swatch = Node(row, "Образец");
            Size(swatch, 20, 20);
            var image = ui.Paint(swatch, Opaque(mat.color));
            if (active && editingMaterials) selectedSwatch = image;
            ui.Button(row, mat.name, () =>
            {
                if (editingMaterials) ShowMaterial(index);
                else Filter(filter == mat.name ? null : mat.name);
            }, 0, active ? Selected : Tile, active ? Accent : Ink, editingMaterials ? 36 : 30, true);
        }
        if (count == 0) ui.Label(materials.content, "Нет подходящих материалов", color: Muted);
        if (!editingMaterials) return;
        materialCount.text = $"Материалы   {count} / {limit - 1}";
        addMaterial.text = limit < 255 ? "+  Новый материал" : "Достигнут лимит: 255";
        addMaterial.transform.parent.GetComponent<Button>().interactable = limit < 255;
    }

    static bool Uses(Rule rule, string name)
    {
        if (rule == null) return false;
        if (rule.materialX == name || (rule.trigger == RuleTrigger.Contact && rule.materialY == name)) return true;
        foreach (var set in rule.sets)
            foreach (var row in set.results)
                if (row.material == name && (row.action == ResultAction.SetMaterial ||
                    (row.action == ResultAction.Call && RuleBook.TryGetFn(row.function, out var f) && f.needsMaterial)))
                    return true;
        return false;
    }

    internal static string Pair(Rule rule) => rule.trigger == RuleTrigger.Tick
        ? rule.materialX + "  ·  тик" : rule.materialX + "  +  " + rule.materialY;

    void RefreshRules()
    {
        Clear(rules.content);
        entries.Clear();
        for (int i = 0; i < library.rules.Count; i++)
        {
            var rule = library.rules[i];
            if (rule == null || (!Matches(Pair(rule)) && !Matches(rule.name))) continue;
            if (filter != null && !Uses(rule, filter)) continue;
            var entry = ui.Button(rules.content, "", () => ShowRule(rule), 0,
                rule == selected ? Selected : Tile, height: 40, left: true);
            entries.Add(i, entry);
        }
        ruleCount.text = $"Правила   {entries.Count} / {library.rules.Count}";
        if (entries.Count == 0) ui.Label(rules.content, "Нет подходящих правил", color: Muted);
        RefreshStatus();
    }

    void RefreshStatus()
    {
        foreach (var pair in entries)
        {
            var rule = library.rules[pair.Key];
            bool error = !string.IsNullOrEmpty(RuleBook.Validate(library, pair.Key));
            string prefix = (error ? "!  " : "") + (rule.enabled ? "" : "Выкл.  ");
            pair.Value.text = prefix + (string.IsNullOrEmpty(rule.name) ? Pair(rule) : rule.name);
            pair.Value.color = error ? Danger : !rule.enabled ? Muted : rule == selected ? Accent : Ink;
        }
    }

    void AddRule()
    {
        var first = library.materials.Find(m => m.id != 0 && !string.IsNullOrEmpty(m.name));
        string x = filter ?? first?.name;
        string y = library.materials.Find(m => m.id != 0 && m.name != x && !library.rules.Exists(r =>
            r != null && r.enabled && r.trigger == RuleTrigger.Contact &&
            ((r.materialX == x && r.materialY == m.name) || (r.materialY == x && r.materialX == m.name))))?.name ?? x;
        var rule = new Rule { materialX = x, materialY = y, sets = { new ResultSet() } };
        Insert(rule);
    }

    void Insert(Rule rule)
    {
        library.rules.Add(rule);
        ResetFilter();
        ShowRule(rule);
        Canvas.ForceUpdateCanvases();
        rules.verticalNormalizedPosition = 0;
        notify();
    }

    void Clone()
    {
        var copy = JsonUtility.FromJson<Rule>(JsonUtility.ToJson(selected));
        copy.name = (string.IsNullOrWhiteSpace(copy.name) ? Pair(copy) : copy.name) + " · копия";
        copy.enabled = false;
        Insert(copy);
    }

    void DeleteRule()
    {
        int index = library.rules.IndexOf(selected);
        library.rules.RemoveAt(index);
        ShowRule(library.rules.Count == 0 ? null : library.rules[Mathf.Min(index, library.rules.Count - 1)]);
        notify();
    }

    void ShowRule(Rule rule)
    {
        selected = rule;
        collapsed = false;
        card.Reset();
        detail.StopMovement();
        detail.content.anchoredPosition = Vector2.zero;
        RefreshRules();
        DrawCard();
    }

    void Changed(bool rebuild)
    {
        notify();
        if (rebuild)
        {
            RefreshRules();
            DrawCard();
        }
        else
        {
            // При потере фокуса не пересоздаём поля: следующий клик уже может быть в соседнем поле.
            RefreshStatus();
            card.Validate();
        }
    }

    void DrawCard()
    {
        var body = detail.content;
        Clear(body);
        if (selected == null)
        {
            var empty = ui.Box(body, Panel, 20);
            ui.Label(empty, filter == null ? "Добавьте первое правило" : "Нет реакций для " + filter, size: 22, bold: true);
            ui.Label(empty, "Выберите материал слева или создайте новую пару.", color: Muted);
            ui.Button(empty, "+  Новое правило", AddRule, bg: Selected, fg: Accent);
            return;
        }
        var title = ui.Box(body, Panel);
        var tools = Row(title);
        ui.Label(tools, Pair(selected), 0, Ink, 20, true);
        ui.Button(tools, selected.enabled ? "Включено" : "Выключено",
            () => { selected.enabled = !selected.enabled; Changed(true); },
            106, selected.enabled ? Selected : Control, selected.enabled ? Accent : Muted);
        ui.Button(tools, "Клонировать", Clone, 120);
        ui.Button(tools, collapsed ? "Развернуть" : "Свернуть", () =>
        {
            collapsed = !collapsed;
            DrawCard();
        }, 106);
        ui.Button(tools, "Удалить", () => ui.Pick("Удалить правило?", new[] { "Удалить", "Отмена" }, -1,
            i => { if (i == 0) DeleteRule(); }), 84, Error, Danger);
        if (selected.trigger == RuleTrigger.Contact)
            ui.Button(title, selected.worldOnly ? "Внешний слой • выключено" : "Внешний слой • разрешить совместимые реакции",
                () => { selected.worldOnly = !selected.worldOnly; Changed(true); });
        card.Build(library, selected, title, collapsed);
    }
}
