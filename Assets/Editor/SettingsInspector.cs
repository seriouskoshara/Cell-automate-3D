using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

// Разделы меняют только представление. Пути полей сцены, Undo и переопределения префабов сохраняются.
internal abstract class SettingsInspector<T> : Editor where T : UnityEngine.Object
{
    sealed class Section
    {
        public string key, title, note;
        public bool expanded;
        public readonly List<(SerializedProperty property, GUIContent label, Func<T,bool> enabled)> fields = new();
    }

    readonly List<Section> sections = new();
    SearchField search;
    string query = "";
    protected abstract void Describe();

    protected void Group(string title, string note = null)
    {
        string key = $"CellAutomate.{typeof(T).Name}.{title}";
        sections.Add(new Section { title = title, note = note, key = key,
            expanded = SessionState.GetBool(key, sections.Count == 0) });
    }

    protected void Field(string path, string title, Func<T,bool> enabled = null, string hint = null)
    {
        var property = serializedObject.FindProperty(path);
        if (property == null) throw new ArgumentException($"{typeof(T).Name}.{path}");
        hint ??= string.IsNullOrEmpty(property.tooltip) ? title : property.tooltip;
        sections[^1].fields.Add((property, new GUIContent(title, hint), enabled));
    }

    protected virtual void Summary(T item) { }

    protected virtual void OnEnable()
    {
        search = new SearchField();
        sections.Clear();
        Describe();
    }

    bool Matches(string text) => text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"), new GUIContent("Скрипт"));

        bool filtering = false;
        if (sections.Count > 1)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                query = search.OnToolbarGUI(query);
                filtering = !string.IsNullOrWhiteSpace(query);
                using (new EditorGUI.DisabledScope(filtering))
                {
                    bool expand = sections.Exists(s => !s.expanded);
                    if (GUILayout.Button(expand ? "Развернуть всё" : "Свернуть всё", EditorStyles.miniButton, GUILayout.Width(110)))
                        foreach (var section in sections)
                            SessionState.SetBool(section.key, section.expanded = expand);
                }
            }
        }

        if (!serializedObject.isEditingMultipleObjects && !filtering) Summary((T)target);
        float oldWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = Mathf.Clamp(EditorGUIUtility.currentViewWidth * .49f, 130, 230);
        bool any = false;
        foreach (var section in sections)
        {
            bool all = !filtering || Matches(section.title);
            if (!all && !section.fields.Exists(f => Matches(f.label.text) || Matches(f.property.propertyPath) ||
                                                    Matches(f.label.tooltip))) continue;
            any = true;
            EditorGUILayout.Space(3);
            if (filtering || sections.Count == 1) EditorGUILayout.LabelField(section.title, EditorStyles.boldLabel);
            else
            {
                bool show = EditorGUILayout.Foldout(section.expanded, section.title, true, EditorStyles.foldoutHeader);
                if (show != section.expanded) SessionState.SetBool(section.key, section.expanded = show);
                if (!show) continue;
            }

            using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            if (section.note != null) EditorGUILayout.LabelField(section.note, EditorStyles.wordWrappedMiniLabel);
            foreach (var (property, label, enabled) in section.fields)
            {
                if (!all && !Matches(label.text) && !Matches(property.propertyPath) && !Matches(label.tooltip)) continue;
                using var disabled = new EditorGUI.DisabledScope(!serializedObject.isEditingMultipleObjects &&
                    enabled != null && !enabled((T)target));
                using var indent = new EditorGUI.IndentLevelScope(property.hasVisibleChildren ? 1 : 0);
                EditorGUILayout.PropertyField(property, label, true);
            }
        }
        if (!any) EditorGUILayout.HelpBox("Нет совпадений. Попробуйте название раздела или имя поля в коде.", MessageType.Info);
        EditorGUIUtility.labelWidth = oldWidth;
        serializedObject.ApplyModifiedProperties();
    }
}

