using System;
using System.Threading.Tasks;

public static class LiquidStateTests
{
    const int C = VoxelWorld.ChunkSize;
    const byte Water = 1, Wall = 2;

    public static void Run()
    {
        QuarterLevels();
        Displacement();
        FullBasin();
        RoundFront();
        foreach (int y in new[] { 1, C })
        {
            Fall(y, StateMerge.WeightedAvg, 20, 122, 46);
            Fall(y, StateMerge.Max, 120, 20, 120);
            Fall(y, StateMerge.Min, 120, 20, 20);
            Fall(y, StateMerge.Own, 20, 120, 20);
            Fall(y, StateMerge.Other, 20, 120, 120);
            Fall(y, StateMerge.Own, 0, 255, 255, true);
        }

        var serial = Converge(false);
        var parallel = Converge(true);
        for (int i = 0; i < serial.Length; i++)
            Check(serial.g[i] == parallel.g[i] && serial.mass[i] == parallel.mass[i] &&
                  serial.state[i] == parallel.state[i], "Расхождение режимов в клетке " + i);

        CompareSurfacePass();
        NormalizeAndRefill();
        Streaming();
    }

    static void CompareSurfacePass()
    {
        SimContext Basin()
        {
            var c=Make(C*5,C,C*4);
            c.minMass=.1f;
            for (int z=0;z<c.w.sz;z++)
            for (int x=0;x<c.w.sx;x++)
            for (int y=0;y<4;y++)
            {
                int i=c.w.Idx(x,y,z);
                float volume=y<3 ? 1f : x==C && z%3==0 ? .02f : (x+z)%4==0 ? .5f : .75f;
                c.ops.Create(i,Water,volume);
                c.w.state[i]=(byte)(x+z);
            }
            return c;
        }
        var a=Basin();
        var b=Basin();
        var serial=new LiquidSystem(a);
        var parallel=new LiquidSystem(b);
        for (int tick=0;tick<5;tick++)
        {
            int salt=serial.BeginFlow(false);
            parallel.BeginFlow(false);
            for (int ch=0;ch<a.w.chunkCount;ch++)
            {
                serial.FlowChunk(ch,salt);
                parallel.FlowChunk(ch,salt);
            }
            serial.EndFlow();
            parallel.EndFlow(4);
            for (int i=0;i<a.w.Length;i++)
                if (a.w.g[i]!=b.w.g[i] || a.w.mass[i]!=b.w.mass[i] || a.w.state[i]!=b.w.state[i])
                    throw new InvalidOperationException($"Разный результат сбора поверхности на шаге {tick}, клетка {i}");
        }
    }

    static void QuarterLevels()
    {
        foreach (int left in new[] { 0, C - 1 })
        for (int high = 1; high <= 4; high++)
        for (int low = 0; low <= high; low++)
        {
            var c = Make(left + 2, 1);
            if (left > 0) c.ops.Create(c.w.Idx(left - 1, 0, 0), Wall);
            int i = Put(c, left, 0, high * .25f, 0);
            int j = c.w.Idx(left + 1, 0, 0);
            if (low > 0) Put(c, left + 1, 0, low * .25f, 0);
            var flow = new LiquidSystem(c);
            int moved = (high - low) / 2;
            for (int step = 0; step < 3; step++)
            {
                flow.Flow();
                Check(c.w.mass[i] == (high - moved) * .25f && c.w.mass[j] == (low + moved) * .25f,
                    $"Уровни {high}+{low}, x={left}, шаг {step}");
            }
        }

        var pool = Make(2 * C + 1, 2 * C + 1);
        for (int x = C - 2; x <= C + 2; x++)
            for (int y = C; y < C + 4; y++) Put(pool, x, y, 1f, 0);
        var water = new LiquidSystem(pool);
        for (int step = 0; step < 80; step++)
        {
            water.Flow();
            float total = 0;
            for (int i = 0; i < pool.w.Length; i++)
            {
                float v = pool.w.mass[i];
                if (v == 0 && pool.w.g[i] == 0) continue;
                Check(v > 0 && v <= 1 && v * 4 == (int)(v * 4) && pool.w.g[i] == Water,
                    $"Дробление или переполнение на шаге {step}, клетка {i}, объём {v}");
                total += v;
            }
            Check(total == 20f, "Изменение массы при падении через границу");
        }
    }

