using UnityEngine;

namespace CellGame.WorldGen
{
    // Генератор построек по типу. Собирает MapGrid из материалов правила; каждая комната получает
    // свой вариант из своего потока случайности, поэтому результат зависит только от seed и комнаты.
    // Вход у всех типов на нижней стороне (y = 0); при постановке генератор поворачивает постройку входом к центру комнаты.
    public enum BuildingGen
    {
        None = 0,    // не генерировать, брать заготовки из списка
        House = 1,   // дом: стены по периметру, дверь, иногда перегородка и вторая дверь
        Ruin = 2,    // руина: стены с провалами, пол с проплешинами, обломки
        Pen = 3,     // загон: забор по периметру с воротами
        Camp = 4     // лагерь: кольцо из мешков с проходом, внутри ящики или бочки
    }

    public static class MapGen
    {
        public static string Name(BuildingGen g)
        {
            switch (g)
            {
                case BuildingGen.House: return "Дом";
                case BuildingGen.Ruin: return "Руина";
                case BuildingGen.Pen: return "Загон";
                case BuildingGen.Camp: return "Лагерь";
                default: return "Нет";
            }
        }

        // wallId - стены, floorId - пол (0 или меньше - не трогать), detailId - детали (обломки, бочки; 0 или меньше - без них).
        public static MapGrid Build(BuildingGen kind, int wallId, int floorId, int detailId, int size, int doorWidth, ref GenRng rng)
        {
            size = Mathf.Clamp(size, 10, 256);
            int door = Mathf.Max(4, doorWidth);
            switch (kind)
            {
                case BuildingGen.House: return House(wallId, floorId, detailId, size, door, ref rng);
                case BuildingGen.Ruin: return Ruin(wallId, floorId, detailId, size, door, ref rng);
                case BuildingGen.Pen: return Pen(wallId, floorId, size, door, ref rng);
                case BuildingGen.Camp: return Camp(wallId, floorId, detailId, size, door, ref rng);
                default: return null;
            }
        }

        static MapGrid New(int w, int h)
        {
            var g = new MapGrid { width = w, height = h };
            g.Ensure();
            return g;
        }

        static float Rand(ref GenRng rng) { return (float)rng.Value(); }

        // Стена прямоугольника толщиной t: горизонтальные стороны с узором вдоль X, вертикальные вдоль Y.
        static void RectWalls(MapGrid g, int x0, int y0, int x1, int y1, int t, int wallId)
        {
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    bool hor = y < y0 + t || y >= y1 - t;
                    bool ver = x < x0 + t || x >= x1 - t;
                    if (!hor && !ver) continue;
                    int i = g.Index(x, y);
                    g.surf[i] = wallId;
                    g.surfRot[i] = hor ? (byte)0 : (byte)1;
                }
        }

