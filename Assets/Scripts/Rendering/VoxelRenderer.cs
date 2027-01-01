using UnityEngine;
using System.Collections.Generic;

public partial class VoxelRenderer
{
    const int S = 8;
    const int BATCH = 1000;
    // Воздух не рисуется: его первый ключ используем для всех смесей.
    const int MixedKey = 0;
    const int MixedBatch = 500;
    static readonly int LiquidTint = Shader.PropertyToID("_LiquidTint");

    class ChunkCache
    {
        public int revision;
        public HashSet<int> special;
        public List<(Vector4 cube,int shade)> stones;
        public bool hasCubes, hasSurfaceData, grassBelow, grassAbove, deform;
        public bool surfaceDeferred, cutSensitive, cut, shadowDeferred;
        public int savedFor=-1;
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
        public (int key,int value)[] finishes;
        public Vector3Int finishChunk;
        public int finishVersion;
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
    // Вспышки проходят тот же отбор, но их свет не зависит от освещённости неба.
    const int MaxShotLights = 8;
    readonly Vector4[] shotPositions = new Vector4[MaxShotLights], shotColors = new Vector4[MaxShotLights];
    static readonly int ShotCount = Shader.PropertyToID("_ShotLightCount");
    static readonly int ShotPositions = Shader.PropertyToID("_ShotPositions");
    static readonly int ShotColors = Shader.PropertyToID("_ShotColors");
    readonly bool[] transmitting = new bool[256];
    readonly byte[] waterGroup = new byte[256];
    readonly Vector4[] emission = new Vector4[256];
    Vector3 eye;
    Camera viewCamera;
    int budget, count, weakestLight;
    public void BeginLights(Camera camera, int limit)
    {
        viewCamera=camera;
        eye = camera.transform.position;
        budget = Mathf.Clamp(limit, 0, lights.Length);
        count = 0;
        weakestLight = -1;
    }

    // One representative per local cluster. Keep the brightest nearby sources.
    void Offer(Emitter e)
    {
        if (budget == 0) return;
        float unit = voxelSize * voxelSize;
        e.score = e.Light(emission).w / (64 * unit + (eye - e.position).sqrMagnitude);
        // Once full, a dimmer candidate cannot win even within its cluster.
        // On a burning house most cells fail this test without scanning the list.
        if(count>=budget)
        {
            if(weakestLight<0)
            {
                weakestLight=0;
                for(int i=1;i<count;i++)
                    if(selected[i].score<selected[weakestLight].score)weakestLight=i;
            }
            if(e.score<=selected[weakestLight].score)return;
        }
        int slot = count;
        for (int i = 0; i < count; i++)
        {
            if ((selected[i].position - e.position).sqrMagnitude < 16 * unit)
            {
                if (selected[i].score >= e.score) return;
                slot = i;
                break;
            }
        }
        if (slot == count && count>=budget)slot=weakestLight;
        if (slot == count) count++;
        if (slot == weakestLight) weakestLight=-1;
        selected[slot] = e;
    }

    internal void WeaponLight(Vector3 cell, Color tint, float brightness)
    {
        if(brightness<.04f || budget==0) return;
        Offer(new Emitter { position=cell*voxelSize, custom=new Vector4(tint.r,tint.g,tint.b,brightness) });
    }

    Vector4 impact;
    bool weaponWave;
    float age = 2;
    Light flash;

