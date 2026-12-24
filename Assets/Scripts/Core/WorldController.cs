using System;
using System.Threading.Tasks;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif


public class WorldController : MonoBehaviour
{
    [Header("Grid")]
    public int sx = 128;
    public int sy = 64;
    public int sz = 128;
    public float voxelSize = 0.25f;


    [Header("World")]
    public int seed = 12345;
    public bool randomSeed = false;


    [Header("Застройка")]
    [InspectorName("Режим при запуске")] public SettlementMode settlement;
    [Range(15,85), InspectorName("Обжитые дворы, %")] public int occupiedPercent = 55;
    [Range(0,3), InspectorName("Поворот стенда × 90°")] public int houseTurns;
    [InspectorName("Каталог домов")] public BlockModel[] houseModels = Array.Empty<BlockModel>();

    SettlementMode activeSettlement;
    HouseWorld buildings;
    internal bool HiddenRoof(int x,int y,int z) => buildings!=null && vr.HiddenRoof(x,y,z,w.g[w.Idx(x,y,z)]);

    [Header("Открытый мир")]
    [Tooltip("Карта 8192 × 8192, высота 256. Выключите для фиксированного стенда.")]
    public bool openWorld;
    [Tooltip("Продолжать изменения клеток при том же фиксированном seed и профиле генерации. Тела и ткань живут в пределах забега.")]
    public bool keepTerrain;
    [Tooltip("При возвращении учитывать прошедшие тики для времени жизни газов и эффектов. Выключите для полной заморозки.")]
    public bool distantLifetimes = true;
    [InspectorName("Радиус окна (колонки)"), Range(0,20)]
    [Tooltip("При запуске. Сторона квадрата равна двум радиусам. 0 — взять размеры Grid X/Z. Одна колонка = 16 клеток.")]
    public int windowRadius;
    [InspectorName("Запас за кадром (колонки)"), Range(0,4)]
    [Tooltip("Уменьшает задержку сдвига, когда дальний угол обзора приближается к краю окна.")]
    public int viewReserve = 1;
    [InspectorName("Задержка сдвига (колонки)"), Range(0,3)]
    public int windowMargin = 1;
    [InspectorName("Предзагрузка (колонки)"), Range(0,WorldWindow.MaxPrefetch)]
    [Tooltip("Дополнительная ширина за окном со всех сторон с округлением до целых квадратов. 0 — по запросу.")]
    public int prefetchColumns = 1;
    [InspectorName("Сторона квадрата (колонки)"), Range(1,WorldWindow.MaxSide)]
    public int tileSide = 2;
    [InspectorName("Квадратов за задачу"), Range(1,WorldWindow.MaxBatch)]
    public int tilesPerBatch = 8;
    [InspectorName("Защитное кольцо (колонки)"), Min(1)]
    [Tooltip("Заморозить симуляцию у неизвестной границы. Действует также в фиксированном мире.")]
    public int borderRing = 1;
    internal int WindowSize => window == null ? 0 : Mathf.Min(w.ncx,w.ncz);
    internal int ViewColumns { get; private set; }
    internal int EffectiveMargin { get; private set; }
    internal int PreparedColumns => window?.Prepared ?? 0;
    WorldWindow window;
    ColumnGenerator terrain;
    WorldMapView map;
    float previousTimeScale;
    bool requestMap;
    static WorldController viewer;
    internal static bool MapOpen => viewer && viewer.map!=null;
    string sessionFolder;
    bool persistentWindow, useWindow;
    Exception reportedWindowError;
#if UNITY_EDITOR || WINDOW_BENCHMARK
    internal WorldMapView TestMap => map;
    internal VillagePlan TestVillage => buildings?.village;
    internal HousePlan TestHouse => buildings?.Home;
    internal VoxelWorld Grid => w;
    internal CellOperations TestOperations => ops;
    internal WorldWindow Window => window;
#endif

    [Header("Generation")]
    public GenSettings gen = new GenSettings();


    [Header("Sky")]
    public bool ventAtCeiling = true;


    [Header("Simulation")]
    public float stepsPerSecond = 30f;
    public int brush = 3;
    [Tooltip("Считать тики в фоновом потоке (главный поток не ждёт симуляцию)")]
    public bool simInBackground = true;


    [Header("Simulation levels (around player)")]
    public bool simLevels = true;
    public int fullRadius = 1;
    public int reducedPeriod = 4;
    public bool simSleep = true;
    public int sleepAfter = 20;


