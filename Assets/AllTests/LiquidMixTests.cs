using System;
using UnityEngine;
using CellRules;

public static class LiquidMixTests
{
    const byte Water = 1, Oil = 2, Sand = 6;

    static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException("LiquidMix: " + message);
    }

    static SimContext World(int x, int y, int z = 1)
    {
        var w = new VoxelWorld(x, y, z);
        var reg = new MaterialRegistry
        {
            n = 7,
            kind = new[] { MatKind.Empty, MatKind.Liquid, MatKind.Liquid, MatKind.Liquid,
                           MatKind.Liquid, MatKind.Liquid, MatKind.Powder },
            dens = new[] { 0f, 3f, 1.5f, 2f, 1f, 4f, 2.5f },
            visc = new float[7], minMassOf = new float[7], dampOf = new float[7],
            hasRule = new bool[7], lifeCh = new float[7], decay = new byte[7],
            contacts = new CellRules.CompiledRule[49], tickRules = new CellRules.CompiledRule[7]
        };
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        return new SimContext(w, ops, reg, new SimRandom(733)) { minMass = 0, flowDamping = 1 };
    }

    static double Sum(VoxelWorld w, byte id)
    {
        double sum = 0;
        for (int i = 0; i < w.Length; i++)
        {
            if (w.g[i] == 0) Require(!w.IsMixed(i) && w.mass[i] == 0, "Доли в воздухе");
            if (w.g[i] == 0 || w.g[i] == Sand) continue;
            var mix = w.Mixture(i);
            Require(BitConverter.SingleToInt32Bits(mix.Total) == BitConverter.SingleToInt32Bits(w.mass[i]) &&
                mix.Dominant == w.g[i] && mix.Total > 0, "Неверный состав");
            sum += mix.Amount(id);
        }
        return sum;
    }

    public static void Run()
    {
        FlowMaskEquivalence();
        Weights();
        StorageAndDisplacement();
        Capacity();
        EqualDensity();
        bool parallel = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        try
        {
            var a = Basin(false);
            var b = Basin(true);
            for (int i = 0; i < a.Length; i++)
                Require(a.g[i] == b.g[i] && a.mass[i] == b.mass[i] &&
                    a.Mixture(i).Equals(b.Mixture(i)), "Расхождение режимов в клетке " + i);
        }
        finally
        {
            SimulationManager.ParallelEnabled = parallel;
            SimulationManager.ParallelThreads = threads;
        }
    }

    public static void MassPages()
    {
        var w = new VoxelWorld(32,16,16);
        int start = w.ChunkBase(1);
        w.mass[start] = 0;
        w.CopyMassToBuffer();
        Require(w.mass[start] == 0 && w.mass.Page(1) == null && w.newMass.Page(1) == null,
            "Сухой чанк занял страницу массы");
        System.Threading.Tasks.Parallel.For(0, 64, k => w.mass[start+k] = k+1);
        w.CopyMassToBuffer();
        for (int k = 0; k < 64; k++)
            Require(w.newMass[start+k] == k+1, "Потеря первой записи");
        w.newMass[start] = .25f;
        Require(w.mass[start] == 1, "Страницы потока и снимка совпадают");
        w.mass.Restore(1, new float[VoxelWorld.ChunkVolume], 0);
        w.CopyMassToBuffer();
        Require(w.mass.Page(1) == null && w.newMass.Page(1) == null, "Осталась масса старой колонки");

        int i = w.Idx(15, 2, 2);
        var mix = LiquidMix.Pure(Water, .75f);
        mix.Add(Oil, .25f);
        w.SetMixture(i, mix);
        int j = i-1;
        var other = LiquidMix.Pure(Oil, .5f);
        other.Add(Water, .5f);
        w.SetMixture(j, other);
        w.CopyMassToBuffer();
        Array.Clear(w.chunkDirty,0,2);
        Array.Clear(w.lightDirty,0,2);
        w.chunkSleep[1] = true;
        w.deferEvents = true;
        Require(w.TryDiffusePairs(i, j, w.newMass[i], w.newMass[j]) &&
            w.Mixture(i).Amount(Water) == .6875f && w.Mixture(j).Amount(Water) == .5625f &&
            w.Mixture(j).Id(0) == Water, "Обмен долями в обратном порядке");
        Require(w.mixDirty[0] && !w.chunkDirty[0] && !w.lightDirty[0] && w.chunkSleep[1],
            "Изменение долей вызвало пересборку");
        w.ApplyPendingFlags();
        Require(!w.chunkSleep[1] && !w.chunkDirty[1], "Пробуждение через шов");
        // Во время потока новая масса и состав опережают снимок mass.
        w.mass[i] = .5f;
        Require(w.TryDiffusePairs(i, j, w.newMass[i], w.newMass[j]) && w.mass[i] == 1f,
            "Не обновилась масса после обмена");
        w.ApplyPendingFlags();
        Require(w.chunkDirty[0] && w.chunkDirty[1], "Пропущено изменение высоты");

        var distinct = LiquidMix.Pure(3, .5f);
        distinct.Add(4, .5f);
        w.SetMixture(j, distinct);
        var original = w.Mixture(i);
        Require(w.CanMix(i,j) && !w.TryDiffusePairs(i,j,1,1) &&
            w.Mixture(i).Equals(original) && w.Mixture(j).Equals(distinct),
            "Обмен между разными парами изменил состав до общего расчёта");
        distinct.Add(5, .25f);
        w.SetMixture(j, distinct);
        Require(!w.CanMix(i,j) && !w.CanMix(j,i), "Пропущен предел примесей");
        w.Clear();
        Require(w.mass.Page(0) == null && w.newMass.Page(0) == null, "Масса после очистки");
    }

    internal static void FlowMaskEquivalence()
    {
        var a = World(35, 18, 19);
        var b = World(35, 18, 19);
        a.ops.useFlowMask = a.ops.fastDiffusion = a.ops.skipDryLayers = false;
        foreach (var c in new[] { a, b })
        {
            c.minMass = .03f;
            var w = c.w;
            for (int i = 0; i < 640; i++)
                c.ops.Create(i, Water, 1f);
            var random = new System.Random(812);
            for (int k = 0; k < 900; k++)
            {
                int i = w.Idx(random.Next(w.sx), random.Next(w.sy), random.Next(w.sz));
                c.ops.Create(i, k % 5 == 0 ? Oil : Water, k % 7 == 0 ? .01f : .8f);
                w.state[i] = (byte)(k % 255);
                w.moved[i] = k % 11 == 0;
            }
        }
        var fa = new LiquidSystem(a);
        var fb = new LiquidSystem(b);
        bool sawMask = false, sawDense = false;
        for (int step = 0; step < 12; step++)
        {
            a.w.chunkActive[1] = b.w.chunkActive[1] = step % 3 != 1;
            fa.Flow();
            fb.Flow();
            sawDense |= !b.ops.flowCellsReady[0];
            sawMask |= b.ops.flowCellsReady[2];
            var x = a.w;
            var y = b.w;
            for (int i = 0; i < x.Length; i++)
                if (x.g[i] != y.g[i] || x.state[i] != y.state[i] ||
                    BitConverter.SingleToInt32Bits(x.mass[i]) != BitConverter.SingleToInt32Bits(y.mass[i]) ||
                    (x.IsMixed(i) || y.IsMixed(i)) && !x.Mixture(i).Equals(y.Mixture(i)))
                    throw new InvalidOperationException($"Маска жидкости: шаг {step}, клетка {i}");
        }
        Require(sawMask && sawDense, "Не проверены обе ветви обхода остатков");
    }

    // Сравниваем с полным обходом после каждого тика, включая переходы
    // между плотным и разреженным режимами и вытеснение у границы чанка.
    public static void WalkMaskEquivalence()
    {
        bool parallel = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        try
        {
            var a = World(49, 20, 33);
            var b = World(49, 20, 33);
            a.ops.useWalkMask = a.ops.skipDryLayers = a.ops.fastDiffusion = false;
            a.w.materials.filterContacts = false;
            foreach (var c in new[] { a, b })
            {
                var w = c.w;
                var random = new System.Random(354);
                for (int k = 0; k < 1100; k++)
                    c.ops.Create(w.Idx(random.Next(w.sx), random.Next(w.sy), random.Next(w.sz)),
                        k % 3 == 0 ? Sand : k % 2 == 0 ? Water : Oil, .7f);
                // Полный объём на стыках чанков, пары в разном порядке и третий компонент.
                for (int y = 12; y <= 18; y++)
                for (int z = 10; z <= 21; z++)
                for (int x = 10; x <= 21; x++)
                {
                    int i = w.Idx(x,y,z);
                    c.ops.Create(i, Water, 1f);
                    if (y != 18) continue;
                    bool reverse = (x & 1) == 0;
                    var mix = LiquidMix.Pure(reverse ? Oil : Water, .75f);
                    mix.Add(reverse ? Water : Oil, .25f);
                    if (x == 16 && z == 16) mix.Add(3, .125f);
                    w.SetMixture(i, mix);
                }
                c.ops.Create(w.Idx(15, 16, 15), Sand);
                c.ops.Create(w.Idx(15, 15, 15), Water, .3f);
                for (int i = 0; i <= CellOperations.SparseLimit; i++)
                    c.ops.Create(i, Sand);
            }
            var reference = new SimulationManager(a);
            var candidate = new SimulationManager(b);
            SimulationManager.ParallelThreads = 4;
            bool sparse = false;
            for (int tick = 0; tick < 40; tick++)
            {
                SimulationManager.ParallelEnabled = false;
                reference.Step();
                SimulationManager.ParallelEnabled = tick % 2 == 0;
                candidate.Step();
                foreach (int count in b.ops.walkCount)
                    if (count > 0) sparse = true;
                if (tick == 0) Require(b.ops.walkCount[0] < 0, "Плотный чанк попал в маску");
                var x = a.w;
                var y = b.w;
                for (int i = 0; i < x.Length; i++)
                    if (x.g[i] != y.g[i] || x.state[i] != y.state[i] || x.moved[i] != y.moved[i] ||
                        !x.current.At(i).Equals(y.current.At(i)) ||
                        BitConverter.SingleToInt32Bits(x.mass[i]) != BitConverter.SingleToInt32Bits(y.mass[i]) ||
                        (x.IsMixed(i) || y.IsMixed(i)) && !x.Mixture(i).Equals(y.Mixture(i)))
                        throw new InvalidOperationException($"Маска обхода: тик {tick}, клетка {i}");
            }
            Require(sparse, "Не проверен разреженный обход");
        }
        finally
        {
            SimulationManager.ParallelEnabled = parallel;
            SimulationManager.ParallelThreads = threads;
        }
    }

    public static void InertSolidEquivalence()
    {
        const byte stone = 3, timer = 4, decay = 5;
        var a = World(32, 16, 16);
        var b = World(32, 16, 16);
        a.ops.useWalkMask = false;
        foreach (var c in new[] { a, b })
        {
            var reg = c.reg;
            reg.kind[stone] = reg.kind[timer] = reg.kind[decay] = MatKind.Solid;
            c.ops.SetKinds(reg.kind);
            reg.stateKind = new StateKind[reg.n];
            reg.stateKind[timer] = StateKind.Timer;
            for (int i = 0; i < c.w.Length; i++) c.ops.Create(i, stone);
            c.ops.Create(0, timer);
            c.ops.Create(1, decay);
            c.w.state[2] = 37;
            c.w.mass[2] = .25f;
        }
        var reference = new SimulationManager(a);
        var candidate = new SimulationManager(b);
        int[] expected = { 0, 2, 1, 0, CellOperations.SparseLimit, -1 };
        for (int tick = 0; tick < expected.Length; tick++)
        {
            if (tick == 1)
            {
                foreach (var c in new[] { a, b })
                {
                    c.reg.lifeCh[decay] = 1f;
                    c.reg.decay[decay] = stone;
                    c.reg.hasRule[timer] = true;
                    c.reg.tickRules[timer] = new CompiledRule {
                        mx = timer, x = new RuleCond(), thresholds = new[] { 1f },
                        sets = new[] { new[] { new CompiledResult {
                            src = new RuleResult { action = ResultAction.AddState, stateMin = 1 }
                        } } }
                    };
                }
            }
            if (tick == 3)
                foreach (var c in new[] { a, b })
                {
                    c.reg.hasRule[timer] = false;
                    c.reg.tickRules[timer] = null;
                }
            if (tick >= 4)
                foreach (var c in new[] { a, b })
                    for (int i = 0; i < CellOperations.SparseLimit + tick - 4; i++)
                        c.ops.Create(3 + i, Sand);
            reference.Step();
            candidate.Step();
            Require(b.ops.walkCount[0] == expected[tick] && b.ops.walkCount[1] == 0,
                "Неверное число кандидатов в твёрдом чанке");
            for (int i = 0; i < a.w.Length; i++)
                if (a.w.g[i] != b.w.g[i] || a.w.state[i] != b.w.state[i] || a.w.moved[i] != b.w.moved[i] ||
                    BitConverter.SingleToInt32Bits(a.w.mass[i]) != BitConverter.SingleToInt32Bits(b.w.mass[i]))
                    throw new InvalidOperationException($"Твёрдые клетки: тик {tick}, клетка {i}");
        }
        Require(b.w.state[0] == 2 && b.w.g[1] == stone && b.w.state[2] == 37 && b.w.mass[2] == .25f,
            "Реакция, распад или сохранение состояния твёрдой клетки");
    }

    public static void ChunkMaterialEquivalence()
    {
        CheckMaterialFaces();
        const byte solid = 3, gas = 4, effect = 5;
        var a = World(64, 1);
        var b = World(64, 1);
        a.w.materials.filterContacts = false;
        foreach (var c in new[] { a, b })
        {
            var reg = c.reg;
            var w = c.w;
            var tags = w.materials;
            reg.kind[solid] = MatKind.Solid;
            reg.kind[gas] = MatKind.Gas;
            reg.kind[effect] = MatKind.Effect;
            c.ops.SetKinds(reg.kind);
            reg.lifeCh[effect] = .5f;
            reg.stateKind = new StateKind[reg.n];
            reg.stateKind[solid] = StateKind.Timer;
            reg.hasRule[solid] = reg.hasRule[Oil] = true;
            reg.contacts[solid * reg.n + Oil] = reg.contacts[Oil * reg.n + solid] =
                new CompiledRule {
                    mx = solid, x = new RuleCond(), y = new RuleCond(), thresholds = new[] { 1f },
                    sets = new[] { new[] { new CompiledResult {
                        src = new RuleResult { action = ResultAction.AddState, stateMin = 1 }
                    } } }
                };
            tags.Prepare(reg);
            c.ops.Create(0, gas);
            c.ops.Create(1, effect);
            c.ops.Create(2, Sand);
            var expected = ChunkFlags.Gas | ChunkFlags.Effect | ChunkFlags.Powder | ChunkFlags.Lifetime;
            Require((tags.Flags(0) & expected) == expected, "Типы материалов");
            w.Clear();
            Require(tags.Flags(0) == ChunkFlags.None, "Очистка меток");
            for (int x = 0; x < w.sx; x++) c.ops.Create(w.Idx(x, 0, 0), solid);
            int j = w.Idx(16, 0, 0);
            if (tags.filterContacts) Require(!tags.CanContact(w, 15, solid, reg.n), "Лишний контакт");
            var mix = LiquidMix.Pure(Water, .9f);
            mix.Add(Oil, .1f);
            w.SetMixture(j, mix);
            Require(tags.CanContact(w, 15, solid, reg.n), "Не замечен реагент через грань");
            if (tags.filterContacts) Require(!tags.CanContact(w, 14, solid, reg.n), "Дальний реагент");
            var store = new ColumnStore(w);
            Require(store.Unload(1, 0) && tags.Flags(1) == ChunkFlags.None && !tags.Contains(1, Oil),
                "Метки выгруженной колонки");
            expected = ChunkFlags.MixedLiquid | ChunkFlags.Liquid | ChunkFlags.ContactRule | ChunkFlags.Reactive;
            Require(store.Load(1, 0) && tags.Contains(1, Oil) && tags.Contains(1, Water) &&
                (tags.Flags(1) & expected) == expected, "Метки смеси после загрузки");
        }
        var reference = new SimulationManager(a);
        var candidate = new SimulationManager(b);
        for (int tick = 0; tick < 8; tick++)
        {
            reference.Step();
            candidate.Step();
            for (int i = 0; i < a.w.Length; i++)
                if (a.w.g[i] != b.w.g[i] || a.w.state[i] != b.w.state[i] || a.w.moved[i] != b.w.moved[i] ||
                    BitConverter.SingleToInt32Bits(a.w.mass[i]) != BitConverter.SingleToInt32Bits(b.w.mass[i]))
                    throw new InvalidOperationException($"Фильтр контактов: тик {tick}, клетка {i}");
        }
        Require(b.w.state[15] == 8 && b.w.state[b.w.Idx(63, 0, 0)] == 0, "Контакт через грань");
    }

    static void CheckMaterialFaces()
    {
        const int n = 255;
        const byte solid = 31, target = 254;
        var reg = new MaterialRegistry {
            n = n, kind = new MatKind[n], lifeCh = new float[n], hasRule = new bool[n],
            tickRules = new CompiledRule[n], contacts = new CompiledRule[n * n]
        };
        reg.kind[solid] = MatKind.Solid;
        reg.hasRule[solid] = true;
        reg.contacts[solid * n + target] = new CompiledRule();
        int side = VoxelWorld.ChunkSize;
        var w = new VoxelWorld(3 * side, 3 * side, 3 * side);
        var tags = w.materials;
        tags.Prepare(reg);
        int center = w.ChunkOf(w.Idx(side, side, side));
        for (int face = 0; face < 6; face++)
        {
            int local = (face % 2 == 0 ? 0 : side - 1) << (face / 2 * VoxelWorld.ChunkBits);
            int cell = w.ChunkBase(center) + local;
            int other = w.Neighbor(center, face);
            tags.Add(cell, solid);
            Require(!tags.CanContact(w, cell, solid, n), "Ложный сосед");
            tags.Add(w.ChunkBase(other), target);
            Require(tags.CanContact(w, cell, solid, n), "Пропущена грань " + face);
            tags.Reset(other);
        }
        System.Threading.Tasks.Parallel.For(1, n, id => tags.Add(0, (byte)id));
        for (int id = 1; id < n; id++)
            Require(tags.Contains(0, (byte)id), "Потерян ID при параллельной записи");
    }

    static void Weights()
    {
        var c = World(1, 2);
        int i = c.w.Idx(0, 1, 0);
        c.ops.Create(i, Water, .5f);
        c.ops.Create(0, Oil);
        var flow = new LiquidSystem(c);
        Require(c.CellMass(i) == 1.5f && c.CellMass(i) == c.CellMass(0), "Вес половины клетки");
        flow.StepSwap(0, 1, 0, i, Water);
        Require(c.w.g[i] == Water, "Обмен при равных массах");
        c.ops.Create(0, Water, .25f);
        c.ops.Create(i, Oil);
        flow.StepSwap(0, 1, 0, i, Oil);
        Require(c.w.g[0] == Oil && c.w.mass[i] == .25f, "Полное масло не вытеснило четверть воды");
        for (int step = 0; step < 50; step++) { c.w.ClearMoved(); flow.Flow(); }
        Require(Math.Abs(c.w.Mixture(i).Amount(Oil) / c.w.mass[i] - .8f) < .001f, "Остался верхний слой");
        Require(Math.Abs(Sum(c.w, Water) - .25) < .00001 && Math.Abs(Sum(c.w, Oil) - 1) < .00001,
            "Изменился объём при диффузии");
    }

    static void StorageAndDisplacement()
    {
        var c = World(2, 2);
        var w = c.w;
        c.ops.Create(0, Water, .25f);
        Require(c.ops.TryDeposit(0, LiquidMix.Pure(Oil, .5f), 0, 0), "Приём масла");
        var mix = w.Mixture(0);
        Require(c.CellMass(0) == 1.5f && c.Pass(Sand, 0), "Вес смеси для песка");
        var store = new ColumnStore(w);
        Require(store.Unload(0, 0) && !w.IsMixed(0) && store.Load(0, 0) &&
                mix.Equals(w.Mixture(0)), "Колонка потеряла состав");
        int top = w.Idx(0, 1, 0);
        c.ops.Swap(0, top);
        Require(!w.IsMixed(0) && mix.Equals(w.Mixture(top)), "Swap потерял состав");
        var particles = new FreeParticles(w, c.ops, c.reg, 4) { maxAge = 0 };
        Require(particles.Emit(top, Vector3.zero) && !w.IsMixed(top), "Вылет смеси");
        c.ops.Create(0, Sand);
        for (int j = 0; j < 20 && particles.count > 0; j++) particles.Step(.02f);
        c.ops.Clear(0);
        Require(mix.Equals(w.Mixture(top)), "Посадка смеси");
        c.ops.Swap(0, top);
        c.ops.Create(top, Sand);
        c.ops.SinkInto(top, 0);
        Require(!w.IsMixed(0) && Sum(w, Water) == .25 && Sum(w, Oil) == .5, "Вытеснение песком");
        c.ops.EvictLiquid(1, -1, 0);
        Require(Sum(w, Water) == .25 && Sum(w, Oil) == .5, "Вытеснение телом");
    }

    static void Capacity()
    {
        foreach (int x in new[] { 0, VoxelWorld.ChunkSize - 1 })
        {
            var c = World(x + 2, 1);
            var mix = LiquidMix.Pure(Water, .1f);
            for (byte id = 2; id <= 4; id++) mix.Add(id, .1f);
            int i = c.w.Idx(x, 0, 0);
            c.w.SetMixture(i, mix);
            c.ops.Create(c.w.Idx(x + 1, 0, 0), 5);
            new LiquidSystem(c).Flow();
            for (byte id = 1; id <= 5; id++)
                Require(Math.Abs(Sum(c.w, id) - (id == 5 ? 1 : .1)) < .00001, "Пятый компонент вытеснил " + id);
        }
        var sealedCell = World(1, 1);
        sealedCell.ops.Create(0, Oil, .01f);
        sealedCell.minMass = .03f;
        sealedCell.ops.EvictLiquid(0, -1, 0);
        new LiquidSystem(sealedCell).Flow();
        Require(sealedCell.w.mass[0] == .01f && sealedCell.ops.destroyedMass == 0,
            "Потеря капли в закрытом объёме");
    }

    static void EqualDensity()
    {
        var c = World(1, 2);
        c.reg.dens[Oil] = c.reg.dens[Water];
        int top = c.w.Idx(0, 1, 0);
        c.ops.Create(0, Water);
        c.ops.Create(top, Oil);
        c.maxCompress = 0;
        var flow = new LiquidSystem(c);
        for (int i = 0; i < 25; i++) flow.Flow();
        Require(Math.Abs(c.w.Mixture(top).Amount(Water) - .5) < .0001 &&
            Math.Abs(c.w.Mixture(0).Amount(Oil) - .5) < .0001, "Слой при одинаковой плотности");
        var other = World(1, 1);
        var mix = LiquidMix.Pure(Water, .875f);
        mix.Add(Oil, .125f);
        other.w.SetMixture(0, mix);
        other.reg.lifeCh[Oil] = 1;
        new SimulationManager(other).Step();
        Require(other.w.g[0] == Water && other.w.mass[0] == .875f && !other.w.IsMixed(0)
            && other.ops.destroyedMass == .125f, "Распад примеси затронул воду");
    }

    // Налив масла на воду с переходом через две границы чанков.
    static VoxelWorld Basin(bool parallel)
    {
        SimulationManager.ParallelEnabled = parallel;
        SimulationManager.ParallelThreads = 3;
        var c = World(34, 3, 2);
        var w = c.w;
        var sim = new SimulationManager(c);
        for (int x = 0; x < w.sx; x++)
            for (int z = 0; z < w.sz; z++)
            {
                c.ops.Create(w.Idx(x, 0, z), Water);
                c.ops.Create(w.Idx(x, 1, z), Oil, x % 2 == 0 ? .25f : .75f);
            }
        for (int step = 0; step < 160; step++) sim.Step();
        double water = Sum(w, Water), oil = Sum(w, Oil);
        Require(Math.Abs(water - 68) < .001 && Math.Abs(oil - 34) < .001,
            $"Баланс после налива: вода {water}, масло {oil}");
        for (int x = 0; x < w.sx; x++)
            for (int z = 0; z < w.sz; z++)
            {
                int top = w.Idx(x, 1, z);
                var a = w.Mixture(top);
                var b = w.Mixture(w.Idx(x, 0, z));
                Require(Math.Abs(a.Total - .5f) < .025f, "Не выровнялась поверхность: " + a.Total);
                Require(a.Count == 2 && b.Count == 2 &&
                    Math.Abs(a.Amount(Oil) / a.Total - b.Amount(Oil) / b.Total) < .002f, "Расслоение");
            }
        return w;
    }
}