    internal void Impact(Vector4 hit,bool weapon=false,float dt=-1)
    {
        age += dt<0 ? Time.deltaTime : dt;
        if (hit.w > 0)
        {
            impact = hit * voxelSize;
            weaponWave=weapon;
            age = 0;
        }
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

    internal bool HasPointLights { get; private set; }

    public void EndLights()
    {
        int lamps=0, shots=0;
        for (int i = 0; i < count; i++)
        {
            var source=selected[i];
            Vector4 c=source.Light(emission);
            if(source.custom.w>0)
            {
                // Сначала самые яркие. Поздняя вспышка не должна уступать место следу дроби.
                int slot=shots;
                while(slot>0 && shotColors[slot-1].w<source.score)
                {
                    if(slot<MaxShotLights)
                    {
                        shotPositions[slot]=shotPositions[slot-1];
                        shotColors[slot]=shotColors[slot-1];
                    }
                    slot--;
                }
                if(slot==MaxShotLights)continue;
                shots=Mathf.Min(shots+1,MaxShotLights);
                var p=source.position;
                float radius=voxelSize*Mathf.Min(25,8+4*Mathf.Sqrt(c.w));
                shotPositions[slot]=new Vector4(p.x,p.y,p.z,1/(radius*radius));
                var tint=new Color(c.x,c.y,c.z);
                if(QualitySettings.activeColorSpace==ColorSpace.Linear)tint=tint.linear;
                shotColors[slot]=new Vector4(tint.r*c.w,tint.g*c.w,tint.b*c.w,source.score);
                continue;
            }
            if (!lights[lamps]) lights[lamps] = new GameObject("Material light").AddComponent<Light>();
            Light l = lights[lamps++];
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.transform.position = source.position;
            l.color = new Color(c.x,c.y,c.z);
            l.range = voxelSize * 10;
            l.intensity = 18 * voxelSize * voxelSize * c.w;
            l.enabled = true;
        }
        for(int i=lamps;i<lights.Length;i++)if(lights[i])lights[i].enabled=false;
        if(shots>0)
        {
            Shader.SetGlobalVectorArray(ShotPositions,shotPositions);
            Shader.SetGlobalVectorArray(ShotColors,shotColors);
        }
        HasPointLights = lamps>0 || (flash && flash.enabled);
        Shader.SetGlobalInt(ShotCount,shots);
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
    readonly bool[] beveled = new bool[256];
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
        bool pixels=options.surfaceDetail && options.pixelVoxels;
        Shader.SetGlobalFloat("_CellPixelsEnabled",pixels?1:0);
        if(fp!=null) { fp.pixelRenderer=this; fp.pixelVoxels=pixels; }
        cullChunks = options.frustumCulling;
        useGrid = lighting.Update(options,voxelSize,daylight,Time.unscaledTime);
        Shader.SetGlobalVector("_VoxelQuality", new Vector4(options.cracks,options.scorch,
            options.surfaceDetail ? 0 : 1,options.refraction ? 0 : 1));
        float radius = Mathf.Clamp(options.radius,.01f,.25f);
        if (options.rounded && (!rounded || lastRadius != radius))
        {
            if (rounded) Object.Destroy(rounded);
            lastRadius = radius;
            rounded = RoundedBlock.Build(radius);
        }
    }

    internal void ResetEffects() { dust.Clear(); age=2; grassPressure.Clear(); gridBatch?.ClearGrass(); contacts.Clear(); Shader.SetGlobalInt(ShotCount,0); }

    internal void Suspend()
    {
        HasPointLights = false;
        Shader.SetGlobalInt(ShotCount,0);
        Shader.SetGlobalVector(ViewCut,Vector4.zero);
        ReleaseGpu();
        lighting.Dispose();
        useGrid = false;
        Shader.SetGlobalVector("_LightResponse",Vector4.zero);
        Shader.SetGlobalVector("_VoxelQuality",Vector4.zero);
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
    Bounds[] groupBounds;
    bool[] visible, shadowOnly, distantShadow;
    // Keep slot order stable for the material and shadow passes.
    int[] viewSlots;
    int viewSlotCount;
    float boundsVoxelSize = -1f;
    readonly Plane[] planes = new Plane[6];

    // Направленный свет для расчёта области теней
    Light sun;
    bool lampOnly, lampActive;
    PlayerSight lampSight;

    internal void LampShadows(in PlayerSight sight, bool active)
    {
        lampOnly=true;
        lampActive=active;
        lampSight=sight;
    }
    int sunSearchFrame = -1000;

    // Таблица "клетка не закрывает соседа" по ID материала.
    // Заполняется один раз перед пересборкой, во время пересборки только читается
    readonly bool[] openTab = new bool[256], closedBlock = new bool[256];

    // Список чанков для пересборки в этом кадре и параллельное тело цикла
    readonly int[] dirtyList;
    List<int>[] materialChunks;
    int[] nearChunks;
    readonly System.Action<int> rebuildBody, shadowBody;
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
        shadowBody = k => RefreshShadow(dirtyList[k]);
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
        ReleaseGpu();
        finishVersion++;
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
        System.Array.Clear(w.plume,0,w.plume.Length);
        w.plume[0]=true;
        for (int i = 1; i < n; i++)
        {
            var d = library.materials[i];
            if(d.name=="Grass" && d.kind==MatKind.Plant && d.passThrough) grassId=i;
            var light=GridLighting.LightColor(d);
            emission[i] = new Vector4(light.r,light.g,light.b,d.glow);
            transmitting[i] = d.transmission > 0;
            w.plume[i]=(d.kind is MatKind.Gas or MatKind.Effect) && (transmitting[i] || reg.size[i]<1f);
            fullBlock[i] = !transmitting[i] && reg.size[i] == 1f &&
                (d.kind == MatKind.Solid || d.kind == MatKind.Powder);
            beveled[i] = fullBlock[i] && d.bevel > 0;
            if (fullBlock[i] && !caster) caster = mats[i*S];
            optics[i] = new Vector4(Mathf.Clamp01(d.transmission), 1-Mathf.Clamp01(d.roughness),
                d.pattern == SurfacePattern.Ripples ? Mathf.Clamp01(d.detail) : 0, Mathf.Clamp01(d.metallic));
            parting[i] = d.kind == MatKind.Plant && d.passThrough ? Mathf.Clamp01(d.parting) : 0;
            for (int s = 0; s < S; s++)
            {
                float f = ShadeFactor(s);
                Color c = new Color(d.color.r * f, d.color.g * f, d.color.b * f, 1f);
                palette[i * S + s] = new Vector4(c.r, c.g, c.b, Mathf.Max(0f, d.glow));
                var m = mats[i * S + s];
                ApplySurface(m, d, c, s);
                m.SetFloat("_GrassStencil",i==grassId ? 1 : 0);
                m.SetFloat("_CellNature",d.name switch {
                    "Dirt" or "Mud" or "Sand" or "Gravel" or "Clay" => 1,
                    "Grass" => 2, "Leaves" => 3, "Wood" => 4, _ => 0 });
                if(i==grassId)
                {
                    m.renderQueue=2010;
                    m.SetFloat("_Bevel",0);
                    m.SetShaderPassEnabled("ShadowCaster",false);
                }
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
            DisposeGeometry();
            cc = new ChunkCache[w.chunkCount];
            alternate=new ChunkCache[w.ncx*w.ncz];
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
        m.SetFloat("_PixelStrength",PixelStrength(d));
        m.SetColor("_PixelColor",d.color);
        m.SetVector("_Pattern", new Vector4((int)d.pattern, Mathf.Clamp01(d.detail),
            Mathf.Clamp(d.patternScale, .25f, 4), d.glow));
    }

    public void Dispose()
    {
        DisposeGeometry();
        foreach (var light in lights) if (light) Object.Destroy(light.gameObject);
        Suspend();
        if (waterTop != cube) Object.Destroy(waterTop);
        if (rounded) Object.Destroy(rounded);
        dust.Dispose();
        if (flash) Object.Destroy(flash.gameObject);
        if (mats != null) foreach (var m in mats) if (m != null) Object.Destroy(m);
    }

    internal bool Emits(int id) => emission[id].w>0;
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

    bool LiquidAt(int x,int y,int z)
    {
        if(!w.In(x,y,z))return false;
        byte id=w.g[w.Idx(x,y,z)];
        return id<reg.n && reg.kind[id]==MatKind.Liquid;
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
    // Поток сборки оставляет по одному освободившемуся массиву каждого
    // размера от 8 до 256 (до 31,5 КиБ). Читается только заполненная часть.
    [System.ThreadStatic] static Matrix4x4[][] spareMatrices;

    static Matrix4x4[] GrowMatrices(Matrix4x4[] previous,int size)
    {
        const int max=256;
        var spare=spareMatrices??=new Matrix4x4[max/8+1][];
        Matrix4x4[] next=null;
        if(size<=max)
        {
            next=spare[size/8];
            spare[size/8]=null;
        }
        next??=new Matrix4x4[size];
        if(previous!=null)
        {
            System.Array.Copy(previous,next,previous.Length);
            if(previous.Length<=max)spare[previous.Length/8]=previous;
        }
        return next;
    }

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

    static float ShadeFactor(int s)=>Mathf.Lerp(.55f,1.3f,s/(float)(S-1));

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
        public byte material, finish, joined;
        public int index;
        public float noise;
    }

    internal void QueueBody(List<BodyVoxel> surface, Matrix4x4 transform, float step, float worldStep, float strength, byte[] damage, int revision, Bounds bounds,byte[] voxels=null)
    {
        if (mats == null) return;
        bool deform=waveFrame!=null && waveFrame.AffectsBody(voxels);
        if (!deform && bodyBatch!=null && bodyBatch.Body(surface,revision,transform,bounds,step,damage)) return;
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
            if(deform && waveFrame.TryBody(voxels,voxel.index,out var pose))pose.Apply(ref matrix);
            if (buf[k] == null) buf[k] = new Matrix4x4[BATCH];
            SelectMesh(k,Near(k,(center-eye).sqrMagnitude));
            float amount = damage != null && voxel.index < damage.Length ? damage[voxel.index]/255f : 0;
            AddWear(k,cnt[k],new Vector4(amount,amount,PixelMask(voxel.joined,voxel.noise),-voxel.finish));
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
        AddWear(k,cnt[k],new Vector4(0,0,PixelMask(0,noise),0));
        buf[k][cnt[k]++] = matrix;
        if (cnt[k] == BATCH) Flush(k);
    }

    internal void FlushBodies()
    {
        bodyBatch?.Draw();
        if (cnt == null) return;
        for (int k = S; k < cnt.Length; k++) Flush(k);
    }

    // У прозрачных экземпляров, включая оконные листы, нет геометрии в карте теней.
    bool CastsShadow(int k) => k!=MixedKey && k/S!=grassId && !transmitting[k/S] &&
        !(drawingGrid && mergeShadows && fullBlock[k/S]);

    void Flush(int k, bool topOnly = false)
    {
        if (cnt[k] == 0) return;
        long t0 = PerfStats.Now();
        var rp = new RenderParams(mats[k]);
        bool cast = shadows && !topOnly && CastsShadow(k);
        rp.shadowCastingMode = cast ? UnityEngine.Rendering.ShadowCastingMode.On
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
        if (cast && curvedBatch[k] && settings.simpleRoundedShadows)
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
    int boundsVersion, boundsMinX, boundsMinZ;
    float prebuildAfter;
    Vector3 prebuildDirection;
    internal bool HasViewPlanes=>visibilityCount>=0;
    int visibilityCount = -1, visibilityVersion;
    Vector3 visibilitySweep;
    readonly Plane[] nextPlanes = new Plane[6];
    void BuildBounds()
    {
        int cntC = w.chunkCount;
        bool overlap=w.Windowed && boundsVersion>0 && boundsVoxelSize==voxelSize &&
            chunkBounds!=null && chunkBounds.Length==cntC;
        if (chunkBounds == null || chunkBounds.Length != cntC)
        {
            chunkBounds = new Bounds[cntC];
            groupBounds = new Bounds[(cntC+ViewGroup-1)/ViewGroup];
            visible = new bool[cntC];
            viewSlots = new int[cntC];
            shadowOnly = new bool[cntC];
            distantShadow = new bool[cntC];
        }
        float vs = voxelSize;
        // Перекрывающиеся колонки сохраняют и мировой центр, и слот.
        for(int bz=w.MinZ;bz<w.MaxZ;bz+=VoxelWorld.ChunkSize)
        for(int bx=w.MinX;bx<w.MaxX;bx+=VoxelWorld.ChunkSize)
        {
            if(overlap && (uint)(bx-boundsMinX)<w.sx && (uint)(bz-boundsMinZ)<w.sz) continue;
            for(int cy=0;cy<w.ncy;cy++)
            {
                int c=w.Slot(bx>>VoxelWorld.ChunkBits,cy,bz>>VoxelWorld.ChunkBits);
                int by=cy<<VoxelWorld.ChunkBits;
                int ex = Mathf.Min(VoxelWorld.ChunkSize, w.MaxX - bx);
                int ey = Mathf.Min(VoxelWorld.ChunkSize, w.sy - by);
                int ez = Mathf.Min(VoxelWorld.ChunkSize, w.MaxZ - bz);
                // Запас в 1 воксель: кубы чуть выходят за границы клетки
                var center = new Vector3((bx + ex * 0.5f) * vs, (by + ey * 0.5f) * vs, (bz + ez * 0.5f) * vs);
                var sizeV = new Vector3(ex + 2f, ey + 2f, ez + 2f) * vs;
                chunkBounds[c] = new Bounds(center, sizeV);
                groupBounds[c/ViewGroup]=default;
            }
        }
        GroupBounds(chunkBounds,groupBounds);
        // Во время серии сдвигов полезна полоса впереди. После остановки
        // снова готовим запас на поворот в обе стороны.
        if (w.Windowed && boundsVersion>0 && boundsVersion!=w.WindowVersion)
        {
            prebuildDirection=new Vector3(System.Math.Sign(w.MinX-boundsMinX),0,System.Math.Sign(w.MinZ-boundsMinZ));
            prebuildAfter=Time.unscaledTime+.15f;
        }
        boundsMinX=w.MinX;
        boundsMinZ=w.MinZ;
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

    // Смещение вдоль света в проекции на нормаль плоскости. Знак важен:
    // тень может выйти за одну грань раньше, чем дойдёт до другой.
    internal struct ChunkPlane
    {
        public Vector3 normal, absolute;
        public float distance, sweep;

        public ChunkPlane(Plane plane, Vector3 direction)
        {
            normal = plane.normal;
            distance = plane.distance;
            absolute = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            sweep = Vector3.Dot(normal,direction);
        }
    }

    readonly ChunkPlane[] chunkPlanes = new ChunkPlane[6];
    float shadowInset;

    internal static bool InView(ChunkPlane[] tests, Plane[] planes, Bounds box, Vector3 sweep,
        float vs, out bool shadow, float farInset = 0) =>
        InView(tests,planes,box,sweep,vs,out shadow,out _,farInset);

    static bool InView(ChunkPlane[] tests, Plane[] planes, Bounds box, Vector3 sweep,
        float vs, out bool shadow, out bool distant, float farInset)
    {
        Vector3 c = box.center, e = box.extents;
        // Общий интервал сдвига AABB вдоль луча до нижней границы мира.
        // У горизонтального луча длину ограничивают сами плоскости камеры.
        float enter = 0, exit = sweep.y < 0 ? Mathf.Max(0,c.y+e.y+vs)/-sweep.y : float.MaxValue;
        const float epsilon = .001f;
        bool edge = false;
        shadow = distant = false;
        for (int i=0; i<tests.Length; i++)
        {
            ref var p = ref tests[i];
            float margin = c.x*p.normal.x + c.y*p.normal.y + c.z*p.normal.z + p.distance +
                (e.x*p.absolute.x + e.y*p.absolute.y + e.z*p.absolute.z);
            if (margin < -epsilon)
            {
                shadow=true;
                // Ближняя полоса может войти в кадр целиком при следующем
                // сдвиге. Проверяем увеличенный по XZ бокс на тех же плоскостях.
                if (margin < -vs*VoxelWorld.ChunkSize*(p.absolute.x+p.absolute.z)) distant=true;
            }
            else if (margin <= epsilon) edge = true;
            // Дальность URP ограничивает получателя тени. Сам объект
            // остаётся видимым вплоть до дальней плоскости камеры.
            float space = margin + epsilon - (i==5 ? farInset : 0);
            if (space < 0)
            {
                if (p.sweep <= 0) return !shadow && GeometryUtility.TestPlanesAABB(planes,box);
                enter = Mathf.Max(enter,-space/p.sweep);
            }
            else if (p.sweep < 0) exit = Mathf.Min(exit,space/-p.sweep);
            if (enter > exit) return !shadow && GeometryUtility.TestPlanesAABB(planes,box);
        }
        if (edge && !shadow) shadow = !GeometryUtility.TestPlanesAABB(planes,box);
        return !shadow || sweep != Vector3.zero;
    }

    // При виде сверху диагональ кадра описывает круг. Даже после остановки
    // камеры можно понемногу готовить чанки следующего поворота, включая тени.
    Vector3 turnCenter;
    float turnSlope, turnRadius;
    bool topDown;

    bool InTurnRange(Bounds box)
    {
        // Ближайшая к центру поворота точка отрезка тени в плоскости XZ.
        // На закате прямоугольник между концами мог накрывать всё окно.
        var ray = new Vector2(visibilitySweep.x,visibilitySweep.z);
        var delta = new Vector2(turnCenter.x-box.center.x,turnCenter.z-box.center.z);
        float along = ray.sqrMagnitude>0 ? Mathf.Max(0,Vector2.Dot(delta,ray)/ray.sqrMagnitude) : 0;
        if (visibilitySweep.y < 0)
            along = Mathf.Min(along,(box.max.y+voxelSize)/-visibilitySweep.y);
        float bottom = visibilitySweep.y < 0 ? -voxelSize : box.min.y;
        float radius = turnRadius + turnSlope * Mathf.Max(0,turnCenter.y-bottom);
        radius += new Vector2(box.extents.x,box.extents.z).magnitude;
        return (delta-ray*along).sqrMagnitude <= radius*radius;
    }

    // В кольцевом окне соседние слоты могут оказаться по разные стороны
    // карты. При сдвиге BuildBounds обнуляет только затронутые группы.
    // У каждой готовой группы ненулевая ширина даже на неполном краю.
    internal const int ViewGroup=8;
    internal static void GroupBounds(Bounds[] chunks,Bounds[] groups)
    {
        for(int g=0;g<groups.Length;g++)
        {
            if(groups[g].extents.x>0)continue;
            int first=g*ViewGroup,stop=Mathf.Min(first+ViewGroup,chunks.Length);
            Vector3 lo=chunks[first].min,hi=chunks[first].max;
            for(int i=first+1;i<stop;i++)
            {
                lo=Vector3.Min(lo,chunks[i].min);
                hi=Vector3.Max(hi,chunks[i].max);
            }
            // Запас на округление центра в мировых координатах.
            groups[g]=new Bounds((lo+hi)*.5f,hi-lo+Vector3.one*.004f);
        }
    }

    // Без направленных теней нужна только прямая видимость. Отбрасываем
    // группы целиком, сохраняя исходный порядок слотов для пакетов GPU.
    internal static int DirectView(Plane[] planes,Bounds[] chunks,Bounds[] groups,
        bool[] loaded,int count,bool[] visible,int[] slots)
    {
        System.Array.Clear(visible,0,count);
        int n=0;
        for(int first=0;first<count;first+=ViewGroup)
        {
            if(!GeometryUtility.TestPlanesAABB(planes,groups[first/ViewGroup]))continue;
            int stop=Mathf.Min(first+ViewGroup,count);
            for(int c=first;c<stop;c++)
            {
                if(!loaded[c] || !GeometryUtility.TestPlanesAABB(planes,chunks[c]))continue;
                visible[c]=true;
                slots[n++]=c;
            }
        }
        return n;
    }

    // Пометить, какие чанки видит камера в этом кадре (с учётом теней от невидимых чанков)
    void UpdateVisibility(int count)
    {
        if (chunkBounds == null || chunkBounds.Length != w.chunkCount || boundsVoxelSize != voxelSize || boundsVersion != w.WindowVersion)
            BuildBounds();

        // Match the camera providing the eye and the cut plane, including
        // manual renders where the target is disabled between draws.
        Camera cam = cullChunks ? (viewCamera ? viewCamera : Camera.main) : null;

        Vector3 sweep = Vector3.zero;
        if (cam != null && shadows && !lampOnly)
        {
            Light l = FindSun();
            if (l != null && l.shadows != LightShadows.None)
            {
                Vector3 fwd = l.transform.forward;
                float down = -fwd.y;
                // На восходе и закате не отключаем отсечение. Сохраняем
                // направление луча и при почти нулевом снижении.
                sweep = fwd / Mathf.Max(down, .00001f);
            }
        }

        if (cam == null)
        {
            visibilityCount = -1;
            viewSlotCount=0;
            for (int c = 0; c < count; c++)
            {
                visible[c] = w.chunkLoaded[c];
                shadowOnly[c] = false;
                if(visible[c])viewSlots[viewSlotCount++]=c;
            }
            return;
        }

        // Неподвижная камера над тем же окном. Сравнение точное, чтобы не
        // пропускать мелкие перемещения камеры или границы тени.
        GeometryUtility.CalculateFrustumPlanes(cam, nextPlanes);
        float inset = 0;
        if (sweep != Vector3.zero && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline
            is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset pipeline)
            inset = Mathf.Max(0,nextPlanes[5].GetDistanceToPoint(cam.transform.position)
                - pipeline.shadowDistance - voxelSize);
        bool same = visibilityCount == count && visibilityVersion == w.loadVersion &&
            visibilitySweep.Equals(sweep) && shadowInset == inset;
        shadowInset = inset;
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
        if(sweep==Vector3.zero)
        {
            System.Array.Clear(shadowOnly,0,count);
            System.Array.Clear(distantShadow,0,count);
            viewSlotCount=DirectView(planes,chunkBounds,groupBounds,w.chunkLoaded,count,visible,viewSlots);
            return;
        }
        viewSlotCount=0;
        for (int c = 0; c < count; c++)
        {
            visible[c] = w.chunkLoaded[c] && InView(chunkPlanes,planes,chunkBounds[c],sweep,voxelSize,
                out shadowOnly[c],out distantShadow[c],shadowInset);
            if(visible[c])viewSlots[viewSlotCount++]=c;
        }
    }

    // Таблица "клетка не закрывает соседа": заполняется один раз перед пересборкой
    void FillOpenTab()
    {
        int n = reg.n;
        for (int q = 0; q < 256; q++)
        {
            openTab[q] = q == 0 || (q < n && OpenVisual(q));
            closedBlock[q]=fullBlock[q] && !openTab[q];
        }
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

        return ChunkShadow.JoinedFaces(w,fullBlock,i,x,y,z);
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

    int finishVersion;
    HouseWorld houseWorld;
    internal HouseWorld buildings
    {
        get => houseWorld;
        set { houseWorld=value; finishVersion++; }
    }

    // Деревня задаёт отделку по координатам и материалу. При повторном
    // перестроении из-за крови, воды или разрушений не ищем участок заново.
    // Два слоя по XZ, ключ содержит и точную высоту, и материал. Конфликт
    // адресов только вытесняет запись. Сами повреждения и пятна всегда свежие.
    int SurfaceFinish(ChunkCache cache,int index,int x,int y,int z,byte id)
    {
        var plan=buildings.village;
        if(plan==null)return id==grassId ? 0 : buildings.FinishAt(x,y,z,id);
        if(cache.revision<2)return id==grassId ? plan.GrassFinish(x,z) : plan.FinishAt(x,y,z,id,markFence:true);
        const int slots=2*VoxelWorld.ChunkSize*VoxelWorld.ChunkSize;
        cache.finishes??=new (int,int)[slots];
        ref var entry=ref cache.finishes[index&(slots-1)];
        int key=(id<<VoxelWorld.ChunkShift)|(index&(VoxelWorld.ChunkVolume-1));
        if(entry.key!=key)
        {
            int value=id==grassId ? plan.GrassFinish(x,z) : plan.FinishAt(x,y,z,id,markFence:true);
            entry=(key,value);
        }
        return entry.value;
    }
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
        ViewLimit=limit;
    }

    // Переключение камеры не меняет сетку мира. На одну колонку хранится
    // максимум один запасной вариант среза. Страницы GPU привязаны к самому
    // ChunkCache, поэтому при возврате сохраняется и загруженная геометрия.
    int cutStart;
    ChunkCache[] alternate;
    bool CutChanged(int c) => cc[c].cutSensitive && cc[c].cut!=(c>=cutStart);

    bool SelectSurface(int c)
    {
        var current=cc[c];
        ref var spare=ref alternate[c%alternate.Length];
        if (w.chunkDirty[c] || w.plumeDirty[c] || w.mixDirty[c])
        {
            // Изменился мир или состав смеси. Старый вариант больше не годится.
            if(spare!=null && spare.savedFor==c) spare.savedFor=-1;
            if(CutChanged(c)) w.chunkDirty[c]=true;
            return true;
        }
        if(!CutChanged(c)) return true;

        var next=spare;
        bool reuse=next!=null && next.savedFor==c;
        current.savedFor=c;
        spare=current;
        cc[c]=next??new ChunkCache(mats.Length);
        if(reuse) return NeedsSurface(c);
        w.chunkDirty[c]=true;
        return true;
    }

    void DisposeGeometry()
    {
        if(cc!=null) foreach(var cache in cc) cache.shadow?.Dispose();
        if(alternate!=null) foreach(var cache in alternate) cache?.shadow?.Dispose();
    }

    // Пересобрать кэш матриц одного чанка.
    // Можно вызывать из разных потоков для разных чанков: пишет только в cc[chunk],
    // читает мир, реестр и openTab (последний не меняется во время пересборки).
    static readonly byte[] emptyChunk = new byte[VoxelWorld.ChunkVolume];
    bool EmptyChunk(int chunk) => System.MemoryExtensions.SequenceEqual<byte>(
        new System.ReadOnlySpan<byte>(w.g,w.ChunkBase(chunk),VoxelWorld.ChunkVolume),emptyChunk);

    // При обычных источниках света нужно собрать также список излучателей.
    // На резервные чанки за кадром это упрощение не распространяется.
    bool ShadowsOnly(int c) => mergeShadows && visible[c] && shadowOnly[c] && distantShadow[c] && (useGrid || budget==0);
    bool NeedsSurface(int c) => cc[c].surfaceDeferred && !ShadowsOnly(c);

    bool InShadowRange(int c) => !lampOnly ||
        lampActive && lampSight.Overlaps(chunkBounds[c],voxelSize,true);

    // Луч повернулся к статичному участку. Обновляем только грани для карты
    // теней, без нового расчёта травы, жидкости, окраски и загрузки кубов.
    void RefreshShadow(int c)
    {
        var cache=cc[c];
        cache.shadowDeferred=false;
        (cache.shadow??=new ChunkShadow()).BuildChunk(w,fullBlock,c,ViewLimit);
    }

    void RebuildBatch(int count,System.Action<int> work)
    {
        if (parallelRebuild && count>=4)
        {
            int thr=rebuildThreads>0 ? rebuildThreads : Mathf.Min(8,System.Environment.ProcessorCount);
            popt.MaxDegreeOfParallelism=Mathf.Max(1,thr);
            System.Threading.Tasks.Parallel.For(0,count,popt,work);
        }
        else for(int i=0;i<count;i++) work(i);
    }

    void ResetSurface(ChunkCache cache,int chunk,bool reveal,out uint[] rows)
    {
        cache.revision++;
        cache.special?.Clear();
        cache.stones?.Clear();
        // Смена ракурса сама по себе не меняет уже собранную тень.
        if (!reveal) cache.shadowDeferred=mergeShadows && !InShadowRange(chunk);
        rows = mergeShadows && !reveal && !cache.shadowDeferred ? ChunkShadow.Begin() : null;
        cache.surfaceDeferred=false;
        cache.cutSensitive=false;
        cache.cut=chunk>=cutStart;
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
    }

    void Rebuild(int chunk)
    {
        var cache = cc[chunk];
        var stains = w.stains?.marks.Page(chunk);
        bool shadowsOnly=ShadowsOnly(chunk);
        bool reveal=!w.chunkDirty[chunk] && cache.surfaceDeferred && !shadowsOnly;
        if (!reveal && !w.chunkDirty[chunk] && w.mixDirty[chunk])
        {
            // Порядок экземпляров, высота и освещение остались прежними.
            int start = w.ChunkBase(chunk);
            for (int k = 0; k < cache.c[MixedKey]; k++)
            {
                var cell = cache.mixedCells[k];
                cache.tints[k] = MixedTint(start + cell.local, cell.shade, out cache.mixOptics[k]);
            }
            if(!w.plumeDirty[chunk])return;
        }

        bool plumeOnly=!w.chunkDirty[chunk] && w.plumeDirty[chunk] && !reveal;
        uint[] rows=null;
        if(plumeOnly)
        {
            // Moving fire and smoke have their own material batches. Leave the
            // solid GPU page, merged shadow mesh and liquid corners intact.
            for(int j=cache.keys.Count-1;j>=0;j--)
            {
                int k=cache.keys[j];
                if(k==MixedKey || !w.plume[k/S])continue;
                cache.c[k]=0;
                cache.keys.RemoveAt(j);
            }
            if(cache.emitters!=null)
            {
                var emitters=cache.emitters;
                int keep=0;
                for(int j=0;j<emitters.Count;j++)
                {
                    var e=emitters[j];
                    if(!w.plume[e.id])emitters[keep++]=e;
                }
                emitters.RemoveRange(keep,emitters.Count-keep);
            }
            cache.hasCubes=cache.keys.Count!=0;
            System.Threading.Interlocked.Increment(ref PerfStats.plumeRebuilds);
        }
        else ResetSurface(cache,chunk,reveal,out rows);


        var g = w.g;
        if ((plumeOnly || w.Windowed && w.materials.Flags(chunk) == ChunkFlags.None) && EmptyChunk(chunk))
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
        if(!plumeOnly && village!=null)
        {
            // В кольцевом окне тот же слот может получить другой участок.
            var coords=new Vector3Int(cx,cy,cz);
            if(cache.finishVersion!=finishVersion || cache.finishChunk!=coords)
            {
                if(cache.finishes!=null)System.Array.Clear(cache.finishes,0,cache.finishes.Length);
                cache.finishChunk=coords;
                cache.finishVersion=finishVersion;
            }
        }
        int bx = cx << VoxelWorld.ChunkBits;
        int by = cy << VoxelWorld.ChunkBits;
        int bz = cz << VoxelWorld.ChunkBits;
        int ex = Mathf.Min(VoxelWorld.ChunkSize, sx - bx);
        int ey = Mathf.Min(VoxelWorld.ChunkSize, sy - by);
        int ez = Mathf.Min(VoxelWorld.ChunkSize, sz - bz);
        int baseI = chunk << VoxelWorld.ChunkShift;

        int strideZ = 1 << VoxelWorld.ChunkBits;
        int strideY = 1 << (2 * VoxelWorld.ChunkBits);
        // Два машинных слова на строку. В воздухе и над крышами пропускаем
        // пустую строку целиком, в том числе при обновлении только дыма.
        var words=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,ulong>(
            new System.ReadOnlySpan<byte>(g,baseI,VoxelWorld.ChunkVolume));
        bool unmixed=!w.HasMixturePage(chunk);
        bool dryFaces=unmixed;
        for(int face=0;face<6 && dryFaces;face++)
        {
            int neighbor=w.Neighbor(chunk,face);
            if(neighbor>=0 && w.HasMixturePage(neighbor)) dryFaces=false;
        }
        int cachedLayer = -1;
        float[] heights = null;

        for (int ly = 0; ly < ey; ly++)
            for (int lz = 0; lz < ez; lz++)
            {
                int rowBase = baseI | (ly << (2 * VoxelWorld.ChunkBits)) | (lz << VoxelWorld.ChunkBits);
                int word=(rowBase-baseI)>>3;
                if ((words[word]|words[word+1])==0)continue;
                bool rowInner = ly > 0 && ly < ey - 1 && lz > 0 && lz < ez - 1;
                for (int lx = 0; lx < ex; lx++)
                {
                    int i = rowBase | lx;
                    byte m = g[i];
                    if (m == 0 || m >= n || plumeOnly && !w.plume[m]) continue;

                    int x = bx + lx, y = by + ly, z = bz + lz;
                    // При срезе меняются только блоки с перекрытием сверху.
                    // Для жидкости учитываем также высоты общих углов.
                    if (ly==VoxelWorld.ChunkMask && !cache.cutSensitive && y+1<sy &&
                        (kind[m]==MatKind.Liquid || g[w.Idx(x,y+1,z)]!=0))
                        cache.cutSensitive=true;
                    // Соседние кубы травы образуют одну колонку до границы чанка.
                    // При срезе или пожаре пересобирается только изменённый участок.
                    if (shadowsOnly && m==grassId)
                    {
                        // Связь со второй частью стебля нужна для последующих правок.
                        cache.grassBelow |= ly==0 && y>0 && g[w.Idx(x,y-1,z)]==m;
                        cache.grassAbove |= ly==ey-1 && y+1<sy && g[w.Idx(x,y+1,z)]==m;
                        cache.surfaceDeferred=true;
                        continue;
                    }
                    if(m==grassId && ly>0 && g[i-strideY]==m) continue;
                    // У погребённой клетки нет ни видимой поверхности, ни теневых
                    // граней. Внутри чанка известны все шесть адресов без w.Idx.
                    bool inner=rowInner && lx>0 && lx<ex-1;
                    if(inner && unmixed && m!=grassId && y+1!=ViewLimit &&
                        closedBlock[g[i-1]] && closedBlock[g[i+1]] &&
                        closedBlock[g[i-strideY]] && closedBlock[g[i+strideY]] &&
                        closedBlock[g[i-strideZ]] && closedBlock[g[i+strideZ]]) continue;
                    int joined=-1;
                    if (fullBlock[m] && (rows!=null || (!inner && dryFaces)))
                    {
                        joined=JoinedFaces(i,x,y,z,inner);
                        if (rows!=null) ChunkShadow.AddFaces(rows,x,y,z,y+1==ViewLimit ? joined & ~8 : joined);
                        // У полностью закрытого слоя земли поверхность не понадобится
                        // даже после поворота камеры. На дне остаётся только тень.
                        if (dryFaces && y+1!=ViewLimit &&
                            (joined==63 || (joined==(63 & ~4) && w.Windowed && y==0))) continue;
                    }
                    // Оставшиеся непрозрачные объекты (например, тонкие опоры)
                    // отбрасывают тень собственной сеткой и идут по обычному пути.
                    if (shadowsOnly && (fullBlock[m] || transmitting[m]))
                    {
                        cache.surfaceDeferred=true;
                        continue;
                    }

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
                    else if (inner)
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
                    if (village!=null && y+1<sy && kind[m]==MatKind.Solid &&
                        w.plume[g[ly<VoxelWorld.ChunkMask ? i+strideY : w.Idx(x,y+1,z)]])
                    {
                        int stones=village.LooseStones(x,y,z,m);
                        if (stones>0) ScatterStones(cache,x,y,z,stones);
                    }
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
                        // У одиночной капли меньше четверти клетки сокращаем площадь.
                        // Как только она соединится с лужей, грани снова общие.
                        else if(m==reg.blood && mass[i]<LiquidSystem.Unit && !capped &&
                            !LiquidAt(x,y-1,z) && !LiquidAt(x-1,y,z) && !LiquidAt(x+1,y,z) &&
                            !LiquidAt(x,y,z-1) && !LiquidAt(x,y,z+1))
                            sc*=Mathf.Sqrt(mass[i]/LiquidSystem.Unit);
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
                    // При повороте открывается много малых пакетов отдельных
                    // оттенков. У травы и жидкости один тон на большую группу.
                    if (arr == null || cn==arr.Length)
                        cache.a[k]=arr=GrowMatrices(arr,cn>0 ? cn*2 : m==grassId || fluid ? 64 : 8);
                    // Скос нормалей у обычного куба тоже требует маски соседей.
                    bool join = beveled[m] || (joinBlocks && fullBlock[m]);
                    int finish = buildings!=null && (kind[m]==MatKind.Solid || m==grassId)
                        ? SurfaceFinish(cache,i,x,y,z,m) : 0;
                    if (village!=null && village.FrameAt(x,y,z,m,out var frame,out int step))
                    {
                        (cache.special??=new HashSet<int>()).Add(k);
                        mat=FrameBar(frame,step,y,vs);
                        join=false;
                        finish=-(VillagePlan.FenceFlag | (int)Finish.Zinc);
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
                        finish=GrassColor(finish,total);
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
                        if(stains!=null && damage)
                        {
                            uint mark=stains[i & (VoxelWorld.ChunkVolume-1)];
                            byte liquid=(byte)(mark>>8);
                            if((byte)mark==m && liquid<n)
                                reg.stainStyles[liquid].Encode(ref wear,mark);
                        }
                        wear.w = finish;
                        bool detail = wear.x > 0 || wear.y > 0 || finish!=0;
                        if (join)
                        {
                            if (joined<0) joined=JoinedFaces(i,x,y,z,inner);
                            wear.z = y+1==ViewLimit ? joined & ~8 : joined;
                        }
                        if(column!=0) wear.z=column;
                        if (detail || wear.z > 0)
                        {
                            cache.hasSurfaceData |= detail || beveled[m];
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

    ImpactWaves waveFrame;

    public void Render(int viewReserve=0,float elapsed=0)
    {
        if (mats == null) return;
        waveFrame=particles?.waves;
        if(waveFrame!=null && waveFrame.Count>0)waveFrame.Evaluate(strengthPercent:settings?.impactWaveStrength??100);
        else waveFrame=null;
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
        cutStart=ViewLimit==w.sy ? w.chunkCount : count-w.ncx*w.ncz;
        UpdateVisibility(count);
        BeginGpu(elapsed);

        // Пересобираем только видимые грязные чанки; невидимые остаются грязными до появления в кадре
        long t0 = PerfStats.Now();
        int dn = 0;
        for (int i=0;i<viewSlotCount;i++)
        {
            int c=viewSlots[i];
            if (!(w.chunkDirty[c] || w.plumeDirty[c] || w.mixDirty[c] || NeedsSurface(c) || CutChanged(c))) continue;
            // После поворота в обзор попадают сразу десятки пустых чанков неба.
            // Если и кэш пуст, не нужно запускать ради них параллельную сборку.
            if (w.Windowed && w.materials.Flags(c)==0 && !cc[c].hasCubes && cc[c].shadow==null &&
                cc[c].emitters==null && EmptyChunk(c))
            {
                cc[c].cutSensitive=cc[c].surfaceDeferred=false;
                w.chunkDirty[c] = w.plumeDirty[c] = w.mixDirty[c] = false;
                continue;
            }
            dirtyList[dn++] = c;
        }

        // Для вертикальной камеры запас охватывает поворот в обе стороны.
        // Его граница не поворачивается вместе с кадром. При наклоне камеры
        // оставляем запас вдоль фактических краёв кадра.
        // Видимую геометрию строим сразу. В тяжёлом кадре её стоимость
        // замещает фоновую подготовку, остаток добираем в следующих кадрах.
        int extra = (settings?.prebuildChunks ?? 0)-dn;
        if (w.Windowed && viewReserve>0 && extra>0 && visibilityCount>=0)
        {
            float width=viewReserve*VoxelWorld.ChunkSize*voxelSize;
            bool moving=Time.unscaledTime<prebuildAfter;
            Vector3 offset=moving ? prebuildDirection*(width*.5f) : Vector3.zero;
            Vector3 expansion=moving ? new Vector3(Mathf.Abs(offset.x),0,Mathf.Abs(offset.z))*2 :
                new Vector3(width*2,0,width*2);
            for (int c=0; c<count && extra>0; c++)
            {
                if (visible[c] || !w.chunkLoaded[c] || !w.chunkDirty[c] || w.materials.Flags(c)==0) continue;
                Bounds bounds=chunkBounds[c];
                bounds.center-=offset;
                bounds.Expand(expansion);
                if (topDown && !moving ?
                    !InTurnRange(bounds) : !GeometryUtility.TestPlanesAABB(planes,bounds)) continue;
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
                bool queued=n<count && visible[n] && (w.mixDirty[n] || w.plumeDirty[n] || NeedsSurface(n) || CutChanged(n));
                w.chunkDirty[n]=true;
                if(n<count && visible[n] && !queued) dirtyList[dn++]=n;
            }
            int initial=dn;
            for(int j=0;j<initial;j++)
            {
                int c=dirtyList[j];
                if(!w.chunkDirty[c]) continue;
                if(cc[c].grassBelow) RefreshGrass(c-layer);
                if(cc[c].grassAbove) RefreshGrass(c+layer);
            }
            int scheduled=0;
            for(int j=0;j<dn;j++)
            {
                int c=dirtyList[j];
                if(SelectSurface(c)) dirtyList[scheduled++]=c;
            }
            dn=scheduled;
            FillOpenTab();
            RebuildBatch(dn,rebuildBody);
            for (int k = 0; k < dn; k++) w.chunkDirty[dirtyList[k]] = w.plumeDirty[dirtyList[k]] = w.mixDirty[dirtyList[k]] = false;
        }
        if (mergeShadows && lampOnly && lampActive)
        {
            int deferred=0;
            for(int j=0;j<viewSlotCount;j++)
            {
                int c=viewSlots[j];
                if(cc[c].shadowDeferred && InShadowRange(c))dirtyList[deferred++]=c;
            }
            if(deferred>0)RebuildBatch(deferred,shadowBody);
        }
        long gridStart=PerfStats.Now();
        PerfStats.rebuildTicks += gridStart - t0;
        PerfStats.chunksRebuilt += dn;
        PerfStats.chunksTotal += w.chunkCount;

        for (int i=0;i<viewSlotCount;i++)
        {
            int c=viewSlots[i];
            if (mergeShadows && cc[c].shadow != null && cc[c].shadow.Quads > 0 &&
                InShadowRange(c))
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
        for (int i=0;i<viewSlotCount;i++)
        {
            int c=viewSlots[i];
            if (!cc[c].hasCubes) continue;
            bool near=rounding && chunkBounds[c].SqrDistance(eye)<settings.roundDistance*settings.roundDistance;
            // Волну получает только затронутый материал. Остальные части
            // страницы, включая траву, остаются в обычном проходе GPU.
            cc[c].deform=waveFrame!=null && waveFrame.AffectsChunk(c);
            gridBatch?.Chunk(c,chunkBounds[c],near,shadowOnly[c]);
            if (!rounding || near)
                dirtyList[nearCount++] = c;
            else dirtyList[--farStart] = c;
        }
        // Каждый чанк знает свои непустые пакеты. Сохраняем порядок уровней
        // детализации, но не перебираем все оттенки для каждого чанка.
        foreach (var list in materialChunks) list.Clear();
        for (int j=0; j<nearCount; j++)
        {
            int c = dirtyList[j];
            foreach (int k in cc[c].keys) if (DrawOnCpu(c,k)) materialChunks[k].Add(c);
        }
        for (int k=0; k<mats.Length; k++) nearChunks[k] = materialChunks[k].Count;
        for (int j=farStart; j<cc.Length; j++)
        {
            int c = dirtyList[j];
            foreach (int k in cc[c].keys) if (DrawOnCpu(c,k)) materialChunks[k].Add(c);
        }
        gridBatch?.Draw();
        drawingGrid = true;
        for (int k = 0; k < mats.Length; k++)
            if (materialChunks[k].Count != 0 && DrawMaterial(k, nearChunks[k], false))
                DrawMaterial(k, nearChunks[k], true);
        drawingGrid = false;
        long propStart=PerfStats.Now();
        PerfStats.gridDrawTicks+=propStart-gridStart;
        if (buildings?.village!=null && settings?.surfaceDetail!=false)
            DrawStones(buildings.village.PebbleMaterial);
        DrawPanes();
        contacts.Clear();
        if (settings != null) dust.Render(particles,settings,cube,voxelSize);
        PerfStats.propTicks+=PerfStats.Now()-propStart;
    }

    // Положение зависит от мировых координат. Камешки занимают разные
    // четверти грани, основание кубика чуть погружено в грунт.
    static void ScatterStones(ChunkCache cache,int x,int y,int z,int count)
    {
        cache.stones??=new();
        int first=(int)(Hash(x,y+17,z)*4)&3;
        for (int n=0;n<count;n++)
        {
            int quadrant=(first+3*n)&3;
            int salt=y+37*(n+1);
            float dx=.16f+.5f*(quadrant&1)+.18f*Hash(x,salt+2,z);
            float dz=.16f+.5f*(quadrant>>1)+.18f*Hash(x,salt+3,z);
            float size=.12f+.2f*Hash(x,salt+4,z);
            int shade=1+3*Mathf.Min(2,(int)(Hash(x,salt+5,z)*3));
            cache.stones.Add((new Vector4(x+dx,y+1+.32f*size,z+dz,size),shade));
        }
    }

    void DrawStones(int material)
    {
        int first=material*S;
        for (int i=0;i<viewSlotCount;i++)
        {
            int c=viewSlots[i];
            if (shadowOnly[c] || cc[c].stones==null || cc[c].stones.Count==0 ||
                chunkBounds[c].SqrDistance(eye)>40*40) continue;
            foreach (var (p,shade) in cc[c].stones)
            {
                if (p.y>=ViewLimit) continue;
                int k=first+shade;
                SelectMesh(k,false);
                buf[k]??=new Matrix4x4[BATCH];
                var mat=Matrix4x4.identity;
                mat.m00=mat.m11=mat.m22=p.w*voxelSize;
                mat.m03=p.x*voxelSize;
                mat.m13=p.y*voxelSize;
                mat.m23=p.z*voxelSize;
                buf[k][cnt[k]++]=mat;
                if (cnt[k]==BATCH) Flush(k);
            }
        }
        for (int s=1;s<S;s+=3) Flush(first+s);
    }

    void DrawPanes()
    {
        if (w.panes==null || reg.glass==0) return;
        int k=reg.glass*S+Shade(.5f,reg.vari[reg.glass],.5f,heightShade);
        SelectMesh(k,false);
        buf[k]??=new Matrix4x4[BATCH];
        foreach(var pane in w.panes.active)
        {
            if(pane.broken || pane.area.yMin>=ViewLimit) continue;
            var bounds=pane.VisibleBounds(ViewLimit);
            buf[k][cnt[k]++]=Matrix4x4.TRS(bounds.center*voxelSize,Quaternion.identity,bounds.size*voxelSize);
            if(cnt[k]==BATCH) Flush(k);
        }
        Flush(k);
    }

    bool DrawOnCpu(int chunk,int key)
    {
        var cache=cc[chunk];
        return !GridOnGpu(cache,key) || cache.deform && key/S!=grassId && waveFrame.AffectsMaterial(chunk,key/S);
    }

    // Кубы и открытые поверхности используют общие буферы экземпляров.
    // Второй проход нужен только для оттенков с верхними гранями.
    bool DrawMaterial(int k, int nearCount, bool topOnly)
    {
        bool smooth = Smooth(k);
        int batch = smooth ? MixedBatch : BATCH;
        bool canRound = Near(k,0);
        bool hasTops = false;
        bool noShadow = !CastsShadow(k);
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
            bool deform=cache.deform && k!=MixedKey && reg.Walkable(k/S) && waveFrame.AffectsMaterial(c,k/S);
            while (off < cn)
            {
                int take = Mathf.Min(batch - cnt[k], cn - off);
                System.Array.Copy(src, off, buf[k], cnt[k], take);
                // Сначала копируем маску стыков. Волна добавит ключ исходной клетки до сдвига.
                var wear = curvedBatch[k] || cache.hasSurfaceData ? cache.wear?[k] : null;
                if (wear != null && off < wear.Length)
                {
                    wearBatch[k] ??= new Vector4[BATCH];
                    System.Array.Copy(wear,off,wearBatch[k],cnt[k],Mathf.Min(take,wear.Length-off));
                    hasWear[k] = true;
                }
                if(deform)
                {
                    for(int t=cnt[k];t<cnt[k]+take;t++)
                    {
                        ref var m=ref buf[k][t];
                        var cell=Vector3Int.FloorToInt(new Vector3(m.m03,m.m13,m.m23)/voxelSize);
                        if(!waveFrame.TryCell(cell,out var pose))continue;
                        if(!grass && settings.pixelVoxels && settings.surfaceDetail)
                        {
                            var state=hasWear[k]?wearBatch[k][t]:default;
                            state.z=PixelMask((int)state.z,Hash(cell.x,cell.y,cell.z));
                            AddWear(k,t,state);
                        }
                        pose.Apply(ref m);
                    }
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
