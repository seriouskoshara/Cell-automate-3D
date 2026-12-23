#if WINDOW_BENCHMARK && !UNITY_EDITOR
using UnityEngine;

// Включается только через extraScriptingDefines для отдельной проверочной сборки.
[DefaultExecutionOrder(-1000)]
public sealed class WindowBenchmark : MonoBehaviour
{
    WindowRoute route;
    WorldController controller;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin() => new GameObject("Window benchmark").AddComponent<WindowBenchmark>();

    void Awake()
    {
        route = new WindowRoute(System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-windowTraverse") >= 0);
        Application.runInBackground = true;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        controller = FindAnyObjectByType<WorldController>();
        controller.openWorld = true;
        controller.keepTerrain = controller.randomSeed = false;
        controller.seed = 777;
        controller.windowMargin = 0;
        Camera.main.targetTexture = new RenderTexture(1920,1080,24);
    }

    void Update()
    {
        try
        {
            if (Time.realtimeSinceStartup > 360) throw new System.TimeoutException();
            if (Time.frameCount < 50 || !route.Tick(controller)) return;
            enabled = false;
            Application.Quit(0);
        }
        catch (System.Exception ex)
        {
            Debug.LogException(ex);
            enabled = false;
            Application.Quit(1);
        }
    }
}
#endif
