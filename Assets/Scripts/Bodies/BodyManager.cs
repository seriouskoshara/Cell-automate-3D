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
    [Min(2)] public int spawnSize = 6;
    public string spawnMaterial = "Wood";
    public string spawnMaterial2 = "Stone";
    public float spawnHeight = 3f;

    [Min(0)] public float cutRadius = 6f;
    [Min(1)] public int maxCutCells = 4000;

    [Tooltip("Обломки мельче этого числа вокселей исчезают")]
    [Min(1)] public int minPieceCells = 3;

    [Min(0)] public float haloMargin = 0.75f;
    [Tooltip("Лимит запаса свободных коллайдеров. Активные столкновения не обрезаются.")]
    [Min(0)] public int maxHaloBoxes = 2000;
    [Tooltip("Сыпучее (песок) попадает в гало как твёрдая стена. Выключено: тела не отскакивают от песка и вытесняют его")]
    public bool sandCollides = false;

    [Min(0)] public int maxBodies = 64;
    public float killBelowY = -20f;
    [Min(0)] public float massScale = 100f;

    class Body
    {
        public GameObject go;
        public Rigidbody rb;
        public List<(int first, int last, BoxCollider box)> shape = new();
        public bool trimmedShape, compressed;
        public List<PlayerController> insideAtCreation;
        public WorldHinge hinge;
        public float vs;
        public float radius;
        public readonly List<VoxelRenderer.BodyVoxel> surface = new();

        // Воксели тела: сетка nx*ny*nz (ID материала, 0 - пусто) и масса воды у клеток, которые её несут
        public byte[] vox;
        public byte[] paint;
        public float furnitureRadius;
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
        public bool footprintValid;
        public Matrix4x4 footprintMatrix;
        public Vector3Int minCell, maxCell;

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
        public Body body;
        public int k;
        public int vi;
        public byte state;   // 0 - не штамповался, 1 - в сетке, 2 - клетка изменилась (воксель потерян)
    }

    static readonly int[] DX = { 0, 1, -1, 0, 0, 0 };
    static readonly int[] DY = { 1, 0, 0, 0, 0, -1 };
    static readonly int[] DZ = { 0, 0, 0, 1, -1, 0 };
    const int RowStep = VoxelWorld.ChunkSize, LayerStep = RowStep * RowStep;
    static readonly int[] cellStep = { LayerStep, 1, -1, RowStep, -RowStep, -LayerStep };

    // В окне чанки полные. Если поменялись только младшие биты координат,
    // не нужно вычислять слот кольца. У обычных миров край может быть неполным.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    int NeighborCell(int i, int x, int y, int z, int d)
    {
        int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
        if (w.Windowed && (uint)((x ^ nx) | (y ^ ny) | (z ^ nz)) < VoxelWorld.ChunkSize)
            return i + cellStep[d];
        return w.In(nx, ny, nz) ? w.Idx(nx, ny, nz) : -1;
    }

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
    // У мебели свой предел — количество предметов в планах загруженных домов.
    // Для новых обломков, створок и ручного создания сохраняем общий бюджет.
    int BudgetedBodies
    {
        get
        {
            int count=0;
            foreach (var b in bodies) if (b.furnitureRadius==0) count++;
            return count;
        }
    }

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
                    Vector3Int shadeOrigin = default, byte[] paint = null)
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
        b.paint = paint;
        b.vox = vox;
        b.cellState = cellState ?? new byte[total];
        b.vm = vm;
        b.nx = nx; b.ny = ny; b.nz = nz;
        b.radius = 0.5f * Mathf.Sqrt(nx * nx + ny * ny + nz * nz) * vs;

        b.go = new GameObject("Body");
        if(w.rangeBodies==this) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(b.go,gameObject.scene);
        b.go.transform.SetPositionAndRotation(pos, rot);
        b.rb = b.go.AddComponent<Rigidbody>();
        b.rb.interpolation = w.rangeBodies==this ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
        b.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        BuildBodyShape(b, fill, count);
        b.rb.linearVelocity = vel;
        b.rb.angularVelocity = ang;
        bodies.Add(b);
        return b;
    }

    List<(int first, int last, BoxCollider box)> nextShape = new();
    readonly List<BoxCollider> spareShapeBoxes = new();

    void BuildBodyShape(Body b, bool[] fill, int count)
    {
        int nx = b.nx, ny = b.ny, nz = b.nz;
        float vs = b.vs;
        int nb = Greedy(fill, nx, ny, nz);
        // Во время выгорания одной ячейки может поменяться несколько боксов.
        // Пересчитываем тензор один раз по окончательной форме и массе.
        b.rb.automaticCenterOfMass = false;
        b.rb.automaticInertiaTensor = false;
        // Greedy выдаёт боксы по возрастанию первой клетки. После пробоины
        // порядковые номера съезжают, но большинство самих боксов не меняется.
        int old=0;
        for (int k=0; k<nb; k++)
        {
            int o=k*6;
            int first=(boxBuf[o+1]*nz+boxBuf[o+2])*nx+boxBuf[o];
            int endIndex=(boxBuf[o+4]*nz+boxBuf[o+5])*nx+boxBuf[o+3];
            while (old<b.shape.Count && b.shape[old].first<first)
                spareShapeBoxes.Add(b.shape[old++].box);
            bool same = !b.trimmedShape && old<b.shape.Count &&
                b.shape[old].first==first && b.shape[old].last==endIndex;
            nextShape.Add((first,endIndex,same ? b.shape[old++].box : null));
        }
        while (old<b.shape.Count) spareShapeBoxes.Add(b.shape[old++].box);
        (b.shape,nextShape)=(nextShape,b.shape);
        nextShape.Clear();
        b.trimmedShape=false;
        int used=0;
        for (int k=0; k<nb; k++)
        {
            var entry=b.shape[k];
            if (!ReferenceEquals(entry.box,null)) continue;
            int o=k*6;
            var bc = used < spareShapeBoxes.Count ? spareShapeBoxes[used++] : b.go.AddComponent<BoxCollider>();
            b.shape[k]=(entry.first,entry.last,bc);
            var center = new Vector3(
                ((boxBuf[o] + boxBuf[o + 3] + 1) * 0.5f - nx * 0.5f) * vs,
                ((boxBuf[o + 1] + boxBuf[o + 4] + 1) * 0.5f - ny * 0.5f) * vs,
                ((boxBuf[o + 2] + boxBuf[o + 5] + 1) * 0.5f - nz * 0.5f) * vs);
            var size = new Vector3(
                (boxBuf[o + 3] - boxBuf[o] + 1) * vs,
                (boxBuf[o + 4] - boxBuf[o + 1] + 1) * vs,
                (boxBuf[o + 5] - boxBuf[o + 2] + 1) * vs);
            if (bc.center != center) bc.center = center;
            if (bc.size != size) bc.size = size;
        }
        for (int k = used; k < spareShapeBoxes.Count; k++)
        {
            spareShapeBoxes[k].enabled = false;
            Destroy(spareShapeBoxes[k]);
        }
        spareShapeBoxes.Clear();

        var last = new int[count];
        if (b.last == null) System.Array.Fill(last, -1);
        else
        {
            // Сохранившиеся точки идут в том же порядке. Не будим повторно
            // всю сетку под неподвижной балкой из-за одного выгоревшего куба.
            int n = 0;
            for (int i = 0; i < b.last.Length; i++)
                if (b.vox[b.ptsVox[i]] != 0) last[n++] = b.last[i];
        }
        b.last = last;
        b.pts = new Vector3[count];
        b.ptsMat = new byte[count];
        b.ptsVox = new int[count];
        b.cellIdx = new int[count];
        b.footprintValid = false;

        RefreshBodyMaterials(b);
        b.rb.ResetInertiaTensor();
    }

    // При поджоге геометрия и индексы точек сохраняются, меняются цвет и плотность.
    void RefreshBodyMaterials(Body b)
    {
        int nx = b.nx, ny = b.ny, nz = b.nz;
        float vs = b.vs;
        var vox = b.vox;
        var surface = b.surface;
        surface.Clear();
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
                        finish = b.paint == null ? (byte)0 : b.paint[i],
                        noise = VoxelRenderer.Hash(b.shadeOrigin.x + x, b.shadeOrigin.y + y, b.shadeOrigin.z + z)
                    });
                }

        bool Open(int index) => vox[index] == 0 || (wc.Voxels?.OpenVisual(vox[index])??false);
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
    bool Detach(List<int> cells, bool wholeComponent = false)
    {
        if (cells.Count == 0 || BudgetedBodies >= maxBodies) return false;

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
            // При ручном вырезании остаются соседи. У целой компоненты
            // поиск уже охватил всех твёрдых соседей, кроме очереди обрушения.
            if (!wholeComponent && !ops.previewOnly) SupportEvents.Lost(i);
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

    bool[] splitSeen = System.Array.Empty<bool>();
    readonly List<int> splitQueue = new();

    void Reshape(Body b, bool afterBurn = false)
    {
        int nx = b.nx, ny = b.ny, nz = b.nz;
        int total = nx * ny * nz;
        float vs = b.vs;
        var tr = b.go.transform;
        int firstPiece = bodies.Count;
        if (splitSeen.Length < total) splitSeen = new bool[Mathf.NextPowerOfTwo(total)];
        else System.Array.Clear(splitSeen,0,total);
        var seen = splitSeen;
        var q = splitQueue;
        int remaining = 0;
        if (afterBurn && b.hinge == null && b.crown == null)
            for (int k = 0; k < total; k++) if (b.vox[k] != 0) remaining++;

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
            if (q.Count == remaining && bx == nx && by == ny && bz == nz)
            {
                // Пока обломок связен и габариты те же, оставляем его Rigidbody.
                Vector3 oldCenter = b.rb.worldCenterOfMass;
                BuildBodyShape(b, seen, remaining);
                b.rb.linearVelocity += Vector3.Cross(b.rb.angularVelocity, b.rb.worldCenterOfMass - oldCenter);
                b.rb.WakeUp();
                return;
            }
            var sub = new byte[bx * by * bz];
            var subm = new float[bx * by * bz];
            var subState = new byte[sub.Length];
            var subPaint = b.paint == null ? null : new byte[sub.Length];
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
                if (subPaint != null) subPaint[si] = b.paint[i];
            }

            Vector3 localCenter = new Vector3(
                ((mnx + mxx + 1) * 0.5f - nx * 0.5f) * vs,
                ((mny + mxy + 1) * 0.5f - ny * 0.5f) * vs,
                ((mnz + mxz + 1) * 0.5f - nz * 0.5f) * vs);
            Vector3 worldCenter = tr.TransformPoint(localCenter);
            var piece = CreateBody(sub, subm, bx, by, bz, worldCenter, tr.rotation,
                       b.rb.GetPointVelocity(worldCenter), b.rb.angularVelocity, subState,
                       b.shadeOrigin + new Vector3Int(mnx, mny, mnz), subPaint);
            if (piece != null) piece.compressed = b.compressed;
            if (piece != null && b.hinge != null)
                TransferHinge(b, piece, new Vector3Int(mnx, mny, mnz));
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
            if (b.go != null) Reshape(b, afterBurn: true);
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
                w.mass[i] = b.vm[st[e].vi];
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
        // Сохраняем адреса. Материал, массу и состояние читаем в StampAll
        // перед каждым тиком, даже когда тело не двигалось.
        if (!stampsDirty) { stCount = stampLength; return; }
        stampsDirty = false;
        stCount = 0;
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            int n = b.pts.Length;
            if (stCount + n > st.Length) System.Array.Resize(ref st, Mathf.Max(st.Length * 2, stCount + n));
            for (int k = 0; k < n; k++)
            {
                int vi = b.ptsVox[k];
                // В сжатом теле даже капли, порошки и газ удерживаются каркасом.
                // Если записать их в сетку как свободные, они вытекут за один тик.
                if (b.compressed && !isSol[b.ptsMat[k]]) continue;
                st[stCount] = new Stamp
                {
                    cell = b.cellIdx[k],
                    mat = b.ptsMat[k],
                    body = b,
                    k = k,
                    vi = vi,
                    state = 0
                };
                stCount++;
            }
        }
        if (stampLength>stCount) System.Array.Clear(st,stCount,stampLength-stCount);
        stampLength=stCount;
    }

    void ClearBodies()
    {
        ClearDistant();
        foreach (var b in bodies) if (b.go != null) Destroy(b.go);
        bodies.Clear();
        footprintBodies.Clear();
        footprintWindow = -1;
        System.Array.Clear(st,0,stampLength);
        stampLength = stCount = 0;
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
            if (y>=wc.Voxels.ViewLimit) continue;
            if (collidable[id] || isLiq[id]) { hit = p; return true; }
        }
        hit = Vector3.zero;
        return false;
    }

    void HandleInput()
    {
        if (GUIUtility.keyboardControl != 0 || wc.EditingRules || wc.SettingsOpen) return;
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
        if (BudgetedBodies >= maxBodies) return;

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

    readonly List<Body> footprintBodies = new();
    Vector3[] worldPoints = System.Array.Empty<Vector3>();
    int footprintWindow = -1, footprintLoad = -1;
    bool mapDirty, stampsDirty;
    int stampLength;

    void CollectFootprint()
    {
        bool movedWindow = footprintWindow != w.WindowVersion || footprintLoad != w.loadVersion;
        bool changed = movedWindow || footprintBodies.Count != bodies.Count;
        footprintWindow = w.WindowVersion;
        footprintLoad = w.loadVersion;
        for (int n=0; n<bodies.Count; n++)
        {
            var b = bodies[n];
            if (b.go == null) { changed = true; continue; }
            if (b.hinge != null) StopDoorAtPlayer(b);
            if(b.insideAtCreation!=null)
            {
                for(int j=b.insideAtCreation.Count-1;j>=0;j--)
                    if(!Overlaps(b,b.insideAtCreation[j])) b.insideAtCreation.RemoveAt(j);
                if(b.insideAtCreation.Count==0) b.insideAtCreation=null;
            }
            var t = b.go.transform;
            var matrix = t.localToWorldMatrix;
            // После сдвига окна тот же индекс мог перейти к другой колонке.
            // При изменении формы BuildBodyShape сбрасывает footprintValid.
            bool reuse = !movedWindow && b.footprintValid && n < footprintBodies.Count && footprintBodies[n]==b;
            if (reuse && matrix.Equals(b.footprintMatrix)) continue;
            if (!reuse) changed = true;
            b.footprintMatrix = matrix;
            b.footprintValid = true;
            if (worldPoints.Length < b.pts.Length) worldPoints = new Vector3[Mathf.NextPowerOfTwo(b.pts.Length)];
            t.TransformPoints(b.pts, new System.Span<Vector3>(worldPoints,0,b.pts.Length));
            int x0=w.MaxX, y0=w.sy, z0=w.MaxZ, x1=-1, y1=-1, z1=-1;
            for (int k = 0; k < b.pts.Length; k++)
            {
                Vector3 p = worldPoints[k];
                int x = Mathf.FloorToInt(p.x / b.vs);
                int y = Mathf.FloorToInt(p.y / b.vs);
                int z = Mathf.FloorToInt(p.z / b.vs);
                int i = w.In(x,y,z) ? w.Idx(x,y,z) : -1;
                if (i>=0 && !w.chunkLoaded[i >> VoxelWorld.ChunkShift]) i=-1;
                if (b.cellIdx[k]!=i) changed=true;
                b.cellIdx[k]=i;
                if (i<0) continue;
                if (x<x0) x0=x; if (y<y0) y0=y; if (z<z0) z0=z;
                if (x>x1) x1=x; if (y>y1) y1=y; if (z>z1) z1=z;
            }
            b.minCell=new Vector3Int(x0,y0,z0);
            b.maxCell=new Vector3Int(x1,y1,z1);
        }
        if (!changed) return;
        footprintBodies.Clear();
        footprintBodies.AddRange(bodies);
        mapDirty = stampsDirty = true;
        fp.Clear();
        fpList.Clear();
        foreach (var b in bodies)
        {
            if (b.go == null) continue;
            foreach (int i in b.cellIdx)
                if (i>=0 && fp.Add(i)) fpList.Add(i);
        }
    }

    // Один комплект коллайдеров на чанк, общий для всех тел.
    sealed class TerrainChunk
    {
        internal readonly bool[] filled = new bool[VoxelWorld.ChunkVolume];
        internal readonly byte[] materials = new byte[VoxelWorld.ChunkVolume];
        internal readonly List<BoxCollider> boxes = new List<BoxCollider>();
        internal GameObject root;
        internal int used;
        internal int paneRevision;
        internal float size;
        internal Vector3Int coords;
    }

    readonly Dictionary<int, TerrainChunk> terrain = new Dictionary<int, TerrainChunk>();
    readonly Stack<TerrainChunk> spareChunks = new Stack<TerrainChunk>();
    int spareBoxCount;
    readonly HashSet<int> requiredChunks = new HashSet<int>();
    readonly List<int> expiredChunks = new List<int>();
    readonly List<Bounds> terrainChanges = new();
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

    static Vector3 BodyExtents(Body body, Quaternion q)
    {
        Vector3 half = new Vector3(body.nx, body.ny, body.nz) * (body.vs * .5f);
        Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        return Abs(q * Vector3.right) * half.x + Abs(q * Vector3.up) * half.y
             + Abs(q * Vector3.forward) * half.z;
    }

    void IncludeTerrain(Body body, float vs)
    {
        var rb = body.rb;
        var extents = BodyExtents(body, rb.rotation);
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
        while (chunk.used > keep)
        {
            var box = chunk.boxes[--chunk.used];
            box.enabled = false;
            if (spareBoxCount < maxHaloBoxes) spareBoxCount++;
            else
            {
                chunk.boxes.RemoveAt(chunk.used);
                Destroy(box);
            }
        }
    }

    void UpdateTerrain(int ch, TerrainChunk chunk, float vs, ColumnStore columns, bool kindsChanged)
    {
        const int n = VoxelWorld.ChunkSize;
        System.ReadOnlySpan<byte> cells = default;
        if (!w.chunkLoaded[ch] && columns != null) cells = columns.StoredChunk(ch);
        if (cells.IsEmpty) cells = new System.ReadOnlySpan<byte>(w.g, w.ChunkBase(ch), VoxelWorld.ChunkVolume);
        w.ChunkCoords(ch, out int x, out int y, out int z);
        var coords = new Vector3Int(x,y,z);
        // В кольцевом окне только крайние слоты получают новые координаты.
        bool relocated = chunk.size != vs || chunk.coords != coords;
        // Независимо от chunkDirty: рендер может уже сбросить его или не видеть чанк.
        // Сравниваем ID сразу блоком. Смена материала без изменения проходимости
        // обновляет снимок, но не требует трогать коллайдеры.
        int revision=w.panes?.Revision(ch)??0;
        if (!relocated && !kindsChanged && revision==chunk.paneRevision && System.MemoryExtensions.SequenceEqual<byte>(cells,chunk.materials))
            return;
        chunk.paneRevision=revision;
        cells.CopyTo(chunk.materials);
        var lo = relocated ? Vector3Int.zero : Vector3Int.one*n;
        var hi = relocated ? Vector3Int.one*(n-1) : -Vector3Int.one;
        for (int i = 0; i < chunk.filled.Length; i++)
        {
            bool solid = terrainKinds[cells[i]] || revision!=0 && w.PaneAt(w.ChunkBase(ch)+i);
            if (chunk.filled[i] == solid) continue;
            chunk.filled[i] = solid;
            if (relocated) continue;
            var cell = new Vector3Int(i % n, i / (n*n), i/n % n);
            lo = Vector3Int.Min(lo,cell);
            hi = Vector3Int.Max(hi,cell);
        }
        if (hi.x<0) return;
        chunk.coords = coords;
        var origin = new Vector3(x,y,z) * n;
        var change = new Bounds();
        change.SetMinMax((origin + (Vector3)lo)*vs, (origin + (Vector3)hi + Vector3.one)*vs);
        terrainChanges.Add(change);
        chunk.size = vs;
        int count = Greedy(chunk.filled, n, n, n);
        TrimBoxes(chunk, count);
        if (count == 0) return;
        // Изменение формы составного коллайдера затрагивает весь Rigidbody.
        // При выгорании стены обновляем физику только её чанка.
        if (chunk.root == null)
        {
            chunk.root = new GameObject("TerrainChunk");
            chunk.root.transform.SetParent(haloGo.transform, false);
            var rb = chunk.root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.automaticCenterOfMass = rb.automaticInertiaTensor = false;
        }
        for (int i = 0; i < count; i++)
        {
            if (chunk.boxes.Count <= i) chunk.boxes.Add(chunk.root.AddComponent<BoxCollider>());
            else if (i >= chunk.used) spareBoxCount--;
            var box = chunk.boxes[i];
            int o = i * 6;
            var min = new Vector3(boxBuf[o], boxBuf[o+1], boxBuf[o+2]);
            var max = new Vector3(boxBuf[o+3]+1, boxBuf[o+4]+1, boxBuf[o+5]+1);
            var center = (origin + (min + max) * .5f) * vs;
            var size = (max - min) * vs;
            if (box.center != center) box.center = center;
            if (box.size != size) box.size = size;
            if (i >= chunk.used) box.enabled = true;
        }
        chunk.used = count;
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
        bool kindsChanged = false;
        for (int m = 1; m < terrainKinds.Length; m++)
        {
            bool solid = m < reg.n && (isSol[m] || reg.blockingPlant[m] || (sandCollides && isPow[m]));
            kindsChanged |= terrainKinds[m]!=solid;
            terrainKinds[m] = solid;
        }

        haloUsed = 0;
        terrainChanges.Clear();
        foreach (int ch in requiredChunks)
        {
            if (!terrain.TryGetValue(ch, out var chunk))
            {
                chunk = spareChunks.Count > 0 ? spareChunks.Pop() : new TerrainChunk();
                terrain.Add(ch, chunk);
            }
            UpdateTerrain(ch, chunk, vs, columns, kindsChanged);
            haloUsed += chunk.used;
        }
        if (terrainChanges.Count == 0) return;
        // Выгоревшая стена в другом конце чанка не должна будить лежащую
        // плиту. Учитываем реальный габарит и контактный зазор двух коллайдеров.
        float margin = Mathf.Max(vs*.1f, 2*Physics.defaultContactOffset);
        foreach (var b in bodies)
        {
            if (b.go == null || !b.rb.IsSleeping()) continue;
            var extent = BodyExtents(b,b.rb.rotation) + Vector3.one*margin;
            var box = new Bounds(b.rb.position,extent*2);
            foreach (var change in terrainChanges)
            {
                if (!change.Intersects(box)) continue;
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
            renderer.QueueBody(b.surface, matrix, b.vs, wc.voxelSize, wc.heightShade, wear);
            RenderCrown(b, matrix, renderer);
        }
        renderer.FlushBodies();
    }

    void Update()
    {
        if (WorldController.WorldBlocked) return;
        if (!TryInit()) return;

        // Мир трогаем только когда фоновый тик закончен
        wc.JoinSimulation();
        RefreshCollidable();

        ProcessLost();
        if (w.Windowed) SleepDistant();
        CheckHinges();
        foreach (var b in bodies)
            if (b.materialsDirty && b.go != null) RefreshBodyMaterials(b);
        if(!wc.Inspecting)
        {
            if(wc.Population?.Run!=true) HandleInput();
            HandleMechanicsInput();
        }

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
        if (WorldController.WorldBlocked || WorldController.HudHidden) return;
        if (w == null || wc.SettingsOpen || wc.Inspecting) return;
        if(wc.Population?.Run==true)
        {
            if(!wc.Population.Ended) GUI.Label(new Rect(10,Screen.height-28,940,24),
                "U — открыть   K — замок   M — карта   Пробел — прыжок / перелезть / всплыть   Левый Ctrl — пинок   Esc — пауза");
            return;
        }
        GUI.Label(new Rect(10, Screen.height - 28, 1400, 24),
            $"B — {spawnMaterial}, V — {spawnMaterial2}, C — вырезать, N — убрать | тел: " + bodies.Count
            + " | штамп: " + stampedNow + " | потеряно вокселей: " + lostTotal
            + " | гало: " + haloUsed + " | вытеснено песка: " + displacedCells + " | " + status);
        GUI.Label(new Rect(10, Screen.height - 52, 900, 24),
            "H — дверь, U — открыть, K — замок, J — ткань, левый Ctrl — пинок, движение + пробел — перелезть | " + mechanicsStatus);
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
