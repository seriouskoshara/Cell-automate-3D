using System.Diagnostics;

public static class PerfStats
{
    public static long simTicks;
    public static long simMaxTicks;
    public static int simSteps;
    public static long renderTicks;
    public static long flushTicks;
    public static long rebuildTicks;
    public static long guiTicks;
    public static long inputTicks;
    public static long cubes;
    public static long chunksRebuilt;
    public static long chunksTotal;

    // Фазы тика симуляции (SimulationManager.Step)
    public static long phSched;
    public static long phNorm;
    public static long phMain;
    public static long phFlow;
    public static long phSleep;

    // Фазы LiquidSystem.Flow
    public static long phFlowCopy;
    public static long phFlowMain;
    public static long phFlowRem;
    public static long phClaims, phResidue, phBalance;
    public static long phFlowCommit;

    public static void Reset()
    {
        simTicks = 0; simMaxTicks = 0; simSteps = 0;
        renderTicks = 0; flushTicks = 0; rebuildTicks = 0;
        guiTicks = 0; inputTicks = 0;
        cubes = 0; chunksRebuilt = 0; chunksTotal = 0;
        phSched = 0; phNorm = 0; phMain = 0; phFlow = 0; phSleep = 0;
        phFlowCopy = 0; phFlowMain = 0; phFlowRem = 0; phFlowCommit = 0;
        phClaims = phResidue = phBalance = 0;
    }

    public static double ToMs(long ticks)
    {
        return ticks * 1000.0 / Stopwatch.Frequency;
    }

    public static long Now()
    {
        return Stopwatch.GetTimestamp();
    }
}
