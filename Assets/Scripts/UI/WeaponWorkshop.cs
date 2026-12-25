using UnityEngine;
using System;

public sealed class WeaponWorkshop
{
    static readonly string[] Cards = { "Пусто",
        "Скорость +30%", "Гравитация ×2", "Малая", "Свечение", "Сила +50%",
        "Контакт", "Таймер 0,3 с", "Истечение", "Взрыв", "Создать материал" };
    readonly MaterialLibrary library;
    readonly MaterialRegistry reg;
    bool help;
    int picker = -1; // 0 — тело, 1..3 — блоки, 4 — эффект
    byte savedEffect;
    Vector2 materialScroll;

    public WeaponWorkshop(MaterialLibrary library, MaterialRegistry reg)
    {
        this.library = library;
        this.reg = reg;
    }

    string MaterialName(byte id) => id == 0 || id >= reg.n || id >= library.materials.Count
        ? "Нет материала" : library.materials[id].name;
    string CardName(GunCard card) => GunMaterial.IsBody(card)
        ? MaterialName(GunMaterial.Resolve(card, library, reg))
        : Cards[card == GunCard.Empty ? 0 : (int)card - (int)GunCard.Speed + 1];
    string BlockName(BarrelBlock block) => block switch
    {
        BarrelBlock.Empty => "Пусто",
        BarrelBlock.Split => "Веер ×4",
        BarrelBlock.Sine => "Синусоида",
        _ => "След • " + MaterialName(GunMaterial.Resolve(block, library, reg))
    };

