using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Отрисовка мира мешами по чанкам: в меш попадают только открытые грани, цвет задан в вершинах.
// Если в проекте есть шейдер CellAutomate/VoxelLit, мир освещается солнцем и получает тени;
// иначе используется шейдер без освещения с запечённым затенением граней.
public class VoxelRenderer
{
    // Сколько чанков пересобирать за кадр (остальные остаются грязными до следующих кадров)
    public int rebuildBudget = 4;

    readonly VoxelWorld w;
    readonly MaterialRegistry reg;

    Material mat;
    bool lit;
    Mesh[] meshes;
    int[] quadCount;
    float[] baseR, baseG, baseB, glow;
    int cursor;

    float lastVoxelSize = -1f;
    float lastHeightShade = -1f;

    public float voxelSize = 0.25f;
    public float heightShade = 1.5f;
    public bool shadows = true;

    // Общие буферы, чтобы не создавать мусор при пересборке
    static readonly List<Vector3> verts = new List<Vector3>(4096);
    static readonly List<Vector3> norms = new List<Vector3>(4096);
    static readonly List<Color32> cols = new List<Color32>(4096);
    static readonly List<int> tris = new List<int>(8192);
    readonly bool[] openBuf = new bool[6];

    const int ZS = 1 << VoxelWorld.ChunkBits;
    const int YS = 1 << (2 * VoxelWorld.ChunkBits);

    // Направления: 0 +X, 1 -X, 2 +Y, 3 -Y, 4 +Z, 5 -Z. Углы граней обходятся так, чтобы лицевая сторона смотрела наружу
    static readonly int[][] FaceCorner =
    {
        new[] { 1,0,0,  1,1,0,  1,1,1,  1,0,1 },
        new[] { 0,0,0,  0,0,1,  0,1,1,  0,1,0 },
        new[] { 0,1,0,  0,1,1,  1,1,1,  1,1,0 },
        new[] { 0,0,0,  1,0,0,  1,0,1,  0,0,1 },
        new[] { 0,0,1,  1,0,1,  1,1,1,  0,1,1 },
        new[] { 0,0,0,  0,1,0,  1,1,0,  1,0,0 },
    };
    static readonly int[] DX = { 1, -1, 0, 0, 0, 0 };
    static readonly int[] DY = { 0, 0, 1, -1, 0, 0 };
    static readonly int[] DZ = { 0, 0, 0, 0, 1, -1 };
    static readonly float[] FaceShade = { 0.88f, 0.66f, 1f, 0.5f, 0.8f, 0.72f };

    public VoxelRenderer(VoxelWorld world, MaterialRegistry registry)
    {
        w = world;
        reg = registry;
    }

    // Вызывать после каждой перестройки таблиц реестра
    public void Refresh(MaterialLibrary library)
    {
        int n = reg.n;

        if (mat == null)
        {
            Shader sh = Shader.Find("CellAutomate/VoxelLit");
            lit = sh != null;
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            mat = new Material(sh);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
        }

        baseR = new float[n]; baseG = new float[n]; baseB = new float[n]; glow = new float[n];
        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            baseR[i] = d.color.r; baseG[i] = d.color.g; baseB[i] = d.color.b;
            glow[i] = d.glow;
        }

