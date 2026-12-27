using UnityEngine;

// Запускает разбор очереди опор каждый кадр, независимо от того, вызван ли ProcessSupport из BodyManager.Update.
// Порядок -90: после BodyManager.Update (-100) и до WorldController.Update (0), когда фоновый тик уже закончен.
[DefaultExecutionOrder(-90)]
public class SupportRunner : MonoBehaviour
{
    BodyManager bm;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<SupportRunner>() == null)
            new GameObject("SupportRunner").AddComponent<SupportRunner>();
    }

    void Update()
    {
        if (WorldController.WorldBlocked) return;
        if (bm == null) bm = FindFirstObjectByType<BodyManager>();
        if (bm == null) return;
        bm.RunSupportPass();
    }
}

public partial class BodyManager
{
    // Один проход опор на главном потоке после окончания фонового тика
    public void RunSupportPass()
    {
        if (w == null || reg == null || wc == null) return;
        Instance = this;
        wc.JoinSimulation();
        RefreshCollidable();
        ProcessSupport();
    }
}