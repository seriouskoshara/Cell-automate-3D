using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class MechanicsCheck
{
    const string Key = "MechanicsCheck.Batch";

    static MechanicsCheck()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            try
            {
                var lib = MaterialRegistry.Prepare(null);
                var reg = new MaterialRegistry();
                reg.Build(lib, 30f);
                var fix = new TestFixture(reg, 777, 1, 3, 6, 30f);
                var report = new StringBuilder();
                BodyManager.TestMechanics(fix, report);
                string text = report.ToString();
                Debug.Log(text);
                EditorApplication.Exit(text.Contains("FAIL") ? 1 : 0);
            }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        };
    }

    public static void Batch()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }
}
