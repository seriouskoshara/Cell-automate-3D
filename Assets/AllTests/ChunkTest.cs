using System;
using System.Text;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Тест хранения по чанкам (4a) и пометок грязных чанков (4b), клавиша F8
public class ChunkTest : MonoBehaviour
{
    public MaterialLibrary library;
    public float stepsPerSecond = 30f;

    public byte idStone = 1;
    public byte idSand = 3;
    public byte idWater = 6;

    public int ticks = 300;
    public int seed = 777;

    MaterialRegistry reg;

    class Env
    {
        public VoxelWorld w;
        public CellOperations ops;
        public SimulationManager sim;
    }

    void Update()
    {
        if (WorldController.MapOpen) return;
        bool key = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.f8Key.wasPressedThisFrame) key = true;
#else
        if (Input.GetKeyDown(KeyCode.F8)) key = true;
#endif
        if (key) Run();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen || WorldController.HudHidden) return;
        if (GUI.Button(new Rect(Screen.width - 190, Screen.height - 125, 180, 35), "Chunk test (F8)")) Run();
    }

    [ContextMenu("Run Chunk Test")]
    public void Run()
    {
        if (library == null)
        {
            var wc = FindFirstObjectByType<WorldController>();
            if (wc != null) library = wc.library;
        }
        library = MaterialRegistry.Prepare(library);
        reg = new MaterialRegistry();
        reg.Build(library, stepsPerSecond);

        var sb = new StringBuilder("=== Тест чанков (4a, 4b) ===\n");
        try
        {
            Layout(sb);
            BasinAcrossXZ(sb);
            ColumnAcrossXYZ(sb);
            SandAcrossBoundary(sb);
            DirtyMarks(sb);
        }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        Debug.Log(sb.ToString());
    }

    Env Make(int sx, int sy, int sz)
    {
        var e = new Env();
        e.w = new VoxelWorld(sx, sy, sz);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(reg.kind);
        var ctx = new SimContext(e.w, e.ops, reg, new SimRandom((uint)seed));
        e.sim = new SimulationManager(ctx);
        return e;
    }

    void Basin(Env e, int waterLayers)
    {
        var w = e.w;
        for (int y = 0; y < w.sy; y++)
            for (int z = 0; z < w.sz; z++)
                for (int x = 0; x < w.sx; x++)
                {
                    int i = w.Idx(x, y, z);
                    bool wall = x == 0 || z == 0 || x == w.sx - 1 || z == w.sz - 1;
                    if (y == 0 || (wall && y < w.sy - 1)) e.ops.Create(i, idStone);
                    else if (y <= waterLayers) e.ops.Create(i, idWater, 1f);
                }
    }

    float LiquidMass(Env e)
    {
        double s = 0;
        for (int i = 0; i < e.w.Length; i++)
            if (e.ops.IsLiquid(e.w.g[i])) s += e.w.mass[i];
        return (float)s;
    }

    float MinMass(Env e)
    {
        float m = float.MaxValue;
        for (int i = 0; i < e.w.Length; i++) if (e.w.mass[i] < m) m = e.w.mass[i];
        return m;
    }

    int Count(Env e, byte id)
    {
        int n = 0;
        for (int i = 0; i < e.w.Length; i++) if (e.w.g[i] == id) n++;
        return n;
    }

    static int CeilDiv(int a, int b) { return (a + b - 1) / b; }

    // C1: раскладка не теряет и не дублирует клетки; число чанков считается по размеру чанка
    void Layout(StringBuilder sb)
    {
        var w = new VoxelWorld(40, 50, 70);
        var seen = new bool[w.Length];
        int bad = 0, dup = 0, back = 0;
        for (int y = 0; y < w.sy; y++)
            for (int z = 0; z < w.sz; z++)
                for (int x = 0; x < w.sx; x++)
                {
                    int i = w.Idx(x, y, z);
                    if (i < 0 || i >= w.Length) { bad++; continue; }
                    if (seen[i]) dup++;
                    seen[i] = true;
                    int a, b, c;
                    w.Coords(i, out a, out b, out c);
                    if (a != x || b != y || c != z) back++;
                }
        int cs = VoxelWorld.ChunkSize;
        int expected = CeilDiv(40, cs) * CeilDiv(50, cs) * CeilDiv(70, cs);
        bool ok = bad == 0 && dup == 0 && back == 0 && w.chunkCount == expected;
        sb.AppendLine("C1 Раскладка 40x50x70 (чанк " + cs + "): чанков " + w.chunkCount + " (ожидается " + expected + "), длина " + w.Length
            + ", вне массива " + bad + ", дублей " + dup + ", ошибок обратного преобразования " + back
            + " => " + (ok ? "PASS" : "FAIL"));
    }

    // C2: бассейн через границы по X и Z, сохранение массы воды
    void BasinAcrossXZ(StringBuilder sb)
    {
        var e = Make(40, 8, 40);
        Basin(e, 2);
        float m0 = LiquidMass(e);
        for (int t = 0; t < ticks; t++) e.sim.Step();
        float m1 = LiquidMass(e);
        float resid = m0 - m1 - e.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        bool ok = MinMass(e) >= 0f && pct <= 0.01f;
        sb.AppendLine("C2 Бассейн 40x8x40 (границы X и Z): масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + " => " + (ok ? "PASS" : "FAIL"));
    }

    Env RunColumn()
    {
        var e = Make(40, 64, 40);
        Basin(e, 0);
        for (int y = 1; y <= 40; y++)
            for (int z = 28; z < 36; z++)
                for (int x = 28; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idWater, 1f);
        for (int t = 0; t < ticks; t++) e.sim.Step();
        return e;
    }

    // C3: столб воды через границы по X, Y и Z; масса и детерминизм
    void ColumnAcrossXYZ(StringBuilder sb)
    {
        var a = RunColumn();
        var b = RunColumn();

        var e = Make(40, 64, 40);
        Basin(e, 0);
        for (int y = 1; y <= 40; y++)
            for (int z = 28; z < 36; z++)
                for (int x = 28; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idWater, 1f);
        float m0 = LiquidMass(e);

        float m1 = LiquidMass(a);
        float resid = m0 - m1 - a.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;

        int diffG = 0, diffM = 0;
        for (int i = 0; i < a.w.Length; i++)
        {
            if (a.w.g[i] != b.w.g[i]) diffG++;
            if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) diffM++;
        }

        bool ok = MinMass(a) >= 0f && pct <= 0.01f && diffG == 0 && diffM == 0;
        sb.AppendLine("C3 Столб 8x8x40 в мире 40x64x40 (границы X, Y, Z): масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + a.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", расхождений ID " + diffG + ", масс " + diffM + " => " + (ok ? "PASS" : "FAIL"));
    }

    // C4: песок падает через границу по Y, число клеток сохраняется
    void SandAcrossBoundary(StringBuilder sb)
    {
        var e = Make(40, 64, 40);
        Basin(e, 0);
        for (int y = 40; y < 44; y++)
            for (int z = 30; z < 34; z++)
                for (int x = 30; x < 34; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idSand);
        int n0 = Count(e, idSand);
        for (int t = 0; t < ticks; t++) e.sim.Step();
        int n1 = Count(e, idSand);

        int top = 0;
        for (int y = 0; y < e.w.sy; y++)
            for (int z = 0; z < e.w.sz; z++)
                for (int x = 0; x < e.w.sx; x++)
                    if (e.w.g[e.w.Idx(x, y, z)] == idSand && y > top) top = y;

        bool ok = n0 == n1 && top < 32;
        sb.AppendLine("C4 Песок 4x4x4 падает с y=40 через границу y=32: клеток " + n0 + " -> " + n1
            + ", макс. высота после " + top + " => " + (ok ? "PASS" : "FAIL"));
    }

    int DirtyCount(VoxelWorld w)
    {
        int n = 0;
        for (int c = 0; c < w.chunkDirty.Length; c++) if (w.chunkDirty[c]) n++;
        return n;
    }

    // C5: пометки грязных чанков, в том числе соседей на границе (координаты от размера чанка)
    void DirtyMarks(StringBuilder sb)
    {
        var w = new VoxelWorld(64, 64, 64);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);

        int cs = VoxelWorld.ChunkSize;
        int e0 = cs - 1;
        int e1 = cs;

        Array.Clear(w.chunkDirty, 0, w.chunkDirty.Length);
        ops.Create(w.Idx(cs / 2, cs / 2, cs / 2), idStone);
        int interior = DirtyCount(w);

        Array.Clear(w.chunkDirty, 0, w.chunkDirty.Length);
        int ia = w.Idx(e0, 10, 10);
        int ib = w.Idx(e1, 10, 10);
        ops.Create(ia, idStone);
        int edgeX = DirtyCount(w);
        int cA = ia >> VoxelWorld.ChunkShift;
        int cB = ib >> VoxelWorld.ChunkShift;
        bool edgeXok = w.chunkDirty[cA] && w.chunkDirty[cB];

        Array.Clear(w.chunkDirty, 0, w.chunkDirty.Length);
        ops.Create(w.Idx(e0, e0, e0), idStone);
        int corner = DirtyCount(w);
        // Диагонали нужны для углов поверхности. Сверяем обе фазы по адресам.
        var direct = (bool[])w.chunkDirty.Clone();
        Array.Clear(w.chunkDirty, 0, w.chunkDirty.Length);
        w.deferEvents = true;
        w.MarkDirty(w.Idx(e0, e0, e0));
        bool matches = DirtyCount(w) == 1;
        w.ApplyPendingFlags();
        w.deferEvents = false;
        for (int c = 0; c < w.chunkCount; c++)
        {
            w.ChunkCoords(c, out int x, out int y, out int z);
            matches &= direct[c] == (x <= 1 && y <= 1 && z <= 1) && direct[c] == w.chunkDirty[c];
        }

        Array.Clear(w.chunkDirty, 0, w.chunkDirty.Length);
        ops.Swap(w.Idx(e0, 10, 10), w.Idx(e1, 10, 10));
        int swapped = DirtyCount(w);

        bool ok = interior == 1 && edgeX == 2 && edgeXok && corner == 8 && matches && swapped == 2;
        sb.AppendLine("C5 Пометки (чанк " + cs + "): внутри " + interior + " (ожидается 1), у грани X " + edgeX + " (2), угол " + corner
            + " (8), адреса и отложенные пометки " + matches + ", обмен через границу " + swapped + " (2) => " + (ok ? "PASS" : "FAIL"));
    }
}
