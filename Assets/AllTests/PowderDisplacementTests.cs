using System;
using System.Collections.Generic;

public static class PowderDisplacementTests
{
    const byte Sand = 3, WetSand = 4, Water = 6, Oil = 7;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Вытеснение порошка: " + message);
    }

    public static void Run()
    {
        var powders = new bool[256];
        powders[Sand] = powders[WetSand] = true;
        var push = new PowderDisplacement();
        var w = new VoxelWorld(20, 8, 8);
        var ops = new CellOperations(w);
        ops.SetKinds(new[] { MatKind.Empty, MatKind.Solid, MatKind.Solid, MatKind.Powder,
            MatKind.Powder, MatKind.Solid, MatKind.Liquid, MatKind.Liquid });
        var cells = new List<int>();

        // Куб 4×4 пересекает границу чанков. На уровне основания вокруг
        // уже есть песок: вытеснённые 16 клеток должны поднять весь контур.
        for (int x = 13; x <= 18; x++)
            for (int z = 1; z <= 6; z++)
            {
                int i = w.Idx(x, 1, z);
                w.g[i] = Sand;
                if (x == 13 || x == 18 || z == 1 || z == 6) continue;
                for (int y = 1; y <= 4; y++) cells.Add(w.Idx(x, y, z));
            }
        int center = w.Idx(15, 1, 3);
        w.g[center] = WetSand;
        w.mass[center] = .375f;
        w.state[center] = 91;
        push.Begin(w, ops, powders, new HashSet<int>(cells));
        Check(push.Displace(cells.ToArray()) == 16, "не освобождено всё основание");
        int wet = 0;
        for (int x = 13; x <= 18; x++)
            for (int z = 1; z <= 6; z++)
            {
                bool borderX = x == 13 || x == 18, borderZ = z == 1 || z == 6;
                if (!borderX && !borderZ)
                    for (int y = 1; y < w.sy; y++)
                        Check(w.g[w.Idx(x, y, z)] == 0, "порошок в теле или над ним");
                if (borderX == borderZ) continue;
                int j = w.Idx(x, 2, z);
                Check(w.g[w.Idx(x, 1, z)] == Sand && powders[w.g[j]], "разрыв насыпи");
                if (w.g[j] != WetSand) continue;
                wet++;
                Check(w.mass[j] == .375f && w.state[j] == 91, "потеря массы или состояния");
            }
        Check(wet == 1 && w.mass[center] == 0 && w.state[center] == 0, "дублирование порошка");

        // Тот же куб под двумя слоями жидкости. Песок поднимает дно,
        // а не перепрыгивает через воду к воздуху на поверхности.
        w.Clear();
        var mix = LiquidMix.Pure(Water, .75f);
        mix.Add(Oil, .25f);
        for (int x = 0; x < w.sx; x++)
            for (int z = 0; z < w.sz; z++)
            {
                w.g[w.Idx(x, 1, z)] = Sand;
                w.SetMixture(w.Idx(x, 2, z), mix);
                ops.Create(w.Idx(x, 3, z), Water);
            }
        push.Begin(w, ops, powders, new HashSet<int>(cells));
        Check(push.Displace(cells.ToArray()) == 16, "слой жидкости заблокировал насыпь");
        double water = 0, oil = 0;
        int raised = 0;
        for (int i = 0; i < w.Length; i++)
        {
            if (ops.IsLiquid(w.g[i]))
            {
                water += w.Mixture(i).Amount(Water);
                oil += w.Mixture(i).Amount(Oil);
            }
            if (w.g[i] != Sand) continue;
            w.Coords(i, out int x, out int y, out int z);
            if (y == 1) continue;
            Check(y == 2 && !w.IsMixed(i) && w.mass[i] == 0, "порошок над водой или остаток смеси");
            raised++;
        }
        Check(raised == 16 && Math.Abs(water - w.sx * w.sz * 1.75) < .0001 &&
            Math.Abs(oil - w.sx * w.sz * .25) < .0001, "нарушен баланс подводного вытеснения");
        foreach (int i in cells)
        {
            w.Coords(i, out _, out int y, out _);
            Check(w.mass[i] == (y == 2 || y == 3 ? 1f : 0f), "возврат воды внутрь тела");
        }

        // Под свесом нижняя точка окружена проекцией тела, но боковые выходы открыты.
        w.Clear();
        cells.Clear();
        cells.Add(center);
        w.g[center] = WetSand;
        for (int x = 14; x <= 16; x++)
            for (int z = 2; z <= 4; z++)
                cells.Add(w.Idx(x, 2, z));
        int under = w.Idx(14, 1, 3);
        w.g[under] = Sand;
        push.Begin(w, ops, powders, new HashSet<int>(cells));
        Check(push.Displace(cells.ToArray()) == 1 && w.g[under] == Sand, "вытеснение под свесом");
        for (int x = 14; x <= 16; x++)
            for (int z = 2; z <= 4; z++)
                for (int y = 1; y < w.sy; y++)
                    Check(w.g[w.Idx(x, y, z)] != WetSand, "приёмник под свесом или на крыше");

        // Тело сверху, стена, запертая смесь и выгруженная колонка закрывают четыре выхода.
        w.Clear();
        w.g[center] = Sand;
        int right = w.Idx(16, 1, 3);
        w.chunkLoaded[w.ChunkOf(right)] = false;
        w.g[w.Idx(14, 1, 3)] = 1;
        int trapped = w.Idx(15, 1, 2);
        w.SetMixture(trapped, mix);
        w.state[trapped] = 37;
        w.g[w.Idx(15, 0, 2)] = w.g[w.Idx(15, 2, 2)] = 1;
        w.g[w.Idx(14, 1, 2)] = w.g[w.Idx(15, 1, 1)] = 1;
        var body = new[] { center, -1, center };
        push.Begin(w, ops, powders, new HashSet<int> { center, w.Idx(15, 3, 4) });
        Check(push.Displace(body) == 0 && w.g[center] == Sand, "проход через препятствие");
        Check(w.Mixture(trapped).Equals(mix) && w.state[trapped] == 37, "потеря запертой смеси");
        w.g[w.Idx(16, 1, 2)] = 1;
        w.chunkLoaded[w.ChunkOf(right)] = true;
        Check(push.Displace(body) == 1 && w.g[right] == Sand && w.g[center] == 0,
            "нет повторной попытки после открытия прохода");
    }
}
