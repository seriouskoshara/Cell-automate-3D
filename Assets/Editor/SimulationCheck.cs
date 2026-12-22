using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class SimulationCheck
{
    const string Key = "SimulationCheck.Batch";
    static SimulationCheck()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            try
            {
                var tests = Object.FindFirstObjectByType<AllTests>();
                tests.RunAll();
                EditorApplication.Exit(tests.Passed ? 0 : 1);
            }
            catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        };
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new System.InvalidOperationException();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }
}
