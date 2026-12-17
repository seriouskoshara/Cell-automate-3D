using System.Collections.Generic;
using UnityEngine;

// Кольцевой лабиринт: сектора = биомы, кольца = сложность, между зонами - сейв-кольца.
// Всё рисуется попиксельно в одну текстуру. Скрипт самодостаточный: повесить на пустой объект.
[RequireComponent(typeof(SpriteRenderer))]
public class RingMaze : MonoBehaviour
{
    [Header("Структура")]
    public int sectors = 6;              // число секторов = число биомов
    public int ringsPerTier = 3;         // сколько колец лабиринта в одной зоне (между сейв-кольцами)
    public int seed = 12345;
    public bool randomSeedOnStart = true;

    [Header("Размеры (пиксели)")]
    public int centerRadius = 64;        // радиус центральной арены (цель)
    public int ringStep = 24;            // толщина кольца лабиринта
    public int safeStep = 36;            // толщина сейв-кольца
    public int wallThickness = 4;
    public int fieldMargin = 90;         // поле вокруг круга (стартовая зона)

    [Header("Лабиринт")]
    [Range(0f, 0.3f)] public float loopChance = 0.04f;          // доп. проходы (петли)
    [Range(0f, 0.3f)] public float weakWallChance = 0.06f;      // доля слабых (пробиваемых) стен внутри сектора
    [Range(0f, 0.3f)] public float weakShortcutChance = 0.03f;  // доля слабых стен между секторами и зонами

    [Header("Метки")]
    public float enemiesOuter = 0.10f;   // врагов на клетку у внешнего края
    public float enemiesInner = 1.20f;   // врагов на клетку у центра
    [Range(0f, 1f)] public float lootChance = 0.6f;

    const float TWO_PI = 6.2831853f;

    // ----- структура мира -----
    int N, K, L;
    int[] C, per, ratio, off;
    float[] rb;
    bool[] isSafe;
    int[] safeRing, tierOut, tierIn, perm, gateOfTier;
    bool[][] linkCw, linkIn, weakCw, weakIn, onPath, vis;
    int startCell, centerGate;
    System.Random rng;
    Color32[] biomeCol;

    // ----- результаты -----
    struct Mark { public float x, y; public Color32 col; public int size; }
    List<Mark> marks = new List<Mark>();
    int pathLen, pathLenBreak;
    List<int> pathBiomes = new List<int>();
    bool pathOk;

    // ----- отображение -----
    int S; float half;
    Color32[] pix;
    Texture2D tex; Sprite spr; SpriteRenderer sr; Camera cam;
    bool showPath = false, showMarks = true;
    GUIStyle hud, hudShadow;

