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

    public static void Reset()
    {
        simTicks = 0; simMaxTicks = 0; simSteps = 0;
        renderTicks = 0; flushTicks = 0; rebuildTicks = 0;
        guiTicks = 0; inputTicks = 0;
        cubes = 0; chunksRebuilt = 0; chunksTotal = 0;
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