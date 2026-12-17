using UnityEngine;

public class VoxelRenderer
{
    const int S = 8;
    const int BATCH = 1000;

    class ChunkCache
    {
        public Matrix4x4[][] a;
        public int[] c;
        public ChunkCache(int keys) { a = new Matrix4x4[keys][]; c = new int[keys]; }
    }

    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly Mesh cube;

    Material[] mats;
    Matrix4x4[][] buf;
    int[] cnt;
    ChunkCache[] cc;

    float lastVoxelSize = -1f;
    float lastHeightShade = -1f;

    public float voxelSize = 0.25f;
    public float heightShade = 1.5f;
    public bool shadows = true;

    // Не рисовать и не пересобирать чанки вне поля зрения камеры (при включённых тенях не применяется)
    public bool cullChunks = true;

    // Поля оставлены для совместимости с WorldController (в этой версии рендера не используются)
    public int rebuildBudget = 4;
    public float rebuildMs = 6f;

    // Габариты чанков в мировых координатах и признак видимости в текущем кадре
    Bounds[] chunkBounds;
    bool[] visible;
    float boundsVoxelSize = -1f;
    readonly Plane[] planes = new Plane[6];

    public VoxelRenderer(VoxelWorld world, MaterialRegistry registry)
    {
        w = world;
        reg = registry;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);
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

        if (cc == null || cc.Length != w.chunkCount || cc[0].c.Length != mats.Length)
        {
            cc = new ChunkCache[w.chunkCount];
            for (int c = 0; c < cc.Length; c++) cc[c] = new ChunkCache(mats.Length);
        }
        w.MarkAllDirty();
    }

    bool Open(int x, int y, int z)
    {
        if (!w.In(x, y, z)) return true;
        byte id = w.g[w.Idx(x, y, z)];
        return id == 0 || reg.size[id] < 1f;
    }

    static float Hash(int x, int y, int z)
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
        long t0 = PerfStats.Now();
        var rp = new RenderParams(mats[k]);
        rp.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On
                                       : UnityEngine.Rendering.ShadowCastingMode.Off;
        rp.receiveShadows = shadows;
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

    // Пометить, какие чанки видит камера в этом кадре
    void UpdateVisibility()
    {
        if (chunkBounds == null || chunkBounds.Length != w.chunkCount || boundsVoxelSize != voxelSize)
            BuildBounds();

        Camera cam = cullChunks && !shadows ? Camera.main : null;
        if (cam == null)
        {
            for (int c = 0; c < visible.Length; c++) visible[c] = true;
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        for (int c = 0; c < visible.Length; c++)
            visible[c] = w.chunkLoaded[c] && GeometryUtility.TestPlanesAABB(planes, chunkBounds[c]);
    }

    // Пересобрать кэш матриц одного чанка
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

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int bx = cx << VoxelWorld.ChunkBits;
        int by = cy << VoxelWorld.ChunkBits;
        int bz = cz << VoxelWorld.ChunkBits;
        int ex = Mathf.Min(VoxelWorld.ChunkSize, sx - bx);
        int ey = Mathf.Min(VoxelWorld.ChunkSize, sy - by);
        int ez = Mathf.Min(VoxelWorld.ChunkSize, sz - bz);
        int baseI = chunk << VoxelWorld.ChunkShift;

        for (int ly = 0; ly < ey; ly++)
            for (int lz = 0; lz < ez; lz++)
                for (int lx = 0; lx < ex; lx++)
                {
                    int i = baseI | (ly << (2 * VoxelWorld.ChunkBits)) | (lz << VoxelWorld.ChunkBits) | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n) continue;
                    int x = bx + lx, y = by + ly, z = bz + lz;
                    if (!(Open(x + 1, y, z) || Open(x - 1, y, z) || Open(x, y + 1, z) ||
                          Open(x, y - 1, z) || Open(x, y, z + 1) || Open(x, y, z - 1))) continue;

                    float noise = Hash(x, y, z);
                    float t = 0.5f + (noise - 0.5f) * vari[m] + ((y / (float)sy) - 0.3f) * heightShade;
                    int s = Mathf.Clamp(Mathf.RoundToInt(t * (S - 1)), 0, S - 1);
                    int k = m * S + s;

                    float sc = size[m];
                    float h = sc;
                    if (kind[m] == MatKind.Liquid)
                    {
                        bool capped = y + 1 < sy && g[w.Idx(x, y + 1, z)] == m;
                        h = capped ? 1f : Mathf.Clamp(mass[i], 0.12f, 1f);
                    }
                    Vector3 pos = new Vector3(x + 0.5f, y + (kind[m] == MatKind.Liquid ? h * 0.5f : 0.5f), z + 0.5f) * voxelSize;
                    Vector3 scl = new Vector3(sc, h, sc) * voxelSize;

                    var arr = cache.a[k];
                    int cn = cache.c[k];
                    if (arr == null) { arr = new Matrix4x4[64]; cache.a[k] = arr; }
                    else if (cn == arr.Length) { System.Array.Resize(ref arr, cn * 2); cache.a[k] = arr; }
                    arr[cn] = Matrix4x4.TRS(pos, Quaternion.identity, scl);
                    cache.c[k] = cn + 1;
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
        int rebuilt = 0;
        for (int c = 0; c < w.chunkCount; c++)
        {
            if (w.chunkDirty[c] && visible[c])
            {
                Rebuild(c);
                w.chunkDirty[c] = false;
                rebuilt++;
            }
        }
        PerfStats.rebuildTicks += PerfStats.Now() - t0;
        PerfStats.chunksRebuilt += rebuilt;
        PerfStats.chunksTotal += w.chunkCount;

        int keys = mats.Length;
        for (int k = 0; k < keys; k++)
        {
            for (int c = 0; c < cc.Length; c++)
            {
                if (!visible[c]) continue;
                int cn = cc[c].c[k];
                if (cn == 0) continue;
                var src = cc[c].a[k];
                if (buf[k] == null) buf[k] = new Matrix4x4[BATCH];
                int off = 0;
                while (off < cn)
                {
                    int take = Mathf.Min(BATCH - cnt[k], cn - off);
                    System.Array.Copy(src, off, buf[k], cnt[k], take);
                    cnt[k] += take;
                    off += take;
                    if (cnt[k] == BATCH) Flush(k);
                }
            }
            Flush(k);
        }
    }
}