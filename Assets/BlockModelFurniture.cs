using System;
using UnityEngine;

public partial class BlockModel
{
    public enum FurnitureKind { None, Door, Cloth }
    public enum Direction { PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ }
    public enum ClothPins { TopEdge, Corners }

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
        [Range(2, 32)] public int columns = 9;
        [Range(2, 48)] public int rows = 11;
        public ClothPins pins = ClothPins.TopEdge;
        [Range(1, 16)] public int iterations = 6;
        [Min(0)] public float windScale = 1f;
        public int materialId = 1;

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
