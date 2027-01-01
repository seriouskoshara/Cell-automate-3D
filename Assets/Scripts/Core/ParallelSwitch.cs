using UnityEngine;

public class ParallelSwitch : MonoBehaviour
{
    [Tooltip("Считать симуляцию в нескольких потоках")]
    public bool parallel = false;

    [Tooltip("Число потоков. 0 = автоматически (не более 8)")]
    [Min(0)] public int threads = 0;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    internal static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    static long sampledAt,lastIdle,lastTotal;
    static int limit=int.MaxValue;
#endif

    // Только короткие группы с ожиданием в этом же кадре. Под нагрузкой
    // задержка от планировщика может превысить время всего последовательного прохода.
    // Вызывается на главном потоке, не меняет лимит симуляции мира.
    internal static int FrameWorkers(int requested)
    {
        if(requested<2)return 1;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        if(now-sampledAt>=System.Diagnostics.Stopwatch.Frequency/4)
        {
            sampledAt=now;
            if(GetSystemTimes(out long idle,out long kernel,out long user))
            {
                long total=kernel+user;
                if(lastTotal>0 && total>lastTotal)
                {
                    double free=(idle-lastIdle)/(double)(total-lastTotal);
                    // Оставляем запас для рендера и симуляции. В лимит входит вызывающий поток.
                    limit=free<.15 ? 1 : System.Math.Max(1,(int)(free*System.Environment.ProcessorCount)-1);
                }
                lastIdle=idle;
                lastTotal=total;
            }
            else limit=int.MaxValue;
        }
        return System.Math.Min(limit,requested);
#else
        return requested;
#endif
    }

    void Awake() { Apply(); }
    void OnValidate() { Apply(); }
    void Update() { Apply(); }

    void Apply()
    {
        SimulationManager.ParallelEnabled = parallel;
        SimulationManager.ParallelThreads = threads;
    }
}