    [Header("Radius tied to camera")]
    public bool simRadiusAuto = true;
    public float autoRadiusScale = 0.8f;
    public int minFullRadius = 1;
    public int maxFullRadius = 6;
    [Header("Top-down camera")]
    public CameraController.HeightMode cameraHeightMode = CameraController.HeightMode.Damped;
    [Tooltip("90° — строго сверху. Прежний наклон — 50°.")]
    [Range(15f, 90f)] public float cameraPitch = 80f;
    [Tooltip("Время сглаживания высоты в секундах. Больше — плавнее.")]
    [Min(0.01f)] public float cameraSmoothTime = 0.4f;
    [Tooltip("В режиме Fixed высота точки обзора в клетках от дна мира. При 90° высота камеры равна этому значению плюс дистанция.")]
    public float cameraBaseLevel = 0f;
    public float maxCameraDist = 120f;
    [Tooltip("Дистанция в клетках. 0 разрешает зум колесом.")]
    public float lockCameraDist = 0f;


    [Header("Выгрузка колонок — только фиксированный мир")]
    public bool streamColumns = false;
    [Tooltip("Радиус загрузки в колонках (колонка = 16 клеток по X и Z)")]
    public int streamLoadRadius = 6;
    [Tooltip("На сколько колонок радиус выгрузки больше радиуса загрузки")]
    public int unloadMargin = 2;


    [Header("Расчёт жидкостей")]
    [InspectorName("Пропуск сухих слоёв и заполненных клеток")]
    [Tooltip("Пропускать слои без жидкости и клетки без места для переноса. Смешивание продолжается.")]
    public bool skipDryLayers = true;
    [InspectorName("Ускоренное смешивание двух жидкостей")]
    [Tooltip("Сохраняет порядок обмена и объёмы. Для трёх и четырёх компонентов используется общий расчёт.")]
    public bool fastDiffusion = true;
    [Header("Частота шагов жидкости")]
    [Tooltip("Включено: частота шагов воды подбирается по измеренной стоимости; чем больше воды, тем реже шаги. Выключено: один шаг воды за тик")]
    public bool adaptiveLiquid = true;
    [Tooltip("Максимальная (стандартная) частота шагов воды, 1/с")]
    public float liquidRateMax = 60f;
    [Tooltip("Минимальная частота шагов воды, 1/с (не меньше значения, при котором чанк не успевает заснуть)")]
    public float liquidRateMin = 5f;
    [Tooltip("Доля бюджета тика, которую можно тратить на воду (0.05 ... 1)")]
    [Range(0.05f, 1f)] public float liquidShare = 0.25f;
    [Tooltip("Масштабировать перенос воды за шаг, чтобы скорость растекания не зависела от частоты шагов")]
    public bool liquidSpeedComp = true;
    [Tooltip("Максимальный множитель переноса за шаг при редких шагах")]
    public float liquidSpeedMax = 2f;


    [Header("Воздействие течения")]
    public CurrentSettings currents = CurrentSettings.Default;

    [Header("Liquids (mass based)")]
    public float minMass = 0.03f;
    public float maxCompress = 0.02f;
    public float minFlow = 0.01f;
    public float flowDamping = 0.5f;


    [Header("Materials")]
    public MaterialLibrary library;


    [Header("Look")]
    public float heightShade = 1.5f;
    public bool shadows = true;
    public float uiScale = 1f;


    [Header("Player")]
    public bool playerEnabled = true;
    public bool useBlockPlayer = true;
    public BlockModel playerModel;
    public BlockModel weaponModel;
    BlockModel equippedPlayer;
    [Range(4,6)] public float playerDiameterCells = 5;
    BlockModel examplePlayer;


    // [Э8] Частицы и стрельба
    [Header("Particles and shooting")]
    public bool shooterEnabled = true;
    public int maxParticles = 6000;
    [InspectorName("Детализация осколков")] public bool animateFragments = true;
    [Range(0, 4096), InspectorName("Лимит декоративных частиц")] public int detailBudget = 2048;
    [Range(0, 100), InspectorName("Шанс удаления при посадке (%)")]
    [Tooltip("Для всех свободных частиц. 0 — возвращать в мир, 100 — удалять при посадке.")]
    public int particleRemovalPercent;
    [InspectorName("Возвращать обломки в мир")]
    [Tooltip("При выключении твёрдые и сыпучие осколки исчезают при посадке. Жидкости используют прежний шанс удаления.")]
    public bool returnDebrisToWorld;
    [Min(0), InspectorName("Порог рассыпания (воксели)"), Tooltip("Максимум вокселей в куске для рассыпания. 0 отключает порог.")]
    public int tinyPieceCells = 4;


    // [Э9] Хуки для воксельных тел: вызываются вокруг шагов тика (в фоновом потоке, если simInBackground)
    public Action simBeforeSteps;
    public Action simAfterSteps;


