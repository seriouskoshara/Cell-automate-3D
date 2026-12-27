using System;
using System.Collections.Generic;

// Серийная фаза после записи потока. Номер узла — позиция в плоскости XZ
// с рамкой шириной в одну клетку. Память маршрутов общая для всех высот.
internal sealed class LiquidSurface
{
    const int Member = -1, Done = -2, Border = -3, Fed = -4;
    const float Eps = 1e-6f;
    readonly SimContext c;
    readonly VoxelWorld w;
    readonly int pitch;
    readonly int[] route, offsets, horizontal, vertical;
    readonly List<int>[] layers;
    readonly List<int> component = new List<int>();
    readonly List<int> queue = new List<int>();
    readonly List<int> path = new List<int>();
    readonly List<int> touched = new List<int>();
    int y, rotation, windowVersion;

    internal LiquidSurface(SimContext context)
    {
        c = context;
        w = c.w;
        pitch = w.sx + 2;
        offsets = new[] { 1, pitch, -1, -pitch };
        route = new int[pitch * (w.sz + 2)];
        // В адресе клетки биты Y не пересекаются с X/Z.
        horizontal = new int[route.Length];
        vertical = new int[w.sy];
        int origin = w.Idx(w.MinX,0,w.MinZ);
        for (int level = 0; level < w.sy; level++)
            vertical[level] = w.Idx(w.MinX,level,w.MinZ) - origin;
        RefreshAddresses();
        layers = new List<int>[w.sy];
        for (int x = 0; x < pitch; x++)
            route[x] = route[(w.sz + 1) * pitch + x] = Border;
        for (int z = 1; z <= w.sz; z++)
            route[z * pitch] = route[z * pitch + pitch - 1] = Border;
    }

    void RefreshAddresses()
    {
        windowVersion = w.WindowVersion;
        // При сдвиге окна заново вычисляем только первую строку и столбец.
        // Смещение строки одинаково для всех X, включая обёртку слотов.
        int origin = w.Idx(w.MinX, 0, w.MinZ);
        for (int x = 1; x <= w.sx; x++)
            horizontal[pitch+x] = w.Idx(w.MinX+x-1, 0, w.MinZ);
        for (int z = 1; z < w.sz; z++)
        {
            int offset = w.Idx(w.MinX, 0, w.MinZ+z) - origin;
            int row = (z+1)*pitch;
            for (int x = 1; x <= w.sx; x++)
                horizontal[row+x] = horizontal[pitch+x] + offset;
        }
    }

    internal void Seed(int i, bool changed)
    {
        w.Coords(i, out int x, out int level, out int z);
        if (windowVersion != w.WindowVersion) RefreshAddresses();
        int p = (z - w.MinZ + 1) * pitch + x - w.MinX + 1;
        (layers[level] ??= new List<int>()).Add(changed ? -p : p);
    }

    int Cell(int p) => horizontal[p] + vertical[y];

    bool Available(int i)
    {
        int ch = w.ChunkOf(i);
        return w.chunkLoaded[ch] && (w.chunkActive[ch] || w.chunkSleep[ch] || w.chunkReduced[ch]);
    }

    bool Open(int p) => y + 1 == w.sy || w.g[horizontal[p] + vertical[y + 1]] == 0;

    // Над полной клеткой может оставаться четверть, окружённая полосой
    // полных соседей. Давление передаётся по нижнему слою до свободного места.
    int Feed(int p, int i)
    {
        if (y + 1 >= w.sy || w.mass[i] < 1f - Eps) return -1;
        int top = horizontal[p] + vertical[y + 1];
        if (w.g[top] != w.g[i] || w.mass[top] < LiquidSystem.Unit - Eps || !Available(top)) return -1;
        return w.CanMix(i, top) ? top : -1;
    }

    bool Drop(int p, byte m)
    {
        if (y == 0) return false;
        int below = horizontal[p] + vertical[y - 1];
        return Available(below) && (w.g[below] == 0 ||
            (w.g[below] == m && w.mass[below] <= 1f - LiquidSystem.Unit + Eps));
    }

    internal void Balance(int step)
    {
        rotation = step & 3;
        for (y = 0; y < layers.Length; y++)
        {
            var seeds = layers[y];
            if (seeds == null || seeds.Count == 0) continue;
            // Не проводим повторный поток через клетки, поменявшие объём
            // на локальном шаге. Они вернутся в поиск на следующем шаге.
            foreach (int p in seeds)
                if (p < 0) { route[-p] = Done; touched.Add(-p); }
            foreach (int p in seeds)
            {
                if (p < 0 || route[p] != 0 || !Open(p)) continue;
                int i = Cell(p);
                byte m = w.g[i];
                if (!c.ops.IsLiquid(m) || c.reg.visc[m] >= 1f || LiquidSystem.Units(w.mass[i]) == 0) continue;
                BalancePool(p, m);
            }
            foreach (int p in touched) route[p] = 0;
            touched.Clear();
            seeds.Clear();
        }
    }

