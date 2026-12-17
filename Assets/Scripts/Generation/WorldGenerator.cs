using UnityEngine;

// Настройки генерации (отображаются в Inspector WorldController)
[System.Serializable]
public class GenSettings
{
    [Tooltip("Высота (в клетках), в пределах которой создаются земля, вода и деревья. Выше - пустое небо.")]
    public int genHeight = 32;
    [Tooltip("Минимальная высота рельефа, клетки")]
    public float baseHeight = 5f;
    [Tooltip("Размах холмов, клетки")]
    public float amplitude = 14f;
    [Tooltip("Амплитуда мелких неровностей, клетки")]
    public float detail = 2f;
    [Tooltip("Размер холмов: чем больше, тем чаще холмы")]
    public float scale = 0.05f;
    [Tooltip("Уровень воды, клетки. Вода занимает места, где рельеф ниже этого уровня")]
    public int waterLevel = 9;
    public int treeCount = 40;
    public int treeMinHeight = 4;
    public int treeMaxHeight = 6;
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

        if (wood != 0 && s.treeCount > 0 && sx > 4 && sz > 4)
        {
            int tmin = Mathf.Max(1, s.treeMinHeight);
            int tmax = Mathf.Max(tmin, s.treeMaxHeight);
            for (int t = 0; t < s.treeCount; t++)
            {
                int x = 2 + rnd.Ri(sx - 4), z = 2 + rnd.Ri(sz - 4);
                int hh = hs[x, z];
                if (w.g[w.Idx(x, hh, z)] != dirt || hh + tmax >= genTop) continue;
                int th = tmin + rnd.Ri(tmax - tmin + 1);
                for (int k = 1; k <= th; k++) ops.Create(w.Idx(x, hh + k, z), wood);
            }
        }
    }
}