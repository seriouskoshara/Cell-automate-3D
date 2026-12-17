using UnityEngine;
using Unity.Collections;

[RequireComponent(typeof(SpriteRenderer))]
public class CellWorld : MonoBehaviour
{
    const int SCREEN_W = 1920;
    const int SCREEN_H = 1080;
    const float PPU = 100f; // внутренний PPU спрайта, мир сам подгоняется под камеру

    // ---------- Материалы клеток (то, из чего сделан мир) ----------
    const byte M_EMPTY = 0, M_STONE = 1, M_GRASS = 2, M_BRICK = 3, M_PLANK = 4, M_ASH = 5;
    const int M_COUNT = 6;
    // Какие материалы не пускают воду
    static readonly bool[] BLOCKS_WATER = { false, true, false, true, false, false };

    // ---------- Кисти ----------
    const byte B_ERASE = 0, B_STONE = 1, B_GRASS = 2, B_FIRE = 3, B_WATER = 4, B_BRICK = 5, B_PLANK = 6;
    static readonly string[] BRUSH_NAMES =
        { "ластик", "камень", "трава", "огонь", "вода", "кирпич (тайл)", "доски (тайл)" };

    const int VARIANTS = 4; // вариантов рисунка на каждый тип тайла

    [Header("Разрешение мира")]
    [Tooltip("Размер клетки в пикселях Full HD. Допустимо: 1,2,3,4,5,6,8,10,12. Меняйте до Play.")]
    [SerializeField] int cellSize = 4;

    [Header("Тайлы (меняйте до Play)")]
    [Tooltip("Размер тайла в клетках. Должен делить размеры сетки (при клетке 4: 1,2,3,5,6,10,15,30)")]
    [SerializeField] int tileCells = 6;
    [Tooltip("Сколько пикселей экрана занимает один пиксель рисунка тайла")]
    [SerializeField, Range(1, 4)] int artScale = 2;

    [Header("Скорость")]
    [SerializeField] float baseTicksPerSecond = 60f; // скорость для клетки 12 px
    [SerializeField] float speedMultiplier = 1f;

    [Header("Вода")]
    [Tooltip("Глубина воды, которую ставит кисть (1..255). Больше = больше воды = больше лужа")]
    [SerializeField, Range(20, 255)] int brushDepth = 160;
    [Tooltip("Минимальная глубина плёнки. Вода не растекается тоньше. Больше = компактнее лужа")]
    [SerializeField, Range(1, 40)] int filmDepth = 8;
    [Tooltip("Шанс испарения тонкой плёнки за тик. 0 = вода не исчезает")]
    [SerializeField, Range(0f, 0.05f)] float evaporation = 0f;

    [Header("Огонь: трава")]
    [Tooltip("Сколько тактов горит клетка травы")]
    [SerializeField, Range(2, 60)] int grassFuel = 14;
    [Tooltip("Шанс загореться от соседнего огня за такт")]
    [SerializeField, Range(0f, 1f)] float grassIgnite = 0.25f;

    [Header("Огонь: доски")]
    [Tooltip("Сколько тактов горит клетка досок")]
    [SerializeField, Range(10, 250)] int plankFuel = 90;
    [Tooltip("Шанс загореться от соседнего огня за такт")]
    [SerializeField, Range(0f, 1f)] float plankIgnite = 0.05f;
    [Tooltip("Процент выгоревших клеток тайла, после которого рисунок тайла исчезает")]
    [SerializeField, Range(20, 100)] int ruinPercent = 70;

    [Header("Внешний вид травы")]
    [SerializeField] bool grassWind = true;
    [Tooltip("Размах колебаний яркости от ветра")]
    [SerializeField, Range(0, 20)] int windAmplitude = 6;
    [Tooltip("Скорость бегущей волны ветра")]
    [SerializeField, Range(0.5f, 12f)] float windSpeed = 4f;

    // ---------- Размеры ----------
    int W, H;                 // сетка клеток
    int tilesX, tilesY;       // сетка тайлов
    int artSize;              // пикселей рисунка на сторону тайла

