using System;
using System.Linq;
using CellRules;
using UnityEngine;
using UnityEngine.UI;
using static RuleWidgets;

internal sealed class RuleCard
{
    static readonly string[] Triggers = { "Контакт X + Y", "Тик клетки X" };
    static readonly string[] Comparisons = { "Любое", "=", "≠", "<", "≤", ">", "≥" };
    static readonly string[] Directions = { "Любое", "Вверх", "Вниз", "Влево", "Вправо", "Вперёд", "Назад" };
    static readonly string[] Targets = { "Клетка X", "Клетка Y", "Свободная рядом", "Область" };
    static readonly string[] Actions = { "Сменить материал", "Прибавить к состоянию", "Вызвать функцию", "Задать состояние" };
    static readonly string[] States = { "Сохранить", "Задать", "Случайно", "Сбросить" };
    static readonly string[] Mass = { "Сохранить", "Перенести", "Создать", "Обнулить" };
    static readonly string[] NoSpace = { "Пропустить", "Вытеснить" };

    readonly RuleWidgets ui;
    readonly ScrollRect scroll;
    readonly Action<bool> changed;
    readonly Action redraw;
    MaterialLibrary library;
    Rule rule;
    string[] names;
    int tab;
    Action<string> displayErrors;

    internal RuleCard(RuleWidgets ui, ScrollRect scroll, Action<bool> changed, Action redraw)
    {
        this.ui = ui;
        this.scroll = scroll;
        this.changed = changed;
        this.redraw = redraw;
    }

    internal void Reset() => tab = 0;
    internal void Validate() => displayErrors?.Invoke(RuleBook.Validate(library, library.rules.IndexOf(rule)) ?? "");

    internal void Build(MaterialLibrary lib, Rule selected, Transform title, bool collapsed)
    {
        library = lib;
        rule = selected;
        names = lib.materials.Take(255).Select(m => m.name ?? "").ToArray();
        var status = ui.Message(title);
        displayErrors = message => ShowError(status, message);
        if (!collapsed)
        {
            var line = Row(title);
            ui.Choice(line, "Триггер", Triggers, (int)rule.trigger, i =>
            {
                rule.trigger = (RuleTrigger)i;
                if (rule.trigger == RuleTrigger.Tick) rule.materialY = "";
                else if (string.IsNullOrEmpty(rule.materialY)) rule.materialY = names.FirstOrDefault();
                changed(true);
            }, 185);
            var name = ui.Input(line, rule.name, "Название правила (необязательно)");
            name.onEndEdit.AddListener(value =>
            {
                if (name.wasCanceled || value == (rule.name ?? "")) return;
                rule.name = value;
                changed(false);
            });
            var pair = Row(scroll.content, 10);
            pair.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;
            Participant(pair, true);
            if (rule.trigger == RuleTrigger.Contact) Participant(pair, false);
            Sets();
        }
        Validate();
    }

    void Material(Transform parent, string current, Action<string> assign, bool invalid = false)
    {
        int index = Array.IndexOf(names, current);
        Color? color = index < 0 ? null : (Color?)library.materials[index].color;
        ui.Choice(parent, "Материал", names, index, i =>
        {
            assign(names[i]);
            changed(true);
        }, missing: current, invalid: invalid || string.IsNullOrEmpty(current), tint: color);
    }

    void Integer(Transform parent, int value, Action<int> set, float width = 0, int min = 0, int max = 255)
    {
        ui.Number(parent, value, n => { set((int)n); changed(false); }, width, true, min, max);
    }

