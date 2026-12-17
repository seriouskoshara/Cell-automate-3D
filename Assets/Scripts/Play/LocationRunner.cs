using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using CellGame.Elements;
using CellGame.WorldGen;

namespace CellGame.Play
{
    // Игровая локация: квадрат мира из генератора, записанный в ElementSim через API ElementWorld,
    // игрок с движением и стрельбой, камера за игроком.
    // Симулируется только активная область вокруг игрока (окно камеры плюс запас), остальное заморожено.
    // Хранения изменений и стриминга чанков пока нет: при перестройке локации разрушения теряются.
    public class LocationRunner : MonoBehaviour
    {
        [Header("Настройки")]
        public WorldGenSet settings;
        [Tooltip("Брать seed из WorldGenSet. Иначе используется поле seed ниже")]
        public bool useSettingsSeed = true;
        public int seed = 12345;

        [Header("Локация")]
        [Tooltip("Сторона квадрата локации, клеток")]
        public int locationSize = 1024;
        [Tooltip("Расстояние от игрока на старте до внешнего края локации, клеток")]
        public int startInset = 96;

        [Header("Камера и симуляция")]
        [Tooltip("Окно камеры, клеток (паспорт: 480x270)")]
        public int viewWidth = 480;
        public int viewHeight = 270;
        [Tooltip("Запас активной области вокруг окна камеры, клеток")]
        public int activeMargin = 32;
        public int ticksPerSecond = 30;
        public bool showActiveArea = false;

        [Header("Игрок и тестовое оружие")]
        public PlayerSettings player = new PlayerSettings();
        public GunSettings gun = new GunSettings();

        // ---------- состояние ----------
        public WorldScheme Scheme { get; private set; }
        public WorldRaster Raster { get; private set; }
        public ElementSim Sim { get; private set; }
        PlayerMotor motor;
        BulletSystem bullets;
        LocationRenderer view;
        Camera cam;
        int originX, originY;        // мировые координаты клетки (0, 0) локации
        int curSeed;
        float acc;
        float tickMs, buildMs;
        bool paused;
        Vector2 aimDir;
        Vector2 mouseCell;
        string lastError = "";
        GUIStyle hud, hudShadow;

        void Start()
        {
            Build(useSettingsSeed && settings != null ? settings.seed : seed, false);
        }

        void OnDestroy()
        {
            if (view != null) view.Dispose();
        }

        // ---------- построение ----------
        bool Build(int newSeed, bool aroundPlayer)
        {
            lastError = "";
            if (settings == null) { Fail("Не назначен WorldGenSet"); return false; }
            var errors = new List<string>(); var warnings = new List<string>();
            settings.Validate(errors, warnings);
            if (errors.Count > 0) { Fail("Ошибки настроек: " + string.Join("; ", errors.ToArray())); return false; }

            var sw = Stopwatch.StartNew();
            Vector2 keepWorld = motor != null ? new Vector2(motor.pos.x + originX, motor.pos.y + originY) : Vector2.zero;

            curSeed = newSeed;
            Scheme = WorldScheme.Build(settings, curSeed);
            Raster = new WorldRaster(Scheme);

            // старт: зона старта напротив входа в мир
            float sa = (Scheme.startCell + 0.5f) / Scheme.C[Scheme.L - 1] * WorldScheme.TWO_PI;
            Vector2 dir = new Vector2(Mathf.Cos(sa), Mathf.Sin(sa));
            Vector2 startWorld = dir * (Scheme.OuterRadius + settings.fieldMargin * 0.4f);
            int N = Mathf.Max(64, locationSize);
            Vector2 center;
            Vector2 playerWorld;
            if (aroundPlayer) { center = keepWorld; playerWorld = keepWorld; }
            else
            {
                // локация смещена к центру мира, игрок в startInset клетках от её края
                float shift = Mathf.Max(0f, N * 0.5f - startInset);
                center = startWorld - dir * shift;
                playerWorld = startWorld;
            }
            originX = Mathf.RoundToInt(center.x) - N / 2;
            originY = Mathf.RoundToInt(center.y) - N / 2;

            if (view != null) { view.Dispose(); view = null; }
            Sim = new ElementSim(settings.elements, N, N, curSeed);
            int failed = Raster.FillRegion(Sim.W, originX, originY);

            motor = new PlayerMotor(Sim.W, player);
            motor.pos = new Vector2(playerWorld.x - originX, playerWorld.y - originY);
            if (!motor.Unstick(64)) UnityEngine.Debug.LogWarning("LocationRunner: рядом со стартом нет свободного места");
            bullets = new BulletSystem(Sim, gun, curSeed);
            view = new LocationRenderer(Sim.W, settings.elements, viewWidth, viewHeight, transform);
            view.View.originX = originX; view.View.originY = originY;
            SetupCamera();
            acc = 0f;
            buildMs = sw.ElapsedMilliseconds;
            if (failed > 0) UnityEngine.Debug.LogWarning("LocationRunner: мир не принял " + failed + " клеток");
            return true;
        }

