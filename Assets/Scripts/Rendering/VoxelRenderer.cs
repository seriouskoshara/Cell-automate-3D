using UnityEngine;

public class VoxelRenderer
{
    const int S = 8;
    const int BATCH = 1000;
    // Воздух не рисуется: его первый ключ используем для всех смесей.
    const int MixedKey = 0;
    const int MixedBatch = 500;
    static readonly int LiquidTint = Shader.PropertyToID("_LiquidTint");

    class ChunkCache
    {
        public Matrix4x4[][] a;
        public int[] c;
        public Vector4[] tints;
        public ChunkCache(int keys) { a = new Matrix4x4[keys][]; c = new int[keys]; }
    }

    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly Mesh cube;

    Material[] mats;
    Matrix4x4[][] buf;
    int[] cnt;
    ChunkCache[] cc;
    Vector4[] palette;
    readonly Vector4[] tintBatch = new Vector4[MixedBatch];
    readonly MaterialPropertyBlock liquidProps = new MaterialPropertyBlock();

    float lastVoxelSize = -1f;
    float lastHeightShade = -1f;

    public float voxelSize = 0.25f;
    public float heightShade = 1.5f;
    public bool shadows = true;

    // Не рисовать и не пересобирать чанки вне поля зрения камеры.
    // При включённых тенях область отсечения расширяется в сторону источника света.
    public bool cullChunks = true;

    // Параллельная пересборка грязных чанков. rebuildThreads: 0 = автоматически (не более 8)
    public bool parallelRebuild = true;
    public int rebuildThreads = 0;

    // Поля оставлены для совместимости с WorldController (в этой версии рендера не используются)
    public int rebuildBudget = 4;
    public float rebuildMs = 6f;

    // Габариты чанков в мировых координатах и признак видимости в текущем кадре
    Bounds[] chunkBounds;
    bool[] visible;
    float boundsVoxelSize = -1f;
    readonly Plane[] planes = new Plane[6];

    // Направленный свет для расчёта области теней
    Light sun;
    int sunSearchFrame = -1000;

    // Таблица "клетка не закрывает соседа" по ID материала.
    // Заполняется один раз перед пересборкой, во время пересборки только читается
    readonly bool[] openTab = new bool[256];

    // Список чанков для пересборки в этом кадре и параллельное тело цикла
    readonly int[] dirtyList;
    readonly System.Action<int> rebuildBody;
    readonly System.Threading.Tasks.ParallelOptions popt = new System.Threading.Tasks.ParallelOptions();

    public VoxelRenderer(VoxelWorld world, MaterialRegistry registry)
    {
        w = world;
        reg = registry;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);