    void Participant(Transform parent, bool isX)
    {
        string key = isX ? "X" : "Y";
        var c = isX ? rule.condX : rule.condY;
        string current = isX ? rule.materialX : rule.materialY;
        var box = ui.Box(parent, Panel);
        var layout = box.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = 0;
        layout.flexibleWidth = 1;
        var first = Row(box);
        ui.Label(first, key, 22, isX ? Accent : Blue, 20, true);
        bool duplicate = RuleBook.Validate(library, library.rules.IndexOf(rule))?.StartsWith("дубль") == true;
        Material(first, current, v =>
        {
            if (isX) rule.materialX = v;
            else rule.materialY = v;
        }, duplicate);
        var err = ui.Message(box);
        displayErrors += message =>
        {
            string local = message.StartsWith(key + ": ") ? message.Substring(3) : "";
            if (Array.IndexOf(names, current) < 0) local = "Выберите известный материал";
            if (c.maxMass > 0 && c.minMass > c.maxMass) local = "Минимальная масса больше максимальной";
            ShowError(err, local);
        };

        var mass = Row(box, 6);
        ui.Label(mass, "Масса от", 76, Muted);
        ui.Number(mass, c.minMass, n => { c.minMass = n; changed(false); }, min: 0);
        ui.Label(mass, "до", 22, Muted);
        ui.Number(mass, c.maxMass, n => { c.maxMass = n; changed(false); }, min: 0);
        ui.Label(mass, "0 = без лимита", 108, Muted, 14);
        var state = Row(box, 6);
        ui.Label(state, "Состояние", 90, Muted);
        ui.Choice(state, "Сравнение состояния", Comparisons, (int)c.stateOp,
            i => { c.stateOp = (CmpOp)i; changed(true); });
        if (c.stateOp != CmpOp.Any) Integer(state, c.stateValue, n => c.stateValue = n, 86);

        foreach (var space in c.spaces)
        {
            var chip = ui.Box(box, Tile, 8, 5);
            var pick = Row(chip, 6);
            ui.Label(pick, "Свободно", 78, Muted);
            ui.Choice(pick, "Направление", Directions, (int)space.direction,
                i => { space.direction = (Direction)i; changed(true); });
            ui.Button(pick, "×", () => { c.spaces.Remove(space); changed(true); }, 32, Control, Danger);
            var range = Row(chip, 6);
            ui.Label(range, "Радиус 1–7", 85, Muted, 14);
            Integer(range, space.radius, n => space.radius = n, min: 1, max: VoxelWorld.ChunkSize / 2 - 1);
            ui.Label(range, "Мест от", 62, Muted, 14);
            Integer(range, space.count, n => space.count = n, min: 1, max: 32767);
        }
        ui.Button(box, "+  Свободное место", () => { c.spaces.Add(new SpaceCondition()); changed(true); },
            bg: Tile, fg: Blue, height: 30);
    }

    double Total() => rule.sets.Sum(s => (double)s.weight);

    void Sets()
    {
        var box = ui.Box(scroll.content, Panel);
        var title = Row(box);
        ui.Label(title, "Наборы результатов", size: 18, bold: true);
        ui.Button(title, "+  Набор", () =>
        {
            tab = rule.sets.Count;
            rule.sets.Add(new ResultSet { weight = Mathf.Max(0, (float)(100 - Total())) });
            changed(true);
        }, 114, Selected, Accent);
        tab = Mathf.Clamp(tab, 0, Mathf.Max(0, rule.sets.Count - 1));
        RectTransform tabs = null;
        for (int i = 0; i < rule.sets.Count; i++)
        {
            if (i % 4 == 0) tabs = Row(box);
            int index = i;
            string tag = "Набор " + (i + 1);
            var set = rule.sets[i];
            var button = ui.Button(tabs, "", () => { tab = index; redraw(); },
                bg: index == tab ? Selected : Tile);
            displayErrors += message =>
            {
                bool invalid = message.StartsWith(tag + ":") || set.weight < 0 || set.weight > 100;
                button.text = (invalid ? "!  " : "") + tag + "  ·  " + Format(set.weight) + "%";
                button.color = invalid ? Danger : index == tab ? Accent : Ink;
            };
        }
        if (rule.sets.Count == 0)
        {
            ui.Label(box, "Нет наборов. Правило ничего не делает.", color: Muted);
            return;
        }
        var active = rule.sets[tab];
        var edit = Row(box);
        ui.Label(edit, "Вес, %", 60, Muted);
        var weight = ui.Number(edit, active.weight, n => { active.weight = n; changed(false); }, 94, min: 0, max: 100);
        ui.Label(edit, "Выбирается только один набор", color: Muted);
        ui.Button(edit, "Удалить набор", () => ui.Pick("Удалить набор и все строки?",
            new[] { "Удалить", "Отмена" }, -1, index =>
            {
                if (index != 0) return;
                rule.sets.Remove(active);
                changed(true);
            }), 142, Tile, Danger);
        var bar = Node(box, "Веса наборов");
        Size(bar, 0, 5);
        ui.Paint(bar, Control);
        var fill = Node(bar, "Сумма");
        Fill(fill);
        var highlight = ui.Paint(fill, Accent);
        var summary = ui.Label(box, "");
        displayErrors += _ =>
        {
            double total = Total();
            bool over = total > 100.00001;
            fill.anchorMax = new Vector2(Mathf.Clamp01((float)total / 100f), 1);
            highlight.color = summary.color = over ? Danger : Accent;
            weight.textComponent.color = over || active.weight < 0 || active.weight > 100 ? Danger : Ink;
            summary.text = "Сумма весов: " + Format((float)total) + "%    ·    " +
                (over ? "Уменьшите веса до 100%" : "Без действия: " + Format(Mathf.Max(0, (float)(100 - total))) + "%");
        };
        var rows = Row(scroll.content);
        ui.Label(rows, "Действия по порядку", size: 17, bold: true);
        ui.Label(rows, "Перетащите за  ≡     ·     Шансы независимы", 338, Muted);
        for (int i = 0; i < active.results.Count; i++) Result(active, i);
        ui.Button(scroll.content, "+  Добавить результат", () =>
        {
            active.results.Add(new RuleResult { material = rule.materialX });
            changed(true);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 0;
        }, bg: Selected, fg: Accent, height: 40);
    }

