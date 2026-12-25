using UnityEngine;

// Настройки генерации (отображаются в Inspector WorldController)
[System.Serializable]
public class GenSettings
{
    [Tooltip("Высота (в клетках), в пределах которой создаются земля, вода и деревья. Выше - пустое небо.")]
    [Min(10)] public int genHeight = 128;
    [Tooltip("Минимальная высота рельефа, клетки")]
    public float baseHeight = 5f;
    [Tooltip("Размах холмов, клетки")]
    public float amplitude = 14f;
    [Tooltip("Амплитуда мелких неровностей, клетки")]
    public float detail = 2f;
    [Tooltip("Чем больше значение, тем чаще холмы. Минимальная частота 0,001.")]
    public float scale = 0.05f;
    [Tooltip("Уровень воды, клетки. Вода занимает места, где рельеф ниже этого уровня")]
    [Min(0)] public int waterLevel = 9;
    [Range(0, 1)] public float grassDensity = .65f;
    [Tooltip("Радиус пучков листвы в клетках. Ноль оставляет голые стволы.")]
    [Range(0, 9)] public int crownRadius = 6;
    [Range(0, 14)] public int branchCount = 8;
    [Range(1, 16)] public int branchLength = 11;
    [Tooltip("Число мест посадки на 256 × 256 клеток открытого рельефа или весь стенд")]
    [Min(0)] public int treeCount = 40;
    [Tooltip("Высота от земли до макушки в клетках. Рост персонажа — 12 клеток.")]
    [Min(1)] public int treeMinHeight = 48;
    [Min(1)] public int treeMaxHeight = 76;
}

public static class WorldGenerator
{
    static byte Gid(MaterialLibrary lib, string nm, byte fb)
    {
        int idx = lib.materials.FindIndex(m => m.name == nm);
        return idx < 0 ? fb : (byte)idx;
    }

    // Совместимость: значения по умолчанию
    public static void Generate(VoxelWorld w, CellOperations ops, MaterialLibrary lib, int seed)
    {
        Generate(w, ops, lib, seed, new GenSettings());
    }

    public static void Generate(VoxelWorld w, CellOperations ops, MaterialLibrary lib, int seed, GenSettings s)
    {
        if (s == null) s = new GenSettings();
        w.Clear();

        var rnd = new SimRandom((uint)seed * 2654435761u + 0x9E3779B9u);
        for (int k = 0; k < 8; k++) rnd.Rf();

        byte stone = Gid(lib, "Stone", 0), dirt = Gid(lib, "Dirt", 0), sand = Gid(lib, "Sand", 0);
        byte water = Gid(lib, "Water", 0), wood = Gid(lib, "Wood", 0);

        int sx = w.sx, sy = w.sy, sz = w.sz;
        int genTop = Mathf.Min(sy, Mathf.Max(10, s.genHeight));
        int waterLevel = Mathf.Clamp(s.waterLevel, 0, genTop - 1);
        float ox = rnd.Rf() * 100f;
        float sc = Mathf.Max(0.001f, s.scale);
        int[,] hs = new int[sx, sz];

        for (int z = 0; z < sz; z++)
            for (int x = 0; x < sx; x++)
            {
                float h = s.baseHeight
                        + Mathf.PerlinNoise(x * sc + ox, z * sc + ox) * s.amplitude
                        + Mathf.PerlinNoise(x * sc * 3f + ox, z * sc * 3f) * s.detail;
                int hh = Mathf.Clamp((int)h, 1, genTop - 8);
                hs[x, z] = hh;
                for (int y = 0; y <= hh; y++)
                {
                    byte id = stone;
                    if (y > 0 && y >= hh - 2) id = hh <= waterLevel + 1 ? sand : dirt;
                    ops.Create(w.Idx(x, y, z), id);
                }
                for (int y = hh + 1; y <= waterLevel; y++)
                    ops.Create(w.Idx(x, y, z), water, 1f);
            }

        byte leaves = Gid(lib, "Leaves", 0), grass = Gid(lib, "Grass", 0);
        var trees = new TreeGenerator(seed, wood, leaves, grass, w, ops);
        trees.Terrain(s, genTop, waterLevel, (x,z) => hs[x,z]);

        if (grass == 0 || dirt == 0 || s.grassDensity <= 0) return;
        for (int z = 0; z < sz; z++)
            for (int x = 0; x < sx; x++)
            {
                int h = hs[x,z];
                if (h + 1 >= genTop || w.g[w.Idx(x,h,z)] != dirt) continue;
                int above = w.Idx(x,h+1,z);
                float patch = Mathf.PerlinNoise(ox + x * .14f, z * .14f);
                if (w.g[above] == 0 && .45f * patch + .55f * rnd.Rf() < s.grassDensity)
                    ops.Create(above, grass);
            }
    }
}