    // ---------- Слои данных (по клеткам) ----------
    byte[] mat;     // материал клетки
    byte[] fuel;    // оставшееся топливо
    byte[] fire;    // 1 = клетка горит
    int[] wat;      // глубина воды
    int[] delta;    // буфер изменений воды за тик
    int[] stamp;    // защита от повторной обработки огня за тик

    // ---------- Слои данных (по тайлам) ----------
    byte[] tileType;   // 0 = нет тайла, иначе M_BRICK или M_PLANK
    int[] tileBurnt;   // сколько клеток тайла сгорело
    bool tileDirty = true;

    int frame = 0;
    float acc = 0f;

    // ---------- Текстуры ----------
    Texture2D baseTex;   // земля, камень, трава, пепел
    Texture2D tileTex;   // рисунок тайлов
    Texture2D effTex;    // огонь, обугливание, вода (с прозрачностью)

    Color32 emptyColor = new Color32(20, 20, 25, 255);
    Color32[] waterColor = new Color32[256];
    float[] waterAlpha = new float[256];

    // Визуал травы и камня
    Color32[] grassColor;
    byte[] windPhase;
    int[] windTable = new int[32];
    Color32[] stoneColor;

    // Рисунки тайлов: [материал][вариант][пиксели]
    Color32[][][] tileset;

    Camera cam;

    byte brush = B_STONE;
    int brushSize;
    int brushStep;
    int brushMax;

    bool hasPrev;
    int prevX, prevY;

    // ====================================================================
    //  Старт
    // ====================================================================

    void Start()
    {
        cam = Camera.main;

        cellSize = Mathf.Max(1, cellSize);
        W = SCREEN_W / cellSize;
        H = SCREEN_H / cellSize;

        // Тайл должен целиком укладываться в сетку
        tileCells = Mathf.Max(1, tileCells);
        if (W % tileCells != 0 || H % tileCells != 0)
        {
            int found = 1;
            for (int t = tileCells; t <= Mathf.Min(W, H); t++)
            {
                if (W % t == 0 && H % t == 0) { found = t; break; }
            }
            Debug.LogWarning("CellWorld: tileCells=" + tileCells + " не делит сетку " + W + "x" + H +
                             ", использую " + found);
            tileCells = found;
        }
        tilesX = W / tileCells;
        tilesY = H / tileCells;

        // Размер рисунка тайла кратен 4 (нужно для рисунка кладки и досок)
        artSize = Mathf.Max(8, (tileCells * cellSize / Mathf.Max(1, artScale)) / 4 * 4);

        mat = new byte[W * H];
        fuel = new byte[W * H];
        fire = new byte[W * H];
        wat = new int[W * H];
        delta = new int[W * H];
        stamp = new int[W * H];

        tileType = new byte[tilesX * tilesY];
        tileBurnt = new int[tilesX * tilesY];

        // Кисть задаём в пикселях экрана, чтобы она не зависела от cellSize
        brushSize = Mathf.Max(1, 36 / cellSize);
        brushStep = Mathf.Max(1, 12 / cellSize);
        brushMax = Mathf.Max(2, 300 / cellSize);

        // Палитра воды по глубине: мелко = светлая и прозрачная, глубоко = тёмно-синяя
        Color32 shallow = new Color32(120, 190, 250, 255);
        Color32 deep = new Color32(25, 70, 190, 255);
        for (int d = 0; d < 256; d++)
        {
            waterColor[d] = Color32.Lerp(shallow, deep, Mathf.Clamp01(d / 120f));
            waterAlpha[d] = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(d / 30f));
        }

        BuildGrassVisuals();
        BuildStoneVisuals();
        BuildTileset();

