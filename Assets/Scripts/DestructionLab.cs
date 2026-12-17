using System.Collections.Generic;
using UnityEngine;

// DestructionLab - отдельная лаборатория разрушений.
// Структуры (стены) - клетки сетки, пули откусывают клетки.
// Отколотые куски и мебель - твёрдые тела со своей маской клеток:
// вращаются, сталкиваются друг с другом, со стенами и с игроком.
[RequireComponent(typeof(SpriteRenderer))]
public class DestructionLab : MonoBehaviour
{
    [Header("Сетка")]
    public int width = 480;
    public int height = 270;
    public float pixelsPerUnit = 100f;

    [Header("Игрок и оружие")]
    public float playerSpeed = 60f;
    public float pushMass = 80f;        // тела легче этой массы толкаются на полной скорости
    public float minPushSpeed = 0.25f;  // доля скорости игрока при толкании самых тяжёлых тел
    public float bulletSpeed = 260f;
    public float pistolEnergy = 6f;
    public float rifleEnergy = 18f;
    public float pistolRate = 6f;
    public float rifleRate = 12f;
    public float spread = 0.03f;
    public float splashFactor = 0.6f;
    public float hitRadius = 2.5f;
    public float bulletKick = 40f;

    [Header("Физика тел")]
    public int physicsSubsteps = 6;
    public int solverIterations = 4;
    public float bodyDrag = 2.5f;
    public float angularDrag = 2.5f;
    public float restitution = 0.2f;
    public float friction = 0.4f;
    public float maxBodySpeed = 200f;
    public float maxAngularSpeed = 12f;

    [Header("Взрыв")]
    public float explosionRadius = 18f;
    public float explosionPower = 16f;
    public float explosionKick = 300f;
    public float explosionSpin = 8f;

    [Header("Разрушение и обломки")]
    public int floodLimit = 600;
    public int detachMaxCells = 220;
    public float detachKick = 120f;
    public float detachSpin = 20f;
    public float debrisLifetime = 6f;
    public int maxBodies = 60;
    public int maxParticles = 3000;

    // ---------- материалы ----------
    const byte EMPTY = 0, STONE = 1, BRICK = 2, PLANK = 3, RUBBLE = 4;
    static readonly float[] MAT_HP = { 0f, 30f, 6f, 3f, 0f };
    static readonly float[] MAT_COST = { 0f, 1f, 1f, 0.5f, 0f };
    static readonly float[] MAT_DENSITY = { 0f, 3f, 2f, 1f, 0f };
    static readonly int[] DX = { 1, -1, 0, 0 };
    static readonly int[] DY = { 0, 0, 1, -1 };

    const float PLAYER_HALF = 1.9f;   // полуразмер игрока для столкновений с телами
    const float SLOP = 0.02f;
    const float BAUMGARTE = 0.8f;

    static bool Solid(byte m) { return m == STONE || m == BRICK || m == PLANK; }

    // ---------- типы ----------
    class Body
    {
        public int w, h;
        public byte[] mat;
        public float[] hp;
        public Color32[] col;
        public float px, py;            // мировая позиция центра масс
        public float angle, ca = 1f, sa = 0f;
        public float vx, vy, omega;
        public float comX, comY;        // центр масс в локальных координатах маски
        public float mass = 1f, invMass = 1f, invI = 1f, radius = 1f;
        public int[] surf = new int[0]; // поверхностные клетки (для столкновений)
        public int count, initial;
        public float life = -1f;
        public float hpMul = 1f;
        public bool asleep;
        public float sleepT;
        public float corrX, corrY;
        public int corrN;
    }

    struct Contact
    {
        public Body a, b;      // b == null: стена (kin == false) или игрок (kin == true)
        public bool kin;
        public Vector2 n;      // нормаль направлена к телу a
        public Vector2 pt, ra, rb;
        public float depth, massN, massT, bounce, jn, jt;
    }

    struct Particle
    {
        public Vector2 pos, vel;
        public Color32 col;
        public float life, maxLife;
    }

    struct Bullet
    {
        public Vector2 pos, dir;
        public float energy;
    }

    // ---------- данные ----------
    byte[] mat;
    float[] hp;
    Color32[] ground;
    Color32[] baseColors;
    Color32[] frame;
    int[] stamp;
    int stampId;
    int[] floodStack;

    Texture2D tex;
    Sprite sprite;
    Camera cam;

    readonly List<Body> bodies = new List<Body>();
    readonly List<Particle> particles = new List<Particle>();
    readonly List<Bullet> bullets = new List<Bullet>();
    readonly List<int> destroyedBuf = new List<int>();
    readonly List<int> comp = new List<int>();
    readonly List<Contact> contacts = new List<Contact>();
    readonly List<int> surfBuf = new List<int>();
    readonly List<int> pieceBuf = new List<int>();

    Vector2 player;
    Vector2 playerPrev;
    float playerPrevDepth;
    Vector2 playerVel;
    Vector2 aim;
    float fireTimer, explosionTimer;
    int weapon = 2;
    GUIStyle hintStyle;

