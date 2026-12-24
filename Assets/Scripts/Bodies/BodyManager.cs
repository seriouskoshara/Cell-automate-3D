using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Воксельные тела на PhysX по схеме Noita.
// На время тика воксели тел записываются в мировую сетку как обычные клетки (внутри фонового потока),
// после тика снимаются. Твёрдые превращения остаются на теле, а пепел и жидкость
// отделяются. При потере вокселя тело пересчитывается по связности.
// B - ящик из spawnMaterial, V - ящик из spawnMaterial2, C - вырезать связный кусок твёрдого под курсором,
// N - убрать все тела.
// Вытеснение сыпучего - BodyDisplace.cs, вода и плавучесть - BodyWater.cs (тот же класс);
// жидкость вытесняет сама симуляция (CellOperations).
[DefaultExecutionOrder(-100)]
public partial class BodyManager : MonoBehaviour
{
    [Header("Заготовка")]
    public int spawnSize = 6;
    public string spawnMaterial = "Wood";
    public string spawnMaterial2 = "Stone";
    public float spawnHeight = 3f;

    [Header("Вырезание из мира (C)")]
    public float cutRadius = 6f;
    public int maxCutCells = 4000;

    [Header("Раскол")]
    [Tooltip("Обломки мельче этого числа вокселей исчезают")]
    public int minPieceCells = 3;

    [Header("Гало коллайдеров")]
    public float haloMargin = 0.75f;
    [Tooltip("Лимит запаса свободных коллайдеров. Активные столкновения не обрезаются.")]
    [Min(0)] public int maxHaloBoxes = 2000;
    [Tooltip("Сыпучее (песок) попадает в гало как твёрдая стена. Выключено: тела не отскакивают от песка и вытесняют его")]
    public bool sandCollides = false;

    [Header("Прочее")]
    public int maxBodies = 64;
    public float killBelowY = -20f;
    public float massScale = 100f;

    class Body
    {
        public GameObject go;
        public Rigidbody rb;
        public WorldHinge hinge;
        public FurnitureDoorVisual furnitureVisual;
        public float vs;
        public float radius;
        public VoxelRenderer.BodyVoxel[] surface;

        // Воксели тела: сетка nx*ny*nz (ID материала, 0 - пусто) и масса воды у клеток, которые её несут
        public byte[] vox;
        public byte[] cellState;
        public bool materialsDirty;
        public float[] vm;
        public int nx, ny, nz;
        // Начало в исходной сетке для неизменного рисунка после отделения и раскола.
        public Vector3Int shadeOrigin;
        public List<AttachedLeaf> crown;

        // Только заполненные воксели
        public Vector3[] pts;
        public byte[] ptsMat;
        public int[] ptsVox;
        public int[] cellIdx;
        public int[] last;

        // Вода у тела (заполняет ComputeBuoyancy в BodyWater.cs): высота воды в мировых координатах
        // (-бесконечность - воды нет, +бесконечность - тело целиком под водой), плотность жидкости, погружённая доля
        public float waterY = float.NegativeInfinity;
        public float fluidDens;
        public float subFrac;

    }

    struct Stamp
    {
        public int cell;
        public byte mat;
        public float mass;
        public Body body;
        public int k;
        public int vi;
        public byte state;   // 0 - не штамповался, 1 - в сетке, 2 - клетка изменилась (воксель потерян)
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

    readonly List<Body> bodies = new List<Body>();

    GameObject haloGo;
    int haloUsed;
    bool[] usedBuf;
    int[] boxBuf;

    // След тел в сетке (заполняется CollectFootprint, используется вытеснением и водой)
    readonly HashSet<int> fp = new HashSet<int>();
    readonly List<int> fpList = new List<int>();
    readonly List<int> bfsQ = new List<int>();
    readonly HashSet<int> bfsSeen = new HashSet<int>();

    // Штампы вокселей на время тика
    Stamp[] st = new Stamp[4096];
    int stCount;
    int stampedNow;
    int lostTotal;
    readonly HashSet<Body> lostBodies = new HashSet<Body>();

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

        haloGo = new GameObject("BodyHalo");
        var hrb = haloGo.AddComponent<Rigidbody>();
        hrb.isKinematic = true;
        hrb.useGravity = false;

