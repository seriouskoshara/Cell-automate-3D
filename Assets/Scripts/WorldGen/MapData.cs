using System;
using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Сетка заготовки: пол и поверхность по клеткам, материалы по id.
    // mask = 1: клетка принадлежит постройке, генератор пишет туда её пол и поверхность.
    // mask = 0: клетка вне постройки, генератор её не трогает.
    // floor = 0 внутри маски: пол не трогать (остаётся пол комнаты). surf = 0 внутри маски: поверхность пустая.
    // Координаты: x вправо, y вверх, (0, 0) - левый нижний угол.
    [Serializable]
    public class MapGrid
    {
        public int width = 32;
        public int height = 24;
        public int[] floor;
        public int[] surf;
        public byte[] floorRot;
        public byte[] surfRot;
        public byte[] mask;
        [Tooltip("Входы: клетки на краю постройки, к первому генератор ведёт свободный проход")]
        public List<Vector2Int> entrances = new List<Vector2Int>();

        public int Count { get { return width * height; } }

        // Приводит массивы к размеру width x height (новые клетки пустые).
        public void Ensure()
        {
            int n = Mathf.Max(1, width) * Mathf.Max(1, height);
            if (floor == null || floor.Length != n) floor = new int[n];
            if (surf == null || surf.Length != n) surf = new int[n];
            if (floorRot == null || floorRot.Length != n) floorRot = new byte[n];
            if (surfRot == null || surfRot.Length != n) surfRot = new byte[n];
            if (mask == null || mask.Length != n) mask = new byte[n];
            if (entrances == null) entrances = new List<Vector2Int>();
        }

        public bool In(int x, int y) { return x >= 0 && y >= 0 && x < width && y < height; }
        public int Index(int x, int y) { return y * width + x; }

        public void Clear()
        {
            Ensure();
            Array.Clear(floor, 0, floor.Length);
            Array.Clear(surf, 0, surf.Length);
            Array.Clear(floorRot, 0, floorRot.Length);
            Array.Clear(surfRot, 0, surfRot.Length);
            Array.Clear(mask, 0, mask.Length);
            entrances.Clear();
        }

        // Новый размер; содержимое сдвигается так, чтобы центр остался на месте (center = true) или угол (0, 0).
        public void Resize(int w, int h, bool center)
        {
            Ensure();
            w = Mathf.Clamp(w, 1, 512);
            h = Mathf.Clamp(h, 1, 512);
            int dx = center ? (w - width) / 2 : 0, dy = center ? (h - height) / 2 : 0;
            var nf = new int[w * h]; var ns = new int[w * h];
            var nfr = new byte[w * h]; var nsr = new byte[w * h]; var nm = new byte[w * h];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int X = x + dx, Y = y + dy;
                    if (X < 0 || Y < 0 || X >= w || Y >= h) continue;
                    int a = Index(x, y), b = Y * w + X;
                    nf[b] = floor[a]; ns[b] = surf[a]; nfr[b] = floorRot[a]; nsr[b] = surfRot[a]; nm[b] = mask[a];
                }
            var ne = new List<Vector2Int>();
            foreach (var e in entrances)
            {
                var p = new Vector2Int(e.x + dx, e.y + dy);
                if (p.x >= 0 && p.y >= 0 && p.x < w && p.y < h) ne.Add(p);
            }
            width = w; height = h;
            floor = nf; surf = ns; floorRot = nfr; surfRot = nsr; mask = nm; entrances = ne;
        }

        public MapGrid Clone()
        {
            Ensure();
            var c = (MapGrid)MemberwiseClone();
            c.floor = (int[])floor.Clone();
            c.surf = (int[])surf.Clone();
            c.floorRot = (byte[])floorRot.Clone();
            c.surfRot = (byte[])surfRot.Clone();
            c.mask = (byte[])mask.Clone();
            c.entrances = new List<Vector2Int>(entrances);
            return c;
        }

        // ---------- поворот на 90 градусов (k = 0..3 против часовой) и отражение по X ----------
        public void SizeFor(int k, out int w, out int h)
        {
            if ((k & 1) == 0) { w = width; h = height; } else { w = height; h = width; }
        }

        // Из клетки повёрнутой заготовки (lx, ly) в клетку исходной (mx, my).
        public void ToMap(int k, bool mirror, int lx, int ly, out int mx, out int my)
        {
            switch (k & 3)
            {
                case 1: mx = ly; my = height - 1 - lx; break;
                case 2: mx = width - 1 - lx; my = height - 1 - ly; break;
                case 3: mx = width - 1 - ly; my = lx; break;
                default: mx = lx; my = ly; break;
            }
            if (mirror) mx = width - 1 - mx;
        }

        // Из клетки исходной заготовки (mx, my) в клетку повёрнутой (lx, ly).
        public void FromMap(int k, bool mirror, int mx, int my, out int lx, out int ly)
        {
            if (mirror) mx = width - 1 - mx;
            switch (k & 3)
            {
                case 1: lx = height - 1 - my; ly = mx; break;
                case 2: lx = width - 1 - mx; ly = height - 1 - my; break;
                case 3: lx = my; ly = width - 1 - mx; break;
                default: lx = mx; ly = my; break;
            }
        }

        // Проверка заготовки. who - подпись для сообщений.
        public void Validate(ElementSet es, string who, List<string> errors, List<string> warnings)
        {
            Ensure();
            int cells = 0;
            var bad = new HashSet<int>();
            for (int i = 0; i < Count; i++)
            {
                if (mask[i] == 0) continue;
                cells++;
                if (es == null) continue;
                if (floor[i] > 0)
                {
                    var m = es.Find(floor[i]);
                    if (m == null || m.layer != MatLayer.Substrate) bad.Add(floor[i]);
                }
                if (surf[i] > 0)
                {
                    var m = es.Find(surf[i]);
                    if (m == null || m.layer != MatLayer.Surface) bad.Add(surf[i]);
                }
            }
            if (cells == 0) errors.Add(who + ": заготовка пустая (нет клеток в маске)");
            foreach (int id in bad) errors.Add(who + ": материал #" + id + " не найден или не из своего слоя");
            if (entrances.Count == 0) warnings.Add(who + ": нет входов, проход к постройке не прокладывается");
            for (int k = 0; k < entrances.Count; k++)
            {
                var e = entrances[k];
                if (!In(e.x, e.y)) { errors.Add(who + ": вход " + (k + 1) + " вне заготовки"); continue; }
                int i = Index(e.x, e.y);
                if (mask[i] == 0) { errors.Add(who + ": вход " + (k + 1) + " вне маски"); continue; }
                if (surf[i] != 0) errors.Add(who + ": вход " + (k + 1) + " закрыт поверхностью");
                if (es != null && floor[i] > 0)
                {
                    var m = es.Find(floor[i]);
                    if (m != null && !m.walkable) errors.Add(who + ": вход " + (k + 1) + " на непроходимом полу");
                }
                bool edge = e.x == 0 || e.y == 0 || e.x == width - 1 || e.y == height - 1;
                if (!edge)
                {
                    // вход может быть и не на краю прямоугольника, но рядом должна быть клетка вне маски
                    bool outside = false;
                    for (int d = 0; d < 4 && !outside; d++)
                    {
                        int nx = e.x + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = e.y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (!In(nx, ny) || mask[Index(nx, ny)] == 0) outside = true;
                    }
                    if (!outside) warnings.Add(who + ": вход " + (k + 1) + " не на краю постройки");
                }
            }
        }
    }

    // Заготовка постройки (здание, руина, лагерь), нарисованная в редакторе карт.
    // Визуал рождается из материалов: в заготовке только id материалов и повороты узора.
    [CreateAssetMenu(fileName = "NewMap", menuName = "CellGame/MapData (заготовка постройки)")]
    public class MapData : ScriptableObject
    {
        [Tooltip("Набор материалов, из которого рисуется заготовка")]
        public ElementSet elements;
        public MapGrid grid = new MapGrid();
        [TextArea] public string note = "";
    }
}