[CustomEditor(typeof(WorldController)), CanEditMultipleObjects]
internal sealed class WorldSettingsInspector : SettingsInspector<WorldController>
{
    static bool Terrain(WorldController w) => w.settlement == SettlementMode.Terrain;
    static bool Village(WorldController w) => w.settlement is SettlementMode.Village or SettlementMode.Impact;
    static bool Window(WorldController w) => w.UsesWindow;
    static bool FixedTerrain(WorldController w) => Terrain(w) && !w.openWorld && w.playerEnabled;
    static bool UsesRadius(WorldController w) => w.playerEnabled && (w.simLevels || Window(w) || FixedTerrain(w) && w.streamColumns);
    static bool AutoRadius(WorldController w) => UsesRadius(w) && w.simRadiusAuto;
    static bool Trees(WorldController w) => Terrain(w) && w.gen.treeCount > 0;
    static bool BlockPlayer(WorldController w) => w.playerEnabled && w.useBlockPlayer;

    protected override void Summary(WorldController w)
    {
        var size = w.InitialGridSize;
        string kind = w.UsesWindow ? "Окно" : "Сетка";
        EditorGUILayout.LabelField($"{kind}   {size.x} × {size.y} × {size.z} кл.   ·   {size.x * w.voxelSize:0.##} × {size.z * w.voxelSize:0.##} м", EditorStyles.miniLabel);
        string error = w.GridError();
        if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
        if (Terrain(w) && w.gen.treeCount > 0 && w.gen.treeMaxHeight < w.gen.treeMinHeight)
            EditorGUILayout.HelpBox("Максимальная высота дерева ниже минимальной. Генератор возьмёт минимальную.", MessageType.Warning);
        if (w.adaptiveLiquid && w.liquidRateMin > w.liquidRateMax)
            EditorGUILayout.HelpBox("Минимум шагов воды выше максимума. Расчёт ограничен максимумом.", MessageType.Warning);
        if (AutoRadius(w) && w.minFullRadius > w.maxFullRadius)
            EditorGUILayout.HelpBox("Минимальный радиус больше максимального. При запуске будет использован минимальный.", MessageType.Warning);
        if (Village(w) && w.powerLines.enabled && w.library && !w.powerLines.ValidMaterials(w.library))
            EditorGUILayout.HelpBox("ЛЭП не будут построены. Для проводов выберите ткань, для опор и изоляторов — твёрдые материалы.", MessageType.Warning);
    }

    void Startup(string path, string title, Func<WorldController,bool> enabled = null, string hint = null)
    {
        Field(path, title, w => !Application.isPlaying && (enabled == null || enabled(w)), hint);
    }

