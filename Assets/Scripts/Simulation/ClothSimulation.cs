using System;
using System.Collections.Generic;
using UnityEngine;

// Сетка Верле с ограничениями длины. Координаты частиц заданы в мировом пространстве.
public sealed class ClothSimulation
{
    struct Link
    {
        public int a, b;
        public float length, stiffness;
    }

    readonly Vector3[] positions, previous, pins;
    readonly bool[] pinned;
    readonly Link[] links;
    readonly bool[] torn;
    readonly float[] loads;
    float stiffness = 1f, stretch = float.PositiveInfinity, density = 1f, sail = 1f;
    public int Holes { get; private set; }
    public bool Torn(int i) => torn[i];
    public float Load(int i) => loads[i];
    public void SetLoad(int i, float load) => loads[i] = Mathf.Max(0, load);

    public void Configure(MatDef fabric)
    {
        if (fabric == null || fabric.kind != MatKind.Cloth) return;
        stiffness = Mathf.Clamp(fabric.clothStiffness, .05f, 1f);
        stretch = Mathf.Clamp(fabric.clothStretch, .05f, 3f);
        density = Mathf.Max(.05f, fabric.density);
        sail = Mathf.Max(0, fabric.clothSail);
    }

    public void Tear(int i)
    {
        if (torn[i]) return;
        torn[i] = true;
        pinned[i] = false;
        Holes++;
    }

    public void Impulse(int i, Vector3 displacement)
    {
        if (!pinned[i] && !torn[i]) previous[i] -= displacement / (density + loads[i]);
    }

    // Не оставлять изгибные и диагональные связи поперёк разреза.
    bool Cut(int a, int b)
    {
        if (torn[a] || torn[b]) return true;
        int dx = b % Width - a % Width, dy = b / Width - a / Width;
        if (dx == 2 || dy == 2) return torn[(a + b) / 2];
        return dx != 0 && dy != 0 && (torn[a + dx] || torn[b - dx]);
    }

    public int Width { get; }
    public int Height { get; }
    public int Count => positions.Length;
    public Vector3 Position(int i) => positions[i];
    public bool IsPinned(int i) => pinned[i];

    public ClothSimulation(int width, int height, float spacing, Vector3 corner,
        Vector3 right, Vector3 down) : this(width, height, spacing, spacing, corner, right, down) { }

    public ClothSimulation(int width, int height, float spacingX, float spacingY, Vector3 corner,
        Vector3 right, Vector3 down)
    {
        if (width < 2 || height < 2 || spacingX <= 0f || spacingY <= 0f ||
            right.sqrMagnitude < .0001f || down.sqrMagnitude < .0001f)
            throw new ArgumentException("Некорректная сетка ткани");
        Width = width; Height = height;
        int n = checked(width * height);
        positions = new Vector3[n]; previous = new Vector3[n]; pins = new Vector3[n];
        pinned = new bool[n];
        torn = new bool[n]; loads = new float[n];
        right = right.normalized * spacingX;
        down = down.normalized * spacingY;
        var constraints = new List<Link>();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                positions[i] = previous[i] = pins[i] = corner + right * x + down * y;
                if (y == 0) pinned[i] = true;
                if (x + 1 < width) Add(i, i + 1, spacingX, 1f);
                if (y + 1 < height) Add(i, i + width, down.magnitude, 1f);
                if (x + 1 < width && y + 1 < height)
                {
                    Add(i, i + width + 1, (right + down).magnitude, .85f);
                    Add(i + 1, i + width, (down - right).magnitude, .85f);
                }
                if (x + 2 < width) Add(i, i + 2, spacingX * 2f, .2f);
                if (y + 2 < height) Add(i, i + 2 * width, down.magnitude * 2f, .2f);
            }
        links = constraints.ToArray();

        void Add(int a, int b, float length, float stiffness)
        {
            constraints.Add(new Link { a = a, b = b, length = length, stiffness = stiffness });
        }
    }

    public void SetPinned(int i, bool value)
    {
        if (pinned[i] == value) return;
        pinned[i] = value;
        if (value) pins[i] = positions[i];
        previous[i] = positions[i];
    }

    // collision возвращает исправленную позицию частицы.
    public void Step(float dt, Vector3 acceleration, int iterations,
        Func<Vector3, Vector3, Vector3> collision = null, Vector3 wind = default)
    {
        if (dt <= 0f) return;
        float dt2 = dt * dt;
        for (int i = 0; i < Count; i++)
        {
            if (torn[i]) continue;
            if (pinned[i]) { positions[i] = previous[i] = pins[i]; continue; }
            Vector3 p = positions[i];
            positions[i] += (p - previous[i]) * .995f + (acceleration + wind * (sail / (density + loads[i]))) * dt2;
            previous[i] = p;
        }
        for (int pass = 0; pass < Mathf.Clamp(iterations, 1, 16); pass++)
        {
            for (int k = 0; k < links.Length; k++)
            {
                var link = links[k];
                int a = link.a, b = link.b;
                if (Holes > 0 && Cut(a, b)) continue;
                float wa = pinned[a] ? 0f : 1f / (density + loads[a]);
                float wb = pinned[b] ? 0f : 1f / (density + loads[b]);
                if (wa + wb == 0f) continue;
                Vector3 delta = positions[b] - positions[a];
                float length = delta.magnitude;
                if (length < 1e-6f) continue;
                if (pass == 0 && link.stiffness == 1f && length > link.length * (1f + stretch))
                {
                    Tear(pinned[b] ? a : b);
                    continue;
                }
                Vector3 correction = delta * stiffness * ((length - link.length) / length * link.stiffness / (wa + wb));
                positions[a] += correction * wa;
                positions[b] -= correction * wb;
            }
            if (collision == null) continue;
            for (int i = 0; i < Count; i++)
            {
                if (torn[i] || pinned[i]) continue;
                Vector3 p = positions[i], projected = collision(p, previous[i]);
                Vector3 shift = projected - p;
                if (shift.sqrMagnitude < 1e-12f) continue;
                Vector3 normal = shift.normalized, velocity = p - previous[i];
                velocity -= normal * Mathf.Min(0f, Vector3.Dot(velocity, normal));
                positions[i] = projected;
                previous[i] = projected - velocity * .65f;
            }
        }
    }
}