    VoxelWorld w;
    CellOperations ops;
    MaterialRegistry reg;
    SimRandom rnd;
    SimContext ctx;
    SimulationManager sim;
    VoxelRenderer vr;
    internal VoxelRenderer Voxels => vr;
    CameraController camCtl;
    VoxelBrush vb;
    SandboxUI ui;
    public bool EditingRules => ui != null && (ui.RulesOpen || ui.Typing);
    SandboxState st;
    PlayerController player;
    internal PlayerController Player => player;
    ColumnStore store;
    internal ColumnStore Columns => store;
    ColumnStreamer streamer;
    [Header("Визуал")]
    [Range(0,32)] public int materialLights = 12;
    [Range(0,.1f)] public float hazeDensity = .006f;
    public Color hazeColor = new Color(.67f,.78f,.89f);
    [InspectorName("Фильтры игры")] public bool visualFilters = true;
    [InspectorName("Сглаживание SMAA")] public bool smoothEdges = true;
    [Range(0, 1)] public float bloomIntensity = .32f;
    [Range(-30, 30)] public float contrast = 6;
    [Range(-30, 30)] public float saturation = 5;
    [Range(0, .5f)] public float edgeShade = .13f;
    WorldLook look;
    FreeParticles fp;       // [Э8]
    int displayedParticles;
    float displayedMass, displayedClothWater;
    Shooter shooter;        // [Э8]
    bool pointerOverUI;     // [Э8]


    float acc;
    internal bool paused;
    public RenderOptions graphics = new RenderOptions();
    readonly SceneQuality quality = new SceneQuality();
    readonly GraphicsPanel graphicsPanel = new GraphicsPanel();
    byte selected = 1;
    int currentSeed;
    bool ready;
    int effRadius = 1;


    // Фоновый тик
    Task simTask;
    long tkTicks;
    long tkMax;
    int tkSteps;
    Exception tkError;
    float waitMs;
    bool pendingRegen;


    void Start()
    {
        if (minMass <= 0f) minMass = 0.03f;
        if (maxCompress <= 0f) maxCompress = 0.02f;
        if (minFlow <= 0f) minFlow = 0.01f;
        if (flowDamping <= 0f) flowDamping = 0.5f;
        if (autoRadiusScale <= 0f) autoRadiusScale = 0.8f;
        if (minFullRadius < 0) minFullRadius = 0;
        if (maxFullRadius < minFullRadius) maxFullRadius = minFullRadius;
        if (gen == null) gen = new GenSettings();


        library = MaterialRegistry.Prepare(library);


        activeSettlement = settlement;
        useWindow = activeSettlement==SettlementMode.Terrain ? openWorld : activeSettlement!=SettlementMode.House;
        if (useWindow && windowRadius>0)
            sx = sz = 2 * Mathf.Clamp(windowRadius,2,20) * VoxelWorld.ChunkSize;
        if (useWindow && (sx < 64 || sz < 64 || sx % 32 != 0 || sz % 32 != 0 ||
            sx > VoxelWorld.MapSide || sz > VoxelWorld.MapSide))
            throw new ArgumentException("Для открытого мира задайте локальное окно X/Z от 64, кратное 32");
        if (useWindow && !VoxelWorld.FitsMassArray(sx, VoxelWorld.MapHeight, sz))
        {
            Debug.LogWarning($"Окно {sx} × {sz} превышает лимит памяти сетки. Используем окно 256 × 256. Размер карты не меняется.", this);
            sx = sz = 256;
        }
        w = new VoxelWorld(sx, useWindow ? VoxelWorld.MapHeight : sy, sz);
        w.current.Configure(currents);
        ops = new CellOperations(w);
        reg = new MaterialRegistry();
        rnd = new SimRandom((uint)Environment.TickCount);
        ctx = new SimContext(w, ops, reg, rnd);
        sim = new SimulationManager(ctx);
        store = new ColumnStore(w);
        streamer = new ColumnStreamer(w, store);
        vr = new VoxelRenderer(w, reg);
        vb = new VoxelBrush(w, ops, reg);
        camCtl = new CameraController();
        look = new WorldLook(camCtl.cam);
        ui = new SandboxUI();
        st = new SandboxState();


        RebuildTables();
        foreach (var msg in reg.warnings) Debug.LogWarning("[MaterialRegistry] " + msg);


        if (playerEnabled)
        {
            var source = useBlockPlayer ? playerModel : null;
            if (useBlockPlayer && (!source || source.blocks.Count == 0))
                source = examplePlayer = BlockModelExample.Create(library);
            if (source)
            {
                equippedPlayer = WeaponMount.Equip(source, shooterEnabled ? weaponModel : null);
                if (equippedPlayer) source = equippedPlayer;
            }
            player = new PlayerController(w, reg, source, voxelSize, playerDiameterCells);
        }


        // [Э8]
        fp = new FreeParticles(w, ops, reg, maxParticles);
        sim.SetParticles(fp);
        fp.SetLibrary(library);   // [Э8б]
        if (player != null && shooterEnabled) shooter = new Shooter(w, reg, fp, player, camCtl, ops, library);


        if (!RenderSettings.sun && !Array.Exists(FindObjectsByType<Light>(FindObjectsSortMode.None),
            light => light.type == LightType.Directional && light.enabled))
        {
            var lg = new GameObject("Sun");
            var l = lg.AddComponent<Light>();
            l.type = LightType.Directional;
            l.shadows = LightShadows.Soft;
            lg.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }


        BuildWorld();
        ready = true;
    }