    void Materials(int target, byte selected, Action<byte> choose)
    {
        if (picker != target) return;
        int count = Math.Min(reg.n, library.materials.Count) - 1;
        materialScroll = GUILayout.BeginScrollView(materialScroll, GUILayout.Height(Mathf.Min(156, 8 + 28 * ((count+3)/4))));
        for (int i = 1; i <= count; i++)
        {
            if ((i-1)%4 == 0) GUILayout.BeginHorizontal();
            byte id = (byte)i;
            if (GUILayout.Toggle(selected == id, new GUIContent(MaterialName(id), MaterialName(id)),
                "button", GUILayout.Width(150)) && selected != id)
            {
                choose(id);
                picker = -1;
            }
            if (i%4 == 0 || i == count) GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    static void Guide()
    {
        Heading("Как собрать патрон");
        GUILayout.Label("Выберите номер патрона, затем слот и карту. ▶ отмечает следующий выстрел. Патроны расходуются по порядку, после последнего идёт перезарядка. Уменьшение числа слотов или патронов удаляет крайние справа.");
        GUILayout.Label("Тело (Body) задаёт материал пули. Эффект (Effect) контактирует с телом при вылете и каждый тик полёта, а при попадании — с целью. Карты свойств читаются слева направо.");
        GUILayout.Label("Огнемёт • Тело Oil, эффект Fire, два блока «Деление ×4». Из одного дула выходят 16 порций масла. Каждая превращается в огонь на своей дистанции по правилу Oil + Fire. Для горящего камня выберите Stone и Fire.");
        GUILayout.Label("Затем добавьте свойства и пару «условие → действие». Контакт означает попадание, таймер отсчитывает 0,3 с, истечение означает конец полёта по дальности или времени. Если пуля столкнётся раньше, таймер и истечение не сработают.");
        GUILayout.Label("Условие без действия ничего не запускает. Без условия действие сработает при контакте. Из нескольких действий останется последнее.");
        GUILayout.Label("Пример на 2 слота • Таймер → Создать материал. Через 0,3 с пуля исчезнет и оставит материал тела, если клетка свободна.");
        GUILayout.Label("По живой цели • урон указан до защиты. Деление уменьшает урон каждой копии вчетверо. Карта силы влияет на разрушения. Взрыв может задеть и стрелка.");
        Heading("Как настроить дула");
        GUILayout.Label("Обычно один патрон даёт одну пулю. Номера патронов распределены по дулам по кругу. В режиме залпа каждое дуло получает копию этого патрона. Блоки применяются сверху вниз ко всем пулям.");
        GUILayout.Label("Пример • Stone → Контакт → Взрыв. В стволе выберите Деление ×4 → Синусоида → След Oil. Из одного дула вылетят четыре камня. Каждый летит по синусоиде, оставляет масло и взрывается при своём попадании.");
        GUILayout.Label("След создаётся каждые 3 клетки на свободных местах. Действует последний блок следа. Предел на выстрел — " + Shotgun.Limit + ".");
    }
    public bool open;
    int index, slot;
    Vector2 scroll;
    GunCard[] saved;
    BarrelBlock[] barrel;

    static int Adjust(string label, int value, int max)
    {
        GUILayout.Label(label + "  " + value);
        if (GUILayout.Button("−", GUILayout.Width(30))) value--;
        if (GUILayout.Button("+", GUILayout.Width(30))) value++;
        return Mathf.Clamp(value, 1, max);
    }

    static void Fill(Rect area, Color tint)
    {
        Color old = GUI.color;
        GUI.color = tint;
        GUI.DrawTexture(area,Texture2D.whiteTexture);
        GUI.color = old;
    }

    static void Heading(string text)
    {
        var old = GUI.contentColor;
        GUI.contentColor = new Color(1,.79f,.44f);
        GUILayout.Label(text, new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 14 });
        GUI.contentColor = old;
    }

    public void Draw(Shotgun gun)
    {
        if (!open) return;
        float width = Mathf.Min(720,Screen.width);
        float height = Mathf.Min(710, Screen.height);
        Rect panel = new Rect(Mathf.Max(0,Screen.width-width-16), (Screen.height-height)/2, width,height);
        Fill(panel, new Color(.075f,.105f,.125f,.98f));
        Fill(new Rect(panel.x,panel.y,width,3),new Color(.97f,.65f,.24f));
        panel = new Rect(panel.x+14,panel.y+14,width-28,height-28);
        GUILayout.BeginArea(panel);
        var original = GUI.skin.button;
        var button = new GUIStyle(original) { fixedHeight = 24 };
        button.onNormal.background = button.onHover.background = button.onActive.background = Texture2D.whiteTexture;
        button.onNormal.textColor = button.onHover.textColor = button.onActive.textColor = new Color(.05f,.12f,.15f);
        GUI.skin.button = button;
        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.BeginHorizontal();
        Heading("ТОЗ-БМ    /    МАСТЕРСКАЯ     •     Ручная зарядка");
        help = GUILayout.Toggle(help, "Справка", "button", GUILayout.Width(100));
        if (GUILayout.Button("Закрыть   G", GUILayout.Width(110))) open = false;
        GUILayout.EndHorizontal();

        if (help) Guide();
        GUILayout.BeginHorizontal();
        int cap = Adjust("Патронов", gun.programs.Length, 8);
        int slots = 1 + Adjust("Слотов свойств", gun.programs[0].Length-1, 6);
        gun.fastReload = GUILayout.Toggle(gun.fastReload, "Быстрая зарядка");
        GUILayout.EndHorizontal();
        if (cap != gun.programs.Length || slots != gun.programs[0].Length) gun.Resize(cap,slots);
        index = Mathf.Min(index,cap-1);
        slot = Mathf.Clamp(slot,1,slots-1);

        Heading("ПАТРОНЫ И КАРТЫ");
        GUILayout.BeginHorizontal();
        for (int i = 0; i < cap; i++)
            if (GUILayout.Toggle(index == i, (gun.Next == i ? "▶ " : "") + (i+1), "button")) index = i;
        if (GUILayout.Button("Копировать"))
        {
            saved = (GunCard[])gun.programs[index].Clone();
            savedEffect = gun.effects[index];
        }
        if (saved != null && GUILayout.Button("Вставить"))
        {
            Array.Clear(gun.programs[index],0,slots);
            Array.Copy(saved,gun.programs[index],Math.Min(saved.Length,slots));
            gun.effects[index] = savedEffect;
        }
        GUILayout.EndHorizontal();
        var cards = gun.programs[index];
        if (cards[0] == GunCard.Empty) cards[0] = GunCard.Stone;
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Тело (Body) • " + CardName(cards[0]) + (picker == 0 ? " ▲" : " ▼")))
            picker = picker == 0 ? -1 : 0;
        byte effect = gun.effects[index];
        if (GUILayout.Button("Эффект (Effect) • " + (effect == 0 ? "Нет" : MaterialName(effect)) + (picker == 4 ? " ▲" : " ▼")))
            picker = picker == 4 ? -1 : 4;
        if (GUILayout.Button("Снять эффект", GUILayout.Width(120))) { gun.effects[index] = 0; picker = -1; }
        GUILayout.EndHorizontal();
        Materials(0, GunMaterial.Resolve(cards[0], library, reg), id => cards[0] = GunMaterial.Body(id));
        Materials(4, effect, id => gun.effects[index] = id);
        byte body = GunMaterial.Resolve(cards[0], library, reg);
        effect = gun.effects[index];
        if (body != 0 && effect != 0 && effect < reg.n)
        {
            var contact = reg.contacts[body * reg.n + effect];
            if (contact == null || contact.thresholds.Length == 0)
                GUILayout.Label("Тело и эффект не реагируют между собой. Эффект действует при попадании.");
            else
                GUILayout.Label($"Тело + эффект • вес исходов {contact.thresholds[contact.thresholds.Length-1]:P0} при вылете и каждый тик полёта");
        }
        GUILayout.BeginHorizontal();
        for (int i = 1; i < slots; i++)
            if (GUILayout.Toggle(slot == i, i + "  " + CardName(cards[i]),"button", GUILayout.Width(650f/(slots-1)-5))) slot = i;
        GUILayout.EndHorizontal();
        var card = cards[slot];
        int current = GunMaterial.IsBody(card) ? -1 : card == GunCard.Empty ? 0 : (int)card - (int)GunCard.Speed + 1;
        int choice = GUILayout.SelectionGrid(current,Cards,4);
        if (choice >= 0 && choice != current)
        {
            cards[slot] = choice == 0 ? GunCard.Empty : GunCard.Speed + (choice - 1);
            picker = -1;
        }
        GUILayout.Label("Слот " + slot + " • " + CardName(cards[slot]) + "     |     Свойства → условие → действие");

        GUILayout.Space(8);
        Heading("МОДУЛИ И ПЕРКИ");
        gun.triple = GUILayout.Toolbar(gun.triple ? 1 : 0, new[]{"Двустволка", "Три дула • встроенный щит"}) == 1;
        gun.volley = GUILayout.Toolbar(gun.volley ? 1 : 0, new[]{"Одно дуло • № " + (index % gun.Muzzles + 1), "Залп из всех дул"}) == 1;
        gun.scope = GUILayout.Toolbar(gun.scope ? 1 : 0, new[]{"Охотничий • 110 клеток", "Дальний • 220 клеток"}) == 1;
        gun.precision = GUILayout.Toolbar(gun.precision ? 1 : 0, new[]{"Дерево • 1,2°", "Стабилизатор • 0,2°"}) == 1;
        GUILayout.BeginHorizontal();
        gun.guidance = GUILayout.Toggle(gun.guidance,"Прицел • доведение к точке");
        if (!gun.triple) gun.shield = GUILayout.Toggle(gun.shield,"Ствол • щит от обломков");
        else GUILayout.Label("Щит от обломков встроен");
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        Heading("БЛОКИ СТВОЛА");
        if (GUILayout.Button("Копировать блоки")) barrel = (BarrelBlock[])gun.blocks.Clone();
        if (barrel != null && GUILayout.Button("Вставить блоки")) barrel.CopyTo(gun.blocks,0);
        GUILayout.EndHorizontal();
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            var b = gun.blocks[i];
            GUILayout.BeginHorizontal();
            GUILayout.Label((i+1).ToString(), GUILayout.Width(20));
            if (GUILayout.Toggle(b == BarrelBlock.Empty,"Пусто","button")) gun.blocks[i] = BarrelBlock.Empty;
            if (GUILayout.Toggle(b == BarrelBlock.Split,"Деление ×4 • веер","button")) gun.blocks[i] = BarrelBlock.Split;
            if (GUILayout.Toggle(b == BarrelBlock.Sine,"Синусоида","button")) gun.blocks[i] = BarrelBlock.Sine;
            bool trail = b != BarrelBlock.Empty && b != BarrelBlock.Split && b != BarrelBlock.Sine;
            if (GUILayout.Button((trail ? BlockName(b) : "Выбрать след") + (picker == i+1 ? "   ▲" : "   ▼"), GUILayout.Width(235)))
                picker = picker == i+1 ? -1 : i+1;
            GUILayout.EndHorizontal();
            Materials(i+1, trail ? GunMaterial.Resolve(b, library, reg) : (byte)0, id => gun.blocks[i] = GunMaterial.Trail(id));
        }

        Heading("ПРОХОД ПУЛИ    /    максимум " + Shotgun.Limit);
        var preview = gun.Build(index,(i,r,n) => {
            string stage = i < 0 ? "Патрон " + (index + 1) : (i+1) + ". " + BlockName(gun.blocks[i]);
            GUILayout.Label($"{stage}   →   {n} × {CardName(r.body)}" +
                (r.effect == 0 ? "" : " + " + MaterialName(r.effect)) +
                (r.payload == GunCard.Empty ? "" : "   •   " + CardName(r.trigger) + " → " + CardName(r.payload)) +
                (r.trail == BarrelBlock.Empty ? "" : "   •   " + BlockName(r.trail)) +
                (r.sine ? "   •   синусоида" : ""));
        });
        var round = preview.round;
        GUILayout.Label($"По цели • {preview.Count} × {round.ImpactDamage:0.##} HP при попадании" +
            (round.BlastDamage > 0 ? $"  + до {round.BlastDamage:0.##} HP за взрыв" : ""));
        GUILayout.Label($"По миру • сила {round.power:0.#}   радиус {round.radius:0.#} кл." +
            (round.BlastDamage > 0 ? $"   • взрыв {round.power*2:0.#} / 4 кл." : ""));
        if (round.payload != GunCard.Empty)
            GUILayout.Label("Действие • " + CardName(round.trigger) + " → " + CardName(round.payload) +
                (round.payload == GunCard.Deposit ? " (" + CardName(round.body) + ")" : ""));
        else if (Array.Exists(cards, c => c >= GunCard.Contact))
            GUILayout.Label("После условия выберите «Взрыв» или «Создать материал».");
        GUILayout.EndScrollView();
        GUI.skin.button = original;
        GUILayout.EndArea();
    }
}
