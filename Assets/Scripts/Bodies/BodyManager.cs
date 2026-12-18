using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Воксельные тела на PhysX.
// Тело - произвольный набор вокселей (у каждого свой материал), создаётся из заготовки или вырезается из мира.
// B - ящик из spawnMaterial, V - ящик из spawnMaterial2, C - вырезать связный кусок твёрдого под курсором,
// N - убрать все тела.
[DefaultExecutionOrder(-100)]
public class BodyManager : MonoBehaviour
{
    [Header("Заготовка")]
    public int spawnSize = 6;
    public string spawnMaterial = "Wood";
    public string spawnMaterial2 = "Stone";
    public float spawnHeight = 3f;

    [Header("Вырезание из мира (C)")]
    public float cutRadius = 6f;
    public int maxCutCells = 4000;

    [Header("Гало коллайдеров")]
    public float haloMargin = 0.75f;
    public int maxHaloBoxes = 2000;
    public int maxHaloCells = 200000;

    [Header("Вытеснение и вода")]
    public bool displaceLiquid = true;
    public bool displacePowder = true;
    public int maxSearchCells = 200;
    public float buoyancyScale = 1f;
    public float waterDrag = 3f;

    [Header("Прочее")]
    public int maxBodies = 64;
    public float killBelowY = -20f;
    public float massScale = 100f;

    class Body
    {
        public GameObject go;
        public Rigidbody rb;
        public float vs;
        public float radius;
        public byte[] gid;
        public Matrix4x4[][] gm;
        public Vector3[] pts;
        public byte[] ptsMat;
        public int[] cellIdx;
        public readonly List<Vector3> bPos = new List<Vector3>();
        public readonly List<float> bForce = new List<float>();
        public float subFrac;
        public int haloSig;
    }

    struct Fluid
    {
        public float f;
        public byte id;
    }

    static readonly int[] DX = { 0, 1, -1, 0, 0, 0 };
    static readonly int[] DY = { 1, 0, 0, 0, 0, -1 };
    static readonly int[] DZ = { 0, 0, 0, 1, -1, 0 };

    WorldController wc;
    VoxelWorld w;
    CellOperations ops;
    MaterialRegistry reg;

    MatKind[] lastKind;
    bool[] collidable;
    bool[] isLiq;
    bool[] isPow;
    bool[] isSol;

    Mesh cube;
    Material[] mats;
    Matrix4x4[] tmp = new Matrix4x4[1000];

    readonly List<Body> bodies = new List<Body>();

    GameObject haloGo;
    readonly List<BoxCollider> halo = new List<BoxCollider>();
    int haloUsed;
    int haloPrev;

    bool[] fillBuf;
    bool[] usedBuf;
    int[] boxBuf;

    readonly HashSet<int> fp = new HashSet<int>();
    readonly List<int> fpList = new List<int>();
    readonly Dictionary<int, Fluid> fluid = new Dictionary<int, Fluid>();
    readonly Queue<int> fluidQ = new Queue<int>();
    readonly List<int> bfsQ = new List<int>();
    readonly HashSet<int> bfsSeen = new HashSet<int>();
    int displacedCells;