        wc.simBeforeSteps = StampAll;
        wc.simAfterSteps = UnstampAll;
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
            collidable[i] = reg.Walkable(i);
            isLiq[i] = k == "Liquid";
            isPow[i] = k == "Powder";
            isSol[i] = k == "Solid";
        }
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
    int Greedy(bool[] fill, int nx, int ny, int nz)
    {
        int n = nx * ny * nz;
        if (usedBuf == null || usedBuf.Length < n) usedBuf = new bool[n + n / 2];
        System.Array.Clear(usedBuf, 0, n);
        boxBuf ??= new int[6 * 64];

        int nb = 0;
        for (int y = 0; y < ny; y++)
            for (int z = 0; z < nz; z++)
                for (int x = 0; x < nx; x++)
                {
                    int i = (y * nz + z) * nx + x;
                    if (!fill[i] || usedBuf[i]) continue;
                    if (nb * 6 == boxBuf.Length) System.Array.Resize(ref boxBuf, boxBuf.Length * 2);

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

    // Создать тело из набора вокселей: vox[(y*nz+z)*nx+x] - ID материала (0 - пусто), vm - масса воды у клеток.
    // pos, rot - положение и поворот центра габаритов; vel, ang - линейная и угловая скорость
    Body CreateBody(byte[] vox, float[] vm, int nx, int ny, int nz,
                    Vector3 pos, Quaternion rot, Vector3 vel, Vector3 ang, byte[] cellState = null,
                    Vector3Int shadeOrigin = default)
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
        b.shadeOrigin = shadeOrigin;
        b.vox = vox;
        b.cellState = cellState ?? new byte[total];
        b.vm = vm;
        b.nx = nx; b.ny = ny; b.nz = nz;
        b.radius = 0.5f * Mathf.Sqrt(nx * nx + ny * ny + nz * nz) * vs;

        b.go = new GameObject("Body");
        b.go.transform.SetPositionAndRotation(pos, rot);
        b.rb = b.go.AddComponent<Rigidbody>();
        b.rb.interpolation = RigidbodyInterpolation.Interpolate;
        b.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        int nb = Greedy(fill, nx, ny, nz);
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
        b.ptsVox = new int[count];
        b.cellIdx = new int[count];
        b.last = new int[count];
        for (int i = 0; i < count; i++) b.last[i] = -1;

        RefreshBodyMaterials(b);
        b.rb.linearVelocity = vel;
        b.rb.angularVelocity = ang;
        bodies.Add(b);
        return b;
    }

    // При поджоге геометрия и индексы точек сохраняются, меняются цвет и плотность.
    void RefreshBodyMaterials(Body b)
    {
        if (b.materialsDirty && b.furnitureVisual != null)
        {
            Destroy(b.furnitureVisual.gameObject);
            b.furnitureVisual = null;
        }
        int nx = b.nx, ny = b.ny, nz = b.nz;
        float vs = b.vs;
        var vox = b.vox;
        var surface = new List<VoxelRenderer.BodyVoxel>();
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
                    b.ptsVox[pi] = i;
                    pi++;

                    float mm = Mathf.Max(reg.dens[id], 0.1f) * vol * massScale;
                    msum += mm;
                    com += lp * mm;

                    bool exposed =
                        x == 0 || y == 0 || z == 0 || x == nx - 1 || y == ny - 1 || z == nz - 1 ||
                        Open(i - 1) || Open(i + 1) || Open(i - nx) || Open(i + nx) ||
                        Open(i - nx * nz) || Open(i + nx * nz);
                    if (!exposed) continue;

                    surface.Add(new VoxelRenderer.BodyVoxel
                    {
                        center = lp, material = id, index = i,
                        noise = VoxelRenderer.Hash(b.shadeOrigin.x + x, b.shadeOrigin.y + y, b.shadeOrigin.z + z)
                    });
                }

        bool Open(int index) => vox[index] == 0 || wc.Voxels.OpenVisual(vox[index]);
        b.surface = surface.ToArray();
        b.rb.mass = Mathf.Max(0.2f, msum);
        b.rb.automaticCenterOfMass = false;
        b.rb.centerOfMass = com / Mathf.Max(msum, 1e-6f);
        b.materialsDirty = false;
    }