    protected override void Describe()
    {
        Group("Мир и материалы", "Режим, размеры и библиотека задаются до запуска. Семя и генерация применяются при пересоздании мира (R).");
        Startup("settlement", "Режим мира");
        Field("remasteredWeapons", "Оружие · программы стволов", w=>w.settlement==SettlementMode.Impact);
        Startup("openWorld", "Открытый мир", Terrain);
        Field("randomSeed", "Случайное семя");
        Field("seed", "Семя мира", w => !w.randomSeed);
        Field("keepTerrain", "Сохранять рельеф", w => Terrain(w) && w.openWorld && !w.randomSeed);
        Startup("library", "Библиотека материалов");
        Startup("voxelSize", "Ребро клетки, м");

        Group("Сетка и загрузка", "В деревне всегда используется окно, для одиночного дома — фиксированная сетка. Колонка занимает 16 × 16 клеток.");
        Startup("windowRadius", "Радиус окна, кол.", Window);
        Startup("sx", "Ширина X, кл.", w => !Window(w) || w.windowRadius == 0);
        Startup("sy", "Высота Y, кл.", w => !Window(w));
        Startup("sz", "Глубина Z, кл.", w => !Window(w) || w.windowRadius == 0);
        Field("borderRing", "Защитное кольцо, кол.", w => Window(w) || FixedTerrain(w) && w.streamColumns);
        Field("distantLifetimes", "Старение вдали", w => Window(w) && w.playerEnabled);
        Field("viewReserve", "Запас за кадром, кол.", Window);
        Field("graphics.prebuildChunks", "Подготовка, чанков/кадр", w => Window(w) && w.viewReserve > 0 && w.graphics.frustumCulling);
        Field("windowMargin", "Задержка сдвига, кол.", w => Window(w) && w.playerEnabled);
        Field("prefetchColumns", "Предзагрузка, кол.", w => Window(w) && w.playerEnabled);
        Field("tileSide", "Сторона квадрата, кол.", w => Window(w) && w.playerEnabled);
        Field("tilesPerBatch", "Квадратов за задачу", w => Window(w) && w.playerEnabled);
        Field("streamColumns", "Выгружать колонки", FixedTerrain, "Только для фиксированного рельефа с игроком.");
        Field("streamLoadRadius", "Радиус загрузки, кол.", w => FixedTerrain(w) && w.streamColumns);
        Field("unloadMargin", "Запас выгрузки, кол.", w => FixedTerrain(w) && w.streamColumns);

        Group("Дома и деревня", "Каталог используется для дома и деревни. ЛЭП и обжитые дворы доступны в обоих режимах деревни.");
        Field("estates", "Генератор хозяйств", w => !Terrain(w));
        Field("houseModels", "Каталог моделей", w => !Terrain(w));
        Field("houseTurns", "Поворот дома × 90°", w => w.settlement == SettlementMode.House);
        Field("evolution","Циклы заражения",Village);
        Field("occupiedPercent", "Обжитые дворы, %", Village);
        Field("villageCatalog","Жители, дворы и оружие",Village,
            "Снимок при генерации. Control Street включает проверочную улицу, Hour задаёт время встречи. В игре F8 открывает профайлер.");
        Field("villageEnemies", "Заражённые до падения (стенд)", w=>w.settlement==SettlementMode.Village);
        Field("showEnemyPaths", "Маршруты и цели заражённых", w=>w.settlement==SettlementMode.Village && w.villageEnemies);
        Field("powerLines", "Линии электропередачи", Village, "ЛЭП, опоры, провода, изоляторы, шаг и провис. Изменения применяются при генерации (R).");

        Group("Рельеф и растительность", "Только для режима «Прежний рельеф». В деревне ландшафт задаёт её план.");
        Field("gen.genHeight", "Высота генерации, кл.", Terrain);
        Field("gen.baseHeight", "Высота основания, кл.", Terrain);
        Field("gen.amplitude", "Высота холмов, кл.", Terrain);
        Field("gen.scale", "Частота холмов", Terrain);
        Field("gen.detail", "Неровности, кл.", Terrain);
        Field("gen.waterLevel", "Уровень воды, кл.", Terrain);
        Field("gen.grassDensity", "Густота травы", Terrain);
        Field("gen.treeCount", "Количество деревьев", Terrain);
        Field("gen.treeMinHeight", "Мин. высота дерева, кл.", Trees);
        Field("gen.treeMaxHeight", "Макс. высота дерева, кл.", Trees);
        Field("gen.crownRadius", "Радиус кроны, кл.", Trees);
        Field("gen.branchCount", "Ветвей на дереве", Trees);
        Field("gen.branchLength", "Длина ветви, кл.", Trees);

        Group("Игрок, оружие и интерфейс", "Игрок и оружие создаются при запуске. Модель оружия крепится к блочному персонажу.");
        Startup("playerEnabled", "Создать игрока");
        foreach (var group in new[] { "playerVitals", "enemyVitals" })
        {
            string label = group == "playerVitals" ? "Игрок" : "Противник";
            Startup(group+".maxHP",label+" • здоровье", w => w.playerEnabled);
            Startup(group+".walkSpeed",label+" • скорость, м/с", w => w.playerEnabled,
                group == "playerVitals" ? "Ходьба при средней комплекции. Бег, присед и плавание зависят от неё." :
                "Учебный противник. Скорости заражённых задаются в каталоге жителей.");
            Field(group+".physical",label+" • физическая защита");
            Field(group+".blast",label+" • взрыв");
            Field(group+".fire",label+" • огонь");
            Field(group+".electric",label+" • ток");
            Field(group+".chemical",label+" • химия");
            Field(group+".suffocation",label+" • удушье");
        }
        Startup("useBlockPlayer", "Блочная модель", w => w.playerEnabled);
        Startup("playerModel", "Модель игрока", BlockPlayer, "В деревне задаёт скелет и анимации жителя двора 0. Если модель не задана, используется встроенный пример.");
        Field("playerDiameterCells", "Диаметр игрока, кл.", w => BlockPlayer(w) || Village(w), "Также задаёт ширину проходов в деревне.");
        Field("dodgeDistance", "Дальность рывка, м", w => w.playerEnabled, "Двойной Shift. На ровной земле без замедления.");
        Startup("shooterEnabled", "Разрешить стрельбу", w => w.playerEnabled);
        Startup("weaponModel", "Модель оружия", w => BlockPlayer(w) && w.shooterEnabled);
        Field("brush", "Радиус кисти, кл.");
        Field("uiScale", "Масштаб панели");

        Group("Звук");
        Field("sounds.master","Общая громкость");
        Field("sounds.music","Музыка");
        Field("sounds.weapons","Оружие");
        Field("sounds.steps","Шаги");
        Field("sounds.impacts","Взрывы и удары");
        Field("sounds.animals","Животные");
        Field("sounds.speech","Речь жителей");
        Field("sounds.ambience","Окружение");
        Field("sounds.mutants","Голоса мутантов");
        Field("sounds.heartbeat","Сердцебиение");
        Field("sounds.effects","Сигналы");
        Field("sounds.occlusion","Приглушать за стенами");
        Group("Камера");
        Field("cameraPitch", "Наклон, °");
        Field("mouseSensitivity", "Чувствительность мыши");
        Field("eyeMotion", "Покачивание при ходьбе от первого лица");
        Field("playerScreenY", "Игрок от низа экрана", w => w.playerEnabled, "Доля высоты кадра. 0,5 — центр.");
        Field("aimPan", "Сдвиг при прицеливании", w => w.playerEnabled, "Максимальное смещение в долях высоты кадра. 0 отключает сдвиг.");
        Field("lockCameraDist", "Фикс. дистанция, кл.");
        Field("maxCameraDist", "Предел зума, кл.", w => w.lockCameraDist <= 0, "Отдаление также ограничено загруженной областью без замороженного кольца.");
        Field("cameraHeightMode", "Высота камеры", w => w.playerEnabled);
        Field("cameraBaseLevel", "Высота цели, кл.", w => w.playerEnabled && w.cameraHeightMode == CameraController.HeightMode.Fixed);
        Field("cameraSmoothTime", "Сглаживание, с", w => w.playerEnabled && w.cameraHeightMode == CameraController.HeightMode.Damped);

        Group("Симуляция и радиус активности", "Радиус также задаёт минимальный запас загрузки вокруг игрока.");
        Field("stepsPerSecond", "Тиков в секунду");
        Field("simInBackground", "Фоновый расчёт");
        Field("ventAtCeiling", "Открытый верх", hint: "Удалять газы и эффекты на верхнем слое мира.");
        Field("simSleep", "Сон неактивных чанков");
        Field("sleepAfter", "До сна, тиков", w => w.simSleep || w.adaptiveLiquid, "Также ограничивает минимальную частоту расчёта жидкости.");
        Field("simLevels", "Реже считать вдали", w => w.playerEnabled);
        Field("reducedPeriod", "Период вдали, тиков", w => w.playerEnabled && w.simLevels);
        Field("simRadiusAuto", "Радиус по обзору", UsesRadius);
        Field("fullRadius", "Полный расчёт, чанков", w => UsesRadius(w) && !w.simRadiusAuto);
        Field("autoRadiusScale", "Множитель радиуса обзора", AutoRadius, "1,125 добавляет 12,5% к расстоянию до дальнего угла кадра.");
        Field("minFullRadius", "Мин. радиус, чанков", AutoRadius);
        Field("maxFullRadius", "Макс. радиус, чанков", AutoRadius, "Ограничивает запас. Весь кадр до дна мира всегда входит в полный расчёт.");

        Group("Жидкости и частота расчёта", "Скорость и порог слияния используются, когда у материала соответствующее значение равно нулю.");
        Field("flowDamping", "Скорость переноса");
        Field("minMass", "Порог слияния, доля кл.");
        Field("skipDryLayers", "Пропуск сухих слоёв");
        Field("fastDiffusion", "Быстрое смешивание");
        Field("adaptiveLiquid", "Адаптивная частота");
        Field("liquidShare", "Доля времени на воду", w => w.adaptiveLiquid);
        Field("liquidRateMin", "Минимум шагов/с", w => w.adaptiveLiquid);
        Field("liquidRateMax", "Максимум шагов/с", w => w.adaptiveLiquid);
        Field("liquidSpeedComp", "Коррекция переноса", w => w.adaptiveLiquid);
        Field("liquidSpeedMax", "Предел множителя", w => w.adaptiveLiquid && w.liquidSpeedComp);

        Group("Воздействие течения");
        Field("currents.enabled", "Влияние течения");
        Field("currents.inertia", "Инерция потока", w => w.currents.enabled);
        Field("currents.vortices", "Завихрения у преград", w => w.currents.enabled);
        Field("currents.powder", "Снос сыпучих веществ", w => w.currents.enabled);
        Field("currents.gas", "Снос газов", w => w.currents.enabled);
        Field("currents.effects", "Снос эффектов", w => w.currents.enabled);
        Field("currents.bodies", "Снос и поворот тел", w => w.currents.enabled);
        Field("currents.cloth", "Отклонение ткани", w => w.currents.enabled);
        Field("currents.player", "Снос игрока", w => w.currents.enabled && w.playerEnabled);
        Field("currents.particles", "Снос частиц", w => w.currents.enabled);
        Field("currents.erosion", "Размывание грунта", w => w.currents.enabled);
        Field("currents.pressure", "Разрушение напором", w => w.currents.enabled);
        Field("currents.uproot", "Отрыв растений", w => w.currents.enabled);

        Group("Частицы и обломки");
        Startup("maxParticles", "Лимит частиц", hint: "Размер пула при запуске. Минимум 100.");
        Field("returnDebrisToWorld", "Возвращать обломки");
        Field("particleRemovalPercent", "Шанс удаления, %");
        Field("tinyPieceCells", "Порог рассыпания, кл.");
        Field("animateFragments", "Декоративные осколки");
        Field("detailBudget", "Лимит осколков", w => w.animateFragments);

        Group("Кровь");
        Field("blood.enabled","Включить кровотечение");
        Field("blood.impact","Брызги при попадании, ×",w=>w.blood.enabled);
        Field("blood.fatal","При смертельном попадании, ×",w=>w.blood.enabled);
        Field("blood.sever","При отрыве конечности, ×",w=>w.blood.enabled);
        Field("blood.splashVolume","Объём одной брызги, кл.",w=>w.blood.enabled);
        Field("blood.dripVolume","Объём одной капли, кл.",w=>w.blood.enabled);
        Field("blood.woundRate","Из раны, капель/с",w=>w.blood.enabled);
        Field("blood.limbRate","С отделённой части, капель/с",w=>w.blood.enabled);
        Field("blood.woundSeconds","Кровотечение при отрыве, с",w=>w.blood.enabled);
        Field("blood.corpseRate","После смерти, капель/с",w=>w.blood.enabled);
        Field("blood.corpseSeconds","После смерти, с",w=>w.blood.enabled);
        Field("blood.poolVolume","Дополнительно из лежащего тела, кл.",w=>w.blood.enabled);

        Group("Графика и геометрия");
        Field("graphics.counters", "Показатели кадра");
        Field("graphics.renderScale", "Масштаб рендера");
        Field("graphics.frustumCulling", "Отсечение вне кадра");
        Field("graphics.gpuInstances", "Отбор кубов и эффекты на GPU");
        Field("graphics.surfaceDetail", "Рисунок поверхностей");
        Field("graphics.grassRecovery", "Подъём травы, с");
        Field("graphics.depthOutline", "Обводка по глубине", w => w.visualFilters);
        Field("heightShade", "Оттенок по высоте");
        Field("graphics.refraction", "Преломление света");
        Field("graphics.rounded", "Скруглять рёбра");
        Field("graphics.radius", "Радиус, доля клетки", w => w.graphics.rounded);
        Field("graphics.roundDistance", "Дальность, м", w => w.graphics.rounded);

        Group("Освещение и тени");
        Field("materialLights", "Локальных источников");
        Field("graphics.beamAngle", "Угол луча, °");
        Field("graphics.sightMargin", "Запас обзора с каждой стороны, °");
        Field("graphics.sightRadius", "Круговой обзор, м");
        Field("graphics.showSightRadius", "Показывать границу круга");
        Field("graphics.lampNoticeRange", "Обнаружение света врагами, м");
        Field("graphics.beamRange", "Дальность луча и обзора, м");
        Field("graphics.beamTilt", "Наклон без цели, ° вниз");
        Field("graphics.cellLight", "Свет по клеткам");
        Startup("graphics.maxLightCells", "Лимит клеток света", w => w.graphics.cellLight);
        Field("graphics.lightSteps", "Радиус света, кл.", w => w.graphics.cellLight);
        Field("graphics.updatesPerSecond", "Обновлений в секунду", w => w.graphics.cellLight);
        Field("graphics.caveBrightness", "Свет в пещерах", w => w.graphics.cellLight);
        Field("graphics.bounce", "Свет от материалов", w => w.graphics.cellLight);
        Field("shadows", "Показывать тени");
        Field("graphics.softShadows", "Мягкие тени", w => w.shadows);
        Field("graphics.shadowDistance", "Дальность теней, м", w => w.shadows);
        Field("graphics.simpleRoundedShadows", "Простые тени скруглений", w => w.shadows && w.graphics.rounded);
        Field("graphics.chunkShadows", "Тени по чанкам", w => w.shadows && (!w.graphics.rounded || w.graphics.simpleRoundedShadows));

        Group("Время суток");
        Field("graphics.cycle", "Смена дня и ночи");
        Field("graphics.freezeTime", "Остановить часы", w => w.graphics.cycle);
        Field("graphics.hour", "Время, ч", w => w.graphics.cycle);
        Field("graphics.daySeconds", "Длина суток, с", w => w.graphics.cycle && !w.graphics.freezeTime);
        Field("graphics.azimuth", "Азимут, °", w => w.graphics.cycle);
        Field("graphics.daylight", "Яркость солнца", w => w.graphics.cycle);
        Field("graphics.moonlight", "Яркость луны", w => w.graphics.cycle);
        Field("graphics.moonColor", "Цвет лунного света", w => w.graphics.cycle);

        Group("Повреждения и пыль");
        Field("graphics.impactWaveStrength", "Сила ударной волны, %");
        Field("graphics.cracks", "Видимость трещин");
        Field("graphics.scorch", "Обугливание");
        Field("graphics.dustLimit", "Лимит облаков пыли");
        Field("graphics.dustDensity", "Плотность пыли", w => w.graphics.dustLimit > 0);
        Field("graphics.dustSize", "Размер облаков", w => w.graphics.dustLimit > 0);
        Field("graphics.dustSeconds", "Время жизни, с", w => w.graphics.dustLimit > 0);
        Field("graphics.dustColor", "Цвет пыли", w => w.graphics.dustLimit > 0);

        Group("Фильтры и туман");
        Field("visualFilters", "Включить фильтры");
        Field("smoothEdges", "Сглаживание SMAA", w => w.visualFilters);
        Field("hazeDensity", "Плотность тумана", w => w.visualFilters);
        Field("hazeColor", "Цвет тумана", w => w.visualFilters && w.hazeDensity > 0);
        Field("bloomIntensity", "Свечение", w => w.visualFilters);
        Field("contrast", "Контраст", w => w.visualFilters);
        Field("saturation", "Насыщенность", w => w.visualFilters);
        Field("edgeShade", "Затемнение краёв", w => w.visualFilters);
    }
}

