using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class VoxelCA : MonoBehaviour
{
    [Header("Grid")]
    public int sx = 64;
    public int sy = 40;
    public int sz = 64;
    public float voxelSize = 0.25f;

    [Header("World")]
    public int seed = 12345;
    public bool randomSeed = false;

    [Header("Simulation")]
    public float stepsPerSecond = 30f;
    public int brush = 3;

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

    VoxelWorld w;
    CellOperations ops;
    MaterialRegistry reg;
    SimRandom rnd;
    SimContext ctx;
    SimulationManager sim;
    VoxelRenderer vr;
    CameraController camCtl;
    VoxelBrush vb;

    float acc;
    bool paused;
    int n;
    byte selected = 1;
    int currentSeed;

    MatKind[] kind;

    public CurrentSettings currents = CurrentSettings.Default;
    readonly SandboxUI sandbox = new SandboxUI();
    readonly SandboxState state = new SandboxState();

    void OnDisable() => sandbox.CloseRules();
    void OnDestroy() => sandbox.Dispose();

    // ---------------- Init ----------------

    void Start()
    {
        if (minMass <= 0f) minMass = 0.03f;
        if (maxCompress <= 0f) maxCompress = 0.02f;
        if (minFlow <= 0f) minFlow = 0.01f;
        if (flowDamping <= 0f) flowDamping = 0.5f;

        library = MaterialRegistry.Prepare(library);

        w = new VoxelWorld(sx, sy, sz);
        ops = new CellOperations(w);
        reg = new MaterialRegistry();
        rnd = new SimRandom((uint)Environment.TickCount);
        ctx = new SimContext(w, ops, reg, rnd);
        sim = new SimulationManager(ctx);
        vr = new VoxelRenderer(w, reg);
        vb = new VoxelBrush(w, ops, reg);
        camCtl = new CameraController();

        RebuildTables();
        foreach (var msg in reg.warnings) Debug.LogWarning("[MaterialRegistry] " + msg);

        if (FindFirstObjectByType<Light>() == null)
        {
            var lg = new GameObject("Sun");
            var l = lg.AddComponent<Light>();
            l.type = LightType.Directional;
            l.shadows = LightShadows.Soft;
            lg.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        BuildWorld();
    }

    void RebuildTables()
    {
        reg.Build(library, stepsPerSecond);
        n = reg.n;
        kind = reg.kind;
        ops.SetKinds(kind);
        Array.Copy(reg.stateMerge, ops.mergeOf, n);
        vr.Refresh(library);
    }

    void BuildWorld()
    {
        currentSeed = randomSeed ? (Environment.TickCount & 0x7FFFFFFF) : seed;
        sim.ResetSeed((uint)currentSeed);
        WorldGenerator.Generate(w, ops, library, currentSeed);
        ops.removedMass = 0f;
        ops.removedCells = 0;
    }

    // ---------------- Frame ----------------

    void Update()
    {
        w.current.Configure(currents);
        if (sandbox.ConsumeEditorChanges(ref selected)) RebuildTables();
        HandleInput();

        ctx.minMass = minMass;
        ctx.maxCompress = maxCompress;
        ctx.minFlow = minFlow;
        ctx.flowDamping = flowDamping;

        if (!paused)
        {
            acc += Time.deltaTime;
            float dt = 1f / stepsPerSecond;
            int guard = 0;
            while (acc >= dt && guard++ < 4) { sim.Step(); acc -= dt; }
            if (acc > dt) acc = 0f;
        }

        vr.voxelSize = voxelSize;
        vr.heightShade = heightShade;
        vr.shadows = shadows;
        vr.Render();
    }

    void LateUpdate()
    {
        camCtl.Apply(sx, sz, voxelSize);
    }

    // ---------------- Input ----------------

    void HandleInput()
    {
        int rot = 0; float scroll = 0f; bool lmb = false, rmb = false;
        Vector2 mpos = Vector2.zero;
        int sel = 0, br = 0, cyc = 0;
        bool pause = false, regen = false;
        bool typing = GUIUtility.keyboardControl != 0 || sandbox.RulesOpen || sandbox.Typing;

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
            pause = kb.escapeKey.wasPressedThisFrame;
            regen = kb.rKey.wasPressedThisFrame;
        }
        scroll = ms.scroll.ReadValue().y * 0.01f;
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
            pause = Input.GetKeyDown(KeyCode.Escape);
            regen = Input.GetKeyDown(KeyCode.R);
        }
        scroll = Input.mouseScrollDelta.y;
        lmb = Input.GetMouseButton(0); rmb = Input.GetMouseButton(1);
        mpos = Input.mousePosition;
#endif
        bool ui = sandbox.OverUI(mpos, uiScale);
        camCtl.Rotate(rot, Time.deltaTime);
        if (!ui) camCtl.Zoom(scroll);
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

        if (!ui && (lmb || rmb))
            vb.Paint(camCtl.cam, mpos, lmb ? selected : (byte)0, brush, voxelSize);
    }

    // ---------------- Tool panel ----------------

    void OnGUI()
    {
        if (library == null || kind == null) return;
        state.paused = paused;
        state.stepsPerSecond = stepsPerSecond;
        state.brush = brush;
        state.flowDamping = flowDamping;
        state.minMass = minMass;
        state.selected = selected;
        state.uiScale = uiScale;
        state.seedLabel = "Seed мира: " + currentSeed + (randomSeed ? " (случайный)" : " (фиксированный)");
        state.currents = currents;
        sandbox.Draw(state, library, reg, ops, liquidControls: true);
        currents = state.currents;
        paused = state.paused;
        stepsPerSecond = state.stepsPerSecond;
        brush = state.brush;
        flowDamping = state.flowDamping;
        minMass = state.minMass;
        selected = state.selected;
        if (sandbox.regenRequested) BuildWorld();
    }
}