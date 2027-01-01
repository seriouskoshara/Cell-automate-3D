using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static RuleWidgets;

internal sealed class MaterialCard
{
    // Пустота зарезервирована за Air с ID 0. Другие ID менять нельзя.
    internal static readonly string[] Kinds = { "Газ", "Эффект", "Жидкость", "Порошок", "Твёрдое", "Растение", "Ткань" };
    static readonly string[] States = { "Нет", "Таймер", "Заряд", "Направление" };
    static readonly string[] Merges = { "Среднее по массе", "Максимум", "Минимум", "Своё", "Чужое" };
    static readonly Color[] Channels = { new Color32(244, 122, 116, 255), Accent, Blue };
    static readonly string[] ChannelNames = { "Красный", "Зелёный", "Синий" };

    readonly RuleWidgets ui;
    readonly MaterialLibrary library;
    readonly MatDef mat;
    readonly Action notify, notifyStains, redraw, refreshList;
    readonly Action<Color> preview;
    Image swatch;
    TMP_Text title;
    RectTransform decay;

    internal MaterialCard(RuleWidgets ui, MaterialLibrary library, MatDef mat,
        Action notify, Action notifyStains, Action redraw, Action refreshList, Action<Color> preview)
    {
        this.ui = ui;
        this.library = library;
        this.mat = mat;
        this.notify = notify;
        this.notifyStains = notifyStains;
        this.redraw = redraw;
        this.refreshList = refreshList;
        this.preview = preview;
    }

    internal void Build(Transform parent, Action clone, Action reactions, int related)
    {
        var header = ui.Box(parent, Panel);
        var tools = Row(header, 10);
        var sample = Node(tools, "Цвет материала");
        Size(sample, 34, 34);
        swatch = ui.Paint(sample, Opaque(mat.color));
        title = ui.Label(tools, mat.name, size: 21, bold: true);
        ui.Label(tools, "ID " + mat.id, 64, Muted);
        ui.Button(tools, $"Реакции ({related})", reactions, 138, Selected, Accent);
        var copy = ui.Button(tools, "Клонировать", clone, 128);
        copy.GetComponentInParent<Button>().interactable = library.materials.Count < 255;
        var identity = Row(header, 16);
        NameField(Half(identity), header);
        var kind = Half(identity);
        ui.Label(kind, "Тип материала", 134, Muted);
        ui.Choice(kind, "Тип материала", Kinds, (int)mat.kind - 1, i =>
        {
            mat.kind = (MatKind)(i + 1);
            refreshList();
            ChangedLayout();
        });
        Appearance(parent);
        if (mat.kind == MatKind.Liquid) Stains(parent);
        Surface(parent);
        if (mat.kind != MatKind.Cloth) Fragments(parent);
        Physics(parent);
        ActorEffects(parent);
        StateAndDecay(parent);
    }

    void ChangedLayout()
    {
        notify();
        redraw();
    }

    static RectTransform Half(Transform parent)
    {
        var half = Row(parent);
        var layout = half.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = 0;
        layout.flexibleWidth = 1;
        return half;
    }

    static (RectTransform left, RectTransform right) Columns(Transform parent)
    {
        var pair = Row(parent, 22);
        pair.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperLeft;
        return (Column(Half(pair), 6), Column(Half(pair), 6));
    }

