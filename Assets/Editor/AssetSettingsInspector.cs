using CellRules;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(MaterialLibrary)), CanEditMultipleObjects]
internal sealed class LibrarySettingsInspector : SettingsInspector<MaterialLibrary>
{
    bool showBody;
    int current;
    static readonly string[] labels=System.Array.ConvertAll(BodyMaterials.All,k=>
        (k.Animal?"Животные":k.first<55?"Люди":"Ткани")+"  /  "+k.name+"  ·  "+k.Range);

    protected override void Summary(MaterialLibrary library)
    {
        showBody=EditorGUILayout.Foldout(showBody,"Материалы тела",true,EditorStyles.foldoutHeader);
        if(!showBody)return;
        using var box=new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
        current=EditorGUILayout.Popup("Воксели",current,labels);
        var defaults=BodyMaterials.All[current].initial;
        var settings=library.bodyMaterials;
        var saved=settings.Find(s=>s.key==defaults.key);
        var edit=(saved??defaults).Copy();
        EditorGUI.BeginChangeCheck();
        edit.density=EditorGUILayout.Slider("Плотность",edit.density,.01f,10);
        edit.strength=EditorGUILayout.Slider("Прочность",edit.strength,.01f,20);
        edit.blood=EditorGUILayout.IntSlider("Кровь, из 10",edit.blood,0,10);
        edit.recolor=EditorGUILayout.Toggle("Свой цвет",edit.recolor);
        if(edit.recolor)
            edit.color=EditorGUILayout.ColorField(new GUIContent("Цвет"),edit.color,true,false,false);
        bool changed=EditorGUI.EndChangeCheck();
        using var disabled=new EditorGUI.DisabledScope(saved==null);
        bool reset=GUILayout.Button("Вернуть настройки материала");
        if(!changed && !reset)return;
        Undo.RecordObject(library,"Материал тела");
        settings.Remove(saved);
        if(!reset)settings.Add(edit);
        EditorUtility.SetDirty(library);
    }

    protected override void Describe()
    {
        Group("Материалы", "Номер материала зависит от позиции в списке. Перестановка меняет ссылки в сохранённых мирах.");
        Field("materials", "Библиотека");
        Group("Реакции");
        Field("rules", "Правила");
    }
}

[CustomEditor(typeof(BlockModel)), CanEditMultipleObjects]
internal sealed class ModelSettingsInspector : SettingsInspector<BlockModel>
{
    static bool Rig(BlockModel m) => m.rig.enabled;
    static bool Door(BlockModel m) => m.furnitureKind == BlockModel.FurnitureKind.Door;
    static bool Cloth(BlockModel m) => m.furnitureKind == BlockModel.FurnitureKind.Cloth;

