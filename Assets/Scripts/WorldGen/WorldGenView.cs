using System.Collections.Generic;
using System.Text;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Показ результата генератора в сцене: обзор всего мира и детальный участок в клетках симуляции.
    // Один юнит сцены = одна клетка симуляции, центр круга в позиции объекта.
    // Генерацию запускает окно CellGame/Генератор мира (в режиме редактирования) или Play.
    [RequireComponent(typeof(SpriteRenderer))]
    public class WorldGenView : MonoBehaviour
    {
        public WorldGenSet settings;

        [Header("Обзор")]
        [Tooltip("Сколько клеток симуляции на один пиксель обзора")]
        [Range(1, 16)] public int overviewStep = 4;
        public bool showPath = true;

        [Header("Детальный участок")]
        [Tooltip("Сторона участка в клетках; участок пишется в ElementWorld")]
        public int detailSize = 512;
        [Tooltip("Центр участка в клетках мира (0,0 - центр круга)")]
        public Vector2Int detailCenter = new Vector2Int(0, -1000);

        [Header("Play")]
        public bool generateOnPlay = true;

        // ----- результат -----
        public WorldScheme Scheme { get; private set; }
        public WorldRaster Raster { get; private set; }
        public ElementWorld DetailWorld { get; private set; }
        public string Report { get; private set; }
        public int CurrentSeed { get; private set; }
        public readonly List<string> errors = new List<string>();
        public readonly List<string> warnings = new List<string>();

        Texture2D overviewTex, detailTex;
        Sprite overviewSpr, detailSpr;
        SpriteRenderer detailSr;
        GUIStyle hud, hudShadow;
        Camera cam;

        // =====================================================================
        //  ГЕНЕРАЦИЯ
        // =====================================================================
        public bool Generate(int seed)
        {
            errors.Clear(); warnings.Clear();
            Scheme = null; Raster = null;
            if (settings == null) { errors.Add("Не назначен WorldGenSet"); Report = "Ошибка: не назначен WorldGenSet"; return false; }
            settings.Validate(errors, warnings);
            if (errors.Count > 0) { Report = BuildReport(0); return false; }

            var t0 = System.Diagnostics.Stopwatch.StartNew();
            CurrentSeed = seed;
            Scheme = WorldScheme.Build(settings, seed);
            warnings.AddRange(Scheme.warnings);
            Raster = new WorldRaster(Scheme);
            RenderOverview();
            if (detailSr != null) detailSr.enabled = false;
            Report = BuildReport(t0.ElapsedMilliseconds);
            return true;
        }

        // Растеризует участок мира в ElementWorld и показывает его поверх обзора.
        public bool GenerateDetail(Vector2Int center)
        {
            if (Raster == null && !Generate(settings != null ? settings.seed : 0)) return false;
            detailCenter = center;
            int n = Mathf.Clamp(detailSize, 16, 4096);
            if (DetailWorld == null || DetailWorld.width != n || DetailWorld.height != n)
                DetailWorld = new ElementWorld(n, n, CurrentSeed);
            DetailWorld.seed = CurrentSeed;
            DetailWorld.Bake(settings.elements);
            int x0 = center.x - n / 2, y0 = center.y - n / 2;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            int failed = Raster.FillRegion(DetailWorld, x0, y0);
            long ms = t0.ElapsedMilliseconds;
            RenderDetail(x0, y0);
            Report = BuildReport(-1) + "\nучасток " + n + "x" + n + " с (" + x0 + "," + y0 + "): " + ms + " мс" +
                     (failed > 0 ? ", не принято клеток: " + failed : "");
            return true;
        }

        // =====================================================================
        //  ОТРИСОВКА
        // =====================================================================
        static Color MatCol(ElementSet es, int id, int x, int y)
        {
            var d = es != null ? es.Find(id) : null;
            if (d == null) return new Color(1f, 0f, 1f);
            float h = ElementWorld.Hash01(x, y, d.id);
            Color c = ElementLook.BaseColor(d);
            float k = 1f + (h - 0.5f) * 0.08f;
            return new Color(c.r * k, c.g * k, c.b * k, 1f);
        }

        void RenderOverview()
        {
            int step = Mathf.Max(1, overviewStep);
            int size = Mathf.CeilToInt((float)Raster.Size / step);
            var pix = new Color32[size * size];
            var es = settings.elements;
            int half = Raster.Half;

            // кэш цветов материалов (обзору не нужна попиксельная текстура материала)
            var wallCol = new Color[Scheme.X];
            for (int s = 0; s < Scheme.X; s++) wallCol[s] = MatCol(es, settings.sectors[s].wallId, 0, 0) * 0.55f;
            Color fieldCol = MatCol(es, settings.fieldFloorId, 0, 0);
            Color centerCol = Color.Lerp(MatCol(es, settings.centerFloorId, 0, 0), new Color(1f, 0.85f, 0.2f), 0.5f);
            Color pathCol = new Color(1f, 0.95f, 0.45f);

            WorldSample smp;
            for (int py = 0; py < size; py++)
                for (int px = 0; px < size; px++)
                {
                    int wx = px * step - half + step / 2, wy = py * step - half + step / 2;
                    Raster.Sample(wx, wy, out smp);
                    Color c;
                    float nz = (ElementWorld.Hash01(px, py, 7) - 0.5f) * 0.06f;
                    if (smp.wallId > 0) c = wallCol[smp.sector];
                    else if (smp.ring == -1) c = fieldCol;
                    else if (smp.ring == -2) c = centerCol;
                    else
                    {
                        c = settings.sectors[smp.sector].schemeColor;
                        if (Scheme.isSafe[smp.ring]) c = Color.Lerp(c, new Color(0.85f, 0.82f, 0.75f), 0.65f);
                        // темнее к центру: глубина
                        float depth = 1f - (float)smp.ring / Mathf.Max(1, Scheme.L - 1);
                        c *= 1f - 0.35f * depth;
                        if (showPath && smp.onPath) c = Color.Lerp(c, pathCol, 0.45f);
                        // наполнение комнат: предметы на поверхности и заменённый пол
                        if (smp.fillId > 0) c = Color.Lerp(c, MatCol(es, smp.fillId, 0, 0) * 0.8f, 0.75f);
                        else if (smp.floorId != settings.sectors[smp.sector].floorId) c = Color.Lerp(c, MatCol(es, smp.floorId, 0, 0), 0.75f);
                    }
                    c.r += nz; c.g += nz; c.b += nz; c.a = 1f;
                    pix[py * size + px] = c;
                }

            // метка старта на поле
            float sa = (Scheme.startCell + 0.5f) / Scheme.C[Scheme.L - 1] * WorldScheme.TWO_PI;
            float sr = Scheme.OuterRadius + settings.fieldMargin * 0.4f;
            Dot(pix, size, step, half, sr * Mathf.Cos(sa), sr * Mathf.Sin(sa), 10, new Color32(60, 255, 90, 255));

            SetTexture(ref overviewTex, ref overviewSpr, size, pix, 1f / step);
            var sp = GetComponent<SpriteRenderer>();
            sp.sprite = overviewSpr;
            sp.sortingOrder = 0;
        }

        static void Dot(Color32[] pix, int size, int step, int half, float wx, float wy, int px, Color32 col)
        {
            int cx = Mathf.RoundToInt((wx + half) / step), cy = Mathf.RoundToInt((wy + half) / step);
            int h = Mathf.Max(2, px / step);
            for (int y = -h - 1; y <= h + 1; y++)
                for (int x = -h - 1; x <= h + 1; x++)
                {
                    int X = cx + x, Y = cy + y;
                    if (X < 0 || Y < 0 || X >= size || Y >= size) continue;
                    bool edge = x < -h || x > h || y < -h || y > h;
                    pix[Y * size + X] = edge ? new Color32(20, 16, 20, 255) : col;
                }
        }

        void RenderDetail(int x0, int y0)
        {
            var W = DetailWorld;
            int n = W.width;
            var pix = new Color32[n * n];
            // тот же отрисовщик, что в игре: облик материалов, кромки, тени
            var view = new ElementView(W, settings.elements);
            view.originX = x0; view.originY = y0;
            view.Render(0, 0, n, n, pix, n, 0, new Color32(13, 13, 13, 255));
            var white = new Color32(255, 255, 255, 255);
            for (int k = 0; k < n; k++) { pix[k] = white; pix[(n - 1) * n + k] = white; pix[k * n] = white; pix[k * n + n - 1] = white; }

            if (detailSr == null)
            {
                var tr = transform.Find("Detail");
                GameObject go;
                if (tr != null) go = tr.gameObject;
                else
                {
                    go = new GameObject("Detail");
                    go.hideFlags = HideFlags.DontSave;
                    go.transform.SetParent(transform, false);
                }
                detailSr = go.GetComponent<SpriteRenderer>();
                if (detailSr == null) detailSr = go.AddComponent<SpriteRenderer>();
            }
            SetTexture(ref detailTex, ref detailSpr, n, pix, 1f);
            detailSr.sprite = detailSpr;
            detailSr.sortingOrder = 1;
            detailSr.enabled = true;
            detailSr.transform.localPosition = new Vector3(x0 + n * 0.5f, y0 + n * 0.5f, -0.01f);
        }

        void SetTexture(ref Texture2D tex, ref Sprite spr, int size, Color32[] pix, float ppu)
        {
            if (tex != null && (tex.width != size || tex.height != size)) { Kill(tex); tex = null; }
            if (tex == null)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.DontSave;
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
            }
            tex.SetPixels32(pix);
            tex.Apply(false);
            if (spr != null) Kill(spr);
            spr = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            spr.hideFlags = HideFlags.DontSave;
        }

        static void Kill(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        void OnDestroy()
        {
            Kill(overviewSpr); Kill(overviewTex); Kill(detailSpr); Kill(detailTex);
        }

        // =====================================================================
        //  СВОДКА
        // =====================================================================
        string BuildReport(long ms)
        {
            var sb = new StringBuilder();
            if (errors.Count > 0)
            {
                sb.Append("Ошибок настроек: ").Append(errors.Count).Append(". Генерация не выполнена.\n");
                foreach (var e in errors) sb.Append("  - ").Append(e).Append('\n');
                return sb.ToString();
            }
            var S = Scheme;
            sb.Append("seed ").Append(CurrentSeed).Append("   секторов X=").Append(S.X).Append("   зон Y=").Append(S.Y)
              .Append("   колец ").Append(S.L).Append("   клеток схемы ").Append(S.TotalCells).Append('\n');
            sb.Append("радиус ").Append(Mathf.RoundToInt(S.OuterRadius)).Append(" клеток, мир ").Append(Raster.Size).Append("x").Append(Raster.Size);
            if (ms >= 0) sb.Append(", построение ").Append(ms).Append(" мс");
            sb.Append('\n');
            string want = "", real = "";
            for (int i = 0; i < S.Y; i++) want += (i > 0 ? " > " : "") + (S.perm[i] + 1);
            for (int i = 0; i < S.pathBiomes.Count; i++) real += (i > 0 ? " > " : "") + (S.pathBiomes[i] + 1);
            string hidden = "";
            for (int i = S.Y; i < S.X; i++) hidden += (hidden.Length > 0 ? ", " : "") + (S.perm[i] + 1);
            sb.Append("биомы по плану: ").Append(want).Append(hidden.Length > 0 ? "   скрытые: " + hidden : "").Append('\n');
            sb.Append("биомы на пути: ").Append(real).Append(S.pathOk ? "   OK" : "   ERROR").Append('\n');
            sb.Append("путь без пробития: ").Append(S.pathLen).Append(" клеток схемы\n");
            if (S.breakCells >= 0)
                sb.Append("дешёвый путь с пробитием: ").Append(S.breakCells).Append(" клеток, стен ").Append(S.breakWalls)
                  .Append(", HP ").Append(Mathf.RoundToInt(S.breakHp)).Append('\n');
            if (warnings.Count > 0)
            {
                sb.Append("Предупреждений: ").Append(warnings.Count).Append('\n');
                foreach (var w in warnings) sb.Append("  - ").Append(w).Append('\n');
            }
            return sb.ToString();
        }

        // =====================================================================
        //  PLAY: камера и клавиши
        // =====================================================================
        void Start()
        {
            if (!Application.isPlaying) return;
            cam = Camera.main;
            if (cam == null) { var go = new GameObject("Main Camera"); cam = go.AddComponent<Camera>(); go.tag = "MainCamera"; }
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.06f, 0.07f, 0.08f);
            if (generateOnPlay && settings != null) Generate(settings.seed);
            FitCamera();
        }

        void FitCamera()
        {
            if (cam == null || Raster == null) return;
            cam.orthographicSize = Raster.Size * 0.5f;
            cam.transform.position = new Vector3(transform.position.x, transform.position.y, -10f);
        }

        void Update()
        {
            if (!Application.isPlaying || cam == null) return;
            if (Input.GetKeyDown(KeyCode.R)) { Generate(System.Environment.TickCount & 0x7fffffff); FitCamera(); }
            if (Input.GetKeyDown(KeyCode.G) && settings != null) { Generate(settings.seed); FitCamera(); }
            if (Input.GetKeyDown(KeyCode.P) && Raster != null) { showPath = !showPath; RenderOverview(); }
            if (Input.GetKeyDown(KeyCode.F)) FitCamera();
            if (Input.GetKeyDown(KeyCode.H) && detailSr != null) detailSr.enabled = !detailSr.enabled;
            if (Input.GetMouseButtonDown(0) && Raster != null)
            {
                Vector3 w = cam.ScreenToWorldPoint(Input.mousePosition) - transform.position;
                GenerateDetail(new Vector2Int(Mathf.RoundToInt(w.x), Mathf.RoundToInt(w.y)));
            }

            float scroll = Input.GetAxis("Mouse ScrollWheel");
            float maxSize = Raster != null ? Raster.Size * 0.6f : 5000f;
            if (Mathf.Abs(scroll) > 0.0001f)
                cam.orthographicSize = Mathf.Clamp(cam.orthographicSize * (1f - scroll * 1.5f), 20f, maxSize);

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

        void OnGUI()
        {
            if (!Application.isPlaying) return;
            if (hud == null)
            {
                hud = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                hud.normal.textColor = Color.white;
                hudShadow = new GUIStyle(hud);
                hudShadow.normal.textColor = Color.black;
            }
            string txt = (Report ?? "") +
                "\nR новый seed   G seed из настроек   P путь   ЛКМ участок в клетках   H скрыть участок\n" +
                "F вписать   колесо масштаб   WASD/ПКМ панорама";
            GUI.Label(new Rect(11, 11, 1100, 600), txt, hudShadow);
            GUI.Label(new Rect(10, 10, 1100, 600), txt, hud);
        }
    }
}