        void Fail(string msg)
        {
            lastError = msg;
            UnityEngine.Debug.LogError("LocationRunner: " + msg);
        }

        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera");
                go.tag = "MainCamera";
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.orthographicSize = viewHeight * 0.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.04f, 0.05f);
        }

        // ---------- цикл ----------
        void Update()
        {
            if (Sim == null || motor == null) return;

            if (Input.GetKeyDown(KeyCode.R)) { Build(System.Environment.TickCount & 0x7fffffff, false); return; }
            if (Input.GetKeyDown(KeyCode.G)) { Build(settings.seed, false); return; }
            if (Input.GetKeyDown(KeyCode.T)) { Build(curSeed, true); return; }
            if (Input.GetKeyDown(KeyCode.Space)) paused = !paused;
            if (Input.GetKeyDown(KeyCode.F1)) showActiveArea = !showActiveArea;

            // движение
            Vector2 mv = Vector2.zero;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) mv.y += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) mv.y -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) mv.x += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) mv.x -= 1f;
            if (mv.sqrMagnitude > 1f) mv.Normalize();
            motor.Move(mv * player.speed, Mathf.Min(Time.deltaTime, 0.05f));

            // камера за игроком, затем прицел по курсору
            var p = transform.position;
            cam.transform.position = new Vector3(p.x + motor.pos.x, p.y + motor.pos.y, cam.transform.position.z < 0f ? cam.transform.position.z : -10f);
            Vector3 mw = cam.ScreenToWorldPoint(Input.mousePosition);
            mouseCell = new Vector2(mw.x - p.x, mw.y - p.y);
            Vector2 aim = mouseCell - motor.pos;
            aimDir = aim.sqrMagnitude > 0.01f ? aim.normalized : aimDir;
            bool trigger = Input.GetMouseButton(0);

            // фиксированный шаг симуляции
            if (!paused)
            {
                float step = 1f / Mathf.Max(1, ticksPerSecond);
                acc += Time.deltaTime;
                int steps = 0;
                while (acc >= step && steps < 3)
                {
                    TickOnce(step, trigger);
                    acc -= step;
                    steps++;
                }
                if (steps == 3) acc = 0f;
            }

            int x0 = Mathf.FloorToInt(motor.pos.x) - view.texW / 2;
            int y0 = Mathf.FloorToInt(motor.pos.y) - view.texH / 2;
            var W = Sim.W;
            view.Draw(x0, y0, Sim.Particles, bullets.Items, gun, motor.pos, motor.radius, player.color, aimDir, mouseCell,
                      showActiveArea, W.actX0, W.actY0, W.actX1, W.actY1);
        }

        void TickOnce(float dt, bool trigger)
        {
            var sw = Stopwatch.StartNew();
            int aw = viewWidth + 2 * Mathf.Max(0, activeMargin), ah = viewHeight + 2 * Mathf.Max(0, activeMargin);
            Sim.W.SetActiveRect(Mathf.FloorToInt(motor.pos.x) - aw / 2, Mathf.FloorToInt(motor.pos.y) - ah / 2, aw, ah);
            Sim.Tick();
            bullets.Tick(dt, trigger, motor.pos + aimDir * (motor.radius + 0.6f), aimDir);
            float ms = (float)sw.Elapsed.TotalMilliseconds;
            tickMs = tickMs <= 0f ? ms : Mathf.Lerp(tickMs, ms, 0.1f);
        }

        // ---------- панель ----------
        string RoomInfo()
        {
            int wx = Mathf.FloorToInt(motor.pos.x) + originX, wy = Mathf.FloorToInt(motor.pos.y) + originY;
            WorldSample s;
            Raster.Sample(wx, wy, out s);
            if (s.ring == -1) return "зона старта";
            if (s.ring == -2) return "центр";
            string sec = settings.sectors[s.sector].name;
            string ring = Scheme.ring[s.ring].name;
            var rc = Raster.Filler.Get(s.ring, s.cell);
            string kind = rc.kind >= 0 ? rc.kindName : "пустая";
            return sec + ", " + ring + ", комната " + s.cell + " (" + kind + ")" + (s.onPath ? ", основной путь" : "");
        }

        void OnGUI()
        {
            if (hud == null)
            {
                hud = new GUIStyle(GUI.skin.label) { fontSize = 13 };
                hud.normal.textColor = Color.white;
                hudShadow = new GUIStyle(hud);
                hudShadow.normal.textColor = Color.black;
            }
            string txt;
            if (!string.IsNullOrEmpty(lastError)) txt = "Ошибка: " + lastError;
            else if (Sim == null) txt = "Локация не построена";
            else
            {
                txt = "seed " + curSeed + "   локация " + Sim.W.width + "x" + Sim.W.height + ", построена за " + buildMs + " мс" +
                      "\n" + RoomInfo() +
                      "\nтик " + tickMs.ToString("0.0") + " мс, активная область " + (Sim.W.actX1 - Sim.W.actX0) + "x" + (Sim.W.actY1 - Sim.W.actY0) +
                      (paused ? "  [пауза]" : "") +
                      "\nвыстрелов " + bullets.Shots + ", пуль в полёте " + bullets.Items.Count + ", разрушено клеток " + bullets.CellsBroken +
                      ", частиц " + Sim.Particles.Items.Count +
                      "\nWASD - ход, ЛКМ - огонь, Space - пауза, F1 - активная область" +
                      "\nT - перестроить локацию вокруг игрока, R - новый мир, G - seed из настроек (разрушения не сохраняются)";
            }
            var r = new Rect(10, 10, 900, 140);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), txt, hudShadow);
            GUI.Label(r, txt, hud);
        }
    }
}