    protected override void Describe()
    {
        Group("Модель и назначение");
        Field("library", "Библиотека материалов");
        Field("houseRole", "Роль в доме");
        Field("houseVariant", "Вариант", m => m.houseRole != BlockModel.HouseRole.None);
        Field("furnishing","Размещение и содержимое",m=>m.houseRole!=BlockModel.HouseRole.None);
        Field("furnitureKind", "Механизм");
        Field("blocks", "Кубы");
        Field("parts", "Части модели");
        Field("attachments", "Крепления");

        Group("Дверь и замок");
        Field("door.pivot", "Точка вращения", Door);
        Field("door.axis", "Ось вращения", Door);
        Field("door.openAngle", "Угол открытия, °", Door);
        Field("door.bothWays", "В обе стороны", Door);
        Field("door.buttonSpeed", "Открытие (U), °/с", Door);
        Field("door.damping", "Торможение", Door);
        Field("door.closer", "Доводчик", Door);
        Field("door.lowerHinge", "Нижняя петля", Door);
        Field("door.upperHinge", "Верхняя петля", Door);
        Field("door.lockType", "Тип замка", Door);
        Field("door.startLocked", "Запереть при старте", m => Door(m) && m.door.lockType != BlockModel.DoorLock.None);
        Field("door.keyId", "Ключ", m => Door(m) && m.door.lockType == BlockModel.DoorLock.Key);
        Field("door.customLock", "Задать точку замка", m => Door(m) && m.door.lockType != BlockModel.DoorLock.None);
        Field("door.lockPoint", "Положение замка", m => Door(m) && m.door.customLock && m.door.lockType != BlockModel.DoorLock.None);

        Group("Полотно и крепления");
        Field("cloth.materialId", "Номер материала", Cloth);
        Field("cloth.corner", "Начальный угол", Cloth);
        Field("cloth.widthAxis", "Ось ширины", Cloth);
        Field("cloth.downAxis", "Направление вниз", Cloth);
        Field("cloth.width", "Ширина, кл.", Cloth);
        Field("cloth.height", "Высота, кл.", Cloth);
        Field("cloth.pins", "Крепления", Cloth);
        Field("cloth.iterations", "Итераций за шаг", Cloth);
        Field("cloth.windScale", "Множитель ветра", Cloth);

        Group("Позы и анимация");
        Field("savedPoses", "Сохранённые позы");
        Field("motions", "Анимации");
        Field("idleClip", "Покой");
        Field("walkClip", "Ходьба");
        Field("jumpClip", "Прыжок");
        Field("shotClip", "Выстрел");
        Field("reloadClip", "Перезарядка");

        Group("Скелет и движение");
        Field("rig.enabled", "Включить кинематику");
        Field("rig.spine", "Позвоночник", Rig);
        Field("rig.head", "Голова", Rig);
        Field("rig.leftLeg", "Левая нога", Rig);
        Field("rig.rightLeg", "Правая нога", Rig);
        Field("rig.leftArm", "Левая рука", Rig);
        Field("rig.rightArm", "Правая рука", Rig);
        Field("rig.primary", "Правый хват", Rig);
        Field("rig.support", "Левый хват", Rig);
        Field("rig.hold", "Положение оружия", Rig);
        Field("rig.stride", "Длина шага, кл.", Rig);
        Field("rig.lift", "Подъём стопы, кл.", Rig);
        Field("rig.probe", "Поиск опоры, кл.", Rig);
        Field("rig.footWeight", "Влияние стоп", Rig);
        Field("rig.handWeight", "Влияние рук", Rig);
        Field("rig.breath", "Дыхание, °", Rig);
        Field("rig.sway", "Покачивание, °", Rig);
        Field("rig.kick", "Отдача, °", Rig);
        Field("rig.recovery", "Возврат, с", Rig);
        Field("rig.releaseEvent", "Событие отпускания", Rig);
        Field("rig.grabEvent", "Событие захвата", Rig);
    }
}