    void OnDisable()
    {
        CloseMap();
        JoinSimulation();
        ui?.CloseRules();
        quality.Dispose();
        vr?.Suspend();
    }


    void OnDestroy()
    {
        JoinSimulation();
        try { CloseWindow(); }
        catch (Exception ex) { Debug.LogException(ex); }
        buildings?.Dispose();
        ui?.Dispose();
        shooter?.Dispose();
        fp?.Dispose();
        look?.Dispose();
        vr?.Dispose();
        player?.Dispose();
        if (equippedPlayer) Destroy(equippedPlayer);
        if (examplePlayer)
        {
            Destroy(examplePlayer.attachments[0].mounted);
            Destroy(examplePlayer);
        }
    }


    // Ждёт окончания фонового тика. Можно вызывать снаружи (например, из тестов) перед обращением к миру.
    public void JoinSimulation()
    {
        if (simTask == null) return;


        long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { simTask.Wait(); }
        catch (Exception e) { if (tkError == null) tkError = e; }
        long w1 = System.Diagnostics.Stopwatch.GetTimestamp();
        float cur = (float)((w1 - w0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        waitMs = waitMs * 0.9f + cur * 0.1f;


        PerfStats.simTicks += tkTicks;
        if (tkMax > PerfStats.simMaxTicks) PerfStats.simMaxTicks = tkMax;
        PerfStats.simSteps += tkSteps;


        simTask = null;


        if (tkError != null)
        {
            Debug.LogException(tkError);
            tkError = null;
        }
    }


    void LaunchSimulation(int steps)
    {
        tkTicks = 0;
        tkMax = 0;
        tkSteps = 0;
        tkError = null;


        var s = sim;
        var hb = simBeforeSteps;   // [Э9]
        var ha = simAfterSteps;    // [Э9]
        simTask = Task.Run(() =>
        {
            try
            {
                if (hb != null) hb();   // [Э9]
                for (int i = 0; i < steps; i++)
                {
                    long s0 = PerfStats.Now();
                    s.Step();
                    long sd = PerfStats.Now() - s0;
                    tkTicks += sd;
                    if (sd > tkMax) tkMax = sd;
                    tkSteps++;
                }
            }
            catch (Exception e)
            {
                tkError = e;
            }
            finally
            {
                // [Э9] Что бы ни случилось, штампы тел снимаются
                try { if (ha != null) ha(); }
                catch (Exception e2) { if (tkError == null) tkError = e2; }
            }
        });
    }


    void RebuildTables()
    {
        reg.Build(library, stepsPerSecond);
        ops.SetKinds(reg.kind);
        Array.Copy(reg.stateMerge, ops.mergeOf, reg.n);
        vr.Refresh(library);
        if (fp != null) fp.SetLibrary(library);   // [Э8б]
        w.WakeAll();
    }


    void CloseWindow()
    {
        if (window == null) return;
        window.Flush(persistentWindow);
        window = null;
        if (!persistentWindow && System.IO.Directory.Exists(sessionFolder))
            System.IO.Directory.Delete(sessionFolder,true);
    }

    [ContextMenu("Повторить чтение или запись колонок")]
    void RetryWindow()
    {
        reportedWindowError = null;
        window?.Retry();
    }

    // Старый профиль с теми же ID 0..20 остаётся доступен при добавлении асфальта.
    internal static string TerrainFolder(string root,int seed,GenSettings settings,MaterialLibrary library)
    {
        var profile=new System.Text.StringBuilder(JsonUtility.ToJson(settings));
        string Folder() => System.IO.Path.Combine(root,"Terrain",ColumnGenerator.Version+"_"+seed+"_"+Hash128.Compute(profile.ToString()));
        var materials=library.materials;
        string previous=null;
        for (int i=0;i<materials.Count;i++)
        {
            var m=materials[i];
            if (i==21 && materials.Count==22 && m.name=="Asphalt" && m.kind==MatKind.Solid)
                previous=Folder();
            profile.Append('|').Append(m.name).Append('/').Append((int)m.kind);
        }
        string current=Folder();
        return previous!=null && !System.IO.Directory.Exists(current) && System.IO.Directory.Exists(previous)
            ? previous : current;
    }

    void StartWindow()
    {
        // Деревня живёт в пределах забега, пока архив не хранит динамические тела.
        persistentWindow = keepTerrain && !randomSeed && buildings==null;
        sessionFolder = persistentWindow
            ? TerrainFolder(Application.persistentDataPath,currentSeed,gen,library)
            : System.IO.Path.Combine(Application.temporaryCachePath,"VoxelRun",Guid.NewGuid().ToString("N"));
        terrain = new ColumnGenerator(currentSeed,w.sy,gen,library,buildings?.village);
        var archive = new ColumnArchive(sessionFolder,terrain,currentSeed,w.ncy);
        var next = new WorldWindow(w,ops,fp,archive);
        w.SimulationTicks = 0;
        next.Start((VoxelWorld.MapColumns-w.ncx)/2,(VoxelWorld.MapColumns-w.ncz)/2);
        window = next;
        reportedWindowError = null;
    }

    void BuildWorld()
    {
        CloseWindow();
        if ((w.Windowed || buildings!=null) && BodyManager.Instance) BodyManager.Instance.ResetWindowBodies(this);
        buildings?.Dispose();
        buildings=null;
        shooter?.Clear();
        vr.ResetEffects();
        // Перед генерацией все колонки возвращаются в мир
        store.LoadAll();
        currentSeed = randomSeed ? (Environment.TickCount & 0x7FFFFFFF) : seed;
        sim.ResetSeed((uint)currentSeed);
        if (fp != null) { fp.Clear(); fp.ResetStats(); }
        if (activeSettlement!=SettlementMode.Terrain)
            buildings=new HouseWorld(this,w,currentSeed,activeSettlement);
        if (useWindow) StartWindow();
        else if (buildings!=null) buildings.Stand(w,ops);
        else WorldGenerator.Generate(w, ops, library, currentSeed, gen);
        ops.ResetCounters();
        if (!w.Windowed) w.WakeAll();
        buildings?.InstallDoors(this,w,FindAnyObjectByType<BodyManager>());
        if (player != null)
        {
            player.houseSpawn=buildings?.spawn;
            player.Respawn(voxelSize);
        }
    }


    internal void OpenMap()
    {
        if (!ready || MapOpen || EditingRules || graphicsPanel.open || shooter?.Editing==true) return;
        JoinSimulation();
        Vector2? point=player==null ? null : new Vector2(player.pos.x,player.pos.z)/voxelSize;
        map=new WorldMapView(new WorldMapSource(currentSeed,voxelSize,library,terrain,w,store,point,buildings?.Home));
        viewer=this;
        previousTimeScale=Time.timeScale;
        Time.timeScale=0;
    }

    internal void CloseMap()
    {
        if (map==null) return;
        Time.timeScale=previousTimeScale;
        viewer=null;
        map.Dispose();
        map=null;
    }

    bool HandleMap()
    {
#if ENABLE_INPUT_SYSTEM
        var keyboard=Keyboard.current;
        bool toggle=keyboard!=null && keyboard.mKey.wasPressedThisFrame;
        bool back=keyboard!=null && keyboard.escapeKey.wasPressedThisFrame;
#else
        bool toggle=Input.GetKeyDown(KeyCode.M);
        bool back=Input.GetKeyDown(KeyCode.Escape);
#endif
        if (map!=null)
        {
            if (toggle || back || map.CloseRequested) CloseMap();
            return true;
        }
        if (requestMap || (toggle && GUIUtility.keyboardControl==0))
        {
            requestMap=false;
            OpenMap();
        }
        return map!=null;
    }

    void Update()
    {
        if (!ready || HandleMap()) return;


        // Всё, что трогает мир, выполняется только когда фоновый тик закончен
        JoinSimulation();
        w.current.Configure(currents);

        if (ui.ConsumeEditorChanges(ref selected)) RebuildTables();
        if (pendingRegen)
        {
            pendingRegen = false;
            BuildWorld();
        }


        // Ограничения камеры задаются в Inspector, применяются самой камерой
        camCtl.pitch = cameraPitch;
        camCtl.lockDist = lockCameraDist;
        if (maxCameraDist > 0f) camCtl.maxDist = maxCameraDist;


        long t0 = PerfStats.Now();
        HandleInput();
        PerfStats.inputTicks += PerfStats.Now() - t0;


        camCtl.ApplyLimits();


        // Радиус Full в чанках из видимой области камеры (камера кэширует расчёт сама)
        effRadius = simRadiusAuto
            ? Mathf.Clamp(Mathf.CeilToInt(camCtl.VisibleRadiusCells(voxelSize) * autoRadiusScale / VoxelWorld.ChunkSize),
                          minFullRadius, maxFullRadius)
            : fullRadius;


        int ring = Mathf.Max(1, borderRing);
        if (w.Windowed) ring = Mathf.Min(ring, Mathf.Min(w.ncx,w.ncz)/2-1);


        if (player != null)
        {
            if (!graphicsPanel.open && !EditingRules && shooter?.Editing != true) player.Tick(Time.deltaTime, camCtl.yaw, voxelSize);
            int fx, fy, fz;
            player.CellPos(voxelSize, out fx, out fy, out fz);
            sim.SetFocus(fx, fy, fz);
            // Выбор видимых чанков, прицел и сам кадр должны использовать одну камеру.
            camCtl.Follow(player.CameraTarget(), voxelSize, cameraHeightMode,
                cameraBaseLevel, cameraSmoothTime, Time.deltaTime);


            // [Э8] Стрельба
            if (!graphicsPanel.open && shooter != null && !EditingRules) shooter.Update(Time.deltaTime, voxelSize, pointerOverUI);
            if (!EditingRules && shooter == null) player.PrepareRig(Time.deltaTime, voxelSize);


            if (window != null)
            {
                window.Lifetimes = distantLifetimes ? reg : null;
                var manager = BodyManager.Instance;
                bool safe = SupportEvents.Pending == 0 && (!manager || manager.CanShift(this));
                window.Prefetch = prefetchColumns;
                window.TileSide = tileSide;
                window.TilesPerBatch = tilesPerBatch;
                ViewColumns = Mathf.CeilToInt(camCtl.GroundRadiusCells(player.pos,voxelSize) / VoxelWorld.ChunkSize);
                int required = Mathf.Max(ViewColumns + viewReserve, effRadius + ring);
                EffectiveMargin = Mathf.Clamp(windowMargin,0,Mathf.Max(0,WindowSize/2-required-1));
                if (window.Follow(fx,fz,ring,safe,EffectiveMargin) && manager)
                {
                    manager.WindowChanged(this);
                    buildings?.InstallDoors(this,w,manager);
                }
                if (window.Error != null && window.Error != reportedWindowError)
                {
                    reportedWindowError = window.Error;
                    Debug.LogException(window.Error);
                }
            }
            else if (streamColumns && buildings==null)
            {
                // Радиус загрузки не меньше зоны Full плюс кольцо плюс один чанк запаса
                streamer.loadRadius = Mathf.Max(streamLoadRadius, effRadius + ring + 1);
                streamer.unloadMargin = Mathf.Max(0, unloadMargin);
                streamer.Update(fx >> VoxelWorld.ChunkBits, fz >> VoxelWorld.ChunkBits);
            }
        }
        else camCtl.Apply(w.MinX*2 + w.sx, w.MinZ*2 + w.sz, voxelSize);
        if (!streamColumns && store.StoredCount > 0) store.LoadAll();


        // [Э8] Частицы летят, пока фоновый тик не запущен
        fp.animateFragments = animateFragments;
        fp.detailBudget = detailBudget;
        if (!paused)
        {
            fp.removalPercent = particleRemovalPercent;
            fp.returnDebrisToWorld = returnDebrisToWorld;
            fp.Step(Time.deltaTime);
        }


        sim.useLevels = simLevels && player != null;
        sim.fullRadius = effRadius;
        sim.reducedPeriod = reducedPeriod;
        sim.useSleep = simSleep;
        sim.sleepAfter = sleepAfter;
        sim.borderRing = ring;
        sim.ceilingVent = ventAtCeiling;


        sim.stepsPerSecond = stepsPerSecond;
        ops.skipDryLayers = skipDryLayers;
        ops.fastDiffusion = fastDiffusion;
        sim.adaptiveLiquid = adaptiveLiquid;
        sim.liquidRateMax = liquidRateMax;
        sim.liquidRateMin = liquidRateMin;
        sim.liquidShare = liquidShare;
        sim.liquidSpeedComp = liquidSpeedComp;
        sim.liquidSpeedMax = liquidSpeedMax;


        ctx.minMass = minMass;
        ctx.maxCompress = maxCompress;
        ctx.minFlow = minFlow;
        ctx.flowDamping = flowDamping;


        // Сколько тиков накопилось (не больше 4 за кадр, как раньше)
        int due = 0;
        if (!paused)
        {
            acc += Time.deltaTime;
            float dt = 1f / stepsPerSecond;
            while (acc >= dt && due < 4)
            {
                acc -= dt;
                due++;
            }
            if (acc > dt) acc = 0f;
        }


        // Режим без фонового потока: тики считаются здесь же, как раньше
        if (due > 0 && !simInBackground)
        {
            if (simBeforeSteps != null) simBeforeSteps();   // [Э9]
            for (int i = 0; i < due; i++)
            {
                long s0 = PerfStats.Now();
                sim.Step();
                long sd = PerfStats.Now() - s0;
                PerfStats.simTicks += sd;
                if (sd > PerfStats.simMaxTicks) PerfStats.simMaxTicks = sd;
                PerfStats.simSteps++;
            }
            if (simAfterSteps != null) simAfterSteps();     // [Э9]
            due = 0;
        }


        vr.voxelSize = voxelSize;
        vr.heightShade = heightShade;
        vr.shadows = shadows;


        long r0 = PerfStats.Now();
        float daylight = quality.Apply(camCtl.cam,this);
        vr.Configure(graphics,fp,daylight);
        vr.BeginLights(camCtl.cam, materialLights);
        if (fp != null)
        {
            vr.Impact(fp.visualImpact);
            fp.visualImpact = Vector4.zero;
        }
        var bodyManager = BodyManager.Instance;
        if (bodyManager != null) bodyManager.PlantContacts(this);
        if (player != null)
            vr.PlantContact(player.pos + Vector3.up * (.5f * player.height),
                new Vector3(player.radius, .5f * player.height, player.radius), Quaternion.identity);
        if (buildings!=null && player!=null)
        {
            var p=Vector3Int.FloorToInt(player.pos/voxelSize);
            var village=buildings.village;
            vr.ViewInterior(buildings.Interior(p),village!=null && village.NearWall(p) ? village : null,p.y);
        }
        vr.Render(viewReserve);
        if (bodyManager != null) bodyManager.RenderBodies(this);
        shooter?.QueueLights(vr);
        vr.EndLights();
        if (fp != null)
        {
            fp.Render(voxelSize);
            // После LaunchSimulation взрыв может пополнять пул, пока рисуется OnGUI.
            displayedParticles = fp.count;
            displayedMass = fp.InFlightMass();
            displayedClothWater = BodyManager.ClothWater(w);
        }
        PerfStats.renderTicks += PerfStats.Now() - r0;
        if (graphics.counters) quality.Measure(r0,vr);


        // Тики запускаются в самом конце, после рендера: мир дальше меняет только фоновый поток
        if (due > 0) LaunchSimulation(due);
    }


    void LateUpdate()
    {
        if (!ready) return;
        look.Apply(this);
    }


    void HandleInput()
    {
        if (graphicsPanel.open || shooter?.Editing == true) { pointerOverUI = true; return; }
        int n = reg.n;
        int rot = 0; float scroll = 0f; bool lmb = false, rmb = false;
        Vector2 mpos = Vector2.zero;
        int sel = 0, br = 0, cyc = 0;
        bool pause = false, regen = false;
        bool typing = GUIUtility.keyboardControl != 0 || EditingRules;


#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) return;
        if (!typing)
        {
            if (kb.qKey.isPressed) rot -= 1;
            if (kb.eKey.isPressed) rot += 1;
            for (int k = 0; k < 9; k++)
                if (kb[Key.Digit1 + k].wasPressedThisFrame) sel = k + 1;
            if (kb.digit0Key.wasPressedThisFrame) sel = 10;
            if (kb.zKey.wasPressedThisFrame) cyc = -1;
            if (kb.xKey.wasPressedThisFrame) cyc = 1;
            if (kb.leftBracketKey.wasPressedThisFrame) br = -1;
            if (kb.rightBracketKey.wasPressedThisFrame) br = 1;
            pause = kb.spaceKey.wasPressedThisFrame;
            regen = kb.rKey.wasPressedThisFrame;
        }
        scroll = ms.scroll.ReadValue().y * 0.01f;
        bool click = ms.leftButton.wasPressedThisFrame;
        lmb = ms.leftButton.isPressed; rmb = ms.rightButton.isPressed;
        mpos = ms.position.ReadValue();
#else
        if (!typing)
        {
            if (Input.GetKey(KeyCode.Q)) rot -= 1;
            if (Input.GetKey(KeyCode.E)) rot += 1;
            for (int k = 0; k < 9; k++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + k)) sel = k + 1;
            if (Input.GetKeyDown(KeyCode.Alpha0)) sel = 10;
            if (Input.GetKeyDown(KeyCode.Z)) cyc = -1;
            if (Input.GetKeyDown(KeyCode.X)) cyc = 1;
            if (Input.GetKeyDown(KeyCode.LeftBracket)) br = -1;
            if (Input.GetKeyDown(KeyCode.RightBracket)) br = 1;
            pause = Input.GetKeyDown(KeyCode.Space);
            regen = Input.GetKeyDown(KeyCode.R);
        }
        scroll = Input.mouseScrollDelta.y;
        bool click = Input.GetMouseButtonDown(0);
        lmb = Input.GetMouseButton(0); rmb = Input.GetMouseButton(1);
        mpos = Input.mousePosition;
#endif
        bool over = ui.OverUI(mpos, uiScale);
        pointerOverUI = over;   // [Э8]
        camCtl.Rotate(rot, Time.deltaTime);
        if (!over) camCtl.Zoom(scroll);
        if (sel > 0 && sel < n) selected = (byte)sel;
        if (cyc != 0 && n > 1)
        {
            int cur = selected - 1 + cyc;
            cur = ((cur % (n - 1)) + (n - 1)) % (n - 1);
            selected = (byte)(cur + 1);
        }
        brush = Mathf.Clamp(brush + br, 1, 10);
        if (pause) paused = !paused;
        if (regen) BuildWorld();


        // [Э8] В режиме стрельбы кисть отключена
        bool shooting = shooter != null && shooter.active;
        if (!over && !shooting && click && selected < reg.n && reg.kind[selected] == MatKind.Cloth)
        {
            if (BodyManager.Instance) BodyManager.Instance.HangSelectedCloth(camCtl.cam.ScreenPointToRay(mpos), library.materials[selected]);
        }
        else if (!over && !shooting && (lmb || rmb))
            vb.Paint(camCtl.cam, mpos, lmb ? selected : (byte)0, brush, voxelSize);
    }


    void OnGUI()
    {
        if (map!=null)
        {
            map.Draw(new Rect(0,0,Screen.width,Screen.height),true);
            return;
        }
        long t0 = PerfStats.Now();
        if (ready && !EditingRules && shooter?.Editing != true) graphicsPanel.Draw(this);
        if (!graphicsPanel.open) DrawGui();
        if (graphics.counters) quality.Draw();
        PerfStats.guiTicks += PerfStats.Now() - t0;
    }


    void DrawGui()
    {
        if (!ready || library == null || reg.kind == null) return;


        st.paused = paused;
        st.stepsPerSecond = stepsPerSecond;
        st.brush = brush;
        st.flowDamping = flowDamping;
        st.minMass = minMass;
        st.selected = selected;
        st.uiScale = uiScale;
        string chunks = "";
        if (sim != null && (sim.useLevels || sim.useSleep))
            chunks = " | R=" + effRadius + (simRadiusAuto ? " (авто)" : "")
                + " | активных чанков: " + sim.activeChunks + "/" + w.chunkCount
                + (sim.sleepingChunks > 0 ? " (спит " + sim.sleepingChunks + ")" : "");
        if (window != null)
            chunks += " | окно " + window.X + "," + window.Z + " · сдвигов " + window.Shifts
                + (window.Error != null ? " · ошибка загрузки/записи" : window.Busy ? " · загрузка" : "");
        if (store != null && store.StoredCount > 0)
            chunks += " | выгружено колонок: " + store.StoredCount;
        if (sim != null && sim.adaptiveLiquid)
            chunks += " | вода: " + sim.liquidRate.ToString("F0") + " шаг/с (Flow " + sim.flowMs.ToString("F1") + " мс)";
        if (simInBackground)
            chunks += " | ждём тик: " + waitMs.ToString("F1") + " мс";
        // [Э8]
        if (fp != null)
            chunks += " | частиц: " + displayedParticles + " (масса " + displayedMass.ToString("F2")
                + ", село " + fp.landedCount + ", убрано " + fp.discardedDebris + ", потеряно " + fp.lostMass.ToString("F3") + ")";
        if (displayedClothWater > 0) chunks += " | в ткани: " + displayedClothWater.ToString("F3");
        if (shooter != null)
            chunks += " | " + shooter.Label;
        st.seedLabel = "Seed мира: " + currentSeed + (randomSeed ? " (случайный)" : " (фиксированный)") + chunks;


        if (shooter?.Editing == true) shooter.Draw();
        else
        {
            st.currents = currents;
            ui.Draw(st, library, reg, ops);
            currents = st.currents;
        }


        paused = st.paused;
        stepsPerSecond = st.stepsPerSecond;
        brush = st.brush;
        flowDamping = st.flowDamping;
        minMass = st.minMass;
        selected = st.selected;


        // Изменения мира из GUI откладываются до следующего Update (после ожидания фонового тика)
        if (ui.regenRequested) pendingRegen = true;
        if (ui.mapRequested) requestMap = true;
    }
}