    void Result(ResultSet set, int index)
    {
        var r = set.results[index];
        var box = ui.Box(scroll.content, Panel);
        var top = Row(box);
        var grip = ui.Label(top, "≡", 28, Accent, 25, true);
        grip.raycastTarget = true;
        var slot = box.gameObject.AddComponent<RuleRowDrop>();
        slot.index = index;
        slot.set = set;
        var handle = grip.gameObject.AddComponent<RuleRowDrag>();
        handle.Bind(slot, scroll, () => changed(true));
        ui.Label(top, (index + 1).ToString(), 24, Muted, 16, true);
        ui.Choice(top, "Цель", Targets, (int)r.target, i =>
        {
            r.target = (ResultTarget)i;
            changed(true);
        }, 175, invalid: rule.trigger == RuleTrigger.Tick && r.target == ResultTarget.Y);
        ui.Choice(top, "Действие", Actions, (int)r.action, i =>
        {
            if ((ResultAction)i == r.action) return;
            r.action = (ResultAction)i;
            r.stateMin = r.action == ResultAction.AddState ? 1 : 0;
            r.stateMode = r.action == ResultAction.SetState ? StateSetMode.Set : StateSetMode.Reset;
            if (r.action == ResultAction.Call && !RuleBook.TryGetFn(r.function, out _))
            {
                var first = RuleBook.AllFuncs.FirstOrDefault();
                if (first != null) SetFunction(r, first);
            }
            changed(true);
        });
        ui.Label(top, "Шанс, %", 68, Muted);
        ui.Number(top, r.chance * 100, v => { r.chance = v / 100; changed(false); }, 88, min: 0, max: 100);
        ui.Button(top, "×", () => { set.results.RemoveAt(index); changed(true); }, 34, Tile, Danger);

        var problem = ui.Message(box);
        string tag = $"Набор {tab + 1}: строка {index + 1}: ";
        displayErrors += message =>
        {
            string local = message.StartsWith(tag) ? message.Substring(tag.Length) : null;
            if (r.action == ResultAction.Call && !RuleBook.TryGetFn(r.function, out _))
                local = "Неизвестная функция: " + r.function;
            if (r.action == ResultAction.SetMaterial && Array.IndexOf(names, r.material) < 0)
                local = "Неизвестный материал: " + r.material;
            ShowError(problem, local);
            grip.color = string.IsNullOrEmpty(local) ? Accent : Danger;
        };

        bool spawn = r.action == ResultAction.Call && r.function == "Spawn";
        bool explode = r.action == ResultAction.Call && r.function == "Explode";
        bool free = r.target == ResultTarget.FreeNeighbor;
        // У Spawn радиус и направление задаёт сама функция, у Explode есть свой радиус взрыва.
        if (!spawn && (free || (r.target == ResultTarget.Area && !explode)))
        {
            var target = Row(box);
            ui.Label(target, "Радиус 1–32", 98, Muted);
            Integer(target, r.radius, n => r.radius = n, 72, 1, 32);
            if (free)
            {
                ui.Label(target, "Направление", 105, Muted);
                ui.Choice(target, "Направление", Directions, (int)r.direction,
                    i => { r.direction = (Direction)i; changed(true); });
            }
        }

        bool material = r.action == ResultAction.SetMaterial;
        if (r.action == ResultAction.Call) material = Function(box, r);
        if (material)
        {
            var line = Row(box);
            ui.Label(line, "Материал", 88, Muted);
            Material(line, r.material, v => r.material = v);
            ui.Label(line, "Масса", 56, Muted);
            ui.Choice(line, "Что сделать с массой", Mass, (int)r.mass, i =>
            {
                r.mass = (MassMode)i;
                if (r.mass == MassMode.Create && r.amount == 0) r.amount = 1;
                changed(true);
            }, 156);
            if (r.mass == MassMode.Move || r.mass == MassMode.Create)
            {
                ui.Label(line, r.mass == MassMode.Move ? "0 = вся" : "Масса", 64, Muted, 14);
                ui.Number(line, r.amount, n => { r.amount = n; changed(false); }, 82, min: 0);
                if (r.mass == MassMode.Move)
                    ui.Label(box, r.target == ResultTarget.X && !spawn
                        ? "Источник массы: Y" : "Источник массы: X", color: Muted, size: 14);
            }
        }
        if (r.action == ResultAction.AddState)
        {
            var add = Row(box);
            ui.Label(add, "Приращение состояния (от −255 до 255)", color: Muted);
            Integer(add, r.stateMin, n => r.stateMin = n, 105, -255);
        }
        if (material || r.action == ResultAction.SetState)
        {
            var st = Row(box);
            ui.Label(st, "Состояние", 90, Muted);
            ui.Choice(st, "Состояние результата", States, (int)r.stateMode, i =>
            {
                r.stateMode = (StateSetMode)i;
                if (r.stateMode == StateSetMode.Random && r.stateMax < r.stateMin) r.stateMax = r.stateMin;
                changed(true);
            }, 154);
            bool random = r.stateMode == StateSetMode.Random;
            if (r.stateMode == StateSetMode.Set || random)
            {
                ui.Label(st, random ? "От" : "0–255", 54, Muted);
                Integer(st, r.stateMin, n => r.stateMin = n, 74);
                if (random)
                {
                    ui.Label(st, "до", 22, Muted);
                    Integer(st, r.stateMax, n => r.stateMax = n, 74);
                }
            }
        }
        if ((free && !explode) || spawn)
        {
            var line = Row(box);
            ui.Label(line, "Если нет места", 126, Muted);
            ui.Choice(line, "Если нет места", NoSpace, (int)r.noSpace,
                i => { r.noSpace = (NoSpaceMode)i; changed(true); }, 176);
        }
    }