    // Ящик из одного материала
    void SpawnBox(Vector3 pos, int s, byte m)
    {
        var vox = new byte[s * s * s];
        for (int i = 0; i < vox.Length; i++) vox[i] = m;
        CreateBody(vox, new float[vox.Length], s, s, s, pos, Quaternion.identity, Vector3.zero, Vector3.zero);
    }

    // Вырезать клетки cells (индексы сетки) из мира и сделать из них тело. false - не вышло, мир не тронут
    bool Detach(List<int> cells)
    {
        if (cells.Count == 0 || bodies.Count >= maxBodies) return false;

        int minx = int.MaxValue, miny = int.MaxValue, minz = int.MaxValue;
        int maxx = int.MinValue, maxy = int.MinValue, maxz = int.MinValue;
        for (int q = 0; q < cells.Count; q++)
        {
            int x, y, z;
            w.Coords(cells[q], out x, out y, out z);
            if (x < minx) minx = x; if (x > maxx) maxx = x;
            if (y < miny) miny = y; if (y > maxy) maxy = y;
            if (z < minz) minz = z; if (z > maxz) maxz = z;
        }
        int bx = maxx - minx + 1, by = maxy - miny + 1, bz = maxz - minz + 1;
        var vox = new byte[bx * by * bz];
        var vm = new float[bx * by * bz];
        var states = new byte[vox.Length];
        for (int q = 0; q < cells.Count; q++)
        {
            int i = cells[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            int vi = ((y - miny) * bz + (z - minz)) * bx + (x - minx);
            vox[vi] = w.g[i];
            vm[vi] = w.mass[i];
            states[vi] = w.state[i];
        }

        float vs = wc.voxelSize;
        Vector3 center = new Vector3((minx + maxx + 1) * 0.5f * vs,
                                     (miny + maxy + 1) * 0.5f * vs,
                                     (minz + maxz + 1) * 0.5f * vs);

        var body = CreateBody(vox, vm, bx, by, bz, center, Quaternion.identity, Vector3.zero, Vector3.zero, states,
                              new Vector3Int(minx, miny, minz));
        if (body == null) return false;
        AttachCrown(body, cells);

        for (int q = 0; q < cells.Count; q++)
        {
            int i = cells[q];
            w.g[i] = 0;
            w.mass[i] = 0f;
            w.state[i] = 0;
            w.MarkDirty(i);
            SupportEvents.Lost(i);   // соседи вырезанного куска проверяются на опору
        }
        return true;
    }

    // Вырезать из мира связный кусок твёрдого вокруг клетки (sx0, sy0, sz0)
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

        int n = bfsQ.Count;
        if (Detach(bfsQ)) status = "C: вырезано клеток: " + n;
    }

    // ---- Раскол: пересчёт связных частей тела после потери вокселей ----

