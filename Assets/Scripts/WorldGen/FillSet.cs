using System;
using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // =====================================================================
    //  ПРАВИЛА НАПОЛНЕНИЯ
    //  Единственное место, где описано, КАК ставятся объекты: проверки, подсыпка, шаги, поворот.
    //  Сектор только выбирает, какие объекты у него есть и с каким весом (из чего).
    //  Кольцо задаёт, сколько их и какого размера (плотность и масштаб).
    // =====================================================================

    // Поле шума: плавная карта 0..1 по миру. На него ссылаются правила (пятна пола, проверки объектов).
    [Serializable]
    public class NoiseField
    {
        public int id;
        public string name = "Поле";
        [Tooltip("Размер пятен, клеток (длина волны первой октавы)")]
        public float scale = 96f;
        [Tooltip("Число октав: больше - рванее край")]
        [Range(1, 5)] public int octaves = 3;
        [Tooltip("Вклад каждой следующей октавы")]
        [Range(0f, 1f)] public float persistence = 0.5f;
        [Tooltip("Искажение координат: делает пятна менее круглыми, клеток")]
        public float warp = 0f;
        [Tooltip("Контраст: 1 - как есть, больше - чётче граница пятен")]
        public float contrast = 1.6f;
    }

    public enum FeatureKind
    {
        Patch = 0,    // пятно пола по шуму: меняет подложку там, где выполнено правило (трава, грязь, лужи)
        Object = 1,   // объект в комнате: валун, ящик, куст, пруд
        Building = 2  // постройка: заготовка из редактора карт или генератор построек; ставится первой
    }

    // Шаги расстановки. Объекты ставятся строго по порядку шагов,
    // проверки более поздних шагов видят результат ранних (куст видит газон, положенный раньше).
    public enum FillStep
    {
        Large = 1,        // крупное: валуны, пруды, клумбы, ящики
        Buildings = 2,    // постройки: ставятся раньше всех остальных шагов
        Vegetation = 3,   // растительность
        Details = 4       // мелочь: щебень, мусор
    }

    public enum PlaceRotation
    {
        None = 0,          // узор без поворота
        RandomPerObject = 1, // одна случайная сторона на весь объект
        AlongRoom = 2,     // вдоль комнаты (по дуге кольца)
        AcrossRoom = 3     // поперёк комнаты (по радиусу)
    }

    // Один объект или пятно наполнения.
    [Serializable]
    public class FeatureDef
    {
        public int id;
        public string name = "Объект";
        public FeatureKind kind = FeatureKind.Object;
        public FillStep step = FillStep.Large;

        [Header("Что ставить")]
        [Tooltip("Материал: подложка (пол, пруд, газон) или поверхность (камень, доска, кусты)")]
        public int materialId = -1;
        public FillShape shape = FillShape.Blob;
        [Tooltip("Размер, клеток (до масштаба кольца)")]
        public int sizeMin = 6;
        public int sizeMax = 14;
        [Tooltip("Для россыпи: доля занятых клеток")]
        [Range(0.02f, 1f)] public float scatterDensity = 0.28f;

        [Header("Где можно")]
        [Tooltip("Только на этих полах (пусто - на любом). Проверяется пол с учётом пятен и ранее поставленных объектов")]
        public List<int> onFloors = new List<int>();
        [Tooltip("Поле шума для проверки, -1 - без проверки")]
        public int fieldId = -1;
        [Range(0f, 1f)] public float fieldMin = 0f;
        [Range(0f, 1f)] public float fieldMax = 1f;
        [Tooltip("Зазор от стены комнаты не меньше, клеток")]
        public float wallGapMin = 4f;
        [Tooltip("Зазор от стены не больше, клеток (0 - без ограничения). Например, щебень только у стен")]
        public float wallGapMax = 0f;
        [Tooltip("Не пересекаться с другими объектами поверхности")]
        public bool avoidOthers = true;

        [Header("Подсыпка")]
        [Tooltip("Чем закрыть пол под объектом и вокруг него, -1 - ничем (например, газон под кустом, песок вокруг пруда)")]
        public int underlayId = -1;
        [Tooltip("Ширина каймы вокруг объекта, клеток")]
        public float underlayMargin = 2f;
        [Tooltip("Неровность каймы, клеток")]
        public float underlayJitter = 1.5f;

        [Header("Поворот узора")]
        public PlaceRotation rotation = PlaceRotation.RandomPerObject;

        [Header("Постройка")]
        [Tooltip("Заготовки из редактора карт: при постановке выбирается одна случайно")]
        public List<MapData> maps = new List<MapData>();
        [Tooltip("Генератор постройки. Если задан, заготовки из списка не используются; материал стен - поле «Материал»")]
        public BuildingGen generator = BuildingGen.None;
        [Tooltip("Пол постройки для генератора, -1 - не трогать пол комнаты")]
        public int genFloorId = -1;
        [Tooltip("Детали для генератора (обломки, ящики, бочки), -1 - без деталей")]
        public int genDetailId = -1;
        [Tooltip("Ширина дверей и ворот генератора, клеток (игрок 4)")]
        public int doorWidth = 6;
        [Tooltip("Можно поворачивать постройку на 90 градусов (входом к центру комнаты)")]
        public bool allowRotate = true;
        [Tooltip("Можно отражать постройку")]
        public bool allowMirror = true;

        public FeatureDef Clone()
        {
            var c = (FeatureDef)MemberwiseClone();
            c.onFloors = new List<int>(onFloors ?? new List<int>());
            c.maps = new List<MapData>(maps ?? new List<MapData>());
            return c;
        }
    }

    [CreateAssetMenu(fileName = "MainFillSet", menuName = "CellGame/FillSet (правила наполнения)")]
    public class FillSet : ScriptableObject
    {
        [Tooltip("Набор материалов, из которого выбираются материалы правил")]
        public ElementSet elements;

        [Header("Общие правила")]
        [Tooltip("Ширина свободного прохода от каждого входа комнаты к её центру, клеток")]
        public int corridorWidth = 14;
        [Tooltip("Максимум объектов в одной комнате")]
        public int maxObjectsPerRoom = 40;
        [Tooltip("Попыток поставить объект")]
        public int placeTries = 8;

        [Header("Поля шума")]
        public List<NoiseField> fields = new List<NoiseField>();

        [Header("Объекты и пятна")]
        public List<FeatureDef> features = new List<FeatureDef>();

        public int nextId = 1;

        public FeatureDef Find(int id)
        {
            if (id <= 0) return null;
            for (int i = 0; i < features.Count; i++) if (features[i].id == id) return features[i];
            return null;
        }

        public NoiseField FindField(int id)
        {
            if (id <= 0) return null;
            for (int i = 0; i < fields.Count; i++) if (fields[i].id == id) return fields[i];
            return null;
        }

        public FeatureDef AddFeature(string name, FeatureKind kind)
        {
            var f = new FeatureDef { id = nextId++, name = name, kind = kind };
            if (kind == FeatureKind.Patch) { f.wallGapMin = 0f; f.avoidOthers = false; f.rotation = PlaceRotation.AlongRoom; }
            if (kind == FeatureKind.Building) { f.step = FillStep.Buildings; f.wallGapMin = 3f; f.sizeMin = 18; f.sizeMax = 28; f.generator = BuildingGen.House; }
            features.Add(f);
            return f;
        }

        public NoiseField AddField(string name)
        {
            var f = new NoiseField { id = nextId++, name = name };
            fields.Add(f);
            return f;
        }

        public string NameOf(int id) { var f = Find(id); return f != null ? f.name : "<нет #" + id + ">"; }

        MaterialDef Mat(int id) { return elements != null ? elements.Find(id) : null; }

        public void Validate(List<string> errors, List<string> warnings)
        {
            if (elements == null) { errors.Add("Правила наполнения: не назначен ElementSet"); return; }
            if (corridorWidth < 4) warnings.Add("Правила наполнения: проход от входа уже 4 клеток");
            if (maxObjectsPerRoom < 0) errors.Add("Правила наполнения: максимум объектов отрицательный");
            var ids = new HashSet<int>();
            foreach (var fl in fields)
            {
                if (!ids.Add(fl.id)) errors.Add("Поле \"" + fl.name + "\": повтор id " + fl.id);
                if (fl.scale < 2f) errors.Add("Поле \"" + fl.name + "\": размер пятен меньше 2 клеток");
            }
            foreach (var f in features)
            {
                string who = (f.kind == FeatureKind.Patch ? "Пятно \"" : f.kind == FeatureKind.Building ? "Постройка \"" : "Объект \"") + f.name + "\"";
                if (!ids.Add(f.id)) errors.Add(who + ": повтор id " + f.id);
                if (f.kind == FeatureKind.Building) { ValidateBuilding(f, who, errors, warnings); continue; }
                var m = Mat(f.materialId);
                if (m == null) { errors.Add(who + ": не выбран материал"); continue; }
                if (f.kind == FeatureKind.Patch && m.layer != MatLayer.Substrate)
                    errors.Add(who + ": пятно пола должно быть из подложки");
                if (f.kind == FeatureKind.Object && m.layer != MatLayer.Substrate && m.layer != MatLayer.Surface)
                    errors.Add(who + ": материал не из подложки и не из поверхности");
                if (f.kind == FeatureKind.Object && (f.sizeMin < 1 || f.sizeMax < f.sizeMin)) errors.Add(who + ": неверный диапазон размера");
                if (f.fieldId > 0 && FindField(f.fieldId) == null) errors.Add(who + ": поле шума #" + f.fieldId + " не найдено");
                if (f.fieldMax < f.fieldMin) errors.Add(who + ": порог поля «до» меньше «от»");
                if (f.fieldId > 0 && f.fieldMax - f.fieldMin < 0.02f) warnings.Add(who + ": очень узкий диапазон поля, почти не появится");
                if (f.wallGapMax > 0f && f.wallGapMax < f.wallGapMin) errors.Add(who + ": зазор от стены «не больше» меньше «не меньше»");
                foreach (var fid in f.onFloors)
                {
                    var fm = Mat(fid);
                    if (fm == null) errors.Add(who + ": пол #" + fid + " в списке «только на полах» не найден");
                    else if (fm.layer != MatLayer.Substrate) errors.Add(who + ": \"" + fm.name + "\" в списке полов не из подложки");
                }
                if (f.underlayId > 0)
                {
                    var u = Mat(f.underlayId);
                    if (u == null) errors.Add(who + ": материал подсыпки не найден");
                    else if (u.layer != MatLayer.Substrate) errors.Add(who + ": подсыпка должна быть из подложки");
                    if (f.underlayMargin < 0f) errors.Add(who + ": ширина каймы отрицательная");
                }
                if (f.kind == FeatureKind.Object && f.onFloors.Count > 0 && f.underlayId > 0 && !f.onFloors.Contains(f.underlayId) &&
                    m.layer == MatLayer.Surface)
                    warnings.Add(who + ": подсыпка не входит в список допустимых полов (так задумано?)");
            }
        }

        void ValidateBuilding(FeatureDef f, string who, List<string> errors, List<string> warnings)
        {
            if (f.generator != BuildingGen.None)
            {
                var m = Mat(f.materialId);
                if (m == null) errors.Add(who + ": не выбран материал стен");
                else if (m.layer != MatLayer.Surface) errors.Add(who + ": стены должны быть из поверхности");
                var fl = Mat(f.genFloorId);
                if (f.genFloorId > 0 && (fl == null || fl.layer != MatLayer.Substrate)) errors.Add(who + ": пол постройки не из подложки");
                var d = Mat(f.genDetailId);
                if (f.genDetailId > 0 && (d == null || d.layer != MatLayer.Surface)) errors.Add(who + ": детали должны быть из поверхности");
                if (f.sizeMin < 10 || f.sizeMax < f.sizeMin) errors.Add(who + ": неверный размер (не меньше 10)");
                if (f.doorWidth < 5) warnings.Add(who + ": дверь уже 5 клеток, игрок (4) пройдёт впритык");
            }
            else
            {
                int n = 0;
                if (f.maps != null)
                    for (int k = 0; k < f.maps.Count; k++)
                    {
                        var md = f.maps[k];
                        if (md == null) { warnings.Add(who + ": пустая ссылка на заготовку " + (k + 1)); continue; }
                        n++;
                        if (md.elements != null && md.elements != elements) warnings.Add(who + ": заготовка \"" + md.name + "\" нарисована другим ElementSet");
                        md.grid.Validate(elements, who + " / " + md.name, errors, warnings);
                    }
                if (n == 0) errors.Add(who + ": нет ни генератора, ни заготовок");
            }
            if (f.fieldId > 0 && FindField(f.fieldId) == null) errors.Add(who + ": поле шума #" + f.fieldId + " не найдено");
            if (f.fieldMax < f.fieldMin) errors.Add(who + ": порог поля «до» меньше «от»");
            foreach (var fid in f.onFloors)
            {
                var fm = Mat(fid);
                if (fm == null || fm.layer != MatLayer.Substrate) errors.Add(who + ": пол #" + fid + " в списке полов не найден или не из подложки");
            }
        }

        // ---------------------------------------------------------------------
        //  Тестовые правила (для отладки). Материалы ищутся по названиям тестового набора.
        // ---------------------------------------------------------------------
        static int Id(ElementSet es, string name)
        {
            if (es == null) return -1;
            foreach (var m in es.materials) if (m.name == name) return m.id;
            return -1;
        }

        static void Floors(FeatureDef f, ElementSet es, params string[] names)
        {
            foreach (var n in names) { int id = Id(es, n); if (id > 0) f.onFloors.Add(id); }
            // ни одного из нужных полов нет в наборе: правило отключается, а не ставит объект где попало
            if (names.Length > 0 && f.onFloors.Count == 0) f.materialId = -1;
        }

        public void CreateTestRules(ElementSet es)
        {
            elements = es;
            corridorWidth = 14; maxObjectsPerRoom = 40; placeTries = 8;
            fields.Clear(); features.Clear(); nextId = 1;

            var wet = AddField("Влажность"); wet.scale = 110f; wet.octaves = 3; wet.warp = 24f; wet.contrast = 1.8f;
            var ruin = AddField("Запущенность"); ruin.scale = 70f; ruin.octaves = 2; ruin.warp = 0f; ruin.contrast = 1.6f;

            // пятна пола: одно правило на все секторы, отбор делает список полов
            var lawn = AddFeature("Газон по влажности", FeatureKind.Patch);
            lawn.materialId = Id(es, "Газон");
            Floors(lawn, es, "Земля (подложка)", "Песок", "Гравий", "Булыжная мостовая");
            lawn.fieldId = wet.id; lawn.fieldMin = 0.6f; lawn.fieldMax = 1f;

            var mud = AddFeature("Песок в сухих местах", FeatureKind.Patch);
            mud.materialId = Id(es, "Песок");
            Floors(mud, es, "Земля (подложка)", "Гравий");
            mud.fieldId = wet.id; mud.fieldMin = 0f; mud.fieldMax = 0.22f;

            // крупное
            var boulder = AddFeature("Валун", FeatureKind.Object);
            boulder.step = FillStep.Large; boulder.materialId = Id(es, "Камень"); boulder.shape = FillShape.Blob;
            boulder.sizeMin = 6; boulder.sizeMax = 16; boulder.rotation = PlaceRotation.RandomPerObject;

            var pond = AddFeature("Пруд", FeatureKind.Object);
            pond.step = FillStep.Large; pond.materialId = Id(es, "Водоём (подложка)"); pond.shape = FillShape.Blob;
            pond.sizeMin = 10; pond.sizeMax = 20; pond.rotation = PlaceRotation.None; pond.avoidOthers = true;
            Floors(pond, es, "Земля (подложка)", "Газон");
            pond.fieldId = wet.id; pond.fieldMin = 0.55f; pond.fieldMax = 1f;
            pond.underlayId = Id(es, "Песок"); pond.underlayMargin = 1.5f; pond.underlayJitter = 1f;

            var bed = AddFeature("Клумба", FeatureKind.Object);
            bed.step = FillStep.Large; bed.materialId = Id(es, "Газон"); bed.shape = FillShape.Block;
            bed.sizeMin = 8; bed.sizeMax = 14; bed.rotation = PlaceRotation.AlongRoom;
            Floors(bed, es, "Плитка", "Бетонный пол", "Булыжная мостовая", "Дощатый пол");

            var crate = AddFeature("Ящик", FeatureKind.Object);
            crate.step = FillStep.Large; crate.materialId = Id(es, "Доска"); crate.shape = FillShape.Block;
            crate.sizeMin = 3; crate.sizeMax = 6; crate.rotation = PlaceRotation.RandomPerObject;

            var barrel = AddFeature("Бочка", FeatureKind.Object);
            barrel.step = FillStep.Large; barrel.materialId = Id(es, "Бочка с взрывчаткой"); barrel.shape = FillShape.Block;
            barrel.sizeMin = 3; barrel.sizeMax = 4; barrel.rotation = PlaceRotation.None;

            var bags = AddFeature("Мешки", FeatureKind.Object);
            bags.step = FillStep.Large; bags.materialId = Id(es, "Мешки с песком"); bags.shape = FillShape.Block;
            bags.sizeMin = 3; bags.sizeMax = 8; bags.rotation = PlaceRotation.AlongRoom;

            // растительность: только на газоне или земле, во влажных местах; под кустом газон с каймой
            var bush = AddFeature("Куст", FeatureKind.Object);
            bush.step = FillStep.Vegetation; bush.materialId = Id(es, "Кусты"); bush.shape = FillShape.Blob;
            bush.sizeMin = 3; bush.sizeMax = 7; bush.rotation = PlaceRotation.RandomPerObject; bush.wallGapMin = 2f;
            Floors(bush, es, "Газон", "Земля (подложка)");
            bush.fieldId = wet.id; bush.fieldMin = 0.42f; bush.fieldMax = 1f;
            bush.underlayId = Id(es, "Газон"); bush.underlayMargin = 2f; bush.underlayJitter = 1.5f;

            var grass = AddFeature("Трава", FeatureKind.Object);
            grass.step = FillStep.Vegetation; grass.materialId = Id(es, "Трава"); grass.shape = FillShape.Scatter;
            grass.sizeMin = 10; grass.sizeMax = 22; grass.scatterDensity = 0.3f; grass.rotation = PlaceRotation.None;
            grass.wallGapMin = 1f; grass.avoidOthers = false;
            Floors(grass, es, "Газон");

            // мелочь у стен в запущенных местах
            var rubble = AddFeature("Щебень у стен", FeatureKind.Object);
            rubble.step = FillStep.Details; rubble.materialId = Id(es, "Щебень"); rubble.shape = FillShape.Scatter;
            rubble.sizeMin = 6; rubble.sizeMax = 12; rubble.scatterDensity = 0.35f; rubble.rotation = PlaceRotation.None;
            rubble.wallGapMin = 0f; rubble.wallGapMax = 3f; rubble.avoidOthers = false;
            rubble.fieldId = ruin.id; rubble.fieldMin = 0.45f; rubble.fieldMax = 1f;

            var bricks = AddFeature("Обломки кирпича", FeatureKind.Object);
            bricks.step = FillStep.Details; bricks.materialId = Id(es, "Обломки кирпича"); bricks.shape = FillShape.Scatter;
            bricks.sizeMin = 5; bricks.sizeMax = 10; bricks.scatterDensity = 0.3f; bricks.rotation = PlaceRotation.None;
            bricks.wallGapMin = 0f; bricks.wallGapMax = 3f; bricks.avoidOthers = false;
            Floors(bricks, es, "Плитка", "Бетонный пол", "Булыжная мостовая");
            bricks.fieldId = ruin.id; bricks.fieldMin = 0.5f; bricks.fieldMax = 1f;

            // постройки: генератор, каждая комната получает свой вариант
            var house = AddFeature("Дом", FeatureKind.Building);
            house.generator = BuildingGen.House; house.materialId = Id(es, "Доска");
            house.genFloorId = Id(es, "Дощатый пол"); house.genDetailId = -1;
            house.sizeMin = 36; house.sizeMax = 56;

            var ruinB = AddFeature("Руина", FeatureKind.Building);
            ruinB.generator = BuildingGen.Ruin; ruinB.materialId = Id(es, "Кирпич") > 0 ? Id(es, "Кирпич") : Id(es, "Камень");
            ruinB.genFloorId = Id(es, "Плитка"); ruinB.genDetailId = Id(es, "Обломки кирпича");
            ruinB.sizeMin = 40; ruinB.sizeMax = 64;
            ruinB.fieldId = ruin.id; ruinB.fieldMin = 0.35f; ruinB.fieldMax = 1f;

            var penB = AddFeature("Загон", FeatureKind.Building);
            penB.generator = BuildingGen.Pen; penB.materialId = Id(es, "Забор") > 0 ? Id(es, "Забор") : Id(es, "Доска");
            penB.genFloorId = -1; penB.sizeMin = 30; penB.sizeMax = 48;

            var camp = AddFeature("Лагерь", FeatureKind.Building);
            camp.generator = BuildingGen.Camp; camp.materialId = Id(es, "Мешки с песком");
            camp.genFloorId = Id(es, "Песок"); camp.genDetailId = Id(es, "Бочка с взрывчаткой");
            camp.sizeMin = 28; camp.sizeMax = 40;

            // убрать объекты без материала (если в наборе нет такого материала)
            features.RemoveAll(f => f.materialId <= 0);
        }
    }

    // Плавный детерминированный шум для полей наполнения. Зависит только от seed, id поля и координат.
    public static class GenNoise
    {
        static float Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)s * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        static int FloorToInt(float v) { int i = (int)v; return v < i ? i - 1 : i; }

        public static float Value(float x, float y, int s)
        {
            int x0 = FloorToInt(x), y0 = FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(x0, y0, s), b = Hash(x0 + 1, y0, s), c = Hash(x0, y0 + 1, s), d = Hash(x0 + 1, y0 + 1, s);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        // Значение поля в точке мира, 0..1.
        public static float Field(NoiseField f, int seed, float x, float y)
        {
            int salt = seed * 31 + f.id * 7919;
            float sc = Mathf.Max(2f, f.scale);
            if (f.warp > 0f)
            {
                float wx = Value(x / sc * 1.7f, y / sc * 1.7f, salt + 101) - 0.5f;
                float wy = Value(x / sc * 1.7f + 37.1f, y / sc * 1.7f, salt + 202) - 0.5f;
                x += wx * 2f * f.warp; y += wy * 2f * f.warp;
            }
            float sum = 0f, amp = 1f, norm = 0f, fr = 1f / sc;
            int oct = Mathf.Clamp(f.octaves, 1, 5);
            for (int o = 0; o < oct; o++)
            {
                sum += Value(x * fr, y * fr, salt + o * 17) * amp;
                norm += amp;
                amp *= Mathf.Clamp01(f.persistence);
                fr *= 2f;
            }
            float v = sum / Mathf.Max(0.0001f, norm);
            v = (v - 0.5f) * Mathf.Max(0.1f, f.contrast) + 0.5f;
            return Mathf.Clamp01(v);
        }
    }
}