    void NameField(Transform parent, Transform header)
    {
        ui.Label(parent, "Название", 88, Muted);
        var input = ui.Input(parent, mat.name, "Имя материала");
        var error = ui.Message(header);
        string Validate(string value)
        {
            string name = value.Trim();
            if (name.Length == 0) return "Название не может быть пустым";
            return library.materials.Exists(m => m != mat && m.name == name)
                ? "Материал с таким названием уже есть" : "";
        }
        ShowError(error, Validate(mat.name ?? ""));
        input.onValueChanged.AddListener(s => ShowError(error, Validate(s)));
        input.onEndEdit.AddListener(s =>
        {
            string name = s.Trim();
            if (!input.wasCanceled && name != mat.name && Validate(name) == "")
            {
                string old = mat.name;
                if (mat.kind == MatKind.Liquid) mat.stainMode = mat.Stains;
                if (!mat.exposure.custom) { mat.exposure = mat.Contact; mat.exposure.custom = true; }
                mat.name = name;
                if (!string.IsNullOrEmpty(old))
                {
                    foreach (var other in library.materials)
                        if (other.decayInto == old) other.decayInto = name;
                    library.CascadeRules(old, name);
                }
                title.text = name;
                if (decay) DecayChoice();
                refreshList();
                notify();
            }
            input.SetTextWithoutNotify(mat.name);
            ShowError(error, input.wasCanceled ? "" : Validate(name));
        });
    }

    void Appearance(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var top = Row(box);
        ui.Label(top, "Внешний вид", size: 18, bold: true);
        var (left, right) = Columns(box);
        ColorFields(ui, top, left, () => mat.color, color =>
        {
            mat.color = color;
            swatch.color = Opaque(color);
            preview(swatch.color);
            notify();
        });
        Range(right, "Разброс цвета", () => mat.colorVariation, v => mat.colorVariation = v);
        Range(right, "Размер элемента", () => mat.size, v => mat.size = v, min: .2f);
        Range(right, "Свечение", () => mat.glow, v => mat.glow = v, 3);
    }

    void Stains(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var top = Row(box, 10);
        ui.Label(top, "Следы на поверхностях", 240, size: 18, bold: true);
        ui.Choice(top, "Следы на поверхностях",
            new[] { "Выключены", "Мокрость", "Цвет жидкости", "Свой цвет" }, (int)mat.Stains - 1, i =>
        {
            mat.stainMode = (StainMode)(i + 1);
            notifyStains();
            redraw();
        });
        if (mat.Stains == StainMode.Wet)
        {
            ui.Range(box, "Сила мокрости", () => mat.Wetness, v => { mat.wetness = v; notifyStains(); }, .05f, 1);
            ui.Label(box, "Поверхность темнеет и блестит, сохраняя свой оттенок.", color: Muted);
        }
        else if (mat.Stains == StainMode.Custom)
        {
            var sample = Node(top, "Цвет следа");
            Size(sample, 30, 30);
            var chip = ui.Paint(sample, Opaque(mat.stainColor));
            ColorFields(ui, top, box, () => mat.stainColor, color =>
            {
                mat.stainColor = chip.color = Opaque(color);
                notifyStains();
            });
        }
    }

    internal static void ColorFields(RuleWidgets ui, Transform top, Transform sliders, Func<Color> read, Action<Color> write)
    {
        ui.Label(top, "HEX", 38, Muted);
        string Hex() => "#" + ColorUtility.ToHtmlStringRGB(read());
        var hex = ui.Input(top, Hex(), "#RRGGBB", 112);
        Action sync = null;
        void SetColor(Color color)
        {
            color.a = read().a;
            write(color);
            hex.SetTextWithoutNotify(Hex());
        }
        for (int index = 0; index < 3; index++)
        {
            int channel = index;
            sync += ui.Range(sliders, ChannelNames[index], () => read()[channel], v =>
            {
                Color color = read();
                color[channel] = v;
                SetColor(color);
            }, 0, 1, tint: Channels[index]);
        }
        bool Parse(string s, out Color color)
        {
            string value = s.Trim().TrimStart('#');
            color = default;
            return value.Length == 6 && ColorUtility.TryParseHtmlString("#" + value, out color);
        }
        hex.onValueChanged.AddListener(s => hex.image.color = Parse(s, out _) ? Background : Error);
        hex.onEndEdit.AddListener(s =>
        {
            if (!hex.wasCanceled && s != Hex() && Parse(s, out var color))
            {
                SetColor(color);
                sync();
            }
            hex.SetTextWithoutNotify(Hex());
            hex.image.color = Background;
        });
    }

