using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Детерминированный генератор случайных чисел (SplitMix64). Поток задаётся seed и ключами,
    // поэтому разные шаги генерации не влияют друг на друга и не зависят от System.Random.
    public struct GenRng
    {
        ulong s;

        public GenRng(int seed, int a, int b)
        {
            unchecked
            {
                s = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL;
                s ^= ((ulong)(uint)a + 0x632BE59BD9B4E019UL) * 0xBF58476D1CE4E5B9UL;
                s ^= ((ulong)(uint)b + 0x8CB92BA72F3D8DD7UL) * 0x94D049BB133111EBUL;
                Next(); Next();
            }
        }

        public ulong Next()
        {
            unchecked
            {
                s += 0x9E3779B97F4A7C15UL;
                ulong z = s;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }

        public int Range(int n) { return n <= 1 ? 0 : (int)(Next() % (ulong)n); }
        public double Value() { return (Next() >> 11) * (1.0 / 9007199254740992.0); }
    }

    // Схема мира: кольца, секторы, клетки схемы и рёбра между ними.
    // Клетка схемы это будущая комната или пространство, открытое ребро это вход или выход.
    // Индекс кольца растёт от центра к краю (кольцо 0 у центра), в настройках список идёт снаружи внутрь.
    public class WorldScheme
    {
        public const float TWO_PI = 6.2831853f;

        public WorldGenSet G;
        public int seed;
        public int L, X, Y;
        public int[] C, per, ratio, off;
        public float[] rb;
        public bool[] isSafe;
        public int[] zoneOfRing;            // -1 для сейв-колец
        public int[] zoneOut, zoneIn;       // внешнее и внутреннее кольцо зоны, зона 0 самая внешняя
        public int[] perm;                  // перестановка секторов, первые Y это порядок биомов на пути
        public int[] gateOfZone;            // клетка внешнего сейв-кольца, через которую вход в зону
        public RingDef[] ring;              // настройки кольца по индексу от центра
        public bool[][] linkCw, linkIn, onPath;
        public int startCell, centerGate;
        public float[] sectorHp;            // прочность материала стен сектора

        public readonly List<string> warnings = new List<string>();

        // ----- проверка -----
        public int pathLen = -1;
        public readonly List<int> pathBiomes = new List<int>();
        public bool pathOk;
        public int breakCells = -1, breakWalls;
        public float breakHp;

        public int TotalCells { get { return off[L]; } }
        public float OuterRadius { get { return rb[L]; } }

        public static WorldScheme Build(WorldGenSet g, int seed)
        {
            var s = new WorldScheme();
            s.G = g;
            s.seed = seed;
            s.Construct();
            s.Solve();
            return s;
        }

        // =====================================================================
        //  ПОСТРОЕНИЕ
        // =====================================================================
        void Construct()
        {
            X = G.sectors.Count;
            L = G.rings.Count;
            ring = new RingDef[L];
            isSafe = new bool[L];
            for (int i = 0; i < L; i++)
            {
                ring[i] = G.rings[L - 1 - i];
                isSafe[i] = ring[i].role == RingRole.Safe;
            }

            // зоны: группы подряд идущих колец лабиринта, считаем снаружи внутрь
            zoneOfRing = new int[L];
            var outs = new List<int>(); var ins = new List<int>();
            for (int i = L - 1; i >= 0; i--)
            {
                zoneOfRing[i] = -1;
                if (isSafe[i]) continue;
                if (i == L - 1 || isSafe[i + 1]) { outs.Add(i); ins.Add(i); }
                ins[ins.Count - 1] = i;
                zoneOfRing[i] = outs.Count - 1;
            }
            Y = outs.Count;
            zoneOut = outs.ToArray();
            zoneIn = ins.ToArray();
            gateOfZone = new int[Y];

            // радиусы накопительно: rb[i+1] = rb[i] + ширина кольца
            rb = new float[L + 1];
            rb[0] = G.centerRadius;
            for (int i = 0; i < L; i++) rb[i + 1] = rb[i] + ring[i].width;

            // клеток на кольцо: ступени x2, чтобы клетки оставались примерно квадратными
            C = new int[L]; per = new int[L]; ratio = new int[L]; off = new int[L + 1];
            int pp = 1;
            for (int i = 0; i < L; i++)
            {
                float maxArc = ring[i].width * Mathf.Max(1f, G.arcFactor);
                while (TWO_PI * rb[i + 1] / (X * pp) > maxArc && pp < (1 << 20)) pp *= 2;
                per[i] = pp; C[i] = X * pp;
                ratio[i] = i > 0 ? C[i] / C[i - 1] : 1;
                off[i + 1] = off[i] + C[i];
            }

            linkCw = new bool[L][]; linkIn = new bool[L][]; onPath = new bool[L][];
            var vis = new bool[L][];
            for (int i = 0; i < L; i++)
            {
                linkCw[i] = new bool[C[i]]; linkIn[i] = new bool[C[i]];
                onPath[i] = new bool[C[i]]; vis[i] = new bool[C[i]];
                if (isSafe[i]) for (int j = 0; j < C[i]; j++) linkCw[i][j] = true;   // сейв-кольцо: сплошной коридор
            }

            // прочность стен секторов (для оценки цены пробития)
            sectorHp = new float[X];
            for (int s = 0; s < X; s++)
            {
                var m = G.elements != null ? G.elements.Find(G.sectors[s].wallId) : null;
                sectorHp[s] = m != null ? Mathf.Max(0, m.hp) : 1f;
            }

            // порядок биомов на основном пути: перестановка X секторов, используются первые Y
            perm = new int[X];
            for (int i = 0; i < X; i++) perm[i] = i;
            var pr = new GenRng(seed, 1, 0);
            for (int i = X - 1; i > 0; i--) { int j = pr.Range(i + 1); int t = perm[i]; perm[i] = perm[j]; perm[j] = t; }

            for (int t = 0; t < Y; t++)
                for (int s = 0; s < X; s++)
                {
                    var rng = new GenRng(seed, 2, t * 4096 + s);
                    CarveWedge(t, s, vis, ref rng);
                    if (perm[t] == s) MainGates(t, s, ref rng);
                    else PocketGate(t, s, ref rng);
                }

            var gr = new GenRng(seed, 3, 0);
            startCell = gr.Range(C[L - 1]);
            centerGate = gr.Range(C[0]);

            // предупреждения по геометрии: дуга клетки у внутреннего края кольца против толщины стен
            for (int i = 0; i < L; i++)
            {
                if (isSafe[i]) continue;
                float arc = TWO_PI * rb[i] / C[i];
                float need = ring[i].thickWall + 2f * ring[i].thickAmplitude + G.minPassage;
                if (arc < need)
                    warnings.Add("Кольцо \"" + ring[i].name + "\": дуга клетки у внутреннего края " + Mathf.RoundToInt(arc) +
                                 " клеток, меньше толстой стены с проходом (" + Mathf.CeilToInt(need) + ")");
            }
        }

        // ---------- соседство ----------
        public void Nbrs(int r, int i, List<(int r, int i)> o)
        {
            o.Clear();
            int c = C[r];
            o.Add((r, (i + 1) % c)); o.Add((r, (i - 1 + c) % c));
            if (r > 0) o.Add((r - 1, i / ratio[r]));
            if (r < L - 1) { int q = ratio[r + 1]; for (int k = 0; k < q; k++) o.Add((r + 1, i * q + k)); }
        }

        bool dummy;
        ref bool EdgeRef(int r1, int i1, int r2, int i2)
        {
            if (r1 == r2)
            {
                int c = C[r1];
                if ((i1 + 1) % c == i2) return ref linkCw[r1][i1];
                if ((i2 + 1) % c == i1) return ref linkCw[r1][i2];
            }
            else if (r2 == r1 + 1) return ref linkIn[r2][i2];
            else if (r1 == r2 + 1) return ref linkIn[r1][i1];
            dummy = false; return ref dummy;
        }

        public bool Linked(int r1, int i1, int r2, int i2) { return EdgeRef(r1, i1, r2, i2); }
        void Open(int r1, int i1, int r2, int i2) { EdgeRef(r1, i1, r2, i2) = true; }

        public int SectorOf(int r, int i) { return i / per[r]; }

        bool InWedge(int r, int i, int lo, int hi, int s)
        {
            return r >= lo && r <= hi && i >= s * per[r] && i < (s + 1) * per[r];
        }

        // ---------- лабиринт в секторе зоны ----------
        readonly List<(int r, int i)> nb = new List<(int r, int i)>();

        void CarveWedge(int t, int s, bool[][] vis, ref GenRng rng)
        {
            int lo = zoneIn[t], hi = zoneOut[t];
            int sr = lo + rng.Range(hi - lo + 1);
            int si = s * per[sr] + rng.Range(per[sr]);
            var stack = new List<(int r, int i)>();
            var cand = new List<(int r, int i)>();
            vis[sr][si] = true; stack.Add((sr, si));
            while (stack.Count > 0)
            {
                var cur = stack[stack.Count - 1];
                Nbrs(cur.r, cur.i, nb);
                cand.Clear();
                foreach (var n in nb)
                    if (InWedge(n.r, n.i, lo, hi, s) && !vis[n.r][n.i]) cand.Add(n);
                if (cand.Count == 0) { stack.RemoveAt(stack.Count - 1); continue; }
                var pick = cand[rng.Range(cand.Count)];
                Open(cur.r, cur.i, pick.r, pick.i);
                vis[pick.r][pick.i] = true;
                stack.Add(pick);
            }

            // насыщенность: убираем часть внутренних стен идеального лабиринта.
            // Для дуговой стены между кольцами берётся среднее насыщенности двух колец.
            for (int r = lo; r <= hi; r++)
                for (int i = s * per[r]; i < (s + 1) * per[r]; i++)
                {
                    int c = C[r];
                    int ni = (i + 1) % c;
                    if (InWedge(r, ni, lo, hi, s) && !linkCw[r][i] &&
                        rng.Value() < G.saturationRules.OpenChance(ring[r].saturation))
                        linkCw[r][i] = true;
                    if (r > lo && !linkIn[r][i])
                    {
                        float sat = 0.5f * (ring[r].saturation + ring[r - 1].saturation);
                        if (rng.Value() < G.saturationRules.OpenChance(sat)) linkIn[r][i] = true;
                    }
                }
        }

        // Сектор основного пути: вход с внешнего сейв-кольца, выход в самой далёкой клетке (BFS) на внутреннее.
        void MainGates(int t, int s, ref GenRng rng)
        {
            int lo = zoneIn[t], hi = zoneOut[t];
            int ec = s * per[hi] + rng.Range(per[hi]);
            var dist = new Dictionary<int, int>();
            var q = new Queue<(int r, int i)>();
            dist[Flat(hi, ec)] = 0; q.Enqueue((hi, ec));
            var tmp = new List<(int r, int i)>();
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                int dc = dist[Flat(cur.r, cur.i)];
                Nbrs(cur.r, cur.i, tmp);
                foreach (var n in tmp)
                {
                    if (!InWedge(n.r, n.i, lo, hi, s) || dist.ContainsKey(Flat(n.r, n.i))) continue;
                    if (!Linked(cur.r, cur.i, n.r, n.i)) continue;
                    dist[Flat(n.r, n.i)] = dc + 1;
                    q.Enqueue(n);
                }
            }
            int best = -1, bi = s * per[lo];
            for (int i = s * per[lo]; i < (s + 1) * per[lo]; i++)
            {
                int d;
                if (dist.TryGetValue(Flat(lo, i), out d) && d > best) { best = d; bi = i; }
            }
            int qn = ratio[hi + 1];
            int j = ec * qn + rng.Range(qn);
            linkIn[hi + 1][j] = true;     // вход с внешнего сейв-кольца
            gateOfZone[t] = j;
            linkIn[lo][bi] = true;        // выход на внутреннее сейв-кольцо
        }

        // Побочный сектор зоны: один вход с одной стороны, карман.
        void PocketGate(int t, int s, ref GenRng rng)
        {
            int lo = zoneIn[t], hi = zoneOut[t];
            if (rng.Range(2) == 0)
            {
                int c = s * per[hi] + rng.Range(per[hi]);
                int qn = ratio[hi + 1];
                linkIn[hi + 1][c * qn + rng.Range(qn)] = true;
            }
            else
            {
                int c = s * per[lo] + rng.Range(per[lo]);
                linkIn[lo][c] = true;
            }
        }

        // =====================================================================
        //  ВИДЫ СТЕН И ТОЛЩИНЫ
        // =====================================================================
        // Дуговая граница b лежит между кольцами b-1 и b (b = 0 граница центра, b = L внешняя граница).
        public WallKind ArcKind(int b)
        {
            if (b <= 0 || b >= L) return WallKind.ArcOuter;
            if (isSafe[b] || isSafe[b - 1]) return WallKind.ArcZoneBorder;
            return WallKind.ArcInZone;
        }

        // Радиальная стена кольца r между клетками i и i+1.
        public WallKind RadialKind(int r, int i)
        {
            return ((i + 1) % per[r]) == 0 ? WallKind.RadialSectorBorder : WallKind.RadialInSector;
        }

        // Половина базовой толщины стены вида k со стороны кольца r.
        public float BaseHalf(int r, WallKind k) { return ring[r].Thickness(G.wallRules.Get(k)) * 0.5f; }
        public float Amp(int r, WallKind k) { return ring[r].Amplitude(G.wallRules.Get(k)); }

        // Цена пробития ребра в HP: ширина пролома x сумма (половина толщины x прочность материала) двух сторон.
        float BreakHp(int r1, int i1, int r2, int i2)
        {
            float hole = Mathf.Max(1, G.holeWidth);
            if (r1 == r2)
            {
                int a = ((i1 + 1) % C[r1] == i2) ? i1 : i2;
                int b = (a + 1) % C[r1];
                var k = RadialKind(r1, a);
                float h = BaseHalf(r1, k);
                return hole * h * (sectorHp[SectorOf(r1, a)] + sectorHp[SectorOf(r1, b)]);
            }
            int ro = r1 > r2 ? r1 : r2, io = r1 > r2 ? i1 : i2;
            var ka = ArcKind(ro);
            float hp = sectorHp[SectorOf(ro, io)];
            return hole * hp * (BaseHalf(ro - 1, ka) + BaseHalf(ro, ka));
        }

        float BoundaryHp(int r, int i)
        {
            var k = WallKind.ArcOuter;
            return Mathf.Max(1, G.holeWidth) * 2f * BaseHalf(r, k) * sectorHp[SectorOf(r, i)];
        }

        // =====================================================================
        //  ПРОВЕРКА: основной путь без пробития и цена пути с пробитием
        // =====================================================================
        public int Flat(int r, int i) { return off[r] + i; }

        void Solve()
        {
            BfsMainPath();
            DijkstraWithBreaking();
        }

        void BfsMainPath()
        {
            int total = off[L];
            var dist = new int[total]; var prev = new int[total];
            for (int k = 0; k < total; k++) dist[k] = -1;
            var q = new Queue<(int r, int i)>();
            int st = Flat(L - 1, startCell);
            dist[st] = 0; prev[st] = -1; q.Enqueue((L - 1, startCell));
            var tmp = new List<(int r, int i)>();
            pathLen = -1;
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                int fc = Flat(cur.r, cur.i);
                if (cur.r == 0 && cur.i == centerGate)
                {
                    pathLen = dist[fc] + 1;
                    var seq = new List<int>();
                    for (int f = fc; f >= 0; f = prev[f]) seq.Add(f);
                    seq.Reverse();
                    pathBiomes.Clear();
                    foreach (int f in seq)
                    {
                        int r = RingOfFlat(f), i = f - off[r];
                        onPath[r][i] = true;
                        if (isSafe[r]) continue;
                        int w = SectorOf(r, i);
                        if (pathBiomes.Count == 0 || pathBiomes[pathBiomes.Count - 1] != w) pathBiomes.Add(w);
                    }
                    break;
                }
                Nbrs(cur.r, cur.i, tmp);
                foreach (var n in tmp)
                {
                    int f = Flat(n.r, n.i);
                    if (dist[f] >= 0 || !Linked(cur.r, cur.i, n.r, n.i)) continue;
                    dist[f] = dist[fc] + 1; prev[f] = fc;
                    q.Enqueue(n);
                }
            }
            pathOk = pathLen > 0 && pathBiomes.Count == Y;
            if (pathOk) for (int t = 0; t < Y; t++) if (pathBiomes[t] != perm[t]) pathOk = false;
        }

        public int RingOfFlat(int f)
        {
            int lo = 0, hi = L;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (off[m] <= f) lo = m; else hi = m; }
            return lo;
        }

        // Кратчайший путь от поля до центра, где пробитие стены стоит её HP / hpPerSchemeCell клеток хода.
        void DijkstraWithBreaking()
        {
            int total = off[L];
            int FIELD = total, CENTER = total + 1, nn = total + 2;
            var cost = new float[nn]; var walls = new int[nn]; var cells = new int[nn]; var hp = new float[nn];
            var done = new bool[nn];
            for (int k = 0; k < nn; k++) cost[k] = float.MaxValue;
            var heap = new MinHeap();
            cost[FIELD] = 0; heap.Push(0, FIELD);
            float inv = 1f / Mathf.Max(0.0001f, G.hpPerSchemeCell);
            var tmp = new List<(int r, int i)>();

            while (heap.Count > 0)
            {
                float cc; int u;
                heap.Pop(out cc, out u);
                if (done[u]) continue;
                done[u] = true;
                if (u == CENTER) break;

                if (u == FIELD)
                {
                    for (int i = 0; i < C[L - 1]; i++)
                    {
                        bool open = i == startCell;
                        float h = open ? 0f : BoundaryHp(L - 1, i);
                        Relax(Flat(L - 1, i), u, 1f + h * inv, open, h, 1, cost, walls, cells, hp, heap);
                    }
                    continue;
                }
                int r = RingOfFlat(u), ii = u - off[r];
                if (r == 0)
                {
                    bool open = ii == centerGate;
                    float h = open ? 0f : BoundaryHp(0, ii);
                    Relax(CENTER, u, h * inv, open, h, 0, cost, walls, cells, hp, heap);
                }
                Nbrs(r, ii, tmp);
                foreach (var n in tmp)
                {
                    int f = Flat(n.r, n.i);
                    if (done[f]) continue;
                    bool open = Linked(r, ii, n.r, n.i);
                    float h = open ? 0f : BreakHp(r, ii, n.r, n.i);
                    Relax(f, u, 1f + h * inv, open, h, 1, cost, walls, cells, hp, heap);
                }
            }
            if (cost[CENTER] < float.MaxValue)
            {
                breakCells = cells[CENTER]; breakWalls = walls[CENTER]; breakHp = hp[CENTER];
            }
        }

        static void Relax(int v, int u, float w, bool open, float h, int addCell, float[] cost, int[] walls, int[] cells, float[] hp, MinHeap heap)
        {
            float nc = cost[u] + w;
            if (nc >= cost[v]) return;
            cost[v] = nc;
            walls[v] = walls[u] + (open ? 0 : 1);
            hp[v] = hp[u] + h;
            cells[v] = cells[u] + addCell;
            heap.Push(nc, v);
        }

        class MinHeap
        {
            readonly List<float> k = new List<float>();
            readonly List<int> v = new List<int>();
            public int Count { get { return k.Count; } }
            public void Push(float key, int val)
            {
                k.Add(key); v.Add(val);
                int i = k.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (k[p] <= k[i]) break;
                    Swap(i, p); i = p;
                }
            }
            public void Pop(out float key, out int val)
            {
                key = k[0]; val = v[0];
                int last = k.Count - 1;
                k[0] = k[last]; v[0] = v[last];
                k.RemoveAt(last); v.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < k.Count && k[l] < k[m]) m = l;
                    if (r < k.Count && k[r] < k[m]) m = r;
                    if (m == i) break;
                    Swap(i, m); i = m;
                }
            }
            void Swap(int a, int b)
            {
                float tk = k[a]; k[a] = k[b]; k[b] = tk;
                int tv = v[a]; v[a] = v[b]; v[b] = tv;
            }
        }
    }
}