[CustomEditor(typeof(BodyManager)), CanEditMultipleObjects]
internal sealed class BodySettingsInspector : SettingsInspector<BodyManager>
{
    protected override void Describe()
    {
        Group("Тела и столкновения");
        Field("massScale", "Множитель массы");
        Field("killBelowY", "Удалять ниже Y, м");
        Field("haloMargin", "Запас коллайдеров, м");
        Field("maxHaloBoxes", "Свободных коллайдеров");

        Group("Создание и раскол", "B и V создают ящики из материалов библиотеки. C вырезает связный фрагмент из мира.");
        Field("spawnMaterial", "Материал ящика (B)");
        Field("spawnMaterial2", "Материал ящика (V)");
        Field("spawnSize", "Ребро ящика, кл.");
        Field("spawnHeight", "Высота над целью, м");
        Field("cutRadius", "Радиус вырезания, кл.");
        Field("maxCutCells", "Лимит клеток в теле");
        Field("minPieceCells", "Мин. осколок, кл.", hint: "При расколе уже созданного тела меньшие фрагменты исчезают. Порог рассыпания при потере опоры задаётся в настройках мира.");

        Group("Опоры и обрушение");
        Field("supportEnabled", "Проверять опоры");
        Field("anchorMaterials", "Материалы опор", b => b.supportEnabled);
        Field("indestructibleAnchors", "Опора на неразрушимое", b => b.supportEnabled);
        Field("supportMargin", "Запас проверки, кл.", b => b.supportEnabled);
        Field("maxSupportSuspects", "Лимит проверок", b => b.supportEnabled);
        Field("crumblePerFrame", "Обрушать, кл./кадр", b => b.supportEnabled);
        Field("supportFromEvents", "При потере клетки", b => b.supportEnabled);
        Field("supportEventsPerFrame", "Событий за кадр", b => b.supportEnabled && b.supportFromEvents);
        Field("supportBodiesPerFrame", "Новых тел за кадр", b => b.supportEnabled && b.supportFromEvents);
        Field("burningPieceCells", "Порог горящих обломков, кл.");

        Group("Удары и толчки");
        Field("blastImpulse", "Импульс взрыва");
        Field("blastMaxSpeed", "Предел разгона, м/с");
        Field("pushAccel", "Ускорение, м/с²");
        Field("pushMassRef", "Масса полного толчка");

        Group("Вода и плавучесть");
        Field("evictPerTick", "Вытеснение, кл./тик");
        Field("buoyancyScale", "Выталкивающая сила");
        Field("waterDrag", "Торможение, 1/с");
        Field("waterAngDrag", "Гашение вращения, 1/с");

        Group("Песок и сыпучие материалы");
        Field("sandCollides", "Твёрдые столкновения");
        Field("displacePowder", "Вытеснять сыпучее");
        Field("sandEnabled", "Сопротивление песка");
        Field("sandDensityScale", "Множитель плотности", b => b.sandEnabled);
        Field("sandCd", "Сопротивление Cd", b => b.sandEnabled);
        Field("sandDrag", "Торможение, 1/с", b => b.sandEnabled);
        Field("sandUpDrag", "Гашение отскока, 1/с", b => b.sandEnabled);
        Field("sandAngDrag", "Гашение вращения, 1/с", b => b.sandEnabled);
        Field("sandMaxAngVel", "Макс. вращение, рад/с", b => b.sandEnabled);
        Field("sandHold", "Удерживать в песке", b => b.sandEnabled);
        Field("sandHoldSpeed", "Порог скорости, м/с", b => b.sandEnabled && b.sandHold);

        Group("Двери и замки", "Размер и угол ниже применяются к простой двери без модели.");
        Field("doorModel", "Модель двери (H)");
        Field("doorWidth", "Ширина, кл.", b => !b.doorModel);
        Field("doorHeight", "Высота, кл.", b => !b.doorModel);
        Field("doorOpenAngle", "Угол открытия, °", b => !b.doorModel);
        Field("doorKeys", "Ключи игрока");

        Group("Ткань, сетка и провода", "Размер в кубиках используется для сетки и полотна без модели.");
        Field("clothModel", "Модель ткани (J)");
        Field("clothMaterial", "Материал отрисовки", hint: "Используется материал с шейдером VoxelLiquid.");
        Field("clothWidth", "Ширина, кубиков");
        Field("clothHeight", "Высота, кубиков");
        Field("maxClothSheets", "Лимит полотен", hint: "Заборы и провода в лимит не входят.");
        Field("clothIterations", "Итераций за шаг");
        Field("clothWind", "Ветер по осям");
        Field("removeDetachedCloth", "Удалять обрывки");
        Field("detachedClothLifetime", "До удаления, с", b => b.removeDetachedCloth);
    }
}

