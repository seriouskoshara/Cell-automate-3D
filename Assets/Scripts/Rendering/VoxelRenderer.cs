using UnityEngine;
using System.Collections.Generic;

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
        public bool hasCubes, hasSurfaceData;
        public Matrix4x4[][] a;
        public int[] c;
        // В конце пакета жидкости лежат экземпляры с одной верхней гранью.
        public int[] tops;
        public Vector4[] tints, mixOptics;
        public (ushort local, byte shade)[] mixedCells;
        public Vector4[][] wear;
        public List<Emitter> emitters;
        public Vector4[][] corners;
        public ChunkShadow shadow;
        public ChunkCache(int keys) { a = new Matrix4x4[keys][]; c = new int[keys]; }
    }

    struct Emitter
    {
        public Vector3 position;
        public int id;
        public float score;
    }

    readonly Light[] lights = new Light[32];
    readonly Emitter[] selected = new Emitter[32];
    readonly bool[] transmitting = new bool[256];
    readonly Vector4[] emission = new Vector4[256];
    Vector3 eye;
    int budget, count;
    public void BeginLights(Camera camera, int limit)
    {
        eye = camera.transform.position;
        budget = Mathf.Clamp(limit, 0, lights.Length);
        count = 0;
    }

    // One representative per local cluster. Keep the brightest nearby sources.
    void Offer(Emitter e)
    {
        if (budget == 0) return;
        float unit = voxelSize * voxelSize;
        e.score = emission[e.id].w / (64 * unit + (eye - e.position).sqrMagnitude);
        int slot = count, weakest = 0;
        for (int i = 0; i < count; i++)
        {
            if ((selected[i].position - e.position).sqrMagnitude < 16 * unit)
            {
                if (selected[i].score >= e.score) return;
                slot = i;
                break;
            }
            if (selected[i].score < selected[weakest].score) weakest = i;
        }
        if (slot == budget)
        {
            if (selected[weakest].score >= e.score) return;
            slot = weakest;
        }
        if (slot == count) count++;
        selected[slot] = e;
    }

    internal void ProjectileLight(Vector3 cell, byte body, byte effect)
    {
        int id = emission[body].w >= emission[effect].w ? body : effect;
        if (emission[id].w > 0) Offer(new Emitter { position = cell * voxelSize, id = id });
    }

    Vector4 impact;
    float age = 2;
    Light flash;
    static readonly int ImpactId = Shader.PropertyToID("_CellImpact");
    static readonly int AgeId = Shader.PropertyToID("_CellImpactAge");

    internal void Impact(Vector4 hit)
    {
        age += Time.deltaTime;
        if (hit.w > 0)
        {
            impact = hit * voxelSize;
            age = 0;
        }
        Shader.SetGlobalVector(ImpactId, age < 1 ? impact : Vector4.zero);
        Shader.SetGlobalFloat(AgeId,age);
        if (age >= .16f || budget == 0)
        {
            if (flash) flash.enabled = false;
            return;
        }
        budget--;
        if (!flash) flash = new GameObject("Impact light").AddComponent<Light>();
        flash.type = LightType.Point;
        flash.transform.position = (Vector3)impact;
        flash.color = new Color(1,.52f,.18f);
        flash.range = impact.w*4;
        flash.intensity = impact.w*impact.w*14*(1-age/.16f);
        flash.enabled = true;
    }

    public void EndLights()
    {
        for (int i = 0; i < lights.Length; i++)
        {
            if (i >= count)
            {
                if (lights[i]) lights[i].enabled = false;
                continue;
            }
            if (!lights[i]) lights[i] = new GameObject("Material light").AddComponent<Light>();
            Light l = lights[i];
            Vector4 c = emission[selected[i].id];
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.transform.position = selected[i].position;
            l.color = new Color(c.x,c.y,c.z);
            l.range = voxelSize * 10;
            l.intensity = 18 * voxelSize * voxelSize * c.w;
            l.enabled = true;
        }
    }

    readonly float[] parting = new float[256];
    readonly Vector4[] optics = new Vector4[256];
    readonly Vector4[] opticsBatch = new Vector4[MixedBatch];
    static readonly int LiquidOptics = Shader.PropertyToID("_LiquidOptics");
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly Mesh cube, waterTop;
    readonly GridLighting lighting;
    readonly BreakDust dust = new BreakDust();
    FreeParticles particles;
    RenderOptions settings;
    readonly bool[] fullBlock = new bool[256];
    bool mergeShadows, drawingGrid, joinBlocks;
    Material caster;
    Mesh rounded;
    float lastRadius;
    bool useGrid;
    bool[] curvedBatch, hasWear;
    Vector4[][] wearBatch;
    readonly MaterialPropertyBlock wearProps = new MaterialPropertyBlock();
    internal int drawn, curved;

    public void Configure(RenderOptions options, FreeParticles fp, float daylight = 1)
    {
        settings = options;
        particles = fp;
        cullChunks = options.frustumCulling;
        useGrid = lighting.Update(options,voxelSize,daylight,Time.unscaledTime);
        Shader.SetGlobalVector("_VoxelQuality", new Vector4(options.cracks,options.scorch,
            options.surfaceDetail ? 0 : 1,options.refraction ? 0 : 1));
        Shader.SetGlobalInt("_VolumeSamples",Mathf.Clamp(options.volumeSamples,2,8));
        float radius = Mathf.Clamp(options.radius,.01f,.25f);
        if (options.rounded && (!rounded || lastRadius != radius))
        {
            if (rounded) Object.Destroy(rounded);
            lastRadius = radius;
            rounded = RoundedBlock.Build(radius);
        }
    }

    internal void ResetEffects() { dust.Clear(); age=2; }

    internal void Suspend()
    {
        Shader.SetGlobalVector(ViewCut,Vector4.zero);
        lighting.Dispose();
        useGrid = false;
        Shader.SetGlobalVector("_LightResponse",Vector4.zero);
        Shader.SetGlobalVector("_VoxelQuality",Vector4.zero);
        Shader.SetGlobalInt("_VolumeSamples",0);
        foreach (var light in lights) if (light) light.enabled = false;
        if (flash) flash.enabled = false;
    }

    bool Near(int k, float distanceSquared)
    {
        if (settings == null || !settings.rounded || !rounded || k == MixedKey) return false;
        var kind = reg.kind[k/S];
        return (kind == MatKind.Solid || kind == MatKind.Plant || kind == MatKind.Powder) &&
            distanceSquared < settings.roundDistance * settings.roundDistance;
    }

    void SelectMesh(int k, bool near)
    {
        if (curvedBatch[k] == near) return;
        Flush(k);
        curvedBatch[k] = near;
    }

    void AddWear(int k, int start, Vector4 value)
    {
        wearBatch[k] ??= new Vector4[BATCH];
        wearBatch[k][start] = value;
        hasWear[k] = true;
    }

    Material[] mats;
    Matrix4x4[][] buf;
    int[] cnt;
    ChunkCache[] cc;
    Vector4[] palette;
    readonly Vector4[] cornerBatch = new Vector4[MixedBatch];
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
    bool[] visible, shadowOnly;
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
        ViewLimit = world.sy;
        lighting = new GridLighting(world);
        reg = registry;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        waterTop = TopFace(cube);
        Object.Destroy(tmp);

        dirtyList = new int[w.chunkCount];
        rebuildBody = k => Rebuild(dirtyList[k]);
    }

    // Оставляем UV, касательные и диагональ штатного куба. ShapeCell в шейдере
    // получает те же вершины, что и у соседнего полного куба на берегу.
    static Mesh TopFace(Mesh source)
    {
        if (!source.isReadable) return source;
        var normals = source.normals;
        var indices = source.triangles;
        var face = new List<int>(6);
        for (int i = 0; i < indices.Length; i++)
            if (normals[indices[i]].y > .99f) face.Add(indices[i]);
        if (face.Count != 6) return source;
        var mesh = Object.Instantiate(source);
        mesh.name = "Water surface";
        mesh.SetTriangles(face, 0, false);
        return mesh;
    }

    // Вызывать после каждой перестройки таблиц реестра
    public void Refresh(MaterialLibrary library)
    {
        int n = reg.n;
        lighting.Refresh(library);
        VillagePalette.Bind();
        System.Array.Clear(fullBlock, 0, fullBlock.Length);
        caster = null;
        if (mats == null || mats.Length != n * S)
        {
            if (mats != null) foreach (var m in mats) if (m != null) Object.Destroy(m);
            Shader liquidShader = Resources.Load<Shader>("VoxelLiquid");
            mats = new Material[n * S];
            palette = new Vector4[mats.Length];
            for (int k = 0; k < mats.Length; k++)
            {
                mats[k] = new Material(liquidShader);
                mats[k].enableInstancing = true;
                if (k == MixedKey) mats[k].EnableKeyword("_MIXED_TINT");
            }
            buf = new Matrix4x4[n * S][];
            cnt = new int[n * S];
            curvedBatch = new bool[n*S];
            hasWear = new bool[n*S];
            wearBatch = new Vector4[n*S][];
        }

        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            emission[i] = new Vector4(d.color.r,d.color.g,d.color.b,d.glow);
            transmitting[i] = d.transmission > 0;
            fullBlock[i] = !transmitting[i] && reg.size[i] == 1f &&
                (d.kind == MatKind.Solid || d.kind == MatKind.Powder);
            if (fullBlock[i] && !caster) caster = mats[i*S];
            optics[i] = new Vector4(Mathf.Clamp01(d.transmission), 1-Mathf.Clamp01(d.roughness),
                d.pattern == SurfacePattern.Ripples ? Mathf.Clamp01(d.detail) : 0, Mathf.Clamp01(d.metallic));
            parting[i] = d.kind == MatKind.Plant && d.passThrough ? Mathf.Clamp01(d.parting) : 0;
            for (int s = 0; s < S; s++)
            {
                float f = Mathf.Lerp(0.55f, 1.3f, s / (float)(S - 1));
                Color c = new Color(d.color.r * f, d.color.g * f, d.color.b * f, 1f);
                palette[i * S + s] = new Vector4(c.r, c.g, c.b, Mathf.Max(0f, d.glow));
                var m = mats[i * S + s];
                ApplySurface(m, d, c, s);
            }
        }

        var mixed = mats[MixedKey];
        mixed.renderQueue = 3000;
        mixed.EnableKeyword("_CELL_CLEAR");
        mixed.SetShaderPassEnabled("ShadowCaster", false);
        if (cc == null || cc.Length != w.chunkCount || cc[0].c.Length != mats.Length)
        {
            if (cc != null) foreach (var cache in cc) cache.shadow?.Dispose();
            cc = new ChunkCache[w.chunkCount];
            for (int c = 0; c < cc.Length; c++) cc[c] = new ChunkCache(mats.Length);
        }
        w.MarkAllDirty();
    }

    internal static void ApplySurface(Material m, MatDef d, Color c, int s)
    {
        bool transparent = d.transmission > 0;
        m.SetColor("_BaseColor", c);
        bool gas = transparent && d.kind == MatKind.Gas;
        m.renderQueue = transparent ? (gas ? 3050 : 3000) : 2000;
        m.SetFloat("_WriteDepth", gas ? 0 : 1);
        m.SetFloat("_ThinPane", d.name=="Glass" ? 1f : 0f);
        m.SetFloat("_Transmission", Mathf.Clamp01(d.transmission));
        m.SetFloat("_Bevel", Mathf.Clamp(d.bevel,0,.2f));
        m.SetShaderPassEnabled("ShadowCaster", !transparent);
        if (gas) m.EnableKeyword("_CELL_GAS"); else m.DisableKeyword("_CELL_GAS");
        if (transparent && !gas) m.EnableKeyword("_CELL_CLEAR"); else m.DisableKeyword("_CELL_CLEAR");
        m.SetTexture("_BaseMap", d.surfaceTexture);
        m.SetTexture("_BumpMap", d.normalMap);
        if (d.normalMap) m.EnableKeyword("_NORMALMAP"); else m.DisableKeyword("_NORMALMAP");
        m.SetFloat("_CustomMap", d.surfaceTexture ? 1f : 0f);
        m.SetFloat("_Smoothness", 1f - Mathf.Clamp01(d.roughness));
        m.SetFloat("_Metallic", Mathf.Clamp01(d.metallic));
        m.SetFloat("_CellVariant", s);
        m.SetVector("_Pattern", new Vector4((int)d.pattern, Mathf.Clamp01(d.detail),
            Mathf.Clamp(d.patternScale, .25f, 4), d.glow));
    }

    public void Dispose()
    {
        if (cc != null) foreach (var cache in cc) cache.shadow?.Dispose();
        foreach (var light in lights) if (light) Object.Destroy(light.gameObject);
        Suspend();
        if (waterTop != cube) Object.Destroy(waterTop);
        if (rounded) Object.Destroy(rounded);
        dust.Dispose();
        Shader.SetGlobalVector(ImpactId,Vector4.zero);
        if (flash) Object.Destroy(flash.gameObject);
        if (mats != null) foreach (var m in mats) if (m != null) Object.Destroy(m);
    }

    internal bool OpenVisual(int id) => transmitting[id] || parting[id] > 0 || reg.size[id] < 1f;

    // Медленный путь: проверка с границами мира (для клеток на краю чанка), вертикальные соседи
    bool OpenCell(int i) => openTab[w.g[i]] || w.IsMixed(i);

    bool Open(int x, int y, int z)
    {
        if (!w.In(x, y, z)) return true;
        return OpenCell(w.Idx(x, y, z));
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
        if (OpenCell(j)) return true;
        if (t >= reg.n || reg.kind[t] != MatKind.Liquid) return false;
        return LiquidSystem.Height(w.mass[j]) < 1f && !Capped(j, y);
    }

    // Любая жидкость сверху закрывает поверхность, в том числе в соседнем чанке.
    bool Capped(int i, int y)
    {
        if (y + 1 >= ViewLimit) return false;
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

    bool IsBank(int x, int y, int z)
    {
        if (!w.In(x,y,z)) return false;
        int id = w.g[w.Idx(x,y,z)];
        if (id >= reg.n || reg.kind[id] == MatKind.Liquid) return false;
        if (reg.Walkable(id)) return true;
        // A dry shore may be one level below the free surface.
        if (y == 0) return false;
        int below = w.g[w.Idx(x,y-1,z)];
        return below < reg.n && reg.Walkable(below);
    }

    // Sample in the same order on both sides of every edge, including chunk boundaries.
    float Corner(int x, int y, int z)
    {
        float sum = 0;
        int count = 0, air = 0;
        for (int dz = -1; dz <= 0; dz++)
        for (int dx = -1; dx <= 0; dx++)
        {
            if (!w.In(x + dx, y, z + dz)) continue;
            int j = w.Idx(x + dx, y, z + dz);
            byte id = w.g[j];
            if (id == 0) { air++; continue; }
            if (id >= reg.n || reg.kind[id] != MatKind.Liquid) continue;
            if (Capped(j, y)) return 1f;
            sum += LiquidSystem.Height(w.mass[j]);
            count++;
        }
        return count == 0 ? 0 : sum / (count + .3f * air);
    }

    // Соседние клетки используют один и тот же угол. Буфер принадлежит
    // потоку пересборки и очищается только на слоях с открытой водой.
    const int CornerPitch = VoxelWorld.ChunkSize + 1;
    [System.ThreadStatic] static float[] cornerScratch;

    float CachedCorner(float[] heights, int slot, int x, int y, int z)
    {
        float h = heights[slot];
        if (h == 0f) heights[slot] = h = Corner(x,y,z);
        return h;
    }

    bool Smooth(int key) => key == MixedKey || reg.kind[key / S] == MatKind.Liquid;

    Vector4 MixedTint(int i, int shade, out Vector4 properties)
    {
        var mix = w.Mixture(i);
        Vector4 tint = Vector4.zero;
        properties = Vector4.zero;
        for (int k = 0; k < mix.Count; k++)
        {
            float weight = mix.Volume(k) / mix.Total;
            tint += palette[mix.Id(k) * S + shade] * weight;
            properties += optics[mix.Id(k)] * weight;
        }
        return tint;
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
        public int index;
        public float noise;
    }

    internal void QueueBody(BodyVoxel[] surface, Matrix4x4 transform, float step, float worldStep, float strength, byte[] damage)
    {
        if (mats == null) return;
        foreach (var voxel in surface)
        {
            int id = voxel.material;
            if (id >= mats.Length / S) continue;
            if (emission[id].w > 0)
                Offer(new Emitter { position = transform.MultiplyPoint3x4(voxel.center), id = id });
            var center = transform.MultiplyPoint3x4(voxel.center);
            float y = center.y / worldStep - 0.5f;
            int k = id * S + Shade(voxel.noise, reg.vari[id], y / w.sy, strength);
            var matrix = transform * Matrix4x4.Scale(Vector3.one * (step * reg.size[id]));
            matrix.SetColumn(3, new Vector4(center.x, center.y, center.z, 1f));
            if (buf[k] == null) buf[k] = new Matrix4x4[BATCH];
            SelectMesh(k,Near(k,(center-eye).sqrMagnitude));
            if (damage != null && voxel.index < damage.Length && damage[voxel.index] > 0)
            {
                float amount = damage[voxel.index]/255f;
                AddWear(k,cnt[k],new Vector4(amount,amount,0,0));
            }
            if (Smooth(k)) cornerBatch[cnt[k]] = Vector4.one;
            buf[k][cnt[k]++] = matrix;
            if (cnt[k] == (Smooth(k) ? MixedBatch : BATCH)) Flush(k);
        }
    }

    internal void QueueLeaf(byte material, Matrix4x4 transform, Vector3 center, float step, float noise)
    {
        if (material >= reg.n) return;
        var world = transform.MultiplyPoint3x4(center);
        int k = material * S + Shade(noise,reg.vari[material],world.y/(voxelSize*w.sy),heightShade);
        var matrix = transform * Matrix4x4.Scale(Vector3.one * (step * reg.size[material]));
        matrix.SetColumn(3,new Vector4(world.x,world.y,world.z,1));
        SelectMesh(k,Near(k,(world-eye).sqrMagnitude));
        buf[k] ??= new Matrix4x4[BATCH];
        buf[k][cnt[k]++] = matrix;
        if (cnt[k] == BATCH) Flush(k);
    }

    internal void FlushBodies()
    {
        if (cnt == null) return;
        for (int k = S; k < cnt.Length; k++) Flush(k);
    }

    void Flush(int k, bool topOnly = false)
    {
        if (cnt[k] == 0) return;
        long t0 = PerfStats.Now();
        var rp = new RenderParams(mats[k]);
        rp.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On
                                       : UnityEngine.Rendering.ShadowCastingMode.Off;
        rp.receiveShadows = shadows;
        if (Smooth(k))
        {
            liquidProps.SetVectorArray("_Corners", cornerBatch);
            if (k == MixedKey)
            {
                liquidProps.SetVectorArray(LiquidTint, tintBatch);
                liquidProps.SetVectorArray(LiquidOptics, opticsBatch);
            }
            rp.matProps = liquidProps;
        }
        else if (hasWear[k])
        {
            wearProps.SetVectorArray("_Wear",wearBatch[k]);
            wearProps.SetFloat("_JoinRadius", curvedBatch[k] ? lastRadius : 0f);
            rp.matProps = wearProps;
        }
        if (topOnly || (drawingGrid && mergeShadows && fullBlock[k/S]))
            rp.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        else if (curvedBatch[k] && shadows && settings.simpleRoundedShadows && !transmitting[k/S])
        {
            rp.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            Graphics.RenderMeshInstanced(rp,cube,0,buf[k],cnt[k]);
            rp.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        Mesh mesh = topOnly ? waterTop : curvedBatch[k] ? rounded : cube;
        Graphics.RenderMeshInstanced(rp, mesh, 0, buf[k], cnt[k]);
        if (hasWear[k])
        {
            System.Array.Clear(wearBatch[k],0,cnt[k]);
            hasWear[k] = false;
        }
        drawn += cnt[k];
        if (curvedBatch[k]) curved += cnt[k];
        PerfStats.cubes += cnt[k];
        cnt[k] = 0;
        PerfStats.flushTicks += PerfStats.Now() - t0;
    }

    // Габариты чанков (пересчитываются при смене размера вокселя)
    int boundsVersion;
    void BuildBounds()
    {
        int cntC = w.chunkCount;
        if (chunkBounds == null || chunkBounds.Length != cntC)
        {
            chunkBounds = new Bounds[cntC];
            visible = new bool[cntC];
            shadowOnly = new bool[cntC];
        }
        float vs = voxelSize;
        for (int c = 0; c < cntC; c++)
        {
            int cx, cy, cz;
            w.ChunkCoords(c, out cx, out cy, out cz);
            int bx = cx << VoxelWorld.ChunkBits;
            int by = cy << VoxelWorld.ChunkBits;
            int bz = cz << VoxelWorld.ChunkBits;
            int ex = Mathf.Min(VoxelWorld.ChunkSize, w.MaxX - bx);
            int ey = Mathf.Min(VoxelWorld.ChunkSize, w.sy - by);
            int ez = Mathf.Min(VoxelWorld.ChunkSize, w.MaxZ - bz);
            // Запас в 1 воксель: кубы чуть выходят за границы клетки
            var center = new Vector3((bx + ex * 0.5f) * vs, (by + ey * 0.5f) * vs, (bz + ez * 0.5f) * vs);
            var sizeV = new Vector3(ex + 2f, ey + 2f, ez + 2f) * vs;
            chunkBounds[c] = new Bounds(center, sizeV);
        }
        boundsVoxelSize = vs;
        boundsVersion = w.WindowVersion;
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
    void UpdateVisibility(int count)
    {
        if (chunkBounds == null || chunkBounds.Length != w.chunkCount || boundsVoxelSize != voxelSize || boundsVersion != w.WindowVersion)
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
                    // Луч идёт от источника к земле. Смещение на метр снижения.
                    sweep = fwd / down;
                    sweepShadows = true;
                }
            }
        }

        if (cam == null)
        {
            for (int c = 0; c < count; c++) { visible[c] = w.chunkLoaded[c]; shadowOnly[c] = false; }
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(cam, planes);
        for (int c = 0; c < count; c++)
        {
            if (!w.chunkLoaded[c]) { visible[c] = false; continue; }
            Bounds b = chunkBounds[c];
            visible[c] = GeometryUtility.TestPlanesAABB(planes,b);
            shadowOnly[c] = sweepShadows && !visible[c];
            if (!shadowOnly[c]) continue;

            // Тень низкого чанка проходит до основания карты только часть высоты мира.
            // Объединяем с копией исходного объёма, чтобы не удвоить вылет по одной оси.
            Vector3 end = b.center + sweep * (b.max.y + voxelSize);
            b.Encapsulate(new Bounds(end, b.size));
            visible[c] = GeometryUtility.TestPlanesAABB(planes,b);
        }
    }

    // Таблица "клетка не закрывает соседа": заполняется один раз перед пересборкой
    void FillOpenTab()
    {
        int n = reg.n;
        for (int q = 0; q < 256; q++) openTab[q] = q == 0 || (q < n && OpenVisual(q));
    }

    // Биты -X,+X,-Y,+Y,-Z,+Z. На стыке полных блоков фаска не должна
    // открывать вид внутрь грунта, где скрытые кубы отсекаются.
    int JoinedFaces(int i, int x, int y, int z, bool inner)
    {
        const int row = VoxelWorld.ChunkSize, layer = row * row;
        var g = w.g;
        if (inner)
            return (fullBlock[g[i-1]] ? 1 : 0) | (fullBlock[g[i+1]] ? 2 : 0)
                 | (fullBlock[g[i-layer]] ? 4 : 0) | (fullBlock[g[i+layer]] ? 8 : 0)
                 | (fullBlock[g[i-row]] ? 16 : 0) | (fullBlock[g[i+row]] ? 32 : 0);

        bool Full(int a, int b, int c) => w.In(a,b,c) && fullBlock[g[w.Idx(a,b,c)]];
        return (Full(x-1,y,z) ? 1 : 0) | (Full(x+1,y,z) ? 2 : 0)
             | (Full(x,y-1,z) ? 4 : 0) | (Full(x,y+1,z) ? 8 : 0)
             | (Full(x,y,z-1) ? 16 : 0) | (Full(x,y,z+1) ? 32 : 0);
    }

    // У общей кромки двух клеток высоты углов совпадают даже на склоне.
    // На шве берём адрес из окна, а не из соседней строки массива.
    bool CoveredWaterSides(int i, int x, int y, int z, byte m, bool inner)
    {
        const int row = VoxelWorld.ChunkSize;
        var g = w.g;
        if (inner)
            return g[i-1] == m && g[i+1] == m && g[i-row] == m && g[i+row] == m;
        return x > w.MinX && x+1 < w.MaxX && z > w.MinZ && z+1 < w.MaxZ &&
            g[w.Idx(x-1,y,z)] == m && g[w.Idx(x+1,y,z)] == m &&
            g[w.Idx(x,y,z-1)] == m && g[w.Idx(x,y,z+1)] == m;
    }

    internal HouseWorld buildings;
    static readonly int ViewCut=Shader.PropertyToID("_PlayerViewPlane");
    internal int ViewLimit { get; private set; }

    // Идём от персонажа к камере по границам клеток. Так при нескольких
    // препятствиях получаем самый низкий закрывающий ряд, даже под свесом.
    internal int BlockedLevel(Vector3 target,Vector3 camera)
    {
        var p=Vector3Int.FloorToInt(target);
        var delta=camera-target;
        float Step(float d) => d==0 ? float.PositiveInfinity : 1f/Mathf.Abs(d);
        float First(float a,int i,float d) => d==0 ? float.PositiveInfinity : ((d>0 ? i+1 : i)-a)/d;
        float tx=First(target.x,p.x,delta.x),ty=First(target.y,p.y,delta.y),tz=First(target.z,p.z,delta.z);
        float sx=Step(delta.x),sy=Step(delta.y),sz=Step(delta.z);
        while (w.In(p.x,p.y,p.z))
        {
            float t=Mathf.Min(tx,Mathf.Min(ty,tz));
            int i=w.Idx(p.x,p.y,p.z);
            if (t>0 && w.chunkLoaded[w.ChunkOf(i)])
            {
                byte m=w.g[i];
                if (m==0) BodyManager.ContactMaterial(w,i,out m,out _);
                if (m!=0 && m<reg.n && !transmitting[m] && reg.kind[m]!=MatKind.Gas) return p.y;
            }
            if (t>=1) break;
            // При пересечении ребра или угла пропускаем соседей, которых луч лишь коснулся.
            if (tx==t) { p.x+=delta.x>0 ? 1 : -1; tx+=sx; }
            if (ty==t) { p.y+=delta.y>0 ? 1 : -1; ty+=sy; }
            if (tz==t) { p.z+=delta.z>0 ? 1 : -1; tz+=sz; }
        }
        return -1;
    }

    internal void PlayerView(Camera cam,PlayerController player)
    {
        if (player==null) { SetViewLimit(w.sy); return; }
        Vector3 target=player.CameraTarget(), end=cam.transform.position;
        if (cam.orthographic) end=target+Vector3.Project(end-target,cam.transform.forward);
        SetViewLimit(TraceView(target,end));
    }

    // Луч всегда проверяет исходную сетку, включая чанки, скрытые в прошлом кадре.
    internal int TraceView(Vector3 target,Vector3 end)
    {
        int y=BlockedLevel(target/voxelSize,end/voxelSize);
        int cloth=BodyManager.ClothViewLevel(w,target,end,voxelSize);
        if (cloth>=0 && (y<0 || cloth<y)) y=cloth;
        return y<0 ? w.sy : y & ~VoxelWorld.ChunkMask;
    }

    internal void SetViewLimit(int limit)
    {
        // У тел, ткани и частиц нет привязки к чанку. Та же плоскость в мировых единицах.
        Shader.SetGlobalVector(ViewCut,limit==w.sy ? Vector4.zero : new Vector4(0,-1,0,limit*voxelSize));
        if (limit==ViewLimit) return;
        // На старом и новом срезе меняется только открытость верхней грани.
        void InvalidateTop(int y)
        {
            if (y<=0 || y>=w.sy) return;
            int layer=w.ncx*w.ncz;
            int start=((y-1)>>VoxelWorld.ChunkBits)*layer;
            System.Array.Fill(w.chunkDirty,true,start,layer);
        }
        InvalidateTop(ViewLimit);
        InvalidateTop(limit);
        ViewLimit=limit;
    }

    // Пересобрать кэш матриц одного чанка.
    // Можно вызывать из разных потоков для разных чанков: пишет только в cc[chunk],
    // читает мир, реестр и openTab (последний не меняется во время пересборки).
    static readonly byte[] emptyChunk = new byte[VoxelWorld.ChunkVolume];
    void Rebuild(int chunk)
    {
        var cache = cc[chunk];
        if (!w.chunkDirty[chunk] && w.mixDirty[chunk])
        {
            // Порядок экземпляров, высота и освещение остались прежними.
            int start = w.ChunkBase(chunk);
            for (int k = 0; k < cache.c[MixedKey]; k++)
            {
                var cell = cache.mixedCells[k];
                cache.tints[k] = MixedTint(start + cell.local, cell.shade, out cache.mixOptics[k]);
            }
            return;
        }
        uint[] rows = mergeShadows ? ChunkShadow.Begin() : null;
        cache.hasCubes = cache.hasSurfaceData = false;
        cache.emitters?.Clear();
        // Маски стыков есть почти во всех поверхностных чанках. Переиспользуем их буферы.
        if (!joinBlocks) cache.wear = null;
        else if (cache.wear != null)
            for (int k = 0; k < cache.wear.Length; k++)
                if (cache.wear[k] != null)
                    System.Array.Clear(cache.wear[k],0,Mathf.Min(cache.c[k],cache.wear[k].Length));
        System.Array.Clear(cache.c, 0, cache.c.Length);
        if (cache.tops != null) System.Array.Clear(cache.tops, 0, cache.tops.Length);

        var g = w.g;
        if (w.Windowed && w.materials.Flags(chunk) == ChunkFlags.None &&
            System.MemoryExtensions.SequenceEqual<byte>(new System.ReadOnlySpan<byte>(g,w.ChunkBase(chunk),VoxelWorld.ChunkVolume),emptyChunk))
        {
            if (rows != null) cache.shadow?.Build(rows);
            return;
        }
        var mass = w.mass;
        var kind = reg.kind;
        var size = reg.size;
        var vari = reg.vari;
        int n = reg.n;
        int sx = w.MaxX, sy = w.sy, sz = w.MaxZ;
        float vs = voxelSize;
        float hs = heightShade;
        var village = buildings?.village;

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
        int cachedLayer = -1;
        float[] heights = null;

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
                    if (rows != null && fullBlock[m]) ChunkShadow.Add(rows,w,fullBlock,x,y,z,ViewLimit);

                    bool fluid = kind[m] == MatKind.Liquid;
                    bool topOnly = false;
                    if (fluid && transmitting[m] && size[m] == 1f && emission[m].w == 0 &&
                        y > 0 && !w.IsMixed(i) && CoveredWaterSides(i,x,y,z,m,
                            lx > 0 && lx < ex-1 && lz > 0 && lz < ez-1))
                    {
                        int below = ly > 0 ? i-strideY : w.Idx(x,y-1,z);
                        byte floor = g[below];
                        if (floor == m || (floor < n && !OpenCell(below) && kind[floor] != MatKind.Liquid))
                        {
                            if (y+1 < ViewLimit && g[ly < VoxelWorld.ChunkMask ? i+strideY : w.Idx(x,y+1,z)] == m)
                                continue;
                            topOnly = true;
                        }
                    }
                    bool exposed;
                    if (topOnly) exposed = true;
                    else if (rowInner && lx > 0 && lx < ex - 1)
                    {
                        // Все шесть соседей в этом же чанке; сверху и снизу вертикальные, по сторонам горизонтальные
                        exposed = OpenCell(i + strideY) || OpenCell(i - strideY)
                               || SideOpen(i + 1, y) || SideOpen(i - 1, y)
                               || SideOpen(i + strideZ, y) || SideOpen(i - strideZ, y);
                    }
                    else
                    {
                        // Дно за сплошным грунтом сверху не видно. Открытые боковые
                        // и верхние грани пробоин по-прежнему участвуют в отрисовке.
                        exposed = Open(x, y + 1, z) || ((!w.Windowed || y>0) && Open(x, y - 1, z))
                               || OpenSide(x + 1, y, z) || OpenSide(x - 1, y, z)
                               || OpenSide(x, y, z + 1) || OpenSide(x, y, z - 1);
                    }
                    if (!exposed && y+1!=ViewLimit) continue;
                    // Omit interior cells within a homogeneous transparent volume.
                    if (y+1<ViewLimit && !topOnly && transmitting[m] && kind[m] != MatKind.Gas && rowInner && lx > 0 && lx < ex-1 &&
                        g[i+1] == m && g[i-1] == m && g[i+strideY] == m && g[i-strideY] == m &&
                        g[i+strideZ] == m && g[i-strideZ] == m && !w.IsMixed(i)) continue;
                    if (emission[m].w > 0)
                    {
                        cache.emitters ??= new List<Emitter>();
                        cache.emitters.Add(new Emitter { id = m, position = new Vector3(x+.5f,y+.5f,z+.5f)*vs });
                    }

                    // Keep the water surface continuous. The ripple shader provides local variation.
                    float noise = fluid ? .5f : Hash(x, y, z);
                    int s = Shade(noise, vari[m], y / (float)sy, hs);
                    int k = m * S + s;

                    float sc = size[m];
                    float h = sc;
                    bool capped = fluid && Capped(i, y);
                    if (fluid)
                    {
                        h = capped ? 1f : LiquidSystem.Height(mass[i]);
                        if (h <= 0f) continue;
                        if (w.IsMixed(i)) k = MixedKey;
                    }
                    Vector4 corners = Vector4.one;
                    if (!capped && fluid)
                    {
                        if (cachedLayer != ly)
                        {
                            heights = cornerScratch ??= new float[CornerPitch * CornerPitch];
                            System.Array.Clear(heights, 0, heights.Length);
                            cachedLayer = ly;
                        }
                        int p = lz * CornerPitch + lx;
                        corners = new Vector4(CachedCorner(heights,p,x,y,z), CachedCorner(heights,p+1,x+1,y,z),
                            CachedCorner(heights,p+CornerPitch,x,y,z+1), CachedCorner(heights,p+CornerPitch+1,x+1,y,z+1));
                        // Magnitudes are heights. Signs flag the four shoreline edges
                        // (-X,+X,-Z,+Z) without another per-instance buffer.
                        if (!topOnly && (k == MixedKey || transmitting[m]))
                        {
                            if (IsBank(x-1,y,z)) corners.x = -corners.x;
                            if (IsBank(x+1,y,z)) corners.y = -corners.y;
                            if (IsBank(x,y,z-1)) corners.z = -corners.z;
                            if (IsBank(x,y,z+1)) corners.w = -corners.w;
                        }
                    }

                    if (fluid) h = 1f; // Shader displaces the top within full cell bounds.
                    if (kind[m] == MatKind.Gas && transmitting[m])
                    {
                        // Overlap density fields without changing the physical size.
                        sc *= 2.7f + .6f * noise;
                        h = sc * 1.32f;
                    }
                    var mat = new Matrix4x4();
                    mat.m00 = sc * vs;
                    mat.m11 = h * vs;
                    mat.m22 = sc * vs;
                    mat.m33 = 1f;
                    mat.m03 = (x + 0.5f) * vs;
                    mat.m13 = (y + .5f) * vs;
                    mat.m23 = (z + 0.5f) * vs;

                    var arr = cache.a[k];
                    int cn = cache.c[k];
                    if (arr == null) { arr = new Matrix4x4[64]; cache.a[k] = arr; }
                    else if (cn == arr.Length) { System.Array.Resize(ref arr, cn * 2); cache.a[k] = arr; }
                    bool join = joinBlocks && fullBlock[m];
                    bool damage = particles != null && kind[m] == MatKind.Solid;
                    int finish = buildings!=null && kind[m]==MatKind.Solid ? buildings.FinishAt(x,y,z,m) : 0;
                    if (village!=null && village.IsGrass(m))
                    {
                        finish = village.GrassFinish(x,z);
                        ShapeGrass(ref mat,x,y,z,m,noise,finish);
                    }
                    if (join || damage || finish!=0)
                    {
                        Vector4 wear = damage ? particles.Wear(i,m) : default;
                        wear.w = finish;
                        bool detail = wear.x > 0 || wear.y > 0 || finish!=0;
                        cache.hasSurfaceData |= detail;
                        if (join) wear.z = JoinedFaces(i,x,y,z,rowInner && lx > 0 && lx < ex-1);
                        if (detail || wear.z > 0)
                        {
                            cache.wear ??= new Vector4[cache.a.Length][];
                            if (cache.wear[k] == null || cache.wear[k].Length < arr.Length)
                                System.Array.Resize(ref cache.wear[k],arr.Length);
                            cache.wear[k][cn] = wear;
                        }
                    }
                    if (k == MixedKey)
                    {
                        if (cache.tints == null || cache.tints.Length < arr.Length)
                            System.Array.Resize(ref cache.tints, arr.Length);
                        if (cache.mixOptics == null || cache.mixOptics.Length < arr.Length)
                            System.Array.Resize(ref cache.mixOptics, arr.Length);
                        if (cache.mixedCells == null || cache.mixedCells.Length < arr.Length)
                            System.Array.Resize(ref cache.mixedCells, arr.Length);
                        cache.mixedCells[cn] = ((ushort)(i & (VoxelWorld.ChunkVolume-1)), (byte)s);
                        cache.tints[cn] = MixedTint(i, s, out cache.mixOptics[cn]);
                    }
                    if (fluid)
                    {
                        cache.corners ??= new Vector4[cache.a.Length][];
                        if (cache.corners[k] == null || cache.corners[k].Length < arr.Length)
                            System.Array.Resize(ref cache.corners[k], arr.Length);
                        if (topOnly)
                        {
                            cache.tops ??= new int[cache.c.Length];
                            cache.tops[k]++;
                        }
                        else if (cache.tops != null && cache.tops[k] > 0)
                        {
                            // Вставляем куб перед верхними гранями за один обмен.
                            int first = cn - cache.tops[k];
                            arr[cn] = arr[first];
                            cache.corners[k][cn] = cache.corners[k][first];
                            cn = first;
                        }
                        cache.corners[k][cn] = corners;
                    }
                    cache.hasCubes = true;
                    arr[cn] = mat;
                    cache.c[k]++;
                }
            }
        if (rows != null) (cache.shadow ??= new ChunkShadow()).Build(rows);
    }

    // Transient contact volumes. Only the draw buffer moves, never the chunk cache.
    struct Contact
    {
        public Vector3 center, half;
        public Quaternion inverse;
        public float radius;
    }
    readonly List<Contact> contacts = new List<Contact>();

    public void PlantContact(Vector3 center, Vector3 half, Quaternion rotation)
    {
        contacts.Add(new Contact { center = center, half = half,
            inverse = Quaternion.Inverse(rotation), radius = half.magnitude + 1.5f * voxelSize });
    }

    // Наклон одинаков у всех звеньев. Сдвиг отсчитывается от корня,
    // поэтому верхняя грань совпадает с основанием следующего звена.
    void ShapeGrass(ref Matrix4x4 mat,int x,int y,int z,byte id,float variation,int finish)
    {
        int level=0;
        while (level<y && level<VillagePlan.MaxGrassHeight && w.g[w.Idx(x,y-level-1,z)]==id) level++;
        bool tip=y+1==w.sy || w.g[w.Idx(x,y+1,z)]!=id;
        bool dry=finish==-(int)Finish.Straw || finish==-(int)Finish.Hay;
        float width=Hash(x,137,z);
        float scale=level==0 ? .54f+.35f*width : (tip ? .12f : .23f)+.21f*width;
        if (dry) scale*=.76f;
        mat.m00*=scale;
        mat.m22*=scale;
        if (tip) mat.m11*=.43f+.57f*variation;
        mat.m13=y*voxelSize+.5f*mat.m11;

        float bendX=(Hash(x,139,z)-.5f)*.24f;
        float bendZ=(Hash(x,149,z)-.5f)*.24f;
        mat.m01=bendX*mat.m11;
        mat.m21=bendZ*mat.m11;
        float rise=level*voxelSize+.5f*mat.m11;
        mat.m03+=bendX*rise;
        mat.m23+=bendZ*rise;
    }

    void PartPlants(Matrix4x4[] batch, int start, int length, Bounds bounds, float strength)
    {
        foreach (var contact in contacts)
        {
            if (bounds.SqrDistance(contact.center) > contact.radius * contact.radius) continue;
            for (int j = start; j < start + length; j++)
            {
                ref var m = ref batch[j];
                Vector3 delta = new Vector3(m.m03,m.m13,m.m23) - contact.center;
                if (delta.sqrMagnitude > contact.radius * contact.radius) continue;
                Vector3 p = contact.inverse * delta;
                Vector3 gap = Vector3.Max(Vector3.zero, new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y),
                    Mathf.Abs(p.z)) - contact.half);
                float t = Mathf.Clamp01(1 - gap.magnitude / (1.45f * voxelSize));
                if (t <= 0) continue;
                float amount = strength * t*t*(3-2*t);
                delta.y = 0;
                Vector3 push = delta * (amount * .65f * voxelSize /
                    Mathf.Sqrt(delta.sqrMagnitude + .25f*voxelSize*voxelSize));
                m.m03 += push.x;
                m.m23 += push.z;
                m.m13 -= m.m11 * .32f * amount;
                m.m11 *= 1 - .64f * amount;
                m.m00 *= 1 - .18f * amount;
                m.m22 *= 1 - .18f * amount;
            }
        }
    }

    public void Render(int viewReserve=0)
    {
        if (mats == null) return;

        bool rounding = settings != null && settings.rounded && rounded;
        if (voxelSize != lastVoxelSize || heightShade != lastHeightShade || rounding != joinBlocks)
        {
            w.MarkAllDirty();
            joinBlocks = rounding;
            lastVoxelSize = voxelSize;
            lastHeightShade = heightShade;
        }

        drawn = curved = 0;
        bool useMerged = shadows && caster && settings != null && settings.chunkShadows &&
            (!settings.rounded || settings.simpleRoundedShadows);
        if (useMerged && !mergeShadows) w.MarkAllDirty();
        mergeShadows = useMerged;
        // Slot хранит целые горизонтальные слои подряд и при сдвиге окна.
        int count=ViewLimit==w.sy ? w.chunkCount : (ViewLimit>>VoxelWorld.ChunkBits)*w.ncx*w.ncz;
        UpdateVisibility(count);

        // Пересобираем только видимые грязные чанки; невидимые остаются грязными до появления в кадре
        long t0 = PerfStats.Now();
        int dn = 0;
        for (int c = 0; c < count; c++)
            if (visible[c] && (w.chunkDirty[c] || w.mixDirty[c])) dirtyList[dn++] = c;

        // Собираем кэш в запасе по X/Z, но не отправляем невидимые кубы на GPU.
        int extra = settings?.prebuildChunks ?? 0;
        if (w.Windowed && viewReserve>0 && extra>0 && cullChunks)
        {
            float width=2f*viewReserve*VoxelWorld.ChunkSize*voxelSize;
            for (int c=0; c<count && extra>0; c++)
            {
                if (visible[c] || !w.chunkLoaded[c] || !w.chunkDirty[c] || w.materials.Flags(c)==0) continue;
                Bounds bounds=chunkBounds[c];
                bounds.Expand(new Vector3(width,0,width));
                if (!GeometryUtility.TestPlanesAABB(planes,bounds)) continue;
                dirtyList[dn++]=c;
                extra--;
            }
        }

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
            for (int k = 0; k < dn; k++) w.chunkDirty[dirtyList[k]] = w.mixDirty[dirtyList[k]] = false;
        }
        PerfStats.rebuildTicks += PerfStats.Now() - t0;
        PerfStats.chunksRebuilt += dn;
        PerfStats.chunksTotal += w.chunkCount;

        for (int c = 0; c < count; c++)
        {
            if (!visible[c]) continue;
            if (mergeShadows && cc[c].shadow != null && cc[c].shadow.Quads > 0)
            {
                w.ChunkCoords(c, out int x, out int y, out int z);
                cc[c].shadow.Draw(caster, new Vector3(x,y,z) * (voxelSize * VoxelWorld.ChunkSize), voxelSize);
            }
            if (!useGrid && budget > 0 && cc[c].emitters != null)
                foreach (var e in cc[c].emitters) Offer(e);
        }

        // The parallel rebuild has joined. Reuse its scratch space to group the
        // visible chunks by LOD. At most one mesh change per material and shade.
        int nearCount = 0, farStart = cc.Length;
        for (int c = 0; c < count; c++)
        {
            if (!visible[c] || !cc[c].hasCubes) continue;
            if (!rounding || chunkBounds[c].SqrDistance(eye) < settings.roundDistance*settings.roundDistance)
                dirtyList[nearCount++] = c;
            else dirtyList[--farStart] = c;
        }
        drawingGrid = true;
        for (int k = 0; k < mats.Length; k++)
            if (DrawMaterial(k, nearCount, farStart, false))
                DrawMaterial(k, nearCount, farStart, true);
        drawingGrid = false;
        contacts.Clear();
        if (settings != null) dust.Render(particles,settings,cube,voxelSize);
    }

    // Кубы и открытые поверхности используют общие буферы экземпляров.
    // Второй проход нужен только для оттенков с верхними гранями.
    bool DrawMaterial(int k, int nearCount, int farStart, bool topOnly)
    {
        bool smooth = Smooth(k);
        int batch = smooth ? MixedBatch : BATCH;
        bool canRound = Near(k,0);
        bool hasTops = false;
        bool noShadow = k == MixedKey || transmitting[k/S] || (mergeShadows && fullBlock[k/S]);
        for (int j = 0; j < nearCount + cc.Length - farStart; j++)
        {
            int c = dirtyList[j < nearCount ? j : farStart + j - nearCount];
            if (shadowOnly[c] && noShadow) continue;
            var cache = cc[c];
            int cn = cache.c[k];
            if (cn == 0) continue;
            int tops = smooth && cache.tops != null ? cache.tops[k] : 0;
            hasTops |= tops > 0;
            int off = topOnly ? cn - tops : 0;
            if (!topOnly) cn -= tops;
            if (off == cn) continue;
            buf[k] ??= new Matrix4x4[batch];
            SelectMesh(k,canRound && j < nearCount);
            var src = cache.a[k];
            while (off < cn)
            {
                int take = Mathf.Min(batch - cnt[k], cn - off);
                System.Array.Copy(src, off, buf[k], cnt[k], take);
                // Дальним кубам без отделки и повреждений маска стыков не нужна.
                var wear = curvedBatch[k] || cache.hasSurfaceData ? cache.wear?[k] : null;
                if (wear != null && off < wear.Length)
                {
                    wearBatch[k] ??= new Vector4[BATCH];
                    System.Array.Copy(wear,off,wearBatch[k],cnt[k],Mathf.Min(take,wear.Length-off));
                    hasWear[k] = true;
                }
                if (parting[k/S] > 0 && contacts.Count > 0)
                    PartPlants(buf[k], cnt[k], take, chunkBounds[c], parting[k/S]);
                if (smooth) System.Array.Copy(cache.corners[k], off, cornerBatch, cnt[k], take);
                if (k == MixedKey)
                {
                    System.Array.Copy(cache.tints, off, tintBatch, cnt[k], take);
                    System.Array.Copy(cache.mixOptics, off, opticsBatch, cnt[k], take);
                }
                cnt[k] += take;
                off += take;
                if (cnt[k] == batch) Flush(k, topOnly);
            }
        }
        Flush(k, topOnly);
        return hasTops;
    }
}
