using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Тестовый режим v0.2 (шаг 6): T01-T06 и замеры времени тика.
// Работает в отдельных мирах, живую сцену не меняет.
public class SimTestRunner : MonoBehaviour
{
    [Header("Библиотека (та же, что в WorldController)")]
    public MaterialLibrary library;
    public float stepsPerSecond = 30f;

    [Header("ID материалов (порядок стандартной библиотеки)")]
    public byte idStone = 1;
    public byte idSand = 3;
    public byte idWetSand = 4;
    public byte idWater = 6;
    public byte idWood = 8;
    public byte idIce = 9;
    public byte idFire = 10;
    public byte idSmoke = 11;
    public byte idSteam = 12;

    [Header("Параметры")]
    public int testSeed = 777;
    public int ticksT01 = 300;
    public int ticksT05 = 300;
    public int benchWarmup = 300;
    public int benchTicks = 100;

    MaterialRegistry reg;
    StringBuilder rep;
    string lastReport = "";

    class Env
    {
        public VoxelWorld w;
        public CellOperations ops;
        public SimContext c;
        public SimulationManager sim;
    }

    void Update()
    {
        if (WorldController.MapOpen) return;
        bool key = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.f5Key.wasPressedThisFrame) key = true;
#else
        if (Input.GetKeyDown(KeyCode.F5)) key = true;
#endif
        if (key) RunAll();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen) return;
        if (GUI.Button(new Rect(Screen.width - 190, Screen.height - 45, 180, 35), "Run tests (F5)")) RunAll();
    }

    [ContextMenu("Run All Tests")]
    public void RunAll()
    {
        library = MaterialRegistry.Prepare(library);
        reg = new MaterialRegistry();
        reg.Build(library, stepsPerSecond);

        rep = new StringBuilder();
        rep.AppendLine("=== Cell Automate 3D: отчёт тестов v0.2 ===");
        rep.AppendLine("Дата: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        rep.AppendLine("Unity: " + Application.unityVersion + " | Редактор: " + Application.isEditor);
        rep.AppendLine("CPU: " + SystemInfo.processorType + " x" + SystemInfo.processorCount);
        rep.AppendLine("RAM МБ: " + SystemInfo.systemMemorySize + " | GPU: " + SystemInfo.graphicsDeviceName);
        rep.AppendLine("Материалов в реестре: " + reg.n);
        rep.AppendLine();

        if (!CheckIds()) { Finish(); return; }

        Safe("T01", T01);
        Safe("T02", T02);
        Safe("T03", T03);
        Safe("T04", T04);
        Safe("T05", T05);
        Safe("T06", T06);
        rep.AppendLine("T07: не автоматизирован. Ядро не обращается к рендереру (SimulationManager работает только с VoxelWorld),");
        rep.AppendLine("     тесты выше идут при включённом рендерере сцены. Формально закрывается ручным сравнением (см. инструкцию).");
        rep.AppendLine("T08: ручная проверка (см. инструкцию).");
        rep.AppendLine();
        rep.AppendLine("--- Замеры времени тика (сетка 64x40x64) ---");
        Safe("Bench", Bench);
        Finish();
    }

    void Finish()
    {
        lastReport = rep.ToString();
        string path = Path.Combine(Application.persistentDataPath, "SimTestReport.txt");
        try { File.WriteAllText(path, lastReport, Encoding.UTF8); } catch (Exception e) { UnityEngine.Debug.LogWarning("Не записан отчёт: " + e.Message); }
        UnityEngine.Debug.Log(lastReport + "\nФайл отчёта: " + path);
    }

    void Safe(string name, Action a)
    {
        try { a(); }
        catch (Exception e) { rep.AppendLine(name + ": ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
    }

    bool CheckIds()
    {
        bool ok = true;
        ok &= Chk("Stone", idStone, MatKind.Solid);
        ok &= Chk("Sand", idSand, MatKind.Powder);
        ok &= Chk("Water", idWater, MatKind.Liquid);
        ok &= Chk("Ice", idIce, MatKind.Solid);
        ok &= Chk("Steam", idSteam, MatKind.Gas);
        if (!ok) rep.AppendLine("Исправьте ID материалов в Inspector компонента SimTestRunner и повторите.");
        return ok;
    }

    bool Chk(string name, byte id, MatKind expect)
    {
        if (id == 0 || id >= reg.n) { rep.AppendLine("ID " + name + "=" + id + " вне реестра"); return false; }
        if (reg.kind[id] != expect) { rep.AppendLine("ID " + name + "=" + id + ": тип " + reg.kind[id] + ", ожидался " + expect); return false; }
        return true;
    }

    Env Make(int sx, int sy, int sz, uint seed)
    {
        var e = new Env();
        e.w = new VoxelWorld(sx, sy, sz);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(reg.kind);
        e.c = new SimContext(e.w, e.ops, reg, new SimRandom(seed));
        e.sim = new SimulationManager(e.c);
        return e;
    }

    // Каменный пол и стенки по периметру, вода в 2 слоя внутри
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

    // ---------- T01 ----------
    void T01()
    {
        var a = RunScenarioT01();
        var b = RunScenarioT01();
        int diffG = 0, diffM = 0, diffState = 0;
        for (int i = 0; i < a.w.Length; i++)
        {
            if (a.w.g[i] != b.w.g[i]) diffG++;
            if (a.w.state[i] != b.w.state[i]) diffState++;
            if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) diffM++;
        }
        bool ok = diffG == 0 && diffM == 0 && diffState == 0;
        rep.AppendLine("T01 " + (ok ? "PASS" : "FAIL") + ": " + ticksT01 + " тиков x2, расхождений ID=" + diffG + ", масс=" + diffM + ", состояний=" + diffState);
    }

    Env RunScenarioT01()
    {
        var e = Make(16, 16, 16, (uint)testSeed);
        Basin(e, 2);
        for (int y = 5; y < 9; y++)
            for (int z = 6; z < 10; z++)
                for (int x = 6; x < 10; x++) e.ops.Create(e.w.Idx(x, y, z), idSand);
        for (int t = 0; t < ticksT01; t++) e.sim.Step();
        return e;
    }

    // ---------- T02 ----------
    void T02()
    {
        var e = Make(3, 3, 3, 1);
        int i = e.w.Idx(1, 1, 1);
        e.ops.Create(i, idWater, 1f); float m1 = e.w.mass[i];
        e.w.state[i] = 113;
        e.ops.Clear(i); float m2 = e.w.mass[i]; byte g2 = e.w.g[i];
        bool reset = e.w.state[i] == 0;
        e.w.state[i] = 47;
        e.ops.Create(i, idWater, 1f); float m3 = e.w.mass[i];
        bool ok = reset && e.w.state[i] == 0 && Mathf.Approximately(m1, 1f) && m2 == 0f && g2 == 0 && Mathf.Approximately(m3, 1f);
        rep.AppendLine("T02 " + (ok ? "PASS" : "FAIL") + ": массы " + m1 + ", " + m2 + ", " + m3);
    }

    // ---------- T03 ----------
    void T03()
    {
        rep.AppendLine("T03 Ice->Water: " + TransformTest(idIce));
        rep.AppendLine("T03 Steam->Water: " + TransformTest(idSteam));
    }

    string TransformTest(byte src)
    {
        var e = Make(3, 3, 3, 1);
        for (int i = 0; i < e.w.Length; i++) e.ops.Create(i, idStone);
        int c = e.w.Idx(1, 1, 1);
        e.ops.Create(c, src);
        e.w.state[c] = 127;
        e.ops.Transform(c, idWater);
        e.sim.Step();
        bool ok = e.w.state[c] == 0 && e.w.g[c] == idWater && e.w.mass[c] > 0.99f;
        return (ok ? "PASS" : "FAIL") + " (материал " + e.w.g[c] + ", масса " + e.w.mass[c].ToString("F3") + ")";
    }

    // ---------- T04 ----------
    void T04()
    {
        var e = Make(3, 3, 3, 1);
        int a = e.w.Idx(1, 2, 1), b = e.w.Idx(1, 1, 1);
        e.ops.Create(a, idSand);
        e.ops.Create(b, idWater, 0.4f);
        e.w.state[a] = 31; e.w.state[b] = 242;
        e.ops.Swap(a, b);
        bool ok = e.w.state[a] == 242 && e.w.state[b] == 31 && e.w.g[a] == idWater && Mathf.Approximately(e.w.mass[a], 0.4f)
               && e.w.g[b] == idSand && e.w.mass[b] == 0f;
        rep.AppendLine("T04 " + (ok ? "PASS" : "FAIL") + ": вода сверху масса " + e.w.mass[a] + ", песок снизу масса " + e.w.mass[b]);
    }

    // ---------- T05 ----------
    void T05()
    {
        var e = Make(12, 8, 12, (uint)testSeed);
        Basin(e, 2);
        float m0 = LiquidMass(e);
        float minM = float.MaxValue;
        for (int t = 0; t < ticksT05; t++)
        {
            e.sim.Step();
            for (int i = 0; i < e.w.Length; i++) if (e.w.mass[i] < minM) minM = e.w.mass[i];
        }
        float m1 = LiquidMass(e);
        float removed = e.ops.removedMass;
        float resid = m0 - m1 - removed;
        float pct = m0 > 0 ? Mathf.Abs(resid) / m0 * 100f : 0f;
        bool ok = minM >= 0f && pct <= 0.01f;
        rep.AppendLine("T05 " + (ok ? "PASS" : "FAIL (см. невязку)") + ": начальная масса " + m0.ToString("F3")
            + ", конечная " + m1.ToString("F3") + ", отсечено " + removed.ToString("F3")
            + " (" + e.ops.removedCells + " клеток), невязка " + resid.ToString("F4") + " (" + pct.ToString("F4")
            + "% при допуске 0,01%), мин. масса " + minM.ToString("F4"));
        rep.AppendLine("     Отсечённая масса учитывается отдельно, потеря от minMass не считается погрешностью округления.");
    }

    // ---------- T06 (информационный) ----------
    void T06()
    {
        if (idWood >= reg.n || idFire >= reg.n || idWetSand >= reg.n || idSmoke >= reg.n)
        { rep.AppendLine("T06: пропущен, ID вне реестра"); return; }

        var e = Make(16, 12, 16, (uint)testSeed);
        Basin(e, 2);
        // Теперь вода тушит горящую древесину. Сухой очаг отделён от
        // бассейна камнем; тушение проверяется отдельно в ReactionTests.
        for (int z = 4; z < 8; z++)
            for (int x = 4; x < 8; x++)
            {
                e.ops.Create(e.w.Idx(x, 3, z), idStone);
                e.ops.Create(e.w.Idx(x, 4, z), idWood);
            }
        int sandY = 5;
        for (int z = 10; z < 13; z++)
            for (int x = 10; x < 13; x++) e.ops.Create(e.w.Idx(x, sandY, z), idSand);

        int wood0 = Count(e, idWood), sand0 = Count(e, idSand);
        int maxSmoke = 0;
        for (int t = 0; t < 400; t++)
        {
            if (t < 16)
                for (int z = 4; z < 8; z++)
                    for (int x = 4; x < 8; x++)
                    {
                        int fire = e.w.Idx(x, 5, z);
                        if (e.w.g[fire] == 0) e.ops.Create(fire, idFire);
                    }
            e.sim.Step();
            maxSmoke = Mathf.Max(maxSmoke, Count(e, idSmoke));
        }
        int wood1 = Count(e, idWood), wet = Count(e, idWetSand);
        rep.AppendLine("T06 (информационно, вероятностные реакции): дерево " + wood0 + "->" + wood1
            + ", пик дыма " + maxSmoke + ", песок " + sand0 + " -> мокрого песка " + wet);
    }

    int Count(Env e, byte id)
    {
        int n = 0;
        for (int i = 0; i < e.w.Length; i++) if (e.w.g[i] == id) n++;
        return n;
    }

    // ---------- Замеры ----------
    void Bench()
    {
        var empty = Make(64, 40, 64, (uint)testSeed);
        BenchRun("Пустая сцена", empty, 0);

        var still = Make(64, 40, 64, (uint)testSeed);
        Basin(still, 2);
        BenchRun("Неподвижный бассейн", still, benchWarmup);

        var flow = Make(64, 40, 64, (uint)testSeed);
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 64; x++) flow.ops.Create(flow.w.Idx(x, 0, z), idStone);
        for (int y = 1; y < 21; y++)
            for (int z = 28; z < 36; z++)
                for (int x = 28; x < 36; x++) flow.ops.Create(flow.w.Idx(x, y, z), idWater, 1f);
        BenchRun("Активный поток", flow, 0);
    }

    void BenchRun(string name, Env e, int warmup)
    {
        for (int t = 0; t < warmup; t++) e.sim.Step();
        var times = new List<double>();
        long mem0 = GC.GetTotalMemory(false);
        var sw = new Stopwatch();
        for (int t = 0; t < benchTicks; t++)
        {
            sw.Restart();
            e.sim.Step();
            sw.Stop();
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        long mem1 = GC.GetTotalMemory(false);
        times.Sort();
        double med = times[times.Count / 2];
        double p95 = times[Mathf.Min(times.Count - 1, (int)(times.Count * 0.95))];
        rep.AppendLine(name + ": медиана " + med.ToString("F2") + " мс, p95 " + p95.ToString("F2")
            + " мс, тиков " + benchTicks + ", прогрев " + warmup + ", изм. памяти " + ((mem1 - mem0) / 1024) + " КБ");
    }
}