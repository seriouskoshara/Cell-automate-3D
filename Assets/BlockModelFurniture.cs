using System;
using System.Collections.Generic;
using UnityEngine;

public partial class BlockModel
{
    public enum FurnitureKind { None, Door, Cloth }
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
        [InspectorName("Табурет")] Stool
    }
    public HouseRole houseRole;
    [Min(0)] public int houseVariant;

    public enum Direction { PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ }
    public enum ClothPins { TopEdge, Corners, Selected }

    [Serializable]
    public class DoorDefinition
    {
        // Координаты в клетках модели. Ось проходит через pivot.
        public Vector3 pivot;
        public Direction axis = Direction.PositiveY;
        [Range(-160, 160)] public float openAngle = 105f;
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
        public int Divisions(MatDef material) => Mathf.RoundToInt(1 / Mathf.Clamp(material.size, .2f, 1));
        public List<Block> Generate(MatDef material)
        {
            if (material == null || material.kind != MatKind.Cloth || !ValidAxes || width <= 0 || height <= 0) return null;
            int d = Divisions(material);
            if (width * d > Limit || height * d > Limit) return null;
            int nx = Mathf.Max(1, Mathf.RoundToInt(width * d)), ny = Mathf.Max(1, Mathf.RoundToInt(height * d));
            if (nx * ny > Limit) return null;
            var result = new List<Block>(nx * ny);
            Vector3 u = Axis(widthAxis), v = Axis(downAxis);
            for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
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
