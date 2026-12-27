using UnityEngine;

// Панель меняет значения текущего сеанса. Исходные значения хранятся в сцене.
internal sealed class GraphicsPanel
{
    internal bool open;
    static readonly string[] tabs = { "Графика", "Свет", "Эффекты", "Мир", "Вода", "Физика", "Звук" };
    readonly Vector2[] scroll = new Vector2[tabs.Length];
    int tab;
    GUIStyle heading, note, number;
    float labelWidth;

    void Section(string title)
    {
        GUILayout.Space(7);
        GUILayout.Label(title, heading);
        var line = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
        var color = GUI.color;
        GUI.color = new Color(.38f, .74f, .86f, .35f);
        GUI.DrawTexture(line, Texture2D.whiteTexture);
        GUI.color = color;
        GUILayout.Space(3);
    }

    float Slider(string title, float value, float min, float max, bool integer = false)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(title, GUILayout.Width(labelWidth));
        bool changed = GUI.changed;
        GUI.changed = false;
        float result = GUILayout.HorizontalSlider(Mathf.Clamp(value, min, max), min, max);
        if (!GUI.changed) result = value;
        else if (integer) result = Mathf.Round(result);
        GUI.changed |= changed;
        GUILayout.Label(result.ToString(integer ? "0" : "0.###"), number, GUILayout.Width(54));
        GUILayout.EndHorizontal();
        return result;
    }

    int Count(string title, int value, int min, int max) => (int)Slider(title, value, min, max, true);

    static void Preset(WorldController w,int tier)
    {
        var o=w.graphics;
        o.cellLight = tier>0;
        o.lightSteps = tier==2 ? 10 : 6;
        o.updatesPerSecond = tier==2 ? 15 : 8;
        o.rounded = tier==2;
        o.roundDistance = tier==2 ? 24 : 18;
        o.frustumCulling = true;
        o.surfaceDetail = o.refraction = w.visualFilters = tier>0;
        w.smoothEdges = tier==2;
        o.renderScale = tier==0 ? .75f : 1;
        w.shadows = tier>0;
        o.softShadows = tier==2;
        o.shadowDistance = tier==2 ? 54 : 26;
        w.materialLights = tier==0 ? 4 : tier==1 ? 12 : 24;
        o.volumeSamples = 3 + 2*tier;
        o.dustLimit = tier==0 ? 32 : tier==1 ? 128 : 320;
        w.detailBudget = tier==0 ? 512 : tier==1 ? 2048 : 4096;
        w.animateFragments = true;
    }

    public void Draw(WorldController w, SandboxUI ui, PowerLineSettings lines)
    {
        var e = Event.current;
        if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.F4 || (open && e.keyCode == KeyCode.Escape)))
        {
            open = !open;
            if(!open) GUIUtility.keyboardControl=0;
            e.Use();
        }
        if (!open) return;

        heading ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 14,
            normal = { textColor = new Color(.56f, .86f, 1f) } };
        note ??= new GUIStyle(GUI.skin.label) { wordWrap = true, normal = { textColor = new Color(.72f,.78f,.82f) } };
        number ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight };
        int previous = GUI.depth;
        GUI.depth = -100;
        float width = Mathf.Min(Screen.width - 16, 510);
        float height = Mathf.Min(Screen.height - 24, 690);
        labelWidth = Mathf.Min(208, width * .44f);
        var panel = new Rect((Screen.width-width)/2, (Screen.height-height)/2, width, height);
        var color = GUI.color;
        GUI.color = new Color(.055f, .083f, .11f, .98f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = color;
        GUILayout.BeginArea(panel, GUI.skin.box);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Настройки сеанса", heading);
        if (GUILayout.Button("Закрыть  ·  F4", GUILayout.Width(112))) { open=false; GUIUtility.keyboardControl=0; }
        GUILayout.EndHorizontal();
        tab = GUILayout.SelectionGrid(tab, tabs, 3, GUILayout.Height(75));
        scroll[tab] = GUILayout.BeginScrollView(scroll[tab]);
        switch (tab)
        {
            case 0: Graphics(w); break;
            case 1: Lighting(w); break;
            case 2: Effects(w); break;
            case 3: World(w, ui, lines); break;
            case 4: Water(w, ui); break;
            case 5: Physics(w); break;
            case 6: Sound(w); break;
        }
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        GUI.depth = previous;
        if (ui.RulesOpen) open = false;
    }

    static readonly string[] animals={"Пёс","Кот","Курица","Петух","Цыплёнок","Утка","Гусь","Кролик",
        "Свинья","Поросёнок","Коза","Козёл","Козлёнок","Овца","Баран","Ягнёнок","Корова","Телёнок",
        "Бык","Лошадь","Волк","Кабан","Лиса","Ворона"};
    int animal;
    string phrase="Эй, сюда!";
    bool phraseError;
    void Sound(WorldController w)
    {
        var s=w.sounds;
        Section("Громкость");
        s.master=Slider("Общая",s.master,0,1);
        s.weapons=Slider("Оружие",s.weapons,0,1);
        s.steps=Slider("Шаги",s.steps,0,1);
        s.impacts=Slider("Удары и взрывы",s.impacts,0,1);
        s.animals=Slider("Животные",s.animals,0,1);
        s.speech=Slider("Речь жителей",s.speech,0,1);
        s.ambience=Slider("Окружение",s.ambience,0,1);
        s.effects=Slider("Сигналы",s.effects,0,1);
        s.occlusion=GUILayout.Toggle(s.occlusion,"Приглушать звуки за стенами");
        Section("Прослушать");
        void Test(string title,SoundBus bus)
        {
            if(GUILayout.Button(title)) w.Sound?.Preview(bus);
        }
        GUILayout.BeginHorizontal();
        Test("Выстрел",SoundBus.Weapon);
        Test("Взрыв",SoundBus.Impact);
        Test("Шаг",SoundBus.Step);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        Test("Лай",SoundBus.Animal);
        Test("Окрик",SoundBus.Speech);
        Test("Импульс",SoundBus.Effect);
        GUILayout.EndHorizontal();
        GUILayout.Label("«Окрик» переключает реплики. Проба звука не тревожит жителей.",note);
        GUILayout.BeginHorizontal();
        if(GUILayout.Button("‹",GUILayout.Width(34))) animal=(animal+animals.Length-1)%animals.Length;
        if(GUILayout.Button("Послушать · "+animals[animal])) w.Sound?.PreviewAnimal((Species)(animal+1));
        if(GUILayout.Button("›",GUILayout.Width(34))) animal=(animal+1)%animals.Length;
        GUILayout.EndHorizontal();
        Section("Синтез речи");
        GUILayout.BeginHorizontal();
        phrase=GUILayout.TextField(phrase,32);
        if(GUILayout.Button("Произнести",GUILayout.Width(116)))
        {
            phraseError=w.Sound?.SpeakText(phrase)!=true;
            GUI.FocusControl(null);
        }
        GUILayout.EndHorizontal();
        GUILayout.Label(phraseError?"Введите текст кириллицей.":"До 32 знаков. Лучше всего звучат короткие русские слова.",note);
    }

    void Graphics(WorldController w)
    {
        var o = w.graphics;
        Section("Качество изображения");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Экономия")) Preset(w, 0);
        if (GUILayout.Button("Баланс")) Preset(w, 1);
        if (GUILayout.Button("Высокое")) Preset(w, 2);
        GUILayout.EndHorizontal();
        GUILayout.Label("Профиль меняет графику, освещение и эффекты.", note);
        o.counters = GUILayout.Toggle(o.counters, "Показатели кадра    ·    F10 — замер");
        o.renderScale = Slider("Масштаб рендера", o.renderScale, .5f, 1.25f);
        o.frustumCulling = GUILayout.Toggle(o.frustumCulling, "Отсекать чанки вне камеры");
        Section("Поверхности");
        o.surfaceDetail = GUILayout.Toggle(o.surfaceDetail, "Рисунок поверхностей");
        o.grassRecovery = Slider("Подъём травы, с",o.grassRecovery,0,4);
        o.refraction = GUILayout.Toggle(o.refraction, "Преломление света");
        o.volumeSamples = Count("Шагов для дыма и пара", o.volumeSamples, 2, 8);
        o.rounded = GUILayout.Toggle(o.rounded, "Скруглять рёбра");
        if (o.rounded)
        {
            o.radius = Slider("Радиус, доля клетки", o.radius, .01f, .25f);
            o.roundDistance = Slider("Дальность, м", o.roundDistance, 2, 80);
        }
    }

    void Lighting(WorldController w)
    {
        var o = w.graphics;
        Section("Источники света");
        w.materialLights = Count("Локальных источников", w.materialLights, 0, 32);
        o.cellLight = GUILayout.Toggle(o.cellLight, "Свет по клеткам и затемнение пещер");
        if (o.cellLight)
        {
            o.lightSteps = Count("Радиус света, кл.", o.lightSteps, 1, 16);
            o.updatesPerSecond = Count("Обновлений в секунду", o.updatesPerSecond, 1, 30);
            o.caveBrightness = Slider("Свет в пещерах", o.caveBrightness, 0, 1);
            o.bounce = Slider("Свет от материалов", o.bounce, 0, 3);
        }
        Section("Тени");
        w.shadows = GUILayout.Toggle(w.shadows, "Показывать тени");
        if (w.shadows)
        {
            o.softShadows = GUILayout.Toggle(o.softShadows, "Мягкие тени");
            o.shadowDistance = Slider("Дальность теней, м", o.shadowDistance, 3, 120);
            if (o.rounded) o.simpleRoundedShadows = GUILayout.Toggle(o.simpleRoundedShadows, "Простые тени скруглённых кубов");
            if (!o.rounded || o.simpleRoundedShadows)
                o.chunkShadows = GUILayout.Toggle(o.chunkShadows, "Объединять тени блоков по чанкам");
        }
        Section("Время суток");
        o.cycle = GUILayout.Toggle(o.cycle, "Смена дня и ночи");
        if (!o.cycle) return;
        o.freezeTime = GUILayout.Toggle(o.freezeTime, "Остановить часы");
        o.hour = Slider("Время, ч", o.hour, 0, 24);
        if (!o.freezeTime) o.daySeconds = Slider("Длина суток, с", o.daySeconds, 1, Mathf.Max(3600, o.daySeconds));
        o.azimuth = Slider("Азимут, °", o.azimuth, 0, 360);
        o.daylight = Slider("Яркость солнца", o.daylight, 0, 3);
        o.moonlight = Slider("Яркость луны", o.moonlight, 0, 1);
    }

    void Effects(WorldController w)
    {
        var o = w.graphics;
        Section("Фильтры и туман");
        w.visualFilters = GUILayout.Toggle(w.visualFilters, "Включить фильтры");
        if (w.visualFilters)
        {
            w.smoothEdges = GUILayout.Toggle(w.smoothEdges, "Сглаживание SMAA");
            o.depthOutline = Slider("Обводка по глубине",o.depthOutline,0,1);
            w.hazeDensity = Slider("Плотность тумана", w.hazeDensity, 0, .1f);
            w.bloomIntensity = Slider("Свечение", w.bloomIntensity, 0, 1);
            w.contrast = Slider("Контраст", w.contrast, -30, 30);
            w.saturation = Slider("Насыщенность", w.saturation, -30, 30);
            w.edgeShade = Slider("Затемнение краёв", w.edgeShade, 0, .5f);
        }
        Section("Повреждения и пыль");
        o.cracks = Slider("Видимость трещин", o.cracks, 0, 1);
        o.scorch = Slider("Обугливание", o.scorch, 0, 1);
        o.dustLimit = Count("Лимит облаков пыли", o.dustLimit, 0, 500);
        if (o.dustLimit > 0)
        {
            o.dustDensity = Slider("Плотность пыли", o.dustDensity, 0, 1);
            o.dustSize = Slider("Размер облаков", o.dustSize, .3f, 4);
            o.dustSeconds = Slider("Время жизни, с", o.dustSeconds, .1f, 4);
        }
        w.animateFragments = GUILayout.Toggle(w.animateFragments, "Декоративные осколки");
        if (w.animateFragments) w.detailBudget = Count("Лимит осколков", w.detailBudget, 0, 4096);
    }

    void World(WorldController w, SandboxUI ui, PowerLineSettings lines)
    {
        Section("Камера и интерфейс");
        w.uiScale = Slider("Масштаб боковой панели", w.uiScale, .5f, 2);
        w.cameraPitch = Slider("Наклон, °", w.cameraPitch, 15, 90);
        w.mouseSensitivity = Slider("Чувствительность мыши", w.mouseSensitivity, .02f, .6f);
        w.lockCameraDist = Slider("Фикс. дистанция, кл.", w.lockCameraDist, 0, Mathf.Max(w.lockCameraDist, Mathf.Max(w.maxCameraDist, 20)));
        GUILayout.Label("При нулевой дистанции масштаб меняется колесом мыши.", note);
        if (w.WindowSize > 0)
        {
            Section($"Открытый мир  ·  сторона окна {w.WindowSize * VoxelWorld.ChunkSize * w.voxelSize:0.#} м");
            GUILayout.Label($"Радиус окна {w.WindowSize/2} кол.  ·  Обзор {w.ViewColumns} кол.  ·  В запасе {w.PreparedColumns} кол.", note);
            if (w.ViewColumns + w.viewReserve + 1 > w.WindowSize / 2)
                GUILayout.Label("Увеличьте радиус окна в инспекторе перед запуском.", note);
            w.viewReserve = Count("Запас за кадром, кол.", w.viewReserve, 0, 4);
            if (w.graphics.frustumCulling && w.viewReserve > 0)
                w.graphics.prebuildChunks = Count("Подготовка, чанков/кадр", w.graphics.prebuildChunks, 0, 32);
            if (w.Player != null)
            {
                w.windowMargin = Count($"Задержка, кол. (сейчас {w.EffectiveMargin})", w.windowMargin, 0, 3);
                w.prefetchColumns = Count("Предзагрузка, кол.", w.prefetchColumns, 0, WorldWindow.MaxPrefetch);
                w.tileSide = Count("Сторона квадрата, кол.", w.tileSide, 1, WorldWindow.MaxSide);
                w.tilesPerBatch = Count("Квадратов за задачу", w.tilesPerBatch, 1, WorldWindow.MaxBatch);
            }
            w.borderRing = Count("Защитное кольцо, кол.", w.borderRing, 1, w.WindowSize/2 - 1);
        }
        if (lines == null) return;
        Section("Линии электропередачи");
        ui.DrawPowerLines(lines, w.library);
        if (lines.enabled && !lines.ValidMaterials(w.library))
            GUILayout.Label("Выберите ткань для провода и твёрдые материалы для опор и изоляторов.", note);
    }

    void Water(WorldController w, SandboxUI ui)
    {
        Section("Жидкости");
        GUILayout.Label("Общие значения действуют, если в карточке материала указано 0.", note);
        w.flowDamping = Slider("Скорость переноса", w.flowDamping, .01f, 1);
        w.minMass = Slider("Порог слияния, доля кл.", w.minMass, .001f, .15f);
        w.skipDryLayers = GUILayout.Toggle(w.skipDryLayers, "Пропускать сухие слои и заполненные клетки");
        w.fastDiffusion = GUILayout.Toggle(w.fastDiffusion, "Ускорять смешивание двух жидкостей");
        w.adaptiveLiquid = GUILayout.Toggle(w.adaptiveLiquid, "Подбирать частоту по времени расчёта");
        if (w.adaptiveLiquid)
        {
            w.liquidShare = Slider("Доля времени на воду", w.liquidShare, .05f, 1);
            float previousMax = w.liquidRateMax;
            w.liquidRateMax = Slider("Максимум шагов/с", w.liquidRateMax, 1, Mathf.Max(120, w.liquidRateMax));
            if (previousMax != w.liquidRateMax) w.liquidRateMin = Mathf.Min(w.liquidRateMin, w.liquidRateMax);
            w.liquidRateMin = Slider("Минимум шагов/с", w.liquidRateMin, 1, Mathf.Max(1, w.liquidRateMax));
            w.liquidSpeedComp = GUILayout.Toggle(w.liquidSpeedComp, "Корректировать перенос при частых шагах");
            if (w.liquidSpeedComp)
                w.liquidSpeedMax = Slider("Предел множителя", w.liquidSpeedMax, .25f, SimulationManager.MaxStableFlowScale);
        }
        Section("Воздействие течения");
        ui.DrawCurrents(ref w.currents, false, w.Player != null);
    }

    void Physics(WorldController w)
    {
        Section("Симуляция");
        w.simInBackground = GUILayout.Toggle(w.simInBackground, "Считать тики в фоновом потоке");
        w.ventAtCeiling = GUILayout.Toggle(w.ventAtCeiling, "Выпускать газы и эффекты через верх мира");
        w.simSleep = GUILayout.Toggle(w.simSleep, "Усыплять неактивные чанки");
        if (w.Player != null) w.simLevels = GUILayout.Toggle(w.simLevels, "Реже обновлять дальние чанки");
        Section("Частицы и обломки");
        w.returnDebrisToWorld = GUILayout.Toggle(w.returnDebrisToWorld, "Возвращать обломки в мир");
        w.particleRemovalPercent = Count("Шанс удаления, %", w.particleRemovalPercent, 0, 100);
        GUILayout.Label(w.returnDebrisToWorld ? "Шанс действует на все частицы при посадке." :
            "Обломки исчезают при посадке. Шанс удаления действует на жидкости.", note);
        var manager = BodyManager.Instance;
        if (!manager) return;
        Section("Ткань и сетка");
        manager.removeDetachedCloth = GUILayout.Toggle(manager.removeDetachedCloth, "Убирать оторванную ткань и рабицу");
        if (manager.removeDetachedCloth)
            manager.detachedClothLifetime = Slider("До удаления, с", manager.detachedClothLifetime, 0, 10);
    }
}
