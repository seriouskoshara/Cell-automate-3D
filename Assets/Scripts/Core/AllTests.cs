using System;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Все тесты одним нажатием (F9): F5 + F6 + F8 + уровни + сон + персонаж + колонки + кольцо + контрольные значения + замер производительности (PerfBench).
// Единый отчёт копируется в буфер обмена и пишется в AllTestsReport.txt
public class AllTests : MonoBehaviour
{
    public MaterialLibrary library;
    public float stepsPerSecond = 30f;

    public byte idStone = 1;
    public byte idSand = 3;
    public byte idWater = 6;
    public int seed = 777;

    MaterialRegistry reg;
    readonly StringBuilder captured = new StringBuilder();

    class Env
    {
        public VoxelWorld w;
        public CellOperations ops;
        public SimContext ctx;
        public SimulationManager sim;
    }

    void Update()
    {
        bool key = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.f9Key.wasPressedThisFrame) key = true;
#else
        if (Input.GetKeyDown(KeyCode.F9)) key = true;
#endif
        if (key) RunAll();
    }

    void OnGUI()
    {
        if (GUI.Button(new Rect(Screen.width - 190, Screen.height - 165, 180, 35), "ALL TESTS (F9)")) RunAll();
    }

    void OnLog(string condition, string stack, LogType type)
    {
        if (type == LogType.Log) captured.AppendLine(condition);
        else if (type == LogType.Warning) captured.AppendLine("[WARN] " + condition);
        else captured.AppendLine("[ERROR] " + condition);
    }

    [ContextMenu("Run All Tests")]
    public void RunAll()
    {
        if (library == null)
        {
            var wc = FindFirstObjectByType<WorldController>();
            if (wc != null) library = wc.library;
        }
        library = MaterialRegistry.Prepare(library);
        reg = new MaterialRegistry();
        reg.Build(library, stepsPerSecond);

        captured.Length = 0;
        Application.logMessageReceived += OnLog;
        try
        {
            var a = FindFirstObjectByType<SimTestRunner>();
            if (a != null) a.RunAll(); else captured.AppendLine("SimTestRunner не найден на сцене");
            var b = FindFirstObjectByType<SimMassTest>();
            if (b != null) b.Run(); else captured.AppendLine("SimMassTest не найден на сцене");
            var c = FindFirstObjectByType<ChunkTest>();
            if (c != null) c.Run(); else captured.AppendLine("ChunkTest не найден на сцене");
        }
        catch (Exception e) { captured.AppendLine("ОШИБКА ЗАПУСКА " + e.GetType().Name + ": " + e.Message); }
        finally { Application.logMessageReceived -= OnLog; }

        var sb = new StringBuilder();
        sb.AppendLine("##### ALL TESTS " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | Unity " + Application.unityVersion
            + " | " + (Application.isEditor ? "редактор" : "сборка") + " #####");
        sb.AppendLine();
        sb.Append(captured.ToString());
        sb.AppendLine();
        sb.AppendLine("=== Контрольные значения (T06 по условию) ===");
        Golden(sb);
        sb.AppendLine();
        sb.AppendLine("=== Уровни симуляции (4c) ===");
        try { Levels(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Сон чанков (4c-2) ===");
        try { SleepTests(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Персонаж (4c-0) ===");
        try { PlayerTests(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Колонки: пул и склад (4d-1) ===");
        try { ColumnTests(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Колонки: буферное кольцо и стриминг (4d-2) ===");
        try { RingTests(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Адаптивная частота воды ===");
        try { AdaptiveTests(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Замер производительности (PerfBench) ===");
        try { PerfBench.Run(sb, library, reg, stepsPerSecond, seed, idWater); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();

        string text = sb.ToString();
        int pass = Count(text, "PASS"), fail = Count(text, "FAIL"), err = Count(text, "ОШИБКА") + Count(text, "[ERROR]");
        string summary = ">>> ИТОГ: PASS " + pass + ", FAIL " + fail + ", ошибок " + err
            + (fail == 0 && err == 0 ? " => ВСЁ В ПОРЯДКЕ" : " => ЕСТЬ ПРОБЛЕМЫ");
        text += summary + "\n";

        GUIUtility.systemCopyBuffer = text;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.persistentDataPath, "AllTestsReport.txt"), text, Encoding.UTF8);
        }
        catch (Exception e) { Debug.LogWarning("Не записан отчёт: " + e.Message); }
        Debug.Log(text + "\n(Отчёт скопирован в буфер обмена)");
    }

    static int Count(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
        return n;
    }

    static string Norm(string s) { return s.Replace(',', '.'); }

    void Golden(StringBuilder sb)
    {
        string raw = captured.ToString();

        // Контрольные значения массы не сравниваются строками: сохранение массы проверяют сами тесты
        // (T05, F6, C2, C3, S3, L3, R2, R3) по невязке учёта с допуском, а отсечение остатков minMass допустимо в пределах допуска.

        // T06: вероятностный тест (зерно случайное), проверяем по условию, а не по точным числам.
        // Разбираем исходный текст (запятые не заменяем).
        var m = Regex.Match(raw, @"дерево\s+(\d+)\s*->\s*(\d+)\s*,\s*пик дыма\s+(\d+)\s*,\s*песок\s+(\d+)\s*->\s*мокрого песка\s+(\d+)");
        if (!m.Success)
        {
            sb.AppendLine("FAIL T06: строка результата не найдена");
        }
        else
        {
            int w0 = int.Parse(m.Groups[1].Value), w1 = int.Parse(m.Groups[2].Value);
            int smoke = int.Parse(m.Groups[3].Value);
            int s0 = int.Parse(m.Groups[4].Value), wet = int.Parse(m.Groups[5].Value);
            bool ok = w1 < w0 && smoke > 0 && wet == s0;
            sb.AppendLine((ok ? "PASS" : "FAIL") + " T06 по условию: дерево " + w0 + "->" + w1 + " (< " + w0 + "), пик дыма " + smoke
                + " (> 0), песок " + s0 + " -> мокрого " + wet + " (равны)");
        }
    }

    // ---------- вспомогательное ----------
    Env Make(int sx, int sy, int sz)
    {
        var e = new Env();
        e.w = new VoxelWorld(sx, sy, sz);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(reg.kind);
        e.ctx = new SimContext(e.w, e.ops, reg, new SimRandom((uint)seed));
        e.sim = new SimulationManager(e.ctx);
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

    int CountId(Env e, byte id)
    {
        int n = 0;
        for (int i = 0; i < e.w.Length; i++) if (e.w.g[i] == id) n++;
        return n;
    }

    // ---------- уровни симуляции ----------
    void Levels(StringBuilder sb)
    {
        // L1: ближний чанк считается каждый тик, дальний раз в 4 тика
        var e1 = Make(128, 32, 128);
        e1.sim.useLevels = true; e1.sim.fullRadius = 1; e1.sim.reducedPeriod = 4;
        e1.sim.SetFocus(10, 10, 10);
        int near = 0, far = 0;
        int farChunk = (0 * e1.w.ncz + 3) * e1.w.ncx + 3;
        for (int t = 0; t < 8; t++)
        {
            e1.sim.Step();
            if (e1.w.chunkActive[0]) near++;
            if (e1.w.chunkActive[farChunk]) far++;
        }
        bool ok1 = near == 8 && far == 2;
        sb.AppendLine("L1 Расписание за 8 тиков: ближний чанк " + near + " раз (ожидается 8), дальний " + far + " (2), активных в последнем тике "
            + e1.sim.activeChunks + " из " + e1.w.chunkCount + " => " + (ok1 ? "PASS" : "FAIL"));

        // L2: при fullRadius на весь мир результат совпадает с выключенными уровнями
        var a = Make(64, 32, 64);
        var b = Make(64, 32, 64);
        b.sim.useLevels = true; b.sim.fullRadius = 99; b.sim.reducedPeriod = 4; b.sim.SetFocus(5, 5, 5);
        foreach (var e in new[] { a, b })
        {
            Basin(e, 3);
            for (int y = 8; y < 14; y++)
                for (int z = 30; z < 36; z++)
                    for (int x = 30; x < 36; x++)
                        e.ops.Create(e.w.Idx(x, y, z), idSand);
        }
        for (int t = 0; t < 150; t++) { a.sim.Step(); b.sim.Step(); }
        int dg = 0, dm = 0;
        for (int i = 0; i < a.w.Length; i++)
        {
            if (a.w.g[i] != b.w.g[i]) dg++;
            if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) dm++;
        }
        sb.AppendLine("L2 Уровни при полном радиусе = без уровней: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));

        // L3: масса воды сохраняется через границы между Full и Reduced
        var e3 = Make(192, 16, 64);
        e3.sim.useLevels = true; e3.sim.fullRadius = 1; e3.sim.reducedPeriod = 4; e3.sim.SetFocus(5, 5, 5);
        Basin(e3, 3);
        float m0 = LiquidMass(e3);
        int minActive = int.MaxValue;
        for (int t = 0; t < 300; t++)
        {
            e3.sim.Step();
            if (e3.sim.activeChunks < minActive) minActive = e3.sim.activeChunks;
        }
        float m1 = LiquidMass(e3);
        float resid = m0 - m1 - e3.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        bool ok3 = pct <= 0.01f && minActive < e3.w.chunkCount;
        sb.AppendLine("L3 Бассейн 192x16x64 через границы Full/Reduced: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e3.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", мин. активных чанков " + minActive + " из " + e3.w.chunkCount + " => " + (ok3 ? "PASS" : "FAIL"));
    }

    // ---------- сон чанков ----------
    Env ColumnWorld()
    {
        var e = Make(40, 64, 40);
        e.sim.useSleep = true;
        Basin(e, 0);
        for (int y = 1; y <= 40; y++)
            for (int z = 28; z < 36; z++)
                for (int x = 28; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idWater, 1f);
        return e;
    }

    void SleepTests(StringBuilder sb)
    {
        // S1: мир из одного камня засыпает целиком
        var e = Make(64, 32, 64);
        e.sim.useSleep = true;
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 64; x++)
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), idStone);
        for (int t = 0; t < 32; t++) e.sim.Step();
        bool ok1 = e.sim.sleepingChunks == e.w.chunkCount && e.sim.activeChunks == 0;
        sb.AppendLine("S1 Каменный пол: спит " + e.sim.sleepingChunks + " из " + e.w.chunkCount + ", активных " + e.sim.activeChunks
            + " (ожидается все спят, 0 активных) => " + (ok1 ? "PASS" : "FAIL"));

        // S2: правка на границе чанка будит чанк и соседа, песок падает, затем всё снова засыпает
        e.ops.Create(e.w.Idx(31, 10, 10), idSand);
        e.sim.Step();
        int woke = e.sim.activeChunks;
        for (int t = 0; t < 80; t++) e.sim.Step();
        bool landed = e.w.g[e.w.Idx(31, 4, 10)] == idSand && CountId(e, idSand) == 1;
        for (int t = 0; t < 60; t++) e.sim.Step();
        bool again = e.sim.sleepingChunks == e.w.chunkCount;
        bool ok2 = woke == 2 && landed && again;
        sb.AppendLine("S2 Песок на границе чанков: проснулось " + woke + " (ожидается 2), упал на пол " + landed
            + ", снова спят все " + again + " => " + (ok2 ? "PASS" : "FAIL"));

        // S3: вода из столба со сном сохраняет массу, часть чанков засыпает
        var c1 = ColumnWorld();
        float m0 = LiquidMass(c1);
        for (int t = 0; t < 600; t++) c1.sim.Step();
        float m1 = LiquidMass(c1);
        float resid = m0 - m1 - c1.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        int slept = c1.sim.sleepingChunks;
        bool ok3 = pct <= 0.01f && slept >= 1;
        sb.AppendLine("S3 Столб воды 600 тиков со сном: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + c1.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", спит " + slept + " из " + c1.w.chunkCount + " => " + (ok3 ? "PASS" : "FAIL"));

        // S4: детерминизм со сном
        var c2 = ColumnWorld();
        for (int t = 0; t < 600; t++) c2.sim.Step();
        int dg = 0, dm = 0;
        for (int i = 0; i < c1.w.Length; i++)
        {
            if (c1.w.g[i] != c2.w.g[i]) dg++;
            if (Mathf.Abs(c1.w.mass[i] - c2.w.mass[i]) > 1e-6f) dm++;
        }
        sb.AppendLine("S4 Два прогона столба со сном: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));
    }

    // ---------- персонаж ----------
    // Пол: камень на y<4. Платформа высотой ph начинается с клетки px по X (ph = 0 - без платформы)
    Env FlatWorld(int px, int ph)
    {
        var e = Make(128, 64, 64);
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 128; x++)
            {
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), idStone);
                if (ph > 0 && x >= px)
                    for (int y = 4; y < 4 + ph; y++) e.ops.Create(e.w.Idx(x, y, z), idStone);
            }
        return e;
    }

    void Walk(PlayerController p, float vs, int frames, float mz, bool jump)
    {
        for (int f = 0; f < frames; f++) p.Step(1f / 60f, 90f, vs, 0f, mz, jump);
    }

    void PlayerTests(StringBuilder sb)
    {
        float vs = 0.25f;

        // P1: падает и встаёт на пол
        {
            var e = FlatWorld(0, 0);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 12f * vs, 32.5f * vs);
            Walk(p, vs, 120, 0f, false);
            bool ok = Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P1 Падение на пол: высота " + p.pos.y.ToString("F3") + " (ожидается " + (4f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P2: ходьба через границы чанков по X
        {
            var e = FlatWorld(0, 0);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 180, 1f, false);
            bool ok = p.pos.x / vs > 75f && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P2 Ходьба 3 с через x=32 и x=64: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 75), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P3: стена высотой 10
        {
            var e = FlatWorld(50, 10);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 50f * vs && p.pos.x > 45f * vs;
            sb.AppendLine("P3 Стена: клетка X " + (p.pos.x / vs).ToString("F1") + " (между 45 и 50) => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P4: ступенька в 1 воксель берётся без прыжка
        {
            var e = FlatWorld(40, 1);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x > 45f * vs && Mathf.Abs(p.pos.y - 5f * vs) < 0.01f;
            sb.AppendLine("P4 Ступенька 1 воксель: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (ожидается " + (5f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P5: ступенька в 2 вокселя без прыжка не берётся
        {
            var e = FlatWorld(40, 2);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 40f * vs && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P5 Ступенька 2 вокселя без прыжка: клетка X " + (p.pos.x / vs).ToString("F1") + " (< 40), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P6: с прыжком ступеньку в 2 вокселя берёт
        {
            var e = FlatWorld(40, 2);
            var p = new PlayerController(e.w, reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, true);
            bool ok = p.pos.x > 45f * vs && p.pos.y >= 6f * vs - 0.01f;
            sb.AppendLine("P6 Ступенька 2 вокселя с прыжком: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (>= " + (6f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }
    }

    // ---------- колонки: пул и склад ----------
    Env ColumnsWorld()
    {
        var e = Make(64, 64, 64);
        Basin(e, 3);
        for (int y = 8; y < 14; y++)
            for (int z = 30; z < 36; z++)
                for (int x = 30; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idSand);
        for (int y = 20; y < 26; y++)
            for (int z = 40; z < 46; z++)
                for (int x = 20; x < 26; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idWater, 1f);
        return e;
    }

    static bool SameBytes(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static bool SameFloats(float[] a, float[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static double SumMass(VoxelWorld w)
    {
        double s = 0;
        for (int i = 0; i < w.mass.Length; i++) s += w.mass[i];
        return s;
    }

    void ColumnTests(StringBuilder sb)
    {
        // D1: выгрузка обнуляет колонку, остальной мир не трогает, загрузка возвращает всё побитно
        {
            var e = ColumnsWorld();
            for (int t = 0; t < 100; t++) e.sim.Step();
            var g0 = (byte[])e.w.g.Clone();
            var m0 = (float[])e.w.mass.Clone();
            var st = new ColumnStore(e.w);

            bool un = st.Unload(1, 1);
            int nonzeroInColumn = 0;
            bool othersSame = true;
            int v = VoxelWorld.ChunkVolume;
            for (int c = 0; c < e.w.chunkCount; c++)
            {
                int cx, cy, cz;
                e.w.ChunkCoords(c, out cx, out cy, out cz);
                bool inCol = cx == 1 && cz == 1;
                int b = c << VoxelWorld.ChunkShift;
                for (int i = b; i < b + v; i++)
                {
                    if (inCol) { if (e.w.g[i] != 0 || e.w.mass[i] != 0f) nonzeroInColumn++; }
                    else if (e.w.g[i] != g0[i] || e.w.mass[i] != m0[i]) othersSame = false;
                }
            }
            bool stateUn = !st.IsLoaded(1, 1) && st.StoredCount == 1;
            bool again = st.Unload(1, 1);
            bool ld = st.Load(1, 1);
            bool loadAgain = st.Load(1, 1);
            bool same = SameBytes(e.w.g, g0) && SameFloats(e.w.mass, m0);
            bool ok = un && !again && ld && !loadAgain && stateUn && nonzeroInColumn == 0 && othersSame && same && st.StoredCount == 0;
            sb.AppendLine("D1 Выгрузка/загрузка колонки (1,1): обнулена " + (nonzeroInColumn == 0) + ", остальной мир без изменений " + othersSame
                + ", после загрузки побитно равно " + same + ", повторные вызовы отклонены " + (!again && !loadAgain)
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // D2: масса не теряется в складе, буферы пула используются повторно
        {
            var e = ColumnsWorld();
            for (int t = 0; t < 60; t++) e.sim.Step();
            var g0 = (byte[])e.w.g.Clone();
            var m0 = (float[])e.w.mass.Clone();
            double before = SumMass(e.w);
            var st = new ColumnStore(e.w);

            st.Unload(0, 0);
            st.Unload(1, 1);
            double inWorld = SumMass(e.w);
            double inStore = st.StoredMass();
            bool massOk = Math.Abs(before - (inWorld + inStore)) < 1e-6 && inStore > 0.0;
            int allocTwo = st.allocated;
            int freeAfterUnload = st.PoolFree;

            st.Load(0, 0);
            st.Load(1, 1);
            int freeAfterLoad = st.PoolFree;
            st.Unload(0, 1);
            bool reuse = st.allocated == 2 && st.PoolFree == 1;
            st.Load(0, 1);

            bool same = SameBytes(e.w.g, g0) && SameFloats(e.w.mass, m0);
            bool ok = massOk && allocTwo == 2 && freeAfterUnload == 0 && freeAfterLoad == 2 && reuse && same;
            sb.AppendLine("D2 Масса: в мире " + inWorld.ToString("F3") + " + в складе " + inStore.ToString("F3") + " = " + before.ToString("F3")
                + ", буферов создано " + st.allocated + " (ожидается 2), свободных в пуле после загрузки " + freeAfterLoad
                + " (2), повторное использование " + reuse + ", мир после всех циклов побитно равен " + same
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // D3: выгрузка и сразу загрузка колонки между тиками не меняет ход симуляции
        {
            var a = ColumnsWorld();
            var b = ColumnsWorld();
            var st = new ColumnStore(b.w);
            for (int t = 0; t < 200; t++)
            {
                if (t == 100) { st.Unload(1, 1); st.Load(1, 1); }
                a.sim.Step();
                b.sim.Step();
            }
            int dg = 0, dm = 0;
            for (int i = 0; i < a.w.Length; i++)
            {
                if (a.w.g[i] != b.w.g[i]) dg++;
                if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) dm++;
            }
            sb.AppendLine("D3 Выгрузка + загрузка на тике 100 из 200: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));
        }
    }

    // ---------- колонки: буферное кольцо и стриминг ----------
    // Есть ли выгруженная колонка в пределах ring колонок от (cx, cz), включая саму
    static bool UnloadedNear(VoxelWorld w, ColumnStore st, int cx, int cz, int ring)
    {
        for (int dz = -ring; dz <= ring; dz++)
            for (int dx = -ring; dx <= ring; dx++)
            {
                int qx = cx + dx, qz = cz + dz;
                if (qx < 0 || qz < 0 || qx >= w.ncx || qz >= w.ncz) continue;
                if (!st.IsLoaded(qx, qz)) return true;
            }
        return false;
    }

    // Активных чанков, у которых в пределах кольца есть выгруженная колонка; и макс. cx среди активных
    static int RingViolations(VoxelWorld w, ColumnStore st, int ring, ref int maxActiveCx)
    {
        int viol = 0;
        for (int c = 0; c < w.chunkCount; c++)
        {
            if (!w.chunkActive[c]) continue;
            int cx, cy, cz;
            w.ChunkCoords(c, out cx, out cy, out cz);
            if (cx > maxActiveCx) maxActiveCx = cx;
            if (UnloadedNear(w, st, cx, cz, ring)) viol++;
        }
        return viol;
    }

    // Мир в пустых колонках должен оставаться пустым (в мире нет ничего, что потом перезапишется загрузкой)
    static int DirtyUnloaded(VoxelWorld w, ColumnStore st)
    {
        int bad = 0;
        int v = VoxelWorld.ChunkVolume;
        for (int cz = 0; cz < w.ncz; cz++)
            for (int cx = 0; cx < w.ncx; cx++)
            {
                if (st.IsLoaded(cx, cz)) continue;
                for (int cy = 0; cy < w.ncy; cy++)
                {
                    int b = ((cy * w.ncz + cz) * w.ncx + cx) << VoxelWorld.ChunkShift;
                    for (int i = b; i < b + v; i++)
                        if (w.g[i] != 0 || w.mass[i] != 0f) bad++;
                }
            }
        return bad;
    }

    void RingCheck(int ring, out int viol, out int maxCx)
    {
        var e = Make(192, 32, 64);
        Basin(e, 2);
        e.sim.borderRing = ring;
        var st = new ColumnStore(e.w);
        st.Unload(5, 0);
        st.Unload(5, 1);
        viol = 0;
        maxCx = -1;
        for (int t = 0; t < 60; t++)
        {
            e.sim.Step();
            viol += RingViolations(e.w, st, ring, ref maxCx);
        }
    }

    // ---------- адаптивная частота воды ----------
    // Частота зависит от измеренного времени, поэтому проверяются инварианты, а не точные значения:
    // масса сохраняется (невязка в допуске) и частота лежит в пределах [нижняя граница, liquidRateMax]
    void AdaptiveTests(StringBuilder sb)
    {
        var e = ColumnWorld();
        e.sim.stepsPerSecond = stepsPerSecond;
        e.sim.adaptiveLiquid = true;
        e.sim.liquidRateMax = 60f;
        e.sim.liquidRateMin = 5f;
        e.sim.liquidShare = 0.25f;
        e.sim.liquidSpeedComp = true;
        e.sim.liquidSpeedMax = 2f;

        float m0 = LiquidMass(e);
        float rLow = float.MaxValue, rHigh = 0f;
        for (int t = 0; t < 600; t++)
        {
            e.sim.Step();
            if (e.sim.liquidRate < rLow) rLow = e.sim.liquidRate;
            if (e.sim.liquidRate > rHigh) rHigh = e.sim.liquidRate;
        }
        float m1 = LiquidMass(e);
        float resid = m0 - m1 - e.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        float lo = Mathf.Max(e.sim.liquidRateMin, stepsPerSecond * 2f / Mathf.Max(2, e.sim.sleepAfter));
        bool inRange = rLow >= lo - 0.001f && rHigh <= e.sim.liquidRateMax + 0.001f;
        bool ok = pct <= 0.01f && inRange;
        sb.AppendLine("A1 Адаптивная вода, столб 600 тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", частота воды " + rLow.ToString("F1") + " ... " + rHigh.ToString("F1") + " шаг/с (допустимо " + lo.ToString("F1") + " ... "
            + e.sim.liquidRateMax.ToString("F1") + "), Flow " + e.sim.flowMs.ToString("F2") + " мс => " + (ok ? "PASS" : "FAIL"));
    }

    void RingTests(StringBuilder sb)
    {
        // R1: активные чанки никогда не соседствуют с выгруженными: кольцо 1 и кольцо 2
        {
            int v1, c1, v2, c2;
            RingCheck(1, out v1, out c1);
            RingCheck(2, out v2, out c2);
            bool ok = v1 == 0 && v2 == 0 && c1 == 3 && c2 == 2;
            sb.AppendLine("R1 Кольцо X=1: нарушений " + v1 + ", последняя активная колонка " + c1 + " (ожидается 3); кольцо X=2: нарушений "
                + v2 + ", последняя активная колонка " + c2 + " (ожидается 2) => " + (ok ? "PASS" : "FAIL"));
        }

        // R2: колонки выгружены на 400 тиков: в пустых колонках ничего нет, масса мира и склада сохраняется
        {
            var e = Make(192, 32, 64);
            Basin(e, 2);
            e.sim.borderRing = 1;
            var st = new ColumnStore(e.w);
            double m0 = SumMass(e.w);
            for (int t = 0; t < 40; t++) e.sim.Step();
            st.Unload(5, 0);
            st.Unload(5, 1);
            for (int t = 0; t < 400; t++) e.sim.Step();
            int dirty = DirtyUnloaded(e.w, st);
            double now = SumMass(e.w) + st.StoredMass();
            double resid = m0 + e.ops.createdMass - e.ops.destroyedMass - e.ops.removedMass - now;
            double pct = m0 > 0.0 ? Math.Abs(resid) / m0 * 100.0 : 0.0;
            bool ok = dirty == 0 && pct <= 0.01;
            sb.AppendLine("R2 Две колонки выгружены на 400 тиков: клеток в пустых колонках " + dirty + ", масса " + m0.ToString("F3") + " -> "
                + now.ToString("F3") + " (мир + склад), отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // R3: стриминг: точка отсчёта проходит весь мир, колонки загружаются и выгружаются, инварианты держатся.
        // Тест восстановлен 17 декабря 2026 и прошёл (PASS) в первом же запуске F9.
        {
            var e = Make(192, 32, 64);
            Basin(e, 2);
            e.sim.borderRing = 1;
            var st = new ColumnStore(e.w);
            var sm = new ColumnStreamer(e.w, st);
            sm.loadRadius = 2;
            sm.unloadMargin = 1;
            double m0 = SumMass(e.w);
            int viol = 0, maxCx = -1, maxStored = 0;
            const int ticks = 360;
            for (int t = 0; t < ticks; t++)
            {
                int fx = Mathf.Min(e.w.sx - 1, t * e.w.sx / ticks);
                sm.Update(fx >> VoxelWorld.ChunkBits, 1);
                e.sim.Step();
                viol += RingViolations(e.w, st, 1, ref maxCx);
                if (st.StoredCount > maxStored) maxStored = st.StoredCount;
            }
            int dirty = DirtyUnloaded(e.w, st);
            double now = SumMass(e.w) + st.StoredMass();
            double resid = m0 + e.ops.createdMass - e.ops.destroyedMass - e.ops.removedMass - now;
            double pct = m0 > 0.0 ? Math.Abs(resid) / m0 * 100.0 : 0.0;
            bool ok = viol == 0 && dirty == 0 && pct <= 0.01 && maxStored > 0;
            sb.AppendLine("R3 Стриминг вдоль мира за " + ticks + " тиков: нарушений кольца " + viol + ", клеток в пустых колонках " + dirty
                + ", макс. выгружено колонок " + maxStored + " (> 0), масса " + m0.ToString("F3") + " -> " + now.ToString("F3")
                + ", невязка " + resid.ToString("F4") + " => " + (ok ? "PASS" : "FAIL"));
        }
    }
}