    static void Displacement()
    {
        var c = Make(3, 1);
        Put(c, 0, 0, .75f, 0);
        Put(c, 1, 0, .75f, 0);
        Put(c, 2, 0, .75f, 0);
        Check(!c.ops.EvictLiquid(1, -1, 0), "Недостаточно места для вытеснения");
        Check(c.w.mass[0] == .75f && c.w.mass[1] == .75f && c.w.mass[2] == .75f,
            "Частичное вытеснение при отказе");
        Put(c, 2, 0, .5f, 0);
        Check(c.ops.EvictLiquid(1, -1, 0) && c.w.mass[0] == 1f && c.w.mass[1] == 0f &&
            c.w.mass[2] == 1f, "Вытеснение по четвертям");
    }

    static void FullBasin()
    {
        var c = Make(5, 4, 5);
        var w = c.w;
        for (int x = 0; x < 5; x++)
        for (int z = 0; z < 5; z++)
        for (int y = 0; y < 4; y++)
        {
            int i = w.Idx(x, y, z);
            if (x == 0 || x == 4 || z == 0 || z == 4 || y == 3) c.ops.Create(i, Wall);
            else c.ops.Create(i, Water, 1f);
        }
        int src = w.Idx(2, 0, 2), outlet = w.Idx(1, 3, 1);
        var body = new System.Collections.Generic.HashSet<int> { src, w.Idx(2, 3, 2) };
        c.ops.Clear(w.Idx(2, 3, 2));
        Check(!c.ops.EvictLiquid(src, -1, 0, body) && w.mass[src] == 1f,
            "Вода попала внутрь тела");
        c.ops.Clear(outlet);
        Check(c.ops.EvictLiquid(src, -1, 0, body) && w.g[src] == 0 && w.mass[outlet] == 1f,
            "Вода не поднялась до свободного выхода");
        float total = 0;
        for (int i=0;i<w.mass.Length;i++) total += w.mass[i];
        Check(total == 27f, "Потеря массы при вытеснении");
    }

    static void RoundFront()
    {
        var c = Make(81, 8, 81);
        for (int x = 36; x <= 44; x++)
        for (int z = 36; z <= 44; z++)
        for (int y = 0; y < 5; y++) c.ops.Create(c.w.Idx(x, y, z), Water, 1f);
        var flow = new LiquidSystem(c);
        for (int t = 0; t < 300; t++) flow.Flow();
        // Среднее cos(4θ) с весом r⁴ выделяет выступы вдоль осей и диагоналей.
        double bias = 0, weight = 0;
        for (int x = -40; x <= 40; x++)
        for (int z = -40; z <= 40; z++)
        {
            if (c.w.mass[c.w.Idx(40 + x, 0, 40 + z)] <= 0f) continue;
            int r2 = x * x + z * z;
            weight += r2 * r2;
            bias += r2 * r2 - 8 * x * x * z * z;
        }
        Check(weight > 0 && Math.Abs(bias / weight) < .15, "Неравномерное растекание по плоскости");
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("LiquidStateTests: " + message);
    }

