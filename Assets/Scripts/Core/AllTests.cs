using System;
using System.Text;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Все тесты одним нажатием (F9). Этот файл только запускает проверки и собирает отчёт.
// Сами проверки лежат в Assets/AllTests: GoldenTests, LevelTests, SleepTests, PlayerTests,
// ColumnTests, RingTests, AdaptiveTests, WaterSurfaceTests, ShotgunTests, BlockModelTests, BlockRigTests,
// PerfBench, TestFixture, SimTestRunner (F5), SimMassTest (F6), ChunkTest.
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

    void Update()
    {
        if (WorldController.MapOpen) return;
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
        if (WorldController.MapOpen || WorldController.HudHidden) return;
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
        Passed = false;
        var wc = FindAnyObjectByType<WorldController>();
        if (wc != null) wc.JoinSimulation();
        if (library == null && wc != null) library = wc.library;
        // Тестовые миры не должны отправлять потерю опоры в живую сцену.
        bool support = SupportEvents.Enabled;
        SupportEvents.Enabled = false;
        try { RunSuite(); }
        finally { SupportEvents.Enabled = support; }
    }

    void RunSuite()
    {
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

        var fix = new TestFixture(reg, seed, idStone, idSand, idWater, stepsPerSecond);

        var sb = new StringBuilder();
        sb.AppendLine("##### ALL TESTS " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | Unity " + Application.unityVersion
            + " | " + (Application.isEditor ? "редактор" : "сборка") + " #####");
        sb.AppendLine();
        sb.Append(captured.ToString());
        sb.AppendLine();
        sb.AppendLine("=== Состояние и карточки реакций ===");
        try { AudioTests.Run(fix,library); sb.AppendLine("PASS Звуки, окрики, препятствия, панорама, пауза и пул"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { TissueTests.Run(sb); if(Application.isPlaying)TissueTests.Range(library,sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { TissueReactionTests.Run(library,sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { ActorTests.Run(sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { ShotgunTests.Run(); sb.AppendLine("PASS ТОЗ-БМ, очередь, блоки и перки"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { RemasterTests.Run(library); sb.AppendLine("PASS Программы стволов, попадания, полигон и прорыв"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { BlockModelTests.Run(sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { HouseTests.Run(sb,library); }
        catch (Exception e) { sb.AppendLine("FAIL Дом " + e); }
        try { EstateTests.Run(sb,library); }
        catch (Exception e) { sb.AppendLine("FAIL Хозяйства " + e); }
        try { VillageTests.Run(sb,library); }
        catch (Exception e) { sb.AppendLine("FAIL Деревня " + e); }
        try { BlockRigTests.Run(sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidStateTests.Run(); sb.AppendLine("PASS Слияние, грани и выгрузка состояния жидкости"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidStateTests.ConnectedSurface(); sb.AppendLine("PASS Выравнивание через повороты, сон, выгрузка и слив"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidMixTests.MassPages(); sb.AppendLine("PASS Страницы массы и обновление цвета смеси на границе чанка"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidMixTests.WalkMaskEquivalence(); sb.AppendLine("PASS Маска основного обхода, песок и смеси, 40 тиков"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidMixTests.InertSolidEquivalence(); sb.AppendLine("PASS Инертные блоки, смена правил и распад"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidMixTests.ChunkMaterialEquivalence(); sb.AppendLine("PASS Метки чанков, колонки и реакция с примесью через грань"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { LiquidMixTests.Run(); sb.AppendLine("PASS Смеси: масса, общий уровень, состав, вытеснение и параллельный поток"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { PowderDisplacementTests.Run(); sb.AppendLine("PASS Вытеснение порошка по периметру тела и закрытые выходы"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        try { ReactionTests.Run(); sb.AppendLine("PASS Карточки, горение, масса, Spawn, Explode и побитное совпадение потоков"); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        sb.AppendLine();
        sb.AppendLine("=== Контрольные значения (T06 по условию) ===");
        GoldenTests.Run(sb, captured.ToString());
        sb.AppendLine();
        sb.AppendLine("=== Уровни симуляции (4c) ===");
        try { WorldMapTests.Run(sb,fix,library); }
        catch (Exception e) { sb.AppendLine("FAIL Карта " + e); }
        try { WindowTests.Run(sb,fix,library); }
        catch (Exception e) { sb.AppendLine("FAIL Окно " + e); }
        try { LevelTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Сон чанков (4c-2) ===");
        try { SleepTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Персонаж (4c-0) ===");
        try { PlayerTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Колонки: пул и склад (4d-1) ===");
        try { ColumnTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Колонки: буферное кольцо и стриминг (4d-2) ===");
        try { RingTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine("=== Петли и ткань ===");
        try { BodyManager.TestMechanics(fix, sb); }
        catch (Exception e) { sb.AppendLine("FAIL " + e); }
        sb.AppendLine();
        sb.AppendLine("=== Адаптивная частота воды ===");
        try { AdaptiveTests.Run(sb, fix); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        sb.AppendLine();
        sb.AppendLine("=== Поверхность воды (этап 9) ===");
        try { WaterSurfaceTests.Run(sb, fix); }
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

        Passed = pass > 0 && fail == 0 && err == 0 && !text.Contains("не найден на сцене");
        if (!Application.isBatchMode) GUIUtility.systemCopyBuffer = text;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.persistentDataPath, "AllTestsReport.txt"), text, Encoding.UTF8);
        }
        catch (Exception e) { Debug.LogWarning("Не записан отчёт: " + e.Message); }
        Debug.Log(text + "\n(Отчёт скопирован в буфер обмена)");
    }

    public bool Passed { get; private set; }

    static int Count(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
        return n;
    }
}