        // Базовый слой (на этом же объекте)
        baseTex = MakeTexture(W, H);
        SpriteRenderer baseSr = GetComponent<SpriteRenderer>();
        baseSr.sprite = Sprite.Create(baseTex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f),
                                      PPU, 0, SpriteMeshType.FullRect);
        baseSr.sortingOrder = 0;

        // Слой тайлов (дочерний объект). Текстура плотнее сетки, поэтому свой PPU
        int tw = tilesX * artSize;
        int th = tilesY * artSize;
        tileTex = MakeTexture(tw, th);
        float tilePPU = PPU * tw / W;
        MakeLayer("TileLayer", tileTex, tw, th, tilePPU, 1);

        // Слой эффектов (дочерний объект): огонь, обугливание, вода
        effTex = MakeTexture(W, H);
        MakeLayer("EffectsLayer", effTex, W, H, PPU, 2);

        FitToCamera();
    }

    static Texture2D MakeTexture(int w, int h)
    {
        Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.filterMode = FilterMode.Point;
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }

    void MakeLayer(string layerName, Texture2D t, int w, int h, float ppu, int order)
    {
        GameObject go = new GameObject(layerName);
        go.transform.SetParent(transform, false);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Sprite.Create(t, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f),
                                  ppu, 0, SpriteMeshType.FullRect);
        sr.sortingOrder = order;
    }

    // Растягиваем мир ровно на высоту камеры и центрируем
    void FitToCamera()
    {
        if (cam == null) return;
        float worldHeight = 2f * cam.orthographicSize;
        float spriteHeight = H / PPU;
        float s = worldHeight / spriteHeight;
        transform.localScale = new Vector3(s, s, 1f);
        Vector3 cp = cam.transform.position;
        transform.position = new Vector3(cp.x, cp.y, 0f);
    }

    // ====================================================================
    //  Помощники
    // ====================================================================

    // Быстрый целочисленный хеш: стабильный "случайный" узор
    static uint Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }

    static byte Clamp255(int v)
    {
        return (byte)(v < 0 ? 0 : (v > 255 ? 255 : v));
    }

    static Color32 ApplyShade(Color32 c, int shade)
    {
        if (shade == 0) return c;
        c.r = Clamp255(c.r + shade);
        c.g = Clamp255(c.g + shade);
        c.b = Clamp255(c.b + shade);
        return c;
    }

    float IgniteChance(byte m)
    {
        if (m == M_GRASS) return grassIgnite;
        if (m == M_PLANK) return plankIgnite;
        return 0f;
    }

    // Топливо новой клетки материала m (с небольшим разбросом, чтобы горело неравномерно)
    byte FuelFor(byte m, int i)
    {
        if (m == M_GRASS) return (byte)Mathf.Min(255, grassFuel + (int)(Hash(i, 1) & 3));
        if (m == M_PLANK) return (byte)Mathf.Min(255, plankFuel + (int)(Hash(i, 2) & 3));
        return 0;
    }

    // ====================================================================
    //  Визуал: трава
    // ====================================================================

    void BuildGrassVisuals()
    {
        grassColor = new Color32[W * H];
        windPhase = new byte[W * H];

        Color dark = new Color(0.10f, 0.40f, 0.15f);
        Color light = new Color(0.33f, 0.70f, 0.24f);
        Color yellow = new Color(0.52f, 0.72f, 0.22f);

        float seed = 37.7f;

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                float px = x * cellSize;
                float py = y * cellSize;

                float big = Mathf.PerlinNoise(px * 0.0035f + seed, py * 0.0035f + seed);
                float mid = Mathf.PerlinNoise(px * 0.018f + seed * 2f, py * 0.018f);
                float tint = Mathf.PerlinNoise(px * 0.006f, py * 0.006f + seed * 3f);

                uint h = Hash(x, y);
                float rnd = (h & 0xFFFF) / 65535f;
                float rnd2 = ((h >> 16) & 0xFFFF) / 65535f;

                float t = 0.55f * big + 0.30f * mid + 0.15f * rnd;
                Color c = Color.Lerp(dark, light, Mathf.Clamp01(t));

                float yellowAmount = Mathf.Clamp01((tint - 0.55f) * 2.2f) * 0.55f;
                c = Color.Lerp(c, yellow, yellowAmount);

                if (rnd2 < 0.07f)
                    c = Color.Lerp(c, new Color(0.62f, 0.88f, 0.38f), 0.45f);
                else if (rnd2 < 0.12f)
                    c = Color.Lerp(c, new Color(0.05f, 0.22f, 0.09f), 0.5f);

                grassColor[i] = (Color32)c;

                int wave = (int)((px + py * 0.5f) / 40f) + (int)((h >> 8) & 3);
                windPhase[i] = (byte)(wave & 31);
            }
        }
    }

    Color32 GrassPixel(int i, int x, int y, int windStep)
    {
        Color32 c = grassColor[i];
        int shade = 0;

        if (grassWind && windAmplitude > 0)
            shade += windTable[(windPhase[i] + windStep) & 31];

        bool edge = (x > 0 && mat[i - 1] != M_GRASS) || (y > 0 && mat[i - W] != M_GRASS);
        if (edge) shade -= 14;

        if (shade != 0)
        {
            c.r = Clamp255(c.r + (shade * 6) / 10);
            c.g = Clamp255(c.g + shade);
            c.b = Clamp255(c.b + shade / 2);
        }
        return c;
    }

    // ====================================================================
    //  Визуал: камень (простой серый с шумом)
    // ====================================================================

    void BuildStoneVisuals()
    {
        stoneColor = new Color32[W * H];
        Color32 baseC = new Color32(112, 112, 122, 255);

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                uint h = Hash(x + 913, y + 217);
                int shade = (int)(h & 15) - 8;
                uint k = (h >> 8) & 0xFF;
                if (k < 8) shade -= 26;       // тёмные вкрапления
                else if (k > 248) shade += 18; // светлые блики
                stoneColor[y * W + x] = ApplyShade(baseC, shade);
            }
        }
    }

    Color32 StonePixel(int i, int y)
    {
        Color32 c = stoneColor[i];
        if (y > 0 && mat[i - W] != M_STONE) c = ApplyShade(c, -16);
        return c;
    }

    // ====================================================================
    //  Визуал: рисунки тайлов (генерируются кодом, можно заменить на свои)
    // ====================================================================

    void BuildTileset()
    {
        tileset = new Color32[M_COUNT][][];
        tileset[M_BRICK] = new Color32[VARIANTS][];
        tileset[M_PLANK] = new Color32[VARIANTS][];
        for (int v = 0; v < VARIANTS; v++)
        {
            tileset[M_BRICK][v] = MakeBrickArt(v);
            tileset[M_PLANK][v] = MakePlankArt(v);
        }
    }

    // Кирпичная кладка с перевязкой. Рисунок бесшовный: стыкуется с соседними тайлами.
    Color32[] MakeBrickArt(int variant)
    {
        int s = artSize;
        Color32[] px = new Color32[s * s];

        int bw = s / 2;                    // ширина кирпича (2 кирпича в ряду)
        int bh = Mathf.Max(2, s / 4);      // высота ряда (4 ряда)
        int m = Mathf.Max(1, s / 12);      // толщина шва

        Color32[] bricks =
        {
            new Color32(156, 66, 50, 255),
            new Color32(172, 80, 56, 255),
            new Color32(136, 56, 46, 255),
            new Color32(160, 92, 64, 255)
        };
        Color32 mortar = new Color32(150, 145, 138, 255);

        for (int ay = 0; ay < s; ay++)
        {
            int r = ay / bh;
            int off = ((r & 1) == 1) ? bw / 2 : 0;
            int by = ay % bh;

            for (int ax = 0; ax < s; ax++)
            {
                int xs = ax + off;
                int bx = xs % bw;
                int bi = (xs / bw) % 2;

                uint hb = Hash(bi + variant * 7, r + 100 * variant);
                uint hc = Hash(ax + variant * 31, ay + 57);
                int cellNoise = (int)(hc & 7) - 4;

                Color32 c;
                if (by < m || bx < m)
                {
                    c = ApplyShade(mortar, cellNoise);
                }
                else
                {
                    c = bricks[hb % 4];
                    int shade = (int)((hb >> 8) & 31) - 16 + cellNoise;
                    if (by == bh - 1) shade += 22;      // светлая верхняя грань
                    else if (by == m) shade -= 18;      // тёмная нижняя грань
                    if (bx == bw - 1) shade -= 10;
                    if (((hc >> 8) & 0xFF) < 5) shade -= 36; // редкие трещины
                    c = ApplyShade(c, shade);
                }
                px[ay * s + ax] = c;
            }
        }
        return px;
    }

    // Деревянный пол: 4 доски в тайле, стыки в разных местах
    Color32[] MakePlankArt(int variant)
    {
        int s = artSize;
        Color32[] px = new Color32[s * s];

        int ph = Mathf.Max(2, s / 4); // высота доски
        int[] joints = { 0, 7, 3, 9 };

        Color32[] woods =
        {
            new Color32(156, 108, 62, 255),
            new Color32(146, 98, 54, 255),
            new Color32(166, 118, 70, 255),
            new Color32(138, 92, 52, 255)
        };

        for (int ay = 0; ay < s; ay++)
        {
            int r = Mathf.Min(3, ay / ph);
            int by = ay % ph;
            Color32 baseC = woods[(int)(Hash(r + 3, variant * 13 + 1) % 4)];
            int jx = ((s * joints[r]) / 12) % s;

            for (int ax = 0; ax < s; ax++)
            {
                uint hc = Hash(ax / 3 + variant * 5, ay + 20);
                int shade = (int)(hc & 7) - 4;
                Color32 c = ApplyShade(baseC, shade);

                if (by == 0) c = ApplyShade(c, -45);              // зазор между досками
                else if (by == ph - 1) c = ApplyShade(c, 10);     // блик на краю доски

                if (ax == jx && by != 0) c = ApplyShade(c, -50);  // торцевой стык

                px[ay * s + ax] = c;
            }
        }
        return px;
    }

    // Пересобираем текстуру тайлов (только при изменениях)
    void RebuildTileTexture()
    {
        NativeArray<Color32> d = tileTex.GetRawTextureData<Color32>();
        int tw = tilesX * artSize;
        Color32 clear = new Color32(0, 0, 0, 0);

        for (int ty = 0; ty < tilesY; ty++)
        {
            for (int tx = 0; tx < tilesX; tx++)
            {
                int ti = ty * tilesX + tx;
                byte tm = tileType[ti];
                Color32[] art = null;
                if (tm != 0)
                    art = tileset[tm][(int)(Hash(tx, ty) % VARIANTS)];

                for (int ay = 0; ay < artSize; ay++)
                {
                    int row = (ty * artSize + ay) * tw + tx * artSize;
                    for (int ax = 0; ax < artSize; ax++)
                        d[row + ax] = (art == null) ? clear : art[ay * artSize + ax];
                }
            }
        }
        tileTex.Apply(false);
        tileDirty = false;
    }

    // ====================================================================
    //  Update
    // ====================================================================

    void Update()
    {
        HandleInput();

        float tps = Mathf.Max(1f, baseTicksPerSecond * (12f / cellSize) * speedMultiplier);
        float step = 1f / tps;
        acc += Time.deltaTime;
        int ticks = 0;
        while (acc >= step && ticks < 12)
        {
            Simulate();
            acc -= step;
            ticks++;
        }
        if (ticks == 12) acc = 0f;

        Draw();
    }

    void OnGUI()
    {
        GUIStyle st = new GUIStyle(GUI.skin.label);
        st.fontSize = 18;
        st.normal.textColor = Color.white;
        string name = brush < BRUSH_NAMES.Length ? BRUSH_NAMES[brush] : "?";
        GUI.Label(new Rect(12, 8, 1400, 28),
            "Кисть: " + name + "   [1] камень  [2] трава  [3] огонь  [4] вода  [5] кирпич  [6] доски  [0] ластик  | ПКМ стереть, колесо = размер", st);
    }

    // ====================================================================
    //  Ввод
    // ====================================================================

    void HandleInput()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) brush = B_STONE;
        if (Input.GetKeyDown(KeyCode.Alpha2)) brush = B_GRASS;
        if (Input.GetKeyDown(KeyCode.Alpha3)) brush = B_FIRE;
        if (Input.GetKeyDown(KeyCode.Alpha4)) brush = B_WATER;
        if (Input.GetKeyDown(KeyCode.Alpha5)) brush = B_BRICK;
        if (Input.GetKeyDown(KeyCode.Alpha6)) brush = B_PLANK;
        if (Input.GetKeyDown(KeyCode.Alpha0)) brush = B_ERASE;

        float scroll = Input.mouseScrollDelta.y;
        if (scroll != 0f)
            brushSize = Mathf.Clamp(brushSize + (scroll > 0 ? brushStep : -brushStep), 1, brushMax);

        bool left = Input.GetMouseButton(0);
        bool right = Input.GetMouseButton(1);
        if (!left && !right)
        {
            hasPrev = false;
            return;
        }

        if (cam == null) cam = Camera.main;
        if (cam == null) return;

        Vector3 wp = cam.ScreenToWorldPoint(Input.mousePosition);
        Vector3 lp = transform.InverseTransformPoint(wp);
        int cx = Mathf.FloorToInt(lp.x * PPU + W / 2f);
        int cy = Mathf.FloorToInt(lp.y * PPU + H / 2f);
        byte what = left ? brush : B_ERASE;

        if (hasPrev)
        {
            int steps = Mathf.Max(Mathf.Abs(cx - prevX), Mathf.Abs(cy - prevY));
            int stride = Mathf.Max(1, brushSize / 3);
            for (int i = stride; i <= steps; i += stride)
            {
                float t = (float)i / steps;
                Paint(Mathf.RoundToInt(Mathf.Lerp(prevX, cx, t)),
                      Mathf.RoundToInt(Mathf.Lerp(prevY, cy, t)), what);
            }
            Paint(cx, cy, what);
        }
        else
        {
            Paint(cx, cy, what);
        }

        prevX = cx;
        prevY = cy;
        hasPrev = true;
    }

    void Paint(int cx, int cy, byte what)
    {
        if (what == B_BRICK || what == B_PLANK)
        {
            PaintTiles(cx, cy, what);
            return;
        }

        int depth = Mathf.Clamp(brushDepth, 1, 255);
        int r2 = brushSize * brushSize;
        for (int dy = -brushSize; dy <= brushSize; dy++)
        {
            int y = cy + dy;
            if (y < 0 || y >= H) continue;
            for (int dx = -brushSize; dx <= brushSize; dx++)
            {
                if (dx * dx + dy * dy > r2) continue;
                int x = cx + dx;
                if (x < 0 || x >= W) continue;
                int i = y * W + x;

                switch (what)
                {
                    case B_WATER:
                        if (BLOCKS_WATER[mat[i]]) break;
                        fire[i] = 0; // вода гасит огонь, материал не страдает
                        if (wat[i] < depth) wat[i] = depth;
                        break;

                    case B_ERASE:
                        ClearTileAt(x, y);
                        SetCell(i, M_EMPTY);
                        wat[i] = 0;
                        break;

                    case B_STONE:
                        ClearTileAt(x, y);
                        SetCell(i, M_STONE);
                        break;

                    case B_GRASS:
                        ClearTileAt(x, y);
                        if (mat[i] != M_GRASS) SetCell(i, M_GRASS);
                        break;

                    case B_FIRE:
                        // Огонь ставится только на горючее и сухое
                        if (wat[i] > 0 || fire[i] != 0 || fuel[i] == 0) break;
                        if (IgniteChance(mat[i]) <= 0f) break;
                        fire[i] = 1;
                        break;
                }
            }
        }
    }

    // Меняет материал клетки и сбрасывает огонь и топливо
    void SetCell(int i, byte m)
    {
        mat[i] = m;
        fire[i] = 0;
        fuel[i] = FuelFor(m, i);
        if (BLOCKS_WATER[m]) wat[i] = 0;
    }

    // ---------- Тайлы ----------

    void PaintTiles(int cx, int cy, byte what)
    {
        // Радиус кисти в тайлах: мелкая кисть = один тайл
        int r = Mathf.Max(0, Mathf.RoundToInt(brushSize / (float)tileCells) - 1);
        int tx0 = Mathf.FloorToInt(cx / (float)tileCells);
        int ty0 = Mathf.FloorToInt(cy / (float)tileCells);
        byte m = (what == B_BRICK) ? M_BRICK : M_PLANK;

        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                PlaceTile(tx0 + dx, ty0 + dy, m);
    }

    void PlaceTile(int tx, int ty, byte m)
    {
        if (tx < 0 || ty < 0 || tx >= tilesX || ty >= tilesY) return;
        int ti = ty * tilesX + tx;
        if (tileType[ti] == m) return;

        tileType[ti] = m;
        tileBurnt[ti] = 0;

        // Записываем маску тайла в сетку клеток
        for (int dy = 0; dy < tileCells; dy++)
        {
            int row = (ty * tileCells + dy) * W + tx * tileCells;
            for (int dx = 0; dx < tileCells; dx++)
                SetCell(row + dx, m);
        }
        tileDirty = true;
    }

    void RemoveTile(int ti)
    {
        int tx = ti % tilesX;
        int ty = ti / tilesX;
        for (int dy = 0; dy < tileCells; dy++)
        {
            int row = (ty * tileCells + dy) * W + tx * tileCells;
            for (int dx = 0; dx < tileCells; dx++)
            {
                int i = row + dx;
                mat[i] = M_EMPTY;
                fuel[i] = 0;
                fire[i] = 0;
                wat[i] = 0;
            }
        }
        tileType[ti] = 0;
        tileBurnt[ti] = 0;
        tileDirty = true;
    }

    // Если клетка принадлежит тайлу, удаляем тайл целиком
    void ClearTileAt(int x, int y)
    {
        int ti = (y / tileCells) * tilesX + (x / tileCells);
        if (tileType[ti] != 0) RemoveTile(ti);
    }

    // ====================================================================
    //  Симуляция
    // ====================================================================

    void Simulate()
    {
        frame++;
        FlowWater();
        UpdateFireAll();
    }

    // --- Вода: перетекание глубины между соседями, масса сохраняется ---

    void FlowWater()
    {
        for (int y = 0; y < H; y++)
        {
            int row = y * W;
            for (int x = 0; x < W; x++)
            {
                int i = row + x;
                if (BLOCKS_WATER[mat[i]]) continue;

                int a = wat[i];
                bool hasRight = x + 1 < W;
                bool hasUp = y + 1 < H;

                if (hasRight) Exchange(i, i + 1, a, 6);
                if (hasUp) Exchange(i, i + W, a, 6);
                if (hasUp && hasRight) Exchange(i, i + W + 1, a, 12);
                if (hasUp && x > 0) Exchange(i, i + W - 1, a, 12);
            }
        }

        bool evap = evaporation > 0f;
        for (int i = 0; i < wat.Length; i++)
        {
            int d = delta[i];
            if (d != 0)
            {
                wat[i] += d;
                delta[i] = 0;
            }
            if (evap && wat[i] > 0 && wat[i] <= filmDepth && Random.value < evaporation)
                wat[i]--;
        }
    }

    void Exchange(int i, int j, int a, int divisor)
    {
        if (BLOCKS_WATER[mat[j]]) return;
        int b = wat[j];
        int diff = a - b;
        if (diff > filmDepth)
        {
            int f = diff / divisor;
            delta[i] -= f;
            delta[j] += f;
        }
        else if (-diff > filmDepth)
        {
            int f = -diff / divisor;
            delta[j] -= f;
            delta[i] += f;
        }
    }

    // --- Огонь: отдельный слой поверх материала ---

    void UpdateFireAll()
    {
        bool reverse = (frame % 2 != 0);
        for (int y = 0; y < H; y++)
        {
            int row = y * W;
            for (int i = 0; i < W; i++)
            {
                int x = reverse ? W - 1 - i : i;
                int idx = row + x;

                if (fire[idx] == 0) continue;
                if (stamp[idx] == frame) continue;

                UpdateFire(x, y, idx);
            }
        }
    }

    void UpdateFire(int x, int y, int idx)
    {
        // 1) Вода в клетке или рядом: огонь гаснет, материал и топливо остаются
        if (wat[idx] > 0 ||
            (x + 1 < W && wat[idx + 1] > 0) ||
            (x > 0 && wat[idx - 1] > 0) ||
            (y + 1 < H && wat[idx + W] > 0) ||
            (y > 0 && wat[idx - W] > 0))
        {
            fire[idx] = 0;
            return;
        }

        // 2) Поджигаем соседей
        if (x + 1 < W) TryIgnite(idx + 1);
        if (x > 0)     TryIgnite(idx - 1);
        if (y + 1 < H) TryIgnite(idx + W);
        if (y > 0)     TryIgnite(idx - W);

        // 3) Тратим топливо
        if (fuel[idx] > 0) fuel[idx]--;
        if (fuel[idx] == 0) BurnOut(x, y, idx);
    }

    void TryIgnite(int n)
    {
        float chance = IgniteChance(mat[n]);
        if (chance <= 0f) return;
        if (fire[n] != 0 || fuel[n] == 0 || wat[n] > 0) return;

        if (Random.value < chance)
        {
            fire[n] = 1;
            stamp[n] = frame;
        }
    }

    // Топливо кончилось: клетка превращается в пепел
    void BurnOut(int x, int y, int idx)
    {
        fire[idx] = 0;
        fuel[idx] = 0;
        mat[idx] = M_ASH;

        int ti = (y / tileCells) * tilesX + (x / tileCells);
        if (tileType[ti] != 0)
        {
            tileBurnt[ti]++;
            if (tileBurnt[ti] * 100 >= ruinPercent * tileCells * tileCells)
            {
                tileType[ti] = 0; // рисунок тайла исчезает, остаются клетки
                tileDirty = true;
            }
        }
    }

    // ====================================================================
    //  Отрисовка
    // ====================================================================

    static Color32 FireColor(int i, int ft)
    {
        uint h = Hash(i, ft);
        int k = (int)(h & 3);
        if (k == 0) return new Color32(255, 215, 70, 255);   // жёлтое
        if (k == 3) return new Color32(215, 70, 25, 255);    // красное
        return new Color32(255, 135, 30, 255);               // оранжевое
    }

    void Draw()
    {
        if (tileDirty) RebuildTileTexture();

        // Таблица яркости ветра
        for (int k = 0; k < 32; k++)
            windTable[k] = Mathf.RoundToInt(Mathf.Sin(k * Mathf.PI * 2f / 32f) * windAmplitude);
        int windStep = (int)(Time.time * windSpeed);
        int ft = (int)(Time.time * 10f); // мерцание огня 10 раз в секунду

        NativeArray<Color32> baseData = baseTex.GetRawTextureData<Color32>();
        NativeArray<Color32> effData = effTex.GetRawTextureData<Color32>();

        for (int y = 0; y < H; y++)
        {
            int row = y * W;
            int tyBase = (y / tileCells) * tilesX;

            for (int x = 0; x < W; x++)
            {
                int i = row + x;
                byte m = mat[i];

                // ----- Базовый слой -----
                Color32 b;
                switch (m)
                {
                    case M_STONE: b = StonePixel(i, y); break;
                    case M_GRASS: b = GrassPixel(i, x, y, windStep); break;
                    case M_BRICK: b = new Color32(140, 60, 48, 255); break;
                    case M_PLANK: b = new Color32(120, 82, 48, 255); break;
                    case M_ASH:
                        b = ApplyShade(new Color32(54, 48, 46, 255), (int)(Hash(x, y) & 7) - 4);
                        break;
                    default: b = emptyColor; break;
                }
                baseData[i] = b;

                // ----- Слой эффектов: обугливание, огонь, вода -----
                Color32 e = new Color32(0, 0, 0, 0);

                // Обугливание поверх рисунка тайла досок
                if (tileType[tyBase + x / tileCells] == M_PLANK)
                {
                    if (m == M_ASH)
                    {
                        e = new Color32(26, 21, 19, 235);
                    }
                    else if (m == M_PLANK && fuel[i] < plankFuel)
                    {
                        float fr = Mathf.Clamp01(1f - fuel[i] / (float)plankFuel);
                        e = new Color32(26, 21, 19, (byte)(fr * 190f));
                    }
                }

                if (fire[i] != 0) e = FireColor(i, ft);

                int w = wat[i];
                if (w > 0)
                {
                    int d = w > 255 ? 255 : w;
                    byte wa = (byte)(waterAlpha[d] * 255f);
                    if (e.a == 0)
                    {
                        e = waterColor[d];
                        e.a = wa;
                    }
                    else
                    {
                        byte keepA = (byte)Mathf.Max(e.a, wa);
                        e = Color32.Lerp(e, waterColor[d], waterAlpha[d]);
                        e.a = keepA;
                    }
                }
                effData[i] = e;
            }
        }

        baseTex.Apply(false);
        effTex.Apply(false);
    }
}