[CustomEditor(typeof(ParallelSwitch)), CanEditMultipleObjects]
internal sealed class ParallelSettingsInspector : SettingsInspector<ParallelSwitch>
{
    protected override void Describe()
    {
        Group("Параллельная симуляция", "Фоновый тик задаётся в настройках мира. Здесь выбирается число потоков внутри тика.");
        Field("parallel", "Несколько потоков");
        Field("threads", "Потоков (0 — авто)", p => p.parallel);
    }
}

[CustomEditor(typeof(BlockModelActor)), CanEditMultipleObjects]
internal sealed class ActorSettingsInspector : SettingsInspector<BlockModelActor>
{
    protected override void Describe()
    {
        Group("Модель и анимация");
        Field("model", "Блочная модель");
        Field("cellSize", "Ребро клетки, м");
        Field("startClip", "Начальная анимация");
        Field("fitPlayer", "Подогнать под игрока");
    }
}

internal abstract class DiagnosticsInspector<T> : SettingsInspector<T> where T : MonoBehaviour
{
    protected override void Describe()
    {
        Group("Условия проверки");
        Field("library", "Библиотека материалов");
        Field("stepsPerSecond", "Тиков в секунду");
        Optional("testSeed", "Семя теста");
        Optional("seed", "Семя теста");
        Optional("ticks", "Тиков на тест");
        Optional("spikeThreshold", "Скачок массы за тик");
        Optional("maxRemovedPercent", "Допуск потерь, %");
        Optional("ticksT01", "Тиков в T01");
        Optional("ticksT05", "Тиков в T05");
        Optional("benchWarmup", "Прогрев, тиков");
        Optional("benchTicks", "Замер, тиков");

        Group("Номера материалов");
        Field("idStone", "Камень");
        Optional("idSand", "Песок");
        Optional("idWetSand", "Мокрый песок");
        Field("idWater", "Вода");
        Optional("idWood", "Дерево");
        Optional("idIce", "Лёд");
        Optional("idFire", "Огонь");
        Optional("idSmoke", "Дым");
        Optional("idSteam", "Пар");
    }

