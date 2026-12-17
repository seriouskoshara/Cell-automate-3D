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

    // Чанки в порядке цветных проходов: сначала все чанки цвета 0, затем 1 ... 7
    // color(c) = (cx & 1) | ((cy & 1) << 1) | ((cz & 1) << 2)
    readonly int[] colorOrder;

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

    // Адаптивная частота шагов воды (Flow). Выключена: один Flow за тик, как раньше (детерминированно).
    // Включена: частота = liquidShare * 1000 / flowMs шагов в секунду, в пределах [liquidRateMin, liquidRateMax];
    // flowMs - измеренное сглаженное время одного Flow, поэтому чем больше воды, тем реже шаги
    public bool adaptiveLiquid;
    public float stepsPerSecond = 30f;
    public float liquidRateMax = 60f;
    public float liquidRateMin = 5f;
    public float liquidShare = 0.25f;
    public bool liquidSpeedComp = true;
    public float liquidSpeedMax = 2f;
    public float liquidRate;
    public float flowMs;
    float liquidAcc;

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

        var w = ctx.w;
        colorOrder = new int[w.chunkCount];
        int n = 0;
        for (int col = 0; col < 8; col++)
        {
            for (int ch = 0; ch < w.chunkCount; ch++)
            {
                int cx, cy, cz;
                w.ChunkCoords(ch, out cx, out cy, out cz);
                int cc = (cx & 1) | ((cy & 1) << 1) | ((cz & 1) << 2);
                if (cc == col) colorOrder[n++] = ch;
            }
        }
    }

    public void SetFocus(int x, int y, int z)
    {
        fx = x; fy = y; fz = z;
        hasFocus = true;
    }

    // Шаги воды за тик: накопитель шагов по текущей частоте воды
    void RunLiquid()
    {
        float sps = Math.Max(1f, stepsPerSecond);
        if (!adaptiveLiquid)
        {
            c.flowScale = 1f;
            liquidRate = sps;
            liquid.Flow();
            return;
        }

        float rateMax = Math.Max(1f, liquidRateMax);
        // Чанк не должен заснуть между шагами воды: шаг не реже, чем раз в sleepAfter / 2 тиков
        float guardMin = sps * 2f / Math.Max(2, sleepAfter);
        float rateMin = Math.Min(rateMax, Math.Max(liquidRateMin, guardMin));
        float allowed = flowMs > 0.0001f ? liquidShare * 1000f / flowMs : rateMax;
        liquidRate = Math.Min(rateMax, Math.Max(rateMin, allowed));

        liquidAcc += liquidRate / sps;
        int maxSub = Math.Max(1, (int)Math.Ceiling(rateMax / sps));
        int n = (int)liquidAcc;
        if (n > maxSub) n = maxSub;
        liquidAcc -= n;
        if (liquidAcc > 1f) liquidAcc = 1f;

        // Один Flow при sps шагах в секунду соответствует прежнему поведению: множитель 1
        c.flowScale = liquidSpeedComp ? Math.Max(0.25f, Math.Min(liquidSpeedMax, sps / liquidRate)) : 1f;

        for (int k = 0; k < n; k++)
        {
            long t0 = PerfStats.Now();
            liquid.Flow();
            float ms = (float)PerfStats.ToMs(PerfStats.Now() - t0);
            flowMs = flowMs <= 0f ? ms : flowMs * 0.8f + ms * 0.2f;
        }
        c.flowScale = 1f;
    }

    public void Step()
    {
        var w = c.w;
        var reg = c.reg;
        var g = w.g;

        var moved = w.moved;
        int matCount = reg.n;
        long p0 = PerfStats.Now();

        // Вне фазы симуляции флаги соседей пишутся сразу
        w.deferEvents = false;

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

        // Внутри тика просьбы к соседним чанкам копятся в масках и применяются между фазами
        w.deferEvents = true;

        c.ops.NormalizeMassChunks();
        c.ops.ApplyPending();

        long p2 = PerfStats.Now();
        PerfStats.phNorm += p2 - p1;

        const int CB = VoxelWorld.ChunkBits;
        const int CS = VoxelWorld.ChunkSize;

        for (int k = 0; k < colorOrder.Length; k++)
        {
            int chunk = colorOrder[k];
            if (!w.chunkActive[chunk]) continue;

            int mul = w.chunkMul[chunk];
            c.stepMul = mul;

            // Генератор чанка: зависит только от seed мира, тика и номера чанка
            c.rnd.Seed(tick * 2, chunk);

            int cx, cy, cz;
            w.ChunkCoords(chunk, out cx, out cy, out cz);
            int x0 = cx << CB;
            int y0 = cy << CB;
            int z0 = cz << CB;
            int x1 = x0 + CS;
            if (x1 > w.sx) x1 = w.sx;
            int cnt = x1 - x0;

            for (int ly = 0; ly < CS; ly++)
            {
                int y = y0 + ly;
                if (y >= w.sy) break;

                for (int lzi = 0; lzi < CS; lzi++)
                {
                    int lz = flip ? lzi : CS - 1 - lzi;
                    int z = z0 + lz;
                    if (z >= w.sz) continue;

                    // Индекс первой клетки строки внутри чанка
                    int rowBase = (chunk << VoxelWorld.ChunkShift) | (ly << (2 * CB)) | (lz << CB);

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

        // Фаза событий: применить просьбы чанков к соседям
        c.ops.ApplyPending();

        long p3 = PerfStats.Now();
        PerfStats.phMain += p3 - p2;

        c.stepMul = 1;
        RunLiquid();

        // Остатки потока и пометки после Flow
        c.ops.ApplyPending();
        w.deferEvents = false;

        long p4 = PerfStats.Now();
        PerfStats.phFlow += p4 - p3;

        if (useSleep) sched.UpdateSleep(sleepAfter);

        PerfStats.phSleep += PerfStats.Now() - p4;
    }
}