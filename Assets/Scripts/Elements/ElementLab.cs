using System.Linq;
using UnityEngine;
using CellGame.Elements;

// Тестовый стенд системы элементов: ввод, кисть, отрисовка и панель.
// Вся симуляция живёт в ElementSim и её системах.
public class ElementLab : MonoBehaviour
{
    public ElementSet set;
    public int width = 192;
    public int height = 108;
    public int ticksPerSecond = 30;
    public int seed = 12345;
    [Range(1, 200)] public int spawnAmount = 30;
    [Range(1, 40)] public int gasSpawnAmount = 6;

    [Header("Тестовый взрыв (клавиша E)")]
    public int testBlastRadius = 14;
    public float testBlastPower = 40f;

    const int L_SUB = ElementWorld.L_SUB, L_SURF = ElementWorld.L_SURF, L_LIQ = ElementWorld.L_LIQ;
    const int L_GAS = ElementWorld.L_GAS, L_EFF = ElementWorld.L_EFF;
    const int FP = ElementWorld.FP;
    const int Panel = 230;

    ElementSim sim;
    ElementWorld W { get { return sim.W; } }

    Texture2D tex;
    Color32[] pix;
    ElementView view;

    float acc;
    bool paused;
    int selMat;
    int tool;
    float radius = 3f;
    Vector2 scroll;
    string hover = "";

    int brushRot;
    int autoRot;
    int prevCx = -1, prevCy = -1;
    bool wasDown;

    void Start()
    {
        if (set == null)
        {
            Debug.LogError("ElementLab: не назначен ElementSet");
            enabled = false;
            return;
        }
        sim = new ElementSim(set, width, height, seed);
        int n = width * height;
        pix = new Color32[n];
        view = new ElementView(W, set);
        tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        ApplySpawn();
        if (set.materials.Count > 0) selMat = set.materials[0].id;
    }

    void ApplySpawn()
    {
        W.liquidSpawn = Mathf.Min(ElementWorld.MaxAmt, spawnAmount * FP);
        W.gasSpawn = Mathf.Min(ElementWorld.MaxAmt, gasSpawnAmount * FP);
    }

    void Bake()
    {
        sim.Bake();
        view.Invalidate();
    }

    void ResetWorld()
    {
        sim.Reset();
    }

    void Tick()
    {
        ApplySpawn();
        sim.Tick();
    }

