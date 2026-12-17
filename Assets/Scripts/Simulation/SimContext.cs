using UnityEngine;

public class SimContext
{
    public readonly VoxelWorld w;
    public readonly CellOperations ops;
    public readonly MaterialRegistry reg;
    public readonly SimRandom rnd;

    public float minMass = 0.03f;
    public float maxCompress = 0.02f;
    public float minFlow = 0.01f;
    public float flowDamping = 0.5f;

    // Множитель переноса воды за один шаг Flow. 1 — как раньше; при адаптивной частоте воды
    // задаётся SimulationManager, чтобы скорость растекания не зависела от числа шагов в секунду
    public float flowScale = 1f;

    // Сколько тиков представляет один расчёт текущего чанка (1 - обычный режим)
    public int stepMul = 1;

    public SimContext(VoxelWorld world, CellOperations operations, MaterialRegistry registry, SimRandom random)
    {
        w = world; ops = operations; reg = registry; rnd = random;
    }

    // Шанс за тик p; в режиме Reduced пересчитывается на stepMul тиков
    public bool Chance(float p)
    {
        float r = rnd.Rf();
        if (stepMul <= 1) return r < p;
        return r < 1f - Mathf.Pow(1f - p, stepMul);
    }

    public bool Pass(byte me, int j)
    {
        byte t = w.g[j];
        return reg.kind[t] != MatKind.Solid && reg.dens[t] < reg.dens[me];
    }

    public bool Disp(byte me, int j)
    {
        return !w.moved[j] && Pass(me, j);
    }
}