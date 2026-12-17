using System;

public static class SimWorkerContext
{
    public static SimContext Create(SimContext source, uint worldSeed)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));

        var worker = new SimContext(
            source.w,
            source.ops,
            source.reg,
            new SimRandom(worldSeed));

        CopySettings(source, worker);
        return worker;
    }

    public static void CopySettings(SimContext source, SimContext worker)
    {
        worker.minMass = source.minMass;
        worker.maxCompress = source.maxCompress;
        worker.minFlow = source.minFlow;
        worker.flowDamping = source.flowDamping;
        worker.flowScale = source.flowScale;
        worker.stepMul = 1;
    }
}