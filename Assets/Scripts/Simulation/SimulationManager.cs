using System;
using System.Threading.Tasks;

public class SimulationManager
{
    // Набор систем одного потока: свой контекст (генератор, stepMul, flowScale) и свои экземпляры систем
    sealed class Worker
    {
        public SimContext ctx;
        public ReactionSystem reactions;
        public PowderSystem powder;
        public LiquidSystem liquid;
        public GasSystem gas;
    }

    // Параллельный расчёт. Выключен по умолчанию: тогда всё идёт одним потоком, как раньше.
    // ParallelThreads: 0 = автоматически (не более 8)
    public static bool ParallelEnabled;
    public static int ParallelThreads;

    // Наибольший множитель потока воды, при котором выравнивание устойчиво.
    // Замер W5 (18 декабря 2026): при множителе 1,5 и 2,0 появляются шахматка и разнос воды, при 1,0 поверхность ровная.
    // liquidSpeedMax не может поднять множитель выше этого значения
    public const float MaxStableFlowScale = 1f;

    readonly SimContext c;
    readonly ReactionSystem reactions;
    readonly PowderSystem powder;
    readonly LiquidSystem liquid;
    readonly GasSystem gas;
    readonly SimScheduler sched;
    int tick;

    readonly Worker mainWorker;
    Worker[] workers = new Worker[0];
    readonly int[] batch;
    readonly ParallelOptions popt = new ParallelOptions();
    int curThreads = 1;
    bool curPar;

    // Чанки в порядке цветных проходов: сначала все чанки цвета 0, затем 1 ... 7
    // color(c) = (cx & 1) | ((cy & 1) << 1) | ((cz & 1) << 2)
    readonly int[] colorOrder;
    readonly int[] colorStart;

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

        mainWorker = new Worker();
        mainWorker.ctx = ctx;
        mainWorker.reactions = reactions;
        mainWorker.powder = powder;
        mainWorker.liquid = liquid;
        mainWorker.gas = gas;

