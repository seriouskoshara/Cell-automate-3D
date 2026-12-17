using System;
using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Роль кольца: сейв-кольцо (сплошной коридор вокруг круга) или кольцо лабиринта.
    public enum RingRole { Safe = 0, Maze = 1 }

    // Тонкая или толстая стена. Сами толщины в клетках задаются в настройках кольца.
    public enum WallWeight { Thin = 0, Thick = 1 }

    // Виды стен схемы. Для каждого вида общее правило мира выбирает тонкую или толстую стену.
    public enum WallKind
    {
        RadialInSector = 0,      // радиальная перегородка внутри сектора
        RadialSectorBorder = 1,  // радиальная стена на границе секторов
        ArcInZone = 2,           // дуговая стена между кольцами одной зоны
        ArcZoneBorder = 3,       // дуговая стена между зоной и сейв-кольцом
        ArcOuter = 4             // внешняя граница круга и граница центра
    }

    // Настройки одного кольца. Всё, что зависит от глубины, принадлежит кольцу.
    [Serializable]
    public class RingDef
    {
        public string name = "Кольцо";
        public RingRole role = RingRole.Maze;
        [Tooltip("Ширина кольца в клетках симуляции, стены входят в неё")]
        public int width = 128;
        [Tooltip("Тонкая стена, клеток")]
        public int thinWall = 4;
        [Tooltip("Толстая стена, клеток")]
        public int thickWall = 16;
        [Tooltip("Амплитуда отклонения каждой стороны тонкой стены, клеток")]
        public float thinAmplitude = 1f;
        [Tooltip("Амплитуда отклонения каждой стороны толстой стены, клеток")]
        public float thickAmplitude = 4f;
        [Tooltip("Длина волны вариабельности толщины, клеток")]
        public float wavelength = 48f;
        [Tooltip("Насыщенность лабиринта: 0 - открыто, 1 - много преград и тупиков")]
        [Range(0f, 1f)] public float saturation = 0.6f;
        [Tooltip("Плотность наполнения комнат: доля площади комнаты под предметами наполнения")]
        [Range(0f, 0.6f)] public float fillDensity = 0.12f;
        [Tooltip("Масштаб размера объектов наполнения в этом кольце: 1 - как в правилах")]
        [Range(0.25f, 3f)] public float fillSize = 1f;

        public int Thickness(WallWeight w) { return w == WallWeight.Thin ? thinWall : thickWall; }
        public float Amplitude(WallWeight w) { return w == WallWeight.Thin ? thinAmplitude : thickAmplitude; }
        public RingDef Clone() { return (RingDef)MemberwiseClone(); }
    }

    // Форма предмета наполнения комнаты.
    public enum FillShape
    {
        Blob = 0,      // неровное пятно (валун, лужайка, пруд)
        Block = 1,     // сплошной прямоугольник по осям комнаты (ящик, бочка, плита)
        Frame = 2,     // полый прямоугольник с проёмом (руина, загон)
        Scatter = 3    // редкие клетки в круге (кусты, мусор)
    }

    // Предмет наполнения: из чего и какой формы. Сколько предметов в комнате, решает кольцо.
    [Serializable]
    public class FillItem
    {
        public string name = "Предмет";
        [Tooltip("Материал подложки (пруд, другой пол) или поверхности (камень, доска, трава)")]
        public int materialId = -1;
        public FillShape shape = FillShape.Blob;
        [Tooltip("Относительная доля среди предметов этого вида комнаты")]
        public float share = 1f;
        [Tooltip("Размер, клеток")]
        public int sizeMin = 6;
        public int sizeMax = 14;
        public FillItem Clone() { return (FillItem)MemberwiseClone(); }
    }

    // Объект из правил наполнения (FillSet) в виде комнаты: ссылка по id и доля.
    [Serializable]
    public class FeatureUse
    {
        public int featureId = -1;
        [Tooltip("Относительная доля среди объектов этого вида комнаты")]
        public float share = 1f;
        [Tooltip("Не больше стольких штук в одной комнате, 0 - без ограничения")]
        public int max = 0;
        public FeatureUse Clone() { return (FeatureUse)MemberwiseClone(); }
    }

    // Вид комнаты сектора: набор объектов из правил наполнения и вес выбора.
    [Serializable]
    public class RoomKindDef
    {
        public string name = "Комната";
        [Tooltip("Вес выбора среди видов комнат сектора")]
        public float weight = 1f;
        [Tooltip("Объекты из правил наполнения (FillSet) и их доли")]
        public List<FeatureUse> uses = new List<FeatureUse>();
        [Tooltip("Устарело: предметы старого формата, переносятся кнопкой миграции в FillSet")]
        public List<FillItem> items = new List<FillItem>();

        public RoomKindDef Clone()
        {
            var c = (RoomKindDef)MemberwiseClone();
            c.items = new List<FillItem>();
            if (items != null) foreach (var it in items) c.items.Add(it.Clone());
            c.uses = new List<FeatureUse>();
            if (uses != null) foreach (var u in uses) c.uses.Add(u.Clone());
            return c;
        }
    }

    // Устарело: общие правила наполнения старого формата. Теперь они в FillSet, здесь только для миграции.
    [Serializable]
    public class FillRules
    {
        [Tooltip("Ширина свободного прохода от каждого входа комнаты к её центру, клеток")]
        public int corridorWidth = 14;
        [Tooltip("Отступ предметов от стен комнаты, клеток")]
        public int wallClearance = 4;
        [Tooltip("Максимум предметов в одной комнате")]
        public int maxItemsPerRoom = 40;
        [Tooltip("Попыток поставить предмет вне прохода")]
        public int placeTries = 6;
    }

    // Настройки сектора (биома): из чего и как выглядит.
    [Serializable]
    public class SectorDef
    {
        public string name = "Биом";
        [Tooltip("Пол: материал слоя подложки из ElementSet")]
        public int floorId = -1;
        [Tooltip("Стены: твёрдый материал поверхности из ElementSet")]
        public int wallId = -1;
        [Tooltip("Дизайн: цвет сектора на обзорной схеме")]
        public Color schemeColor = Color.gray;
        [Tooltip("Дизайн: виды комнат сектора и их наполнение")]
        public List<RoomKindDef> rooms = new List<RoomKindDef>();
        [Tooltip("Пятна пола из правил наполнения (FillSet), которые есть в этом секторе")]
        public List<int> patches = new List<int>();

        public SectorDef Clone()
        {
            var c = (SectorDef)MemberwiseClone();
            c.patches = patches != null ? new List<int>(patches) : new List<int>();
            c.rooms = new List<RoomKindDef>();
            if (rooms != null) foreach (var r in rooms) c.rooms.Add(r.Clone());
            return c;
        }
    }

    // Общее правило выбора толщины: какой вид стены тонкий, какой толстый.
    [Serializable]
    public class WallRules
    {
        public WallWeight radialInSector = WallWeight.Thin;
        public WallWeight radialSectorBorder = WallWeight.Thick;
        public WallWeight arcInZone = WallWeight.Thin;
        public WallWeight arcZoneBorder = WallWeight.Thick;
        public WallWeight arcOuter = WallWeight.Thick;

        public WallWeight Get(WallKind k)
        {
            switch (k)
            {
                case WallKind.RadialInSector: return radialInSector;
                case WallKind.RadialSectorBorder: return radialSectorBorder;
                case WallKind.ArcInZone: return arcInZone;
                case WallKind.ArcZoneBorder: return arcZoneBorder;
                default: return arcOuter;
            }
        }
    }

    // Общее правило мира: как ползунок насыщенности кольца превращается в вероятность
    // убрать внутреннюю стену идеального лабиринта (петли, меньше тупиков и перегородок).
    [Serializable]
    public class SaturationRules
    {
        [Tooltip("Доля внутренних стен, которые убираются при насыщенности 0")]
        [Range(0f, 1f)] public float openAtZero = 0.55f;
        [Tooltip("Доля внутренних стен, которые убираются при насыщенности 1")]
        [Range(0f, 1f)] public float openAtOne = 0.02f;

        public float OpenChance(float saturation)
        {
            return Mathf.Lerp(openAtZero, openAtOne, Mathf.Clamp01(saturation));
        }
    }

    [CreateAssetMenu(fileName = "MainWorldGenSet", menuName = "CellGame/WorldGenSet")]
    public class WorldGenSet : ScriptableObject
    {
        [Header("Ссылки")]
        public ElementSet elements;

        [Header("Общие настройки мира")]
        public int seed = 12345;
        [Tooltip("Число зон основного пути Y. Не больше числа секторов X")]
        public int zones = 4;
        public WallRules wallRules = new WallRules();
        public SaturationRules saturationRules = new SaturationRules();
        [Tooltip("Минимальная толщина любой стены (диаметр игрока), клеток")]
        public int minWall = 4;
        [Tooltip("Минимальный проход внутри кольца, клеток")]
        public int minPassage = 10;
        [Tooltip("Ширина проёма ворот на границах зон и круга, клеток. 0 - открыт весь край клетки схемы")]
        public int gateWidth = 16;
        [Tooltip("Максимальная длина дуги клетки схемы относительно ширины кольца")]
        public float arcFactor = 1.4f;

        [Header("Наполнение комнат")]
        [Tooltip("Правила наполнения: отдельный ассет FillSet")]
        public FillSet fill;
        [Tooltip("Устарело: старые общие правила, используются только при миграции")]
        public FillRules fillRules = new FillRules();

        [Header("Центр")]
        public int centerRadius = 96;
        public int centerFloorId = -1;

        [Header("Зона старта (внешнее поле)")]
        public int fieldMargin = 160;
        public int fieldFloorId = -1;

        [Header("Статистика пробития")]
        [Tooltip("Ширина пролома, клеток (для оценки цены пути с пробитием)")]
        public int holeWidth = 4;
        [Tooltip("Сколько HP стены считается равным проходу одной клетки схемы")]
        public float hpPerSchemeCell = 200f;

        [Header("Кольца: снаружи внутрь")]
        public List<RingDef> rings = new List<RingDef>();

        [Header("Секторы")]
        public List<SectorDef> sectors = new List<SectorDef>();

        public int SectorCount { get { return sectors.Count; } }

        // Число зон по списку колец: группа подряд идущих колец лабиринта.
        public int CountRingZones()
        {
            int z = 0;
            for (int i = 0; i < rings.Count; i++)
                if (rings[i].role == RingRole.Maze && (i == 0 || rings[i - 1].role != RingRole.Maze)) z++;
            return z;
        }

        MaterialDef Mat(int id) { return elements != null ? elements.Find(id) : null; }

        void CheckFloor(string who, int id, List<string> errors)
        {
            var m = Mat(id);
            if (m == null) errors.Add(who + ": не выбран материал пола");
            else if (m.layer != MatLayer.Substrate) errors.Add(who + ": пол \"" + m.name + "\" не из слоя подложки");
        }

        void CheckWall(string who, int id, List<string> errors)
        {
            var m = Mat(id);
            if (m == null) errors.Add(who + ": не выбран материал стен");
            else if (m.layer != MatLayer.Surface || m.category != MatCategory.Solid)
                errors.Add(who + ": стена \"" + m.name + "\" должна быть твёрдым материалом поверхности");
            else if (m.hp <= 0) errors.Add(who + ": у материала стен \"" + m.name + "\" прочность 0");
        }

        public void Validate(List<string> errors, List<string> warnings)
        {
            if (elements == null) { errors.Add("Не назначен ElementSet"); return; }

            int X = sectors.Count;
            if (X < 2) errors.Add("Нужно не меньше 2 секторов");
            if (zones < 1) errors.Add("Число зон основного пути должно быть не меньше 1");
            if (zones > X) errors.Add("Зон основного пути (" + zones + ") больше, чем секторов (" + X + ")");
            if (minWall < 1) errors.Add("Минимальная толщина стены должна быть не меньше 1");
            if (minPassage < minWall) warnings.Add("Минимальный проход меньше минимальной толщины стены (диаметра игрока)");
            if (gateWidth > 0 && gateWidth < minWall + 2) warnings.Add("Проём ворот уже, чем диаметр игрока плюс запас");
            if (arcFactor < 1f) errors.Add("Коэффициент длины дуги должен быть не меньше 1");
            if (centerRadius < 16) errors.Add("Радиус центра слишком мал");
            if (fieldMargin < 0) errors.Add("Ширина зоны старта отрицательная");
            if (holeWidth < 1) errors.Add("Ширина пролома должна быть не меньше 1");
            if (hpPerSchemeCell <= 0f) errors.Add("Цена клетки схемы в HP должна быть больше 0");

            if (rings.Count < 3) errors.Add("Нужно не меньше 3 колец: сейв, зона, сейв");
            else
            {
                if (rings[0].role != RingRole.Safe) errors.Add("Внешнее кольцо должно быть сейв-кольцом");
                if (rings[rings.Count - 1].role != RingRole.Safe) errors.Add("Внутреннее кольцо (у центра) должно быть сейв-кольцом");
                for (int i = 1; i < rings.Count; i++)
                    if (rings[i].role == RingRole.Safe && rings[i - 1].role == RingRole.Safe)
                        errors.Add("Кольца " + i + " и " + (i + 1) + ": два сейв-кольца подряд, между ними нет прохода");
                int rz = CountRingZones();
                if (rz != zones) errors.Add("В списке колец " + rz + " зон, а в общих настройках " + zones);
            }

            for (int i = 0; i < rings.Count; i++)
            {
                var r = rings[i];
                string who = "Кольцо " + (i + 1) + " \"" + r.name + "\"";
                if (r.width <= 0) { errors.Add(who + ": ширина должна быть больше 0"); continue; }
                if (r.thinWall < minWall) errors.Add(who + ": тонкая стена тоньше минимальной (" + minWall + ")");
                if (r.thickWall < r.thinWall) errors.Add(who + ": толстая стена тоньше тонкой");
                if (r.thinAmplitude < 0f || r.thickAmplitude < 0f) errors.Add(who + ": амплитуда отрицательная");
                if (r.wavelength < 1f) errors.Add(who + ": длина волны должна быть не меньше 1");
                // по половине толстой стены с каждой стороны плюс отклонения плюс проход
                float need = r.thickWall + 2f * r.thickAmplitude + minPassage;
                if (r.width < need)
                    errors.Add(who + ": ширина " + r.width + " меньше двух половин толстой стены с амплитудой и прохода (" + Mathf.CeilToInt(need) + ")");
                if (r.role == RingRole.Maze && r.saturation > 0.8f && r.width < 3 * (r.thickWall + minPassage))
                    warnings.Add(who + ": высокая насыщенность при узком кольце, путь может сильно удлиниться");
            }

            for (int s = 0; s < X; s++)
            {
                string who = "Сектор " + (s + 1) + " \"" + sectors[s].name + "\"";
                CheckFloor(who, sectors[s].floorId, errors);
                CheckWall(who, sectors[s].wallId, errors);
                CheckRooms(who, sectors[s], errors, warnings);
            }
            if (fill == null) warnings.Add("Не назначены правила наполнения (FillSet), комнаты будут пустыми");
            else
            {
                if (fill.elements != elements) warnings.Add("FillSet ссылается на другой ElementSet, чем генератор");
                fill.Validate(errors, warnings);
                if (fill.corridorWidth < minWall + 2) warnings.Add("Проход наполнения уже, чем диаметр игрока плюс запас");
            }
            for (int i = 0; i < rings.Count; i++)
                if (rings[i].fillSize <= 0f) errors.Add("Кольцо " + (i + 1) + ": масштаб размера объектов должен быть больше 0");
            CheckFloor("Центр", centerFloorId, errors);
            CheckFloor("Зона старта", fieldFloorId, errors);
        }

        void CheckRooms(string who, SectorDef sd, List<string> errors, List<string> warnings)
        {
            if (sd.rooms == null || sd.rooms.Count == 0) { warnings.Add(who + ": нет видов комнат, комнаты будут пустыми"); return; }
            float wsum = 0f;
            for (int k = 0; k < sd.rooms.Count; k++)
            {
                var rk = sd.rooms[k];
                string w2 = who + ", комната \"" + rk.name + "\"";
                if (rk.weight < 0f) errors.Add(w2 + ": вес отрицательный");
                wsum += Mathf.Max(0f, rk.weight);
                if (rk.items != null && rk.items.Count > 0)
                    warnings.Add(w2 + ": есть предметы старого формата (" + rk.items.Count + "), их нужно перенести кнопкой миграции");
                if (rk.uses == null) continue;
                foreach (var u in rk.uses)
                {
                    if (fill == null) break;
                    var f = fill.Find(u.featureId);
                    if (f == null) errors.Add(w2 + ": объект #" + u.featureId + " не найден в правилах наполнения");
                    else if (f.kind == FeatureKind.Patch) errors.Add(w2 + ": \"" + f.name + "\" - пятно, а не объект; пятна задаются в списке пятен сектора");
                    if (u.max < 0) errors.Add(w2 + ": максимум в комнате отрицательный");
                    if (u.share < 0f) errors.Add(w2 + ": доля отрицательная");
                }
            }
            if (sd.patches != null && fill != null)
                foreach (int id in sd.patches)
                {
                    var f = fill.Find(id);
                    if (f == null) errors.Add(who + ": пятно #" + id + " не найдено в правилах наполнения");
                    else if (f.kind != FeatureKind.Patch) errors.Add(who + ": \"" + f.name + "\" - объект, а не пятно");
                }
            if (wsum <= 0f) warnings.Add(who + ": сумма весов комнат 0, комнаты будут пустыми");
        }

        // Собирает список колец по шаблону: сейв, затем zones раз (K колец лабиринта, сейв).
        // Параметры берутся из первого сейв-кольца и первого кольца лабиринта в текущем списке.
        public void BuildRingTemplate(int ringsPerZone)
        {
            int K = Mathf.Max(1, ringsPerZone);
            int Y = Mathf.Max(1, zones);
            RingDef safeT = rings.Find(r => r.role == RingRole.Safe);
            RingDef mazeT = rings.Find(r => r.role == RingRole.Maze);
            safeT = safeT != null ? safeT.Clone() : DefaultSafe();
            mazeT = mazeT != null ? mazeT.Clone() : DefaultMaze();

            rings.Clear();
            var s0 = safeT.Clone(); s0.name = "Сейв 1"; rings.Add(s0);
            for (int z = 0; z < Y; z++)
            {
                for (int k = 0; k < K; k++)
                {
                    var m = mazeT.Clone();
                    m.role = RingRole.Maze;
                    m.name = "Зона " + (z + 1) + " / кольцо " + (k + 1);
                    rings.Add(m);
                }
                var s = safeT.Clone();
                s.role = RingRole.Safe;
                s.name = "Сейв " + (z + 2);
                rings.Add(s);
            }
        }

        public static RingDef DefaultSafe()
        {
            return new RingDef
            {
                name = "Сейв", role = RingRole.Safe, width = 64, thinWall = 4, thickWall = 16,
                thinAmplitude = 1f, thickAmplitude = 4f, wavelength = 48f, saturation = 0f, fillDensity = 0.03f
            };
        }

        public static RingDef DefaultMaze()
        {
            return new RingDef
            {
                name = "Лабиринт", role = RingRole.Maze, width = 128, thinWall = 4, thickWall = 16,
                thinAmplitude = 1f, thickAmplitude = 4f, wavelength = 48f, saturation = 0.6f, fillDensity = 0.12f
            };
        }

        static int FindId(ElementSet es, string name)
        {
            foreach (var m in es.materials) if (m.name == name) return m.id;
            return -1;
        }

        static int FirstId(ElementSet es, MatLayer layer, bool solidOnly, int skip)
        {
            int seen = 0;
            foreach (var m in es.materials)
            {
                if (m.layer != layer) continue;
                if (solidOnly && (m.category != MatCategory.Solid || m.hp <= 0)) continue;
                if (seen++ == skip) return m.id;
            }
            return -1;
        }

        static void Use(RoomKindDef rk, FillSet fs, string name, float share, int max = 0)
        {
            if (fs == null) return;
            foreach (var f in fs.features)
                if (f.name == name && f.kind != FeatureKind.Patch) { rk.uses.Add(new FeatureUse { featureId = f.id, share = share, max = max }); return; }
        }

        // Тестовые виды комнат. Объекты ищутся в тестовых правилах по названию, отсутствующие пропускаются.
        static List<RoomKindDef> TestRooms(int s, FillSet fs)
        {
            var list = new List<RoomKindDef>();
            var empty = new RoomKindDef { name = "Пустая", weight = 1.5f };
            var rocks = new RoomKindDef { name = "Валуны", weight = 3f };
            var meadow = new RoomKindDef { name = "Луг", weight = 2f };
            var store = new RoomKindDef { name = "Склад", weight = (s % 2 == 0) ? 1.5f : 2.5f };
            Use(rocks, fs, "Валун", 3f); Use(rocks, fs, "Щебень у стен", 2f); Use(rocks, fs, "Куст", 1f);
            Use(meadow, fs, "Куст", 2f); Use(meadow, fs, "Трава", 3f); Use(meadow, fs, "Пруд", 1f); Use(meadow, fs, "Клумба", 1f);
            Use(store, fs, "Ящик", 3f); Use(store, fs, "Бочка", 1f); Use(store, fs, "Мешки", 1f); Use(store, fs, "Загон", 1f, 1);
            Use(store, fs, "Обломки кирпича", 1f);
            var yard = new RoomKindDef { name = "Постройки", weight = 3f };
            Use(yard, fs, "Дом", 2f, 1); Use(yard, fs, "Руина", 1.5f, 1); Use(yard, fs, "Лагерь", 1f, 1); Use(yard, fs, "Загон", 1f, 1);
            Use(yard, fs, "Ящик", 2f); Use(yard, fs, "Куст", 2f); Use(yard, fs, "Трава", 2f); Use(yard, fs, "Бочка", 0.5f);
            Use(yard, fs, "Щебень у стен", 1f);
            list.Add(empty); list.Add(rocks); list.Add(meadow); list.Add(store); list.Add(yard);
            return list;
        }

        // Перенос предметов старого формата (items) в правила наполнения: каждый предмет становится объектом FillSet,
        // вид комнаты получает ссылку на него. Возвращает число перенесённых предметов.
        public int MigrateItemsToFill()
        {
            if (fill == null) return 0;
            int n = 0;
            int gap = fillRules != null ? fillRules.wallClearance : 4;
            foreach (var sd in sectors)
            {
                if (sd.rooms == null) continue;
                foreach (var rk in sd.rooms)
                {
                    if (rk.items == null || rk.items.Count == 0) continue;
                    if (rk.uses == null) rk.uses = new List<FeatureUse>();
                    foreach (var it in rk.items)
                    {
                        var f = fill.AddFeature(sd.name + " / " + it.name, FeatureKind.Object);
                        f.materialId = it.materialId;
                        f.shape = it.shape;
                        f.sizeMin = it.sizeMin;
                        f.sizeMax = it.sizeMax;
                        f.wallGapMin = gap;
                        var m = Mat(it.materialId);
                        f.step = m != null && m.layer == MatLayer.Substrate ? FillStep.Large : FillStep.Vegetation;
                        rk.uses.Add(new FeatureUse { featureId = f.id, share = it.share });
                        n++;
                    }
                    rk.items.Clear();
                }
            }
            if (fillRules != null && n > 0)
            {
                fill.corridorWidth = fillRules.corridorWidth;
                fill.placeTries = fillRules.placeTries;
                fill.maxObjectsPerRoom = fillRules.maxItemsPerRoom;
            }
            return n;
        }

        // Тестовые настройки для отладки: X=6, Y=4, K=3. Материалы ищутся в выбранном ElementSet
        // по названиям тестового набора; если их нет, берутся первые подходящие по слою.
        // Дальше ссылки хранятся по id, названия больше не используются.
        public void CreateTestSettings()
        {
            seed = 12345;
            zones = 4;
            wallRules = new WallRules();
            saturationRules = new SaturationRules();
            minWall = 4; minPassage = 10; gateWidth = 16; arcFactor = 1.4f;
            centerRadius = 96; fieldMargin = 160; holeWidth = 4; hpPerSchemeCell = 200f;

            fillRules = new FillRules();
            if (fill == null) fill = ScriptableObject.CreateInstance<FillSet>();
            fill.CreateTestRules(elements);
            int earth = -1, stoneF = -1, stone = -1, plank = -1;
            if (elements != null)
            {
                earth = FindId(elements, "Земля (подложка)");
                stoneF = FindId(elements, "Камень (подложка)");
                stone = FindId(elements, "Камень");
                plank = FindId(elements, "Доска");
                if (earth < 0) earth = FirstId(elements, MatLayer.Substrate, false, 0);
                if (stoneF < 0) stoneF = FirstId(elements, MatLayer.Substrate, false, 1);
                if (stoneF < 0) stoneF = earth;
                if (stone < 0) stone = FirstId(elements, MatLayer.Surface, true, 0);
                if (plank < 0) plank = FirstId(elements, MatLayer.Surface, true, 1);
                if (plank < 0) plank = stone;
            }
            centerFloorId = stoneF;
            fieldFloorId = earth;

            // Тестовые биомы: пол и стены из набора материалов, если они есть (кнопка "Добавить новые материалы и облик"
            // в ElementSet). Если материала нет, берётся прежняя пара земля/камень или камень/доска.
            string[] names = { "Каменоломня", "Город", "Деревня", "Промзона", "Пустошь", "Свалка" };
            string[] floors = { "Булыжная мостовая", "Плитка", "Дощатый пол", "Бетонный пол", "Песок", "Гравий" };
            string[] walls = { "Камень", "Кирпич", "Доска", "Бетон", "Мешки с песком", "Металл" };
            sectors.Clear();
            for (int s = 0; s < 6; s++)
            {
                Color c = Color.HSVToRGB(s / 6f, 0.55f, 0.78f);
                int f = elements != null ? FindId(elements, floors[s]) : -1;
                int w = elements != null ? FindId(elements, walls[s]) : -1;
                if (f < 0) f = (s % 2 == 0) ? earth : stoneF;
                if (w < 0) w = (s % 2 == 0) ? stone : plank;
                sectors.Add(new SectorDef
                {
                    name = names[s],
                    floorId = f,
                    wallId = w,
                    schemeColor = c,
                    rooms = TestRooms(s, fill)
                });
                foreach (var pf in fill.features)
                    if (pf.kind == FeatureKind.Patch) sectors[s].patches.Add(pf.id);
            }

            rings.Clear();
            rings.Add(DefaultSafe());
            rings.Add(DefaultMaze());
            BuildRingTemplate(3);
        }
    }
}