    public static void ConnectedSurface()
    {
        // Ломаный канал через три чанка. Единственная сухая клетка в конце,
        // ещё одна за стеной у источника. Прямая передача перепутала бы состояния.
        var c = Make(2 * C + 5, 1, 7);
        var w = c.w;
        var path = new System.Collections.Generic.List<int>();
        for (int x = 1; x <= C + 1; x++) path.Add(w.Idx(x, 0, 1));
        for (int z = 2; z <= 5; z++) path.Add(w.Idx(C + 1, 0, z));
        for (int x = C + 2; x < w.sx - 1; x++) path.Add(w.Idx(x, 0, 5));
        for (int x = 0; x < w.sx; x++)
            for (int z = 0; z < w.sz; z++) c.ops.Create(w.Idx(x, 0, z), Wall);
        int isolated = w.Idx(1, 0, 3);
        c.ops.Clear(isolated);
        c.ops.mergeOf[Water] = StateMerge.Other;
        for (int k = 0; k < path.Count - 1; k++)
        {
            c.ops.Create(path[k], Water, k == 0 ? .5f : .25f);
            w.state[path[k]] = (byte)(k + 1);
        }
        int end = path[path.Count - 1];
        c.ops.Clear(end);
        var flow = new LiquidSystem(c);
        var store = new ColumnStore(w);
        Check(store.Unload(1, 0), "Выгрузка середины канала");
        flow.Flow();
        Check(w.mass[path[0]] == .5f && w.g[end] == 0, "Поток через выгруженный чанк");
        Check(store.Load(1, 0), "Загрузка середины канала");
        w.chunkActive[1] = false;
        w.chunkSleep[1] = true;
        flow.Flow();
        Check(!w.chunkSleep[1], "Поток не разбудил промежуточный чанк");
        for (int k = 0; k < path.Count; k++)
            Check(w.mass[path[k]] == .25f && w.state[path[k]] == Math.Max(1, k),
                "Неверный объём или состояние на повороте канала " + k);
        Check(w.g[isolated] == 0, "Вода пересекла стену");

        // Слив имеет приоритет перед сухим местом на том же уровне.
        var ledge = Make(3, 2);
        ledge.ops.Create(0, Wall);
        ledge.ops.Create(1, Wall);
        Put(ledge, 1, 1, .25f, 19);
        var fall = new LiquidSystem(ledge);
        fall.Flow();
        fall.Flow();
        Check(ledge.w.mass[2] == .25f && ledge.w.state[2] == 19 &&
            TestFixture.SumMass(ledge.w) == .25, "Последняя четверть не стекла со ступени");

        var shelf = Make(3, 2);
        Put(shelf, 0, 0, .75f, 0);
        Put(shelf, 1, 0, 1f, 0);
        Put(shelf, 2, 0, 1f, 0);
        int top = Put(shelf, 2, 1, .25f, 0);
        new LiquidSystem(shelf).Flow();
        Check(shelf.w.g[top] == 0 && shelf.w.mass[0] == 1f && shelf.w.mass[1] == 1f &&
            shelf.w.mass[2] == 1f, "Избыток остался над полным рядом");
    }

    static SimContext Make(int sx, int sy, int sz = 1)
    {
        var w = new VoxelWorld(sx, sy, sz);
        var reg = new MaterialRegistry
        {
            n = 3, kind = new[] { MatKind.Empty, MatKind.Liquid, MatKind.Solid },
            visc = new float[3], minMassOf = new float[3], dampOf = new float[3]
        };
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        return new SimContext(w, ops, reg, new SimRandom(123)) { flowDamping = 1f, minMass = 0f };
    }

    static int Put(SimContext c, int x, int y, float mass, byte state)
    {
        int i = c.w.Idx(x, y, 0);
        c.ops.Create(i, Water, mass);
        c.w.state[i] = state;
        return i;
    }

    // Один и тот же перенос локально и через нижнюю грань в неактивный загруженный чанк.
    static void Fall(int y, StateMerge policy, byte own, byte other, byte expected, bool empty = false)
    {
        var c = Make(1, y + 1);
        var w = c.w;
        c.ops.mergeOf[Water] = policy;
        int src = Put(c, 0, y, 0.25f, other);
        int dst = w.Idx(0, y - 1, 0);
        if (!empty) Put(c, 0, y - 1, 0.75f, own);
        if (y == C) w.chunkActive[w.ChunkOf(dst)] = false;
        new LiquidSystem(c).Flow();
        Check(w.g[src] == 0 && w.mass[src] == 0f && w.state[src] == 0, "Источник не очищен, y=" + y);
        Check(w.g[dst] == Water && w.mass[dst] == (empty ? 0.25f : 1f) && w.state[dst] == expected,
              policy + ", y=" + y + ": ожидалось " + expected + ", получено " + w.state[dst]);
    }