    void Paint(int cx, int cy, int id, bool erase, int rot)
    {
        int r = Mathf.RoundToInt(radius);
        var d = W.Def(id);
        int l = d != null ? ElementWorld.Li(d.layer) : -1;
        ApplySpawn();
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dy * dy > r * r + r) continue;
                int x = cx + dx, y = cy + dy;
                if (!W.InBounds(x, y)) continue;
                int i = y * width + x;
                if (erase)
                {
                    for (int ll = L_SURF; ll <= L_EFF; ll++) W.Clear(i, ll);
                    continue;
                }
                if (d == null) continue;
                if (l == L_SUB)
                {
                    W.M[L_SUB][i] = (ushort)id; W.Rot[L_SUB][i] = (byte)rot; W.layoutVersion++;
                }
                else if (l == L_SURF)
                {
                    W.Clear(i, L_SURF);
                    if (W.Place(i, id)) W.Rot[L_SURF][i] = (byte)rot;
                }
                else if (l == L_LIQ)
                {
                    if (W.M[L_LIQ][i] == id) W.A[L_LIQ][i] = (ushort)W.liquidSpawn;
                    else W.Place(i, id);
                }
                else
                {
                    if (W.M[l][i] != 0 && W.M[l][i] != id) continue;
                    if (ElementWorld.Hash01(x + W.tick * 13, y, 77) > 0.3f) continue;
                    W.Place(i, id);
                }
            }
    }

    void DamageAt(int cx, int cy)
    {
        int r = Mathf.RoundToInt(radius);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (dx * dx + dy * dy > r * r + r) continue;
                int x = cx + dx, y = cy + dy;
                if (!W.InBounds(x, y)) continue;
                sim.Rules.Damage(y * width + x, 1);
            }
    }

    Rect GameRect()
    {
        float aw = Screen.width - Panel, ah = Screen.height;
        float sc = Mathf.Min(aw / width, ah / height);
        float w = width * sc, h = height * sc;
        return new Rect(Panel + (aw - w) / 2f, (ah - h) / 2f, w, h);
    }

    bool MouseCell(out int cx, out int cy)
    {
        cx = cy = 0;
        Vector2 m = Input.mousePosition;
        if (m.x < Panel) return false;
        Rect r = GameRect();
        float gx = m.x, gy = Screen.height - m.y;
        if (!r.Contains(new Vector2(gx, gy))) return false;
        cx = Mathf.Clamp((int)((gx - r.x) / r.width * width), 0, width - 1);
        int cyTop = Mathf.Clamp((int)((gy - r.y) / r.height * height), 0, height - 1);
        cy = height - 1 - cyTop;
        return true;
    }

    string LayerText(int l, int i)
    {
        ushort id = W.M[l][i];
        if (id == 0) return "-";
        string s = set.NameOf(id);
        if (l == L_LIQ || l == L_GAS) s += " [" + (W.A[l][i] / (float)FP).ToString("0.0") + "]";
        else if (l == L_SURF) s += " [урон " + W.A[l][i] + "] p" + (W.Rot[l][i] * 90);
        else if (l == L_SUB) s += " p" + (W.Rot[l][i] * 90);
        var d = W.Def(id);
        if (d != null && d.lifetimeTicks > 0 && l != L_SUB) s += " возраст " + (W.tick - W.Birth[l][i]) + "/" + d.lifetimeTicks;
        return s;
    }

    void HandleMouse()
    {
        hover = "";
        bool l = Input.GetMouseButton(0), rr = Input.GetMouseButton(1);
        if (!l) wasDown = false;
        int cx, cy;
        if (!MouseCell(out cx, out cy)) return;
        int i = cy * width + cx;
        hover = "(" + cx + "," + cy + ")\nподложка: " + LayerText(L_SUB, i) +
                "\nповерхность: " + LayerText(L_SURF, i) +
                "\nжидкость: " + LayerText(L_LIQ, i) +
                "\nгаз: " + LayerText(L_GAS, i) +
                "\nэффект: " + LayerText(L_EFF, i);

        if (l && tool == 0)
        {
            if (!wasDown) { prevCx = cx; prevCy = cy; wasDown = true; }
            int ddx = cx - prevCx, ddy = cy - prevCy;
            if (Mathf.Abs(ddx) > Mathf.Abs(ddy)) autoRot = 0;
            else if (Mathf.Abs(ddy) > Mathf.Abs(ddx)) autoRot = 1;
            if (ddx != 0 || ddy != 0) { prevCx = cx; prevCy = cy; }
        }

        int rot = brushRot < 4 ? brushRot : autoRot;
        if (rr || (l && tool == 1)) Paint(cx, cy, 0, true, 0);
        else if (l && tool == 0) Paint(cx, cy, selMat, false, rot);
        else if (l && tool == 2) DamageAt(cx, cy);
    }

    void ExplodeAtMouse()
    {
        int cx, cy;
        if (!MouseCell(out cx, out cy)) return;
        var fire = set.materials.FirstOrDefault(mm => mm.name == "Огонь");
        sim.Blast.Queue(cy * width + cx, Mathf.Max(1, testBlastRadius), testBlastPower, fire != null ? fire.id : -1);
    }

    void Update()
    {
        if (set == null || sim == null) return;
        if (Input.GetKeyDown(KeyCode.Space)) paused = !paused;
        if (Input.GetKeyDown(KeyCode.N)) Tick();
        if (Input.GetKeyDown(KeyCode.B)) Bake();
        if (Input.GetKeyDown(KeyCode.C)) ResetWorld();
        if (Input.GetKeyDown(KeyCode.R)) brushRot = (brushRot + 1) % 5;
        if (Input.GetKeyDown(KeyCode.E)) ExplodeAtMouse();

        HandleMouse();

        if (!paused)
        {
            acc += Time.deltaTime;
            float step = 1f / Mathf.Max(1, ticksPerSecond);
            int steps = 0;
            while (acc >= step && steps < 4) { Tick(); acc -= step; steps++; }
            if (steps == 4) acc = 0f;
        }

        Render();
    }

    void Render()
    {
        view.Render(0, 0, width, height, pix, width, 0, new Color32(13, 13, 13, 255));
        view.RenderParticles(sim.Particles, 0, 0, width, height, pix, width, 0);
        tex.SetPixels32(pix);
        tex.Apply(false);
    }

    void OnGUI()
    {
        if (set == null || tex == null || sim == null) return;
        GUI.DrawTexture(GameRect(), tex, ScaleMode.StretchToFill);
        GUI.Box(new Rect(0, 0, Panel, Screen.height), "");
        GUILayout.BeginArea(new Rect(5, 5, Panel - 10, Screen.height - 10));

        tool = GUILayout.Toolbar(tool, new[] { "Кисть", "Ластик", "Удар" });
        GUILayout.Label("Поворот узора (R):");
        brushRot = GUILayout.Toolbar(brushRot, new[] { "0°", "90°", "180°", "270°", "Авто" });
        GUILayout.Label("Радиус: " + Mathf.RoundToInt(radius));
        radius = GUILayout.HorizontalSlider(radius, 1f, 12f);
        GUILayout.Label("Тиков в секунду: " + ticksPerSecond);
        ticksPerSecond = Mathf.RoundToInt(GUILayout.HorizontalSlider(ticksPerSecond, 1f, 120f));
        GUILayout.Label("Объём жидкости при спавне: " + spawnAmount);
        spawnAmount = Mathf.RoundToInt(GUILayout.HorizontalSlider(spawnAmount, 1f, 200f));
        GUILayout.Label("Объём газа при спавне: " + gasSpawnAmount);
        gasSpawnAmount = Mathf.RoundToInt(GUILayout.HorizontalSlider(gasSpawnAmount, 1f, 40f));

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(paused ? "Пуск (Space)" : "Пауза (Space)")) paused = !paused;
        if (GUILayout.Button("Шаг (N)")) Tick();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Сброс (C)")) ResetWorld();
        if (GUILayout.Button("Перезапечь (B)")) Bake();
        GUILayout.EndHorizontal();

        GUILayout.Label("Тик: " + W.tick + (paused ? "  [пауза]" : "") + "   E: взрыв под курсором");
        GUILayout.Label("Частиц: " + sim.Particles.Items.Count + "  раскололось: " + sim.Particles.fragments);
        GUILayout.Label("Раздавлено: " + sim.Particles.crushed + "  потеряно: " + (sim.Particles.lost + W.lostCells));
        GUILayout.Label("Взрывов: " + sim.Blast.total + "  слито: " + sim.Blast.merged + "  отброшено: " + sim.Blast.dropped);

        GUILayout.Label("Материи (ЛКМ рисует, ПКМ стирает):");
        scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(Mathf.Max(100, Screen.height - 540)));
        var old = GUI.backgroundColor;
        foreach (var m in set.materials)
        {
            GUI.backgroundColor = m.id == selMat ? Color.cyan : Color.white;
            if (GUILayout.Button(m.name + "  [" + m.layer + "]")) { selMat = m.id; tool = 0; }
        }
        GUI.backgroundColor = old;
        GUILayout.EndScrollView();
        GUILayout.Label(hover);
        GUILayout.EndArea();
    }
}
