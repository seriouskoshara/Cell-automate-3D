using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

[InitializeOnLoad]
public static class WindowCheck
{
    const string Key="WindowCheck.Batch";
    public static void Traverse()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException();
        WindowRoute.Traverse(AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
        EditorApplication.Exit(0);
    }

    public static void BuildMac()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException();
        string path = System.IO.Path.GetFullPath("Build/WindowBenchmark.app");
        if (System.IO.Directory.Exists(path)) throw new System.IO.IOException(path);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            target = BuildTarget.StandaloneOSX,
            scenes = new[] { "Assets/Scenes/SampleScene.unity" },
            locationPathName = path,
            extraScriptingDefines = new[] { "WINDOW_BENCHMARK" }
        });
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var world=Object.FindAnyObjectByType<WorldController>();
        world.openWorld=true;
        world.keepTerrain=false;
        world.randomSeed=false;
        world.seed=777;
        world.windowMargin=0;
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }

    static WindowCheck()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false)) return;
            SessionState.SetBool(Key,false);
            var controller=Object.FindAnyObjectByType<WorldController>();
            var route=new WindowRoute();
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=-1;
            var camera=Camera.main;
            if (camera && SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
                camera.targetTexture=new RenderTexture(1920,1080,24);
            int start=Time.frameCount, last=start;
            double begin=EditorApplication.timeSinceStartup;
            EditorApplication.update+=Tick;
            void Tick()
            {
                try
                {
                    if (EditorApplication.timeSinceStartup-begin>180) throw new System.TimeoutException();
                    if (last==Time.frameCount || Time.frameCount<start+50) return;
                    last=Time.frameCount;
                    if (!route.Tick(controller)) return;
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(0);
                }
                catch (System.Exception e)
                {
                    Debug.LogException(e);
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(1);
                }
            }
        };
    }
}
