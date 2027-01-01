using UnityEngine;
using System;

public sealed class WeaponWorkshop
{
    static readonly string[] Cards = { "Пусто",
        "Скорость +30%", "Гравитация ×2", "Малая", "Свечение", "Сила +50%",
        "Контакт", "Таймер 0,3 с", "Через 1 с", "Взрыв", "Капсула", "Без оболочки", "Превращатель",
        "Распылитель", "Генератор", "Вытеснитель", "Поглотитель", "Сжиматель",
        "Репликатор", "Отражатель", "По выстрелу", "Сразу у дула", "Дробь" };
    readonly MaterialLibrary library;
    readonly MaterialRegistry reg;
    enum Section { Rounds, Fittings, Barrel, Result, Guide }
    static readonly string[] pages={"Патроны","Оснащение","Блоки дула","Расчёт выстрела","Справка"};
    Section section;
    WeaponPreview preview;
    WeaponPreview.Pin active=WeaponPreview.Pin.Special;
    public bool open {get; private set;}
    internal void SetOpen(bool value,BlockModel weapon)
    {
        if(value==open)return;
        open=value;
        preview?.Dispose();
        preview=value?new WeaponPreview(weapon,library,reg):null;
        picker=-1;
        scroll=default;
    }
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
        : Cards[CardIndex(card)];
    static int CardIndex(GunCard card)=> card==GunCard.Buckshot ? Cards.Length-1 :
        card==GunCard.Empty ? 0 : (int)card-(int)GunCard.Speed+1;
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
        materialScroll = GUILayout.BeginScrollView(materialScroll, GUILayout.Height(Mathf.Min(156, 8 + 35 * ((count+3)/4))));
        for (int i = 1; i <= count; i++)
        {
            if ((i-1)%4 == 0) GUILayout.BeginHorizontal();
            byte id = (byte)i;
            if (MenuControls.Choice(selected == id, MaterialName(id), GUILayout.Width(163)) && selected != id)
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
        GUILayout.Label("Выберите номер патрона, затем слот и карту. Для двустволки ЛКМ и ПКМ выбирают ствол, каждое нажатие R заряжает по одному патрону. В очереди ▶ отмечает следующий выстрел, после последнего идёт перезарядка. Уменьшение числа слотов или патронов удаляет крайние справа.");
        GUILayout.Label("Тело задаёт материал пули. Эффект контактирует с телом при вылете и каждый тик полёта, а при попадании — с целью. Карты свойств читаются слева направо.");
        GUILayout.Label("Огнемёт • Тело Oil, эффект Fire, два блока «Деление ×4». Из одного дула выходят 16 порций масла. Каждая превращается в огонь на своей дистанции по правилу Oil + Fire. Для горящего камня выберите Stone и Fire.");
        GUILayout.Label("Добавьте свойства и пару «условие → действие». Таймер 0,3 с при раннем контакте оставляет заряд у преграды. Без оболочки вещество сразу выходит из дула.");
        GUILayout.Label("Условие без действия ничего не запускает. Без условия действие сработает при контакте. Из нескольких действий останется последнее.");
        GUILayout.Label("Пример на 2 слота • Таймер → Создать материал. Через 0,3 с пуля исчезнет и оставит материал тела, если клетка свободна.");
        GUILayout.Label("По живой цели • урон указан до защиты. Деление уменьшает урон каждой копии вчетверо. Карта силы влияет на разрушения. Взрыв может задеть и стрелка.");
        Heading("Как настроить дула");
        GUILayout.Label("Обычно один патрон даёт одну пулю. Номера патронов распределены по дулам по кругу. В режиме залпа каждое дуло получает копию этого патрона. Блоки применяются сверху вниз ко всем пулям.");
        GUILayout.Label("Пример • Stone → Контакт → Взрыв. В стволе выберите Деление ×4 → Синусоида → След Oil. Из одного дула вылетят четыре камня. Каждый летит по синусоиде, оставляет масло и взрывается при своём попадании.");
        GUILayout.Label("Каждый след выпускается через 3 клетки. Деление уменьшает дозы уже добавленных следов. Предел на выстрел — " + Shotgun.Limit + ".");
    }
    int index, slot;
    internal int Selected=>index;
    internal bool RangeRequested;
    Vector2 scroll;
    GunCard[] saved;
    BarrelBlock[] barrel;

    static int Adjust(string label, int value, int max)
    {
        GUILayout.Label(label + "  " + value);
        if (MenuControls.Button("−", GUILayout.Width(30))) value--;
        if (MenuControls.Button("+", GUILayout.Width(30))) value++;
        return Mathf.Clamp(value, 1, max);
    }