    void Range(Transform parent, string name, Func<float> read, Action<float> set,
        float max = 1, float min = 0, bool integer = false)
    {
        ui.Range(parent, name, read, v => { set(v); notify(); }, min, max, integer);
    }


    void Surface(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var header = Row(box, 10);
        ui.Label(header, "Поверхность", 160, size: 18, bold: true);
        ui.Choice(header, "Рисунок поверхности",
            new[] { "Без рисунка", "Камень", "Земля", "Песок", "Кора", "Лёд", "Рябь", "Угли" },
            (int)mat.pattern, i => { mat.pattern = (SurfacePattern)i; ChangedLayout(); });
        var (left, right) = Columns(box);
        Range(left, "Прозрачность", () => mat.transmission, v => mat.transmission = v);
        Range(left, "Скос", () => mat.bevel, v => mat.bevel = v, .2f);
        Range(left, "Шероховатость", () => mat.roughness, v => mat.roughness = v);
        Range(right, "Металличность", () => mat.metallic, v => mat.metallic = v);
        if (mat.pattern == SurfacePattern.Plain) return;
        Range(left, "Выраженность", () => mat.detail, v => mat.detail = v);
        Range(right, "Масштаб рисунка", () => mat.patternScale, v => mat.patternScale = v, 4, .25f);
    }

    void Fragments(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var top = Row(box, 12);
        ui.Label(top, "Частицы", size: 18, bold: true);
        ui.Label(top, "Кубы размером в один воксель");
        var (left, right) = Columns(box);
        Range(left, "Вращение, °/с", () => mat.fragmentSpin, v => mat.fragmentSpin = v, 1080, 0, true);
        Range(right, "Дополнительные кубы", () => mat.fragmentExtras, v => mat.fragmentExtras = (int)v, 5, 0, true);
    }

    void ActorEffects(Transform parent)
    {
        var box = ui.Box(parent,Panel);
        var header = Row(box);
        ui.Label(header,"Воздействие на персонажа",size:18,bold:true);
        ui.Button(header,mat.exposure.custom ? "Сбросить" : "Настроить",() =>
        {
            if (mat.exposure.custom) mat.exposure = default;
            else { mat.exposure = mat.Contact; mat.exposure.custom = true; }
            ChangedLayout();
        },120);
        var roles = new[] { "Нет", "Покрытие", "Вода", "Топливо", "Огонь", "Земля", "Грязь",
            "Лёд", "Замерзание", "Песок", "Дым", "Источник огня" };
        var e = mat.Contact;
        if (!e.custom)
        {
            ui.Label(box,$"По умолчанию • {roles[(int)e.role]}   Нанесение {e.gain:P1}/с   Спад {e.dry:P1}/с   Урон {e.dps:0.#} HP/с");
            return;
        }
        var line = Row(box);
        ui.Label(line,"Роль",80,Muted);
        ui.Choice(line,"Роль на поверхности",roles,(int)e.role,i =>
        {
            mat.exposure.role = (SurfaceRole)i;
            if (mat.exposure.gain == 0) { mat.exposure.gain = 1; mat.exposure.dry = .2f; }
            ChangedLayout();
        });
        if (e.role == SurfaceRole.None || e.role == SurfaceRole.Smoke) return;
        ui.Label(box,"Доли за секунду. 1 = 100%. Штрафы и урон указаны при полном покрытии.");
        var (left,right) = Columns(box);
        Range(left,"Нанесение",()=>mat.exposure.gain,v=>mat.exposure.gain=v,10);
        if (e.role == SurfaceRole.Heat) return;
        Range(left,"Спад",()=>mat.exposure.dry,v=>mat.exposure.dry=v,10);
        Range(left,"Передача",()=>mat.exposure.transfer,v=>mat.exposure.transfer=v,2);
        Range(left,"Урон, HP/с",()=>mat.exposure.dps,v=>mat.exposure.dps=v,100);
        Range(right,"Штраф хода",()=>mat.exposure.slow,v=>mat.exposure.slow=v);
        Range(right,"Штраф прыжка",()=>mat.exposure.jumpLoss,v=>mat.exposure.jumpLoss=v);
        Range(right,"Штраф зарядки",()=>mat.exposure.reloadLoss,v=>mat.exposure.reloadLoss=v);
        ui.Choice(right,"Тип урона",new[] {"Физический","Взрыв","Огонь","Ток","Химия","Удушье"},
            (int)e.type,i=>{ mat.exposure.type=(DamageType)i; ChangedLayout(); });
    }

