using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Стрельба персонажа: F - режим стрельбы, G - смена оружия, ЛКМ - огонь.
// Выстрел создаёт физический снаряд, который летит и взрывается при ударе о вещество.
public class Shooter
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;
    readonly PlayerController player;
    readonly CameraController cam;
    readonly Projectiles proj;

    public bool active;
    public int weapon;
    float cooldown;

    struct Weapon
    {
        public string name;
        public float interval, speed, gravity, radius, power, debris, size, life;
        public Weapon(string n, float interval, float speed, float gravity,
                      float radius, float power, float debris, float size, float life)
        {
            name = n; this.interval = interval; this.speed = speed; this.gravity = gravity;
            this.radius = radius; this.power = power; this.debris = debris;
            this.size = size; this.life = life;
        }
    }

    // скорость и гравитация в клетках/с и клетках/с^2; size - ребро снаряда в клетках
    static readonly Weapon[] weapons =
    {
        new Weapon("Винтовка", 0.12f, 160f, 8f,  1.6f, 22f, 0.6f, 0.4f, 3f),
        new Weapon("Граната",  0.8f,  45f,  60f, 7f,   45f, 0.4f, 1.2f, 8f),
    };

    public string Label
    {
        get
        {
            string s = active ? "ОГОНЬ: " + weapons[weapon].name + " (F выкл, G оружие)" : "F - режим стрельбы";
            if (proj.Count > 0) s += " | снарядов: " + proj.Count;
            return s;
        }
    }

    public Shooter(VoxelWorld world, MaterialRegistry registry, FreeParticles particles,
                   PlayerController p, CameraController c)
    {
        w = world; reg = registry; fp = particles; player = p; cam = c;
        proj = new Projectiles(w, reg, fp);
    }

    public void Update(float dt, float vs, bool overUI)
    {
        // Снаряды живут независимо от режима стрельбы
        proj.Step(dt);
        proj.Render(vs);

        bool toggle = false, cyc = false, fire = false;
        Vector2 mpos = Vector2.zero;
        bool typing = GUIUtility.keyboardControl != 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) return;
        if (!typing) { toggle = kb.fKey.wasPressedThisFrame; cyc = kb.gKey.wasPressedThisFrame; }
        fire = ms.leftButton.isPressed;
        mpos = ms.position.ReadValue();
#else
        if (!typing) { toggle = Input.GetKeyDown(KeyCode.F); cyc = Input.GetKeyDown(KeyCode.G); }
        fire = Input.GetMouseButton(0);
        mpos = Input.mousePosition;
#endif

        if (toggle) active = !active;
        if (cyc) weapon = (weapon + 1) % weapons.Length;

        cooldown -= dt;
        if (!active || overUI || !fire || cooldown > 0f) return;

        var wp = weapons[weapon];
        cooldown = wp.interval;

        // Точка прицеливания: первая клетка вещества под курсором, иначе точка на луче вдаль
        Ray ray = cam.cam.ScreenPointToRay(new Vector3(mpos.x, mpos.y, 0f));
        Vector3 target;
        int hx, hy, hz;
        if (Raycast(ray, vs, out hx, out hy, out hz))
            target = new Vector3(hx + 0.5f, hy + 0.5f, hz + 0.5f);
        else
            target = ray.origin / vs + ray.direction.normalized * 150f;

        // Дуло в клетках
        Vector3 muzzle = (player.pos + Vector3.up * (player.height * 0.7f)) / vs;
        Vector3 to = target - muzzle;
        float dist = to.magnitude;
        if (dist < 0.5f) return;
        Vector3 dir = to / dist;

        // Скорость с поправкой на падение, чтобы снаряд шёл к цели по дуге
        Vector3 vel = dir * wp.speed;
        float tFlight = dist / wp.speed;
        vel.y += 0.5f * wp.gravity * tFlight;

        // Старт чуть впереди дула, чтобы не задеть собственное тело
        Vector3 start = muzzle + dir * 2f;
        proj.Spawn(start, vel, wp.gravity, wp.radius, wp.power, wp.debris, wp.size, wp.life);
    }

        bool IsSolidCell(int x, int y, int z)
    {
        if (BodyManager.IsBodyCell(x, y, z)) return true;
        byte id = w.g[w.Idx(x, y, z)];
        if (id == 0 || id >= reg.n) return false;
        MatKind k = reg.kind[id];
        return k == MatKind.Solid || k == MatKind.Powder || k == MatKind.Liquid;
    }

    // Шаг по лучу камеры в клетках; первая клетка вещества
    bool Raycast(Ray ray, float vs, out int hx, out int hy, out int hz)
    {
        hx = hy = hz = 0;
        Vector3 o = ray.origin / vs;
        Vector3 d = ray.direction.normalized;
        const float step = 0.25f;
        const float maxDist = 1200f;
        for (float t = 0f; t < maxDist; t += step)
        {
            Vector3 p = o + d * t;
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            if (!w.In(x, y, z)) continue;
            if (IsSolidCell(x, y, z)) { hx = x; hy = y; hz = z; return true; }
        }
        return false;
    }
}