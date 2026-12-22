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
    [Range(0, 1)] public float grassDensity = .65f;
    [Range(0, 5)] public int crownRadius = 2;
    [Range(0, 4)] public int branchCount = 3;
    [Range(1, 4)] public int branchLength = 2;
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

        byte leaves = Gid(lib, "Leaves", 0), grass = Gid(lib, "Grass", 0);
        if (wood != 0 && s.treeCount > 0 && sx > 4 && sz > 4)
        {
            int tmin = Mathf.Max(1, s.treeMinHeight);
            int tmax = Mathf.Max(tmin, s.treeMaxHeight);
            for (int t = 0; t < s.treeCount; t++)
            {
                int x = 2 + rnd.Ri(sx - 4), z = 2 + rnd.Ri(sz - 4);
                int hh = hs[x, z];
                // На высоком плато оставляем место под крону, вместо отбраковки всех деревьев.
                int headroom = genTop - hh - 1;
                if (w.g[w.Idx(x, hh, z)] != dirt || headroom < tmin) continue;
                int reserve = leaves == 0 ? 0 : Mathf.Clamp(s.crownRadius, 0, 5);
                int limit = Mathf.Min(tmax, Mathf.Max(tmin, headroom - reserve));
                int th = tmin + rnd.Ri(limit - tmin + 1);
                for (int k = 1; k <= th; k++) ops.Create(w.Idx(x, hh + k, z), wood);
                int r = Mathf.Clamp(s.crownRadius, 0, 5);
                if (r == 0) continue;
                int start = (int)(VoxelRenderer.Hash(x, seed, z) * 4) % 4;
                for (int b = 0; b < Mathf.Clamp(s.branchCount, 0, 4) && th >= 3; b++)
                {
                    int dir = (start + b) % 4;
                    int bx = x, by = hh + Mathf.Max(2, th - 1 - b % 2), bz = z;
                    int length = Mathf.Clamp(s.branchLength, 1, 4);
                    for (int step = 0; step < length; step++)
                    {
                        int xx = bx + Dirs.DX[dir], zz = bz + Dirs.DZ[dir];
                        if (!w.In(xx, by, zz) || by <= hs[xx, zz] + 1) break;
                        int index = w.Idx(xx, by, zz);
                        if (w.g[index] != 0 && w.g[index] != leaves) break;
                        ops.Create(index, wood);
                        bx = xx; bz = zz;
                        // Вертикальная ступень, чтобы ветка держалась за предыдущую клетку гранью.
                        if (step == 0 && length > 1 && by + 1 < genTop && b % 2 == 0)
                        {
                            int up = w.Idx(bx, by + 1, bz);
                            if (w.g[up] != 0 && w.g[up] != leaves) break;
                            ops.Create(up, wood);
                            by++;
                        }
                    }
                    if (bx != x || bz != z) Crown(bx, by, bz, Mathf.Max(1, r-1));
                }
                Crown(x, hh + th, z, r);

                void Crown(int tx, int ty, int tz, int radius)
                {
                    if (leaves == 0) return;
                    for (int dz = -radius; dz <= radius; dz++)
                        for (int dy = 1 - radius; dy <= radius; dy++)
                            for (int dx = -radius; dx <= radius; dx++)
                            {
                                int xx = tx + dx, yy = ty + dy, zz = tz + dz;
                                if (!w.In(xx,yy,zz) || yy >= genTop || yy <= hh + 1) continue;
                                float d = dx*dx + dz*dz + (dy-.25f)*(dy-.25f)*1.25f;
                                if (d > radius*radius + .8f + VoxelRenderer.Hash(xx, yy + seed, zz)) continue;
                                int i = w.Idx(xx,yy,zz);
                                if (w.g[i] == 0) ops.Create(i, leaves);
                            }
                }
            }
        }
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