        dirtyList = new int[w.chunkCount];
        rebuildBody = k => Rebuild(dirtyList[k]);
    }

    // Вызывать после каждой перестройки таблиц реестра
    public void Refresh(MaterialLibrary library)
    {
        int n = reg.n;
        if (mats == null || mats.Length != n * S)
        {
            if (mats != null) foreach (var m in mats) if (m != null) Object.Destroy(m);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            Shader liquidShader = Resources.Load<Shader>("VoxelLiquid");
            mats = new Material[n * S];
            palette = new Vector4[mats.Length];
            for (int k = 0; k < mats.Length; k++)
            {
                mats[k] = new Material(k == MixedKey ? liquidShader : sh);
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
                palette[i * S + s] = new Vector4(c.r, c.g, c.b, Mathf.Max(0f, d.glow));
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

        if (cc == null || cc.Length != w.chunkCount || cc[0].c.Length != mats.Length)
        {
            cc = new ChunkCache[w.chunkCount];
            for (int c = 0; c < cc.Length; c++) cc[c] = new ChunkCache(mats.Length);
        }
        w.MarkAllDirty();
    }

    // Медленный путь: проверка с границами мира (для клеток на краю чанка), вертикальные соседи
    bool Open(int x, int y, int z)
    {
        if (!w.In(x, y, z)) return true;
        return openTab[w.g[w.Idx(x, y, z)]];
    }

    // Медленный путь для горизонтальных соседей: открытым считается и жидкость, нарисованная ниже полной клетки
    bool OpenSide(int x, int y, int z)
    {
        if (!w.In(x, y, z)) return true;
        return SideOpen(w.Idx(x, y, z), y);
    }

    // Сосед j (на высоте y) по горизонтали не закрывает грань: воздух или жидкость ниже полной клетки.
    // Иначе на ступеньке воды клетка выше соседа не рисовалась, и вместо боковой грани была дыра
    bool SideOpen(int j, int y)
    {
        byte t = w.g[j];
        if (openTab[t]) return true;
        if (t >= reg.n || reg.kind[t] != MatKind.Liquid) return false;
        return LiquidSystem.Height(w.mass[j]) < 1f && !Capped(j, y);
    }

    // Любая жидкость сверху закрывает поверхность, в том числе в соседнем чанке.
    bool Capped(int i, int y)
    {
        if (y + 1 >= w.sy) return false;
        int above;
        if ((y & VoxelWorld.ChunkMask) != VoxelWorld.ChunkMask)
            above = i + (1 << (2 * VoxelWorld.ChunkBits));
        else
        {
            w.Coords(i, out int x, out _, out int z);
            above = w.Idx(x, y + 1, z);
        }
        byte t = w.g[above];
        return t < reg.n && reg.kind[t] == MatKind.Liquid;
    }

    Vector4 MixedTint(int i, int shade)
    {
        var mix = w.Mixture(i);
        Vector4 tint = Vector4.zero;
        for (int k = 0; k < mix.Count; k++)
            tint += palette[mix.Id(k) * S + shade] * mix.Volume(k);
        return mix.Total > 0f ? tint / mix.Total : palette[w.g[i] * S + shade];
    }

    internal static float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791);
            h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
            return (h & 1023u) / 1023f;
        }
    }

    static int Shade(float noise, float variation, float relativeHeight, float strength)
    {
        // Оставляем место для разброса оттенков даже у верхней и нижней границ мира.
        float margin = variation * 0.5f;
        float brightness = Mathf.Clamp(0.5f + (relativeHeight - 0.3f) * strength, margin, 1f - margin);
        float t = brightness + (noise - 0.5f) * variation;
        return Mathf.Clamp(Mathf.RoundToInt(t * (S - 1)), 0, S - 1);
    }

    internal struct BodyVoxel
    {
        public Vector3 center;
        public byte material;
        public float noise;
    }

    internal void QueueBody(BodyVoxel[] surface, Matrix4x4 transform, float step, float worldStep, float strength)
    {
        if (mats == null) return;
        foreach (var voxel in surface)
        {
            int id = voxel.material;
            if (id >= mats.Length / S) continue;
            var center = transform.MultiplyPoint3x4(voxel.center);
            float y = center.y / worldStep - 0.5f;
            int k = id * S + Shade(voxel.noise, reg.vari[id], y / w.sy, strength);
            var matrix = transform * Matrix4x4.Scale(Vector3.one * (step * reg.size[id]));
            matrix.SetColumn(3, new Vector4(center.x, center.y, center.z, 1f));
            if (buf[k] == null) buf[k] = new Matrix4x4[BATCH];
            buf[k][cnt[k]++] = matrix;
            if (cnt[k] == BATCH) Flush(k);
        }
    }

    internal void FlushBodies()
    {
        if (cnt == null) return;
        for (int k = S; k < cnt.Length; k++) Flush(k);
    }

    void Flush(int k)
    {
        if (cnt[k] == 0) return;
        long t0 = PerfStats.Now();
        var rp = new RenderParams(mats[k]);
        rp.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On
                                       : UnityEngine.Rendering.ShadowCastingMode.Off;
        rp.receiveShadows = shadows;
        if (k == MixedKey)
        {
            liquidProps.SetVectorArray(LiquidTint, tintBatch);
            rp.matProps = liquidProps;
        }
        Graphics.RenderMeshInstanced(rp, cube, 0, buf[k], cnt[k]);
        PerfStats.cubes += cnt[k];
        cnt[k] = 0;
        PerfStats.flushTicks += PerfStats.Now() - t0;
    }

    // Габариты чанков (пересчитываются при смене размера вокселя)
    void BuildBounds()
    {
        int cntC = w.chunkCount;
        if (chunkBounds == null || chunkBounds.Length != cntC)
        {
            chunkBounds = new Bounds[cntC];
            visible = new bool[cntC];
        }
        float vs = voxelSize;
        for (int c = 0; c < cntC; c++)
        {
            int cx, cy, cz;
            w.ChunkCoords(c, out cx, out cy, out cz);
            int bx = cx << VoxelWorld.ChunkBits;
            int by = cy << VoxelWorld.ChunkBits;
            int bz = cz << VoxelWorld.ChunkBits;
            int ex = Mathf.Min(VoxelWorld.ChunkSize, w.sx - bx);
            int ey = Mathf.Min(VoxelWorld.ChunkSize, w.sy - by);
            int ez = Mathf.Min(VoxelWorld.ChunkSize, w.sz - bz);
            // Запас в 1 воксель: кубы чуть выходят за границы клетки
            var center = new Vector3((bx + ex * 0.5f) * vs, (by + ey * 0.5f) * vs, (bz + ez * 0.5f) * vs);
            var sizeV = new Vector3(ex + 2f, ey + 2f, ez + 2f) * vs;
            chunkBounds[c] = new Bounds(center, sizeV);
        }
        boundsVoxelSize = vs;
    }

    // Найти направленный свет (поиск не чаще раза в ~120 кадров, пока свет не найден)
    Light FindSun()
    {
        if (sun != null) return sun;
        if (Time.frameCount - sunSearchFrame < 120) return null;
        sunSearchFrame = Time.frameCount;
        sun = RenderSettings.sun;
        if (sun == null)
        {
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            foreach (var l in lights)
                if (l != null && l.type == LightType.Directional && l.enabled) { sun = l; break; }
        }
        return sun;
    }

    // Пометить, какие чанки видит камера в этом кадре (с учётом теней от невидимых чанков)
    void UpdateVisibility()
    {
        if (chunkBounds == null || chunkBounds.Length != w.chunkCount || boundsVoxelSize != voxelSize)
            BuildBounds();

        Camera cam = cullChunks ? Camera.main : null;

        bool sweepShadows = false;
        Vector3 sweep = Vector3.zero;
        if (cam != null && shadows)
        {
            Light l = FindSun();
            if (l != null && l.shadows != LightShadows.None)
            {
                Vector3 fwd = l.transform.forward;
                float down = -fwd.y;
                if (down < 0.1f) cam = null;
                else
                {
                    float len = Mathf.Min(w.sy * voxelSize / down, w.sy * voxelSize * 6f);
                    sweep = -fwd * len;
                    sweepShadows = true;
                }
            }
        }

        if (cam == null)
        {
            for (int c = 0; c < visible.Length; c++) visible[c] = true;
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        for (int c = 0; c < visible.Length; c++)
        {
            if (!w.chunkLoaded[c]) { visible[c] = false; continue; }
            Bounds b = chunkBounds[c];
            if (sweepShadows)
            {
                b.Encapsulate(b.min + sweep);
                b.Encapsulate(b.max + sweep);
            }
            visible[c] = GeometryUtility.TestPlanesAABB(planes, b);
        }
    }

    // Таблица "клетка не закрывает соседа": заполняется один раз перед пересборкой
    void FillOpenTab()
    {
        var size = reg.size;
        int n = reg.n;
        for (int q = 0; q < 256; q++) openTab[q] = q == 0 || (q < n && size[q] < 1f);
    }

    // Пересобрать кэш матриц одного чанка.
    // Можно вызывать из разных потоков для разных чанков: пишет только в cc[chunk],
    // читает мир, реестр и openTab (последний не меняется во время пересборки).
    void Rebuild(int chunk)
    {
        var cache = cc[chunk];
        System.Array.Clear(cache.c, 0, cache.c.Length);

        var g = w.g;
        float[] mass = w.mass;
        var kind = reg.kind;
        var size = reg.size;
        var vari = reg.vari;
        int n = reg.n;
        int sx = w.sx, sy = w.sy, sz = w.sz;
        float vs = voxelSize;
        float hs = heightShade;

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int bx = cx << VoxelWorld.ChunkBits;
        int by = cy << VoxelWorld.ChunkBits;
        int bz = cz << VoxelWorld.ChunkBits;
        int ex = Mathf.Min(VoxelWorld.ChunkSize, sx - bx);
        int ey = Mathf.Min(VoxelWorld.ChunkSize, sy - by);
        int ez = Mathf.Min(VoxelWorld.ChunkSize, sz - bz);
        int baseI = chunk << VoxelWorld.ChunkShift;

        int strideZ = 1 << VoxelWorld.ChunkBits;
        int strideY = 1 << (2 * VoxelWorld.ChunkBits);

        for (int ly = 0; ly < ey; ly++)
            for (int lz = 0; lz < ez; lz++)
            {
                int rowBase = baseI | (ly << (2 * VoxelWorld.ChunkBits)) | (lz << VoxelWorld.ChunkBits);
                bool rowInner = ly > 0 && ly < ey - 1 && lz > 0 && lz < ez - 1;
                for (int lx = 0; lx < ex; lx++)
                {
                    int i = rowBase | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n) continue;

                    int x = bx + lx, y = by + ly, z = bz + lz;

                    bool exposed;
                    if (rowInner && lx > 0 && lx < ex - 1)
                    {
                        // Все шесть соседей в этом же чанке; сверху и снизу вертикальные, по сторонам горизонтальные
                        exposed = openTab[g[i + strideY]] || openTab[g[i - strideY]]
                               || SideOpen(i + 1, y) || SideOpen(i - 1, y)
                               || SideOpen(i + strideZ, y) || SideOpen(i - strideZ, y);
                    }
                    else
                    {
                        exposed = Open(x, y + 1, z) || Open(x, y - 1, z)
                               || OpenSide(x + 1, y, z) || OpenSide(x - 1, y, z)
                               || OpenSide(x, y, z + 1) || OpenSide(x, y, z - 1);
                    }
                    if (!exposed) continue;

                    float noise = Hash(x, y, z);
                    int s = Shade(noise, vari[m], y / (float)sy, hs);
                    int k = m * S + s;

                    float sc = size[m];
                    float h = sc;
                    bool liquid = kind[m] == MatKind.Liquid;
                    if (liquid)
                    {
                        h = Capped(i, y) ? 1f : LiquidSystem.Height(mass[i]);
                        if (h <= 0f) continue;
                        if (w.IsMixed(i)) k = MixedKey;
                    }

                    var mat = new Matrix4x4();
                    mat.m00 = sc * vs;
                    mat.m11 = h * vs;
                    mat.m22 = sc * vs;
                    mat.m33 = 1f;
                    mat.m03 = (x + 0.5f) * vs;
                    mat.m13 = (y + (liquid ? h * 0.5f : 0.5f)) * vs;
                    mat.m23 = (z + 0.5f) * vs;

                    var arr = cache.a[k];
                    int cn = cache.c[k];
                    if (arr == null) { arr = new Matrix4x4[64]; cache.a[k] = arr; }
                    else if (cn == arr.Length) { System.Array.Resize(ref arr, cn * 2); cache.a[k] = arr; }
                    if (k == MixedKey)
                    {
                        if (cache.tints == null || cache.tints.Length < arr.Length)
                            System.Array.Resize(ref cache.tints, arr.Length);
                        cache.tints[cn] = MixedTint(i, s);
                    }
                    arr[cn] = mat;
                    cache.c[k] = cn + 1;
                }
            }
    }

    public void Render()
    {
        if (mats == null) return;

        if (voxelSize != lastVoxelSize || heightShade != lastHeightShade)
        {
            w.MarkAllDirty();
            lastVoxelSize = voxelSize;
            lastHeightShade = heightShade;
        }

        UpdateVisibility();

        // Пересобираем только видимые грязные чанки; невидимые остаются грязными до появления в кадре
        long t0 = PerfStats.Now();
        int dn = 0;
        for (int c = 0; c < w.chunkCount; c++)
            if (w.chunkDirty[c] && visible[c]) dirtyList[dn++] = c;

        if (dn > 0)
        {
            FillOpenTab();
            if (parallelRebuild && dn >= 4)
            {
                int thr = rebuildThreads > 0 ? rebuildThreads : Mathf.Min(8, System.Environment.ProcessorCount);
                popt.MaxDegreeOfParallelism = Mathf.Max(1, thr);
                System.Threading.Tasks.Parallel.For(0, dn, popt, rebuildBody);
            }
            else
            {
                for (int k = 0; k < dn; k++) Rebuild(dirtyList[k]);
            }
            for (int k = 0; k < dn; k++) w.chunkDirty[dirtyList[k]] = false;
        }
        PerfStats.rebuildTicks += PerfStats.Now() - t0;
        PerfStats.chunksRebuilt += dn;
        PerfStats.chunksTotal += w.chunkCount;

        int keys = mats.Length;
        for (int k = 0; k < keys; k++)
        {
            int batch = k == MixedKey ? MixedBatch : BATCH;
            for (int c = 0; c < cc.Length; c++)
            {
                if (!visible[c]) continue;
                int cn = cc[c].c[k];
                if (cn == 0) continue;
                var src = cc[c].a[k];
                if (buf[k] == null) buf[k] = new Matrix4x4[batch];
                int off = 0;
                while (off < cn)
                {
                    int take = Mathf.Min(batch - cnt[k], cn - off);
                    System.Array.Copy(src, off, buf[k], cnt[k], take);
                    if (k == MixedKey) System.Array.Copy(cc[c].tints, off, tintBatch, cnt[k], take);
                    cnt[k] += take;
                    off += take;
                    if (cnt[k] == batch) Flush(k);
                }
            }
            Flush(k);
        }
    }
}