    void Start()
    {
        sr = GetComponent<SpriteRenderer>();
        cam = Camera.main;
        if (cam == null) { var go = new GameObject("Main Camera"); cam = go.AddComponent<Camera>(); go.tag = "MainCamera"; }
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.07f, 0.08f);
        if (randomSeedOnStart) seed = System.Environment.TickCount & 0x7fffffff;
        Generate();
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.R)) { seed = System.Environment.TickCount & 0x7fffffff; Generate(); }
        if (Input.GetKeyDown(KeyCode.P)) { showPath = !showPath; Render(); Upload(); }
        if (Input.GetKeyDown(KeyCode.M)) { showMarks = !showMarks; Render(); Upload(); }
        if (Input.GetKeyDown(KeyCode.F)) { FitCamera(); }

        float scroll = Input.GetAxis("Mouse ScrollWheel");
        if (Mathf.Abs(scroll) > 0.0001f)
            cam.orthographicSize = Mathf.Clamp(cam.orthographicSize * (1f - scroll * 1.5f), 30f, S * 0.6f);

        Vector3 p = cam.transform.position;
        float sp = cam.orthographicSize * 0.9f * Time.deltaTime;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) p.y += sp;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) p.y -= sp;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) p.x -= sp;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) p.x += sp;
        if (Input.GetMouseButton(1))
        {
            float k = 2f * cam.orthographicSize / Screen.height;
            p.x -= Input.GetAxis("Mouse X") * k * 12f;
            p.y -= Input.GetAxis("Mouse Y") * k * 12f;
        }
        cam.transform.position = p;
    }

    void FitCamera()
    {
        cam.orthographicSize = S * 0.5f;
        cam.transform.position = new Vector3(0, 0, -10);
    }

    // =====================================================================
    //  ГЕНЕРАЦИЯ
    // =====================================================================
    void Generate()
    {
        Build(seed);
        Solve();
        PlaceMarks();
        Render();
        Upload();
        FitCamera();
    }

    void Build(int sd)
    {
        rng = new System.Random(sd);
        N = Mathf.Max(2, sectors);
        K = Mathf.Max(1, ringsPerTier);
        L = N * K + N + 1;                       // N зон по K колец + (N+1) сейв-колец
        isSafe = new bool[L];
        safeRing = new int[N + 1];
        tierOut = new int[N];
        tierIn = new int[N];
        gateOfTier = new int[N];
        // индекс кольца растёт от центра к краю. Порядок снаружи внутрь: сейв, зона, сейв, зона, ..., сейв
        for (int s = 0; s <= N; s++) { safeRing[s] = L - 1 - s * (K + 1); isSafe[safeRing[s]] = true; }
        for (int t = 0; t < N; t++) { tierOut[t] = safeRing[t] - 1; tierIn[t] = safeRing[t] - K; }

        rb = new float[L + 1];
        rb[0] = centerRadius;
        for (int i = 0; i < L; i++) rb[i + 1] = rb[i] + (isSafe[i] ? safeStep : ringStep);

        // число клеток: растёт ступенями x2, чтобы клетки оставались примерно квадратными
        C = new int[L]; per = new int[L]; ratio = new int[L]; off = new int[L + 1];
        float maxArc = ringStep * 1.4f;
        int pp = 1;
        for (int i = 0; i < L; i++)
        {
            while (TWO_PI * rb[i + 1] / (N * pp) > maxArc) pp *= 2;
            per[i] = pp; C[i] = N * pp;
            ratio[i] = i > 0 ? C[i] / C[i - 1] : 1;
            off[i + 1] = off[i] + C[i];
        }

        linkCw = new bool[L][]; linkIn = new bool[L][]; weakCw = new bool[L][]; weakIn = new bool[L][];
        onPath = new bool[L][]; vis = new bool[L][];
        for (int i = 0; i < L; i++)
        {
            linkCw[i] = new bool[C[i]]; linkIn[i] = new bool[C[i]];
            weakCw[i] = new bool[C[i]]; weakIn[i] = new bool[C[i]];
            onPath[i] = new bool[C[i]]; vis[i] = new bool[C[i]];
            if (isSafe[i]) for (int j = 0; j < C[i]; j++) linkCw[i][j] = true;   // сейв-кольцо - сплошной коридор
        }

        // цвета биомов
        biomeCol = new Color32[N];
        for (int s = 0; s < N; s++)
        {
            Color c = Color.HSVToRGB((float)s / N, 0.55f, 0.78f);
            biomeCol[s] = new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), 255);
        }

        // случайный порядок биомов на пути к центру
        perm = new int[N];
        for (int i = 0; i < N; i++) perm[i] = i;
        for (int i = N - 1; i > 0; i--) { int j = rng.Next(i + 1); int tmp = perm[i]; perm[i] = perm[j]; perm[j] = tmp; }

        // лабиринт в каждой паре (зона, сектор)
        for (int t = 0; t < N; t++)
            for (int s = 0; s < N; s++)
            {
                CarveWedge(t, s);
                if (perm[t] == s) MainGates(t, s);
                else PocketGate(t, s);
            }

        startCell = rng.Next(C[L - 1]);
        centerGate = rng.Next(C[0]);
        linkIn[0][centerGate] = true;   // проход из внутреннего сейв-кольца в центр

        MakeWeakWalls();
    }

    // ---------- соседство и рёбра ----------
    readonly List<(int r, int i)> nb = new List<(int r, int i)>();
    void Nbrs(int r, int i, List<(int r, int i)> o)
    {
        o.Clear();
        int c = C[r];
        o.Add((r, (i + 1) % c)); o.Add((r, (i - 1 + c) % c));
        if (r > 0) o.Add((r - 1, i / ratio[r]));
        if (r < L - 1) { int q = ratio[r + 1]; for (int k = 0; k < q; k++) o.Add((r + 1, i * q + k)); }
    }

    bool dummy;
    ref bool EdgeRef(bool[][] cw, bool[][] inn, int r1, int i1, int r2, int i2)
    {
        if (r1 == r2)
        {
            int c = C[r1];
            if ((i1 + 1) % c == i2) return ref cw[r1][i1];
            if ((i2 + 1) % c == i1) return ref cw[r1][i2];
        }
        else if (r2 == r1 + 1) return ref inn[r2][i2];
        else if (r1 == r2 + 1) return ref inn[r1][i1];
        dummy = false; return ref dummy;
    }
    bool Linked(int r1, int i1, int r2, int i2) { return EdgeRef(linkCw, linkIn, r1, i1, r2, i2); }
    bool Weak(int r1, int i1, int r2, int i2) { return EdgeRef(weakCw, weakIn, r1, i1, r2, i2); }
    void Open(int r1, int i1, int r2, int i2) { EdgeRef(linkCw, linkIn, r1, i1, r2, i2) = true; }

    bool InWedge(int r, int i, int lo, int hi, int s)
    {
        return r >= lo && r <= hi && i >= s * per[r] && i < (s + 1) * per[r];
    }

    // ---------- идеальный лабиринт внутри сектора зоны ----------
    void CarveWedge(int t, int s)
    {
        int lo = tierIn[t], hi = tierOut[t];
        int sr = lo + rng.Next(K);
        int si = s * per[sr] + rng.Next(per[sr]);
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
            var pick = cand[rng.Next(cand.Count)];
            Open(cur.r, cur.i, pick.r, pick.i);
            vis[pick.r][pick.i] = true;
            stack.Add(pick);
        }
        // петли
        for (int r = lo; r <= hi; r++)
            for (int i = s * per[r]; i < (s + 1) * per[r]; i++)
            {
                Nbrs(r, i, nb);
                foreach (var n in nb)
                    if (InWedge(n.r, n.i, lo, hi, s) && !Linked(r, i, n.r, n.i) && rng.NextDouble() < loopChance * 0.5)
                        Open(r, i, n.r, n.i);
            }
    }

    // сектор лежит на основном пути: вход с внешнего сейв-кольца, выход - в самой далёкой клетке на внутреннее
    void MainGates(int t, int s)
    {
        int lo = tierIn[t], hi = tierOut[t];
        int ec = s * per[hi] + rng.Next(per[hi]);
        // BFS внутри сектора
        var dist = new int[L][];
        for (int r = 0; r < L; r++) { dist[r] = new int[C[r]]; for (int i = 0; i < C[r]; i++) dist[r][i] = -1; }
        var q = new Queue<(int r, int i)>();
        dist[hi][ec] = 0; q.Enqueue((hi, ec));
        var tmp = new List<(int r, int i)>();
        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            Nbrs(cur.r, cur.i, tmp);
            foreach (var n in tmp)
                if (InWedge(n.r, n.i, lo, hi, s) && dist[n.r][n.i] < 0 && Linked(cur.r, cur.i, n.r, n.i))
                { dist[n.r][n.i] = dist[cur.r][cur.i] + 1; q.Enqueue(n); }
        }
        int best = -1, bi = 0;
        for (int i = s * per[lo]; i < (s + 1) * per[lo]; i++)
            if (dist[lo][i] > best) { best = dist[lo][i]; bi = i; }
        int qn = ratio[hi + 1];
        int j = ec * qn + rng.Next(qn);
        linkIn[hi + 1][j] = true;        // вход с внешнего сейв-кольца
        gateOfTier[t] = j;
        linkIn[lo][bi] = true;           // выход на внутреннее сейв-кольцо
    }

    // побочный сектор: один вход с одной стороны - тупиковый "карман"
    void PocketGate(int t, int s)
    {
        int lo = tierIn[t], hi = tierOut[t];
        if (rng.Next(2) == 0)
        {
            int c = s * per[hi] + rng.Next(per[hi]);
            int qn = ratio[hi + 1];
            linkIn[hi + 1][c * qn + rng.Next(qn)] = true;
        }
        else
        {
            int c = s * per[lo] + rng.Next(per[lo]);
            linkIn[lo][c] = true;
        }
    }

    // слабые стены: потом их можно будет пробивать
    void MakeWeakWalls()
    {
        for (int r = 0; r < L; r++)
        {
            if (!isSafe[r])
                for (int i = 0; i < C[r]; i++)
                    if (!linkCw[r][i])
                    {
                        bool wedgeBorder = ((i + 1) % per[r]) == 0;
                        float pr = wedgeBorder ? weakShortcutChance : weakWallChance;
                        if (rng.NextDouble() < pr) weakCw[r][i] = true;
                    }
            if (r == 0) continue;
            for (int i = 0; i < C[r]; i++)
                if (!linkIn[r][i])
                {
                    bool boundaryOfZone = isSafe[r] || isSafe[r - 1];
                    float pr = boundaryOfZone ? weakShortcutChance : weakWallChance;
                    if (rng.NextDouble() < pr) weakIn[r][i] = true;
                }
        }
    }

    // ---------- проверка проходимости и основной путь ----------
    int Flat(int r, int i) { return off[r] + i; }

    int Bfs(bool breakWeak, bool mark)
    {
        int total = off[L];
        var dist = new int[total]; var pr = new int[total]; var pi = new int[total];
        for (int k = 0; k < total; k++) dist[k] = -1;
        var q = new Queue<(int r, int i)>();
        dist[Flat(L - 1, startCell)] = 0; q.Enqueue((L - 1, startCell));
        var tmp = new List<(int r, int i)>();
        while (q.Count > 0)
        {
            var cur = q.Dequeue();
            if (cur.r == 0 && cur.i == centerGate)
            {
                if (mark)
                {
                    int r = cur.r, i = cur.i;
                    var seq = new List<(int r, int i)>();
                    while (true)
                    {
                        seq.Add((r, i)); onPath[r][i] = true;
                        int f = Flat(r, i);
                        if (r == L - 1 && i == startCell) break;
                        int nr = pr[f], ni = pi[f]; r = nr; i = ni;
                    }
                    seq.Reverse();
                    pathBiomes.Clear();
                    foreach (var c in seq)
                        if (!isSafe[c.r])
                        {
                            int w = c.i / per[c.r];
                            if (pathBiomes.Count == 0 || pathBiomes[pathBiomes.Count - 1] != w) pathBiomes.Add(w);
                        }
                }
                return dist[Flat(cur.r, cur.i)] + 1;
            }
            Nbrs(cur.r, cur.i, tmp);
            foreach (var n in tmp)
            {
                int f = Flat(n.r, n.i);
                if (dist[f] >= 0) continue;
                if (!(Linked(cur.r, cur.i, n.r, n.i) || (breakWeak && Weak(cur.r, cur.i, n.r, n.i)))) continue;
                dist[f] = dist[Flat(cur.r, cur.i)] + 1; pr[f] = cur.r; pi[f] = cur.i;
                q.Enqueue(n);
            }
        }
        return -1;
    }

    void Solve()
    {
        pathLen = Bfs(false, true);
        pathLenBreak = Bfs(true, false);
        pathOk = pathLen > 0;
        if (pathOk)
        {
            if (pathBiomes.Count != N) pathOk = false;
            else for (int t = 0; t < N; t++) if (pathBiomes[t] != perm[t]) pathOk = false;
        }
    }

    // ---------- метки: враги, добыча, костры ----------
    Vector2 CellPos(int r, int i, float jitterA, float jitterR)
    {
        float a = (i + 0.5f + jitterA) / C[r] * TWO_PI;
        float rad = (rb[r] + rb[r + 1]) * 0.5f + jitterR * (rb[r + 1] - rb[r]);
        return new Vector2(half + rad * Mathf.Cos(a), half + rad * Mathf.Sin(a));
    }

    void AddMark(Vector2 p, Color32 c, int size) { marks.Add(new Mark { x = p.x, y = p.y, col = c, size = size }); }

    float Rnd() { return (float)rng.NextDouble(); }

    void PlaceMarks()
    {
        marks.Clear();
        float R = rb[L];
        S = 2 * (Mathf.CeilToInt(R) + fieldMargin);
        half = S * 0.5f;

        for (int t = 0; t < N; t++)
            for (int r = tierIn[t]; r <= tierOut[t]; r++)
            {
                float diff = 1f - (float)r / (L - 1);
                float e = Mathf.Lerp(enemiesOuter, enemiesInner, diff);
                Color32 ec = Color32.Lerp(new Color32(255, 170, 40, 255), new Color32(255, 30, 30, 255), diff);
                for (int i = 0; i < C[r]; i++)
                {
                    int w = i / per[r];
                    int n = Mathf.FloorToInt(e); if (Rnd() < e - n) n++;
                    for (int k = 0; k < n; k++) AddMark(CellPos(r, i, (Rnd() - 0.5f) * 0.5f, (Rnd() - 0.5f) * 0.4f), ec, 3);
                    if (perm[t] != w && CellDegree(r, i) == 1 && Rnd() < lootChance)
                        AddMark(CellPos(r, i, 0, 0), new Color32(255, 225, 40, 255), 5);
                }
            }

        // костры у входа в каждую следующую зону и у центра
        for (int s = 0; s < N; s++)
        {
            int r = safeRing[s];
            AddMark(CellPos(r, (gateOfTier[s] + 3) % C[r], 0, 0), new Color32(90, 210, 255, 255), 7);
        }
        AddMark(CellPos(0, (centerGate + 3) % C[0], 0, 0), new Color32(90, 210, 255, 255), 7);
        AddMark(CellPos(L - 1, (startCell + 3) % C[L - 1], 0, 0), new Color32(90, 210, 255, 255), 7);

        // старт
        float sa = (startCell + 0.5f) / C[L - 1] * TWO_PI;
        AddMark(new Vector2(half + (R + 40) * Mathf.Cos(sa), half + (R + 40) * Mathf.Sin(sa)), new Color32(60, 255, 90, 255), 11);
    }

    int CellDegree(int r, int i)
    {
        Nbrs(r, i, nb);
        int d = 0;
        foreach (var n in nb) if (Linked(r, i, n.r, n.i)) d++;
        return d;
    }

    // =====================================================================
    //  ОТРИСОВКА (всё попиксельно)
    // =====================================================================
    static int H(int x, int y, int s)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + s * 1274126177;
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }

    int CellAt(int r, float th)
    {
        int i = (int)(th / TWO_PI * C[r]);
        return i >= C[r] ? C[r] - 1 : i;
    }

    // 0 - нет стены, 1 - сплошная, 2 - слабая
    int BoundaryWall(int b, float th)
    {
        if (b == 0) return CellAt(0, th) == centerGate ? 0 : 1;
        if (b == L) return CellAt(L - 1, th) == startCell ? 0 : 1;
        int j = CellAt(b, th);
        if (linkIn[b][j]) return 0;
        return weakIn[b][j] ? 2 : 1;
    }

    static byte Cl(float v) { return (byte)(v < 0 ? 0 : (v > 255 ? 255 : v)); }

    void Render()
    {
        if (pix == null || pix.Length != S * S) pix = new Color32[S * S];
        float hw = wallThickness * 0.5f;
        float outerR = rb[L];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
                pix[y * S + x] = PixelColor(x, y, hw, outerR);

        if (showMarks)
            foreach (var m in marks)
            {
                int cx = Mathf.RoundToInt(m.x), cy = Mathf.RoundToInt(m.y), h = m.size / 2;
                for (int yy = -h - 1; yy <= h + 1; yy++)
                    for (int xx = -h - 1; xx <= h + 1; xx++)
                    {
                        int px = cx + xx, py = cy + yy;
                        if (px < 0 || py < 0 || px >= S || py >= S) continue;
                        bool edge = xx < -h || xx > h || yy < -h || yy > h;
                        pix[py * S + px] = edge ? new Color32(20, 16, 20, 255) : m.col;
                    }
            }
    }

    Color32 PixelColor(int x, int y, float hw, float outerR)
    {
        float dx = x + 0.5f - half, dy = y + 0.5f - half;
        float r = Mathf.Sqrt(dx * dx + dy * dy);
        float th = Mathf.Atan2(dy, dx); if (th < 0) th += TWO_PI;
        int nz = (H(x, y, 1) & 15) - 8;
        int wall = 0;

        if (r < rb[0])
        {
            if (rb[0] - r < hw) wall = BoundaryWall(0, th);
            if (wall == 0)
            {
                float k = r / rb[0];
                return new Color32(Cl(255 - 120 * k + nz), Cl(215 - 150 * k + nz), Cl(20 + 20 * k + nz), 255);
            }
        }
        else if (r >= outerR)
        {
            if (r - outerR < hw) wall = BoundaryWall(L, th);
            if (wall == 0) return new Color32(Cl(30 + nz * 0.6f), Cl(44 + nz), Cl(32 + nz * 0.6f), 255);
        }
        else
        {
            int lo = 0, hi = L;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (rb[mid] <= r) lo = mid; else hi = mid; }
            int ring = lo;
            if (r - rb[ring] < hw) wall = BoundaryWall(ring, th);
            if (wall == 0 && rb[ring + 1] - r < hw) wall = BoundaryWall(ring + 1, th);
            int c = C[ring];
            float f = th / TWO_PI * c;
            int idx = (int)f; if (idx >= c) idx = c - 1;
            if (wall == 0 && !isSafe[ring])
            {
                float frac = f - idx, arc = TWO_PI * r / c;
                if (frac * arc < hw)
                {
                    int pi = (idx - 1 + c) % c;
                    if (!linkCw[ring][pi]) wall = weakCw[ring][pi] ? 2 : 1;
                }
                if (wall == 0 && (1f - frac) * arc < hw && !linkCw[ring][idx]) wall = weakCw[ring][idx] ? 2 : 1;
            }
            if (wall == 0)
            {
                float diff = 1f - (float)ring / (L - 1);
                float R0, G0, B0;
                if (isSafe[ring]) { R0 = 200; G0 = 188; B0 = 165; float d = 1f - 0.22f * diff; R0 *= d; G0 *= d; B0 *= d; }
                else
                {
                    var bc = biomeCol[idx / per[ring]];
                    float d = 1f - 0.5f * diff;
                    R0 = bc.r * d; G0 = bc.g * d; B0 = bc.b * d;
                }
                if (showPath && onPath[ring][idx])
                {
                    R0 = R0 * 0.55f + 255 * 0.45f; G0 = G0 * 0.55f + 240 * 0.45f; B0 = B0 * 0.55f + 120 * 0.45f;
                }
                return new Color32(Cl(R0 + nz), Cl(G0 + nz), Cl(B0 + nz), 255);
            }
        }

        if (wall == 2)
        {
            bool dark = ((x + y) & 3) == 0;
            return dark ? new Color32(104, 68, 44, 255) : new Color32(Cl(150 + nz), Cl(104 + nz), Cl(68 + nz), 255);
        }
        return new Color32(Cl(48 + nz * 0.5f), Cl(44 + nz * 0.5f), Cl(56 + nz * 0.5f), 255);
    }

    void Upload()
    {
        if (tex != null) Destroy(tex);
        if (spr != null) Destroy(spr);
        tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.SetPixels32(pix);
        tex.Apply(false);
        spr = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 1f, 0, SpriteMeshType.FullRect);
        sr.sprite = spr;
    }

    // =====================================================================
    //  ИНТЕРФЕЙС
    // =====================================================================
    void OnGUI()
    {
        if (hud == null)
        {
            hud = new GUIStyle(GUI.skin.label);
            hud.fontSize = 15;
            hud.normal.textColor = Color.white;
            hudShadow = new GUIStyle(hud);
            hudShadow.normal.textColor = Color.black;
        }
        string order = "";
        for (int i = 0; i < pathBiomes.Count; i++) order += (i > 0 ? " > " : "") + (pathBiomes[i] + 1);
        string want = "";
        for (int i = 0; i < N; i++) want += (i > 0 ? " > " : "") + (perm[i] + 1);
        string txt =
            "seed " + seed + "   sectors " + N + "   rings " + L + "\n" +
            "path: " + pathLen + " cells   with wall breaking: " + pathLenBreak + "\n" +
            "biome order (planned): " + want + "\n" +
            "biome order (real path): " + order + (pathOk ? "   OK" : "   ERROR") + "\n" +
            "R new seed   P path   M marks   F fit   wheel zoom   WASD/RMB pan\n" +
            "red/orange enemies, yellow loot, blue campfire, green start, brown weak wall";
        GUI.Label(new Rect(11, 11, 900, 140), txt, hudShadow);
        GUI.Label(new Rect(10, 10, 900, 140), txt, hud);
    }
}