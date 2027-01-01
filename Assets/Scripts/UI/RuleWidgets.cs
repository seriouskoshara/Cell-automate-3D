using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Общие элементы конструктора. Размеры указаны в единицах CanvasScaler.
internal sealed class RuleWidgets
{
    internal static readonly Color
        Background = GunPaint.Ink, Panel = GunPaint.Panel, Tile = GunPaint.Tile,
        Control = new Color32(31,60,76,255), Selected = Color.Lerp(Background,GunPaint.Mint,.18f),
        Accent = GunPaint.Mint, Ink = GunPaint.Text, Muted = GunPaint.Soft, Danger = GunPaint.Red,
        Error = new Color32(83,34,32,255), Blue = GunPaint.Ice;

    internal static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1);

    readonly TMP_FontAsset font;
    readonly Sprite plate;
    readonly Transform root;
    RectTransform popup;

    internal RuleWidgets(Transform root, TMP_FontAsset font)
    {
        this.root = root;
        this.font = font;
        var tex = XenoMenu.Plate(8, Color.white, Color.white);
        plate = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), Vector2.one * .5f, 100, 0,
            SpriteMeshType.FullRect, new Vector4(9, 9, 9, 9));
    }

    internal void Dispose()
    {
        if (plate == null) return;
        Object.Destroy(plate.texture);
        Object.Destroy(plate);
    }

    internal static void Clear(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i).gameObject;
            child.SetActive(false);
            Object.Destroy(child);
        }
    }

    internal static RectTransform Node(Transform parent, string name)
    {
        var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rt.SetParent(parent, false);
        return rt;
    }

    internal static void Fill(RectTransform rt, float x = 0, float y = 0)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(x, y);
        rt.offsetMax = -rt.offsetMin;
    }

    // Нулевая ширина делится поровну, отрицательная высота занимает остаток.
    internal static void Size(RectTransform rt, float width, float height)
    {
        var layout = rt.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.flexibleWidth = width > 0 ? 0 : 1;
        layout.minHeight = layout.preferredHeight = Mathf.Max(0, height);
        layout.flexibleHeight = height < 0 ? -height : 0;
    }

    internal Image Paint(RectTransform rt, Color color)
    {
        var image = rt.gameObject.AddComponent<Image>();
        image.sprite = plate;
        image.type = Image.Type.Sliced;
        image.color = color;
        return image;
    }

    static void Layout(HorizontalOrVerticalLayoutGroup group, int gap, int pad)
    {
        group.childControlHeight = group.childControlWidth = true;
        group.childForceExpandHeight = false;
        group.childForceExpandWidth = group is VerticalLayoutGroup;
        group.childAlignment = group is VerticalLayoutGroup ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
        group.spacing = gap;
        group.padding = new RectOffset(pad, pad, pad, pad);
    }

    internal static RectTransform Row(Transform parent, int gap = 8, int pad = 0)
    {
        var rt = Node(parent, "Строка");
        Layout(rt.gameObject.AddComponent<HorizontalLayoutGroup>(), gap, pad);
        return rt;
    }

    internal static RectTransform Column(Transform parent, int gap = 8, int pad = 0)
    {
        var rt = Node(parent, "Столбец");
        Layout(rt.gameObject.AddComponent<VerticalLayoutGroup>(), gap, pad);
        return rt;
    }

    // Декор не участвует в раскладке и не перехватывает ввод и перетаскивание.
    static void Stroke(RectTransform parent, Color color, Vector2 min, Vector2 max, Vector2 from, Vector2 to)
    {
        var line = Node(parent, "Контур");
        line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        line.anchorMin = min;
        line.anchorMax = max;
        line.offsetMin = from;
        line.offsetMax = to;
        var image = line.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
    }

    internal static void Trim(RectTransform rt, Color accent)
    {
        Stroke(rt, accent, Vector2.up, Vector2.one, new Vector2(8,-2), Vector2.zero);
        Stroke(rt, accent, Vector2.up, Vector2.up, new Vector2(0,-29), new Vector2(3,-8));
        for (int i=0;i<3;i++)
        {
            int x = 56-13*i;
            Stroke(rt, accent, Vector2.one, Vector2.one, new Vector2(-x,-5), new Vector2(8-x,1));
        }
    }

    internal RectTransform Box(Transform parent, Color color, int pad = 12, int gap = 8)
    {
        var rt = Column(parent, gap, pad);
        Paint(rt, color);
        if (color == Panel)
            Stroke(rt, GunPaint.Edge, Vector2.up, Vector2.one, new Vector2(8,-1), Vector2.zero);
        return rt;
    }

    internal ScrollRect Scroll(Transform parent, float height = -1, int gap = 6)
    {
        var rt = Node(parent, "Прокрутка");
        Size(rt, 0, height);
        var scroll = rt.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36;
        var viewport = Node(rt, "Область просмотра");
        Fill(viewport);
        viewport.offsetMax = new Vector2(-13, 0);
        viewport.gameObject.AddComponent<RectMask2D>();
        viewport.gameObject.AddComponent<Image>().color = Color.clear;
        var content = Column(viewport, gap);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = Vector2.zero;
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = content;
        var track = Node(rt, "Полоса прокрутки");
        track.anchorMin = new Vector2(1, 0);
        track.anchorMax = Vector2.one;
        track.pivot = new Vector2(1, .5f);
        track.sizeDelta = new Vector2(8, 0);
        Paint(track, Background);
        var handle = Node(track, "Ползунок");
        Fill(handle);
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.targetGraphic = Paint(handle, Blue);
        bar.handleRect = handle;
        bar.direction = Scrollbar.Direction.BottomToTop;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        return scroll;
    }

    TextMeshProUGUI Text(Transform parent, string text, float size, Color color, bool bold = false)
    {
        var rt = Node(parent, "Текст");
        Fill(rt);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.font = font;
        t.fontSize = size;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.richText = false;
        t.raycastTarget = false;
        t.color = color;
        t.alignment = TextAlignmentOptions.MidlineLeft;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Truncate;
        t.text = text ?? "";
        return t;
    }

    internal TextMeshProUGUI Label(Transform parent, string text, float width = 0, Color? color = null,
        float size = 15, bool bold = false)
    {
        var t = Text(parent, text, size, color ?? (bold && size >= 17 ? GunPaint.Gold : Ink), bold);
        Size(t.rectTransform, width, size + 8);
        return t;
    }

    internal TextMeshProUGUI Message(Transform parent)
    {
        var t = Text(parent, "", 15, Danger);
        t.textWrappingMode = TextWrappingModes.Normal;
        t.overflowMode = TextOverflowModes.Overflow;
        return t;
    }

    internal static void ShowError(TMP_Text field, string message)
    {
        field.text = message ?? "";
        field.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    static void Style(Selectable select, Image image)
    {
        select.targetGraphic = image;
        var c = ColorBlock.defaultColorBlock;
        c.highlightedColor = new Color(1.24f, 1.24f, 1.24f);
        c.selectedColor = new Color(1.12f, 1.16f, 1.22f);
        c.pressedColor = new Color(.78f, .78f, .78f);
        c.fadeDuration = .08f;
        select.colors = c;
        select.navigation = new Navigation { mode = Navigation.Mode.None };
    }

    internal TextMeshProUGUI Button(Transform parent, string text, Action click, float width = 0,
        Color? bg = null, Color? fg = null, float height = 34, bool left = false)
    {
        var rt = Node(parent, "Кнопка");
        Size(rt, width, height);
        var image = Paint(rt, bg ?? Control);
        if (bg == Selected)
            Stroke(rt, Accent, Vector2.zero, Vector2.up, new Vector2(0,1), new Vector2(3,-8));
        var button = rt.gameObject.AddComponent<Button>();
        Style(button, image);
        button.onClick.AddListener(() => click());
        var t = Text(rt, text, 15, fg ?? Ink, bg == Accent);
        Fill(t.rectTransform, left ? 10 : 4);
        if (!left) t.alignment = TextAlignmentOptions.Center;
        return t;
    }

    internal TMP_InputField Input(Transform parent, string value, string hint, float width = 0)
    {
        var rt = Node(parent, "Поле");
        rt.gameObject.SetActive(false);
        Size(rt, width, 34);
        var image = Paint(rt, Background);
        Stroke(rt, GunPaint.Edge, Vector2.zero, Vector2.right, new Vector2(0,0), new Vector2(-4,1));
        var view = Node(rt, "Значение");
        Fill(view, 9, 2);
        view.gameObject.AddComponent<RectMask2D>();
        var t = Text(view, "", 16, Ink);
        t.overflowMode = TextOverflowModes.Overflow;
        var field = rt.gameObject.AddComponent<TMP_InputField>();
        Style(field, image);
        field.textViewport = view;
        field.textComponent = t;
        if (!string.IsNullOrEmpty(hint)) field.placeholder = Text(view, hint, 15, Muted);
        field.richText = false;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.customCaretColor = true;
        field.caretColor = Accent;
        field.selectionColor = new Color(.25f, .7f, .9f, .4f);
        field.text = value ?? "";
        rt.gameObject.SetActive(true);
        return field;
    }

    internal static string Format(float v) => v.ToString("G7", CultureInfo.InvariantCulture);

    internal TMP_InputField Number(Transform parent, float initial, Action<float> change,
        float width = 0, bool integer = false, float min = float.MinValue, float max = float.MaxValue,
        Func<float> current = null)
    {
        var field = Input(parent, Format(initial), "", width);
        bool TryParse(string text, out float n) =>
            float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n)
            && !float.IsNaN(n) && !float.IsInfinity(n) && n >= min && n <= max &&
            (!integer || Mathf.Floor(n) == n);

        field.onValueChanged.AddListener(s => field.image.color = TryParse(s, out _) ? Background : Error);
        field.onEndEdit.AddListener(s =>
        {
            if (current != null) initial = current();
            if (!field.wasCanceled && TryParse(s, out float v) && v != initial)
            {
                initial = v;
                change(v);
                if (current != null) initial = current();
            }
            field.SetTextWithoutNotify(Format(initial));
            field.image.color = Background;
        });
        return field;
    }

    // Бегунок и точный ввод используют одно значение. Refresh синхронизирует
    // оба контрола после внешних правок (например, ввода HEX вместо RGB).
    internal Action Range(Transform parent, string label, Func<float> read, Action<float> write,
        float min, float max, bool integer = false, Color? tint = null)
    {
        var line = Row(parent, 8);
        Label(line, label, 134, Muted);
        var rt = Node(line, label);
        Size(rt, 0, 32);
        rt.gameObject.AddComponent<Image>().color = Color.clear;
        var track = Node(rt, "Шкала");
        Fill(track, 7, 13);
        Paint(track, Control);
        var fill = Node(track, "Значение");
        Fill(fill);
        Paint(fill, tint ?? Accent);
        var handle = Node(track, "Бегунок");
        handle.sizeDelta = new Vector2(8, 12);
        var slider = rt.gameObject.AddComponent<Slider>();
        Style(slider, Paint(handle, Ink));
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = integer;
        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.SetValueWithoutNotify(read());
        var input = Number(line, read(), value =>
        {
            slider.SetValueWithoutNotify(value);
            write(value);
        }, 76, integer, min, max, read);
        slider.onValueChanged.AddListener(value =>
        {
            value = Mathf.Round(value * 1000) / 1000;
            input.SetTextWithoutNotify(Format(value));
            if (value != read()) write(value);
        });
        return () =>
        {
            slider.SetValueWithoutNotify(read());
            input.SetTextWithoutNotify(Format(read()));
        };
    }

    internal void Choice(Transform parent, string title, string[] options, int current, Action<int> select,
        float width = 0, string missing = null, bool invalid = false, Color? tint = null)
    {
        bool valid = current >= 0 && current < options.Length;
        string label = valid ? options[current] : string.IsNullOrEmpty(missing) ? "Выбрать…" : missing;
        var face = Button(parent, label, () => Pick(title, options, current, select), width,
            !valid || invalid ? Error : Control, left: true);
        face.rectTransform.offsetMax = new Vector2(-26, 0);
        // Не зависим от наличия символа стрелки в атласе TMP.
        for (int side = -1; side <= 1; side += 2)
        {
            var stroke = Node(face.transform.parent, "Стрелка");
            stroke.anchorMin = stroke.anchorMax = new Vector2(1, .5f);
            stroke.anchoredPosition = new Vector2(-15 + side * 2.5f, 0);
            stroke.sizeDelta = new Vector2(8, 2);
            stroke.localRotation = Quaternion.Euler(0, 0, side * 42);
            var image = stroke.gameObject.AddComponent<Image>();
            image.color = Muted;
            image.raycastTarget = false;
        }
        if (tint.HasValue)
        {
            var strip = Node(face.transform.parent, "Цвет");
            strip.anchorMin = new Vector2(0, .2f);
            strip.anchorMax = new Vector2(0, .8f);
            strip.offsetMin = new Vector2(8, 0);
            strip.offsetMax = new Vector2(14, 0);
            Paint(strip, Opaque(tint.Value)).raycastTarget = false;
            face.rectTransform.offsetMin = new Vector2(22, 0);
        }
    }

    internal bool Dismiss()
    {
        if (popup == null) return false;
        popup.gameObject.SetActive(false);
        Object.Destroy(popup.gameObject);
        popup = null;
        return true;
    }

    internal void Pick(string title, string[] options, int current, Action<int> select)
    {
        Dismiss();
        popup = Node(root, "Выбор");
        Fill(popup);
        popup.gameObject.AddComponent<Image>().color = new Color(.01f, .03f, .07f, .72f);
        var outside = popup.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(() => Dismiss());
        var menu = Box(popup, Panel, 16, 10);
        Trim(menu, Accent);
        // Не передавать клики с фона меню на затемнение.
        menu.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;
        bool search = options.Length > 8;
        menu.sizeDelta = new Vector2(380, 80 + (search ? 44 : 0) + Mathf.Clamp(options.Length, 1, 9) * 40);
        var header = Row(menu);
        Label(header, title, 0, GunPaint.Gold, 18, true);
        Button(header, "×", () => Dismiss(), 34);
        var query = search ? Input(menu, "", "Поиск…") : null;
        var list = Scroll(menu);
        void Filter(string term)
        {
            Clear(list.content);
            list.content.anchoredPosition = Vector2.zero;
            bool any = false;
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                if (options[i].IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) continue;
                any = true;
                Button(list.content, options[i], () => { Dismiss(); select(index); }, 0,
                    i == current ? Selected : Tile, i == current ? Accent : Ink, left: true);
            }
            if (!any) Label(list.content, "Нет вариантов", color: Muted);
        }
        Filter("");
        if (query != null) query.onValueChanged.AddListener(Filter);
    }
}