        if (meshes == null || meshes.Length != w.chunkCount)
        {
            meshes = new Mesh[w.chunkCount];
            quadCount = new int[w.chunkCount];
            for (int c = 0; c < meshes.Length; c++)
            {
                var m = new Mesh();
                m.name = "Chunk " + c;
                m.MarkDynamic();
                meshes[c] = m;
            }
        }
        w.MarkAllDirty();
    }

    // Клетка пропускает взгляд: пустая или меньше целого вокселя
    bool OpenId(byte id)
    {
        return id == 0 || id >= reg.n || reg.size[id] < 1f;
    }

    bool Open(int x, int y, int z)
    {
        if (!w.In(x, y, z)) return true;
        return OpenId(w.g[w.Idx(x, y, z)]);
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

    void AddQuad(int d, float x0, float y0, float z0, float x1, float y1, float z1, Color32 c)
    {
        int b = verts.Count;
        var t = FaceCorner[d];
        float vs = voxelSize;
        var nrm = new Vector3(DX[d], DY[d], DZ[d]);
        for (int k = 0; k < 4; k++)
        {
            float px = t[k * 3] == 0 ? x0 : x1;
            float py = t[k * 3 + 1] == 0 ? y0 : y1;
            float pz = t[k * 3 + 2] == 0 ? z0 : z1;
            verts.Add(new Vector3(px * vs, py * vs, pz * vs));
            norms.Add(nrm);
            cols.Add(c);
        }
        tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
        tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
    }

    // Пересобрать меш одного чанка
    void Rebuild(int chunk)
    {
        var mesh = meshes[chunk];
        mesh.Clear();
        quadCount[chunk] = 0;
        if (!w.chunkLoaded[chunk]) return;

        verts.Clear(); norms.Clear(); cols.Clear(); tris.Clear();

        var g = w.g;
        float[] mass = w.mass;
        var kind = reg.kind;
        var size = reg.size;
        var vari = reg.vari;
        int n = reg.n;
        int sy = w.sy;

        int cx, cy, cz;
        w.ChunkCoords(chunk, out cx, out cy, out cz);
        int bx = cx << VoxelWorld.ChunkBits;
        int by = cy << VoxelWorld.ChunkBits;
        int bz = cz << VoxelWorld.ChunkBits;
        int ex = Mathf.Min(VoxelWorld.ChunkSize, w.sx - bx);
        int ey = Mathf.Min(VoxelWorld.ChunkSize, w.sy - by);
        int ez = Mathf.Min(VoxelWorld.ChunkSize, w.sz - bz);
        int baseI = chunk << VoxelWorld.ChunkShift;
        int quads = 0;

        for (int ly = 0; ly < ey; ly++)
            for (int lz = 0; lz < ez; lz++)
                for (int lx = 0; lx < ex; lx++)
                {
                    int i = baseI | (ly * YS) | (lz * ZS) | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n) continue;

                    int x = bx + lx, y = by + ly, z = bz + lz;
                    bool inner = lx > 0 && lx < VoxelWorld.ChunkMask && ly > 0 && ly < VoxelWorld.ChunkMask
                                 && lz > 0 && lz < VoxelWorld.ChunkMask;
                    if (inner)
                    {
                        openBuf[0] = OpenId(g[i + 1]);
                        openBuf[1] = OpenId(g[i - 1]);
                        openBuf[2] = OpenId(g[i + YS]);
                        openBuf[3] = OpenId(g[i - YS]);
                        openBuf[4] = OpenId(g[i + ZS]);
                        openBuf[5] = OpenId(g[i - ZS]);
                    }
                    else
                    {
                        for (int d = 0; d < 6; d++) openBuf[d] = Open(x + DX[d], y + DY[d], z + DZ[d]);
                    }

                    float sc = size[m];
                    bool liquid = kind[m] == MatKind.Liquid;
                    float h = sc;
                    float y0, y1;
                    if (liquid)
                    {
                        bool capped = openBuf[2] == false && y + 1 < sy && g[inner ? i + YS : w.Idx(x, y + 1, z)] == m;
                        h = capped ? 1f : Mathf.Clamp(mass[i], 0.12f, 1f);
                        y0 = y; y1 = y + h;
                    }
                    else
                    {
                        y0 = y + 0.5f - sc * 0.5f; y1 = y + 0.5f + sc * 0.5f;
                    }
                    float x0 = x + 0.5f - sc * 0.5f, x1 = x + 0.5f + sc * 0.5f;
                    float z0 = z + 0.5f - sc * 0.5f, z1 = z + 0.5f + sc * 0.5f;

                    bool full = sc >= 1f && (!liquid || h >= 1f);
                    bool hideClosed = full || (liquid && sc >= 1f);

                    // Цвет вокселя: оттенок материала, шум и высота
                    float noise = Hash(x, y, z);
                    float t = 0.5f + (noise - 0.5f) * vari[m] + ((y / (float)sy) - 0.3f) * heightShade;
                    float f = Mathf.Lerp(0.55f, 1.3f, Mathf.Clamp01(t));
                    // Без освещения свечение просто осветляет цвет; с освещением оно передаётся в альфу вершины
                    if (!lit) f *= (1f + glow[m] * 0.6f);
                    float r = baseR[m] * f, gg = baseG[m] * f, bb = baseB[m] * f;
                    byte alpha = lit ? (byte)Mathf.Clamp(glow[m] * 255f, 0f, 255f) : (byte)255;

                    for (int d = 0; d < 6; d++)
                    {
                        if (!openBuf[d] && hideClosed) continue;
                        float fs = lit ? 1f : FaceShade[d];
                        var c = new Color32(
                            (byte)Mathf.Clamp(r * fs * 255f, 0f, 255f),
                            (byte)Mathf.Clamp(gg * fs * 255f, 0f, 255f),
                            (byte)Mathf.Clamp(bb * fs * 255f, 0f, 255f), alpha);
                        AddQuad(d, x0, y0, z0, x1, y1, z1, c);
                        quads++;
                    }
                }

        quadCount[chunk] = quads;
        if (quads == 0) return;

        mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0, false);
        float vs = voxelSize;
        mesh.bounds = new Bounds(
            new Vector3((bx + ex * 0.5f) * vs, (by + ey * 0.5f) * vs, (bz + ez * 0.5f) * vs),
            new Vector3(ex * vs, ey * vs, ez * vs));
    }

    public void Render()
    {
        if (mat == null || meshes == null) return;

        if (voxelSize != lastVoxelSize || heightShade != lastHeightShade)
        {
            w.MarkAllDirty();
            lastVoxelSize = voxelSize;
            lastHeightShade = heightShade;
        }

        long t0 = PerfStats.Now();
        int rebuilt = 0;
        int cnt = w.chunkCount;
        int budget = Mathf.Max(1, rebuildBudget);
        for (int k = 0; k < cnt && rebuilt < budget; k++)
        {
            int c = (cursor + k) % cnt;
            if (!w.chunkDirty[c]) continue;
            Rebuild(c);
            w.chunkDirty[c] = false;
            rebuilt++;
            cursor = (c + 1) % cnt;
        }
        PerfStats.rebuildTicks += PerfStats.Now() - t0;
        PerfStats.chunksRebuilt += rebuilt;
        PerfStats.chunksTotal += cnt;

        long t1 = PerfStats.Now();
        var rp = new RenderParams(mat);
        rp.shadowCastingMode = (lit && shadows) ? ShadowCastingMode.On : ShadowCastingMode.Off;
        rp.receiveShadows = lit;
        int faces = 0;
        for (int c = 0; c < cnt; c++)
        {
            if (quadCount[c] == 0) continue;
            Graphics.RenderMesh(rp, meshes[c], 0, Matrix4x4.identity);
            faces += quadCount[c];
        }
        PerfStats.cubes += faces;
        PerfStats.flushTicks += PerfStats.Now() - t1;
    }
}