    void Physics(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var heading = Row(box);
        ui.Label(heading, "Физические свойства", size: 18, bold: true);
        var (left, right) = Columns(box);
        Range(left,"Ударная прочность",()=>mat.ImpactStrength,v=>{mat.customImpact=true;mat.impactStrength=v;},250,.01f);
        Range(right,"Упругость",()=>mat.Elasticity,v=>{mat.customElasticity=true;mat.elasticity=v;});
        if(mat.customImpact || mat.customElasticity)
            ui.Button(right,"Вернуть прочность и отскок",()=>{mat.customImpact=mat.customElasticity=false;ChangedLayout();});
        Range(right,"Удар, HP",()=>mat.ShotDamage,v=>{mat.customShotDamage=true;mat.shotDamage=v;},150);
        if(mat.customShotDamage)
            ui.Button(right,"Урон по материалу",()=>{mat.customShotDamage=false;ChangedLayout();});
        Range(right, mat.kind == MatKind.Liquid ? "Сила течения" : "Снос течением", () => mat.currentResponse, v => mat.currentResponse = v, 3);
        Action syncMass = null;
        var syncDensity = ui.Range(left, "Плотность", () => mat.density, v =>
        {
            mat.density = v;
            syncMass?.Invoke();
            notify();
        }, 0, 12);
        switch (mat.kind)
        {
            case MatKind.Gas:
            case MatKind.Effect:
                Range(right, "Подъём", () => mat.buoyancy, v => mat.buoyancy = v);
                break;
            case MatKind.Cloth:
                Range(left, "Отверстие, куб.", () => mat.clothHole, v => mat.clothHole = Mathf.RoundToInt(v), 10, 0, true);
                Range(left, "Жёсткость", () => mat.clothStiffness, v => mat.clothStiffness = v, 1, .05f);
                Range(left, "Растяжимость", () => mat.clothStretch, v => mat.clothStretch = v, 3, .05f);
                Range(left, "Прочность", () => mat.strength, v => mat.strength = v, 100, 0);
                Range(right, "Парусность", () => mat.clothSail, v => mat.clothSail = v, 4);
                Range(right, "Впитываемость", () => mat.absorbency, v => mat.absorbency = v);
                Range(right, "Горючесть", () => mat.flammability, v => mat.flammability = v);
                ui.Label(box, "ЛКМ по стене — кубы выбранной ткани. J — ткань модели.");
                return;
            case MatKind.Plant:
                ui.Choice(right, "Столкновения", new[] { "Можно ходить сверху", "Можно пройти сквозь" },
                    mat.passThrough ? 1 : 0, i => { mat.passThrough = i == 1; ChangedLayout(); });
                if (mat.passThrough)
                    Range(right, "Расступание", () => mat.parting, v => mat.parting = v);
                Range(left, "Прочность", () => mat.strength, v => mat.strength = v, 60);
                ui.Label(right, "Опора", color: Muted);
                ui.Choice(right, "Опора растения", new[] { "Без опоры", "Почва снизу", "Связь с древесиной" },
                    (int)mat.anchor, i => { mat.anchor = (PlantAnchor)i; notify(); });
                break;
            case MatKind.Solid:
                ui.Button(heading, mat.indestructible ? "Неразрушаемый" : "Разрушаемый", () =>
                {
                    mat.indestructible = !mat.indestructible;
                    ChangedLayout();
                }, 166, mat.indestructible ? Selected : Control, mat.indestructible ? Accent : Ink, 30);
                if (!mat.indestructible)
                {
                    Range(right, "Прочность", () => mat.strength, v => mat.strength = v, 60);
                    Range(left, "Размываемость", () => mat.erodibility, v => mat.erodibility = v, 3);
                }
                else ui.Label(right, "Урон от взрывов и выстрелов отключён", color: Muted);
                break;
            case MatKind.Powder:
            case MatKind.Liquid:
                Range(right, "Вязкость", () => mat.viscosity, v => mat.viscosity = v);
                break;
        }
        if (mat.kind == MatKind.Liquid)
        {
            ui.Range(left, "Кисть (¼ клетки)", () => mat.BrushVolume * 4f, v =>
            {
                mat.brushVolume = v * .25f;
                syncMass();
                notify();
            }, 1, 4, true);
            syncMass = ui.Range(right, "Масса порции", () => mat.density * mat.BrushVolume, v =>
            {
                mat.density = Mathf.Min(12, v / mat.BrushVolume);
                syncDensity();
                syncMass();
                notify();
            }, 0, 12);
            Range(left, "Растекание", () => mat.flowRange, v => mat.flowRange = (int)v, 8, 1, true);
            Range(right, "Скорость переноса", () => mat.flowDamping, v => mat.flowDamping = v);
            Range(left, "Порог слияния", () => mat.minMass, v => mat.minMass = v, .15f);
            ui.Label(right, "Ноль берёт значение из F4 → Вода", color: Muted, size: 14);
        }
        else if (mat.kind == MatKind.Solid && !mat.indestructible)
            ui.Label(heading, "0 — прочность по умолчанию", 210, Muted, 14);
    }

