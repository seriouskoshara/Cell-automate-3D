using System;

public static class SimWorkerContext
{
    // Контекст воркера: тот же мир, операции и реестр, свой генератор (тот же seed мира)
    public static SimContext Create(SimContext source)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));

        var worker = new SimContext(source.w, source.ops, source.reg, source.rnd.Fork());
        CopySettings(source, worker);
        return worker;
    }

    // Вызывать между фазами, когда воркер не работает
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