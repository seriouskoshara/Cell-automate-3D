using System;

public class SimulationManager
{
    readonly SimContext c;
    readonly ReactionSystem reactions;
    readonly PowderSystem powder;
    readonly LiquidSystem liquid;
    readonly GasSystem gas;
    readonly SimScheduler sched;
    int tick;

    // Уровни симуляции: включаются только при заданной точке отсчёта
    public bool useLevels;
    public int fullRadius = 1;
    public int reducedPeriod = 4;
    // Сон чанков
    public bool useSleep;
    public int sleepAfter = 20;
    // Буферное кольцо вокруг выгруженных колонок, в чанках (минимум 1): замороженные колонки не считаются
    public int borderRing = 1;
    // Газы и эффекты в верхнем ряду мира исчезают (чтобы не копились под потолком)
    public bool ceilingVent;

    public int activeChunks;
    public int sleepingChunks;
    int fx, fy, fz;
    bool hasFocus;

    public SimulationManager(SimContext ctx)
    {
        c = ctx;
        reactions = new ReactionSystem(ctx);
        powder = new PowderSystem(ctx);
        liquid = new LiquidSystem(ctx);
        gas = new GasSystem(ctx);
        sched = new SimScheduler(ctx);
    }

    public void SetFocus(int x, int y, int z)
    {
        fx = x; fy = y; fz = z;
        hasFocus = true;
    }

    public void Step()
    {
        var w = c.w;
        var reg = c.reg;
        var g = w.g;

        var moved = w.moved;
        int matCount = reg.n;
        long p0 = PerfStats.Now();

        w.ClearMoved();
        Array.Clear(w.chunkEvent, 0, w.chunkEvent.Length);
        tick++;
        bool flip = (tick & 1) == 0;

        sched.borderRing = borderRing;
        activeChunks = sched.Update(tick, fx, fz, fullRadius, reducedPeriod, useLevels && hasFocus, useSleep);
        sleepingChunks = useSleep ? sched.SleepingCount() : 0;

        long p1 = PerfStats.Now();
        PerfStats.phSched += p1 - p0;
        if (activeChunks == 0) return;

        c.ops.NormalizeMass();

        long p2 = PerfStats.Now();
        PerfStats.phNorm += p2 - p1;

        for (int y = 0; y < w.sy; y++)
        {
            int cy = y >> VoxelWorld.ChunkBits;
            for (int zi = 0; zi < w.sz; zi++)
            {
                int z = flip ? zi : w.sz - 1 - zi;
                int cz = z >> VoxelWorld.ChunkBits;
                for (int cxi = 0; cxi < w.ncx; cxi++)
                {
                    int cx = flip ? w.ncx - 1 - cxi : cxi;
                    int chunk = (cy * w.ncz + cz) * w.ncx + cx;
                    if (!w.chunkActive[chunk]) continue;
                    int mul = w.chunkMul[chunk];
                    c.stepMul = mul;

                    int x0 = cx << VoxelWorld.ChunkBits;
                    int x1 = x0 + VoxelWorld.ChunkSize;
                    if (x1 > w.sx) x1 = w.sx;
                    int cnt = x1 - x0;

                    // Индекс первой клетки строки внутри чанка; клетки строки идут подряд (то же значение, что w.Idx)
                    int rowBase = (chunk << VoxelWorld.ChunkShift)
                                | ((y & VoxelWorld.ChunkMask) << (2 * VoxelWorld.ChunkBits))
                                | ((z & VoxelWorld.ChunkMask) << VoxelWorld.ChunkBits);

                    for (int xi = 0; xi < cnt; xi++)
                    {
                        int lx = flip ? cnt - 1 - xi : xi;
                        int x = x0 + lx;
                        int i = rowBase | lx;
                        byte m = g[i];
                        if (m == 0 || moved[i] || m >= matCount) continue;

                        if (reg.hasRule[m])
                        {
                            // В Reduced за один расчёт делается столько попыток реакции, сколько тиков пропущено
                            bool reacted = false;
                            for (int a = 0; a < mul; a++)
                            {
                                if (reactions.Apply(x, y, z, i, m)) { reacted = true; break; }
                            }
                            if (reacted) continue;
                        }

                        if (reg.lifeCh[m] > 0f && c.Chance(reg.lifeCh[m]))
                        {
                            c.ops.Transform(i, reg.decay[m]);
                            w.moved[i] = true;
                            continue;
                        }

                        switch (reg.kind[m])
                        {
                            case MatKind.Powder: powder.Step(x, y, z, i, m); break;
                            case MatKind.Liquid: liquid.StepSwap(x, y, z, i, m); break;
                            case MatKind.Gas:
                            case MatKind.Effect:
                                if (ceilingVent && y == w.sy - 1)
                                {
                                    c.ops.Clear(i);
                                    w.moved[i] = true;
                                    break;
                                }
                                gas.Step(x, y, z, i, m);
                                break;
                        }
                    }
                }
            }
        }

        long p3 = PerfStats.Now();
        PerfStats.phMain += p3 - p2;

        c.stepMul = 1;
        liquid.Flow();

        long p4 = PerfStats.Now();
        PerfStats.phFlow += p4 - p3;

        if (useSleep) sched.UpdateSleep(sleepAfter);

        PerfStats.phSleep += PerfStats.Now() - p4;
    }
}