        var w = ctx.w;
        batch = new int[w.chunkCount];
        colorOrder = new int[w.chunkCount];
        colorStart = new int[9];
        int n = 0;
        for (int col = 0; col < 8; col++)
        {
            colorStart[col] = n;
            for (int ch = 0; ch < w.chunkCount; ch++)
            {
                int cx, cy, cz;
                w.ChunkCoords(ch, out cx, out cy, out cz);
                int cc = (cx & 1) | ((cy & 1) << 1) | ((cz & 1) << 2);
                if (cc == col) colorOrder[n++] = ch;
            }
        }
        colorStart[8] = n;
    }

    public void SetFocus(int x, int y, int z)
    {
        fx = x; fy = y; fz = z;
        hasFocus = true;
    }

    static int ThreadCount()
    {
        int t = ParallelThreads;
        if (t <= 0) t = Math.Min(8, Environment.ProcessorCount);
        return Math.Max(1, t);
    }

    // Создать недостающих воркеров и скопировать в них настройки основного контекста
    void SyncWorkers()
    {
        if (workers.Length < curThreads)
        {
            var old = workers;
            workers = new Worker[curThreads];
            Array.Copy(old, workers, old.Length);
            for (int k = old.Length; k < workers.Length; k++)
            {
                var wk = new Worker();
                wk.ctx = SimWorkerContext.Create(c);
                wk.reactions = new ReactionSystem(wk.ctx);
                wk.powder = new PowderSystem(wk.ctx);
                wk.liquid = new LiquidSystem(wk.ctx);
                wk.gas = new GasSystem(wk.ctx);
                workers[k] = wk;
            }
        }
        for (int k = 0; k < curThreads; k++)
            SimWorkerContext.CopySettings(c, workers[k].ctx);
    }

    // Выполнить работу над чанками из batch[0..cnt): mode 0 - обход клеток, 1 - вода.
    // Чанк целиком достаётся одному воркеру
    void RunBatch(int cnt, int mode, int salt, bool flip, int matCount)
    {
        if (cnt == 0) return;
        int nw = curThreads < cnt ? curThreads : cnt;
        Parallel.For(0, nw, popt, wi =>
        {
            var wk = workers[wi];
            for (int k = wi; k < cnt; k += nw)
            {
                int ch = batch[k];
                if (mode == 0) WalkChunk(wk, ch, salt, flip, matCount);
                else wk.liquid.FlowChunk(ch, salt);
            }
        });
    }

    void NormalizeParallel()
    {
        var w = c.w;
        var ops = c.ops;
        int n = w.chunkCount;
        int nw = curThreads;
        Parallel.For(0, nw, popt, wi =>
        {
            for (int ch = wi; ch < n; ch += nw)
            {
                int created = NormalizeMassPhase.RunChunk(w, ops, ch);
                if (created > 0) ops.AddCreated(ch, created);
            }
        });
    }

    // Один шаг воды: последовательно или по чанкам параллельно
    void DoFlow()
    {
        if (!curPar) { liquid.Flow(); return; }

        SyncWorkers();
        int salt = liquid.BeginFlow();
        var w = c.w;
        var hasLiquid = c.ops.chunkLiquid;
        int cnt = 0;
        for (int ch = 0; ch < w.chunkCount; ch++)
            if (w.chunkActive[ch] && hasLiquid[ch]) batch[cnt++] = ch;
        RunBatch(cnt, 1, salt, false, 0);
        liquid.EndFlow();
    }

    // Шаги воды за тик: накопитель шагов по текущей частоте воды
    void RunLiquid()
    {
        float sps = Math.Max(1f, stepsPerSecond);
        if (!adaptiveLiquid)
        {
            c.flowScale = 1f;
            liquidRate = sps;
            DoFlow();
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

        // Множитель потока не выше MaxStableFlowScale: при больших значениях выравнивание воды теряет устойчивость
        float scaleCap = Math.Min(liquidSpeedMax, MaxStableFlowScale);
        c.flowScale = liquidSpeedComp ? Math.Max(0.25f, Math.Min(scaleCap, sps / liquidRate)) : 1f;

        for (int k = 0; k < n; k++)
        {
            long t0 = PerfStats.Now();
            DoFlow();
            float ms = (float)PerfStats.ToMs(PerfStats.Now() - t0);
            flowMs = flowMs <= 0f ? ms : flowMs * 0.8f + ms * 0.2f;
        }
        c.flowScale = 1f;
    }

    // Обход клеток одного чанка (может выполняться на другом потоке со своим воркером)
    void WalkChunk(Worker wk, int chunk, int salt, bool flip, int matCount)
    {
        var ctx = wk.ctx;
        var w = ctx.w;
        var reg = ctx.reg;
        var g = w.g;
        var moved = w.moved;

        const int CB = VoxelWorld.ChunkBits;
        const int CS = VoxelWorld.ChunkSize;

        if (!w.chunkActive[chunk]) return;

        int mul = w.chunkMul[chunk];
        ctx.stepMul = mul;

        // Генератор чанка: зависит только от seed мира, тика и номера чанка
        ctx.rnd.Seed(salt, chunk);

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
                            if (wk.reactions.Apply(x, y, z, i, m)) { reacted = true; break; }
                        }
                        if (reacted) continue;
                    }

                    if (reg.lifeCh[m] > 0f && ctx.Chance(reg.lifeCh[m]))
                    {
                        ctx.ops.Transform(i, reg.decay[m]);
                        w.moved[i] = true;
                        continue;
                    }

                    switch (reg.kind[m])
                    {
                        case MatKind.Powder: wk.powder.Step(x, y, z, i, m); break;
                        case MatKind.Liquid: wk.liquid.StepSwap(x, y, z, i, m); break;
                        case MatKind.Gas:
                        case MatKind.Effect:
                            if (ceilingVent && y == w.sy - 1)
                            {
                                ctx.ops.Clear(i);
                                w.moved[i] = true;
                                break;
                            }
                            wk.gas.Step(x, y, z, i, m);
                            break;
                    }
                }
            }
        }
    }

    public void Step()
    {
        var w = c.w;
        var reg = c.reg;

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

        curThreads = ThreadCount();
        curPar = ParallelEnabled && curThreads > 1;
        if (curPar)
        {
            popt.MaxDegreeOfParallelism = curThreads;
            SyncWorkers();
        }

        // Внутри тика просьбы к соседним чанкам копятся в масках и применяются между фазами
        w.deferEvents = true;

        if (curPar) NormalizeParallel();
        else c.ops.NormalizeMassChunks();
        c.ops.ApplyPending();

        long p2 = PerfStats.Now();
        PerfStats.phNorm += p2 - p1;

        int salt = tick * 2;
        for (int col = 0; col < 8; col++)
        {
            int from = colorStart[col];
            int to = colorStart[col + 1];

            if (!curPar)
            {
                for (int k = from; k < to; k++)
                    WalkChunk(mainWorker, colorOrder[k], salt, flip, matCount);
            }
            else
            {
                // Чанки одного цвета не соседствуют, поэтому считаются одновременно
                int cnt = 0;
                for (int k = from; k < to; k++)
                {
                    int ch = colorOrder[k];
                    if (w.chunkActive[ch]) batch[cnt++] = ch;
                }
                RunBatch(cnt, 0, salt, flip, matCount);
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