// Для вложенных элементов сохраняем штатные списки, диапазоны и редактор функций.
[CustomPropertyDrawer(typeof(MatDef))]
[CustomPropertyDrawer(typeof(Rule))]
[CustomPropertyDrawer(typeof(RuleCond))]
[CustomPropertyDrawer(typeof(SpaceCondition))]
[CustomPropertyDrawer(typeof(RuleResult))]
[CustomPropertyDrawer(typeof(ResultSet))]
[CustomPropertyDrawer(typeof(BlockModel.Block))]
[CustomPropertyDrawer(typeof(BlockModel.Part))]
[CustomPropertyDrawer(typeof(BlockModel.Attachment))]
[CustomPropertyDrawer(typeof(BlockModel.SavedPose))]
[CustomPropertyDrawer(typeof(BlockModel.JointAngle))]
[CustomPropertyDrawer(typeof(BlockMotion))]
[CustomPropertyDrawer(typeof(BlockMotion.Key))]
[CustomPropertyDrawer(typeof(BlockMotion.Marker))]
[CustomPropertyDrawer(typeof(BlockRig.Chain))]
internal sealed class AssetElementDrawer : PropertyDrawer
{
    static string Title(SerializedProperty field) => field.name switch
    {
        "id" => "Номер", "name" => "Название", "enabled" => "Включено",
        "exposure" => "Воздействие на персонажа", "worldOnly" => "Только мир, без внешнего слоя",
        "kind" => "Тип материала", "color" => "Цвет", "colorVariation" => "Разброс оттенков",
        "stainMode" => "Следы на поверхностях", "stainColor" => "Цвет следа", "wetness" => "Сила мокрости",
        "surfaceTexture" => "Текстура поверхности", "normalMap" => "Карта нормалей",
        "pattern" => "Рисунок", "detail" => "Детализация", "patternScale" => "Масштаб рисунка",
        "roughness" => "Шероховатость", "metallic" => "Металличность",
        "anchor" => "Опора растения", "passThrough" => "Можно пройти сквозь", "parting" => "Расступание",
        "density" => "Плотность", "currentResponse" => "Отклик на течение",
        "clothStiffness" => "Жёсткость ткани", "clothStretch" => "Растяжение ткани",
        "clothSail" => "Парусность", "clothHole" => "Отверстие, кубиков",
        "absorbency" => "Впитываемость", "flammability" => "Горючесть",
        "brushVolume" => "Объём кисти, доля кл.", "viscosity" => "Вязкость", "buoyancy" => "Плавучесть",
        "flowRange" => "Растекание", "lifetime" => "Время жизни, с", "decayInto" => "Продукт распада",
        "size" => "Размер куба", "glow" => "Свечение", "transmission" => "Пропускание света",
        "bevel" => "Скос", "fragmentStyle" => "Форма частиц", "fragmentSize" => "Размер частиц",
        "fragmentSpin" => "Вращение, °/с", "fragmentStretch" => "Вытягивание", "fragmentExtras" => "Доп. частиц",
        "minMass" => field.propertyPath.StartsWith("materials.") ? "Порог слияния" : "Мин. масса",
        "flowDamping" => "Скорость переноса", "erodibility" => "Размываемость", "strength" => "Прочность",
        "damageThreshold" => "Порог повреждения", "indestructible" => "Неразрушаемый", "stateKind" => "Тип состояния", "stateMerge" => "Слияние состояний",

        "trigger" => "Условие запуска", "materialX" => "Материал X", "materialY" => "Материал Y",
        "condX" => "Условия для X", "condY" => "Условия для Y", "sets" => "Варианты исхода",
        "maxMass" => "Макс. масса", "stateOp" => "Сравнение состояния", "stateValue" => "Значение состояния",
        "spaces" => "Свободное место", "direction" => "Направление", "radius" => "Радиус, кл.", "count" => "Количество",
        "target" => "Цель", "action" => "Действие", "material" => "Материал", "function" => "Функция",
        "args" => "Аргументы", "stateMode" => "Изменение состояния", "stateMin" => "Мин. значение",
        "stateMax" => "Макс. значение", "chance" => "Вероятность", "noSpace" => "Если нет места",
        "mass" => "Перенос массы", "amount" => "Количество", "weight" => "Вес варианта", "results" => "Результаты",

        "min" => "Начальный угол", "divisions" => "Делений на клетку", "materialId" => "Номер материала",
        "clothPin" => "Закрепить ткань", "slope" => "Скос", "partId" => "Номер части",
        "parentId" => "Родитель", "pivot" => "Точка вращения", "axis" => "Ось", "mirrorId" => "Зеркальная часть",
        "lower" => "Нижняя граница, °", "upper" => field.propertyType == SerializedPropertyType.Vector3 ? "Верхняя граница, °" : "Начало цепи",
        "middle" => "Середина цепи", "end" => "Конец цепи", "degrees" => "Углы, °", "joints" => "Суставы",
        "key" => "Ключ", "mounted" => "Закреплённая модель", "socketKey" => "Ключ разъёма",
        "socketName" => "Название разъёма", "position" => "Положение", "euler" => "Поворот, °",
        "time" => "Время, с", "duration" => "Длительность, с", "loop" => "Повторять", "smooth" => "Сглаживание",
        "keys" => "Ключевые кадры", "events" => "События",
        _ => field.displayName
    };

    static float Rows(SerializedProperty property, Rect rect, bool draw)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (!property.isExpanded) return height;
        using var field = property.Copy();
        using var indent = new EditorGUI.IndentLevelScope();
        if (!field.NextVisible(true)) return height;
        do
        {
            if (field.depth != property.depth + 1) break;
            height += EditorGUIUtility.standardVerticalSpacing;
            var caption = new GUIContent(Title(field), field.tooltip);
            float row = EditorGUI.GetPropertyHeight(field, caption, true);
            if (draw) EditorGUI.PropertyField(new Rect(rect.x, rect.y + height, rect.width, row), field, caption, true);
            height += row;
        } while (field.NextVisible(false));
        return height;
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => Rows(property, default, false);

    public override void OnGUI(Rect rect, SerializedProperty property, GUIContent label)
    {
        using var scope = new EditorGUI.PropertyScope(rect, label, property);
        var line = new Rect(rect.x, rect.y, rect.width, EditorGUIUtility.singleLineHeight);
        var name = property.FindPropertyRelative("name");
        if (name != null && !name.hasMultipleDifferentValues && !string.IsNullOrEmpty(name.stringValue))
            label = new GUIContent(name.stringValue, label.tooltip);
        property.isExpanded = EditorGUI.Foldout(line, property.isExpanded, label, true);
        Rows(property, rect, true);
    }
}
