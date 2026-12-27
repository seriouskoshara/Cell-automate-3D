using System;
using System.Threading.Tasks;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class WorldController : MonoBehaviour
{
    [Min(1)] public int sx = 128;
    [Min(1)] public int sy = 64;
    [Min(1)] public int sz = 128;
    [Min(.0001f)] public float voxelSize = 0.25f;

    public int seed = 12345;
    public bool randomSeed = false;

    public SettlementMode settlement;
    public bool villageEnemies;
    public bool showEnemyPaths;
    public EvolutionSettings evolution=new();
    public VillageCatalog villageCatalog=new();
    public SoundSettings sounds=new();
    internal WorldAudio Sound => w?.sound;
    internal VillagePopulation Population => combat?.population;
    [Range(15,85)] public int occupiedPercent = 55;
    [Range(0,3)] public int houseTurns;
    public BlockModel[] houseModels = Array.Empty<BlockModel>();

    [Tooltip("Для деревни до и после падения. В игре изменения применяются при перегенерации мира (R).")]
    public PowerLineSettings powerLines = new();

    SettlementMode activeSettlement;
    HouseWorld buildings;

    [Tooltip("Карта 8192 × 8192, высота 256. Выключите для фиксированного стенда.")]
    public bool openWorld;
    [Tooltip("Продолжать изменения клеток при том же фиксированном семени и профиле генерации. Тела и ткань живут в пределах забега.")]
    public bool keepTerrain;
    [Tooltip("При возвращении учитывать прошедшие тики для газов, эффектов и догорания древесины. Выключите для полной заморозки.")]
    public bool distantLifetimes = true;
    [Range(0,20)]
    [Tooltip("При запуске. Сторона квадрата равна двум радиусам. 0 — использовать размеры сетки X/Z. Радиус 1 округляется до 2. Одна колонка = 16 клеток.")]
    public int windowRadius;
    [Range(0,4)]
    [Tooltip("Уменьшает задержку сдвига, когда дальний угол обзора приближается к краю окна.")]
    public int viewReserve = 1;
    [Range(0,3)]
    public int windowMargin = 1;
    [Range(0,WorldWindow.MaxPrefetch)]
    [Tooltip("Дополнительная ширина за окном со всех сторон с округлением до целых квадратов. 0 — по запросу.")]
    public int prefetchColumns = 1;
    [Range(1,WorldWindow.MaxSide)]
    public int tileSide = 2;
    [Range(1,WorldWindow.MaxBatch)]
    public int tilesPerBatch = 8;
    [Min(1)]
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
    internal static bool WorldBlocked => MapOpen || viewer && (viewer.fieldWorkshop!=null || viewer.Inspecting && viewer.paused);
    internal bool Inspecting => inspector!=null;
    internal VillagePopulation.Inspector inspector;
    bool savedPause,releaseMouse;
    float savedScale;
    bool savedCursor;
    CursorLockMode savedLock;

    internal void Inspect(bool open)
    {
        if(open==Inspecting) return;
        if(open)
        {
            if(Population==null || fieldWorkshop!=null || map!=null || graphicsPanel.open ||
                EditingRules || shooter?.Editing==true) return;
            JoinSimulation();
            shooter?.StopAiming();
            savedLock=Cursor.lockState;
            savedCursor=Cursor.visible;
            savedScale=Time.timeScale;
            savedPause=paused;
            Cursor.lockState=CursorLockMode.None;
            Cursor.visible=true;
            viewer=this;
            inspector=Population.debug=new VillagePopulation.Inspector(Population,showEnemyPaths,paused);
        }
        else
        {
            if(Population!=null) Population.debug=null;
            inspector=null;
            viewer=null;
            paused=savedPause || Population?.Ended==true;
            Time.timeScale=savedScale;
            Cursor.lockState=savedLock;
            Cursor.visible=savedCursor;
            GUIUtility.keyboardControl=0;
            releaseMouse=true;
            pointerOverUI=false;
        }
    }

    bool HandleInspector()
    {
        if(map!=null) return false;
#if ENABLE_INPUT_SYSTEM
        var kb=Keyboard.current;
        bool toggle=kb?.f8Key.wasPressedThisFrame==true, back=kb?.escapeKey.wasPressedThisFrame==true;
        bool held=Mouse.current?.leftButton.isPressed==true || Mouse.current?.rightButton.isPressed==true;
#else
        bool toggle=Input.GetKeyDown(KeyCode.F8), back=Input.GetKeyDown(KeyCode.Escape);
        bool held=Input.GetMouseButton(0) || Input.GetMouseButton(1);
#endif
        releaseMouse&=held;
        if(Inspecting && (back || toggle || inspector.close))
        {
            Inspect(false);
            return true;
        }
        if(toggle) Inspect(true);
        if(!Inspecting) return false;
        JoinSimulation();
        if(inspector.mapTarget!=null || inspector.mapPoint.HasValue)
        {
            var target=inspector.mapTarget;
            inspector.mapTarget=null;
            OpenMap();
            if(map!=null)
            {
                map.resident=inspector.mapPoint??new Vector2(target.position.x,target.position.z)/voxelSize;
                map.residentName=target==null?inspector.mapTitle:$"#{target.id} {target.name??target.kind.ToString()}";
                map.selectYard=inspector.ChooseYard;
                inspector.MapLayers(map);
                inspector.mapPoint=null;
                return true;
            }
        }
        paused=inspector.freeze || Population.Ended;
        Time.timeScale=paused ? 0 : savedScale;
        pointerOverUI=true;
        Listen();
        // Воксели подаются в рендер каждый кадр. На паузе выполняем обычную
        // отрисовку с нулевым шагом, управление уже заблокировано через Inspecting.
        return false;
    }
    internal static bool HudHidden { get; private set; }
    string sessionFolder;
    bool persistentWindow, useWindow;
    Exception reportedWindowError;
#if UNITY_EDITOR || WINDOW_BENCHMARK
    internal FreeParticles TestParticles => fp;
    internal Camera TestCamera => camCtl.cam;
    internal Shotgun TestGun => shooter?.RunGun;
    internal void TestRestart() => pendingRegen=true;
    internal WorldMapView TestMap => map;
    internal VillagePlan TestVillage => buildings?.village;
    internal HousePlan TestHouse => buildings?.Home;
    internal VoxelWorld Grid => w;
    internal CellOperations TestOperations => ops;
    internal WorldWindow Window => window;
#endif

    public GenSettings gen = new GenSettings();

    public bool ventAtCeiling = true;

    [Range(5,120)] public float stepsPerSecond = 30f;
    [Range(1,10)] public int brush = 3;
    [Tooltip("Считать тики в фоновом потоке (главный поток не ждёт симуляцию)")]
    public bool simInBackground = true;

    public bool simLevels = true;
    [Min(0)] public int fullRadius = 1;
    [Min(1)] public int reducedPeriod = 4;
    public bool simSleep = true;
    [Min(1)] public int sleepAfter = 20;

    public bool simRadiusAuto = true;
    [Min(.001f)] public float autoRadiusScale = 0.8f;
    [Min(0)] public int minFullRadius = 1;
    [Min(0)] public int maxFullRadius = 6;

    public CameraController.HeightMode cameraHeightMode = CameraController.HeightMode.Damped;
    [Tooltip("90° — строго сверху. Прежний наклон — 50°.")]
    [Range(15f, 90f)] public float cameraPitch = 90f;
    [Range(.02f, .6f)] public float mouseSensitivity = .18f;
    [Tooltip("Время сглаживания высоты в секундах. Больше — плавнее.")]
    [Min(0.01f)] public float cameraSmoothTime = 0.4f;
    [Tooltip("В режиме фиксированной высоты высота точки обзора в клетках от дна мира. При 90° высота камеры равна этому значению плюс дистанция.")]
    public float cameraBaseLevel = 0f;
    [Min(20)] public float maxCameraDist = 120f;
    [Tooltip("Дистанция в клетках. 0 разрешает зум колесом.")]
    [Min(0)] public float lockCameraDist = 0f;

    public bool streamColumns = false;
    [Tooltip("Радиус загрузки в колонках (колонка = 16 клеток по X и Z)")]
    [Min(0)] public int streamLoadRadius = 6;
    [Tooltip("На сколько колонок радиус выгрузки больше радиуса загрузки")]
    [Min(0)] public int unloadMargin = 2;

    [Tooltip("Пропускать слои без жидкости и клетки без места для переноса. Смешивание продолжается.")]
    public bool skipDryLayers = true;
    [Tooltip("Сохраняет порядок обмена и объёмы. Для трёх и четырёх компонентов используется общий расчёт.")]
    public bool fastDiffusion = true;
    [Tooltip("Включено: частота шагов воды подбирается по измеренной стоимости; чем больше воды, тем реже шаги. Выключено: один шаг воды за тик")]
    public bool adaptiveLiquid = true;
    [Tooltip("Максимальная (стандартная) частота шагов воды, 1/с")]
    [Min(1)] public float liquidRateMax = 60f;
    [Tooltip("Минимальная частота шагов воды, 1/с (не меньше значения, при котором чанк не успевает заснуть)")]
    [Min(1)] public float liquidRateMin = 5f;
    [Tooltip("Доля бюджета тика, которую можно тратить на воду (0.05 ... 1)")]
    [Range(0.05f, 1f)] public float liquidShare = 0.25f;
    [Tooltip("При нескольких шагах за тик уменьшать объём переноса за шаг. При редких шагах множитель не превышает 1.")]
    public bool liquidSpeedComp = true;
    [Tooltip("Верхняя граница множителя переноса. Значения выше 1 ограничены для устойчивости расчёта.")]
    [Range(.25f, SimulationManager.MaxStableFlowScale)] public float liquidSpeedMax = SimulationManager.MaxStableFlowScale;

    public CurrentSettings currents = CurrentSettings.Default;

    [Range(.001f,.15f)] public float minMass = 0.03f;
    [Range(.01f,1)] public float flowDamping = 0.5f;

    public MaterialLibrary library;

    public float heightShade = 1.5f;
    public bool shadows = true;
    [Range(.5f,2)] public float uiScale = 1f;

    public bool playerEnabled = true;
    public VitalSettings playerVitals = new VitalSettings();
    public VitalSettings enemyVitals = new VitalSettings { maxHP = 60 };
    ActorCombat combat;
    readonly HealthPanel health = new HealthPanel();
    public bool useBlockPlayer = true;
    public BlockModel playerModel;
    public BlockModel weaponModel;
    BlockModel equippedPlayer;
    [Range(4,6)] public float playerDiameterCells = 5;
    BlockModel examplePlayer;

    // [Э8] Частицы и стрельба
    public bool shooterEnabled = true;
    [Min(100)] public int maxParticles = 6000;
    public bool animateFragments = true;
    [Range(0, 4096)] public int detailBudget = 2048;
    [Range(0, 100)]
    [Tooltip("Для жидкости и возвращаемых обломков. При 100 % все частицы исчезают при посадке.")]
    public int particleRemovalPercent;
    [Tooltip("При выключении твёрдые и сыпучие осколки исчезают при посадке. Жидкости используют прежний шанс удаления.")]
    public bool returnDebrisToWorld;
    [Min(0), Tooltip("Максимум вокселей в куске для рассыпания. 0 отключает порог.")]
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
    internal bool SettingsOpen => graphicsPanel.open;
    public bool EditingRules => ui != null && (ui.RulesOpen || ui.Typing);
    SandboxState st;
    PlayerController player;
    internal PlayerController Player => player;
    ColumnStore store;
    internal ColumnStore Columns => store;
    ColumnStreamer streamer;
    [Range(0,32)] public int materialLights = 12;
    [Range(0,.1f)] public float hazeDensity = .006f;
    public Color hazeColor = new Color(.67f,.78f,.89f);
    public bool visualFilters = true;
    public bool smoothEdges = true;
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
    internal FieldWorkshop fieldWorkshop;
    float workshopScale;
    bool workshopPaused;

    internal void OpenWorkshop()
    {
        if(fieldWorkshop!=null || shooter==null || Population?.Run!=true || Population.Ended) return;
        JoinSimulation();
        shooter.StopAiming();
        fieldWorkshop=new FieldWorkshop(Population,shooter.RunGun,fp,library,reg);
        viewer=this;
        workshopPaused=paused;
        workshopScale=Time.timeScale;
        paused=true;
        Time.timeScale=0;
        Listen();
    }

    void CloseWorkshop()
    {
        if(fieldWorkshop==null) return;
        fieldWorkshop=null;
        viewer=null;
        paused=workshopPaused;
        Time.timeScale=workshopScale;
        GUIUtility.keyboardControl=0;
        Listen();
    }

    bool HandleWorkshop()
    {
        if(Population?.Run!=true || map!=null || graphicsPanel.open || EditingRules) return false;
#if ENABLE_INPUT_SYSTEM
        var kb=Keyboard.current;
        bool key=kb!=null && kb.gKey.wasPressedThisFrame;
        bool escape=kb!=null && kb.escapeKey.wasPressedThisFrame;
        bool reload=kb!=null && kb.lKey.wasPressedThisFrame;
#else
        bool key=Input.GetKeyDown(KeyCode.G);
        bool escape=Input.GetKeyDown(KeyCode.Escape);
        bool reload=Input.GetKeyDown(KeyCode.L);
#endif
        if(fieldWorkshop==null)
        {
            if(key && GUIUtility.keyboardControl==0) OpenWorkshop();
            return fieldWorkshop!=null;
        }
        // Изменения из IMGUI применяем только в Update, пока мир ещё на паузе.
        if(key || escape) fieldWorkshop.RequestClose();
        if(reload) fieldWorkshop.Reload();
        if(fieldWorkshop.Finish()) CloseWorkshop();
        return true;
    }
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


    // Предпросмотр в инспекторе и запуск используют одни и те же размеры.
    public bool UsesWindow => settlement == SettlementMode.Terrain ? openWorld : settlement != SettlementMode.House;

    public Vector3Int InitialGridSize
    {
        get
        {
            if (!UsesWindow) return new Vector3Int(sx, sy, sz);
            if (windowRadius <= 0) return new Vector3Int(sx, VoxelWorld.MapHeight, sz);
            int side = 2 * Mathf.Clamp(windowRadius, 2, 20) * VoxelWorld.ChunkSize;
            return new Vector3Int(side, VoxelWorld.MapHeight, side);
        }
    }

    public string GridError()
    {
        var size = InitialGridSize;
        if (UsesWindow && (size.x < 64 || size.z < 64 || size.x % 32 != 0 || size.z % 32 != 0 ||
                           size.x > VoxelWorld.MapSide || size.z > VoxelWorld.MapSide))
            return $"Для окна задайте размеры X и Z от 64 до {VoxelWorld.MapSide} клеток, кратные 32.";
        if (!UsesWindow && !VoxelWorld.FitsMassArray(size.x, size.y, size.z))
            return "Сетка превышает лимит памяти. Уменьшите размеры мира.";
        return settlement == SettlementMode.House ? HouseWorld.StandError(size.x, size.y, size.z) : null;
    }

    void Start()
    {
        if (minMass <= 0f) minMass = 0.03f;
        if (flowDamping <= 0f) flowDamping = 0.5f;
        if (autoRadiusScale <= 0f) autoRadiusScale = 0.8f;
        if (minFullRadius < 0) minFullRadius = 0;
        if (maxFullRadius < minFullRadius) maxFullRadius = minFullRadius;
        if (gen == null) gen = new GenSettings();


        library = MaterialRegistry.Prepare(library);


        activeSettlement = settlement;
        useWindow = UsesWindow;
        string error = GridError();
        if (error != null) throw new ArgumentException(error);
        var size = InitialGridSize;
        sx = size.x;
        sz = size.z;
        if (useWindow && !VoxelWorld.FitsMassArray(sx, VoxelWorld.MapHeight, sz))
        {
            Debug.LogWarning($"Окно {sx} × {sz} превышает лимит памяти сетки. Используем окно 256 × 256. Размер карты не меняется.", this);
            sx = sz = 256;
        }
        w = new VoxelWorld(sx, size.y, sz);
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
        if (!Application.isBatchMode)
        {
            if (!FindAnyObjectByType<AudioListener>()) camCtl.cam.gameObject.AddComponent<AudioListener>();
            w.sound=new WorldAudio(w,reg,library,voxelSize,sounds,transform);
        }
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
            player = new PlayerController(w, reg, source, voxelSize, playerDiameterCells, playerVitals,cameraTarget:true);
            combat = new ActorCombat(w,ops,reg,voxelSize,player,useBlockPlayer ? (examplePlayer ? examplePlayer : playerModel) : null,enemyVitals);
            ui.health = health;
        }


        // [Э8]
        fp = new FreeParticles(w, ops, reg, maxParticles);
        fp.combat = combat;
        sim.SetParticles(fp);
        fp.SetLibrary(library);   // [Э8б]
        if (player != null && shooterEnabled)
            shooter = new Shooter(w, reg, fp, player, camCtl, ops, library) { active = true };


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


    void OnApplicationFocus(bool focused)
    {
        if (!focused) shooter?.StopAiming();
    }

    void OnDisable()
    {
        shooter?.StopAiming();
        HudHidden = false;
        CloseWorkshop();
        CloseMap();
        Inspect(false);
        JoinSimulation();
        Sound?.Suspend();
        ui?.CloseRules();
        quality.Dispose();
        look?.Suspend();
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
        combat?.population?.Dispose();
        combat?.Clear();
        Sound?.Dispose();
        if(w!=null) w.sound=null;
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

    // При добавлении дорожных материалов сохраняем доступ к прежним профилям рельефа.
    internal static string TerrainFolder(string root,int seed,GenSettings settings,MaterialLibrary library)
    {
        var profile=new System.Text.StringBuilder(JsonUtility.ToJson(settings));
        string Folder() => System.IO.Path.Combine(root,"Terrain",ColumnGenerator.Version+"_"+seed+"_"+Hash128.Compute(profile.ToString()));
        var materials=library.materials;
        int legacy=materials.Count;
        bool hasSteel=legacy>0 && materials[legacy-1].name=="Steel";
        if(hasSteel) legacy--;
        string beforeSteel=null;
        if(legacy>0 && materials[legacy-1].name=="Hull") legacy--;
        if(legacy>0 && materials[legacy-1].name=="Acid") legacy--;
        string beforeRun=null;
        bool glass=legacy>=28 && materials[legacy-1].name=="Glass" && materials[legacy-1].kind==MatKind.Solid;
        bool clay=(legacy==27 || glass && legacy==28) && materials[26].name=="Clay" && materials[26].kind==MatKind.Solid;
        bool cables=(legacy==26 || clay) && materials[PowerLineSettings.DefaultWire].kind==MatKind.Cloth;
        bool mesh=(legacy==25 || cables) && materials[24].name==ChainLink.Name;
        bool roads=(legacy==24 || mesh) && materials[22].name=="Gravel" && materials[23].name=="RoadPaint";
        string withClay=null,previous=null,withAsphalt=null,withRoads=null,withMesh=null,withCables=null,solidMesh=null,solidCables=null;
        for (int i=0;i<materials.Count;i++)
        {
            var m=materials[i];
            if (i==21 && (materials.Count==22 || roads) && m.name=="Asphalt" && m.kind==MatKind.Solid)
                previous=Folder();
            if (i==22 && roads) withAsphalt=Folder();
            if (i==24 && mesh && roads)
            {
                withRoads=Folder();
                // До перехода на ткань ID 24 входил в профиль как твёрдый материал.
                int length=profile.Length;
                profile.Append('|').Append(m.name).Append('/').Append((int)MatKind.Solid);
                solidMesh=Folder();
                if (cables)
                {
                    profile.Append('|').Append(materials[25].name).Append('/').Append((int)materials[25].kind);
                    solidCables=Folder();
                }
                profile.Length=length;
            }
            if (i==25 && cables && mesh && roads) withMesh=Folder();
            if(hasSteel && i==materials.Count-1) beforeSteel=Folder();
            if(i==legacy) beforeRun=Folder();
            if (glass && i==legacy-1 && materials[26].name=="Clay") withClay=Folder();
            if (i==26 && clay && cables && mesh && roads) withCables=Folder();
            profile.Append('|').Append(m.name).Append('/').Append((int)m.kind);
        }
        string current=Folder();
        if (System.IO.Directory.Exists(current)) return current;
        if(System.IO.Directory.Exists(beforeSteel)) return beforeSteel;
        if(System.IO.Directory.Exists(beforeRun)) return beforeRun;
        if (System.IO.Directory.Exists(withClay)) return withClay;
        if (System.IO.Directory.Exists(withCables)) return withCables;
        if (System.IO.Directory.Exists(solidCables)) return solidCables;
        if (System.IO.Directory.Exists(solidMesh)) return solidMesh;
        if (withMesh!=null && System.IO.Directory.Exists(withMesh)) return withMesh;
        if (withRoads!=null && System.IO.Directory.Exists(withRoads)) return withRoads;
        if (withAsphalt!=null && System.IO.Directory.Exists(withAsphalt)) return withAsphalt;
        return previous!=null && System.IO.Directory.Exists(previous) ? previous : current;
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
        // Спальня может быть в нескольких колонках от центра карты. Если
        // открыть окно сразу у игрока, Follow не сдвигает его в первые кадры.
        int x=(VoxelWorld.MapColumns-w.ncx)/2, z=(VoxelWorld.MapColumns-w.ncz)/2;
        if (player!=null && buildings?.village!=null)
        {
            var spawn=buildings.spawn;
            x=Math.Clamp((spawn.x>>VoxelWorld.ChunkBits)-w.ncx/2,0,VoxelWorld.MapColumns-w.ncx);
            z=Math.Clamp((spawn.z>>VoxelWorld.ChunkBits)-w.ncz/2,0,VoxelWorld.MapColumns-w.ncz);
        }
        next.Start(x,z);
        window = next;
        reportedWindowError = null;
    }

    void BuildWorld()
    {
        Inspect(false);
        CloseWorkshop();
        CloseWindow();
        if ((w.Windowed || buildings!=null) && BodyManager.Instance) BodyManager.Instance.ResetWindowBodies(this);
        buildings?.Dispose();
        buildings=null;
        w.panes=null;
        shooter?.Clear();
        Sound?.Reset();
        vr.ResetEffects();
        // Перед генерацией все колонки возвращаются в мир
        store.LoadAll();
        currentSeed = randomSeed ? (Environment.TickCount & 0x7FFFFFFF) : seed;
        sim.ResetSeed((uint)currentSeed);
        if (fp != null) { fp.Clear(); fp.ResetStats(); }
        if (activeSettlement!=SettlementMode.Terrain)
            buildings=new HouseWorld(this,w,currentSeed,activeSettlement);
        vr.buildings=buildings;
        if (useWindow) StartWindow();
        else if (buildings!=null) buildings.Stand(w,ops);
        else WorldGenerator.Generate(w, ops, library, currentSeed, gen);
        ops.ResetCounters();
        if (!w.Windowed) w.WakeAll();
        buildings?.InstallFixtures(this,w,FindAnyObjectByType<BodyManager>());
        if (player != null)
        {
            player.houseSpawn=buildings?.spawn;
            combat.population?.Dispose();
            combat.population=null;
            if(activeSettlement==SettlementMode.Impact)
            {
                player.life.settings=playerVitals.Copy();
                player.walkSpeed=5;
                player.life.impulseScale=1;
                player.life.braced=false;
                shooter?.ResetRun();
                paused=false;
            }
            combat.Respawn();
            if(buildings?.village!=null && (activeSettlement==SettlementMode.Impact || villageEnemies))
            {
                combat.population=new VillagePopulation(buildings.village,voxelSize);
                combat.population.Configure(evolution);
                combat.population.Connect(w,reg,ops,player,equippedPlayer ? equippedPlayer : playerModel,library,shooter);
            }
        }
    }


    internal void OpenMap()
    {
        if (!ready || fieldWorkshop!=null || MapOpen || EditingRules || graphicsPanel.open || shooter?.Editing==true) return;
        shooter?.StopAiming();
        JoinSimulation();
        Vector2? point=player==null ? null : new Vector2(player.pos.x,player.pos.z)/voxelSize;
        map=new WorldMapView(new WorldMapSource(currentSeed,voxelSize,library,terrain,w,store,point,buildings?.Home));
        viewer=this;
        Sound?.Listen(player?.CameraTarget()??camCtl.cam.transform.position,camCtl.cam.transform.right,true);
        previousTimeScale=Time.timeScale;
        Time.timeScale=0;
    }

    internal void CloseMap()
    {
        if (map==null) return;
        Time.timeScale=previousTimeScale;
        viewer=Inspecting?this:null;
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

    void Listen()
    {
        if(Sound==null) return;
        var point=player?.CameraTarget()??new Vector3(w.MinX+w.sx*.5f,w.sy*.5f,w.MinZ+w.sz*.5f)*voxelSize;
        Sound.Listen(point,camCtl.cam.transform.right,paused && Population?.Ended!=true);
    }

    void Update()
    {
        if (!ready || map!=null && HandleMap() || HandleInspector() || !Inspecting && (HandleWorkshop() || HandleMap())) return;


        // Всё, что трогает мир, выполняется только когда фоновый тик закончен
        JoinSimulation();
        w.current.Configure(currents);
        Listen();
        fp.PlayBlasts();
        w.panes?.CheckFrames(reg,fp);
        combat?.ResolveBlasts();

        if (ui.ConsumeEditorChanges(ref selected)) RebuildTables();
        else if (reg.StepsPerSecond != stepsPerSecond) reg.SetStepRate(library, stepsPerSecond);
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
        if(!Inspecting) HandleInput();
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
            bool run=Population?.Run==true;
            if(!run) health.Apply(combat,player,reg.surfaces);
            if(run && Population.Ended) paused=true;
            float actorDt = paused ? 0 : Time.deltaTime;
            if(Inspecting)
            {
                player.Observe(actorDt,camCtl.yaw,voxelSize);
            }
            else if (!graphicsPanel.open && !EditingRules && shooter?.Editing != true)
                player.Tick(actorDt,camCtl.yaw,voxelSize,run ? IgnoreReset : combat.Respawn,
                    shooter?.active==true && !pointerOverUI && Application.isFocused);
            if (!paused) combat.Step(actorDt);
            int fx, fy, fz;
            player.CellPos(voxelSize, out fx, out fy, out fz);
            sim.SetFocus(fx, fy, fz);
            // Выбор видимых чанков, прицел и сам кадр должны использовать одну камеру.
            camCtl.Follow(player.CameraTarget(), voxelSize, cameraHeightMode,
                cameraBaseLevel, cameraSmoothTime, Time.deltaTime);


            // [Э8] Стрельба
            if (!graphicsPanel.open && shooter != null && !EditingRules)
                shooter.Update(actorDt,voxelSize,pointerOverUI,vr.ViewLimit,Inspecting || releaseMouse);
            else shooter?.StopAiming();
            if (!EditingRules && shooter == null) player.PrepareRig(actorDt, voxelSize);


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
                if (window.Follow(fx,fz,ring,safe,EffectiveMargin))
                {
                    if(manager) manager.WindowChanged(this);
                    buildings?.InstallFixtures(this,w,manager);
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
        vr.PlantActor(player);
        vr.PlantActor(combat?.Enemy);
        if(Population!=null)
            foreach(var creature in Population.active)
                if(creature.Alive) vr.PlantActor(creature.body);
        vr.PlayerView(camCtl.cam,player);
        vr.Render(viewReserve,paused ? 0 : Time.deltaTime);
        if (bodyManager != null) bodyManager.RenderBodies(this);
        shooter?.RenderEffects(vr,paused ? 0 : Time.deltaTime);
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


        Listen();
        Sound?.Update(Time.unscaledDeltaTime);

        // Тики запускаются в самом конце, после рендера: мир дальше меняет только фоновый поток
        if (due > 0) LaunchSimulation(due);
    }


    void LateUpdate()
    {
        if (!ready) return;
        look.Apply(this);
    }


    static void IgnoreReset() {}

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
        if (kb != null && !EditingRules && kb.f1Key.wasPressedThisFrame) HudHidden = !HudHidden;
        if (kb == null) return;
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
            pause = kb.escapeKey.wasPressedThisFrame;
            regen = kb.rKey.wasPressedThisFrame;
        }
        bool click = false;
        if (ms != null)
        {
            scroll = ms.scroll.ReadValue().y * 0.01f;
            click = ms.leftButton.wasPressedThisFrame;
            lmb = ms.leftButton.isPressed; rmb = ms.rightButton.isPressed;
            mpos = ms.position.ReadValue();
        }
#else
        if (!EditingRules && Input.GetKeyDown(KeyCode.F1)) HudHidden = !HudHidden;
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
            pause = Input.GetKeyDown(KeyCode.Escape);
            regen = Input.GetKeyDown(KeyCode.R);
        }
        scroll = Input.mouseScrollDelta.y;
        bool click = Input.GetMouseButtonDown(0);
        lmb = Input.GetMouseButton(0); rmb = Input.GetMouseButton(1);
        mpos = Input.mousePosition;
#endif
        bool looking = shooter?.MouseLook == true;
        bool over = releaseMouse || !looking && Population?.Run!=true && ui.OverUI(mpos, uiScale, panelVisible: !HudHidden);
        pointerOverUI = over;   // [Э8]
        bool canTurn = !paused && !pause && !typing && player?.life.Dead != true && Application.isFocused;
        if (canTurn && rot != 0) camCtl.Rotate(rot, Time.deltaTime);
        if (canTurn && looking)
        {
#if ENABLE_INPUT_SYSTEM
            if (ms != null) camCtl.Turn(ms.delta.ReadValue().x, mouseSensitivity);
#else
            camCtl.Turn(Input.GetAxisRaw("Mouse X") * 10f, mouseSensitivity);
#endif
        }
        if (!over) camCtl.Zoom(scroll);
        if(Population?.Run==true)
        {
            if(regen) BuildWorld();
            else if(pause && !Population.Ended) paused=!paused;
            return;
        }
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
        if (player != null && player.life.Dead) return;


        // [Э8] В режиме стрельбы кисть отключена
        bool shooting = shooter != null && shooter.active;
        if (!over && !shooting && click && selected < reg.n && reg.kind[selected] == MatKind.Cloth)
        {
            if (BodyManager.Instance) BodyManager.Instance.HangSelectedCloth(camCtl.cam.ScreenPointToRay(mpos), library.materials[selected]);
        }
        else if (!over && !shooting && (lmb || rmb))
            vb.Paint(camCtl.cam, mpos, lmb ? selected : (byte)0, brush, voxelSize,vr.ViewLimit);
    }


    void OnGUI()
    {
        if(fieldWorkshop!=null) { fieldWorkshop.Draw(); return; }
        if (map!=null)
        {
            map.Draw(new Rect(0,0,Screen.width,Screen.height),true);
            return;
        }
        if(Inspecting) { inspector.Draw(camCtl.cam); return; }
        long t0 = PerfStats.Now();
        if (ready && !EditingRules && shooter?.Editing != true)
            graphicsPanel.Draw(this, ui, buildings?.village != null ? powerLines : null);
        if (ready && !HudHidden && !graphicsPanel.open && !EditingRules && shooter?.Editing!=true &&
            Population?.Ended!=true)
            player?.feedback?.Draw(player,combat,camCtl.cam,shooter?.active==true ? shooter.RunGun : null);
        if (graphicsPanel.open || EditingRules) shooter?.StopAiming();
        else shooter?.DrawAim();
        // Карта, настройки и мастерская открываются по своим клавишам даже при скрытой панели.
        if (!graphicsPanel.open && Event.current.type != EventType.Used)
        {
            if (shooter?.Editing == true) shooter.Draw();
            else if(Population?.Run==true)
            {
                if(!HudHidden || Population.Ended) Population.DrawRun(paused,camCtl.cam);
            }
            else if (!HudHidden) DrawGui();
            else if (ready && player != null && !EditingRules && player.life.Dead) HealthPanel.Death(player.life);
        }
        if(!HudHidden && !graphicsPanel.open && shooter?.Editing!=true) Population?.Draw();
        if(!HudHidden && !graphicsPanel.open && Population?.Run==true && shooter?.Editing!=true) Population.Markers(camCtl.cam);
        if(showEnemyPaths && Population?.Run==false && !HudHidden && !graphicsPanel.open && shooter?.Editing!=true)
            Population.DrawBehaviour(camCtl.cam);
        if (!HudHidden && graphics.counters && !graphicsPanel.open) quality.Draw();
        PerfStats.guiTicks += PerfStats.Now() - t0;
    }


    void DrawGui()
    {
        if (!ready || library == null || reg.kind == null) return;


        st.paused = paused;
        st.stepsPerSecond = stepsPerSecond;
        st.brush = brush;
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
        st.seedLabel = "Семя мира: " + currentSeed + (randomSeed ? " (случайный)" : " (фиксированный)") + chunks;


        if (player != null && !EditingRules) health.Draw(player,combat,reg.surfaces,camCtl.cam);
        ui.Draw(st, library, reg, ops);
        if (ui.settingsRequested) graphicsPanel.open = true;
        if (ui.hideRequested) HudHidden = true;


        paused = st.paused;
        stepsPerSecond = st.stepsPerSecond;
        brush = st.brush;
        selected = st.selected;


        // Изменения мира из GUI откладываются до следующего Update (после ожидания фонового тика)
        if (ui.regenRequested) pendingRegen = true;
        if (ui.mapRequested) requestMap = true;
    }
}
