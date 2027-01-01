using System;
using System.Threading.Tasks;
using CellRules;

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

    readonly PlantSupport plants = new PlantSupport();
    readonly SimContext c;
    readonly ReactionSystem reactions;
    readonly ReactionEvents events;
    readonly PowderSystem powder;
    readonly LiquidSystem liquid;
    readonly GasSystem gas;
    readonly SimScheduler sched;
    int tick;

    readonly Worker mainWorker;
    Worker[] workers = new Worker[0];
    readonly int[] batch;
    readonly int[] pausedFull;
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
    public float liquidSpeedMax = MaxStableFlowScale;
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
        events = new ReactionEvents(ctx);
        reactions = new ReactionSystem(ctx, events);
        if (ctx.reg.stateMerge != null)
            Array.Copy(ctx.reg.stateMerge, ctx.ops.mergeOf, ctx.reg.n);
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
        pausedFull = new int[w.chunkCount];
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

    public void ResetSeed(uint seed)
    {
        tick = 0;
        c.rnd.Reset(seed);
        workers = Array.Empty<Worker>();
        liquid.ResetSequence();
        liquidAcc = 0;
    }

    public void SetParticles(FreeParticles particles) => events.Particles = particles;

    public void SetFocus(int x, int y, int z)
    {
        fx = x; fy = y; fz = z;
        hasFocus = true;
    }

    internal static int ThreadCount()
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
                wk.reactions = new ReactionSystem(wk.ctx, events);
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
    void RunBatch(int cnt, int mode, int salt, int matCount)
    {
        if (cnt == 0) return;
        int nw = curThreads < cnt ? curThreads : cnt;
        void Run(Worker wk,int first,int end)
        {
            for (int k=first;k<end;k++)
                if (mode==0) WalkChunk(wk,batch[k],salt,matCount);
                else wk.liquid.FlowChunk(batch[k],salt);
        }
        if (nw==1 || cnt<=2) { Run(workers[0],0,cnt); return; }

        // Цвет и соль остаются прежними. Быстрый воркер забирает следующий
        // диапазон, когда остальным достались плотные или смешанные чанки.
        int next=0, size=Math.Min(4,Math.Max(1,cnt/(nw*4)));
        Parallel.For(0,nw,popt,wi =>
        {
            while (true)
            {
                int start=System.Threading.Interlocked.Add(ref next,size)-size;
                if (start>=cnt) return;
                Run(workers[wi],start,Math.Min(cnt,start+size));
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
        if (!curPar) { liquid.Flow(false); return; }

        SyncWorkers();
        int salt = liquid.BeginFlow(false);
        var w = c.w;
        var hasLiquid = c.ops.chunkLiquid;
        int cnt = 0;
        for (int ch = 0; ch < w.chunkCount; ch++)
            if (w.chunkActive[ch] && hasLiquid[ch]) batch[cnt++] = ch;
        RunBatch(cnt, 1, salt, 0);
        liquid.EndFlow(curThreads);
    }

    // Период Reduced и частота Flow могут никогда не совпасть. Если
    // очередной шаг Full пропущен, обслуживаем только назначенные Reduced.
    void RunReducedFlow()
    {
        var w = c.w;
        int n = 0;
        bool needed = false;
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            if (!w.chunkActive[ch]) continue;
            if (!w.chunkReduced[ch]) pausedFull[n++] = ch;
            else if (c.ops.chunkLiquid[ch]) needed = true;
        }
        if (!needed) return;
        for (int k = 0; k < n; k++) w.chunkActive[pausedFull[k]] = false;
        try { DoFlow(); }
        finally
        {
            for (int k = 0; k < n; k++) w.chunkActive[pausedFull[k]] = true;
        }
    }

    // Шаги воды за тик: накопитель шагов по текущей частоте воды
    bool RunLiquid()
    {
        float sps = Math.Max(1f, stepsPerSecond);
        if (!adaptiveLiquid)
        {
            c.flowScale = 1f;
            liquidRate = sps;
            DoFlow();
            return true;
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
        if (n == 0)
        {
            if (useLevels && hasFocus && reducedPeriod > 1) RunReducedFlow();
            return false;
        }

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
        return true;
    }

    // local = first + k * stride по модулю объёма. Для нечётного stride
    // обратный множитель восстанавливает номер хода k без сортировки.
    static void BuildWalkMask(CellOperations ops, int chunk, int count, int first, int stride)
    {
        const int volume = VoxelWorld.ChunkVolume;
        int word = chunk * (volume / 32);
        Array.Clear(ops.phaseCells, word, volume / 32);
        int inverse = stride; // нечётное число в квадрате равно 1 по модулю 8
        for (int bits = 3; bits < VoxelWorld.ChunkShift; bits *= 2)
            inverse = unchecked(inverse * (2 - stride * inverse));
        int offset = chunk * CellOperations.SparseLimit;
        for (int p = 0; p < count; p++)
        {
            int k = unchecked((ops.walkCandidates[offset + p] - first) * inverse) & (volume - 1);
            ops.phaseCells[word + (k >> 5)] |= 1u << (k & 31);
        }
    }

    // Обход клеток одного чанка (может выполняться на другом потоке со своим воркером)
    void WalkChunk(Worker wk, int chunk, int salt, int matCount)
    {
        var ctx = wk.ctx;
        var w = ctx.w;
        var reg = ctx.reg;
        var g = w.g;
        var moved = w.moved;

        const int CB = VoxelWorld.ChunkBits;
        const int Mask = VoxelWorld.ChunkMask;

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
        // Нечётный шаг взаимно прост с 2^ChunkShift: перестановка без повторов и аллокаций.
        uint order = RuleBook.Hash(ctx.rnd.WorldSeed, tick, chunk, -1);
        const int volume = VoxelWorld.ChunkVolume;
        int local = (int)order & (volume - 1);
        int stride = (int)(order >> 16) | 1;
        var ops = ctx.ops;
        int count = ops.walkCount[chunk];
        if (count == 0) return;
        bool currents = w.current.Near(chunk);
        int first = local;
        if (count > 0) BuildWalkMask(ops, chunk, count, first, stride);
        int word = 0, wordBase = chunk * (volume / 32);
        uint pending = 0;
        int k = 0;
        while (k < volume)
        {
            int limit = volume;
            // После вытеснения продолжаем с k без повторного вызова генератора.
            if (count > 0 && ops.walkCount[chunk] >= 0)
            {
                while (pending == 0 && word < volume / 32)
                    pending = ops.phaseCells[wordBase + word++];
                if (pending == 0) break;
                k = ((word - 1) << 5) + CellOperations.PopFirst(ref pending);
                local = (first + k * stride) & (volume - 1);
                limit = k + 1;
            }
            for (; k < limit; k++, local = (local + stride) & (volume - 1))
            {
                int i = (chunk << VoxelWorld.ChunkShift) | local;
                byte m = g[i];
                if (m == 0 || moved[i] || m >= matCount) continue;
                int x = x0 + (local & Mask), y = y0 + (local >> (2 * CB)), z = z0 + ((local >> CB) & Mask);
                if (!w.In(x, y, z)) continue;
                bool mixed = w.IsMixed(i);
                if ((reg.hasRule[m] || mixed) && wk.reactions.Apply(x, y, z, i, m, tick)) continue;
                if (mixed)
                {
                    var mix = w.Mixture(i);
                    for (int p = 0; p < mix.Count; p++)
                    {
                        byte id = mix.Id(p);
                        if (reg.lifeCh[id] > 0 && ctx.Chance(reg.lifeCh[id]) && ctx.ops.DecayPart(i, id, reg.decay[id]))
                        {
                            w.SetMoved(i);
                            break;
                        }
                    }
                    if (moved[i]) continue;
                }
                else if (reg.lifeCh[m] > 0f && ctx.Chance(reg.lifeCh[m]))
                {
                    ctx.ops.Transform(i, reg.decay[m]);
                    w.SetMoved(i);
                    continue;
                }
                switch (reg.kind[m])
                {
                    case MatKind.Powder:
                        if (!currents || !w.current.Carry(ctx, x, y, z, i, m, tick)) wk.powder.Step(x, y, z, i, m);
                        break;
                    case MatKind.Liquid: wk.liquid.StepSwap(x, y, z, i, m); break;
                    case MatKind.Gas:
                    case MatKind.Effect:
                        if (ceilingVent && y == w.sy - 1)
                        {
                            ctx.ops.Clear(i);
                            w.SetMoved(i);
                            break;
                        }
                        if (!currents || !w.current.Carry(ctx, x, y, z, i, m, tick)) wk.gas.Step(x, y, z, i, m);
                        break;
                }
            }
        }
    }

    public void Step() => Step(1);

    internal void Step(int frameSteps)
    {
        var w = c.w;
        var reg = c.reg;

        int matCount = reg.n;
        long p0 = PerfStats.Now();

        // Вне фазы симуляции флаги соседей пишутся сразу
        w.deferEvents = false;

        w.SimulationTicks++;
        w.BeginMoves();
        Array.Clear(w.chunkEvent, 0, w.chunkEvent.Length);
        tick++;

        sched.borderRing = borderRing;
        w.materials.Prepare(reg);
        if ((tick - 1) % 12 == 0) plants.Check(c);
        activeChunks = sched.Update(tick, fx, fz, fullRadius, reducedPeriod, useLevels && hasFocus, useSleep);
        sleepingChunks = useSleep ? sched.SleepingCount() : 0;

        long p1 = PerfStats.Now();
        PerfStats.phSched += p1 - p0;
        if (activeChunks == 0) return;

        // Редактор может поменять правила между тиками. Таблица доступна
        // всем воркерам только для чтения до конца шага.
        var inert = c.ops.inertSolid;
        for (int m = 1; m < matCount; m++)
            inert[m] = reg.kind[m] == MatKind.Solid && !reg.hasRule[m] && reg.lifeCh[m] <= 0f;

        curThreads = Math.Min(w.chunkCount, ThreadCount());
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
                    WalkChunk(mainWorker, colorOrder[k], salt, matCount);
            }
            else
            {
                // Чанки одного цвета не соседствуют, поэтому считаются одновременно
                int cnt = 0;
                for (int k = from; k < to; k++)
                {
                    int ch = colorOrder[k];
                    // Список строится после барьера предыдущего цвета. Вытеснение
                    // в пустой чанк успевает перевести walkCount в -1.
                    if (w.chunkActive[ch] && c.ops.walkCount[ch] != 0) batch[cnt++] = ch;
                }
                RunBatch(cnt, 0, salt, matCount);
            }
        }

        // Фаза событий: применить просьбы чанков к соседям
        c.ops.ApplyPending();
        w.deferEvents = false;
        events.Resolve();
        w.deferEvents = true;

        long p3 = PerfStats.Now();
        PerfStats.phMain += p3 - p2;

        c.stepMul = 1;
        w.current.Advance(stepsPerSecond);
        bool fullFlow = RunLiquid();

        // Остатки потока и пометки после Flow
        c.ops.ApplyPending();
        w.deferEvents = false;
        w.current.Finish(c, events.Particles);

        long p4 = PerfStats.Now();
        PerfStats.phFlow += p4 - p3;

        if (useSleep) sched.UpdateSleep(sleepAfter, fullFlow, frameSteps, curPar ? popt : null);

        PerfStats.phSleep += PerfStats.Now() - p4;
    }
}
