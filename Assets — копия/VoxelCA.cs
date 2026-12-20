using System;
using System.Collections.Generic;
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

    const int S = 8;
    const int BATCH = 1000;

    byte[] g;
    float[] mass, newMass;
    bool[] moved;
    float acc;
    bool paused;
    int n;
    byte selected = 1;
    int tick;

    MatKind[] kind;
    float[] dens, visc, buoy, lifeCh, size, vari;
    int[] flow;
    byte[] decay;
    bool[] hasRule;
    List<RuleDef>[] table;

    Mesh cube;
    Material[] mats;
    Matrix4x4[][] buf;
    int[] cnt;

    float yaw = 35f, pitch = 50f, dist = 90f;
    Camera cam;

    uint rng = 2463534242u;
    uint Rnd() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return rng; }
    float Rf() { return (Rnd() & 0xFFFFFF) / 16777216f; }
    int Ri(int k) { return (int)(Rnd() % (uint)k); }

    int Idx(int x, int y, int z) { return (y * sz + z) * sx + x; }
    bool In(int x, int y, int z) { return x >= 0 && y >= 0 && z >= 0 && x < sx && y < sy && z < sz; }

    static readonly int[] DX = { 1, -1, 0, 0 };
    static readonly int[] DZ = { 0, 0, 1, -1 };
    static readonly int[] NX = { 1, -1, 0, 0, 0, 0 };
    static readonly int[] NY = { 0, 0, 1, -1, 0, 0 };
    static readonly int[] NZ = { 0, 0, 0, 0, 1, -1 };

    // ---------------- Init ----------------

    void Start()
    {
        rng = (uint)Environment.TickCount | 1u;

        if (minMass <= 0f) minMass = 0.03f;
        if (maxCompress <= 0f) maxCompress = 0.02f;
        if (minFlow <= 0f) minFlow = 0.01f;
        if (flowDamping <= 0f) flowDamping = 0.5f;

        if (library == null)
        {
            library = ScriptableObject.CreateInstance<MaterialLibrary>();
            library.FillDefaults();
        }
        else if (library.materials.Count == 0)
        {
            library.FillDefaults();
        }
        if (library.materials[0].name != "Air")
            library.materials.Insert(0, new MatDef { name = "Air", kind = MatKind.Empty });

        g = new byte[sx * sy * sz];
        mass = new float[g.Length];
        newMass = new float[g.Length];
        moved = new bool[g.Length];

        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);

        RebuildTables();
        EnsureVisuals();

        cam = Camera.main;
        if (cam == null)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            cam = go.AddComponent<Camera>();
        }
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.7f, 0.85f);
        cam.farClipPlane = 1000f;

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

    int Look(Dictionary<string, int> ids, string s)
    {
        int v;
        return (s != null && ids.TryGetValue(s, out v)) ? v : -1;
    }

    void RebuildTables()
    {
        var mt = library.materials;
        n = Mathf.Min(mt.Count, 255);
        kind = new MatKind[n];
        dens = new float[n]; visc = new float[n]; buoy = new float[n];
        lifeCh = new float[n]; size = new float[n]; vari = new float[n];
        flow = new int[n]; decay = new byte[n];
        hasRule = new bool[n];
        table = new List<RuleDef>[n * n];

        var ids = new Dictionary<string, int>();
        for (int i = 0; i < n; i++)
            if (!string.IsNullOrEmpty(mt[i].name) && !ids.ContainsKey(mt[i].name)) ids[mt[i].name] = i;

        for (int i = 0; i < n; i++)
        {
            var d = mt[i];
            kind[i] = d.kind;
            dens[i] = d.density;
            visc[i] = d.viscosity;
            buoy[i] = d.buoyancy;
            flow[i] = Mathf.Max(1, d.flowRange);
            size[i] = Mathf.Clamp(d.size, 0.2f, 1f);
            vari[i] = d.colorVariation;
            lifeCh[i] = d.lifetime > 0f ? 1f / (d.lifetime * stepsPerSecond) : 0f;
            int dv;
            decay[i] = (byte)((d.decayInto != null && ids.TryGetValue(d.decayInto, out dv)) ? dv : 0);
        }

        foreach (var r in library.rules)
        {
            r.ia = Look(ids, r.a);
            r.ib = Look(ids, r.b);
            r.ra = string.IsNullOrEmpty(r.resultA) ? -1 : Look(ids, r.resultA);
            r.rb = string.IsNullOrEmpty(r.resultB) ? -1 : Look(ids, r.resultB);
            if (r.ia < 0 || r.ib < 0) continue;
            int k = r.ia * n + r.ib;
            if (table[k] == null) table[k] = new List<RuleDef>();
            table[k].Add(r);
            hasRule[r.ia] = true;
        }
    }

    void EnsureVisuals()
    {
        if (mats == null || mats.Length != n * S)
        {
            if (mats != null) foreach (var m in mats) if (m != null) Destroy(m);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            mats = new Material[n * S];
            for (int k = 0; k < mats.Length; k++)
            {
                mats[k] = new Material(sh);
                mats[k].enableInstancing = true;
                if (mats[k].HasProperty("_Smoothness")) mats[k].SetFloat("_Smoothness", 0.1f);
                if (mats[k].HasProperty("_Metallic")) mats[k].SetFloat("_Metallic", 0f);
                if (mats[k].HasProperty("_Glossiness")) mats[k].SetFloat("_Glossiness", 0.1f);
            }
            buf = new Matrix4x4[n * S][];
            cnt = new int[n * S];
        }

        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            for (int s = 0; s < S; s++)
            {
                float f = Mathf.Lerp(0.55f, 1.3f, s / (float)(S - 1));
                Color c = new Color(d.color.r * f, d.color.g * f, d.color.b * f, 1f);
                var m = mats[i * S + s];
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
                if (m.HasProperty("_Color")) m.SetColor("_Color", c);
                if (d.glow > 0f && m.HasProperty("_EmissionColor"))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", c * d.glow);
                }
                else if (m.HasProperty("_EmissionColor"))
                {
                    m.DisableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", Color.black);
                }
            }
        }
    }

    byte Gid(string nm, byte fb)
    {
        int idx = library.materials.FindIndex(m => m.name == nm);
        return idx < 0 ? fb : (byte)idx;
    }

    void BuildWorld()
    {
        Array.Clear(g, 0, g.Length);
        Array.Clear(mass, 0, mass.Length);
        Array.Clear(newMass, 0, newMass.Length);
        byte stone = Gid("Stone", 0), dirt = Gid("Dirt", 0), sand = Gid("Sand", 0);
        byte water = Gid("Water", 0), wood = Gid("Wood", 0);
        int waterLevel = 8;
        float ox = Rf() * 100f;
        int[,] hs = new int[sx, sz];

        for (int z = 0; z < sz; z++)
            for (int x = 0; x < sx; x++)
            {
                float h = 5f + Mathf.PerlinNoise(x * 0.05f + ox, z * 0.05f + ox) * 18f
                             + Mathf.PerlinNoise(x * 0.15f + ox, z * 0.15f) * 3f;
                int hh = Mathf.Clamp((int)h, 1, sy - 8);
                hs[x, z] = hh;
                for (int y = 0; y <= hh; y++)
                {
                    byte id = stone;
                    if (y > 0 && y >= hh - 2) id = hh <= waterLevel + 1 ? sand : dirt;
                    g[Idx(x, y, z)] = id;
                }
                for (int y = hh + 1; y <= waterLevel; y++) g[Idx(x, y, z)] = water;
            }

        if (wood != 0)
        {
            for (int t = 0; t < 40; t++)
            {
                int x = 2 + Ri(sx - 4), z = 2 + Ri(sz - 4);
                int hh = hs[x, z];
                if (g[Idx(x, hh, z)] != dirt || hh + 6 >= sy) continue;
                int th = 4 + Ri(3);
                for (int k = 1; k <= th; k++) g[Idx(x, hh + k, z)] = wood;
            }
        }
    }

    // ---------------- Frame ----------------

    void Update()
    {
        HandleInput();
        if (!paused)
        {
            acc += Time.deltaTime;
            float dt = 1f / stepsPerSecond;
            int guard = 0;
            while (acc >= dt && guard++ < 4) { Step(); acc -= dt; }
            if (acc > dt) acc = 0f;
        }
        Render();
    }

    void LateUpdate()
    {
        Vector3 target = new Vector3(sx * 0.5f, 8f, sz * 0.5f) * voxelSize;
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.position = target - rot * Vector3.forward * dist * voxelSize;
        cam.transform.rotation = rot;
    }

    // ---------------- Simulation ----------------

    void Step()
    {
        Array.Clear(moved, 0, moved.Length);
        tick++;
        bool flip = (tick & 1) == 0;

        // normalize mass: new liquid cells get full mass, non-liquid cells get none
        for (int i = 0; i < g.Length; i++)
        {
            byte m = g[i];
            if (m != 0 && m < n && kind[m] == MatKind.Liquid)
            {
                if (mass[i] <= 0f) mass[i] = 1f;
            }
            else mass[i] = 0f;
        }

        for (int y = 0; y < sy; y++)
            for (int zi = 0; zi < sz; zi++)
            {
                int z = flip ? zi : sz - 1 - zi;
                for (int xi = 0; xi < sx; xi++)
                {
                    int x = flip ? sx - 1 - xi : xi;
                    int i = Idx(x, y, z);
                    byte m = g[i];
                    if (m == 0 || moved[i] || m >= n) continue;

                    if (hasRule[m] && ApplyRules(x, y, z, i, m)) continue;

                    if (lifeCh[m] > 0f && Rf() < lifeCh[m])
                    {
                        g[i] = decay[m];
                        moved[i] = true;
                        continue;
                    }

                    switch (kind[m])
                    {
                        case MatKind.Powder: StepPowder(x, y, z, i, m); break;
                        case MatKind.Liquid: StepLiquidSwap(x, y, z, i, m); break;
                        case MatKind.Gas:
                        case MatKind.Effect: StepGas(x, y, z, i, m); break;
                    }
                }
            }

        FlowLiquids();
    }

    bool ApplyRules(int x, int y, int z, int i, byte m)
    {
        int d = Ri(6);
        int nx = x + NX[d], ny = y + NY[d], nz = z + NZ[d];
        if (!In(nx, ny, nz)) return false;
        int j = Idx(nx, ny, nz);
        if (moved[j]) return false;
        var list = table[m * n + g[j]];
        if (list == null) return false;
        for (int k = 0; k < list.Count; k++)
        {
            var r = list[k];
            if (Rf() < r.chance)
            {
                if (r.ra >= 0) g[i] = (byte)r.ra;
                if (r.rb >= 0) g[j] = (byte)r.rb;
                moved[i] = true; moved[j] = true;
                return true;
            }
        }
        return false;
    }

    bool Pass(byte me, int j)
    {
        byte t = g[j];
        return kind[t] != MatKind.Solid && dens[t] < dens[me];
    }

    bool Disp(byte me, int j) { return !moved[j] && Pass(me, j); }

    void Swap(int i, int j)
    {
        byte t = g[i]; g[i] = g[j]; g[j] = t;
        float mm = mass[i]; mass[i] = mass[j]; mass[j] = mm;
        moved[i] = true; moved[j] = true;
    }

    bool Heavy(byte id)
    {
        var k = kind[id];
        return k == MatKind.Liquid || k == MatKind.Powder || k == MatKind.Solid;
    }

    void StepPowder(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        int below = Idx(x, y - 1, z);
        if (Disp(m, below)) { Swap(i, below); return; }
        if (visc[m] > 0f && Rf() < visc[m]) return;

        int s = Ri(4);
        for (int k = 0; k < 4; k++)
        {
            int d = (s + k) & 3;
            int nx = x + DX[d], nz = z + DZ[d];
            if (!In(nx, y - 1, nz)) continue;
            int diag = Idx(nx, y - 1, nz);
            if (Pass(m, Idx(nx, y, nz)) && Disp(m, diag)) { Swap(i, diag); return; }
        }
    }

    // dense liquid sinks into lighter liquid / gas as a whole cell
    void StepLiquidSwap(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        int below = Idx(x, y - 1, z);
        byte t = g[below];
        if (t != 0 && t != m && Disp(m, below)) Swap(i, below);
    }

    // ---------------- Mass based liquids ----------------

    float Stable(float total)
    {
        if (total <= 1f) return 1f;
        if (total < 2f + maxCompress) return (1f + total * maxCompress) / (1f + maxCompress);
        return (total + maxCompress) * 0.5f;
    }

    bool CanFlow(byte m, int j)
    {
        byte t = g[j];
        return t == 0 || t == m;
    }

    void Put(int i, int j, byte m, float f)
    {
        newMass[i] -= f;
        newMass[j] += f;
        if (g[j] == 0) g[j] = m;
    }

    void FlowLiquids()
    {
        Array.Copy(mass, newMass, mass.Length);

        for (int y = 0; y < sy; y++)
            for (int z = 0; z < sz; z++)
                for (int x = 0; x < sx; x++)
                {
                    int i = Idx(x, y, z);
                    byte m = g[i];
                    if (m == 0 || m >= n || kind[m] != MatKind.Liquid || moved[i]) continue;

                    float rem = mass[i];
                    if (rem <= 0f) continue;
                    float vf = 1f - visc[m];

                    if (y > 0)
                    {
                        int j = Idx(x, y - 1, z);
                        if (CanFlow(m, j))
                        {
                            float below = mass[j];
                            float f = Stable(rem + below) - below;
                            if (f > minFlow) f *= flowDamping;
                            f = Mathf.Clamp(f, 0f, Mathf.Min(1f, rem));
                            if (f > 0f) { Put(i, j, m, f); rem -= f; }
                        }
                    }
                    if (rem <= 0f) continue;

                    int s = Ri(4);
                    for (int k = 0; k < 4; k++)
                    {
                        int d = (s + k) & 3;
                        int nx = x + DX[d], nz = z + DZ[d];
                        if (!In(nx, y, nz)) continue;
                        int j = Idx(nx, y, nz);
                        if (!CanFlow(m, j)) continue;
                        float f = (rem - mass[j]) * 0.25f;
                        if (f > minFlow) f *= flowDamping;
                        f = Mathf.Clamp(f * vf, 0f, rem);
                        if (f > 0f) { Put(i, j, m, f); rem -= f; }
                        if (rem <= 0f) break;
                    }
                    if (rem <= 0f) continue;

                    if (y + 1 < sy)
                    {
                        int j = Idx(x, y + 1, z);
                        if (CanFlow(m, j))
                        {
                            float f = rem - Stable(rem + mass[j]);
                            if (f > minFlow) f *= flowDamping;
                            f = Mathf.Clamp(f, 0f, rem);
                            if (f > 0f) { Put(i, j, m, f); rem -= f; }
                        }
                    }
                }

        for (int i = 0; i < g.Length; i++)
        {
            byte m = g[i];
            if (m != 0 && m < n && kind[m] == MatKind.Liquid && newMass[i] < minMass)
            {
                g[i] = 0;
                newMass[i] = 0f;
            }
        }

        var tmp = mass; mass = newMass; newMass = tmp;
    }

    void StepGas(int x, int y, int z, int i, byte m)
    {
        if (y + 1 < sy && Rf() < buoy[m])
        {
            int up = Idx(x, y + 1, z);
            byte t = g[up];
            bool ok = t == 0
                || ((kind[t] == MatKind.Gas || kind[t] == MatKind.Effect) && dens[t] > dens[m])
                || (kind[m] == MatKind.Gas && kind[t] == MatKind.Liquid);
            if (ok && !moved[up]) { Swap(i, up); return; }
        }
        if (Rf() < 0.5f)
        {
            int d = Ri(4);
            int nx = x + DX[d], nz = z + DZ[d];
            if (!In(nx, y, nz)) return;
            int j = Idx(nx, y, nz);
            if (g[j] == 0 && !moved[j]) Swap(i, j);
        }
    }

    // ---------------- Rendering ----------------

    bool Open(int x, int y, int z)
    {
        if (!In(x, y, z)) return true;
        byte id = g[Idx(x, y, z)];
        return id == 0 || size[id] < 1f;
    }

    float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return (h & 1023u) / 1023f;
        }
    }

    void Flush(int k)
    {
        if (cnt[k] == 0) return;
        var rp = new RenderParams(mats[k]);
        rp.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On
                                       : UnityEngine.Rendering.ShadowCastingMode.Off;
        rp.receiveShadows = shadows;
        Graphics.RenderMeshInstanced(rp, cube, 0, buf[k], cnt[k]);
        cnt[k] = 0;
    }

    void Render()
    {
        for (int y = 0; y < sy; y++)
            for (int z = 0; z < sz; z++)
                for (int x = 0; x < sx; x++)
                {
                    int i = Idx(x, y, z);
                    byte m = g[i];
                    if (m == 0 || m >= n) continue;
                    if (!(Open(x + 1, y, z) || Open(x - 1, y, z) || Open(x, y + 1, z) ||
                          Open(x, y - 1, z) || Open(x, y, z + 1) || Open(x, y, z - 1))) continue;

                    float noise = Hash(x, y, z);
                    float t = 0.5f + (noise - 0.5f) * vari[m] + ((y / (float)sy) - 0.3f) * heightShade;
                    int s = Mathf.Clamp(Mathf.RoundToInt(t * (S - 1)), 0, S - 1);
                    int k = m * S + s;
                    if (buf[k] == null) buf[k] = new Matrix4x4[BATCH];

                    float sc = size[m];
                    float h = sc;
                    if (kind[m] == MatKind.Liquid)
                    {
                        bool capped = y + 1 < sy && g[Idx(x, y + 1, z)] == m;
                        h = capped ? 1f : Mathf.Clamp(mass[i], 0.12f, 1f);
                    }
                    Vector3 pos = new Vector3(x + 0.5f, y + (kind[m] == MatKind.Liquid ? h * 0.5f : 0.5f), z + 0.5f) * voxelSize;
                    Vector3 scl = new Vector3(sc, h, sc) * voxelSize;

                    buf[k][cnt[k]++] = Matrix4x4.TRS(pos, Quaternion.identity, scl);
                    if (cnt[k] == BATCH) Flush(k);
                }
        for (int k = 0; k < cnt.Length; k++) Flush(k);
    }

    // ---------------- Input ----------------

    bool OverUI(Vector2 mp) { return mp.x <= panel.xMax * uiScale; }

    void HandleInput()
    {
        int rot = 0; float scroll = 0f; bool lmb = false, rmb = false;
        Vector2 mpos = Vector2.zero;
        int sel = 0, br = 0, cyc = 0;
        bool pause = false, regen = false;
        bool typing = GUIUtility.keyboardControl != 0;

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
        lmb = Input.GetMouseButton(0); rmb = Input.GetMouseButton(1);
        mpos = Input.mousePosition;
#endif
        bool ui = OverUI(mpos);
        yaw += rot * 90f * Time.deltaTime;
        if (!ui) dist = Mathf.Clamp(dist - scroll * 5f, 20f, 250f);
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

        if (!ui && (lmb || rmb)) Paint(mpos, lmb ? selected : (byte)0);
    }

    void Paint(Vector2 mpos, byte mat)
    {
        Ray r = cam.ScreenPointToRay(mpos);
        int px = -1, py = -1, pz = -1;
        float stepLen = voxelSize * 0.5f;
        float maxT = 500f * voxelSize;
        for (float t = 0; t < maxT; t += stepLen)
        {
            Vector3 p = (r.origin + r.direction * t) / voxelSize;
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            if (!In(x, y, z)) { px = -1; continue; }
            byte id = g[Idx(x, y, z)];
            if (id != 0 && id < n && Heavy(id))
            {
                int cx = x, cy = y, cz = z;
                if (mat != 0) { if (px < 0) return; cx = px; cy = py; cz = pz; }
                Brush(cx, cy, cz, mat);
                return;
            }
            px = x; py = y; pz = z;
        }
    }

    void Brush(int cx, int cy, int cz, byte mat)
    {
        int r = brush;
        for (int y = -r; y <= r; y++)
            for (int z = -r; z <= r; z++)
                for (int x = -r; x <= r; x++)
                {
                    if (x * x + y * y + z * z > r * r) continue;
                    int nx = cx + x, ny = cy + y, nz = cz + z;
                    if (!In(nx, ny, nz)) continue;
                    int i = Idx(nx, ny, nz);
                    if (mat == 0)
                    {
                        if (ny > 0) { g[i] = 0; mass[i] = 0f; }
                    }
                    else if (g[i] == 0)
                    {
                        g[i] = mat;
                        mass[i] = kind[mat] == MatKind.Liquid ? 1f : 0f;
                    }
                }
    }

    // ---------------- Tool panel ----------------

    Rect panel = new Rect(10, 10, 340, 0);
    Vector2 scrollPos;
    bool showRules;
    static readonly string[] kindNames = { "Воздух", "Газ", "Эффект", "Жидкость", "Порошок", "Твёрдое" };

    float Slider(string label, float v, float a, float b)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(110));
        v = GUILayout.HorizontalSlider(v, a, b);
        GUILayout.Label(v.ToString("0.###"), GUILayout.Width(46));
        GUILayout.EndHorizontal();
        return v;
    }

    void OnGUI()
    {
        if (library == null || kind == null) return;
        GUI.matrix = Matrix4x4.Scale(new Vector3(uiScale, uiScale, 1f));
        panel.height = Screen.height / uiScale - 20f;
        GUI.Box(panel, "");
        GUILayout.BeginArea(new Rect(panel.x + 8, panel.y + 8, panel.width - 16, panel.height - 16));
        scrollPos = GUILayout.BeginScrollView(scrollPos);

        paused = GUILayout.Toggle(paused, " Пауза (Space)");
        stepsPerSecond = Slider("Шагов в секунду", stepsPerSecond, 5f, 120f);
        brush = Mathf.RoundToInt(Slider("Кисть", brush, 1, 10));
        flowDamping = Slider("Скорость течения", flowDamping, 0.1f, 1f);
        minMass = Slider("Мин. масса воды", minMass, 0.005f, 0.15f);
        if (GUILayout.Button("Перегенерировать мир (R)")) BuildWorld();

        GUILayout.Space(6);
        GUILayout.Label("Материалы (клавиши 1-0, Z/X - листать):");
        var mt = library.materials;
        for (int i = 1; i < n; i++)
        {
            if ((i - 1) % 3 == 0) GUILayout.BeginHorizontal();
            var old = GUI.backgroundColor;
            GUI.backgroundColor = mt[i].color;
            string key = i <= 9 ? i.ToString() : (i == 10 ? "0" : "");
            string label = (key != "" ? key + ": " : "") + mt[i].name;
            if (GUILayout.Button((i == selected ? "> " : "") + label)) selected = (byte)i;
            GUI.backgroundColor = old;
            if ((i - 1) % 3 == 2 || i == n - 1) GUILayout.EndHorizontal();
        }

        if (selected >= n) selected = 1;
        var d = mt[selected];
        GUILayout.Space(6);
        GUILayout.Label("Свойства: " + d.name);
        GUI.changed = false;
        d.name = GUILayout.TextField(d.name ?? "");
        d.kind = (MatKind)GUILayout.SelectionGrid((int)d.kind, kindNames, 3);
        Color c = d.color;
        c.r = Slider("Цвет R", c.r, 0f, 1f);
        c.g = Slider("Цвет G", c.g, 0f, 1f);
        c.b = Slider("Цвет B", c.b, 0f, 1f);
        d.color = c;
        d.colorVariation = Slider("Разброс цвета", d.colorVariation, 0f, 1f);
        d.density = Slider("Плотность", d.density, 0f, 12f);
        d.viscosity = Slider("Вязкость", d.viscosity, 0f, 1f);
        d.buoyancy = Slider("Подъём (газ)", d.buoyancy, 0f, 1f);
        d.flowRange = Mathf.RoundToInt(Slider("Растекание", d.flowRange, 1, 8));
        d.lifetime = Slider("Время жизни, с", d.lifetime, 0f, 30f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Затем в:", GUILayout.Width(110));
        d.decayInto = GUILayout.TextField(d.decayInto ?? "");
        GUILayout.EndHorizontal();
        d.size = Slider("Размер вокселя", d.size, 0.2f, 1f);
        d.glow = Slider("Свечение", d.glow, 0f, 3f);
        bool changed = GUI.changed;

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Новый материал"))
        {
            mt.Add(new MatDef
            {
                name = "Material" + mt.Count, kind = MatKind.Powder,
                color = new Color(Rf(), Rf(), Rf()), density = 2f
            });
            selected = (byte)(mt.Count - 1);
            changed = true;
        }
        if (GUILayout.Button("Клонировать"))
        {
            var cp = JsonUtility.FromJson<MatDef>(JsonUtility.ToJson(d));
            cp.name = d.name + "Copy";
            mt.Add(cp);
            selected = (byte)(mt.Count - 1);
            changed = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(8);
        if (GUILayout.Button((showRules ? "v " : "> ") + "Матрица взаимодействий (" + library.rules.Count + ")"))
            showRules = !showRules;

        if (showRules)
        {
            GUILayout.Label("A + B → A' + B'. Пусто = без изменений, Air = исчезает.");
            GUI.changed = false;
            int del = -1;
            for (int ri = 0; ri < library.rules.Count; ri++)
            {
                var r = library.rules[ri];
                GUILayout.BeginHorizontal();
                r.a = GUILayout.TextField(r.a ?? "", GUILayout.Width(62));
                GUILayout.Label("+", GUILayout.Width(10));
                r.b = GUILayout.TextField(r.b ?? "", GUILayout.Width(62));
                GUILayout.Label("→", GUILayout.Width(16));
                r.resultA = GUILayout.TextField(r.resultA ?? "", GUILayout.Width(62));
                GUILayout.Label("+", GUILayout.Width(10));
                r.resultB = GUILayout.TextField(r.resultB ?? "", GUILayout.Width(62));
                if (GUILayout.Button("x", GUILayout.Width(22))) del = ri;
                GUILayout.EndHorizontal();
                r.chance = Slider("   шанс/тик", r.chance, 0f, 1f);
            }
            if (del >= 0) { library.rules.RemoveAt(del); GUI.changed = true; }
            if (GUILayout.Button("+ Добавить правило"))
            {
                library.rules.Add(new RuleDef { a = "Water", b = "Sand", resultA = "", resultB = "", chance = 0.1f });
                GUI.changed = true;
            }
            changed |= GUI.changed;
        }

        if (changed)
        {
            RebuildTables();
            EnsureVisuals();
        }

        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }
}