    static void SetFunction(RuleResult result, FuncInfo function)
    {
        result.function = function.name;
        result.args = (float[])function.defaults.Clone();
    }

    bool Function(Transform box, RuleResult row)
    {
        var funcs = RuleBook.AllFuncs.ToArray();
        var line = Row(box);
        ui.Label(line, "Функция", 88, Muted);
        ui.Choice(line, "Функция", funcs.Select(f => f.name).ToArray(),
            Array.FindIndex(funcs, f => f.name == row.function), i =>
            {
                if (funcs[i].name == row.function) return;
                SetFunction(row, funcs[i]);
                changed(true);
            }, missing: row.function);
        if (!RuleBook.TryGetFn(row.function, out var fn)) return false;
        if (fn.defaults.Length > 0)
            ui.Button(line, "По умолчанию", () => { SetFunction(row, fn); changed(true); }, 146, Tile, Blue);
        // До первой правки короткий args остаётся как есть: отсутствующие значения берутся из реестра.
        var values = (float[])fn.defaults.Clone();
        if (row.args != null) Array.Copy(row.args, values, Math.Min(row.args.Length, values.Length));
        RectTransform args = null;
        for (int i = 0; i < values.Length; i++)
        {
            if (i % 2 == 0) args = Row(box, 12);
            int index = i;
            var pair = Row(args, 6);
            Size(pair, 0, 34);
            ui.Label(pair, fn.paramNames[i], 160, Muted, 14);
            void Put(float v, bool rebuild)
            {
                values[index] = v;
                row.args = values;
                changed(rebuild);
            }
            if (fn.choices[i] != null)
                ui.Choice(pair, fn.paramNames[i], fn.choices[i], (int)values[i], k => Put(k, true));
            else
                ui.Number(pair, values[i], v => Put(v, false), integer: fn.types[i] == ParamType.Integer);
        }
        return fn.needsMaterial;
    }
}
