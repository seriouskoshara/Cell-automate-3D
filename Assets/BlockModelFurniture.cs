using System;
using System.Collections.Generic;
using UnityEngine;

public partial class BlockModel
{
    public enum FurnitureKind
    {
        [InspectorName("Нет")] None,
        [InspectorName("Дверь")] Door,
        [InspectorName("Ткань")] Cloth
    }
    // Роль определяет место в доме независимо от механизма створки или ткани.
    public enum HouseRole
    {
        [InspectorName("Без роли")] None,
        [InspectorName("Входная дверь")] Door,
        [InspectorName("Сундук")] Chest,
        [InspectorName("Газовая плита")] Stove,
        [InspectorName("Холодильник")] Fridge,
        [InspectorName("Стол")] Table,
        [InspectorName("Шкаф")] Cupboard,
        [InspectorName("Диван")] Sofa,
        [InspectorName("Телевизор")] TV,
        [InspectorName("Тумба")] Stand,
        [InspectorName("Кровать")] Bed,
        [InspectorName("Печь")] Heater,
        [InspectorName("Ящик")] Crate,
        [InspectorName("Табурет")] Stool,
        [InspectorName("Кружка")] Cup, [InspectorName("Аптечка")] Medicine,
        [InspectorName("Радиоприёмник")] Radio, [InspectorName("Ящик с инструментом")] Tools,
        [InspectorName("Банка")] Jar, [InspectorName("Бутылка")] Bottle,
        [InspectorName("Чайник")] Kettle,
        [InspectorName("Кастрюля")] Pot,
        [InspectorName("Тарелка или миска")] Plates,
        [InspectorName("Буханка")] Bread,
        [InspectorName("Бидон")] MilkCan,
        [InspectorName("Настольная лампа")] Lamp,
        [InspectorName("Будильник")] Clock,
        [InspectorName("Книги")] Books,
        [InspectorName("Швейная машинка")] Sewing,
        [InspectorName("Фотография в рамке")] Photo,
        [InspectorName("Герань")] Flower,
        [InspectorName("Рыболовный ящик")] Tackle,
        [InspectorName("Утюг")] Iron,
        [InspectorName("Дисковый телефон")] Phone,
        [InspectorName("Термос")] Thermos,
        [InspectorName("Рукомойник")] Washstand,
        [InspectorName("Кухонный буфет")] Dresser,
        [InspectorName("Лавка")] Bench,
        [InspectorName("Стиральная машина")] Washer,
        [InspectorName("Ведро")] Bucket,
        [InspectorName("Полено")] WoodBin,
        [InspectorName("Мешок картошки")] Sack,
        [InspectorName("Чемодан")] Suitcase,
        [InspectorName("Стул")] Chair,
        [InspectorName("Лейка")] WateringCan,
        [InspectorName("Корзина")] Basket,
        [InspectorName("Тачка")] Barrow,
        [InspectorName("Колода")] ChoppingBlock,
        [InspectorName("Канистра")] Jerrycan,
        [InspectorName("Сапог")] Boots,
        [InspectorName("Таз")] Basin,
        [InspectorName("Тиски")] Vice,
        [InspectorName("Рассада")] Seedlings,
        [InspectorName("Точило")] Grinder,
        // Номера ролей сериализованы в моделях. Новые группы добавляем в конец.
        [InspectorName("Чаепитие")] TeaThings,
        [InspectorName("Стряпня")] Cooking,
        [InspectorName("Выпечка")] Baking,
        [InspectorName("Урожай")] Harvest,
        [InspectorName("Молочное")] Dairy,
        [InspectorName("Заготовки")] Canning,
        [InspectorName("Обед")] Supper,
        [InspectorName("Здоровье")] Care,
        [InspectorName("Умывание")] Grooming,
        [InspectorName("Чтение")] Reading,
        [InspectorName("Бумаги")] Paperwork,
        [InspectorName("Рукоделие")] SewingKit,
        [InspectorName("Бельё")] Linen,
        [InspectorName("Досуг")] Leisure,
        [InspectorName("Детское")] Children,
        [InspectorName("Цветы")] IndoorPlants,
        [InspectorName("Радиотехника")] Electronics,
        [InspectorName("Дорога")] Travel,
        [InspectorName("Столярка")] Carpentry,
        [InspectorName("Слесарка")] Repair,
        [InspectorName("Гараж")] Motor,
        [InspectorName("Огород")] Garden,
        [InspectorName("Промысел")] Fishing,
        [InspectorName("Подворье")] Husbandry,
        [InspectorName("Спальня")] BedroomStorage,
        [InspectorName("Горница")] FrontStorage,
        [InspectorName("Кухня")] KitchenStorage,
        [InspectorName("Сиденья")] Seating,
        [InspectorName("Лежанки")] DayFurniture,
        [InspectorName("Столы")] WritingDesk,
        [InspectorName("Разделка")] Preparation,
        [InspectorName("Верстаки")] WorkshopBench,
        [InspectorName("Кухонная мойка")] KitchenSink,
        [InspectorName("Прихожая")] HallGear,
        [InspectorName("Обувь")] FootGear,
        [InspectorName("Поклажа")] HallBaggage,
        [InspectorName("Запасы")] Pantry,
        [InspectorName("Сарай")] Outbuilding,
        [InspectorName("Хоздвор")] FarmStock,
        [InspectorName("Варочная плита")] CookingRange,
        [InspectorName("Холодильный шкаф")] Icebox,
        [InspectorName("Стирка")] Laundry,
        [InspectorName("Сенокос и огород")] FieldTools,
        [InspectorName("Оснастка сарая")] ShedGear,
        [InspectorName("Слесарный стеллаж")] ToolShelf
    }
    [Serializable]
    public sealed class Furnishing
    {
        public enum Support { Any, Floor, Surface }
        [InspectorName("Размер в клетках мира")] public bool worldGrid;
        [InspectorName("Масса целого предмета, кг"),Min(0)] public float mass;
        [InspectorName("Опора")] public Support support;
        [InspectorName("Период с"),Range(0,4)] public int since;
        [InspectorName("Место для подхода"),Range(0,12)] public int clearance;
        [InspectorName("Назначение")] public string purpose;
        [InspectorName("Вместимость"),Min(0)] public int capacity;
    }
    public Furnishing furnishing=new();
    public HouseRole houseRole;
    [Min(0)] public int houseVariant;