        static void Cut(MapGrid g, int x0, int y0, int x1, int y1)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(g.height, y1); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(g.width, x1); x++)
                    g.surf[g.Index(x, y)] = 0;
        }

        static void FillFloor(MapGrid g, int floorId, byte rot)
        {
            for (int i = 0; i < g.Count; i++)
            {
                g.mask[i] = 1;
                if (floorId > 0) { g.floor[i] = floorId; g.floorRot[i] = rot; }
            }
        }

        // ---------- дом ----------
        static MapGrid House(int wallId, int floorId, int detailId, int size, int door, ref GenRng rng)
        {
            int t = Mathf.Clamp(size / 14, 2, 4);
            int w = Mathf.Max(door + 2 * t + 6, size);
            int h = Mathf.Max(door + 2 * t + 6, Mathf.RoundToInt(size * (0.6f + 0.3f * Rand(ref rng))));
            var g = New(w, h);
            FillFloor(g, floorId, w >= h ? (byte)0 : (byte)1);
            RectWalls(g, 0, 0, w, h, t, wallId);

            int dx = t + 1 + rng.Range(Mathf.Max(1, w - 2 * t - 2 - door));
            Cut(g, dx, 0, dx + door, t);
            g.entrances.Add(new Vector2Int(dx + door / 2, 0));

            // перегородка с проёмом в широком доме
            if (w >= 30 && Rand(ref rng) < 0.75f)
            {
                int px = Mathf.RoundToInt(w * (0.4f + 0.2f * Rand(ref rng)));
                if (Mathf.Abs(px - (dx + door / 2)) < door) px = Mathf.Clamp(px + door + 2, t + 4, w - t - 4);
                for (int y = t; y < h - t; y++)
                    for (int x = px; x < px + t; x++) { int i = g.Index(x, y); g.surf[i] = wallId; g.surfRot[i] = 1; }
                int span = Mathf.Max(1, h - 2 * t - 2 - door);
                int dy = t + 1 + rng.Range(span);
                Cut(g, px, dy, px + t, dy + door);
            }
            // вторая дверь на противоположной стороне
            if (Rand(ref rng) < 0.4f)
            {
                int ux = t + 1 + rng.Range(Mathf.Max(1, w - 2 * t - 2 - door));
                Cut(g, ux, h - t, ux + door, h);
                g.entrances.Add(new Vector2Int(ux + door / 2, h - 1));
            }
            // пара ящиков в углах (временно вместо мебели-тел)
            if (detailId > 0)
            {
                int n = rng.Range(3);
                for (int k = 0; k < n; k++)
                {
                    int cx = Rand(ref rng) < 0.5f ? t + 1 : w - t - 4;
                    int cy = h - t - 4;
                    for (int y = cy; y < cy + 3; y++)
                        for (int x = cx; x < cx + 3; x++)
                            if (g.In(x, y) && g.surf[g.Index(x, y)] == 0) g.surf[g.Index(x, y)] = detailId;
                }
            }
            return g;
        }

        // ---------- руина ----------
        static MapGrid Ruin(int wallId, int floorId, int detailId, int size, int door, ref GenRng rng)
        {
            int t = Mathf.Clamp(size / 12, 3, 5);
            int w = Mathf.Max(door + 2 * t + 6, size);
            int h = Mathf.Max(door + 2 * t + 6, Mathf.RoundToInt(size * (0.7f + 0.3f * Rand(ref rng))));
            var g = New(w, h);
            int salt = rng.Range(1 << 20);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = g.Index(x, y);
                    g.mask[i] = 1;
                    // пол с проплешинами: там, где шум низкий, остаётся пол комнаты
                    if (floorId > 0 && GenNoise.Value(x * 0.18f, y * 0.18f, salt) > 0.38f) g.floor[i] = floorId;
                }
            RectWalls(g, 0, 0, w, h, t, wallId);
            // провалы в стенах
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = g.Index(x, y);
                    if (g.surf[i] == 0) continue;
                    if (GenNoise.Value(x * 0.12f, y * 0.12f, salt + 7) < 0.33f) g.surf[i] = 0;
                }
            int dx = t + 1 + rng.Range(Mathf.Max(1, w - 2 * t - 2 - door));
            Cut(g, dx, 0, dx + door, t);
            g.entrances.Add(new Vector2Int(dx + door / 2, 0));
            // обломки у стен и в провалах, проход от двери свободен
            if (detailId > 0)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = g.Index(x, y);
                        if (g.surf[i] != 0) continue;
                        if (x >= dx - 1 && x < dx + door + 1 && y < h / 2) continue;
                        int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                        float p = edge < t ? 0.35f : edge < t + 3 ? 0.18f : 0.02f;
                        if (Hash(x, y, salt + 3) < p) g.surf[i] = detailId;
                    }
            return g;
        }

        // ---------- загон ----------
        static MapGrid Pen(int wallId, int floorId, int size, int door, ref GenRng rng)
        {
            int t = 2;
            int gate = door + 2;
            int w = Mathf.Max(gate + 2 * t + 6, size);
            int h = Mathf.Max(gate + 2 * t + 4, Mathf.RoundToInt(size * (0.65f + 0.35f * Rand(ref rng))));
            var g = New(w, h);
            FillFloor(g, floorId, 0);
            RectWalls(g, 0, 0, w, h, t, wallId);
            int dx = t + 1 + rng.Range(Mathf.Max(1, w - 2 * t - 2 - gate));
            Cut(g, dx, 0, dx + gate, t);
            g.entrances.Add(new Vector2Int(dx + gate / 2, 0));
            return g;
        }

        // ---------- лагерь ----------
        static MapGrid Camp(int wallId, int floorId, int detailId, int size, int door, ref GenRng rng)
        {
            int n = Mathf.Max(door + 12, size);
            var g = New(n, n);
            float R = n * 0.5f, c = (n - 1) * 0.5f;
            int t = 3;
            int gate = door + 2;
            int salt = rng.Range(1 << 20);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - c, dy = y - c;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d >= R) continue;
                    int i = g.Index(x, y);
                    g.mask[i] = 1;
                    if (floorId > 0 && d < R - 1f + GenNoise.Value(x * 0.4f, y * 0.4f, salt) * 1.5f) g.floor[i] = floorId;
                    if (d >= R - t && !(dy < 0 && Mathf.Abs(dx) < gate * 0.5f))
                    {
                        g.surf[i] = wallId;
                        g.surfRot[i] = Mathf.Abs(dx) > Mathf.Abs(dy) ? (byte)1 : (byte)0;
                    }
                }
            g.entrances.Add(new Vector2Int(Mathf.RoundToInt(c), 0));
            // ящики или бочки внутри, не на линии прохода
            if (detailId > 0)
            {
                int k = 1 + rng.Range(3);
                for (int q = 0; q < k; q++)
                {
                    float a = Rand(ref rng) * 6.2831853f;
                    float rr = (R - t - 4) * (0.3f + 0.6f * Rand(ref rng));
                    int bx = Mathf.RoundToInt(c + Mathf.Cos(a) * rr) - 1, by = Mathf.RoundToInt(c + Mathf.Sin(a) * rr) - 1;
                    if (Mathf.Abs(bx + 1 - c) < gate * 0.5f + 2 && by + 1 < c) continue;
                    for (int y = by; y < by + 3; y++)
                        for (int x = bx; x < bx + 3; x++)
                            if (g.In(x, y) && g.mask[g.Index(x, y)] != 0 && g.surf[g.Index(x, y)] == 0) g.surf[g.Index(x, y)] = detailId;
                }
            }
            return g;
        }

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
    }
}