    static void Heading(string text)
    {
        var row=GUILayoutUtility.GetRect(140,32,GUILayout.ExpandWidth(true));
        XenoMenu.Section(row,text,GunPaint.Gold);
    }

    public void Draw(Shotgun gun,Rect area)
    {
        if (!open) return;
        const int width=900;
        float scale=Mathf.Min(area.width/(width+20),area.height/762);
        float height=Mathf.Min(925,area.height/scale-12);
        XenoMenu.Backdrop(area);
        var matrix=GUI.matrix;
        GUI.matrix=Matrix4x4.TRS(new Vector3(area.center.x-width*scale/2,area.center.y-height*scale/2,0),Quaternion.identity,Vector3.one*scale);
        try
        {
            XenoMenu.Frame(new Rect(0,0,width,height),GunPaint.Copper,62);
            XenoMenu.Title(20,7,385,"ТОЗ-БМ   ·   Песочница",XenoMenu.Words.workshop,GunPaint.Copper);
            GunPaint.Label(385,9,326,42,"ЛКМ — поворот   ·   Двойной щелчок — сброс",GunPaint.Soft,14);
            if(MenuControls.Key(new Rect(726,10,153,42),"Полигон  ›",false,15))RangeRequested=true;
            if(Event.current.rawType==EventType.MouseUp)preview.Invalidate();
            var pin=preview.Draw(new Rect(16,73,width-32,268),gun,index%gun.Muzzles,active,true);
            void Show(Section page,WeaponPreview.Pin mark)
            {
                section=page;
                active=mark;
                scroll=default;
                picker=-1;
            }
            if(pin!=WeaponPreview.Pin.None)Show(pin switch
            {
                WeaponPreview.Pin.Special or WeaponPreview.Pin.Receiver=>Section.Rounds,
                WeaponPreview.Pin.Barrel=>Section.Barrel,
                _=>Section.Fittings
            },pin);
            float step=(width-26f)/pages.Length;
            for(int i=0;i<pages.Length;i++)
                if(MenuControls.Key(new Rect(16+i*step,351,step-6,37),pages[i],i==(int)section))
                    Show((Section)i,WeaponPreview.Pin.None);
            GUILayout.BeginArea(new Rect(16,400,width-32,height-414));
            scroll=GUILayout.BeginScrollView(scroll);
            Content(gun);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        finally { GUI.matrix=matrix; }
    }

    void Content(Shotgun gun)
    {
        if(section==Section.Guide){Guide();return;}
        if(section==Section.Fittings){Fittings(gun);return;}
        if(section==Section.Barrel){Barrel(gun);return;}
        if(section==Section.Result){Result(gun);return;}
        GUILayout.BeginHorizontal();
        int cap = Adjust("Патронов", gun.programs.Length, 8);
        int slots = 1 + Adjust("Слотов свойств", gun.programs[0].Length-1, 6);
        gun.fastReload = MenuControls.Toggle(gun.fastReload, "Быстрая зарядка");
        GUILayout.EndHorizontal();
        if (cap != gun.programs.Length || slots != gun.programs[0].Length) gun.Resize(cap,slots);
        index = Mathf.Min(index,cap-1);
        slot = Mathf.Clamp(slot,1,slots-1);

        Heading("Патроны и карты");
        GUILayout.BeginHorizontal();
        for (int i = 0; i < cap; i++)
            if (MenuControls.Choice(index == i, gun.Manual ? (i==0?"ЛКМ":"ПКМ") : (gun.Next == i ? "▶ " : "") + (i+1))) index = i;
        if (MenuControls.Button("Копировать"))
        {
            saved = (GunCard[])gun.programs[index].Clone();
            savedEffect = gun.effects[index];
        }
        if (saved != null && MenuControls.Button("Вставить"))
        {
            Array.Clear(gun.programs[index],0,slots);
            Array.Copy(saved,gun.programs[index],Math.Min(saved.Length,slots));
            gun.effects[index] = savedEffect;
        }
        GUILayout.EndHorizontal();
        var cards = gun.programs[index];
        if (cards[0] == GunCard.Empty) cards[0] = GunCard.Stone;
        GUILayout.BeginHorizontal();
        if (MenuControls.Button("Тело • " + CardName(cards[0]) + (picker == 0 ? " ▲" : " ▼")))
            picker = picker == 0 ? -1 : 0;
        byte effect = gun.effects[index];
        if (MenuControls.Button("Эффект • " + (effect == 0 ? "Нет" : MaterialName(effect)) + (picker == 4 ? " ▲" : " ▼")))
            picker = picker == 4 ? -1 : 4;
        if (MenuControls.Button("Снять эффект", GUILayout.Width(120))) { gun.effects[index] = 0; picker = -1; }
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
            if (MenuControls.Choice(slot == i, i + "  " + CardName(cards[i]), GUILayout.Width(650f/(slots-1)-5))) slot = i;
        GUILayout.EndHorizontal();
        var card = cards[slot];
        int current = GunMaterial.IsBody(card) ? -1 : CardIndex(card);
        int choice = MenuControls.Grid(current,Cards,4);
        if (choice >= 0 && choice != current)
        {
            cards[slot] = choice == 0 ? GunCard.Empty : choice==Cards.Length-1 ? GunCard.Buckshot : GunCard.Speed + (choice - 1);
            picker = -1;
        }
        GUILayout.Label("Слот " + slot + " • " + CardName(cards[slot]) + "     |     Свойства → условие → действие");

    }

    void Fittings(Shotgun gun)
    {
        Heading("Стволы и наведение");
        gun.triple = MenuControls.Grid(gun.triple ? 1 : 0, new[]{"Двустволка", "Три дула • встроенный щит"}) == 1;
        gun.volley = MenuControls.Grid(gun.volley ? 1 : 0, new[]{"Одно дуло • № " + (index % gun.Muzzles + 1), "Залп из всех дул"}) == 1;
        gun.scope = MenuControls.Grid(gun.scope ? 1 : 0, new[]{"Охотничий • сдвиг ×1", "Дальний • сдвиг ×2"}) == 1;
        gun.precision = MenuControls.Grid(gun.precision ? 1 : 0, new[]{"Дерево • 1,2°", "Стабилизатор • 0,2°"}) == 1;
        GUILayout.BeginHorizontal();
        gun.guidance = MenuControls.Toggle(gun.guidance,"Прицел • доведение к точке");
        if (!gun.triple) gun.shield = MenuControls.Toggle(gun.shield,"Ствол • щит от обломков");
        else GUILayout.Label("Щит от обломков встроен");
        GUILayout.EndHorizontal();

    }

    void Barrel(Shotgun gun)
    {
        Heading("Блоки ствола   ·   порядок сверху вниз");
        GUILayout.BeginHorizontal();
        if (MenuControls.Button("Копировать блоки")) barrel = (BarrelBlock[])gun.blocks.Clone();
        if (barrel != null && MenuControls.Button("Вставить блоки")) barrel.CopyTo(gun.blocks,0);
        GUILayout.EndHorizontal();
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            var b = gun.blocks[i];
            GUILayout.BeginHorizontal();
            GUILayout.Label((i+1).ToString(), GUILayout.Width(20));
            if (MenuControls.Choice(b == BarrelBlock.Empty,"Пусто")) gun.blocks[i] = BarrelBlock.Empty;
            if (MenuControls.Choice(b == BarrelBlock.Split,"Деление ×4 • веер")) gun.blocks[i] = BarrelBlock.Split;
            if (MenuControls.Choice(b == BarrelBlock.Sine,"Синусоида")) gun.blocks[i] = BarrelBlock.Sine;
            bool trail = b != BarrelBlock.Empty && b != BarrelBlock.Split && b != BarrelBlock.Sine;
            if (MenuControls.Button((trail ? BlockName(b) : "Выбрать след") + (picker == i+1 ? "   ▲" : "   ▼"), GUILayout.Width(235)))
                picker = picker == i+1 ? -1 : i+1;
            GUILayout.EndHorizontal();
            Materials(i+1, trail ? GunMaterial.Resolve(b, library, reg) : (byte)0, id => gun.blocks[i] = GunMaterial.Trail(id));
        }

    }

    void Result(Shotgun gun)
    {
        var cards=gun.programs[index];
        Heading("Прохождение пули   ·   максимум " + Shotgun.Limit);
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
            (round.BlastDamage > 0 ? $"   • взрыв {round.power*2:0.#} / {round.radius:0.##} кл." : ""));
        if (round.payload != GunCard.Empty)
            GUILayout.Label("Действие • " + CardName(round.trigger) + " → " + CardName(round.payload) +
                (round.payload == GunCard.Deposit ? " (" + CardName(round.body) + ")" : ""));
        else if (Array.Exists(cards, c => c >= GunCard.Contact))
            GUILayout.Label("После условия выберите оболочку.");
    }
}