    public enum Direction
    {
        [InspectorName("+X")] PositiveX,
        [InspectorName("−X")] NegativeX,
        [InspectorName("+Y")] PositiveY,
        [InspectorName("−Y")] NegativeY,
        [InspectorName("+Z")] PositiveZ,
        [InspectorName("−Z")] NegativeZ
    }
    public enum ClothPins
    {
        [InspectorName("Верхний край")] TopEdge,
        [InspectorName("Углы")] Corners,
        [InspectorName("Выбранные кубы")] Selected
    }
    public enum DoorLock
    {
        [InspectorName("Без замка")] None,
        [InspectorName("Засов")] Bolt,
        [InspectorName("Под ключ")] Key
    }

    [Serializable]
    public class DoorDefinition
    {
        // Координаты в клетках модели. Ось проходит через pivot.
        public Vector3 pivot;
        public Direction axis = Direction.PositiveY;
        [Range(-160, 160)] public float openAngle = 105f;
        public bool bothWays = true;
        [Tooltip("Начальная угловая скорость от U в градусах в секунду. 0 отключает кнопку.")]
        [Range(0, 300)] public float buttonSpeed = 140f;
        [Range(0, 5)] public float damping = 1.1f;
        [Range(0, 4)] public float closer;
        [Range(0, 1)] public float lowerHinge = .18f, upperHinge = .82f;
        public DoorLock lockType = DoorLock.Bolt;
        public bool startLocked;
        public string keyId = "Дом";
        public bool customLock;
        public Vector3 lockPoint;

