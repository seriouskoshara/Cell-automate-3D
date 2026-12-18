using UnityEngine;

public class ParallelSwitch : MonoBehaviour
{
    [Tooltip("Считать симуляцию в нескольких потоках")]
    public bool parallel = false;

    [Tooltip("Число потоков. 0 = автоматически (не более 8)")]
    public int threads = 0;

    void Awake() { Apply(); }
    void OnValidate() { Apply(); }
    void Update() { Apply(); }

    void Apply()
    {
        SimulationManager.ParallelEnabled = parallel;
        SimulationManager.ParallelThreads = threads;
    }
}