    void StateAndDecay(Transform parent)
    {
        var box = ui.Box(parent, Panel);
        var top = Row(box);
        bool cloth = mat.kind == MatKind.Cloth;
        ui.Label(top, cloth ? "Состояние куба" : "Состояние и распад", size: 18, bold: true);
        if (!cloth) ui.Label(top, "Время жизни 0 — без распада", 215, Muted, 14);
        var (left, right) = Columns(box);
        var state = Row(left);
        ui.Label(state, "Состояние", 134, Muted);
        ui.Choice(state, "Состояние клетки", States, (int)mat.stateKind, i =>
        {
            mat.stateKind = (StateKind)i;
            ChangedLayout();
        });
        if (cloth)
        {
            ui.Label(right, "Масса куба в карточке реакции — объём впитанной жидкости.", color: Muted, size: 14);
            return;
        }
        Range(left, "Время жизни, с", () => mat.lifetime, v => mat.lifetime = v, 30);
        if (mat.kind == MatKind.Liquid)
        {
            var merge = Row(right);
            ui.Label(merge, "При слиянии", 134, Muted);
            ui.Choice(merge, "Слияние состояний жидкости", Merges, (int)mat.stateMerge, i =>
            {
                mat.stateMerge = (StateMerge)i;
                ChangedLayout();
            });
        }
        decay = Row(right);
        DecayChoice();
    }

    void DecayChoice()
    {
        Clear(decay);
        var names = library.materials.Take(255).Select(m => m.name ?? "").ToArray();
        int selected = string.IsNullOrEmpty(mat.decayInto) ? 0 : Array.IndexOf(names, mat.decayInto);
        ui.Label(decay, "Распадается в", 134, Muted);
        ui.Choice(decay, "Продукт распада", names, selected, i =>
        {
            mat.decayInto = names[i];
            DecayChoice();
            notify();
        }, missing: mat.decayInto, tint: selected >= 0 ? library.materials[selected].color : (Color?)null);
    }
}