    void BalancePool(int seed, byte m)
    {
        component.Clear();
        queue.Clear();
        int lowest = int.MaxValue, highest = 0;
        route[seed] = Member;
        component.Add(seed);
        // Сначала ищем самый низкий доступный уровень. Слив ниже пола
        // имеет приоритет перед сухой клеткой и любым мокрым приёмником.
        for (int head = 0; head < component.Count; head++)
        {
            int p = component[head];
            int i = Cell(p);
            // До начала переноса содержимое не меняется. При добавлении
            // в компонент уже проверили, доступна ли вода сверху.
            int level = route[p] == Fed ? 5 : LiquidSystem.Units(w.mass[i]);
            route[p] = Member;
            highest = Math.Max(highest, level);
            if (level < 4) Offer(p, level, ref lowest);
            for (int k = 0; k < 4; k++)
            {
                int q = p + offsets[(rotation + k) & 3];
                if (route[q] != 0) continue;
                int j = Cell(q);
                if (!Available(j)) continue;
                if (w.g[j] == 0)
                {
                    Offer(q, Drop(q, m) ? -1 : 0, ref lowest);
                    continue;
                }
                if (w.g[j] != m || LiquidSystem.Units(w.mass[j]) == 0) continue;
                bool open = Open(q);
                if ((!open && Feed(q, j) < 0) || !w.CanMix(i, j)) continue;
                route[q] = open ? Member : Fed;
                component.Add(q);
            }
        }
        touched.AddRange(component);
        if (queue.Count != 0 && highest - lowest >= 2)
            RouteExcess(m, lowest);
        foreach (int p in component) route[p] = Done;
    }

    void Offer(int p, int level, ref int lowest)
    {
        if (level > lowest) return;
        if (level < lowest) { queue.Clear(); lowest = level; }
        queue.Add(p);
    }

    void RouteExcess(byte m, int lowest)
    {
        // BFS сразу от всех минимумов. Маршрут ведёт к ближайшему из них.
        int roots = queue.Count;
        for (int k = 0; k < roots; k++)
        {
            int p = queue[k];
            if (route[p] == 0) touched.Add(p);
            route[p] = p;
        }
        int rate = c.reg.flow == null ? 8 : Math.Max(1, Math.Min(8, c.reg.flow[m]));
        int budget = Math.Max(1, (component.Count * rate + 7) / 8);
        // На каждые 12 слоёв поиска разрешаем 5 диагональных шагов.
        // 5/12 близко к sqrt(2)-1: фронт по диагонали проходит то же расстояние.
        int nextLayer = roots, phase = rotation * 3;
        for (int head = 0; head < queue.Count && budget > 0; head++)
        {
            if (head == nextLayer)
            {
                nextLayer = queue.Count;
                phase = (phase + 5) % 12;
            }
            int p = queue[head];
            if (route[p] == Done) continue;
            for (int k = 0; k < (phase < 5 ? 8 : 4); k++)
            {
                int q = p + offsets[(rotation + k) & 3];
                if (k >= 4)
                {
                    int side = p + offsets[(rotation + k + 1) & 3];
                    // Оба ортогональных прохода должны быть открыты.
                    if (!Passable(q, m) || !Passable(side, m)) continue;
                    q += side - p;
                }
                if (route[q] != Member) continue;
                int i = Cell(q), j = Cell(p);
                if (!w.CanMix(j, i)) continue;
                route[q] = p;
                int top = Feed(q, i);
                int level = top >= 0 ? 5 : LiquidSystem.Units(w.mass[i]);
                if (level >= lowest + 2 &&
                    (lowest >= 0 || w.mass[i] >= 2 * LiquidSystem.Unit - Eps || route[p] == p))
                {
                    if (Relay(q, i, top)) { budget--; break; }
                }
                else queue.Add(q);
            }
        }
    }

    bool Passable(int p, byte m)
    {
        if (route[p] == Border) return false;
        int i = Cell(p);
        return Available(i) && (w.g[i] == 0 || w.g[i] == m);
    }

    bool Relay(int p, int source, int top)
    {
        path.Clear();
        while (true)
        {
            if (route[p] == Done) return false;
            path.Add(p);
            if (route[p] == p) break;
            p = route[p];
        }
        // Сначала освобождаем место у приёмника. Рёбра передают исходную
        // смесь и состояние своего донора. Пути одного шага не пересекаются.
        for (int k = path.Count - 1; k > 0; k--)
            c.ops.RelayQuarter(Cell(path[k - 1]), Cell(path[k]));
        if (top >= 0) c.ops.RelayQuarter(top, source);
        foreach (int node in path) route[node] = Done;
        return true;
    }
}
