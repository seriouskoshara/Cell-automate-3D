using System;
using System.Threading.Tasks;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public partial class WorldController : MonoBehaviour
{
    [Min(1)] public int sx = 128;
    [Min(1)] public int sy = 64;
    [Min(1)] public int sz = 128;
    [Min(.0001f)] public float voxelSize = 0.25f;

    public int seed = 12345;
    public bool randomSeed = false;

    public SettlementMode settlement;
    public bool remasteredWeapons=true;
    public bool villageEnemies;
    public bool showEnemyPaths;
    public EvolutionSettings evolution=new();
    public VillageCatalog villageCatalog=new();
    public EstateSettings estates=new();
    public SoundSettings sounds=new();
    internal WorldAudio Sound => w?.sound;
    internal VillagePopulation Population => combat?.population;
    internal bool FarShotsInFlight => shooter?.Shots.HasFarShots==true;
    internal PlayerSight Sight { get; private set; }
    readonly AimCone sightRing=new();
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
    internal static bool HudHidden { get; private set; }
    string sessionFolder;
    bool persistentWindow, useWindow;
    Exception reportedWindowError;
    internal VoxelWorld Grid => w;
#if UNITY_EDITOR || WINDOW_BENCHMARK
    internal FreeParticles TestParticles => fp;
    internal Camera TestCamera => camCtl.cam;
    internal Shotgun TestGun => shooter?.RunGun;
    internal void TestRestart() => pendingRegen=true;
    internal WorldMapView TestMap => map;
    internal VillagePlan TestVillage => buildings?.village;
    internal HousePlan TestHouse => buildings?.Home;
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
    [Min(1)] public float autoRadiusScale = 1.125f;
    [Min(0)] public int minFullRadius = 1;
    [Min(0)] public int maxFullRadius = 32;

    public CameraController.HeightMode cameraHeightMode = CameraController.HeightMode.Damped;
    [Tooltip("90° — строго сверху. Прежний наклон — 50°.")]
    [Range(15f, 90f)] public float cameraPitch = 90f;
    [Range(.02f, .6f)] public float mouseSensitivity = .18f;
    [Range(0,1)] public float eyeMotion = .45f;
    [Range(.18f, .5f)] public float playerScreenY = .42f;
    [Range(0, .15f)] public float aimPan = .08f;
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
    public VitalSettings enemyVitals = new VitalSettings { maxHP = 60, walkSpeed = 1.76f };
    ActorCombat combat;
    readonly HealthPanel health = new HealthPanel();
    public bool useBlockPlayer = true;
    public BlockModel playerModel;
    public BlockModel weaponModel;
    BlockModel equippedPlayer;
    [Range(4,6)] public float playerDiameterCells = 5;
    [Range(.5f, 8f)] public float dodgeDistance = PlayerController.DefaultDodgeDistance;
    BlockModel examplePlayer;

    // [Э8] Частицы и стрельба
    public bool shooterEnabled = true;
    [Min(100)] public int maxParticles = 6000;
    public bool animateFragments = true;
    public BloodSettings blood = new();
    static readonly int DryWounds = Shader.PropertyToID("_ResidentDryWounds");
    [Range(0, 4096)] public int detailBudget = 2048;
    [Range(0, 100)]
    [Tooltip("Для жидкостей и возвращаемых обломков. Капли из ран сохраняются при любом значении.")]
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
    internal bool FirstPerson => camCtl?.FirstPerson == true;
    // В песочнице остаётся обзор сверху. Перезапуск забега сохраняет выбор O.
    bool runFirstPerson=true;
    VoxelBrush vb;
    SandboxUI ui;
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
        return settlement == SettlementMode.House ? HouseWorld.StandError(size.x,size.y,size.z,estates) : null;
    }

    void Start()
    {
        if (minMass <= 0f) minMass = 0.03f;
        if (flowDamping <= 0f) flowDamping = 0.5f;
        if (autoRadiusScale < 1f) autoRadiusScale = 1.125f;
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
            w.sound.EnableMusic();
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
            float unit=activeSettlement==SettlementMode.Terrain ? voxelSize : voxelSize*ResidentLook.WorldScale;
            Sight=default;
            player = new PlayerController(w, reg, source, unit, playerDiameterCells, playerVitals,cameraTarget:true);
            player.shoulderHit = direction =>
            {
                camCtl.Recoil(direction,.52f);
                Population?.Noise(player.pos,22);
            };
            if (activeSettlement!=SettlementMode.Terrain)
            {
                player.height=12*unit;
                player.radius=ResidentLook.DiameterCells(playerDiameterCells)*.5f*voxelSize;
            }
            combat = new ActorCombat(w,ops,reg,voxelSize,player,useBlockPlayer ? (examplePlayer ? examplePlayer : playerModel) : null,enemyVitals);
            ui.health = health;
        }


        // [Э8]
        fp = new FreeParticles(w, ops, reg, maxParticles);
        fp.combat = combat;
        sim.SetParticles(fp);
        fp.SetLibrary(library);   // [Э8б]
        if (player != null && shooterEnabled)
        {
            shooter = new Shooter(w, reg, fp, player, camCtl, ops, library) { active = true };
            shooter.Shots.blood=blood;
        }


        BuildWorld();
        ready = true;
    }


    void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        shooter?.StopAiming();
        player?.CancelShiftTap();
    }

    void OnDisable()
    {
        RestoreGrowthCamera();
        Population?.EndGrowth();
        shooter?.StopAiming();
        player?.CancelShiftTap();
        camCtl?.ResetView();
        HudHidden = false;
        LeaveMenu();
        JoinSimulation();
        Sound?.Suspend();
        ui?.CloseRules();
        quality.Dispose();
        sightRing.Dispose();
        look?.Suspend();
        vr?.Suspend();
    }


    void OnDestroy()
    {
        JoinSimulation();
        Shader.SetGlobalFloat(DryWounds,0f);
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


    void FixedUpdate() { PerfStats.physicsSteps++; }

    // Ждёт окончания фонового тика. Можно вызывать снаружи (например, из тестов) перед обращением к миру.
    public void JoinSimulation()
    {
        if (simTask == null) return;


        long w0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try { simTask.Wait(); }
        catch (Exception e) { if (tkError == null) tkError = e; }
        long w1 = System.Diagnostics.Stopwatch.GetTimestamp();
        PerfStats.joinTicks+=w1-w0;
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
                    s.Step(steps);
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


    void ApplyEditorChanges()
    {
        if (ui.ConsumeEditorChanges(ref selected, out bool stains)) RebuildTables();
        else if (stains) w.stains?.Refresh(library);
    }

    void RebuildTables()
    {
        reg.Build(library, stepsPerSecond);
        shooter?.RunGun.nodes?.RefreshMaterials(library,reg);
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
        bool hasBlood=legacy>0 && materials[legacy-1].name=="Blood" && materials[legacy-1].kind==MatKind.Liquid;
        if(hasBlood) legacy--;
        int bloodIndex=legacy;
        bool hasSteel=legacy>0 && materials[legacy-1].name=="Steel";
        if(hasSteel) legacy--;
        int steelIndex=legacy;
        string beforeBlood=null,beforeSteel=null;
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
            if(hasBlood && i==bloodIndex) beforeBlood=Folder();
            if(hasSteel && i==steelIndex) beforeSteel=Folder();
            if(i==legacy) beforeRun=Folder();
            if (glass && i==legacy-1 && materials[26].name=="Clay") withClay=Folder();
            if (i==26 && clay && cables && mesh && roads) withCables=Folder();
            profile.Append('|').Append(m.name).Append('/').Append((int)m.kind);
        }
        string current=Folder();
        if (System.IO.Directory.Exists(current)) return current;
        if(System.IO.Directory.Exists(beforeBlood)) return beforeBlood;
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
        if(activeSettlement==SettlementMode.Impact)next.Cover=new DistantCover(reg);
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
        LeaveMenu();
        CloseWindow();
        if ((w.Windowed || buildings!=null) && BodyManager.Instance) BodyManager.Instance.ResetWindowBodies(this);
        buildings?.Dispose();
        buildings=null;
        w.panes=null;
        camCtl.ResetView();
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
            combat.cover=window?.Cover;
            if(activeSettlement==SettlementMode.Impact)
            {
                player.life.settings=playerVitals.Copy();
                player.life.impulseScale=1;
                player.life.braced=false;
                shooter?.ResetRun(remasteredWeapons);
                paused=false;
            }
            else if(shooter?.RunGun.nodes!=null)shooter.ResetRun();
            if(buildings?.village is VillagePlan plan)
            {
                var template = equippedPlayer ? equippedPlayer : playerModel;
                if(activeSettlement==SettlementMode.Impact || villageEnemies)
                {
                    combat.population=new VillagePopulation(plan,voxelSize);
                    combat.population.growthEnabled=true;
                    combat.population.Configure(evolution);
                    combat.population.Connect(w,reg,ops,player,template,library,shooter);
                    if(combat.population.Run && shooter!=null) combat.population.Assemble(shooter.RunGun);
                }
                var resident = Population?.residents[0] ?? VillagePopulation.PlayerResident(plan,voxelSize);
                player.SetResident(resident, template, playerDiameterCells,voxelSize,library);
                if (player.Actor) shooter?.BindWeapon();
            }
            combat.Respawn();
            if (Population?.Run == true && runFirstPerson && !player.life.Dead)
                camCtl.ToggleFirstPerson(player);
        }
    }


    void Listen()
    {
        if(Sound==null || camCtl?.cam==null) return;
        var point=player?.CameraTarget()??new Vector3(w.MinX+w.sx*.5f,w.sy*.5f,w.MinZ+w.sz*.5f)*voxelSize;
        Sound.Listen(point,camCtl.cam.transform.right,paused && Population?.Ended!=true);
    }

    // У чётного окна игрок может стоять в дальнем конце центрального чанка.
    // Постоянный предел убирает скачки зума на стыках. Пока сдвиг окна
    // задержан, дополнительно проверяем расстояние до реальной границы Full.
    internal static float WindowRadiusCells(VoxelWorld world, Vector3 feet, float vs, int ring)
    {
        if (!world.Windowed) return float.PositiveInfinity;
        const int n=VoxelWorld.ChunkSize;
        int half=Mathf.Min(world.ncx,world.ncz)/2;
        float radius=Mathf.Max(.5f,half-ring-1)*n;
        Vector3 p=feet/vs;
        if (world.MinX>0) radius=Mathf.Min(radius,p.x-world.MinX-ring*n);
        if (world.MinZ>0) radius=Mathf.Min(radius,p.z-world.MinZ-ring*n);
        if (world.MaxX<VoxelWorld.MapSide) radius=Mathf.Min(radius,world.MaxX-ring*n-p.x);
        if (world.MaxZ<VoxelWorld.MapSide) radius=Mathf.Min(radius,world.MaxZ-ring*n-p.z);
        return Mathf.Max(1,radius-1);
    }

    internal int FullRadiusFor(float radiusCells)
    {
        float radius=radiusCells/VoxelWorld.ChunkSize;
        ViewColumns=Mathf.CeilToInt(radius);
        if (!simRadiusAuto) return fullRadius;
        // Округляем только после добавления запаса. Лимит может уменьшить
        // запас за кадром, но не переводит видимые колонки в Reduced.
        int padded=Mathf.CeilToInt(radius*autoRadiusScale);
        return Mathf.Max(ViewColumns,Mathf.Clamp(padded,minFullRadius,maxFullRadius));
    }

    void Update()
    {
        if(ready && Population?.Processing==true)
        {
            JoinSimulation();
            Sound?.Music?.Tick(Time.unscaledDeltaTime,AudioSettings.dspTime,true,false);
            bool skip=false;
#if ENABLE_INPUT_SYSTEM
            skip=Keyboard.current?.spaceKey.wasPressedThisFrame==true;
#endif
            Population.ProcessGrowth(Time.unscaledDeltaTime,skip);
            return;
        }
        if (!ready || HandleMenu())
        {
            Sound?.Music?.Tick(Time.unscaledDeltaTime,AudioSettings.dspTime,true,false);
            if(look!=null) look.Projector=null;
            return;
        }


        // Всё, что трогает мир, выполняется только когда фоновый тик закончен
        JoinSimulation();
        w.current.Configure(currents);
        Listen();
        fp.PlayBlasts();
        w.panes?.CheckFrames(reg,fp);
        combat?.ResolveBlasts();

        ApplyEditorChanges();
        if (reg.StepsPerSecond != stepsPerSecond) reg.SetStepRate(library, stepsPerSecond);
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
        Vector2? aimDelta = null;
        bool exactAim=false;
        if(!Inspecting) HandleInput(ref aimDelta,ref exactAim);
        PerfStats.inputTicks += PerfStats.Now() - t0;


        camCtl.ApplyLimits();
        int ring = Mathf.Max(1, borderRing);
        if (w.Windowed) ring = Mathf.Min(ring, Mathf.Min(w.ncx,w.ncz)/2-1);

        if (player != null)
        {
            bool run=Population?.Run==true;
            if(!run) health.Apply(combat,player,reg.surfaces);
            if(run && Population.Ended){paused=true;Population.SaveGrowth();}
            if (camCtl.FirstPerson && player.life.Dead) camCtl.ResetView();
            float dt = paused ? 0 : Time.deltaTime;
            player.dodgeDistance = dodgeDistance;
            if(Inspecting) player.Observe(dt,camCtl.yaw,voxelSize);
            else if (!SettingsOpen && !EditingRules && shooter?.Editing != true)
                player.Tick(dt,camCtl.yaw,voxelSize,run ? IgnoreReset : combat.Respawn);
            else player.CancelShiftTap();

            bool aiming = aimDelta.HasValue && dt > 0 && !player.Climbing && !player.life.Dead;
            camCtl.EyeMotion=eyeMotion;
            camCtl.FramePlayer(playerScreenY, aimPan*(shooter?.RunGun.CameraPan??1), aiming && exactAim,
                aimDelta.GetValueOrDefault(), Time.deltaTime,aiming);
            // Стрелки, выбор видимых чанков и прицел используют кадр после перемещения.
            float loaded=WindowRadiusCells(w,player.pos,voxelSize,ring);
            float available=loaded;
            if (simRadiusAuto) available/=Mathf.Max(1,autoRadiusScale);
            // Сохраняем радиусы симуляции и число колонок для предзагрузки.
            // Геометрия может использовать уже рассчитанный запас Full.
            float drawCells=available;
            bool fitEyes=camCtl.FirstPerson && simRadiusAuto && !float.IsPositiveInfinity(loaded);
            if(fitEyes)
            {
                effRadius=FullRadiusFor(available);
                drawCells=Mathf.Min(loaded,effRadius*VoxelWorld.ChunkSize-1);
            }
            camCtl.Follow(player.CameraTarget(), voxelSize, cameraHeightMode,
                cameraBaseLevel, cameraSmoothTime, Time.deltaTime,available,drawCells);
            var floor=new Vector3(player.pos.x,0,player.pos.z);
            if(!fitEyes)effRadius=FullRadiusFor(camCtl.GroundRadiusCells(floor,voxelSize));
            float actorDt = paused ? 0 : Time.deltaTime;
            if (!paused)
            {
                Population?.SetActivity(w.Windowed && simLevels && reducedPeriod>1 ? effRadius : -1,vr);
                // Тот же снимок, по которому игрок видел врагов в последнем кадре.
                Population?.ObserveLamp(Sight,graphics,quality.Night);
                combat.Step(actorDt);
                if(Population?.Processing==true)return;
            }
            int fx, fy, fz;
            player.CellPos(voxelSize, out fx, out fy, out fz);
            sim.SetFocus(fx, fy, fz);


            // [Э8] Стрельба
            combat.horizon=camCtl.FirstPerson || FarShotsInFlight ? look.Horizon : null;
            if (!SettingsOpen && shooter != null && !EditingRules)
                shooter.Update(actorDt,voxelSize,pointerOverUI,camCtl.FirstPerson ? w.sy : vr.ViewLimit,Inspecting || releaseMouse);
            else shooter?.StopAiming();
            if (!EditingRules && shooter == null) player.PrepareRig(actorDt, voxelSize);


            if (window != null)
            {
                long followStart=PerfStats.Now();
                window.Lifetimes = distantLifetimes ? reg : null;
                var manager = BodyManager.Instance;
                bool safe = SupportEvents.Pending == 0 && (!manager || manager.CanShift(this));
                window.Prefetch = prefetchColumns;
                window.TileSide = tileSide;
                window.TilesPerBatch = tilesPerBatch;
                int required = Mathf.Max(ViewColumns + viewReserve, effRadius + ring);
                EffectiveMargin = Mathf.Clamp(windowMargin,0,Mathf.Max(0,WindowSize/2-required-1));
                if (window.Follow(fx,fz,ring,safe,EffectiveMargin))
                {
                    if(manager) manager.WindowChanged(this);
                    buildings?.InstallFixtures(this,w,manager);
                }
                PerfStats.windowTicks+=PerfStats.Now()-followStart;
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
        bool showDeath=player!=null && player.life.Dead && (!paused || Population?.Ended==true);
        if(showDeath)
        {
            player.StepDeath(Time.deltaTime,voxelSize,shooter?.Shots);
            if(paused)
            {
                shooter?.Shots.StepDebris(Time.deltaTime);
                fp.Step(Time.deltaTime,onlyBlood:true);
            }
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
            if (acc > dt) { PerfStats.droppedSeconds+=acc; acc = 0f; }
        }


        // Режим без фонового потока: тики считаются здесь же, как раньше
        if (due > 0 && !simInBackground)
        {
            if (simBeforeSteps != null) simBeforeSteps();   // [Э9]
            for (int i = 0; i < due; i++)
            {
                long s0 = PerfStats.Now();
                sim.Step(due);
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
        // Сетка ещё доступна на главном потоке. В LateUpdate фонарь возьмёт готовую ось.
        if(player!=null && !player.life.Dead)
        {
            Sight=new PlayerSight(player,graphics,camCtl.FirstPerson ? camCtl.cam : null);
            long visibilityStart=PerfStats.Now();
            combat.UpdateVisibility(Sight);
            PerfStats.visibilityTicks+=PerfStats.Now()-visibilityStart;
        }
        if(shooter!=null)shooter.Shots.DebrisSight=Sight;
        vr.LampShadows(Sight, player!=null && !player.life.Dead && graphics.chestLight && graphics.beamBrightness>0);
        look.ObserveRoofs(w,buildings?.village);
        Shader.SetGlobalFloat(DryWounds,blood?.enabled==false ? 1f : 0f);
        float daylight = quality.Apply(camCtl.cam,this);
        vr.Configure(graphics,fp,daylight);
        vr.BeginLights(camCtl.cam, materialLights);
        if (fp != null)
        {
            vr.Impact(fp.visualImpact,fp.weaponImpact,paused ? 0 : Time.deltaTime);
            fp.visualImpact = Vector4.zero;
            fp.weaponImpact = false;
        }
        var bodyManager = BodyManager.Instance;
        if (bodyManager != null) bodyManager.PlantContacts(this);
        vr.PlantActor(player);
        if(combat?.Enemy is { HiddenFromPlayer:false } enemy) vr.PlantActor(enemy);
        if(Population!=null)
            foreach(var creature in Population.active)
                if(creature.Alive && !creature.body.HiddenFromPlayer) vr.PlantActor(creature.body);
        vr.PlayerView(camCtl.cam,camCtl.FirstPerson ? null : player);
        long drawStart=PerfStats.Now();
        PerfStats.setupTicks+=drawStart-r0;
        vr.Render(viewReserve,paused ? 0 : Time.deltaTime);
        long bodiesStart=PerfStats.Now();
        PerfStats.gridTicks+=bodiesStart-drawStart;
        if (bodyManager != null) bodyManager.RenderBodies(this);
        long lightStart=PerfStats.Now();
        PerfStats.ragdollTicks+=lightStart-bodiesStart;
        // Проектор читает преграды после обновления позы и до фонового тика.
        look.Projector = !FirstPerson && menu==MenuPage.Game && !HudHidden && Population?.Run==true && !Population.Ended
            ? Population.PrepareProjection(camCtl.cam,graphics) : null;
        shooter?.RenderEffects(vr,paused && !showDeath ? 0 : Time.deltaTime);
        vr.EndLights();
        long particleStart=PerfStats.Now();
        PerfStats.lightTicks+=particleStart-lightStart;
        if (fp != null)
        {
            fp.Render(voxelSize,graphics.gpuInstances);
            // После LaunchSimulation взрыв может пополнять пул, пока рисуется OnGUI.
            displayedParticles = fp.count;
            displayedMass = fp.InFlightMass();
            displayedClothWater = BodyManager.ClothWater(w);
        }
        long rendered=PerfStats.Now();
        PerfStats.particleTicks+=rendered-particleStart;
        PerfStats.renderTicks += rendered - r0;
        if (graphics.counters) quality.Measure(r0,vr);


        Listen();
        Sound?.Update(Time.unscaledDeltaTime,quality.Night,
            player==null ? 1 : player.life.HP/player.life.Max,
            Population?.Ended==false ? Population.PulseWarning : 0);
        if(Sound?.Music is AdaptiveMusic music)
        {
            bool freeze=paused || player?.life.Dead==true || Population?.Ended==true;
            if(!freeze) music.Activity.Tick(Time.unscaledDeltaTime,player,Population);
            music.Tick(Time.unscaledDeltaTime,AudioSettings.dspTime,freeze,SettingsOpen);
        }

        // Тики запускаются в самом конце, после рендера: мир дальше меняет только фоновый поток
        if (due > 0) LaunchSimulation(due);
    }


    Camera pausedGrowthCamera;

    void RestoreGrowthCamera()
    {
        if(pausedGrowthCamera)pausedGrowthCamera.enabled=true;
        pausedGrowthCamera=null;
    }

    void LateUpdate()
    {
        // The opaque growth screen draws its own model to a separate texture.
        // Leave manually rendered cameras disabled when the overlay goes away.
        if(ready && Population?.ShowingGrowth==true)
        {
            if(!pausedGrowthCamera && camCtl.cam && camCtl.cam.enabled)
            {
                pausedGrowthCamera=camCtl.cam;
                pausedGrowthCamera.enabled=false;
            }
            return;
        }
        if(pausedGrowthCamera)RestoreGrowthCamera();
        if (!ready) return;
        Population?.DrawAnchors();
        look.Apply(this,quality.Night);
    }


    static void IgnoreReset() {}

    void HandleInput(ref Vector2? aimDelta,ref bool exactAim)
    {
        if (SettingsOpen || menu==MenuPage.Materials || shooter?.Editing == true) { pointerOverUI = true; return; }
        int n = reg.n;
        float scroll = 0f; bool lmb = false, rmb = false;
        Vector2 mpos = Vector2.zero;
        int sel = 0, br = 0, cyc = 0;
        bool pause = false, regen = false, projection = false, toggleView = false;
        bool typing = GUIUtility.keyboardControl != 0 || EditingRules;


#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb != null && !EditingRules && kb.f1Key.wasPressedThisFrame) HudHidden = !HudHidden;
        if (kb == null) return;
        if (!typing)
        {
            exactAim=kb.qKey.isPressed;
            toggleView=kb.oKey.wasPressedThisFrame;
            projection=kb.tabKey.wasPressedThisFrame;
            if (player != null && !paused && kb.lKey.wasPressedThisFrame) graphics.chestLight = !graphics.chestLight;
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
            exactAim=Input.GetKey(KeyCode.Q);
            toggleView=Input.GetKeyDown(KeyCode.O);
            projection=Input.GetKeyDown(KeyCode.Tab);
            if (player != null && !paused && Input.GetKeyDown(KeyCode.L)) graphics.chestLight = !graphics.chestLight;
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
        bool over = EditingRules || releaseMouse || PauseTabs && mpos.y>Screen.height-GameTabs.Height || !looking && Population?.Run!=true && ui.OverUI(mpos, uiScale, panelVisible: !HudHidden);
        pointerOverUI = over;   // [Э8]
        bool canTurn = !paused && !pause && !typing && player?.life.Dead != true && Application.isFocused;
        if (toggleView && canTurn && player != null)
        {
            camCtl.ToggleFirstPerson(player);
            if(Population?.Run==true)runFirstPerson=camCtl.FirstPerson;
        }
        // Во время боя R обслуживает патронники. Сброс доступен в паузе и после завершения.
        if(shooter?.active==true && !paused && Population?.Ended!=true) regen=false;
        if (canTurn && !over && shooter?.active == true)
        {
#if ENABLE_INPUT_SYSTEM
            Vector2 delta = ms != null ? ms.delta.ReadValue() : Vector2.zero;
#else
            Vector2 delta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;
#endif
            if (!looking) delta = Vector2.zero;
            if(!exactAim || camCtl.FirstPerson) camCtl.Turn(delta.x, mouseSensitivity, delta.y);
            aimDelta=delta*(mouseSensitivity/.18f);
        }
        if (!over) camCtl.Zoom(scroll);
        if(Population?.Run==true)
        {
            if(regen) BuildWorld();
            else if(pause && !Population.Ended) paused=!paused;
            if(!regen) Population.projection.Update(projection,paused || HudHidden || Population.Ended,Time.unscaledDeltaTime);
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
        if(Population?.ShowingGrowth==true){Population.DrawGrowth();return;}
        XenoMenu.Words=graphics.xenoEstonian?XenoText.Estonian:XenoText.Basque;
        if (menu!=MenuPage.Game) { DrawMenu(); return; }
        long t0 = PerfStats.Now();
        if (ready && !HudHidden && !EditingRules && Population?.Ended!=true)
        {
            if (graphics.showSightRadius && Sight.radius>0 && player!=null && !player.life.Dead &&
                Event.current.type==EventType.Repaint)
                sightRing.Draw(camCtl.cam,default,player.pos,Vector3.up,Sight.radius,
                    XenoMenu.Alpha(XenoHud.Mint,.39f),default,Shotgun.Both,sight:true);
            player?.feedback?.Draw(player,combat,camCtl.cam,shooter?.active==true ? shooter.RunGun : null,FirstPerson);
        }
        if (EditingRules) shooter?.StopAiming();
        if (Event.current.type != EventType.Used)
        {
            if(Population?.Run==true)
            {
                if(!HudHidden || Population.Ended) Population.DrawRun(paused,camCtl.cam,graphics);
            }
            else if (!HudHidden) DrawGui();
            else if (ready && player != null && !EditingRules && player.life.Dead) HealthPanel.Death(player.life);
        }
        if(!HudHidden) Population?.Draw(PauseTabs?GameTabs.Height:0);
        if(!HudHidden && Population?.Run==true) Population.Markers(camCtl.cam);
        if(showEnemyPaths && Population?.Run==false && !HudHidden)
            Population.DrawBehaviour(camCtl.cam);
        if (!HudHidden && graphics.counters && !(Population?.projection.Open>0)) quality.Draw();
        if (!EditingRules) shooter?.DrawAim();
        if(PauseTabs) DrawTabs();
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


        float top=PauseTabs?GameTabs.Height:0;
        if (player != null && !EditingRules) health.Draw(player,combat,reg.surfaces,camCtl.cam,top);
        ui.Draw(st, library, reg, ops, top:top);
        if (ui.settingsRequested) requestedPage=MenuPage.Settings;
        if (ui.hideRequested) HudHidden = true;


        paused = st.paused;
        stepsPerSecond = st.stepsPerSecond;
        brush = st.brush;
        selected = st.selected;


        // Изменения мира из GUI откладываются до следующего Update (после ожидания фонового тика)
        if (ui.regenRequested) pendingRegen = true;
        if (ui.mapRequested) requestedPage=MenuPage.Map;
    }
}
