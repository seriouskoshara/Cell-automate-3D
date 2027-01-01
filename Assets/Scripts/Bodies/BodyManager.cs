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
        public int pointCount, footprintOffset, stampOffset;
        public Vector3[] pts;
        public byte[] ptsMat;
        public int[] ptsVox;
        public int[] cellIdx;
        public int[] last;
        public bool footprintValid, footprintComplete;
        public Vector3 incomingVelocity, incomingSpin;
        public int incomingStep;
        public int shapeRevision, surfaceRevision;
        public bool cachedTerrain;
        public Vector3 terrainPosition;
        public Quaternion terrainRotation;
        public float terrainPadding, terrainStep;
        public Vector3Int terrainLo, terrainHi;
        public bool emitting;
        public float nextMass;
        // Тонкие стенки посуды занимают целый воксель. У обломков остаётся
        // та же поправка к плотности, что у исходной модели.
        public float massFactor=1f;
        public Vector3 nextCenter;
        public int[] preparedBoxes;
        public int preparedCount;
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
    // Unstamp records losses in stamp order. A rebuilt or externally edited
    // stamp list has no index yet and still accepts the full validation pass.
    int lossCount=-1;
    int[] lossIndices=new int[64];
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
    int Greedy(bool[] fill, int nx, int ny, int nz) =>
        Greedy(fill,nx,ny,nz,ref usedBuf,ref boxBuf);

    static int Greedy(bool[] fill, int nx, int ny, int nz, ref bool[] usedBuf, ref int[] boxBuf)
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
                    Vector3Int shadeOrigin = default, byte[] paint = null, float massFactor=1f)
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
        b.massFactor=massFactor;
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
        bool prepared = b.preparedCount>0;
        int nb = prepared ? b.preparedCount : Greedy(fill,nx,ny,nz);
        int[] boxBuf = prepared ? b.preparedBoxes : this.boxBuf;
        b.preparedCount = 0;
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

        if (!prepared) PreparePoints(b,count,wc.Voxels);
        ApplyMaterials(b);
        b.rb.ResetInertiaTensor();
    }

    void PreparePoints(Body b, int count, VoxelRenderer renderer)
    {
        if (b.last == null)
        {
            b.last = new int[count];
            System.Array.Fill(b.last, -1);
            b.pts = new Vector3[count];
            b.ptsMat = new byte[count];
            b.ptsVox = new int[count];
            b.cellIdx = new int[count];
        }
        else
        {
            // При выгорании точек становится только меньше. Порядок обхода
            // сохраняется, поэтому старые адреса можно сжать на месте.
            int n = 0;
            for (int i = 0; i < b.pointCount; i++)
                if (b.vox[b.ptsVox[i]] != 0) b.last[n++] = b.last[i];
        }
        b.pointCount = count;
        b.footprintValid = false;
        b.shapeRevision++;

        PrepareMaterials(b,renderer);
    }

    // При поджоге геометрия и индексы точек сохраняются, меняются цвет и плотность.
    void RefreshBodyMaterials(Body b)
    {
        PrepareMaterials(b,wc.Voxels);
        ApplyMaterials(b);
    }

    void PrepareMaterials(Body b,VoxelRenderer renderer)
    {
        int nx = b.nx, ny = b.ny, nz = b.nz;
        float vs = b.vs;
        var vox = b.vox;
        var surface = b.surface;
        surface.Clear();
        b.emitting=false;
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

                    // Те же шесть граней, что и у неподвижной сетки, в осях тела.
                    int joined = (x > 0 && !Open(i-1) ? 1 : 0) | (x+1 < nx && !Open(i+1) ? 2 : 0)
                               | (y > 0 && !Open(i-nx*nz) ? 4 : 0) | (y+1 < ny && !Open(i+nx*nz) ? 8 : 0)
                               | (z > 0 && !Open(i-nx) ? 16 : 0) | (z+1 < nz && !Open(i+nx) ? 32 : 0);
                    if (joined == 63) continue;

                    b.emitting |= renderer?.Emits(id)??true;
                    surface.Add(new VoxelRenderer.BodyVoxel
                    {
                        center = lp, material = id, index = i, joined = (byte)joined,
                        finish = b.paint == null ? (byte)0 : b.paint[i],
                        noise = VoxelRenderer.Hash(b.shadeOrigin.x + x, b.shadeOrigin.y + y, b.shadeOrigin.z + z)
                    });
                }

        bool Open(int index) => vox[index] == 0 || (renderer?.OpenVisual(vox[index])??false);
        b.nextMass = Mathf.Max(b.massFactor==1f?.2f:.01f,msum*b.massFactor);
        b.nextCenter = com / Mathf.Max(msum, 1e-6f);
        b.surfaceRevision++;
    }

    static void ApplyMaterials(Body b)
    {
        b.rb.mass = b.nextMass;
        b.rb.automaticCenterOfMass = false;
        b.rb.centerOfMass = b.nextCenter;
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
        if (cells.Count == 0) return false;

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
            w.stains?.Forget(i);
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

    bool CrumbleBurningPiece(Body b,List<int> piece)
    {
        if (piece.Count>burningPieceCells || b.hinge!=null || b.crown!=null || b.compressed) return false;
        bool burning=false;
        foreach (int i in piece)
            if (reg.tickRules[b.vox[i]]?.pulse!=null) { burning=true; break; }
        if (!burning) return false;
        var particles=GetFp();
        // Если пул занят, сохраняем весь кусок телом.
        if (particles==null || particles.cap-particles.count<piece.Count) return false;
        var matrix=b.go.transform.localToWorldMatrix;
        var half=new Vector3(b.nx-1,b.ny-1,b.nz-1)*.5f;
        foreach (int i in piece)
        {
            var local=new Vector3(i%b.nx,i/(b.nx*b.nz),i/b.nx%b.nz)-half;
            var point=matrix.MultiplyPoint3x4(local*b.vs);
            particles.AddBodyFragment(point/b.vs,b.rb.GetPointVelocity(point)/b.vs,b.vox[i],b.cellState[i],b.vm[i]);
        }
        return true;
    }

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
            if (afterBurn && q.Count<remaining && CrumbleBurningPiece(b,q)) continue;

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
                       b.shadeOrigin + new Vector3Int(mnx, mny, mnz), subPaint, b.massFactor);
            if (piece != null) piece.compressed = b.compressed;
            if (piece != null && b.hinge != null)
                TransferHinge(b, piece, new Vector3Int(mnx, mny, mnz), localCenter);
        }

        SplitCrown(b, firstPiece);
        Destroy(b.go);
        b.go = null;
        bodies.Remove(b);
    }

    // Снимки разных тел независимы. Рабочие массивы поиска связности
    // общие для последовательных заданий одного потока, объекты Unity не трогаем.
    [System.ThreadStatic] static bool[] burnSeen, burnUsed;
    [System.ThreadStatic] static int[] burnQueue, burnBoxes;
    readonly List<Body> damaged = new();

    void PrepareBurn(Body b, VoxelRenderer renderer)
    {
        if (b.hinge!=null || b.crown!=null) return;
        int nx=b.nx, nz=b.nz, layer=nx*nz, total=b.vox.Length;
        if (burnSeen==null || burnSeen.Length<total)
        {
            burnSeen=new bool[total];
            burnQueue=new int[total];
        }
        else System.Array.Clear(burnSeen,0,total);
        int remaining=0, first=-1;
        for (int i=0;i<total;i++)
            if (b.vox[i]!=0) { remaining++; first=i; }
        if (remaining<minPieceCells || first<0) return;
        int tail=0, faces=0;
        Visit(first);
        for (int head=0;head<tail;head++)
        {
            int i=burnQueue[head], x=i%nx, z=i/nx%nz;
            if (x==0) faces|=1; else Visit(i-1);
            if (x==nx-1) faces|=2; else Visit(i+1);
            if (z==0) faces|=4; else Visit(i-nx);
            if (z==nz-1) faces|=8; else Visit(i+nx);
            if (i<layer) faces|=16; else Visit(i-layer);
            if (i>=total-layer) faces|=32; else Visit(i+layer);
        }
        // Раскол и изменение габаритов требуют создания новых тел в главном потоке.
        if (tail!=remaining || faces!=63) return;
        int boxes=Greedy(burnSeen,nx,b.ny,nz,ref burnUsed,ref burnBoxes);
        if (b.preparedBoxes==null || b.preparedBoxes.Length<boxes*6)
            b.preparedBoxes=new int[Mathf.NextPowerOfTwo(boxes*6)];
        System.Array.Copy(burnBoxes,b.preparedBoxes,boxes*6);
        PreparePoints(b,remaining,renderer);
        b.preparedCount=boxes;

        void Visit(int i)
        {
            if (burnSeen[i] || b.vox[i]==0) return;
            burnSeen[i]=true;
            burnQueue[tail++]=i;
        }
    }

    // Воксели, потерянные за прошедший тик, удаляются из тел; затронутые тела пересчитываются
    void ProcessLost()
    {
        if (stCount == 0) return;
        lostBodies.Clear();
        damaged.Clear();
        long volume=0;
        int n=lossCount<0 ? stCount : lossCount;
        for(int j=0;j<n;j++)
        {
            int e=lossCount<0 ? j : lossIndices[j];
            if (st[e].state != 2) continue;
            var b = st[e].body;
            if (b == null || b.go == null || b.vox == null) continue;
            int vi = st[e].vi;
            if (b.vox[vi] == 0) continue;
            b.vox[vi] = 0;
            b.vm[vi] = 0f;
            if (lostBodies.Add(b)) { damaged.Add(b); volume+=b.vox.Length; }
            lostTotal++;
        }
        stCount = 0;
        lossCount=-1;
        if(damaged.Count==0)return;
        PerfStats.burnedBodies+=damaged.Count;
        if (damaged.Count>=4 && volume>=4096 && SimulationManager.ParallelEnabled)
        {
            var renderer=wc.Voxels;
            var options=new System.Threading.Tasks.ParallelOptions {
                MaxDegreeOfParallelism=Mathf.Min(damaged.Count,SimulationManager.ThreadCount()) };
            System.Threading.Tasks.Parallel.For(0,damaged.Count,options,i=>PrepareBurn(damaged[i],renderer));
        }
        // Порядок первого попадания в массиве штампов одинаков при любом числе потоков.
        foreach (var b in damaged)
        {
            if (!b.go) continue;
            if (b.preparedCount==0) { Reshape(b, afterBurn:true); continue; }
            Vector3 oldCenter=b.rb.worldCenterOfMass;
            BuildBodyShape(b,null,b.pointCount);
            b.rb.linearVelocity+=Vector3.Cross(b.rb.angularVelocity,b.rb.worldCenterOfMass-oldCenter);
            b.rb.WakeUp();
        }
        damaged.Clear();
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
                    if (old >= 0) w.WakeBodyCell(old);
                    w.WakeBodyCell(i);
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
                if (old >= 0 && old != i) w.WakeBodyCell(old);
                b.last[k] = -1;
            }
        }
        stampedNow = cnt;
    }

    void UnstampAll()
    {
        lossCount=0;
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
                if(lossCount==lossIndices.Length)System.Array.Resize(ref lossIndices,lossCount*2);
                lossIndices[lossCount++]=e;
            }
        }
    }

    // Список штампов на этот кадр (главный поток, после вытеснения)
    void BuildStamps()
    {
        lossCount=-1;
        // Сохраняем адреса. Материал, массу и состояние читаем в StampAll
        // перед каждым тиком, даже когда тело не двигалось.
        if (!stampsDirty) { stCount = stampLength; return; }
        stampsDirty = false;
        stCount = appendFrom==0 ? 0 : stampLength;
        for(int j=appendFrom;j<bodies.Count;j++)
        {
            var b=bodies[j];
            if (b.go == null) continue;
            b.stampOffset=stCount;
            int n = b.pointCount;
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
        motions.Clear();
        exiting.Clear();
        furnitureBodies.Clear();
        ClearDistant();
        foreach (var b in bodies) if (b.go != null) Destroy(b.go);
        bodies.Clear();
        footprintBodies.Clear();
        footprintWindow = -1;
        appendFrom=0;
        mapDirty=stampsDirty=true;
        fp.Clear();
        fpList.Clear();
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
    int appendFrom;
    int stampLength;

    readonly List<(Body body,int point,int old)> movedPoints = new();
    bool uniqueFootprint;

    // Можно поправить только изменившиеся адреса, если нет наложений и пропусков.
    // Сначала освобождаем старые клетки всех тел, в том числе при обмене местами.
    bool MoveFootprint()
    {
        foreach (var m in movedPoints)
        {
            fp.Remove(m.old);
            UnmapCell(m.old);
        }
        foreach (var m in movedPoints)
        {
            var b=m.body;
            int k=m.point, cell=b.cellIdx[k];
            if (!fp.Add(cell)) return false;
            fpList[b.footprintOffset+k]=cell;
            MapCell(cell,b,k);
            st[b.stampOffset+k].cell=cell;
        }
        return true;
    }

    void CollectFootprint(bool physicsStep=false)
    {
        if(physicsStep)
        {
            motions.Clear();
            exiting.Clear();
            MotionStep++;
        }
        bool movedWindow = footprintWindow != w.WindowVersion || footprintLoad != w.loadVersion;
        // Slot зависит от мировых координат по модулю размера окна.
        // Пересечение двух окон сохраняет адреса, если не было других выгрузок.
        int oldCount=footprintBodies.Count;
        bool slide=w.Windowed && footprintWindow>0 && w.WindowVersion==footprintWindow+1 &&
            w.loadVersion==footprintLoad+1;
        bool changed = (movedWindow && !slide) || oldCount != bodies.Count;
        bool append=oldCount>0 && oldCount<bodies.Count && !mapDirty && !stampsDirty;
        bool patch=!changed && uniqueFootprint && !mapDirty && !stampsDirty &&
            cellMap.Count==fp.Count && stampLength==fp.Count;
        movedPoints.Clear();
        footprintWindow = w.WindowVersion;
        footprintLoad = w.loadVersion;
        for (int n=0; n<bodies.Count; n++)
        {
            var b = bodies[n];
            if (b.go == null) { append=patch=false; changed = true; continue; }
            if (b.hinge != null) StopDoorAtPlayer(b, wc.Player);
            if(b.insideAtCreation!=null)
            {
                for(int j=b.insideAtCreation.Count-1;j>=0;j--)
                    if(!Overlaps(b,b.insideAtCreation[j]))
                    {
                        if(physicsStep)exiting.Add((b,b.insideAtCreation[j]));
                        b.insideAtCreation.RemoveAt(j);
                    }
                if(b.insideAtCreation.Count==0) b.insideAtCreation=null;
            }
            var t = b.go.transform;
            var matrix = t.localToWorldMatrix;
            bool same=n<oldCount && footprintBodies[n]==b;
            if(!same) { changed=true; patch=false; if(n<oldCount) append=false; }
            // Тело на границе могло получить новые точки. Для него пересчёт обязателен.
            bool reuse=b.footprintValid && (same && !movedWindow || slide && b.footprintComplete &&
                w.ContainsXZ(b.minCell.x,b.minCell.z) && w.ContainsXZ(b.maxCell.x,b.maxCell.z));
            if (reuse && matrix.Equals(b.footprintMatrix)) continue;
            if(physicsStep && b.footprintValid && !matrix.Equals(b.footprintMatrix))CaptureMotion(b,matrix);
            if (n<oldCount) append=false;
            if (!reuse) { changed=true; patch=false; }
            b.footprintMatrix = matrix;
            b.footprintValid = b.footprintComplete = true;
            if (worldPoints.Length < b.pointCount) worldPoints = new Vector3[Mathf.NextPowerOfTwo(b.pointCount)];
            t.TransformPoints(new System.ReadOnlySpan<Vector3>(b.pts,0,b.pointCount), new System.Span<Vector3>(worldPoints,0,b.pointCount));
            int x0=w.MaxX, y0=w.sy, z0=w.MaxZ, x1=-1, y1=-1, z1=-1;
            for (int k = 0; k < b.pointCount; k++)
            {
                Vector3 p = worldPoints[k];
                int x = Mathf.FloorToInt(p.x / b.vs);
                int y = Mathf.FloorToInt(p.y / b.vs);
                int z = Mathf.FloorToInt(p.z / b.vs);
                int i = w.In(x,y,z) ? w.Idx(x,y,z) : -1;
                if (i>=0 && !w.chunkLoaded[i >> VoxelWorld.ChunkShift]) i=-1;
                if (b.cellIdx[k]!=i)
                {
                    changed=true;
                    if (i<0 || movedPoints.Count>=stampLength/3) patch=false;
                    if (patch) movedPoints.Add((b,k,b.cellIdx[k]));
                }
                b.cellIdx[k]=i;
                if (i<0) { b.footprintComplete=false; continue; }
                if (x<x0) x0=x; if (y<y0) y0=y; if (z<z0) z0=z;
                if (x>x1) x1=x; if (y>y1) y1=y; if (z>z1) z1=z;
            }
            b.minCell=new Vector3Int(x0,y0,z0);
            b.maxCell=new Vector3Int(x1,y1,z1);
        }
        if (!changed) return;
        if (patch && MoveFootprint()) { movedPoints.Clear(); return; }
        movedPoints.Clear();
        // При последовательной установке дверей и мебели старая часть
        // списка остаётся на месте, включая порядок перекрывающихся точек.
        appendFrom=append ? oldCount : 0;
        if(!append)
        {
            uniqueFootprint=true;
            footprintBodies.Clear();
            fp.Clear();
            fpList.Clear();
        }
        mapDirty = stampsDirty = true;
        for(int n=appendFrom;n<bodies.Count;n++)
        {
            var b=bodies[n];
            footprintBodies.Add(b);
            if (b.go == null) continue;
            b.footprintOffset=fpList.Count;
            uniqueFootprint &= !b.compressed;
            foreach (int i in new System.ReadOnlySpan<int>(b.cellIdx,0,b.pointCount))
                if (i>=0 && fp.Add(i)) fpList.Add(i);
                else uniqueFootprint=false;
        }
    }

    // Один комплект коллайдеров на чанк, общий для всех тел.
    sealed class TerrainChunk
    {
        // По одному биту на клетку в каждой строке X чанка 16³.
        internal readonly ushort[] rows = new ushort[VoxelWorld.ChunkSize*VoxelWorld.ChunkSize];
        internal readonly byte[] materials = new byte[VoxelWorld.ChunkVolume];
        internal List<(int range,BoxCollider box)> boxes = new();
        internal readonly Stack<BoxCollider> spare = new();
        internal ulong coverage;
        // До фильтрации по охвату тел. Переезд тела не меняет разбиение стены.
        internal int[] denseBoxes;
        internal int denseCount;
        internal GameObject root;
        internal int paneRevision;
        internal float size;
        internal Vector3Int coords;
    }

    readonly Dictionary<int, TerrainChunk> terrain = new Dictionary<int, TerrainChunk>();
    readonly Stack<TerrainChunk> spareChunks = new Stack<TerrainChunk>();
    int spareBoxCount;
    readonly Dictionary<int,ulong> requiredChunks = new();
    readonly List<int> expiredChunks = new List<int>();
    readonly List<Bounds> terrainChanges = new();
    readonly bool[] terrainKinds = new bool[256];
    List<(int range,BoxCollider box)> nextTerrainBoxes = new();
    readonly List<BoxCollider> changedTerrainBoxes = new();

    void FixedUpdate()
    {
        if (w == null || (bodies.Count == 0 && terrain.Count == 0 && clothSheets.Count == 0)) return;
        // PhysX может сделать несколько шагов между Update. Не читать временные штампы тел.
        wc.JoinSimulation();
        RefreshCollidable();
        if (w.Windowed) SleepDistant();
        CheckHinges();
        if (!wc.paused && clothSheets.Count!=0)
        {
            long start=PerfStats.Now();
            StepCloth(Time.fixedDeltaTime, deferMesh:true);
            PerfStats.clothTicks+=PerfStats.Now()-start;
        }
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
        var position=rb.position;
        var rotation=rb.rotation;
        bool sleeping=rb.IsSleeping();
        float dt=Time.fixedDeltaTime;
        float step=vs*VoxelWorld.ChunkSize;
        float padding=Mathf.Max(vs,haloMargin)+Physics.gravity.magnitude*dt*dt;
        // Запоминаем мировые координаты, а не слоты кольца. Проверка
        // изменений рельефа под спящими телами остаётся на каждом шаге.
        if (!sleeping || !body.cachedTerrain || !position.Equals(body.terrainPosition) ||
            !rotation.Equals(body.terrainRotation) || padding!=body.terrainPadding || step!=body.terrainStep)
        {
            body.incomingVelocity=sleeping?Vector3.zero:rb.linearVelocity;
            body.incomingSpin=sleeping?Vector3.zero:rb.angularVelocity;
            body.incomingStep=MotionStep+1;
            float spin=sleeping ? 0 : body.incomingSpin.magnitude*dt*(body.radius+rb.centerOfMass.magnitude);
            var extents=BodyExtents(body,rotation)+Vector3.one*(padding+spin);
            var end=position+body.incomingVelocity*dt;
            body.terrainLo=Vector3Int.FloorToInt((Vector3.Min(position,end)-extents)/vs);
            body.terrainHi=Vector3Int.FloorToInt((Vector3.Max(position,end)+extents)/vs);
            body.terrainPosition=position;
            body.terrainRotation=rotation;
            body.terrainPadding=padding;
            body.terrainStep=step;
            body.cachedTerrain=sleeping;
        }
        IncludeTerrain(body.terrainLo,body.terrainHi);
    }

    void IncludeTerrain(Vector3Int lo,Vector3Int hi)
    {
        const int bits=VoxelWorld.ChunkBits, n=VoxelWorld.ChunkSize;
        for (int y = Mathf.Max(0, lo.y>>bits); y <= Mathf.Min(w.ncy - 1, hi.y>>bits); y++)
        for (int z = Mathf.Max(w.MinZ>>bits, lo.z>>bits); z <= Mathf.Min((w.MaxZ-1)>>bits, hi.z>>bits); z++)
        for (int x = Mathf.Max(w.MinX>>bits, lo.x>>bits); x <= Mathf.Min((w.MaxX-1)>>bits, hi.x>>bits); x++)
        {
            int ch=w.Slot(x,y,z);
            requiredChunks.TryGetValue(ch,out ulong mask);
            requiredChunks[ch]=mask | TerrainMask(lo.x-x*n,lo.y-y*n,lo.z-z*n,hi.x-x*n,hi.y-y*n,hi.z-z*n);
        }
    }

    // В чанке 4×4×4 участка. Оставляем весь бокс, если хотя бы один его
    // участок попадает в гало движения любого тела на следующий шаг PhysX.
    static ulong TerrainMask(int x,int y,int z,int ex,int ey,int ez)
    {
        static ulong Span(int a,int b) => (2UL << Mathf.Min(3,b>>2)) - (1UL << Mathf.Max(0,a>>2));
        ulong mask=Span(x,ex);
        ulong rows=Span(z,ez), layers=Span(y,ey);
        ulong plane=0, volume=0;
        for (int j=0;rows!=0;j+=4,rows>>=1) if ((rows&1)!=0) plane|=mask<<j;
        for (int j=0;layers!=0;j+=16,layers>>=1) if ((layers&1)!=0) volume|=plane<<j;
        return volume;
    }

    int ReachableBoxes(int count,ulong coverage)
    {
        int kept=0;
        for (int i=0;i<count;i++)
        {
            int o=i*6;
            if ((coverage & TerrainMask(boxBuf[o],boxBuf[o+1],boxBuf[o+2],
                    boxBuf[o+3],boxBuf[o+4],boxBuf[o+5]))==0) continue;
            if (i!=kept) System.Array.Copy(boxBuf,o,boxBuf,kept*6,6);
            kept++;
        }
        return kept;
    }

    void RetireBox(TerrainChunk chunk, BoxCollider box)
    {
        box.enabled = false;
        if (spareBoxCount < maxHaloBoxes)
        {
            chunk.spare.Push(box);
            spareBoxCount++;
        }
        else Destroy(box);
    }

    // Greedy выдаёт боксы по возрастанию первой клетки. При выгорании стены
    // сдвигаются номера сотен боксов. Не переносим их коллайдеры в PhysX.
    int TerrainRange(int index)
    {
        int o=index*6;
        const int n=VoxelWorld.ChunkSize;
        int first=(boxBuf[o+1]*n+boxBuf[o+2])*n+boxBuf[o];
        int last=(boxBuf[o+4]*n+boxBuf[o+5])*n+boxBuf[o+3];
        return (first<<VoxelWorld.ChunkShift) | last;
    }

    void MatchTerrain(TerrainChunk chunk,int count,bool relocated)
    {
        int old=0;
        var boxes=chunk.boxes;
        for (int i=0;i<count;i++)
        {
            int key=TerrainRange(i);
            while (old<boxes.Count && boxes[old].range<key) changedTerrainBoxes.Add(boxes[old++].box);
            bool match=!relocated && old<boxes.Count && boxes[old].range==key;
            nextTerrainBoxes.Add((key,match ? boxes[old++].box : null));
        }
        while (old<boxes.Count) changedTerrainBoxes.Add(boxes[old++].box);
        (chunk.boxes,nextTerrainBoxes)=(nextTerrainBoxes,boxes);
        nextTerrainBoxes.Clear();
    }

    // То же разбиение, что у Greedy для тел произвольного размера.
    // Сначала расширяем по X, затем по Z и Y, сохраняя порядок TerrainRange.
    int TerrainBoxes(ushort[] source)
    {
        const int n=VoxelWorld.ChunkSize;
        System.Span<ushort> rows=stackalloc ushort[n*n];
        new System.ReadOnlySpan<ushort>(source).CopyTo(rows);
        boxBuf??=new int[6*64];
        int count=0;
        for(int y=0;y<n;y++)
        for(int z=0;z<n;z++)
        {
            int row=y*n+z;
            while(rows[row]!=0)
            {
                uint bits=rows[row];
                int x=CellOperations.PopFirst(ref bits);
                // Первый пробел справа, включая нулевой бит за краем строки.
                uint gaps=~(uint)rows[row] & (uint.MaxValue<<x);
                int end=CellOperations.PopFirst(ref gaps);
                int mask=(1<<end)-(1<<x);
                int z1=z;
                while(z1+1<n && (rows[y*n+z1+1]&mask)==mask) z1++;
                int y1=y;
                while(y1+1<n)
                {
                    int next=(y1+1)*n, k=z;
                    while(k<=z1 && (rows[next+k]&mask)==mask) k++;
                    if(k<=z1) break;
                    y1++;
                }
                for(int yy=y;yy<=y1;yy++)
                for(int zz=z;zz<=z1;zz++)
                    rows[yy*n+zz]=(ushort)(rows[yy*n+zz]&~mask);
                int o=count++*6;
                if(o==boxBuf.Length) System.Array.Resize(ref boxBuf,boxBuf.Length*2);
                boxBuf[o]=x; boxBuf[o+1]=y; boxBuf[o+2]=z;
                boxBuf[o+3]=end-1; boxBuf[o+4]=y1; boxBuf[o+5]=z1;
            }
        }
        return count;
    }

    void UpdateTerrain(int ch, TerrainChunk chunk, float vs, ColumnStore columns, bool kindsChanged,ulong coverage)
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
        bool moved=chunk.denseCount>0 && chunk.coverage!=coverage;
        bool full=relocated || kindsChanged || revision!=chunk.paneRevision;
        chunk.paneRevision=revision;
        var lo = relocated ? Vector3Int.zero : Vector3Int.one*n;
        var hi = relocated ? Vector3Int.one*(n-1) : -Vector3Int.one;
        // Точное сравнение и для прямых записей в сетку. Дым, огонь и вода
        // часто меняют ID, но оставляют весь набор твёрдых клеток на месте.
        var current=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,ulong>(cells);
        var saved=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,ulong>(new System.Span<byte>(chunk.materials));
        for (int j=0;j<current.Length;j++)
        {
            if (!full && current[j]==saved[j]) continue;
            for (int i=j*8;i<j*8+8;i++)
            {
                bool blocked=terrainKinds[cells[i]];
                if (!full && blocked==terrainKinds[chunk.materials[i]]) continue;
                bool solid=blocked || revision!=0 && w.PaneAt(w.ChunkBase(ch)+i);
                int row=i>>VoxelWorld.ChunkBits;
                ushort bit=(ushort)(1<<(i&VoxelWorld.ChunkMask));
                if (((chunk.rows[row]&bit)!=0)==solid) continue;
                chunk.rows[row]^=bit;
                if (relocated) continue;
                var cell=new Vector3Int(i%n,i/(n*n),i/n%n);
                lo=Vector3Int.Min(lo,cell);
                hi=Vector3Int.Max(hi,cell);
            }
            saved[j]=current[j];
        }
        if (hi.x<0 && !moved) return;
        chunk.coords = coords;
        var origin = new Vector3(x,y,z) * n;
        if (hi.x>=0)
        {
            var change = new Bounds();
            change.SetMinMax((origin + (Vector3)lo)*vs, (origin + (Vector3)hi + Vector3.one)*vs);
            terrainChanges.Add(change);
        }
        chunk.size = vs;
        int count;
        if (hi.x<0)
        {
            count=chunk.denseCount;
            System.Array.Copy(chunk.denseBoxes,boxBuf,count*6);
        }
        else
        {
            count=TerrainBoxes(chunk.rows);
            // Ровный пол оставляем целиком. Отбор окупается на изрешечённых стенах.
            chunk.denseCount=count>32 ? count : 0;
            if (chunk.denseCount>0)
            {
                if (chunk.denseBoxes==null || chunk.denseBoxes.Length<count*6)
                    chunk.denseBoxes=new int[Mathf.NextPowerOfTwo(count)*6];
                System.Array.Copy(boxBuf,chunk.denseBoxes,count*6);
            }
        }
        chunk.coverage=coverage;
        if (chunk.denseCount>0 && coverage!=ulong.MaxValue) count=ReachableBoxes(count,coverage);
        MatchTerrain(chunk,count,relocated);
        // Изменение формы составного коллайдера затрагивает весь Rigidbody.
        // При выгорании стены обновляем физику только её чанка.
        if (count>0 && chunk.root == null)
        {
            chunk.root = new GameObject("TerrainChunk");
            chunk.root.transform.SetParent(haloGo.transform, false);
            var rb = chunk.root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.automaticCenterOfMass = rb.automaticInertiaTensor = false;
        }
        int reused=0;
        for (int i = 0; i < count; i++)
        {
            var entry=chunk.boxes[i];
            if (!ReferenceEquals(entry.box,null)) continue;
            BoxCollider box;
            if (reused<changedTerrainBoxes.Count) box=changedTerrainBoxes[reused++];
            else if (chunk.spare.Count>0)
            {
                box=chunk.spare.Pop();
                spareBoxCount--;
            }
            else box=chunk.root.AddComponent<BoxCollider>();
            chunk.boxes[i]=(entry.range,box);
            int o = i * 6;
            var min = new Vector3(boxBuf[o], boxBuf[o+1], boxBuf[o+2]);
            var max = new Vector3(boxBuf[o+3]+1, boxBuf[o+4]+1, boxBuf[o+5]+1);
            var center = (origin + (min + max) * .5f) * vs;
            var size = (max - min) * vs;
            if (box.center != center) box.center = center;
            if (box.size != size) box.size = size;
            if (!box.enabled) box.enabled = true;
        }
        while (reused<changedTerrainBoxes.Count) RetireBox(chunk,changedTerrainBoxes[reused++]);
        changedTerrainBoxes.Clear();
    }

    void BuildHalo(ColumnStore columns)
    {
        float vs = wc.voxelSize;
        requiredChunks.Clear();
        foreach (var b in bodies)
            if (b.go != null) IncludeTerrain(b, vs);

        foreach(var sheet in clothSheets)
        {
            if(!sheet.falling || !sheet.rigidBody || !sheet.rigidBox.enabled)continue;
            var center=sheet.rigidBody.position+sheet.rigidBox.center;
            var end=center+sheet.rigidBody.linearVelocity*Time.fixedDeltaTime;
            var extent=sheet.rigidBox.size*.5f+Vector3.one*Mathf.Max(vs,haloMargin);
            IncludeTerrain(Vector3Int.FloorToInt((Vector3.Min(center,end)-extent)/vs),
                Vector3Int.FloorToInt((Vector3.Max(center,end)+extent)/vs));
        }

        expiredChunks.Clear();
        foreach (var pair in terrain)
            if (!requiredChunks.ContainsKey(pair.Key)) expiredChunks.Add(pair.Key);
        foreach (int ch in expiredChunks)
        {
            var chunk = terrain[ch];
            foreach (var entry in chunk.boxes) RetireBox(chunk,entry.box);
            chunk.boxes.Clear();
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
        foreach (var request in requiredChunks)
        {
            int ch=request.Key;
            if (!terrain.TryGetValue(ch, out var chunk))
            {
                chunk = spareChunks.Count > 0 ? spareChunks.Pop() : new TerrainChunk();
                terrain.Add(ch, chunk);
            }
            UpdateTerrain(ch, chunk, vs, columns, kindsChanged,request.Value);
            haloUsed += chunk.boxes.Count;
        }
        if (terrainChanges.Count == 0) return;
        foreach (var sheet in clothSheets)
        {
            if (!sheet.falling || !sheet.rigidBody || !sheet.rigidBody.IsSleeping()) continue;
            var bounds=sheet.rigidBox.bounds;
            bounds.Expand(4*Physics.defaultContactOffset);
            foreach (var change in terrainChanges)
            {
                if (!change.Intersects(bounds)) continue;
                sheet.rigidBody.WakeUp();
                break;
            }
        }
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
            // Падение листьев не зависит от того, попал ли ствол в кадр.
            RenderCrown(b,matrix,renderer);
            var box=new Bounds(matrix.GetColumn(3),BodyExtents(b,b.go.transform.rotation)*2);
            if (!b.emitting && !renderer.BodyVisible(box)) continue;
            bodyDmg.TryGetValue(b,out var wear);
            renderer.QueueBody(b.surface,matrix,b.vs,wc.voxelSize,wc.heightShade,wear,b.surfaceRevision,box,b.vox);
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

        long lostStart=PerfStats.Now();
        ProcessLost();
        PerfStats.bodyLossTicks+=PerfStats.Now()-lostStart;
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

        CollectFootprint(physicsStep:true);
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
        if(wc.Population?.Run==true) return;
        GUI.Label(new Rect(10, Screen.height - 28, 1400, 24),
            $"B — {spawnMaterial}, V — {spawnMaterial2}, C — вырезать, N — убрать | тел: " + bodies.Count
            + " | штамп: " + stampedNow + " | потеряно вокселей: " + lostTotal
            + " | гало: " + haloUsed + " | вытеснено песка: " + displacedCells + " | " + status);
        GUI.Label(new Rect(10, Screen.height - 52, 900, 24),
            "H — дверь, U — открыть, K — замок, J — ткань, Ctrl — присесть, F — пинок, движение + пробел — перелезть | " + mechanicsStatus);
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