    // ---------- старт ----------
    void Start()
    {
        cam = Camera.main;
        if (cam == null) cam = FindFirstObjectByType<Camera>();
        if (cam == null) { Debug.LogError("DestructionLab: не найдена камера"); return; }

        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;

        int n = width * height;
        mat = new byte[n];
        hp = new float[n];
        ground = new Color32[n];
        baseColors = new Color32[n];
        frame = new Color32[n];
        stamp = new int[n];
        floodStack = new int[n];

        tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        sprite = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f),
            pixelsPerUnit, 0, SpriteMeshType.FullRect);
        GetComponent<SpriteRenderer>().sprite = sprite;

        BuildScene();
    }

    void OnDestroy()
    {
        if (tex != null) Destroy(tex);
        if (sprite != null) Destroy(sprite);
    }

    // ---------- построение сцены ----------
    void BuildScene()
    {
        bodies.Clear();
        particles.Clear();
        bullets.Clear();

        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                mat[i] = EMPTY;
                hp[i] = 0f;
                ground[i] = GrassColor(x, y);
            }

        // кирпичный дом с дверью и окном
        Fill(100, 70, 220, 180, BRICK);
        Fill(106, 76, 214, 174, EMPTY);
        Fill(150, 70, 166, 76, EMPTY);   // дверь
        Fill(100, 120, 106, 132, EMPTY); // окно
        SetFloor(106, 76, 214, 174);
        SetFloor(150, 70, 166, 76);
        // деревянная перегородка внутри
        Fill(180, 76, 183, 140, PLANK);

        // каменная стена и каменный блок
        Fill(270, 30, 280, 240, STONE);
        Fill(310, 160, 330, 180, STONE);

        // деревянный забор
        Fill(340, 40, 344, 200, PLANK);

        // деревянная хижина
        Fill(380, 90, 450, 150, PLANK);
        Fill(383, 93, 447, 147, EMPTY);
        Fill(380, 110, 383, 122, EMPTY);
        SetFloor(383, 93, 447, 147);
        SetFloor(380, 110, 383, 122);

        for (int i = 0; i < width * height; i++) RefreshCell(i);

        // подвижные объекты: ящики, столы, стулья
        MakeBox(230, 40, 8, 8, PLANK, 2f, 1);
        MakeBox(242, 40, 8, 8, PLANK, 2f, 2);
        MakeBox(236, 49, 8, 8, PLANK, 2f, 3);
        MakeBox(60, 120, 8, 8, PLANK, 2f, 4);
        MakeBox(125, 100, 16, 9, PLANK, 1.5f, 5);  // стол
        MakeBox(127, 91, 5, 5, PLANK, 1.5f, 6);    // стул
        MakeBox(135, 111, 5, 5, PLANK, 1.5f, 7);   // стул
        MakeBox(400, 110, 14, 8, PLANK, 1.5f, 8);  // стол в хижине

        player = new Vector2(60f, 40f);
    }

    void Fill(int x0, int y0, int x1, int y1, byte m)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                if (!In(x, y)) continue;
                int i = y * width + x;
                mat[i] = m;
                hp[i] = m == EMPTY ? 0f : MAT_HP[m];
            }
    }

    void SetFloor(int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (In(x, y)) ground[y * width + x] = FloorColor(x, y);
    }

    Body MakeBox(int x, int y, int w, int h, byte m, float hpMul, int seed)
    {
        Body b = new Body();
        b.w = w; b.h = h;
        b.mat = new byte[w * h];
        b.hp = new float[w * h];
        b.col = new Color32[w * h];
        for (int ly = 0; ly < h; ly++)
            for (int lx = 0; lx < w; lx++)
            {
                int k = ly * w + lx;
                b.mat[k] = m;
                b.hp[k] = MAT_HP[m] * hpMul;
                b.col[k] = MatColor(m, lx + seed * 37, ly + seed * 53);
            }
        b.hpMul = hpMul;
        RecomputeProps(b, false);
        b.initial = b.count;
        b.px = x + b.comX;
        b.py = y + b.comY;
        bodies.Add(b);
        return b;
    }

    // ---------- геометрия тел ----------
    static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
    static float Dot(Vector2 a, Vector2 b) { return a.x * b.x + a.y * b.y; }

    static Vector2 LocalToWorld(Body b, float lx, float ly)
    {
        float dx = lx - b.comX, dy = ly - b.comY;
        return new Vector2(b.px + b.ca * dx - b.sa * dy, b.py + b.sa * dx + b.ca * dy);
    }

    static void WorldToLocal(Body b, float wx, float wy, out float lx, out float ly)
    {
        float dx = wx - b.px, dy = wy - b.py;
        lx = b.ca * dx + b.sa * dy + b.comX;
        ly = -b.sa * dx + b.ca * dy + b.comY;
    }

    static Vector2 CellWorld(Body b, int k)
    {
        return LocalToWorld(b, k % b.w + 0.5f, k / b.w + 0.5f);
    }

    static bool BodyCellAt(Body b, int ix, int iy)
    {
        if (ix < 0 || iy < 0 || ix >= b.w || iy >= b.h) return false;
        return b.mat[iy * b.w + ix] != EMPTY;
    }

    // пересчитать массу, центр масс, момент инерции, радиус и поверхность
    void RecomputeProps(Body b, bool keepWorld)
    {
        int count = 0;
        float mass = 0f, sx = 0f, sy = 0f;
        for (int k = 0; k < b.mat.Length; k++)
        {
            byte m = b.mat[k];
            if (m == EMPTY) continue;
            float d = Mathf.Max(MAT_DENSITY[m], 0.1f);
            count++;
            mass += d;
            sx += d * (k % b.w + 0.5f);
            sy += d * (k / b.w + 0.5f);
        }
        b.count = count;
        if (count == 0) return;

        float cx = sx / mass, cy = sy / mass;
        float inertia = 0f, rad = 0f;
        surfBuf.Clear();
        for (int k = 0; k < b.mat.Length; k++)
        {
            byte m = b.mat[k];
            if (m == EMPTY) continue;
            int x = k % b.w, y = k / b.w;
            float d = Mathf.Max(MAT_DENSITY[m], 0.1f);
            float rx = x + 0.5f - cx, ry = y + 0.5f - cy;
            float r2 = rx * rx + ry * ry;
            inertia += d * (r2 + 1f / 6f);
            if (r2 > rad) rad = r2;
            if (!BodyCellAt(b, x + 1, y) || !BodyCellAt(b, x - 1, y) ||
                !BodyCellAt(b, x, y + 1) || !BodyCellAt(b, x, y - 1))
                surfBuf.Add(k);
        }

        if (keepWorld)
        {
            Vector2 nw = LocalToWorld(b, cx, cy);
            float rx = nw.x - b.px, ry = nw.y - b.py;
            b.vx += -b.omega * ry;
            b.vy += b.omega * rx;
            b.px = nw.x;
            b.py = nw.y;
        }

        b.comX = cx;
        b.comY = cy;
        b.mass = mass;
        b.invMass = 1f / mass;
        b.invI = 1f / Mathf.Max(inertia, 0.01f);
        b.radius = Mathf.Sqrt(rad) + 0.75f;
        b.surf = surfBuf.ToArray();
    }

    // ---------- цвета ----------
    static int Hash(int x, int y, int s)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + s * 1274126177;
            h = (h ^ (h >> 13)) * 1274126177;
            return h ^ (h >> 16);
        }
    }

    static float H01(int x, int y, int s) { return (Hash(x, y, s) & 0xFFFF) / 65535f; }

    static byte B(float v) { return (byte)Mathf.Clamp(Mathf.RoundToInt(v), 0, 255); }

    static Color32 Shade(Color32 c, float f)
    {
        return new Color32(B(c.r * f), B(c.g * f), B(c.b * f), 255);
    }

    static Color32 GrassColor(int x, int y)
    {
        float p = Mathf.PerlinNoise(x * 0.04f + 10f, y * 0.04f + 10f);
        float h = H01(x, y, 2);
        float g = 112f + p * 34f + (h - 0.5f) * 14f;
        if ((Hash(x, y, 4) & 0xFF) % 19 == 0) g += 22f;
        return new Color32(B(g * 0.52f), B(g), B(g * 0.38f), 255);
    }

    static Color32 FloorColor(int x, int y)
    {
        int by = y % 4;
        float h = H01(x / 18, y / 4, 11);
        float v = 128f + h * 18f + (H01(x, y, 12) - 0.5f) * 8f;
        if (by == 0) v *= 0.72f;
        if (((x + (Hash(0, y / 4, 13) & 31)) % 30) == 0) v *= 0.75f;
        return new Color32(B(v), B(v * 0.72f), B(v * 0.46f), 255);
    }

    static Color32 MatColor(byte m, int x, int y)
    {
        switch (m)
        {
            case STONE:
                {
                    float p = Mathf.PerlinNoise(x * 0.12f, y * 0.12f);
                    float v = 112f + ((Hash(x, y, 1) & 15) - 8) + (p - 0.5f) * 30f;
                    return new Color32(B(v), B(v), B(v + 6f), 255);
                }
            case BRICK:
                {
                    int r = y / 4;
                    int off = (r & 1) == 0 ? 0 : 4;
                    int bx = (x + off) & 7;
                    int by = y & 3;
                    float n = ((Hash(x, y, 3) & 15) - 8) * 0.8f;
                    if (bx == 0 || by == 0)
                        return new Color32(B(166f + n), B(158f + n), B(148f + n), 255);
                    float hb = H01((x + off) >> 3, r, 3);
                    float rr = 150f + hb * 40f + n;
                    float gg = 62f + hb * 20f + n * 0.5f;
                    float bb = 44f + hb * 14f + n * 0.5f;
                    if (by == 3) { rr += 14f; gg += 8f; bb += 6f; }
                    return new Color32(B(rr), B(gg), B(bb), 255);
                }
            case PLANK:
                {
                    int r = y / 3;
                    int by = y % 3;
                    int off = Hash(r, 0, 7) & 31;
                    if (by == 0 || ((x + off) % 24) == 0)
                        return new Color32(92, 62, 34, 255);
                    float hb = H01(r, 0, 5);
                    float n = ((Hash(x, y, 6) & 15) - 8) * 0.6f;
                    float k = (by == 2) ? 8f : 0f;
                    return new Color32(B(172f + hb * 20f + n + k), B(124f + hb * 14f + n + k),
                        B(72f + hb * 10f + n + k), 255);
                }
            case RUBBLE:
                {
                    float h = H01(x, y, 9);
                    if (h < 0.4f) return new Color32(70, 60, 52, 255);
                    if (h < 0.75f) return new Color32(96, 84, 74, 255);
                    return new Color32(124, 108, 94, 255);
                }
        }
        return new Color32(255, 0, 255, 255);
    }

    void RefreshCell(int i)
    {
        byte m = mat[i];
        if (m == EMPTY) { baseColors[i] = ground[i]; return; }
        int x = i % width, y = i / width;
        Color32 c = MatColor(m, x, y);
        if (Solid(m))
        {
            float f = Mathf.Clamp01(hp[i] / MAT_HP[m]);
            c = Shade(c, 0.55f + 0.45f * f);
        }
        baseColors[i] = c;
    }

    bool In(int x, int y) { return x >= 0 && y >= 0 && x < width && y < height; }

    // ---------- главный цикл ----------
    void Update()
    {
        if (tex == null) return;
        float dt = Mathf.Min(Time.deltaTime, 0.033f);

        FitCamera();
        UpdateAim();
        HandleInput(dt);
        UpdateBullets(dt);
        UpdateBodies(dt);
        ResolvePlayerAfterPhysics();
        UpdateParticles(dt);
        Render();
    }

    void FitCamera()
    {
        cam.transform.position = new Vector3(transform.position.x, transform.position.y, -10f);
        float hu = height / pixelsPerUnit;
        float wu = width / pixelsPerUnit;
        cam.orthographicSize = Mathf.Max(hu * 0.5f, wu * 0.5f / cam.aspect);
    }

    void UpdateAim()
    {
        Vector3 wp = cam.ScreenToWorldPoint(Input.mousePosition);
        Vector3 lp = transform.InverseTransformPoint(wp);
        aim = new Vector2(lp.x * pixelsPerUnit + width * 0.5f, lp.y * pixelsPerUnit + height * 0.5f);
    }

    void HandleInput(float dt)
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) weapon = 1;
        if (Input.GetKeyDown(KeyCode.Alpha2)) weapon = 2;
        if (Input.GetKeyDown(KeyCode.R)) { BuildScene(); return; }

        Vector2 mv = Vector2.zero;
        if (Input.GetKey(KeyCode.W)) mv.y += 1f;
        if (Input.GetKey(KeyCode.S)) mv.y -= 1f;
        if (Input.GetKey(KeyCode.A)) mv.x -= 1f;
        if (Input.GetKey(KeyCode.D)) mv.x += 1f;

        float heavy;
        playerPrev = player;
        playerPrevDepth = PlayerOverlap(player, out heavy);
        playerVel = Vector2.zero;

        if (mv.sqrMagnitude > 0f)
        {
            mv.Normalize();
            Vector2 delta = mv * playerSpeed * dt;
            Vector2 np = MoveWithGrid(player, delta);
            PlayerOverlap(np, out heavy);
            if (heavy > 0f)
            {
                // упёрлись в тело: тяжёлые тела замедляют игрока
                float slow = Mathf.Clamp(pushMass / heavy, minPushSpeed, 1f);
                np = MoveWithGrid(player, delta * slow);
            }
            playerVel = (np - player) / Mathf.Max(dt, 0.0001f);
            player = np;
        }

        fireTimer -= dt;
        explosionTimer -= dt;
        if (Input.GetMouseButton(0) && fireTimer <= 0f)
        {
            Shoot();
            fireTimer = 1f / (weapon == 1 ? pistolRate : rifleRate);
        }
        if (Input.GetMouseButtonDown(1) && explosionTimer <= 0f)
        {
            Explode(aim);
            explosionTimer = 0.4f;
        }
    }

    Vector2 MoveWithGrid(Vector2 p, Vector2 delta)
    {
        Vector2 nx = new Vector2(p.x + delta.x, p.y);
        if (!PlayerBlocked(nx)) p = nx;
        Vector2 ny = new Vector2(p.x, p.y + delta.y);
        if (!PlayerBlocked(ny)) p = ny;
        return p;
    }

    bool PlayerBlocked(Vector2 pos)
    {
        int cx = Mathf.RoundToInt(pos.x), cy = Mathf.RoundToInt(pos.y);
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int gx = cx + dx, gy = cy + dy;
                if (!In(gx, gy)) return true;
                if (Solid(mat[gy * width + gx])) return true;
            }
        return false;
    }

    Vector2 PlayerCenter(Vector2 pos) { return new Vector2(pos.x + 0.5f, pos.y + 0.5f); }

    // наибольшая глубина перекрытия игрока с телами; heaviest - масса самого тяжёлого из них
    float PlayerOverlap(Vector2 pos, out float heaviest)
    {
        heaviest = 0f;
        float maxDepth = 0f;
        Vector2 pc = PlayerCenter(pos);
        for (int i = 0; i < bodies.Count; i++)
        {
            Body b = bodies[i];
            float ddx = b.px - pc.x, ddy = b.py - pc.y;
            float reach = b.radius + PLAYER_HALF + 1f;
            if (ddx * ddx + ddy * ddy > reach * reach) continue;
            for (int s = 0; s < b.surf.Length; s++)
            {
                Vector2 w = CellWorld(b, b.surf[s]);
                float dx = w.x - pc.x, dy = w.y - pc.y;
                float ex = PLAYER_HALF - Mathf.Abs(dx), ey = PLAYER_HALF - Mathf.Abs(dy);
                if (ex <= 0f || ey <= 0f) continue;
                float d = Mathf.Min(ex, ey);
                if (d > maxDepth) maxDepth = d;
                if (b.mass > heaviest) heaviest = b.mass;
            }
        }
        return maxDepth;
    }

    // если тело не смогло уступить (упёрлось в стену), игрок останавливается
    void ResolvePlayerAfterPhysics()
    {
        float heavy;
        float d = PlayerOverlap(player, out heavy);
        if (d > 0.4f && d > playerPrevDepth + 0.02f)
        {
            player = playerPrev;
            playerVel = Vector2.zero;
        }
    }

    // ---------- пули ----------
    void Shoot()
    {
        Vector2 dir = aim - player;
        if (dir.sqrMagnitude < 0.01f) dir = Vector2.right;
        dir.Normalize();
        float a = Random.Range(-spread, spread);
        float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
        dir = new Vector2(dir.x * cs - dir.y * sn, dir.x * sn + dir.y * cs);

        Bullet b = new Bullet();
        b.pos = player + dir * 2.5f;
        b.dir = dir;
        b.energy = weapon == 1 ? pistolEnergy : rifleEnergy;
        bullets.Add(b);
    }

    void UpdateBullets(float dt)
    {
        for (int i = bullets.Count - 1; i >= 0; i--)
        {
            Bullet b = bullets[i];
            float dist = bulletSpeed * dt;
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / 0.5f));
            float stepLen = dist / steps;
            bool dead = false;

            for (int s = 0; s < steps && !dead; s++)
            {
                b.pos += b.dir * stepLen;
                int cx = Mathf.FloorToInt(b.pos.x), cy = Mathf.FloorToInt(b.pos.y);
                if (!In(cx, cy)) { dead = true; break; }

                int lx, ly;
                Body hit = FindBodyAt(b.pos, out lx, out ly);
                if (hit != null)
                {
                    if (!HitBody(hit, lx, ly, ref b)) dead = true;
                    continue;
                }

                if (Solid(mat[cy * width + cx]))
                {
                    if (!HitGrid(cx, cy, ref b)) dead = true;
                }
            }

            if (dead) bullets.RemoveAt(i);
            else bullets[i] = b;
        }
    }

    // возвращает true, если пуля летит дальше
    bool HitGrid(int cx, int cy, ref Bullet b)
    {
        int i = cy * width + cx;
        float hpBefore = hp[i];
        byte m = mat[i];
        Vector2 impact = new Vector2(cx + 0.5f, cy + 0.5f);

        destroyedBuf.Clear();
        SplashGrid(cx, cy, b.energy * splashFactor, hitRadius, impact - b.dir);
        bool destroyed = !Solid(mat[i]);

        if (!destroyed)
            SpawnParticles(impact, new Color32(255, 220, 120, 255), 3, impact + b.dir, 40f, 0.3f);

        ProcessDetach(impact);

        if (destroyed)
        {
            b.energy -= hpBefore * MAT_COST[m] * 2f;
            return b.energy > 0.5f;
        }
        return false;
    }

    void SplashGrid(int cx, int cy, float baseDmg, float radius, Vector2 from)
    {
        int r = Mathf.CeilToInt(radius);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > radius) continue;
                int x = cx + dx, y = cy + dy;
                if (!In(x, y)) continue;
                int i = y * width + x;
                if (!Solid(mat[i])) continue;
                float dmg = baseDmg * (1f - d / (radius + 0.5f)) * Random.Range(0.8f, 1.2f);
                hp[i] -= dmg;
                if (hp[i] <= 0f) DestroyCell(i, from, 40f);
                else RefreshCell(i);
            }
    }

    void DestroyCell(int i, Vector2 from, float speed)
    {
        int x = i % width, y = i / width;
        byte m = mat[i];
        Color32 c = MatColor(m, x, y);
        mat[i] = (m != EMPTY && Random.value < 0.3f) ? RUBBLE : EMPTY;
        hp[i] = 0f;
        RefreshCell(i);
        destroyedBuf.Add(i);
        if (Random.value < 0.6f)
            SpawnParticles(new Vector2(x + 0.5f, y + 0.5f), c, 1, from, speed, 0.8f);
    }

    // ---------- попадания по телам ----------
    Body FindBodyAt(Vector2 pos, out int lx, out int ly)
    {
        for (int i = 0; i < bodies.Count; i++)
        {
            Body b = bodies[i];
            float dx = pos.x - b.px, dy = pos.y - b.py;
            if (dx * dx + dy * dy > (b.radius + 1f) * (b.radius + 1f)) continue;
            float fx, fy;
            WorldToLocal(b, pos.x, pos.y, out fx, out fy);
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
            if (BodyCellAt(b, ix, iy)) { lx = ix; ly = iy; return b; }
        }
        lx = 0; ly = 0;
        return null;
    }

    void WakeBody(Body b) { b.asleep = false; b.sleepT = 0f; }

    void ApplyImpulseAt(Body b, Vector2 point, Vector2 P)
    {
        b.vx += P.x * b.invMass;
        b.vy += P.y * b.invMass;
        Vector2 r = new Vector2(point.x - b.px, point.y - b.py);
        b.omega += b.invI * Cross(r, P);
        ClampBodyVelocity(b);
        WakeBody(b);
    }

    void ClampBodyVelocity(Body b)
    {
        float sp = Mathf.Sqrt(b.vx * b.vx + b.vy * b.vy);
        if (sp > maxBodySpeed) { b.vx *= maxBodySpeed / sp; b.vy *= maxBodySpeed / sp; }
        b.omega = Mathf.Clamp(b.omega, -maxAngularSpeed, maxAngularSpeed);
    }

    bool HitBody(Body b, int lx, int ly, ref Bullet bl)
    {
        int k = ly * b.w + lx;
        float hpBefore = b.hp[k];
        byte m = b.mat[k];
        Vector2 impact = bl.pos;

        ApplyImpulseAt(b, impact, bl.dir * (bl.energy * bulletKick));

        SplashBody(b, lx, ly, bl.energy * splashFactor, hitRadius, impact - bl.dir);
        bool destroyed = b.mat[k] == EMPTY;

        if (!destroyed)
            SpawnParticles(impact, new Color32(255, 220, 120, 255), 3, impact + bl.dir, 40f, 0.3f);

        CheckBodyBreak(b);

        if (destroyed)
        {
            bl.energy -= hpBefore * MAT_COST[m] * 2f;
            return bl.energy > 0.5f;
        }
        return false;
    }

    void SplashBody(Body b, int lx, int ly, float baseDmg, float radius, Vector2 from)
    {
        int r = Mathf.CeilToInt(radius);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > radius) continue;
                int x = lx + dx, y = ly + dy;
                if (x < 0 || y < 0 || x >= b.w || y >= b.h) continue;
                int k = y * b.w + x;
                if (b.mat[k] == EMPTY) continue;
                float dmg = baseDmg * (1f - d / (radius + 0.5f)) * Random.Range(0.8f, 1.2f);
                b.hp[k] -= dmg;
                if (b.hp[k] <= 0f) BodyCellDestroyed(b, k, from, 40f);
            }
    }

    void BodyCellDestroyed(Body b, int k, Vector2 from, float speed)
    {
        Vector2 wp = CellWorld(b, k);
        if (Random.value < 0.6f) SpawnParticles(wp, b.col[k], 1, from, speed, 0.8f);
        b.mat[k] = EMPTY;
        b.hp[k] = 0f;
        b.count--;
    }

    void CheckBodyBreak(Body b)
    {
        if (b.count <= 0) { bodies.Remove(b); return; }
        if (b.count < 4 || b.count < b.initial * 0.25f) { ShatterBody(b); return; }
        SplitBody(b);
    }

    // делит тело на несвязанные части: крупнейшая остаётся, остальные становятся новыми телами
    void SplitBody(Body b)
    {
        int n = b.w * b.h;
        int[] label = new int[n];
        int[] stack = new int[n];
        int labels = 0, bestLabel = 0, bestSize = 0;
        List<int> sizes = new List<int>();
        sizes.Add(0);

        for (int k = 0; k < n; k++)
        {
            if (b.mat[k] == EMPTY || label[k] != 0) continue;
            labels++;
            int size = 0, sp = 0;
            stack[sp++] = k;
            label[k] = labels;
            while (sp > 0)
            {
                int c = stack[--sp];
                size++;
                int x = c % b.w, y = c / b.w;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + DX[d], ny = y + DY[d];
                    if (nx < 0 || ny < 0 || nx >= b.w || ny >= b.h) continue;
                    int nk = ny * b.w + nx;
                    if (b.mat[nk] == EMPTY || label[nk] != 0) continue;
                    label[nk] = labels;
                    stack[sp++] = nk;
                }
            }
            sizes.Add(size);
            if (size > bestSize) { bestSize = size; bestLabel = labels; }
        }

        if (labels <= 1) { RecomputeProps(b, true); return; }

        for (int L = 1; L <= labels; L++)
        {
            if (L == bestLabel) continue;
            pieceBuf.Clear();
            for (int k = 0; k < n; k++) if (label[k] == L) pieceBuf.Add(k);

            if (pieceBuf.Count < 4 || bodies.Count >= maxBodies)
            {
                for (int a = 0; a < pieceBuf.Count; a++)
                {
                    int k = pieceBuf[a];
                    SpawnParticles(CellWorld(b, k), b.col[k], 1, new Vector2(b.px, b.py), 30f, 0.8f);
                    b.mat[k] = EMPTY;
                    b.hp[k] = 0f;
                }
                continue;
            }

            int minx = int.MaxValue, miny = int.MaxValue, maxx = int.MinValue, maxy = int.MinValue;
            for (int a = 0; a < pieceBuf.Count; a++)
            {
                int k = pieceBuf[a];
                int x = k % b.w, y = k / b.w;
                if (x < minx) minx = x;
                if (x > maxx) maxx = x;
                if (y < miny) miny = y;
                if (y > maxy) maxy = y;
            }

            Body p = new Body();
            p.w = maxx - minx + 1;
            p.h = maxy - miny + 1;
            p.mat = new byte[p.w * p.h];
            p.hp = new float[p.w * p.h];
            p.col = new Color32[p.w * p.h];
            for (int a = 0; a < pieceBuf.Count; a++)
            {
                int k = pieceBuf[a];
                int x = k % b.w - minx, y = k / b.w - miny;
                int pk = y * p.w + x;
                p.mat[pk] = b.mat[k];
                p.hp[pk] = b.hp[k];
                p.col[pk] = b.col[k];
                b.mat[k] = EMPTY;
                b.hp[k] = 0f;
            }
            p.hpMul = b.hpMul;
            p.angle = b.angle; p.ca = b.ca; p.sa = b.sa;
            RecomputeProps(p, false);
            // центр масс куска в мировых координатах (через старый центр масс исходного тела)
            Vector2 wc = LocalToWorld(b, p.comX + minx, p.comY + miny);
            p.px = wc.x; p.py = wc.y;
            float rx = wc.x - b.px, ry = wc.y - b.py;
            p.vx = b.vx - b.omega * ry;
            p.vy = b.vy + b.omega * rx;
            p.omega = b.omega;
            p.initial = p.count;
            p.life = b.life >= 0f ? b.life : (p.count < 30 ? debrisLifetime * Random.Range(0.7f, 1.3f) : -1f);
            bodies.Add(p);
        }

        RecomputeProps(b, true);
        if (b.count < 4) ShatterBody(b);
    }

    void ShatterBody(Body b)
    {
        Vector2 center = new Vector2(b.px, b.py);
        for (int k = 0; k < b.mat.Length; k++)
        {
            if (b.mat[k] == EMPTY) continue;
            Vector2 w = CellWorld(b, k);
            int gx = Mathf.FloorToInt(w.x), gy = Mathf.FloorToInt(w.y);
            SpawnParticles(w, b.col[k], 1, center, 30f, 1.0f);
            if (Random.value < 0.4f && In(gx, gy) && mat[gy * width + gx] == EMPTY)
            {
                mat[gy * width + gx] = RUBBLE;
                hp[gy * width + gx] = 0f;
                RefreshCell(gy * width + gx);
            }
        }
        bodies.Remove(b);
    }

    // ---------- физика тел ----------
    void UpdateBodies(float dt)
    {
        int sub = Mathf.Max(1, physicsSubsteps);
        float h = dt / sub;
        float lin = Mathf.Exp(-bodyDrag * h);
        float ang = Mathf.Exp(-angularDrag * h);

        for (int s = 0; s < sub; s++)
        {
            for (int i = 0; i < bodies.Count; i++)
            {
                Body b = bodies[i];
                if (b.asleep) continue;
                b.vx *= lin; b.vy *= lin; b.omega *= ang;
            }

            DetectContacts();
            CorrectPositions();
            PrepareContacts();
            for (int it = 0; it < solverIterations; it++) SolveContacts();

            for (int i = 0; i < bodies.Count; i++)
            {
                Body b = bodies[i];
                if (b.asleep) continue;
                ClampBodyVelocity(b);
                b.px += b.vx * h;
                b.py += b.vy * h;
                b.angle += b.omega * h;
                b.ca = Mathf.Cos(b.angle);
                b.sa = Mathf.Sin(b.angle);
            }
        }

        // время жизни обломков и засыпание
        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            Body b = bodies[i];
            if (b.life >= 0f)
            {
                b.life -= dt;
                if (b.life <= 0f) { ShatterBody(b); continue; }
            }
            if (b.asleep) continue;
            float sp2 = b.vx * b.vx + b.vy * b.vy;
            if (sp2 < 0.25f && Mathf.Abs(b.omega) < 0.05f)
            {
                b.sleepT += dt;
                if (b.sleepT > 0.4f) { b.asleep = true; b.vx = 0f; b.vy = 0f; b.omega = 0f; }
            }
            else b.sleepT = 0f;
        }
    }

    void AddContact(Body a, Body b, bool kin, Vector2 n, Vector2 pt, float depth)
    {
        Contact c = new Contact();
        c.a = a; c.b = b; c.kin = kin;
        c.n = n; c.pt = pt; c.depth = depth;
        contacts.Add(c);
        if (a.asleep) WakeBody(a);
        if (b != null && b.asleep) WakeBody(b);
    }

    bool GridSolid(int x, int y)
    {
        if (!In(x, y)) return true;
        return Solid(mat[y * width + x]);
    }

    void DetectContacts()
    {
        contacts.Clear();
        int count = bodies.Count;

        // тело - стены
        for (int i = 0; i < count; i++)
        {
            Body b = bodies[i];
            if (!b.asleep) DetectGrid(b);
        }

        // тело - тело
        for (int i = 0; i < count; i++)
        {
            Body A = bodies[i];
            for (int j = i + 1; j < count; j++)
            {
                Body B = bodies[j];
                if (A.asleep && B.asleep) continue;
                float dx = A.px - B.px, dy = A.py - B.py;
                float r = A.radius + B.radius;
                if (dx * dx + dy * dy > r * r) continue;
                DetectPair(A, B);
                DetectPair(B, A);
            }
        }

        // тело - игрок
        Vector2 pc = PlayerCenter(player);
        for (int i = 0; i < count; i++)
        {
            Body b = bodies[i];
            float dx = b.px - pc.x, dy = b.py - pc.y;
            float reach = b.radius + PLAYER_HALF + 1f;
            if (dx * dx + dy * dy > reach * reach) continue;
            DetectPlayer(b, pc);
        }
    }

    void DetectGrid(Body b)
    {
        for (int s = 0; s < b.surf.Length; s++)
        {
            Vector2 w = CellWorld(b, b.surf[s]);
            int gx = Mathf.FloorToInt(w.x), gy = Mathf.FloorToInt(w.y);
            if (!GridSolid(gx, gy)) continue;

            float fx = w.x - gx, fy = w.y - gy;
            float best = 1e9f;
            Vector2 n = Vector2.zero;
            if (!GridSolid(gx - 1, gy) && fx < best) { best = fx; n = new Vector2(-1f, 0f); }
            if (!GridSolid(gx + 1, gy) && 1f - fx < best) { best = 1f - fx; n = new Vector2(1f, 0f); }
            if (!GridSolid(gx, gy - 1) && fy < best) { best = fy; n = new Vector2(0f, -1f); }
            if (!GridSolid(gx, gy + 1) && 1f - fy < best) { best = 1f - fy; n = new Vector2(0f, 1f); }
            if (best > 1e8f)
            {
                // точка глубоко в стене: выталкиваем к центру тела
                n = new Vector2(b.px - w.x, b.py - w.y);
                if (n.sqrMagnitude < 0.0001f) n = Vector2.up;
                n.Normalize();
                best = 1f;
            }
            AddContact(b, null, false, n, w, best);
        }
    }

    // точки поверхности A, попавшие внутрь B
    void DetectPair(Body A, Body B)
    {
        for (int s = 0; s < A.surf.Length; s++)
        {
            Vector2 w = CellWorld(A, A.surf[s]);
            float lx, ly;
            WorldToLocal(B, w.x, w.y, out lx, out ly);
            int ix = Mathf.FloorToInt(lx), iy = Mathf.FloorToInt(ly);
            if (!BodyCellAt(B, ix, iy)) continue;

            float fx = lx - ix, fy = ly - iy;
            float best = 1e9f;
            float nlx = 0f, nly = 0f;
            if (!BodyCellAt(B, ix - 1, iy) && fx < best) { best = fx; nlx = -1f; nly = 0f; }
            if (!BodyCellAt(B, ix + 1, iy) && 1f - fx < best) { best = 1f - fx; nlx = 1f; nly = 0f; }
            if (!BodyCellAt(B, ix, iy - 1) && fy < best) { best = fy; nlx = 0f; nly = -1f; }
            if (!BodyCellAt(B, ix, iy + 1) && 1f - fy < best) { best = 1f - fy; nlx = 0f; nly = 1f; }

            Vector2 n;
            if (best > 1e8f)
            {
                n = new Vector2(A.px - B.px, A.py - B.py);
                if (n.sqrMagnitude < 0.0001f) n = Vector2.up;
                n.Normalize();
                best = 1f;
            }
            else
            {
                n = new Vector2(B.ca * nlx - B.sa * nly, B.sa * nlx + B.ca * nly);
            }
            AddContact(A, B, false, n, w, best);
        }
    }

    void DetectPlayer(Body b, Vector2 pc)
    {
        for (int s = 0; s < b.surf.Length; s++)
        {
            Vector2 w = CellWorld(b, b.surf[s]);
            float dx = w.x - pc.x, dy = w.y - pc.y;
            float ex = PLAYER_HALF - Mathf.Abs(dx), ey = PLAYER_HALF - Mathf.Abs(dy);
            if (ex <= 0f || ey <= 0f) continue;
            Vector2 n;
            float d;
            if (ex < ey) { n = new Vector2(dx >= 0f ? 1f : -1f, 0f); d = ex; }
            else { n = new Vector2(0f, dy >= 0f ? 1f : -1f); d = ey; }
            AddContact(b, null, true, n, w, d);
        }
    }

    void CorrectPositions()
    {
        for (int i = 0; i < bodies.Count; i++)
        {
            Body b = bodies[i];
            b.corrX = 0f; b.corrY = 0f; b.corrN = 0;
        }
        for (int i = 0; i < contacts.Count; i++)
        {
            Contact c = contacts[i];
            float corr = Mathf.Max(c.depth - SLOP, 0f) * BAUMGARTE;
            if (c.b == null)
            {
                c.a.corrX += c.n.x * corr;
                c.a.corrY += c.n.y * corr;
                c.a.corrN++;
            }
            else
            {
                float wa = c.a.invMass / (c.a.invMass + c.b.invMass);
                c.a.corrX += c.n.x * corr * wa;
                c.a.corrY += c.n.y * corr * wa;
                c.a.corrN++;
                c.b.corrX -= c.n.x * corr * (1f - wa);
                c.b.corrY -= c.n.y * corr * (1f - wa);
                c.b.corrN++;
            }
        }
        for (int i = 0; i < bodies.Count; i++)
        {
            Body b = bodies[i];
            if (b.corrN == 0) continue;
            b.px += b.corrX / b.corrN;
            b.py += b.corrY / b.corrN;
        }
    }

    Vector2 RelVel(ref Contact c)
    {
        Vector2 va = new Vector2(c.a.vx - c.a.omega * c.ra.y, c.a.vy + c.a.omega * c.ra.x);
        Vector2 vb = Vector2.zero;
        if (c.b != null) vb = new Vector2(c.b.vx - c.b.omega * c.rb.y, c.b.vy + c.b.omega * c.rb.x);
        else if (c.kin) vb = playerVel;
        return va - vb;
    }

    void ApplyContactImpulse(ref Contact c, Vector2 P)
    {
        c.a.vx += P.x * c.a.invMass;
        c.a.vy += P.y * c.a.invMass;
        c.a.omega += c.a.invI * Cross(c.ra, P);
        if (c.b != null)
        {
            c.b.vx -= P.x * c.b.invMass;
            c.b.vy -= P.y * c.b.invMass;
            c.b.omega -= c.b.invI * Cross(c.rb, P);
        }
    }

    void PrepareContacts()
    {
        for (int i = 0; i < contacts.Count; i++)
        {
            Contact c = contacts[i];
            c.ra = new Vector2(c.pt.x - c.a.px, c.pt.y - c.a.py);
            c.rb = c.b != null ? new Vector2(c.pt.x - c.b.px, c.pt.y - c.b.py) : Vector2.zero;
            Vector2 t = new Vector2(-c.n.y, c.n.x);

            float rnA = Cross(c.ra, c.n), rtA = Cross(c.ra, t);
            float kn = c.a.invMass + c.a.invI * rnA * rnA;
            float kt = c.a.invMass + c.a.invI * rtA * rtA;
            if (c.b != null)
            {
                float rnB = Cross(c.rb, c.n), rtB = Cross(c.rb, t);
                kn += c.b.invMass + c.b.invI * rnB * rnB;
                kt += c.b.invMass + c.b.invI * rtB * rtB;
            }
            c.massN = kn > 0f ? 1f / kn : 0f;
            c.massT = kt > 0f ? 1f / kt : 0f;

            float vn = Dot(RelVel(ref c), c.n);
            c.bounce = vn < -2f ? -restitution * vn : 0f;
            c.jn = 0f;
            c.jt = 0f;
            contacts[i] = c;
        }
    }

    void SolveContacts()
    {
        for (int i = 0; i < contacts.Count; i++)
        {
            Contact c = contacts[i];

            Vector2 vr = RelVel(ref c);
            float vn = Dot(vr, c.n);
            float lambda = (c.bounce - vn) * c.massN;
            float newJ = Mathf.Max(c.jn + lambda, 0f);
            lambda = newJ - c.jn;
            c.jn = newJ;
            ApplyContactImpulse(ref c, c.n * lambda);

            Vector2 t = new Vector2(-c.n.y, c.n.x);
            vr = RelVel(ref c);
            float vt = Dot(vr, t);
            float lt = -vt * c.massT;
            float maxF = friction * c.jn;
            float newT = Mathf.Clamp(c.jt + lt, -maxF, maxF);
            lt = newT - c.jt;
            c.jt = newT;
            ApplyContactImpulse(ref c, t * lt);

            contacts[i] = c;
        }
    }

    // ---------- откалывание кусков стен ----------
    void ProcessDetach(Vector2 impact)
    {
        stampId++;
        for (int a = 0; a < destroyedBuf.Count; a++)
        {
            int d = destroyedBuf[a];
            int x = d % width, y = d / width;
            for (int k = 0; k < 4; k++)
            {
                int nx = x + DX[k], ny = y + DY[k];
                if (!In(nx, ny)) continue;
                int n = ny * width + nx;
                if (stamp[n] == stampId || !Solid(mat[n])) continue;
                bool complete = Flood(n);
                if (complete && comp.Count <= detachMaxCells) Detach(impact);
            }
        }
    }

    // true, если компонента найдена целиком (не превысила floodLimit)
    bool Flood(int start)
    {
        comp.Clear();
        int sp = 0;
        floodStack[sp++] = start;
        stamp[start] = stampId;
        while (sp > 0)
        {
            int c = floodStack[--sp];
            comp.Add(c);
            if (comp.Count > floodLimit) return false;
            int x = c % width, y = c / width;
            for (int k = 0; k < 4; k++)
            {
                int nx = x + DX[k], ny = y + DY[k];
                if (!In(nx, ny)) continue;
                int n = ny * width + nx;
                if (stamp[n] == stampId || !Solid(mat[n])) continue;
                stamp[n] = stampId;
                floodStack[sp++] = n;
            }
        }
        return true;
    }

    void Detach(Vector2 impact)
    {
        int cnt = comp.Count;

        if (cnt < 8 || bodies.Count >= maxBodies)
        {
            for (int a = 0; a < cnt; a++)
            {
                int c = comp[a];
                int x = c % width, y = c / width;
                SpawnParticles(new Vector2(x + 0.5f, y + 0.5f), MatColor(mat[c], x, y), 1, impact, 40f, 0.9f);
                mat[c] = EMPTY;
                hp[c] = 0f;
                RefreshCell(c);
            }
            return;
        }

        int minx = int.MaxValue, miny = int.MaxValue, maxx = int.MinValue, maxy = int.MinValue;
        for (int a = 0; a < cnt; a++)
        {
            int c = comp[a];
            int x = c % width, y = c / width;
            if (x < minx) minx = x;
            if (x > maxx) maxx = x;
            if (y < miny) miny = y;
            if (y > maxy) maxy = y;
        }

        Body b = new Body();
        b.w = maxx - minx + 1;
        b.h = maxy - miny + 1;
        b.mat = new byte[b.w * b.h];
        b.hp = new float[b.w * b.h];
        b.col = new Color32[b.w * b.h];

        for (int a = 0; a < cnt; a++)
        {
            int c = comp[a];
            int x = c % width, y = c / width;
            int k = (y - miny) * b.w + (x - minx);
            b.mat[k] = mat[c];
            b.hp[k] = hp[c];
            b.col[k] = MatColor(mat[c], x, y);
            mat[c] = EMPTY;
            hp[c] = 0f;
            RefreshCell(c);
        }

        RecomputeProps(b, false);
        b.px = minx + b.comX;
        b.py = miny + b.comY;
        b.initial = b.count;
        b.life = debrisLifetime * Random.Range(0.7f, 1.3f);

        Vector2 dir = new Vector2(b.px - impact.x, b.py - impact.y);
        if (dir.sqrMagnitude < 0.01f) dir = Random.insideUnitCircle;
        if (dir.sqrMagnitude < 0.0001f) dir = Vector2.up;
        dir.Normalize();
        float sp = detachKick / Mathf.Sqrt(cnt);
        b.vx = dir.x * sp + Random.Range(-3f, 3f);
        b.vy = dir.y * sp + Random.Range(-3f, 3f);
        b.omega = Random.Range(-1f, 1f) * detachSpin / Mathf.Sqrt(cnt);
        bodies.Add(b);
    }

    // ---------- взрыв ----------
    void Explode(Vector2 c)
    {
        float R = explosionRadius;
        int r = Mathf.CeilToInt(R);
        int cx = Mathf.FloorToInt(c.x), cy = Mathf.FloorToInt(c.y);

        // тела
        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            if (i >= bodies.Count) continue;
            Body b = bodies[i];
            Vector2 dv = new Vector2(b.px - c.x, b.py - c.y);
            float dc = dv.magnitude;
            float reach = R + b.radius;
            if (dc >= reach) continue;

            float f = Mathf.Clamp01(1f - dc / reach);
            Vector2 dir = dc > 0.01f ? dv / dc : Random.insideUnitCircle.normalized;
            float push = f * explosionKick / Mathf.Sqrt(Mathf.Max(b.count, 4));
            b.vx += dir.x * push;
            b.vy += dir.y * push;
            b.omega += Random.Range(-1f, 1f) * f * explosionSpin;
            ClampBodyVelocity(b);
            WakeBody(b);

            for (int k = 0; k < b.mat.Length; k++)
            {
                if (b.mat[k] == EMPTY) continue;
                Vector2 wp = CellWorld(b, k);
                float d = Vector2.Distance(wp, c);
                if (d >= R) continue;
                float dmg = explosionPower * (1f - d / R) * Random.Range(0.8f, 1.2f);
                b.hp[k] -= dmg;
                if (b.hp[k] <= 0f) BodyCellDestroyed(b, k, c, 90f);
            }
            CheckBodyBreak(b);
        }

        // сетка
        destroyedBuf.Clear();
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                if (d > R) continue;
                int x = cx + dx, y = cy + dy;
                if (!In(x, y)) continue;
                int i = y * width + x;
                if (!Solid(mat[i])) continue;
                float dmg = explosionPower * (1f - d / R) * Random.Range(0.8f, 1.2f);
                hp[i] -= dmg;
                if (hp[i] <= 0f) DestroyCell(i, c, 90f);
                else RefreshCell(i);
            }
        ProcessDetach(c);

        // вспышка
        for (int k = 0; k < 140; k++)
        {
            if (particles.Count >= maxParticles) break;
            Vector2 v = Random.insideUnitCircle.normalized * Random.Range(30f, 130f);
            Particle p = new Particle();
            p.pos = c;
            p.vel = v;
            p.col = new Color32(255, (byte)Random.Range(140, 230), 40, 255);
            p.maxLife = 0.45f;
            p.life = Random.Range(0.15f, 0.45f);
            particles.Add(p);
        }
    }

    // ---------- частицы ----------
    void SpawnParticles(Vector2 pos, Color32 c, int count, Vector2 from, float speed, float life)
    {
        for (int k = 0; k < count; k++)
        {
            if (particles.Count >= maxParticles) return;
            Vector2 outv = pos - from;
            if (outv.sqrMagnitude < 0.001f) outv = Random.insideUnitCircle;
            if (outv.sqrMagnitude < 0.001f) outv = Vector2.up;
            outv.Normalize();
            Vector2 v = (outv * Random.Range(0.3f, 1f) + Random.insideUnitCircle * 0.6f) * speed;
            float shade = Random.Range(0.8f, 1.15f);
            Particle p = new Particle();
            p.pos = pos;
            p.vel = v;
            p.col = Shade(c, shade);
            p.maxLife = life;
            p.life = Random.Range(0.3f, 1f) * life;
            particles.Add(p);
        }
    }

    void UpdateParticles(float dt)
    {
        float damp = Mathf.Exp(-5f * dt);
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            Particle p = particles[i];
            p.life -= dt;
            if (p.life <= 0f)
            {
                int last = particles.Count - 1;
                particles[i] = particles[last];
                particles.RemoveAt(last);
                continue;
            }
            p.pos += p.vel * dt;
            p.vel *= damp;
            particles[i] = p;
        }
    }

    // ---------- отрисовка ----------
    void Put(int x, int y, Color32 c)
    {
        if (x < 0 || y < 0 || x >= width || y >= height) return;
        frame[y * width + x] = c;
    }

    void DrawBody(Body b)
    {
        float r = b.radius + 1f;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(b.px - r));
        int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(b.px + r));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(b.py - r));
        int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(b.py + r));
        for (int gy = y0; gy <= y1; gy++)
            for (int gx = x0; gx <= x1; gx++)
            {
                float lx, ly;
                WorldToLocal(b, gx + 0.5f, gy + 0.5f, out lx, out ly);
                int ix = Mathf.FloorToInt(lx), iy = Mathf.FloorToInt(ly);
                if (ix < 0 || iy < 0 || ix >= b.w || iy >= b.h) continue;
                int k = iy * b.w + ix;
                byte m = b.mat[k];
                if (m == EMPTY) continue;
                float f = Mathf.Clamp01(b.hp[k] / (MAT_HP[m] * b.hpMul));
                frame[gy * width + gx] = Shade(b.col[k], 0.55f + 0.45f * f);
            }
    }

    void Render()
    {
        System.Array.Copy(baseColors, frame, baseColors.Length);

        for (int i = 0; i < bodies.Count; i++) DrawBody(bodies[i]);

        for (int i = 0; i < particles.Count; i++)
        {
            Particle p = particles[i];
            Put(Mathf.FloorToInt(p.pos.x), Mathf.FloorToInt(p.pos.y), p.col);
        }

        for (int i = 0; i < bullets.Count; i++)
        {
            Bullet b = bullets[i];
            Put(Mathf.FloorToInt(b.pos.x), Mathf.FloorToInt(b.pos.y), new Color32(255, 255, 220, 255));
            Vector2 t = b.pos - b.dir * 1.5f;
            Put(Mathf.FloorToInt(t.x), Mathf.FloorToInt(t.y), new Color32(255, 190, 80, 255));
        }

        // игрок
        int px = Mathf.RoundToInt(player.x), py = Mathf.RoundToInt(player.y);
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                Put(px + dx, py + dy, new Color32(70, 140, 230, 255));
        Vector2 ad = aim - player;
        if (ad.sqrMagnitude > 0.01f)
        {
            ad.Normalize();
            Put(Mathf.RoundToInt(player.x + ad.x * 3f), Mathf.RoundToInt(player.y + ad.y * 3f),
                new Color32(255, 255, 255, 255));
        }

        // прицел
        int ax = Mathf.FloorToInt(aim.x), ay = Mathf.FloorToInt(aim.y);
        Put(ax, ay, new Color32(255, 255, 255, 255));
        Put(ax + 2, ay, new Color32(255, 255, 255, 255));
        Put(ax - 2, ay, new Color32(255, 255, 255, 255));
        Put(ax, ay + 2, new Color32(255, 255, 255, 255));
        Put(ax, ay - 2, new Color32(255, 255, 255, 255));

        tex.SetPixels32(frame);
        tex.Apply(false);
    }

    void OnGUI()
    {
        if (hintStyle == null)
        {
            hintStyle = new GUIStyle(GUI.skin.label);
            hintStyle.fontSize = 16;
            hintStyle.normal.textColor = Color.white;
        }
        int sleeping = 0;
        for (int i = 0; i < bodies.Count; i++) if (bodies[i].asleep) sleeping++;
        string w = weapon == 1 ? "пистолет" : "винтовка";
        GUI.Label(new Rect(10, 8, 1400, 60),
            "WASD - ходьба | ЛКМ - огонь | ПКМ - взрыв | 1 - пистолет, 2 - винтовка | R - сброс сцены\n" +
            "Оружие: " + w + " | тел: " + bodies.Count + " (спят: " + sleeping + ") | контактов: " +
            contacts.Count + " | частиц: " + particles.Count, hintStyle);
    }
}