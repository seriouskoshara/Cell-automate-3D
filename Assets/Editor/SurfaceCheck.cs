using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;

[InitializeOnLoad]
public static class SurfaceCheck
{
    const string Key = "SurfaceCheck.Batch";
    static SurfaceCheck()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            try
            {
                Capture();
                if (SessionState.GetBool("SurfaceCheck.Profile", false)) StartProfile();
                else EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        };
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }

    public static void Profile()
    {
        SessionState.SetBool("SurfaceCheck.Profile", true);
        Batch();
    }

    public static void Shadows()
    {
        SessionState.SetBool("SurfaceCheck.Shadows", true);
        Profile();
    }

    static void StartProfile()
    {
        SessionState.SetBool("SurfaceCheck.Profile", false);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var sun = new GameObject("Benchmark sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        RenderSettings.sun = sun;
        var world = new GameObject("Render benchmark").AddComponent<WorldController>();
        world.library = Object.Instantiate(AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
        world.randomSeed = false;
        world.seed = 12345;
        world.graphics.cycle = true;
        world.graphics.hour = 0;
        world.graphics.freezeTime = true;
        int first = Time.frameCount;
        var probe = Object.FindFirstObjectByType<RenderProbe>();
        if (!probe) probe = new GameObject("Profile").AddComponent<RenderProbe>();
        probe.warmupFrames = 20;
        probe.framesToMeasure = 90;
        probe.studyShadows = SessionState.GetBool("SurfaceCheck.Shadows", false);
        SessionState.SetBool("SurfaceCheck.Shadows", false);
        if (probe.studyShadows) probe.capturePhase = phase =>
        {
            var old = RenderTexture.active;
            var shot = new Texture2D(1920,1080,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active = probe.offscreen.targetTexture;
                shot.ReadPixels(new Rect(0,0,1920,1080),0,0);
                System.IO.File.WriteAllBytes($"Logs/Shadow-{phase}.png", shot.EncodeToPNG());
            }
            finally { RenderTexture.active = old; Object.Destroy(shot); }
        };
        bool started = false;
        var start = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
        void Tick()
        {
            try
            {
                if (EditorApplication.timeSinceStartup-start > 240) throw new System.TimeoutException();
                if (Time.frameCount < first+8) return;
                if (!started)
                {
                    Debug.Log($"MIDNIGHT {Shader.GetGlobalVector("_LightResponse")} sun={sun.intensity} hour={world.graphics.hour}");
                    if (Shader.GetGlobalVector("_LightResponse").w >= .5f) throw new System.Exception("Midnight");
                    world.graphics.hour = 12;
                    started = true;
                    probe.offscreen = Camera.main;
                    probe.offscreen.enabled = false;
                    probe.offscreen.targetTexture = new RenderTexture(1920,1080,24);
                    probe.StartRun();
                    return;
                }
                if (probe.Running) return;
                if (Shader.GetGlobalVector("_LightResponse").w < .99f) throw new System.Exception("Noon");
                if (string.IsNullOrEmpty(probe.Report)) throw new System.Exception("Empty report");
                System.IO.File.WriteAllText("Logs/GraphicsReport.txt",probe.Report);
                RenderTexture.active = probe.offscreen.targetTexture;
                var frame = new Texture2D(1920,1080);
                frame.ReadPixels(new Rect(0,0,1920,1080),0,0);
                System.IO.File.WriteAllBytes("Logs/Benchmark.png",frame.EncodeToPNG());
                RenderTexture.active = null;
                probe.offscreen.targetTexture.Release();
                EditorApplication.update -= Tick;
                EditorApplication.Exit(0);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.update -= Tick; EditorApplication.Exit(1); }
        }
    }

    static void Capture()
    {
        ReactionTests.Run();
        Debug.Log("REACTIONS PASS");
        var lib = Object.Instantiate(AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
        var texture = new Texture2D(2, 2);
        texture.SetPixels(new[] { Color.white, Color.gray, Color.gray, Color.white });
        texture.filterMode = FilterMode.Point;
        texture.Apply();
        lib.materials[1].surfaceTexture = texture;
        lib.materials[17].passThrough = lib.materials[18].passThrough = true;
        lib.materials[17].parting = .75f;
        var registry = new MaterialRegistry();
        registry.Build(lib, 60);
        var w = new VoxelWorld(64, 32, 32);
        for (int x = 26; x < 38; x++)
        for (int z = 10; z < 17; z++)
        {
            w.g[w.Idx(x,0,z)] = (byte)(x < 32 ? 1 : 2);
            int i = w.Idx(x,1,z);
            if (z >= 14) w.g[i] = 17;
            else if (x > 26 && x < 37)
            {
                w.g[i] = 6;
                w.mass[i] = Mathf.Clamp(4 - Mathf.Abs(x-32), 1, 4) * .25f;
            }
        }
        for (int x = 31; x <= 33; x++)
        for (int z = 10; z < 14; z++)
        {
            float oil = (x - 30) * .25f;
            var mix = LiquidMix.Pure(6, 1-oil);
            mix.Add(7,oil);
            w.SetMixture(w.Idx(x,1,z),mix);
        }
        if (registry.Walkable(17) || registry.Walkable(18)) throw new System.Exception("Plant collision");
        lib.materials[18].passThrough = false;
        registry.Build(lib,60);
        if (!registry.Walkable(18)) throw new System.Exception("Plant floor");
        var player = new PlayerController(w, registry);
        for (byte id = 17; id <= 18; id++)
        {
            w.g[w.Idx(26,1,10)] = id;
            player.pos = new Vector3(26.5f,3,10.5f);
            for (int step=0; step<90; step++) player.Step(1f/60,0,1,0,0,false);
            if (Mathf.Abs(player.pos.y - (id == 17 ? 1 : 2)) > .03f)
                throw new System.Exception("Player height on plant " + id + ": " + player.pos.y);
        }
        player.pos = new Vector3(32,1,14.6f);
        player.Step(1f/60,0,1,0,0,false);
        w.g[w.Idx(26,1,10)] = 0;
        var renderer = new VoxelRenderer(w, registry) { voxelSize = 1, cullChunks = false };
        renderer.Refresh(lib);
        var light = new GameObject().AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50, -30, 0);
        light.shadows = LightShadows.Soft;
        var cam = new GameObject().AddComponent<Camera>();
        cam.transform.position = new Vector3(35, 10, -2);
        cam.transform.LookAt(new Vector3(32, 1, 13));
        cam.orthographic = true;
        cam.orthographicSize = 4.5f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.targetTexture = new RenderTexture(1200, 675, 24);
        var data = cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
        data.requiresDepthTexture = data.requiresColorTexture = true;
        w.g[w.Idx(30,1,13)] = 10;
        for (int j=0; j<4; j++)
        {
            w.g[w.Idx(30,2+j,13)] = 11;
            w.g[w.Idx(34,2+j,13)] = 12;
        }
        w.g[w.Idx(36,2,14)] = 9;
        lib.materials[1].normalMap = Texture2D.normalTexture;
        renderer.Refresh(lib);
        // Sealed room, a roofed light source, and an open sky reference.
        for (int x=2;x<=12;x++)
        for (int z=2;z<=12;z++)
        for (int y=0;y<=8;y++)
            if (x==2 || x==12 || z==2 || z==12 || y==0 || y==8 || x==7) w.g[w.Idx(x,y,z)] = 1;
        w.g[w.Idx(5,3,5)] = 10;
        var particles = new FreeParticles(w,new CellOperations(w),registry,128);
        particles.SetLibrary(lib);
        for (int x=27;x<=28;x++)
            w.g[w.Idx(x,2,14)] = 1;
        particles.Explode(27,2,14,1.8f,30,0,Vector3.zero);
        var options = new RenderOptions { rounded=true, radius=.14f, roundDistance=60, frustumCulling=false };
        renderer.Configure(options,particles);
        var field = Shader.GetGlobalTexture("_WorldIrradiance");
        if (!field) throw new System.Exception("Missing light volume");
        var read = UnityEngine.Rendering.AsyncGPUReadback.Request(field,0,TextureFormat.RGBAFloat);
        read.WaitForCompletion();
        if (read.hasError) throw new System.Exception("Light readback failed");
        Color Cell(int x,int y,int z) => read.layerCount == 1
            ? read.GetData<Color>()[x+w.sx*(y+w.sy*z)] : read.GetData<Color>(z)[x+w.sx*y];
        Debug.Log($"LIGHT TEST sky={Cell(15,4,5)} lit={Cell(6,3,5)} sealed={Cell(8,3,5)}");
        if (Cell(15,4,5).a < .99f || Cell(6,3,5).r < .1f || Cell(8,3,5).r > .01f || Cell(8,3,5).a > .01f)
            throw new System.Exception("Light transport");
        renderer.BeginLights(cam, 1);
        renderer.PlantContact(player.pos + Vector3.up*(player.height*.5f),
            new Vector3(player.radius, player.height*.5f, player.radius), Quaternion.identity);
        renderer.Render();
        renderer.EndLights();
        if (!GameObject.Find("Impact light") && GameObject.Find("Material light")) throw new System.Exception("Duplicate grid lights");
        cam.Render();
        RenderTexture.active = cam.targetTexture;
        var image = new Texture2D(1200, 675);
        image.ReadPixels(new Rect(0,0,1200,675),0,0);
        System.IO.File.WriteAllBytes("Logs/SurfaceCheck.png", image.EncodeToPNG());
        RenderTexture.active = null;
        // Reuse the same instance submissions and exposure as SceneQuality at midnight.
        light.intensity = options.moonlight;
        light.color = options.moonColor;
        cam.backgroundColor = new Color(.016f,.025f,.08f);
        renderer.Configure(options,particles,SceneQuality.NightExposure(options.moonlight));
        cam.Render();
        RenderTexture.active = cam.targetTexture;
        image.ReadPixels(new Rect(0,0,1200,675),0,0);
        System.IO.File.WriteAllBytes("Logs/SurfaceNight.png",image.EncodeToPNG());
        // Без самосветящихся частиц и ореолов меняется только освещение самих поверхностей.
        var dark=image.GetPixels32();
        renderer.BeginLights(cam,1);
        renderer.WeaponLight(new Vector3(32,5,12),Color.blue,12);
        renderer.EndLights();
        cam.Render();
        RenderTexture.active=cam.targetTexture;
        image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);
        var lit=image.GetPixels32();
        int blue=0;
        for(int i=0;i<lit.Length;i++)
            if(lit[i].b-dark[i].b>24 && lit[i].r-dark[i].r<10)blue++;
        if(blue<100)throw new System.Exception("Нет синего света на поверхностях ночью");
        Debug.Log($"PASS Ночной свет выстрела на {blue} пикселях");
        RenderTexture.active = null;
        options.cellLight = false;
        options.rounded = false;
        renderer.Configure(options,particles);
        renderer.BeginLights(cam, 1);
        renderer.Render();
        renderer.EndLights();
        if (!GameObject.Find("Material light")) throw new System.Exception("Missing fallback emitter");
        renderer.BeginLights(cam, 0);
        renderer.WeaponLight(Vector3.one,Color.red,20);
        renderer.EndLights();
        if(Shader.GetGlobalInt("_ShotLightCount")!=0)throw new System.Exception("Вспышка осталась при нулевом лимите");
        if (GameObject.Find("Material light").GetComponent<Light>().enabled)
            throw new System.Exception("Stale emitter");
        foreach (string name in new[] { "VoxelLiquid", "DepthOutline", "BlockSurface", "ChestLamp", "ChestShaft" })
        {
            var shader=Resources.Load<Shader>(name);
            if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) throw new System.Exception(name);
        }
        TerrainSurfaceTests.CheckChestLight();
        TerrainSurfaceTests.CheckShot(lib,registry,cam);
        TerrainSurfaceTests.CheckIndirect(lib,registry,cam);
        TerrainSurfaceTests.CheckGrass(lib,registry,cam);
        TerrainSurfaceTests.CheckFlatLight(lib,registry,cam);
        TerrainSurfaceTests.CheckGlassLight(lib,registry,cam);
        TerrainSurfaceTests.CheckFireLight(lib,registry,cam);
        if (ShaderUtil.ShaderHasError(Resources.Load<Shader>("ShotVoxel")))
            throw new System.Exception("ShotVoxel");
        cam.targetTexture.Release();
        Object.Destroy(cam.gameObject);
        Object.Destroy(light.gameObject);
        particles.Dispose();
        player.Dispose();
        renderer.Dispose();
        WaterSurfaceTests.CheckRendering(lib,registry);
        TerrainSurfaceTests.CheckViewLimit(lib,registry);
        Debug.Log("SURFACE PASS");
    }
}
