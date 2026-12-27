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
        public bool hasCubes, hasSurfaceData, grassBelow, grassAbove;
        public readonly List<int> keys = new();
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
        public Vector4 custom;
        public Vector4 Light(Vector4[] palette) => custom.w > 0 ? custom : palette[id];
    }

    readonly Light[] lights = new Light[32];
    readonly Emitter[] selected = new Emitter[32];
    readonly bool[] transmitting = new bool[256];
    readonly byte[] waterGroup = new byte[256];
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
        e.score = e.Light(emission).w / (64 * unit + (eye - e.position).sqrMagnitude);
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

    internal void WeaponLight(Vector3 cell, Color tint, float brightness)
    {
        if(brightness<=0 || budget==0) return;
        Offer(new Emitter { position=cell*voxelSize, custom=new Vector4(tint.r,tint.g,tint.b,brightness) });
    }

    Vector4 impact;
    bool weaponWave;
    float age = 2;
    Light flash;
    static readonly int ImpactId = Shader.PropertyToID("_CellImpact");
    static readonly int AgeId = Shader.PropertyToID("_CellImpactAge");

    internal void Impact(Vector4 hit,bool weapon=false,float dt=-1)
    {
        age += dt<0 ? Time.deltaTime : dt;
        if (hit.w > 0)
        {
            impact = hit * voxelSize;
            weaponWave=weapon;
            age = 0;
        }
        Shader.SetGlobalVector(ImpactId, age < 1 ? impact : Vector4.zero);
        Shader.SetGlobalFloat(AgeId,age);
        if (weaponWave || age >= .16f || budget == 0)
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
            Vector4 c = selected[i].Light(emission);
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

    internal void ResetEffects() { dust.Clear(); age=2; grassPressure.Clear(); contacts.Clear(); }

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
        if (settings == null || !settings.rounded || !rounded || k == MixedKey || k/S==grassId) return false;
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
    List<int>[] materialChunks;
    int[] nearChunks;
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
            materialChunks = new List<int>[mats.Length];
            nearChunks = new int[mats.Length];
            for (int k = 0; k < mats.Length; k++) materialChunks[k] = new List<int>();
            buf = new Matrix4x4[n * S][];
            cnt = new int[n * S];
            curvedBatch = new bool[n*S];
            hasWear = new bool[n*S];
            wearBatch = new Vector4[n*S][];
        }

        grassId=-1;
        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            if(d.name=="Grass" && d.kind==MatKind.Plant && d.passThrough) grassId=i;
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
                m.SetFloat("_GrassStencil",i==grassId ? 1 : 0);
                if(i==grassId) { m.renderQueue=2010; m.SetFloat("_Bevel",0); }
            }
        }

        // Например, Water и LeafWater имеют разную плотность, но дают
        // одинаковые цвет и оптику. Разделяем их только в симуляции.
        System.Array.Clear(waterGroup, 0, waterGroup.Length);
        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            if (d.kind != MatKind.Liquid || !transmitting[i] || reg.size[i] != 1f || d.glow != 0) continue;
            waterGroup[i] = (byte)i;
            if (d.pattern != SurfacePattern.Ripples || d.surfaceTexture || d.normalMap) continue;
            for (int j = 1; j < i; j++)
            {
                var other = library.materials[j];
                if (waterGroup[j] == 0 || other.pattern != d.pattern || other.surfaceTexture || other.normalMap ||
                    other.patternScale != d.patternScale || other.colorVariation != d.colorVariation ||
                    !optics[j].Equals(optics[i]) || !emission[j].Equals(emission[i])) continue;
                waterGroup[i] = waterGroup[j];
                break;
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
        public byte material, finish;
        public int index;
        public float noise;
    }

    internal void QueueBody(List<BodyVoxel> surface, Matrix4x4 transform, float step, float worldStep, float strength, byte[] damage)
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
            float amount = damage != null && voxel.index < damage.Length ? damage[voxel.index]/255f : 0;
            if (amount>0 || voxel.finish!=0)
                AddWear(k,cnt[k],new Vector4(amount,amount,0,-voxel.finish));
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
    int visibilityCount = -1, visibilityVersion;
    Vector3 visibilitySweep;
    readonly Plane[] nextPlanes = new Plane[6];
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
        visibilityCount = -1;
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

    // Одна проверка плоскостей сразу для чанка и его тени. Для AABB,
    // объединённого с копией в конце тени, опорная точка сдвигается
    // только по осям, где сдвиг увеличивает проекцию на нормаль.
    internal struct ChunkPlane
    {
        public Vector3 normal, absolute;
        public float distance, sweep;

        public ChunkPlane(Plane plane, Vector3 direction)
        {
            normal = plane.normal;
            distance = plane.distance;
            absolute = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            sweep = Mathf.Max(0,normal.x*direction.x) + Mathf.Max(0,normal.y*direction.y) +
                Mathf.Max(0,normal.z*direction.z);
        }
    }

    readonly ChunkPlane[] chunkPlanes = new ChunkPlane[6];

    internal static bool InView(ChunkPlane[] tests, Plane[] planes, Bounds box, Vector3 sweep, float vs, out bool shadow)
    {
        Vector3 c = box.center, e = box.extents;
        float height = c.y + e.y + vs;
        shadow = false;
        for (int i=0; i<tests.Length; i++)
        {
            ref var p = ref tests[i];
            float margin = c.x*p.normal.x + c.y*p.normal.y + c.z*p.normal.z + p.distance +
                (e.x*p.absolute.x + e.y*p.absolute.y + e.z*p.absolute.z);
            // У самой плоскости оставляем исходный порядок округления Unity.
            const float epsilon = .001f;
            if (margin > epsilon) continue;
            float swept = margin + height*p.sweep;
            if (swept < -epsilon) return false;
            if (margin >= -epsilon || swept <= epsilon)
            {
                shadow = !GeometryUtility.TestPlanesAABB(planes,box);
                if (!shadow) return true;
                box.Encapsulate(new Bounds(c + sweep*height,box.size));
                return GeometryUtility.TestPlanesAABB(planes,box);
            }
            shadow = true;
        }
        return true;
    }

    // При виде сверху диагональ кадра описывает круг. Даже после остановки
    // камеры можно понемногу готовить чанки следующего поворота, включая тени.
    Vector3 turnCenter;
    float turnSlope, turnRadius;
    bool topDown;

    bool InTurnRange(Bounds box)
    {
        Vector3 shift = visibilitySweep * (box.max.y + voxelSize);
        Vector3 lo = box.min + Vector3.Min(Vector3.zero,shift);
        Vector3 hi = box.max + Vector3.Max(Vector3.zero,shift);
        float dx = Mathf.Max(0, Mathf.Max(lo.x-turnCenter.x, turnCenter.x-hi.x));
        float dz = Mathf.Max(0, Mathf.Max(lo.z-turnCenter.z, turnCenter.z-hi.z));
        float radius = turnRadius + turnSlope * Mathf.Max(0, turnCenter.y-lo.y);
        return dx*dx + dz*dz <= radius*radius;
    }

    // Пометить, какие чанки видит камера в этом кадре (с учётом теней от невидимых чанков)
    void UpdateVisibility(int count)
    {
        if (chunkBounds == null || chunkBounds.Length != w.chunkCount || boundsVoxelSize != voxelSize || boundsVersion != w.WindowVersion)
            BuildBounds();

        Camera cam = cullChunks ? Camera.main : null;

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
                }
            }
        }

        if (cam == null)
        {
            visibilityCount = -1;
            for (int c = 0; c < count; c++) { visible[c] = w.chunkLoaded[c]; shadowOnly[c] = false; }
            return;
        }

        // Неподвижная камера над тем же окном. Сравнение точное, чтобы не
        // пропускать мелкие перемещения камеры или границы тени.
        GeometryUtility.CalculateFrustumPlanes(cam, nextPlanes);
        bool same = visibilityCount == count && visibilityVersion == w.loadVersion && visibilitySweep.Equals(sweep);
        for (int i = 0; i < planes.Length; i++)
        {
            same &= planes[i].normal.Equals(nextPlanes[i].normal) && planes[i].distance == nextPlanes[i].distance;
            planes[i] = nextPlanes[i];
        }
        if (same) return;
        visibilityCount = count;
        visibilityVersion = w.loadVersion;
        visibilitySweep = sweep;
        for (int i=0; i<planes.Length; i++) chunkPlanes[i] = new ChunkPlane(planes[i],sweep);
        topDown = cam.transform.forward.y < -.99999f;
        if (topDown)
        {
            turnCenter = cam.transform.position;
            // Дальний угол несимметричного кадра задаёт запас при повороте камеры.
            var projection = cam.projectionMatrix;
            int column = cam.orthographic ? 3 : 2;
            float x = (1 + Mathf.Abs(projection[0,column])) / projection.m00;
            float y = (1 + Mathf.Abs(projection[1,column])) / projection.m11;
            float diagonal = Mathf.Sqrt(x*x + y*y);
            turnRadius = cam.orthographic ? diagonal : 0;
            turnSlope = cam.orthographic ? 0 : diagonal;
        }
        for (int c = 0; c < count; c++)
            visible[c] = w.chunkLoaded[c] && InView(chunkPlanes, planes, chunkBounds[c], sweep, voxelSize, out shadowOnly[c]);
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

    bool UniformWater(int i, byte group)
    {
        if (!w.IsMixed(i)) return true;
        var mix = w.Mixture(i);
        for (int k = 0; k < mix.Count; k++)
            if (waterGroup[mix.Id(k)] != group) return false;
        return true;
    }

    // У общей кромки двух клеток высоты углов совпадают даже на склоне.
    // На шве берём адрес из окна, а не из соседней строки массива.
    bool CoveredWaterSides(int i, int x, int y, int z, byte group, bool inner)
    {
        const int row = VoxelWorld.ChunkSize;
        var g = w.g;
        if (inner)
            return waterGroup[g[i-1]] == group && waterGroup[g[i+1]] == group && waterGroup[g[i-row]] == group && waterGroup[g[i+row]] == group;
        return x > w.MinX && x+1 < w.MaxX && z > w.MinZ && z+1 < w.MaxZ &&
            waterGroup[g[w.Idx(x-1,y,z)]] == group && waterGroup[g[w.Idx(x+1,y,z)]] == group &&
            waterGroup[g[w.Idx(x,y,z-1)]] == group && waterGroup[g[w.Idx(x,y,z+1)]] == group;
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
    bool EmptyChunk(int chunk) => System.MemoryExtensions.SequenceEqual<byte>(
        new System.ReadOnlySpan<byte>(w.g,w.ChunkBase(chunk),VoxelWorld.ChunkVolume),emptyChunk);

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
        // Палитра и высота травы нужны и при выключенном скруглении.
        if (!joinBlocks && !cache.hasSurfaceData) cache.wear = null;
        else if (cache.wear != null)
            foreach(int k in cache.keys)
                if (cache.wear[k] != null)
                    System.Array.Clear(cache.wear[k],0,Mathf.Min(cache.c[k],cache.wear[k].Length));
        cache.hasCubes = cache.hasSurfaceData = cache.grassBelow = cache.grassAbove = false;
        cache.keys.Clear();
        cache.emitters?.Clear();
        System.Array.Clear(cache.c, 0, cache.c.Length);
        if (cache.tops != null) System.Array.Clear(cache.tops, 0, cache.tops.Length);

        var g = w.g;
        if (w.Windowed && w.materials.Flags(chunk) == ChunkFlags.None && EmptyChunk(chunk))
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
                    // Соседние кубы травы образуют одну колонку до границы чанка.
                    // При срезе или пожаре пересобирается только изменённый участок.
                    if(m==grassId && ly>0 && g[i-strideY]==m) continue;
                    if (rows != null && fullBlock[m]) ChunkShadow.Add(rows,w,fullBlock,x,y,z,ViewLimit);

                    bool fluid = kind[m] == MatKind.Liquid;
                    bool topOnly = false;
                    byte group = waterGroup[m];
                    if (group != 0 && y > 0 && UniformWater(i,group) && CoveredWaterSides(i,x,y,z,group,
                            lx > 0 && lx < ex-1 && lz > 0 && lz < ez-1))
                    {
                        int below = ly > 0 ? i-strideY : w.Idx(x,y-1,z);
                        byte floor = g[below];
                        if (waterGroup[floor] == group || (floor < n && !OpenCell(below) && kind[floor] != MatKind.Liquid))
                        {
                            if (y+1 < ViewLimit && waterGroup[g[ly < VoxelWorld.ChunkMask ? i+strideY : w.Idx(x,y+1,z)]] == group)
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
                    if (!exposed && y+1!=ViewLimit && m!=grassId) continue;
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
                    // У травы тон уже задан высотой и пятном на местности.
                    int s = m==grassId ? S/2 : Shade(noise, vari[m], y / (float)sy, hs);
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
                    if (cn==0) cache.keys.Add(k);
                    if (arr == null) { arr = new Matrix4x4[64]; cache.a[k] = arr; }
                    else if (cn == arr.Length) { System.Array.Resize(ref arr, cn * 2); cache.a[k] = arr; }
                    bool join = joinBlocks && fullBlock[m];
                    int finish = buildings!=null && kind[m]==MatKind.Solid ? buildings.FinishAt(x,y,z,m) : 0;
                    if (village!=null && village.FrameAt(x,y,z,m,out var frame,out int step))
                    {
                        mat=FrameBar(frame,step,y,vs);
                        join=false;
                        finish=-(int)Finish.Zinc;
                    }
                    bool damage = particles != null && kind[m] == MatKind.Solid;
                    int column=0;
                    if (m==grassId)
                    {
                        int run=1;
                        while(ly+run<ey && g[i+run*strideY]==m) run++;
                        int below=0,above=0;
                        while(below<VillagePlan.MaxGrassHeight && y>below && g[w.Idx(x,y-below-1,z)]==m) below++;
                        while(above<VillagePlan.MaxGrassHeight && y+run+above<sy && g[w.Idx(x,y+run+above,z)]==m) above++;
                        cache.grassBelow |= below>0;
                        cache.grassAbove |= above>0;
                        int total=below+run+above;
                        column=(total<<8)|below;
                        mat.m11=run*vs;
                        mat.m13=(y+run*.5f)*vs;
                        finish=GrassColor(village?.GrassFinish(x,z)??0,total);
                        // Слежавшийся дёрн ниже окружающей травы. Корень остаётся
                        // на поверхности, в том числе при временном нажиме ногой.
                        if (total==1)
                        {
                            float flatten=finish==-(int)Finish.Trodden ? .68f :
                                finish==-(int)Finish.Pressed ? .44f : finish==-(int)Finish.Brushed ? .18f : 0;
                            mat.m11-=flatten*vs;
                            mat.m13-=.5f*flatten*vs;
                            if (finish==-(int)Finish.Trodden && Hash(x,71,z)<.38f)
                                finish=-(int)Finish.TroddenShade;
                        }
                    }
                    if (join || damage || finish!=0)
                    {
                        Vector4 wear = damage ? particles.Wear(i,m) : default;
                        wear.w = finish;
                        bool detail = wear.x > 0 || wear.y > 0 || finish!=0;
                        cache.hasSurfaceData |= detail;
                        if (join) wear.z = JoinedFaces(i,x,y,z,rowInner && lx > 0 && lx < ex-1);
                        if(column!=0) wear.z=column;
                        if (detail || wear.z > 0)
                        {
                            cache.wear ??= new Vector4[cache.a.Length][];
                            if (cache.wear[k] == null || cache.wear[k].Length < arr.Length)
                                System.Array.Resize(ref cache.wear[k],arr.Length);
                            cache.wear[k][cn] = wear;
                        }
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
                    if (k == MixedKey)
                    {
                        if (cache.tints == null || cache.tints.Length < arr.Length)
                            System.Array.Resize(ref cache.tints, arr.Length);
                        if (cache.mixOptics == null || cache.mixOptics.Length < arr.Length)
                            System.Array.Resize(ref cache.mixOptics, arr.Length);
                        if (cache.mixedCells == null || cache.mixedCells.Length < arr.Length)
                            System.Array.Resize(ref cache.mixedCells, arr.Length);
                        // Если куб занял место первой верхней грани, переносим
                        // вместе с матрицей её цвет, оптику и адрес для mixDirty.
                        int end = cache.c[k];
                        if (cn != end)
                        {
                            cache.mixedCells[end] = cache.mixedCells[cn];
                            cache.tints[end] = cache.tints[cn];
                            cache.mixOptics[end] = cache.mixOptics[cn];
                        }
                        cache.mixedCells[cn] = ((ushort)(i & (VoxelWorld.ChunkVolume-1)), (byte)s);
                        cache.tints[cn] = MixedTint(i, s, out cache.mixOptics[cn]);
                    }
                    cache.hasCubes = true;
                    arr[cn] = mat;
                    cache.c[k]++;
                }
            }
        if (rows != null) (cache.shadow ??= new ChunkShadow()).Build(rows);
    }

    // Transient contact volumes. Only the draw buffer moves, never the chunk cache.
    int grassId=-1;
    readonly GrassPressure grassPressure=new();
    readonly List<GrassPressure.Contact> contacts=new();

    static Matrix4x4 FrameBar(ChainLink.Frame frame,int step,int y,float vs)
    {
        const float thickness=.58f;
        var center=frame.Center;
        Vector3 size;
        if (y==frame.Top || y==frame.bottom)
        {
            float width=(frame.length-.9f)/(frame.steps-1);
            center+=frame.axis*((step-frame.steps*.5f)*width);
            center.y=y+(y==frame.Top ? thickness*.5f : 1-thickness*.5f);
            size=new Vector3(width,thickness,thickness);
        }
        else
        {
            center+=frame.axis*((frame.Width+thickness)*.5f*(step==1 ? -1 : 1));
            center.y=y+.5f;
            size=new Vector3(thickness,1,thickness);
        }
        return Matrix4x4.TRS(center*vs,Quaternion.FromToRotation(Vector3.right,frame.axis),size*vs);
    }

    public void PlantContact(Vector3 center,Vector3 half,Quaternion rotation,bool round=false)
    {
        contacts.Add(new GrassPressure.Contact(center,half,rotation,voxelSize,round));
    }

    internal void PlantActor(PlayerController actor)
    {
        if(actor==null || actor.life.Dead) return;
        var bounds=actor.Bounds;
        PlantContact(bounds.center,bounds.extents,Quaternion.identity,true);
    }

    internal static int GrassColor(int finish,int height)
    {
        // Сухие верхушки появляются только у отросших стеблей.
        if (height==1)
        {
            if (finish==-(int)Finish.Brushed || finish==-(int)Finish.Pressed || finish==-(int)Finish.Trodden)
                return finish;
            return -(int)(finish==-(int)Finish.Sedge ? Finish.Lawn : Finish.Moss);
        }
        if (height==2) return -(int)Finish.Sedge;
        bool dry=finish==-(int)Finish.Straw || finish==-(int)Finish.Hay;
        if (dry) return -(int)(height<5 ? Finish.Hay : Finish.Straw);
        if (finish==-(int)Finish.Olive && height>=4) return finish;
        return -(int)(height<=4 ? Finish.Fern : height<=6 ? Finish.Meadow : Finish.GrassTip);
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

    public void Render(int viewReserve=0,float elapsed=0)
    {
        if (mats == null) return;
        grassPressure.Advance(elapsed,settings?.grassRecovery??1.2f);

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
        {
            if (!visible[c] || !(w.chunkDirty[c] || w.mixDirty[c])) continue;
            // После поворота в обзор попадают сразу десятки пустых чанков неба.
            // Если и кэш пуст, не нужно запускать ради них параллельную сборку.
            if (w.Windowed && w.materials.Flags(c)==0 && !cc[c].hasCubes && cc[c].shadow==null &&
                cc[c].emitters==null && EmptyChunk(c))
            {
                w.chunkDirty[c] = w.mixDirty[c] = false;
                continue;
            }
            dirtyList[dn++] = c;
        }

        // Для вертикальной камеры запас охватывает поворот в обе стороны.
        // Его граница не поворачивается вместе с кадром. При наклоне камеры
        // оставляем запас вдоль фактических краёв кадра.
        int extra = settings?.prebuildChunks ?? 0;
        if (w.Windowed && viewReserve>0 && extra>0 && visibilityCount>=0)
        {
            float width=2f*viewReserve*VoxelWorld.ChunkSize*voxelSize;
            for (int c=0; c<count && extra>0; c++)
            {
                if (visible[c] || !w.chunkLoaded[c] || !w.chunkDirty[c] || w.materials.Flags(c)==0) continue;
                Bounds bounds=chunkBounds[c];
                bounds.Expand(new Vector3(width,0,width));
                if (topDown ? !InTurnRange(bounds) : !GeometryUtility.TestPlanesAABB(planes,bounds)) continue;
                dirtyList[dn++]=c;
                extra--;
            }
        }

        if (dn > 0)
        {
            // При срезе вдали от границы меняется высота и у второй половины
            // стебля. Обе части должны сжиматься относительно одного корня.
            int layer=w.ncx*w.ncz;
            void RefreshGrass(int n)
            {
                if(w.chunkDirty[n]) return;
                w.chunkDirty[n]=true;
                if(n<count && visible[n] && !w.mixDirty[n]) dirtyList[dn++]=n;
            }
            int initial=dn;
            for(int j=0;j<initial;j++)
            {
                int c=dirtyList[j];
                if(!w.chunkDirty[c]) continue;
                if(cc[c].grassBelow) RefreshGrass(c-layer);
                if(cc[c].grassAbove) RefreshGrass(c+layer);
            }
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
        // Каждый чанк знает свои непустые пакеты. Сохраняем порядок уровней
        // детализации, но не перебираем все оттенки для каждого чанка.
        foreach (var list in materialChunks) list.Clear();
        for (int j=0; j<nearCount; j++)
        {
            int c = dirtyList[j];
            foreach (int k in cc[c].keys) materialChunks[k].Add(c);
        }
        for (int k=0; k<mats.Length; k++) nearChunks[k] = materialChunks[k].Count;
        for (int j=farStart; j<cc.Length; j++)
        {
            int c = dirtyList[j];
            foreach (int k in cc[c].keys) materialChunks[k].Add(c);
        }
        drawingGrid = true;
        for (int k = 0; k < mats.Length; k++)
            if (materialChunks[k].Count != 0 && DrawMaterial(k, nearChunks[k], false))
                DrawMaterial(k, nearChunks[k], true);
        drawingGrid = false;
        DrawPanes();
        contacts.Clear();
        if (settings != null) dust.Render(particles,settings,cube,voxelSize);
    }

    void DrawPanes()
    {
        if (w.panes==null || reg.glass==0) return;
        int k=reg.glass*S+Shade(.5f,reg.vari[reg.glass],.5f,heightShade);
        SelectMesh(k,false);
        buf[k]??=new Matrix4x4[BATCH];
        foreach(var pane in w.panes.active)
        {
            var r=pane.area;
            if(pane.broken || r.yMin>=ViewLimit) continue;
            var size=(Vector3)r.size;
            size.y=Mathf.Min(size.y,ViewLimit-r.yMin);
            var center=r.center;
            center.y=r.yMin+size.y*.5f;
            if(size.x==1) size.x=.14f;
            else size.z=.14f;
            buf[k][cnt[k]++]=Matrix4x4.TRS(center*voxelSize,Quaternion.identity,size*voxelSize);
            if(cnt[k]==BATCH) Flush(k);
        }
        Flush(k);
    }

    // Кубы и открытые поверхности используют общие буферы экземпляров.
    // Второй проход нужен только для оттенков с верхними гранями.
    bool DrawMaterial(int k, int nearCount, bool topOnly)
    {
        bool smooth = Smooth(k);
        int batch = smooth ? MixedBatch : BATCH;
        bool canRound = Near(k,0);
        bool hasTops = false;
        bool noShadow = k == MixedKey || transmitting[k/S] || (mergeShadows && fullBlock[k/S]);
        var chunks = materialChunks[k];
        for (int j = 0; j < chunks.Count; j++)
        {
            int c = chunks[j];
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
            bool grass=k/S==grassId;
            bool press=grass && parting[grassId]>0 && grassPressure.Select(contacts,chunkBounds[c],voxelSize);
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
                if(press)
                {
                    for(int t=cnt[k];t<cnt[k]+take;t++)
                        grassPressure.Apply(ref buf[k][t],ref wearBatch[k][t],voxelSize,parting[grassId]);
                }
                else if (!grass && parting[k/S] > 0 && contacts.Count > 0)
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