        public float MinAngle => bothWays ? -Mathf.Abs(openAngle) : Mathf.Min(0, openAngle);
        public float MaxAngle => bothWays ? Mathf.Abs(openAngle) : Mathf.Max(0, openAngle);
        public bool Valid => Mathf.Abs(openAngle) >= 1 && Mathf.Abs(openAngle) <= 160 &&
            (lockType != DoorLock.Key || !string.IsNullOrWhiteSpace(keyId));

        public static bool CanLock(float angle, float degreesPerSecond) =>
            Mathf.Abs(angle) <= 3f && Mathf.Abs(degreesPerSecond) <= 20f;

        public Vector3 Mount(Bounds box, float height)
        {
            var up = Axis(axis);
            float half = Mathf.Abs(Vector3.Dot(box.extents, up));
            return pivot + up * (Vector3.Dot(box.center - pivot, up) + Mathf.Lerp(-half, half, height));
        }

        public Vector3 LockPosition(Bounds box)
        {
            if (customLock) return lockPoint;
            var mid = Mount(box, .5f);
            return mid + (box.center - mid) * 1.7f;
        }
    }

    [Serializable]
    public class ClothDefinition
    {
        public Vector3 corner;
        public Direction widthAxis = Direction.PositiveX;
        public Direction downAxis = Direction.NegativeY;
        [Min(.01f)] public float width = 4f, height = 6f;
        public ClothPins pins = ClothPins.TopEdge;
        [Range(1, 16)] public int iterations = 6;
        [Min(0)] public float windScale = 1f;
        public int materialId = 1;

        public const int Limit = 8192;
        public int Divisions(MatDef material) => MaterialDivisions(material);
        internal static int MaterialDivisions(MatDef material) => Mathf.RoundToInt(1 / Mathf.Clamp(material.size, .2f, 1));
        public List<Block> Generate(MatDef material)
        {
            if (material == null || material.kind != MatKind.Cloth || !ValidAxes || width <= 0 || height <= 0) return null;
            int d = Divisions(material);
            if (width * d > Limit || height * d > Limit) return null;
            int nx = Mathf.Max(1, Mathf.RoundToInt(width * d)), ny = Mathf.Max(1, Mathf.RoundToInt(height * d));
            if (nx * ny > Limit) return null;
            // Между отверстиями оставляем по одному ряду кубов. Кромки всегда целые.
            int pitch=Mathf.Clamp(material.clothHole,0,10)+1;
            var result = new List<Block>(nx * ny);
            Vector3 u = Axis(widthAxis), v = Axis(downAxis);
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                if (x%pitch!=0 && y%pitch!=0 && x!=nx-1 && y!=ny-1) continue;
                var center = corner + (u * (x + .5f) + v * (y + .5f) + Vector3.Cross(v,u) * .5f) / d;
                result.Add(new Block { min = center - Vector3.one * (.5f/d), divisions = d, materialId = material.id });
            }
            return result;
        }

        public bool ValidAxes => Mathf.Abs(Vector3.Dot(Axis(widthAxis), Axis(downAxis))) < .5f;
        public Vector3 Point(float u, float v) => corner + Axis(widthAxis) * (width * u)
            + Axis(downAxis) * (height * v);
    }

    [HideInInspector] public bool doorConfigured, clothConfigured;
    public FurnitureKind furnitureKind;
    public DoorDefinition door = new DoorDefinition();
    public ClothDefinition cloth = new ClothDefinition();

    public static Vector3 Axis(Direction direction)
    {
        switch (direction)
        {
            case Direction.PositiveX: return Vector3.right;
            case Direction.NegativeX: return Vector3.left;
            case Direction.PositiveY: return Vector3.up;
            case Direction.NegativeY: return Vector3.down;
            case Direction.PositiveZ: return Vector3.forward;
            default: return Vector3.back;
        }
    }
}