    string status = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<BodyManager>() == null)
            new GameObject("BodyManager").AddComponent<BodyManager>();
    }

    bool TryInit()
    {
        if (w != null) return true;
        if (wc == null) wc = FindFirstObjectByType<WorldController>();
        if (wc == null) return false;

        var t = typeof(WorldController);
        var bf = BindingFlags.NonPublic | BindingFlags.Instance;
        var fw = t.GetField("w", bf);
        var fr = t.GetField("reg", bf);
        var fo = t.GetField("ops", bf);
        if (fw == null || fr == null || fo == null)
        {
            Debug.LogError("[BodyManager] В WorldController нет полей w, reg, ops. Менеджер выключен.");
            enabled = false;
            return false;
        }
        var ww = fw.GetValue(wc) as VoxelWorld;
        var rr = fr.GetValue(wc) as MaterialRegistry;
        var oo = fo.GetValue(wc) as CellOperations;
        if (ww == null || rr == null || oo == null || rr.kind == null) return false;

        w = ww;
        reg = rr;
        ops = oo;

        var tmpGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmpGo.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmpGo);

        haloGo = new GameObject("BodyHalo");
        var hrb = haloGo.AddComponent<Rigidbody>();
        hrb.isKinematic = true;
        hrb.useGravity = false;
        return true;
    }

    void RefreshCollidable()
    {
        if (collidable != null && lastKind == reg.kind && collidable.Length == 256) return;
        lastKind = reg.kind;
        collidable = new bool[256];
        isLiq = new bool[256];
        isPow = new bool[256];
        isSol = new bool[256];
        for (int i = 1; i < reg.n && i < 256; i++)
        {
            string k = reg.kind[i].ToString();
            collidable[i] = k == "Solid" || k == "Powder";
            isLiq[i] = k == "Liquid";
            isPow[i] = k == "Powder";
            isSol[i] = k == "Solid";
        }
    }

    Material GetMat(byte id)
    {
        if (mats == null || mats.Length < reg.n) mats = new Material[reg.n];
        var m = mats[id];
        if (m == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            m = new Material(sh);
            m.enableInstancing = true;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.1f);
            mats[id] = m;
        }
        Color c = Color.gray;
        if (wc.library != null && id < wc.library.materials.Count) c = wc.library.materials[id].color;
        c.a = 1f;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        return m;
    }

    byte FindMaterial(string name)
    {
        var mt = wc.library.materials;
        for (int i = 1; i < reg.n && i < mt.Count; i++)
            if (mt[i].name == name) return (byte)i;
        for (int i = 1; i < reg.n; i++)
            if (reg.kind[i].ToString() == "Solid") return (byte)i;
        return 1;
    }

    // Жадное объединение клеток в боксы. Результат в boxBuf: x0,y0,z0,x1,y1,z1 (включительно)
    int Greedy(bool[] fill, int nx, int ny, int nz, int maxBoxes)
    {
        int n = nx * ny * nz;
        if (usedBuf == null || usedBuf.Length < n) usedBuf = new bool[n + n / 2];
        System.Array.Clear(usedBuf, 0, n);
        if (boxBuf == null || boxBuf.Length < maxBoxes * 6) boxBuf = new int[maxBoxes * 6];

        int nb = 0;
        for (int y = 0; y < ny; y++)
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                {
                    int i = (y * nz + z) * nx + x;
                    if (!fill[i] || usedBuf[i]) continue;
                    if (nb >= maxBoxes) return nb;

                    int x1 = x;
                    while (x1 + 1 < nx)
                    {
                        int j = i + (x1 + 1 - x);
                        if (!fill[j] || usedBuf[j]) break;
                        x1++;
                    }

                    int z1 = z;
                    while (z1 + 1 < nz)
                    {
                        bool ok = true;
                        int zz = z1 + 1;
                        for (int xx = x; xx <= x1; xx++)
                        {
                            int j = (y * nz + zz) * nx + xx;
                            if (!fill[j] || usedBuf[j]) { ok = false; break; }
                        }
                        if (!ok) break;
                        z1++;
                    }

                    int y1 = y;
                    while (y1 + 1 < ny)
                    {
                        bool ok = true;
                        int yy = y1 + 1;
                        for (int zz = z; zz <= z1 && ok; zz++)
                            for (int xx = x; xx <= x1; xx++)
                            {
                                int j = (yy * nz + zz) * nx + xx;
                                if (!fill[j] || usedBuf[j]) { ok = false; break; }
                            }
                        if (!ok) break;
                        y1++;
                    }

                    for (int yy = y; yy <= y1; yy++)
                        for (int zz = z; zz <= z1; zz++)
                            for (int xx = x; xx <= x1; xx++)
                                usedBuf[(yy * nz + zz) * nx + xx] = true;

                    int o = nb * 6;
                    boxBuf[o] = x; boxBuf[o + 1] = y; boxBuf[o + 2] = z;
                    boxBuf[o + 3] = x1; boxBuf[o + 4] = y1; boxBuf[o + 5] = z1;
                    nb++;
                }
        return nb;
    }

    // Создать тело из набора вокселей: vox[(y*nz+z)*nx+x] - ID материала (0 - пусто).
    // center - мировая позиция центра габаритов
    Body CreateBody(byte[] vox, int nx, int ny, int nz, Vector3 center)
    {
        float vs = wc.voxelSize;
        int total = nx * ny * nz;

        var fill = new bool[total];
        int count = 0;
        for (int i = 0; i < total; i++)
        {
            if (vox[i] != 0) { fill[i] = true; count++; }
        }
        if (count == 0) return null;

        var b = new Body();
        b.vs = vs;
        b.radius = 0.5f * Mathf.Sqrt(nx * nx + ny * ny + nz * nz) * vs;

        b.go = new GameObject("Body");
        b.go.transform.position = center;
        b.rb = b.go.AddComponent<Rigidbody>();
        b.rb.interpolation = RigidbodyInterpolation.Interpolate;
        b.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        int nb = Greedy(fill, nx, ny, nz, 2048);
        for (int k = 0; k < nb; k++)
        {
            int o = k * 6;
            var bc = b.go.AddComponent<BoxCollider>();
            bc.center = new Vector3(
                ((boxBuf[o] + boxBuf[o + 3] + 1) * 0.5f - nx * 0.5f) * vs,
                ((boxBuf[o + 1] + boxBuf[o + 4] + 1) * 0.5f - ny * 0.5f) * vs,
                ((boxBuf[o + 2] + boxBuf[o + 5] + 1) * 0.5f - nz * 0.5f) * vs);
            bc.size = new Vector3(
                (boxBuf[o + 3] - boxBuf[o] + 1) * vs,
                (boxBuf[o + 4] - boxBuf[o + 1] + 1) * vs,
                (boxBuf[o + 5] - boxBuf[o + 2] + 1) * vs);
        }

        b.pts = new Vector3[count];
        b.ptsMat = new byte[count];
        b.cellIdx = new int[count];

        var lists = new Dictionary<byte, List<Matrix4x4>>();
        float vol = vs * vs * vs;
        float msum = 0f;
        Vector3 com = Vector3.zero;
        int pi = 0;
        for (int y = 0; y < ny; y++)
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                {
                    int i = (y * nz + z) * nx + x;
                    byte id = vox[i];
                    if (id == 0) continue;

                    var lp = new Vector3((x + 0.5f - nx * 0.5f) * vs,
                                         (y + 0.5f - ny * 0.5f) * vs,
                                         (z + 0.5f - nz * 0.5f) * vs);
                    b.pts[pi] = lp;
                    b.ptsMat[pi] = id;
                    pi++;

                    float mm = Mathf.Max(reg.dens[id], 0.1f) * vol * massScale;
                    msum += mm;
                    com += lp * mm;

                    bool exposed =
                        x == 0 || y == 0 || z == 0 || x == nx - 1 || y == ny - 1 || z == nz - 1 ||
                        vox[i - 1] == 0 || vox[i + 1] == 0 ||
                        vox[i - nx] == 0 || vox[i + nx] == 0 ||
                        vox[i - nx * nz] == 0 || vox[i + nx * nz] == 0;
                    if (!exposed) continue;

                    List<Matrix4x4> l;
                    if (!lists.TryGetValue(id, out l)) { l = new List<Matrix4x4>(); lists[id] = l; }
                    l.Add(Matrix4x4.TRS(lp, Quaternion.identity, Vector3.one * vs));
                }

        b.gid = new byte[lists.Count];
        b.gm = new Matrix4x4[lists.Count][];
        int gi = 0;
        foreach (var kv in lists)
        {
            b.gid[gi] = kv.Key;
            b.gm[gi] = kv.Value.ToArray();
            gi++;
        }

        b.rb.mass = Mathf.Max(0.2f, msum);
        b.rb.automaticCenterOfMass = false;
        b.rb.centerOfMass = com / Mathf.Max(msum, 1e-6f);

        bodies.Add(b);
        return b;
    }

    // Ящик из одного материала
    void SpawnBox(Vector3 pos, int s, byte m)
    {
        var vox = new byte[s * s * s];
        for (int i = 0; i < vox.Length; i++) vox[i] = m;
        CreateBody(vox, s, s, s, pos);
    }

    // Вырезать из мира связный кусок твёрдого вокруг клетки (x, y, z) и сделать из него тело
    void Cut(int sx0, int sy0, int sz0)
    {
        int start = w.Idx(sx0, sy0, sz0);
        if (!isSol[w.g[start]])
        {
            status = "C: под курсором не твёрдое вещество";
            return;
        }

        float r2 = cutRadius * cutRadius;
        bfsQ.Clear();
        bfsSeen.Clear();
        bfsQ.Add(start);
        bfsSeen.Add(start);
        int head = 0;
        while (head < bfsQ.Count && bfsQ.Count < maxCutCells)
        {
            int i = bfsQ[head++];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 0; d < 6; d++)
            {
                int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                if (!w.In(nx, ny, nz)) continue;
                int ddx = nx - sx0, ddy = ny - sy0, ddz = nz - sz0;
                if (ddx * ddx + ddy * ddy + ddz * ddz > r2) continue;
                int j = w.Idx(nx, ny, nz);
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
                if (!isSol[w.g[j]]) continue;
                if (!bfsSeen.Add(j)) continue;
                bfsQ.Add(j);
                if (bfsQ.Count >= maxCutCells) break;
            }
        }

        int minx = int.MaxValue, miny = int.MaxValue, minz = int.MaxValue;
        int maxx = int.MinValue, maxy = int.MinValue, maxz = int.MinValue;
        for (int q = 0; q < bfsQ.Count; q++)
        {
            int x, y, z;
            w.Coords(bfsQ[q], out x, out y, out z);
            if (x < minx) minx = x; if (x > maxx) maxx = x;
            if (y < miny) miny = y; if (y > maxy) maxy = y;
            if (z < minz) minz = z; if (z > maxz) maxz = z;
        }
        int bx = maxx - minx + 1, by = maxy - miny + 1, bz = maxz - minz + 1;
        var vox = new byte[bx * by * bz];
        for (int q = 0; q < bfsQ.Count; q++)
        {
            int i = bfsQ[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            vox[((y - miny) * bz + (z - minz)) * bx + (x - minx)] = w.g[i];
        }

        float vs = wc.voxelSize;
        Vector3 center = new Vector3((minx + maxx + 1) * 0.5f * vs,
                                     (miny + maxy + 1) * 0.5f * vs,
                                     (minz + maxz + 1) * 0.5f * vs);

        var body = CreateBody(vox, bx, by, bz, center);
        if (body == null) return;

        for (int q = 0; q < bfsQ.Count; q++)
        {
            int i = bfsQ[q];
            w.g[i] = 0;
            w.mass[i] = 0f;
            w.MarkDirty(i);
        }
        status = "C: вырезано клеток: " + bfsQ.Count;
    }

    void ClearBodies()
    {
        foreach (var b in bodies) if (b.go != null) Destroy(b.go);
        bodies.Clear();
    }

    bool RayGrid(Ray ray, out Vector3 hit)
    {
        float vs = wc.voxelSize;
        float step = vs * 0.5f;
        for (float t = 0f; t < 300f; t += step)
        {
            Vector3 p = ray.origin + ray.direction * t;
            int x = Mathf.FloorToInt(p.x / vs);
            int y = Mathf.FloorToInt(p.y / vs);
            int z = Mathf.FloorToInt(p.z / vs);
            if (!w.In(x, y, z)) continue;
            byte id = w.g[w.Idx(x, y, z)];
            if (collidable[id] || isLiq[id]) { hit = p; return true; }
        }
        hit = Vector3.zero;
        return false;
    }

    void HandleInput()
    {
        if (GUIUtility.keyboardControl != 0) return;
        bool keyB = false, keyV = false, keyC = false, clearKey = false;
        Vector2 mpos = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) return;
        keyB = kb.bKey.wasPressedThisFrame;
        keyV = kb.vKey.wasPressedThisFrame;
        keyC = kb.cKey.wasPressedThisFrame;
        clearKey = kb.nKey.wasPressedThisFrame;
        mpos = ms.position.ReadValue();