    void Reshape(Body b)
    {
        int nx = b.nx, ny = b.ny, nz = b.nz;
        int total = nx * ny * nz;
        float vs = b.vs;
        var tr = b.go.transform;
        int firstPiece = bodies.Count;
        var seen = new bool[total];
        var q = new List<int>();

        for (int s = 0; s < total; s++)
        {
            if (b.vox[s] == 0 || seen[s]) continue;

            q.Clear();
            q.Add(s);
            seen[s] = true;
            int head = 0;
            while (head < q.Count)
            {
                int i = q[head++];
                int x = i % nx;
                int t = i / nx;
                int z = t % nz;
                int y = t / nz;
                for (int d = 0; d < 6; d++)
                {
                    int xx = x + (d == 1 ? 1 : (d == 2 ? -1 : 0));
                    int yy = y + (d == 0 ? 1 : (d == 5 ? -1 : 0));
                    int zz = z + (d == 3 ? 1 : (d == 4 ? -1 : 0));
                    if (xx < 0 || yy < 0 || zz < 0 || xx >= nx || yy >= ny || zz >= nz) continue;
                    int j = (yy * nz + zz) * nx + xx;
                    if (b.vox[j] == 0 || seen[j]) continue;
                    seen[j] = true;
                    q.Add(j);
                }
            }

            if (q.Count < minPieceCells) continue;

            int mnx = int.MaxValue, mny = int.MaxValue, mnz = int.MaxValue;
            int mxx = int.MinValue, mxy = int.MinValue, mxz = int.MinValue;
            for (int k = 0; k < q.Count; k++)
            {
                int i = q[k];
                int x = i % nx;
                int t = i / nx;
                int z = t % nz;
                int y = t / nz;
                if (x < mnx) mnx = x; if (x > mxx) mxx = x;
                if (y < mny) mny = y; if (y > mxy) mxy = y;
                if (z < mnz) mnz = z; if (z > mxz) mxz = z;
            }
            int bx = mxx - mnx + 1, by = mxy - mny + 1, bz = mxz - mnz + 1;
            var sub = new byte[bx * by * bz];
            var subm = new float[bx * by * bz];
            var subState = new byte[sub.Length];
            for (int k = 0; k < q.Count; k++)
            {
                int i = q[k];
                int x = i % nx;
                int t = i / nx;
                int z = t % nz;
                int y = t / nz;
                int si = ((y - mny) * bz + (z - mnz)) * bx + (x - mnx);
                sub[si] = b.vox[i];
                subm[si] = b.vm[i];
                subState[si] = b.cellState[i];
            }

            Vector3 localCenter = new Vector3(
                ((mnx + mxx + 1) * 0.5f - nx * 0.5f) * vs,
                ((mny + mxy + 1) * 0.5f - ny * 0.5f) * vs,
                ((mnz + mxz + 1) * 0.5f - nz * 0.5f) * vs);
            Vector3 worldCenter = tr.TransformPoint(localCenter);
            var piece = CreateBody(sub, subm, bx, by, bz, worldCenter, tr.rotation,
                       b.rb.GetPointVelocity(worldCenter), b.rb.angularVelocity, subState,
                       b.shadeOrigin + new Vector3Int(mnx, mny, mnz));
            if (piece != null && b.hinge != null)
            {
                int oldIndex = b.hinge.voxel;
                int ot = oldIndex / nx;
                int ox = oldIndex % nx, oz = ot % nz, oy = ot / nz;
                if (ox >= mnx && ox <= mxx && oy >= mny && oy <= mxy && oz >= mnz && oz <= mxz)
                {
                    int newIndex = ((oy - mny) * bz + oz - mnz) * bx + ox - mnx;
                    if (sub[newIndex] != 0) TransferHinge(b, piece, newIndex);
                }
            }
        }

        SplitCrown(b, firstPiece);
        Destroy(b.go);
        b.go = null;
        bodies.Remove(b);
    }

    // Воксели, потерянные за прошедший тик, удаляются из тел; затронутые тела пересчитываются
    void ProcessLost()
    {
        if (stCount == 0) return;
        lostBodies.Clear();
        for (int e = 0; e < stCount; e++)
        {
            if (st[e].state != 2) continue;
            var b = st[e].body;
            if (b == null || b.go == null || b.vox == null) continue;
            int vi = st[e].vi;
            if (b.vox[vi] == 0) continue;
            b.vox[vi] = 0;
            b.vm[vi] = 0f;
            lostBodies.Add(b);
            lostTotal++;
        }
        stCount = 0;
        foreach (var b in lostBodies)
            if (b.go != null) Reshape(b);
        lostBodies.Clear();
    }

    // ---- Штамповка вокселей в сетку на время тика (вызывается из WorldController в потоке тика) ----

    void StampAll()
    {
        int cnt = 0;
        int budget = evictPerTick;
        for (int e = 0; e < stCount; e++)
        {
            int i = st[e].cell;
            var b = st[e].body;
            int k = st[e].k;
            int old = b.last[k];

            // Жидкость в клетке вытесняет сама симуляция (не больше evictPerTick клеток за тик)
            byte gi = i >= 0 ? w.g[i] : (byte)0;
            if (i >= 0 && gi != 0 && budget > 0 && isLiq[gi])
            {
                ops.EvictLiquid(i, -1, i >> VoxelWorld.ChunkShift, fp);
                budget--;
                gi = w.g[i];
            }

            if (i >= 0 && gi == 0)
            {
                if (old != i)
                {
                    if (old >= 0) w.MarkDirty(old);
                    w.MarkDirty(i);
                }
                // Между BuildStamps и запуском тика мог попасть снаряд.
                st[e].mat = b.vox[st[e].vi];
                w.g[i] = st[e].mat;
                w.materials.Add(i, st[e].mat);
                w.mass[i] = st[e].mass;
                w.state[i] = b.cellState[st[e].vi];
                st[e].state = 1;
                b.last[k] = i;
                cnt++;
            }
            else
            {
                st[e].state = 0;
                if (old >= 0 && old != i) w.MarkDirty(old);
                b.last[k] = -1;
            }
        }
        stampedNow = cnt;
    }