    void Optional(string path, string title)
    {
        if (serializedObject.FindProperty(path) != null) Field(path, title);
    }
}

[CustomEditor(typeof(AllTests)), CanEditMultipleObjects]
internal sealed class TestSuiteInspector : DiagnosticsInspector<AllTests> { }
[CustomEditor(typeof(SimTestRunner)), CanEditMultipleObjects]
internal sealed class SimulationTestsInspector : DiagnosticsInspector<SimTestRunner> { }
[CustomEditor(typeof(SimMassTest)), CanEditMultipleObjects]
internal sealed class MassTestsInspector : DiagnosticsInspector<SimMassTest> { }
[CustomEditor(typeof(ChunkTest)), CanEditMultipleObjects]
internal sealed class ChunkTestsInspector : DiagnosticsInspector<ChunkTest> { }

internal abstract class ProbeInspector<T> : SettingsInspector<T> where T : MonoBehaviour
{
    protected override void Describe()
    {
        Group("Замер производительности");
        Field("warmupFrames", "Прогрев, кадров");
        Field("framesToMeasure", "Кадров на замер");
        if (typeof(T) == typeof(RenderProbe)) Field("offscreen", "Камера вне экрана");
    }
}

[CustomEditor(typeof(FrameProbe)), CanEditMultipleObjects]
internal sealed class FrameProbeInspector : ProbeInspector<FrameProbe> { }
[CustomEditor(typeof(RenderProbe)), CanEditMultipleObjects]
internal sealed class RenderProbeInspector : ProbeInspector<RenderProbe> { }