#else
        keyB = Input.GetKeyDown(KeyCode.B);
        keyV = Input.GetKeyDown(KeyCode.V);
        keyC = Input.GetKeyDown(KeyCode.C);
        clearKey = Input.GetKeyDown(KeyCode.N);
        mpos = Input.mousePosition;
#endif
        if (clearKey) ClearBodies();
        if (!(keyB || keyV || keyC)) return;
        if (bodies.Count >= maxBodies) return;

        Camera cam = Camera.main;
        if (cam == null && Camera.allCamerasCount > 0) cam = Camera.allCameras[0];
        if (cam == null) return;
        Vector3 hit;
        if (!RayGrid(cam.ScreenPointToRay(mpos), out hit)) return;

        if (keyC)
        {
            float vs = wc.voxelSize;
            Cut(Mathf.FloorToInt(hit.x / vs), Mathf.FloorToInt(hit.y / vs), Mathf.FloorToInt(hit.z / vs));
        }
        else
        {
            int s = Mathf.Max(2, spawnSize);
            SpawnBox(hit + Vector3.up * spawnHeight, s, FindMaterial(keyB ? spawnMaterial : spawnMaterial2));
        }
    }

    // ---- След тел в сетке, вода вокруг, выталкивающая сила, вытеснение ----

    void CollectFootprint()
    {
        fp.Clear();
        fpList.Clear();
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            var t = b.go.transform;
            float vs = b.vs;
            for (int k = 0; k < b.pts.Length; k++)
            {
                Vector3 p = t.TransformPoint(b.pts[k]);
                int x = Mathf.FloorToInt(p.x / vs);
                int y = Mathf.FloorToInt(p.y / vs);
                int z = Mathf.FloorToInt(p.z / vs);
                if (!w.In(x, y, z)) { b.cellIdx[k] = -1; continue; }
                int i = w.Idx(x, y, z);
                if (!w.chunkLoaded[i >> VoxelWorld.ChunkShift]) { b.cellIdx[k] = -1; continue; }
                b.cellIdx[k] = i;
                if (fp.Add(i)) fpList.Add(i);
            }
        }
    }

    void ComputeFluid()
    {
        fluid.Clear();
        fluidQ.Clear();
        for (int q = 0; q < fpList.Count; q++)
        {
            int i = fpList[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            float f = 0f;
            byte id = 0;
            byte gi = w.g[i];
            if (isLiq[gi]) { f = Mathf.Min(1f, w.mass[i]); id = gi; }
            for (int d = 1; d <= 4; d++)
            {
                int nx = x + DX[d], nz = z + DZ[d];
                if (!w.In(nx, y, nz)) continue;
                int j = w.Idx(nx, y, nz);
                if (fp.Contains(j)) continue;
                byte gj = w.g[j];
                if (isLiq[gj])
                {
                    float fj = Mathf.Min(1f, w.mass[j]);
                    if (fj > f) { f = fj; id = gj; }
                }
            }
            if (f > 0.001f)
            {
                fluid[i] = new Fluid { f = f, id = id };
                fluidQ.Enqueue(i);
            }
        }

        while (fluidQ.Count > 0)
        {
            int i = fluidQ.Dequeue();
            Fluid fi = fluid[i];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 1; d <= 4; d++)
            {
                int nx = x + DX[d], nz = z + DZ[d];
                if (!w.In(nx, y, nz)) continue;
                int j = w.Idx(nx, y, nz);
                if (!fp.Contains(j)) continue;
                Fluid fj;
                if (fluid.TryGetValue(j, out fj) && fj.f >= fi.f) continue;
                fluid[j] = fi;
                fluidQ.Enqueue(j);
            }
        }
    }

    void ComputeBuoyancy()
    {
        float g = Mathf.Abs(Physics.gravity.y);
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            b.bPos.Clear();
            b.bForce.Clear();
            float sub = 0f;
            float vol = b.vs * b.vs * b.vs;
            for (int k = 0; k < b.pts.Length; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                Fluid fl;
                if (!fluid.TryGetValue(i, out fl)) continue;
                float dens = Mathf.Max(reg.dens[fl.id], 0.1f);
                b.bPos.Add(b.pts[k]);
                b.bForce.Add(dens * vol * massScale * g * fl.f * buoyancyScale);
                sub += fl.f;
            }
            b.subFrac = b.pts.Length > 0 ? sub / b.pts.Length : 0f;
        }
    }

    void AddLiquid(int j, byte id, float a)
    {
        if (w.g[j] == 0) { w.g[j] = id; w.mass[j] = a; }
        else w.mass[j] += a;
        ops.chunkLiquid[j >> VoxelWorld.ChunkShift] = true;
        w.MarkDirty(j);
    }

    void DisplaceLiquid(int src, byte id)
    {
        float amt = w.mass[src];
        if (amt <= 0f) { w.g[src] = 0; w.mass[src] = 0f; w.MarkDirty(src); return; }

        bfsQ.Clear();
        bfsSeen.Clear();
        bfsQ.Add(src);
        bfsSeen.Add(src);
        int head = 0;
        int firstExit = -1;
        float left = amt;

        while (head < bfsQ.Count && bfsQ.Count < maxSearchCells && left > 1e-5f)
        {
            int i = bfsQ[head++];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 0; d < 6; d++)
            {
                int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                if (!w.In(nx, ny, nz)) continue;
                int j = w.Idx(nx, ny, nz);
                if (!bfsSeen.Add(j)) continue;
                if (fp.Contains(j)) { bfsQ.Add(j); continue; }
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;

                byte gj = w.g[j];
                float cap;
                if (gj == 0) cap = 1f;
                else if (gj == id) cap = 1f - w.mass[j];
                else continue;

                if (firstExit < 0) firstExit = j;
                if (cap <= 1e-4f) continue;

                float put = Mathf.Min(left, cap);
                AddLiquid(j, id, put);
                left -= put;
                if (left <= 1e-5f) break;
            }
        }

        if (left > 1e-5f && firstExit >= 0)
        {
            AddLiquid(firstExit, id, left);
            left = 0f;
        }

        float moved = amt - left;
        if (moved > 0f)
        {
            w.mass[src] -= moved;
            if (w.mass[src] <= 1e-5f) { w.g[src] = 0; w.mass[src] = 0f; }
            w.MarkDirty(src);
            displacedCells++;
        }
    }

    void DisplacePowder(int src, byte id)
    {
        bfsQ.Clear();
        bfsSeen.Clear();
        bfsQ.Add(src);
        bfsSeen.Add(src);
        int head = 0;

        while (head < bfsQ.Count && bfsQ.Count < maxSearchCells)
        {
            int i = bfsQ[head++];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 0; d < 6; d++)
            {
                int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                if (!w.In(nx, ny, nz)) continue;
                int j = w.Idx(nx, ny, nz);
                if (!bfsSeen.Add(j)) continue;
                if (fp.Contains(j)) { bfsQ.Add(j); continue; }
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
                if (w.g[j] != 0) continue;

                w.g[j] = id;
                w.mass[j] = 0f;
                w.g[src] = 0;
                w.mass[src] = 0f;
                w.MarkDirty(j);
                w.MarkDirty(src);
                displacedCells++;
                return;
            }
        }
    }

    void DisplaceAll()
    {
        displacedCells = 0;
        for (int q = 0; q < fpList.Count; q++)
        {
            int i = fpList[q];
            byte id = w.g[i];
            if (id == 0) continue;
            if (displaceLiquid && isLiq[id]) DisplaceLiquid(i, id);
            else if (displacePowder && isPow[id]) DisplacePowder(i, id);
        }
    }

    // ---- Гало коллайдеров ----

    void BuildHalo()
    {
        haloUsed = 0;
        float vs = wc.voxelSize;

        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            Vector3 c = b.go.transform.position;
            float spd = b.rb.linearVelocity.magnitude;
            float m = b.radius + haloMargin + spd * 0.1f;

            int x0 = Mathf.Max(0, Mathf.FloorToInt((c.x - m) / vs));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((c.y - m) / vs));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((c.z - m) / vs));
            int x1 = Mathf.Min(w.sx - 1, Mathf.FloorToInt((c.x + m) / vs));
            int y1 = Mathf.Min(w.sy - 1, Mathf.FloorToInt((c.y + m) / vs));
            int z1 = Mathf.Min(w.sz - 1, Mathf.FloorToInt((c.z + m) / vs));
            int nx = x1 - x0 + 1, ny = y1 - y0 + 1, nz = z1 - z0 + 1;
            if (nx <= 0 || ny <= 0 || nz <= 0) continue;
            int total = nx * ny * nz;
            if (total > maxHaloCells) continue;

            if (fillBuf == null || fillBuf.Length < total) fillBuf = new bool[total + total / 2];
            var g = w.g;
            bool any = false;
            for (int y = 0; y < ny; y++)
                for (int z = 0; z < nz; z++)
                    for (int x = 0; x < nx; x++)
                    {
                        bool f = collidable[g[w.Idx(x0 + x, y0 + y, z0 + z)]];
                        fillBuf[(y * nz + z) * nx + x] = f;
                        if (f) any = true;
                    }

            int nb = 0;
            int room = maxHaloBoxes - haloUsed;
            if (any && room > 0) nb = Greedy(fillBuf, nx, ny, nz, room);

            int sig = nb;
            for (int q = 0; q < nb * 6; q++) sig = unchecked(sig * 31 + boxBuf[q]);
            if (sig != b.haloSig)
            {
                b.haloSig = sig;
                if (b.rb.IsSleeping()) b.rb.WakeUp();
            }

            for (int k = 0; k < nb; k++)
            {
                int o = k * 6;
                BoxCollider col;
                if (haloUsed < halo.Count) col = halo[haloUsed];
                else { col = haloGo.AddComponent<BoxCollider>(); halo.Add(col); }
                col.enabled = true;
                col.center = new Vector3(
                    (x0 + (boxBuf[o] + boxBuf[o + 3] + 1) * 0.5f) * vs,
                    (y0 + (boxBuf[o + 1] + boxBuf[o + 4] + 1) * 0.5f) * vs,
                    (z0 + (boxBuf[o + 2] + boxBuf[o + 5] + 1) * 0.5f) * vs);
                col.size = new Vector3(
                    (boxBuf[o + 3] - boxBuf[o] + 1) * vs,
                    (boxBuf[o + 4] - boxBuf[o + 1] + 1) * vs,
                    (boxBuf[o + 5] - boxBuf[o + 2] + 1) * vs);
                haloUsed++;
            }
        }

        for (int k = haloUsed; k < haloPrev && k < halo.Count; k++) halo[k].enabled = false;
        haloPrev = haloUsed;
    }

    void RenderBodies()
    {
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            Matrix4x4 l2w = b.go.transform.localToWorldMatrix;
            for (int gi = 0; gi < b.gid.Length; gi++)
            {
                var src = b.gm[gi];
                var rp = new RenderParams(GetMat(b.gid[gi]));
                rp.shadowCastingMode = wc.shadows ? UnityEngine.Rendering.ShadowCastingMode.On
                                                  : UnityEngine.Rendering.ShadowCastingMode.Off;
                rp.receiveShadows = wc.shadows;
                int off = 0;
                while (off < src.Length)
                {
                    int take = Mathf.Min(tmp.Length, src.Length - off);
                    for (int i = 0; i < take; i++) tmp[i] = l2w * src[off + i];
                    Graphics.RenderMeshInstanced(rp, cube, 0, tmp, take);
                    off += take;
                }
            }
        }
    }

    void FixedUpdate()
    {
        foreach (var b in bodies)
        {
            if (b.go == null || b.bPos.Count == 0) continue;
            var t = b.go.transform;
            for (int k = 0; k < b.bPos.Count; k++)
                b.rb.AddForceAtPosition(Vector3.up * b.bForce[k], t.TransformPoint(b.bPos[k]), ForceMode.Force);
            float d = Mathf.Max(0f, 1f - waterDrag * b.subFrac * Time.fixedDeltaTime);
            b.rb.linearVelocity *= d;
            b.rb.angularVelocity *= d;
        }
    }

    void Update()
    {
        if (!TryInit()) return;

        // Мир трогаем только когда фоновый тик закончен
        wc.JoinSimulation();
        RefreshCollidable();

        HandleInput();

        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            var b = bodies[i];
            if (b.go == null || b.go.transform.position.y < killBelowY)
            {
                if (b.go != null) Destroy(b.go);
                bodies.RemoveAt(i);
            }
        }

        CollectFootprint();
        ComputeFluid();
        ComputeBuoyancy();
        DisplaceAll();

        BuildHalo();
        RenderBodies();
    }

    void OnGUI()
    {
        if (w == null) return;
        GUI.Label(new Rect(10, Screen.height - 28, 1200, 24),
            "B - дерево, V - камень, C - вырезать кусок, N - убрать | тел: " + bodies.Count
            + " | гало: " + haloUsed + " | вытеснено: " + displacedCells + " | " + status);
    }

    void OnDestroy()
    {
        ClearBodies();
        if (mats != null) foreach (var m in mats) if (m != null) Destroy(m);
        if (haloGo != null) Destroy(haloGo);
    }
}