    void UnstampAll()
    {
        for (int e = 0; e < stCount; e++)
        {
            if (st[e].state != 1) continue;
            int i = st[e].cell;
            if (w.g[i] == st[e].mat || (isSol[st[e].mat] && isSol[w.g[i]]))
            {
                if (w.g[i] != st[e].mat)
                    SetSolidMaterial(st[e].body, st[e].k, w.g[i]);
                st[e].body.cellState[st[e].vi] = w.state[i];
                st[e].body.vm[st[e].vi] = w.mass[i];
                w.state[i] = 0;
                w.g[i] = 0;
                w.mass[i] = 0f;
            }
            else
            {
                st[e].state = 2;
            }
        }
    }

    // Список штампов на этот кадр (главный поток, после вытеснения)
    void BuildStamps()
    {
        stCount = 0;
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            int n = b.pts.Length;
            if (stCount + n > st.Length) System.Array.Resize(ref st, Mathf.Max(st.Length * 2, stCount + n));
            for (int k = 0; k < n; k++)
            {
                int vi = b.ptsVox[k];
                st[stCount] = new Stamp
                {
                    cell = b.cellIdx[k],
                    mat = b.ptsMat[k],
                    mass = b.vm[vi],
                    body = b,
                    k = k,
                    vi = vi,
                    state = 0
                };
                stCount++;
            }
        }
    }

    void ClearBodies()
    {
        ClearDistant();
        foreach (var b in bodies) if (b.go != null) Destroy(b.go);
        bodies.Clear();
        stCount = 0;
    }

    bool RayGrid(Ray ray, out Vector3 hit, bool visibleOnly=false)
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
            if (visibleOnly && wc.HiddenRoof(x,y,z)) continue;
            if (collidable[id] || isLiq[id]) { hit = p; return true; }
        }
        hit = Vector3.zero;
        return false;
    }

    void HandleInput()
    {
        if (GUIUtility.keyboardControl != 0 || wc.EditingRules) return;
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
        if (clearKey) { ClearBodies(); RemoveCloth(); }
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

    // ---- След тел в сетке ----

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

    // Один комплект коллайдеров на чанк, общий для всех тел.
    sealed class TerrainChunk
    {
        internal readonly bool[] filled = new bool[VoxelWorld.ChunkVolume];
        internal readonly List<BoxCollider> boxes = new List<BoxCollider>();
        internal float size;
    }

    readonly Dictionary<int, TerrainChunk> terrain = new Dictionary<int, TerrainChunk>();
    readonly Stack<TerrainChunk> spareChunks = new Stack<TerrainChunk>();
    readonly Stack<BoxCollider> spareBoxes = new Stack<BoxCollider>();
    readonly HashSet<int> requiredChunks = new HashSet<int>();
    readonly List<int> expiredChunks = new List<int>();
    readonly bool[] terrainKinds = new bool[256];

    void FixedUpdate()
    {
        if (w == null || (bodies.Count == 0 && terrain.Count == 0 && clothSheets.Count == 0)) return;
        // PhysX может сделать несколько шагов между Update. Не читать временные штампы тел.
        wc.JoinSimulation();
        RefreshCollidable();
        if (w.Windowed) SleepDistant();
        CheckHinges();
        if (!wc.paused) StepCloth(Time.fixedDeltaTime);
        ApplyWaterForces();
        BuildHalo(wc.Columns);
    }

    void IncludeTerrain(Body body, float vs)
    {
        var rb = body.rb;
        var q = rb.rotation;
        Vector3 half = new Vector3(body.nx, body.ny, body.nz) * (body.vs * .5f);
        Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        var extents = Abs(q * Vector3.right) * half.x + Abs(q * Vector3.up) * half.y
                    + Abs(q * Vector3.forward) * half.z;
        float dt = Time.fixedDeltaTime;
        // Центр масс может не совпадать с центром габаритов.
        float spin = rb.angularVelocity.magnitude * dt * (body.radius + rb.centerOfMass.magnitude);
        extents += Vector3.one * (Mathf.Max(vs, haloMargin) + spin + Physics.gravity.magnitude * dt * dt);
        var end = rb.position + rb.linearVelocity * dt;
        float step = vs * VoxelWorld.ChunkSize;
        var lo = Vector3Int.FloorToInt((Vector3.Min(rb.position, end) - extents) / step);
        var hi = Vector3Int.FloorToInt((Vector3.Max(rb.position, end) + extents) / step);
        for (int y = Mathf.Max(0, lo.y); y <= Mathf.Min(w.ncy - 1, hi.y); y++)
            for (int z = Mathf.Max(w.MinZ / VoxelWorld.ChunkSize, lo.z); z <= Mathf.Min((w.MaxZ-1) / VoxelWorld.ChunkSize, hi.z); z++)
                for (int x = Mathf.Max(w.MinX / VoxelWorld.ChunkSize, lo.x); x <= Mathf.Min((w.MaxX-1) / VoxelWorld.ChunkSize, hi.x); x++)
                    requiredChunks.Add(w.Slot(x,y,z));
    }

    void TrimBoxes(TerrainChunk chunk, int keep)
    {
        for (int i = chunk.boxes.Count - 1; i >= keep; i--)
        {
            var box = chunk.boxes[i];
            chunk.boxes.RemoveAt(i);
            box.enabled = false;
            if (spareBoxes.Count < maxHaloBoxes) spareBoxes.Push(box);
            else Destroy(box);
        }
    }

    bool UpdateTerrain(int ch, TerrainChunk chunk, float vs, ColumnStore columns)
    {
        const int n = VoxelWorld.ChunkSize;
        System.ReadOnlySpan<byte> cells = default;
        if (!w.chunkLoaded[ch] && columns != null) cells = columns.StoredChunk(ch);
        if (cells.IsEmpty) cells = new System.ReadOnlySpan<byte>(w.g, w.ChunkBase(ch), VoxelWorld.ChunkVolume);
        bool changed = chunk.size != vs;
        // Независимо от chunkDirty: рендер может уже сбросить его или не видеть чанк.
        for (int i = 0; i < chunk.filled.Length; i++)
        {
            bool solid = terrainKinds[cells[i]];
            if (chunk.filled[i] == solid) continue;
            chunk.filled[i] = solid;
            changed = true;
        }
        if (!changed) return false;
        chunk.size = vs;
        int count = Greedy(chunk.filled, n, n, n);
        TrimBoxes(chunk, count);
        w.ChunkCoords(ch, out int x, out int y, out int z);
        var origin = new Vector3(x,y,z) * n;
        for (int i = 0; i < count; i++)
        {
            if (chunk.boxes.Count <= i)
                chunk.boxes.Add(spareBoxes.Count > 0 ? spareBoxes.Pop() : haloGo.AddComponent<BoxCollider>());
            var box = chunk.boxes[i];
            int o = i * 6;
            var min = new Vector3(boxBuf[o], boxBuf[o+1], boxBuf[o+2]);
            var max = new Vector3(boxBuf[o+3]+1, boxBuf[o+4]+1, boxBuf[o+5]+1);
            box.center = (origin + (min + max) * .5f) * vs;
            box.size = (max - min) * vs;
            box.enabled = true;
        }
        return true;
    }

    void BuildHalo(ColumnStore columns)
    {
        float vs = wc.voxelSize;
        requiredChunks.Clear();
        foreach (var b in bodies)
            if (b.go != null) IncludeTerrain(b, vs);

        expiredChunks.Clear();
        foreach (var pair in terrain)
            if (!requiredChunks.Contains(pair.Key)) expiredChunks.Add(pair.Key);
        foreach (int ch in expiredChunks)
        {
            var chunk = terrain[ch];
            TrimBoxes(chunk, 0);
            chunk.size = 0;
            spareChunks.Push(chunk);
            terrain.Remove(ch);
        }
        for (int m = 1; m < reg.n; m++)
            terrainKinds[m] = isSol[m] || reg.blockingPlant[m] || (sandCollides && isPow[m]);

        haloUsed = 0;
        var changed = expiredChunks;
        changed.Clear();
        foreach (int ch in requiredChunks)
        {
            if (!terrain.TryGetValue(ch, out var chunk))
            {
                chunk = spareChunks.Count > 0 ? spareChunks.Pop() : new TerrainChunk();
                terrain.Add(ch, chunk);
            }
            if (UpdateTerrain(ch, chunk, vs, columns)) changed.Add(ch);
            haloUsed += chunk.boxes.Count;
        }
        if (changed.Count == 0) return;
        float side = vs * VoxelWorld.ChunkSize;
        foreach (var b in bodies)
        {
            if (b.go == null || !b.rb.IsSleeping()) continue;
            float reach = b.radius + Mathf.Max(vs, haloMargin);
            foreach (int ch in changed)
            {
                w.ChunkCoords(ch, out int x, out int y, out int z);
                var bounds = new Bounds(new Vector3(x+.5f,y+.5f,z+.5f) * side, Vector3.one * side);
                if (bounds.SqrDistance(b.rb.position) > reach * reach) continue;
                b.rb.WakeUp();
                break;
            }
        }
    }

    // После прохода опор и попаданий, до запуска фонового тика.
    internal void PlantContacts(WorldController owner)
    {
        if (owner != wc || !isActiveAndEnabled) return;
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            var t = b.go.transform;
            owner.Voxels.PlantContact(t.position, new Vector3(b.nx,b.ny,b.nz) * (.5f*b.vs), t.rotation);
        }
    }

    internal void RenderBodies(WorldController owner)
    {
        if (owner != wc || !isActiveAndEnabled || bodies.Count == 0) return;
        var renderer = owner.Voxels;
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            if (b.materialsDirty) RefreshBodyMaterials(b);
            var matrix = b.go.transform.localToWorldMatrix;
            bodyDmg.TryGetValue(b,out var wear);
            if (b.furnitureVisual == null)
                renderer.QueueBody(b.surface, matrix, b.vs, wc.voxelSize, wc.heightShade, wear);
            RenderCrown(b, matrix, renderer);
        }
        renderer.FlushBodies();
    }

    void Update()
    {
        if (WorldController.MapOpen) return;
        if (!TryInit()) return;

        // Мир трогаем только когда фоновый тик закончен
        wc.JoinSimulation();
        RefreshCollidable();

        ProcessLost();
        if (w.Windowed) SleepDistant();
        CheckHinges();
        foreach (var b in bodies)
            if (b.materialsDirty && b.go != null) RefreshBodyMaterials(b);
        HandleInput();
        HandleMechanicsInput();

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
        BuildCellMap();      // BodyHits.cs
        ComputeFluid();      // BodyWater.cs
        ComputeBuoyancy();   // BodyWater.cs
        DisplaceAll();       // BodyDisplace.cs

        BuildStamps();
    }

    void OnGUI()
    {
        if (WorldController.MapOpen) return;
        if (w == null) return;
        GUI.Label(new Rect(10, Screen.height - 28, 1400, 24),
            "B - дерево, V - камень, C - вырезать, N - убрать | тел: " + bodies.Count
            + " | штамп: " + stampedNow + " | потеряно вокселей: " + lostTotal
            + " | гало: " + haloUsed + " | вытеснено песка: " + displacedCells + " | " + status);
        GUI.Label(new Rect(10, Screen.height - 52, 900, 24),
            "H — дверь у клетки, U — открыть/закрыть под курсором, J — ткань на стене | " + mechanicsStatus);
    }

    void OnDestroy()
    {
        if (wc != null)
        {
            wc.simBeforeSteps = null;
            wc.simAfterSteps = null;
        }
        ClearBodies();
        ClearCloth();
        if (haloGo != null) Destroy(haloGo);
    }
}