    // Слева источник уже получил 200, но через грань отдаёт исходные 44.
    // Справа поток в ту же пустую клетку создаёт локальную заявку до применения грани.
    static VoxelWorld Converge(bool parallel)
    {
        var c = Make(C + 2, 1);
        var w = c.w;
        c.ops.mergeOf[Water] = StateMerge.Other;
        c.ops.Create(w.Idx(C - 3, 0, 0), Wall);
        Put(c, C - 2, 0, 1f, 200);
        int src = Put(c, C - 1, 0, 0.5f, 44);
        int dst = w.Idx(C, 0, 0);
        int right = Put(c, C + 1, 0, 0.5f, 190);
        var flow = new LiquidSystem(c);
        w.deferEvents = true;
        if (parallel)
        {
            int salt = flow.BeginFlow();
            Parallel.For(0, w.chunkCount, ch =>
            {
                var worker = new SimContext(w, c.ops, c.reg, c.rnd.Fork()) { flowDamping = c.flowDamping };
                new LiquidSystem(worker).FlowChunk(ch, salt);
            });
            flow.EndFlow();
        }
        else flow.Flow();
        w.deferEvents = false;
        Check(w.state[src] == 200 && w.state[right] == 190 && w.mass[right] < 0.5f &&
              w.g[dst] == Water && w.state[dst] == 44, "Заявка и поток через грань: неверный источник");
        Check(Math.Abs(TestFixture.SumMass(w) - 2.0) < 1e-6, "Изменилась масса встречных потоков");
        return w;
    }

    static void NormalizeAndRefill()
    {
        var c = Make(1, 3);
        var w = c.w;
        int bottom = w.Idx(0, 0, 0);
        w.state[bottom] = w.newState[bottom] = 99;
        int mid = Put(c, 0, 1, 0.5f, 33);
        Put(c, 0, 2, 0.5f, 77);
        NormalizeMassPhase.RunChunk(w, c.ops, 0);
        Check(w.state[bottom] == 0 && w.newState[bottom] == 0, "Состояние воздуха не сброшено");
        c.ops.mergeOf[Water] = StateMerge.Own;
        new LiquidSystem(c).Flow();
        Check(w.state[bottom] == 33 && w.state[mid] == 77, "Повторное заполнение опустевшей клетки");
    }

    static void Streaming()
    {
        var c = Make(C + 1, C + 1);
        var w = c.w;
        c.ops.Create(w.Idx(C - 2, 0, 0), Wall);
        int src = Put(c, C - 1, 0, 1f, 62);
        int dst = Put(c, C, 0, 0.5f, 121);
        int top = Put(c, C, C, 1f, 246);
        w.newState[dst] = 99;
        var store = new ColumnStore(w);
        var stream = new ColumnStreamer(w, store) { loadRadius = 0, unloadMargin = 0 };
        stream.Update(0, 0);
        Check(!store.IsLoaded(1, 0) && w.state[dst] == 0 && w.newState[dst] == 0 && w.state[top] == 0,
              "Выгрузка не очистила колонку");
        new LiquidSystem(c).Flow();
        Check(w.mass[src] == 1f && w.state[src] == 62 && w.g[dst] == 0 && w.state[dst] == 0,
              "Утечка потока в выгруженную колонку");
        stream.Update(1, 0);
        Check(w.state[dst] == 121 && w.newState[dst] == 121 && w.state[top] == 246 && w.newState[top] == 246,
              "Загрузка не восстановила оба буфера состояния");
    }
}
