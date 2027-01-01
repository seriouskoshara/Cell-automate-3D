using System;
using System.Text;
using UnityEngine;

// Колонки: буферное кольцо и стриминг (4d-2). Активный чанк не подходит к выгруженной колонке.
public static class RingTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        int size = VoxelWorld.ChunkSize;
        var world = fix.Make(5 * size, size, 5 * size).w;
        var store = new ColumnStore(world);
        for (int z = 0; z < 5; z++)
            for (int x = 0; x < 5; x++) store.Unload(x, z);
        var stream = new ColumnStreamer(world, store) { loadRadius = 2, maxOpsPerCall = 1 };
        bool ordered = true;
        for (int i = 0; i < 25; i++)
        {
            ordered &= stream.Update(2, 2) == 1;
            int radius = i == 0 ? 0 : i < 9 ? 1 : 2;
            for (int z = 0; z < 5; z++)
                for (int x = 0; x < 5; x++)
                    if (store.IsLoaded(x, z))
                        ordered &= Math.Max(Math.Abs(x - 2), Math.Abs(z - 2)) <= radius;
        }
        ordered &= store.StoredCount == 0 && stream.Update(2, 2) == 0;
        ordered &= store.Unload(2, 2) && store.StoredCount == 1 && stream.Update(2, 2) == 1 && store.StoredCount == 0;
        sb.AppendLine("R4 Загрузка от центра по одной колонке и внешняя выгрузка => " + (ordered ? "PASS" : "FAIL"));
        CompareModes(sb, fix, size);
        ParticleCrossing(sb, fix, size);
        FlowCoverage(sb, fix, size);
        WaterParticles(sb, fix);
        DebrisPolicy(sb, fix);
        ShadowGeometry(sb, fix);
        BodyManager.TestSupports(fix, sb);
        BodyManager.TestLargeFall(fix, sb);
        BodyManager.TestDebris(fix, sb);

        // R1: активные чанки никогда не соседствуют с выгруженными: кольцо 1 и кольцо 2.
        // Мир имеет 6 колонок по X и 2 по Z при любом размере чанка, выгружена крайняя колонка 5,
        // поэтому последняя активная колонка равна 5 - 1 - ring (3 для кольца 1, 2 для кольца 2).
        {
            int v1, c1, v2, c2;
            RingCheck(fix, 1, out v1, out c1);
            RingCheck(fix, 2, out v2, out c2);
            int e1 = 5 - 1 - 1;
            int e2 = 5 - 1 - 2;
            bool ok = v1 == 0 && v2 == 0 && c1 == e1 && c2 == e2;
            sb.AppendLine("R1 Кольцо X=1: нарушений " + v1 + ", последняя активная колонка " + c1 + " (ожидается " + e1 + "); кольцо X=2: нарушений "
                + v2 + ", последняя активная колонка " + c2 + " (ожидается " + e2 + ") => " + (ok ? "PASS" : "FAIL"));
        }

        // R2: колонки выгружены на 400 тиков: в пустых колонках ничего нет, масса мира и склада сохраняется
        {
            var e = fix.Make(192, 32, 64);
            fix.Basin(e, 2);
            e.sim.borderRing = 1;
            var st = new ColumnStore(e.w);
            double m0 = TestFixture.SumMass(e.w);
            for (int t = 0; t < 40; t++) e.sim.Step();
            st.Unload(5, 0);
            st.Unload(5, 1);
            for (int t = 0; t < 400; t++) e.sim.Step();
            int dirty = DirtyUnloaded(e.w, st);
            double now = TestFixture.SumMass(e.w) + st.StoredMass();
            double resid = m0 + e.ops.createdMass - e.ops.destroyedMass - e.ops.removedMass - now;
            double pct = m0 > 0.0 ? Math.Abs(resid) / m0 * 100.0 : 0.0;
            bool ok = dirty == 0 && pct <= 0.01;
            sb.AppendLine("R2 Две колонки выгружены на 400 тиков: клеток в пустых колонках " + dirty + ", масса " + m0.ToString("F3") + " -> "
                + now.ToString("F3") + " (мир + склад), отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // R3: стриминг: точка отсчёта проходит весь мир, колонки загружаются и выгружаются, инварианты держатся.
        // Тест восстановлен 17 декабря 2026 и прошёл (PASS) в первом же запуске F9.
        {
            var e = fix.Make(192, 32, 64);
            fix.Basin(e, 2);
            e.sim.borderRing = 1;
            var st = new ColumnStore(e.w);
            var sm = new ColumnStreamer(e.w, st);
            sm.loadRadius = 2;
            sm.unloadMargin = 1;
            double m0 = TestFixture.SumMass(e.w);
            int viol = 0, maxCx = -1, maxStored = 0;
            const int ticks = 360;
            for (int t = 0; t < ticks; t++)
            {
                int fx = Mathf.Min(e.w.sx - 1, t * e.w.sx / ticks);
                sm.Update(fx >> VoxelWorld.ChunkBits, 1);
                e.sim.Step();
                viol += RingViolations(e.w, st, 1, ref maxCx);
                if (st.StoredCount > maxStored) maxStored = st.StoredCount;
            }
            int dirty = DirtyUnloaded(e.w, st);
            double now = TestFixture.SumMass(e.w) + st.StoredMass();
            double resid = m0 + e.ops.createdMass - e.ops.destroyedMass - e.ops.removedMass - now;
            double pct = m0 > 0.0 ? Math.Abs(resid) / m0 * 100.0 : 0.0;
            bool ok = viol == 0 && dirty == 0 && pct <= 0.01 && maxStored > 0;
            sb.AppendLine("R3 Стриминг вдоль мира за " + ticks + " тиков: нарушений кольца " + viol + ", клеток в пустых колонках " + dirty
                + ", макс. выгружено колонок " + maxStored + " (> 0), масса " + m0.ToString("F3") + " -> " + now.ToString("F3")
                + ", невязка " + resid.ToString("F4") + " => " + (ok ? "PASS" : "FAIL"));
        }
    }

    // Есть ли выгруженная колонка в пределах ring колонок от (cx, cz), включая саму
    static bool UnloadedNear(VoxelWorld w, ColumnStore st, int cx, int cz, int ring)
    {
        for (int dz = -ring; dz <= ring; dz++)
            for (int dx = -ring; dx <= ring; dx++)
            {
                int qx = cx + dx, qz = cz + dz;
                if (qx < 0 || qz < 0 || qx >= w.ncx || qz >= w.ncz) continue;
                if (!st.IsLoaded(qx, qz)) return true;
            }
        return false;
    }

    // Активных чанков, у которых в пределах кольца есть выгруженная колонка; и макс. cx среди активных
    static int RingViolations(VoxelWorld w, ColumnStore st, int ring, ref int maxActiveCx)
    {
        int viol = 0;
        for (int c = 0; c < w.chunkCount; c++)
        {
            if (!w.chunkActive[c]) continue;
            int cx, cy, cz;
            w.ChunkCoords(c, out cx, out cy, out cz);
            if (cx > maxActiveCx) maxActiveCx = cx;
            if (UnloadedNear(w, st, cx, cz, ring)) viol++;
        }
        return viol;
    }

    // Мир в пустых колонках должен оставаться пустым (в мире нет ничего, что потом перезапишется загрузкой)
    static int DirtyUnloaded(VoxelWorld w, ColumnStore st)
    {
        int bad = 0;
        int v = VoxelWorld.ChunkVolume;
        for (int cz = 0; cz < w.ncz; cz++)
            for (int cx = 0; cx < w.ncx; cx++)
            {
                if (st.IsLoaded(cx, cz)) continue;
                for (int cy = 0; cy < w.ncy; cy++)
                {
                    int b = ((cy * w.ncz + cz) * w.ncx + cx) << VoxelWorld.ChunkShift;
                    for (int i = b; i < b + v; i++)
                        if (w.g[i] != 0 || w.mass[i] != 0f) bad++;
                }
            }
        return bad;
    }

    // Мир 6 колонок по X и 2 по Z при любом размере чанка; выгружена крайняя колонка 5 (оба ряда по Z)
    static void DebrisPolicy(StringBuilder sb, TestFixture fix)
    {
        var e = fix.Make(16, 16, 16);
        fix.Basin(e, 0);
        var p = new FreeParticles(e.w, e.ops, fix.reg, 100) { animateFragments = false };
        try
        {
            bool ok = true;
            foreach (bool restore in new[] { false, true })
            {
                p.returnDebrisToWorld = restore;
                int x = restore ? 9 : 3;
                foreach (byte material in new[] { fix.idStone, fix.idSand, fix.idWater })
                {
                    int src = e.w.Idx(x, 6, 8);
                    e.ops.Create(src, material, 0.75f);
                    ok &= p.Emit(src, Vector3.zero);
                    for (int tick = 0; tick < 180 && p.count > 0; tick++) p.Step(1f / 60);
                    int dest = e.w.Idx(x, 1, 8);
                    ok &= p.count == 0 && e.w.g[dest] == (restore || material == fix.idWater ? material : 0);
                    if (material == fix.idWater) ok &= e.w.mass[dest] == 0.75f;
                    x++;
                }
            }
            ok &= p.discardedDebris == 2 && p.lostCount == 0 && p.landedCount == 4;
            sb.AppendLine("R9 Возврат камня, песка и воды в обоих режимах => " + (ok ? "PASS" : "FAIL"));
        }
        finally { p.Dispose(); }
    }

    static void ShadowGeometry(StringBuilder sb, TestFixture fix)
    {
        int n = VoxelWorld.ChunkSize;
        var w = new VoxelWorld(n*2, n, n);
        var solid = new bool[256];
        solid[fix.idStone] = true;
        var shadow = new ChunkShadow();
        bool Build()
        {
            var rows = ChunkShadow.Begin();
            for (int x = n-5; x < n; x++)
                for (int y = 0; y < 5; y++)
                    if (w.g[w.Idx(x,y,0)] != 0) ChunkShadow.Add(rows,w,solid,x,y,0);
            return shadow.Build(rows);
        }
        for (int x = n-5; x < n; x++)
            for (int y = 0; y < 5; y++) w.g[w.Idx(x,y,0)] = fix.idStone;
        bool ok = Build() && shadow.Quads == 6 && !Build();
        w.g[w.Idx(n-3,2,0)] = 0;
        ok &= Build() && shadow.Quads == 16;
        for (int y = 0; y < 5; y++) w.g[w.Idx(n,y,0)] = fix.idStone;
        ok &= Build() && shadow.Quads == 15;
        // Тот же набор граней при входе чанка в луч без пересборки поверхности.
        ok &= !shadow.BuildChunk(w,solid,0,w.sy);
        w.g[w.Idx(n-3,2,0)] = fix.idStone;
        ok &= shadow.BuildChunk(w,solid,0,w.sy) && shadow.Quads==5 && !Build();
        Array.Clear(w.g,0,w.g.Length);
        ok &= Build() && shadow.Quads == 0;
        sb.AppendLine("R10 Теневая стенка, отверстие, стык чанков, очистка и кэш => " + (ok ? "PASS" : "FAIL"));
    }

    static void WaterParticles(StringBuilder sb, TestFixture fix)
    {
        bool previous = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        try
        {
            SimulationManager.ParallelThreads = 4;
            foreach (bool parallel in new[] { false, true })
            {
                SimulationManager.ParallelEnabled = parallel;
                var e = fix.Make(96, 16, 96);
                fix.Basin(e, 0);
                var p = new FreeParticles(e.w, e.ops, fix.reg, 4096) { animateFragments = false };
                try
                {
                    for (int x = 16; x < 80; x++)
                        for (int z = 16; z < 80; z++)
                        {
                            int i = e.w.Idx(x, 3 + x % 6, z);
                            e.ops.Create(i, fix.idWater, 0.75f);
                            if (!p.Emit(i, Vector3.zero)) throw new InvalidOperationException("R8 Emit");
                        }
                    bool ok = p.InFlightMass() == 3072;
                    for (int t = 0; t < 180 && p.count > 0; t++)
                    {
                        p.Step(1f / 60);
                        ok &= TestFixture.SumMass(e.w) + p.InFlightMass() == 3072;
                    }
                    ok &= p.count == 0 && p.landedCount == 4096 && p.lostCount == 0;
                    sb.AppendLine($"R8 Объём 4096 капель на каждом шаге, parallel={parallel} => " + (ok ? "PASS" : "FAIL"));
                }
                finally { p.Dispose(); }
            }
        }
        finally
        {
            SimulationManager.ParallelEnabled = previous;
            SimulationManager.ParallelThreads = threads;
        }
    }

    static void FlowCoverage(StringBuilder sb, TestFixture fix, int size)
    {
        var e = fix.Make(5 * size, size, size);
        var w = e.w;
        Array.Clear(e.ops.chunkLiquid, 0, w.chunkCount);
        for (int i = 0; i < w.chunkCount; i++) w.chunkActive[i] = true;
        w.BuildFlowSet(e.ops.chunkLiquid);
        bool ok = w.flowSetCount == 0;
        e.ops.chunkLiquid[2] = true;
        w.BuildFlowSet(e.ops.chunkLiquid);
        ok &= w.flowSetCount == 3 && w.flowSet[0] == 1 && w.flowSet[1] == 2 && w.flowSet[2] == 3;
        w.chunkActive[2] = false;
        w.BuildFlowSet(e.ops.chunkLiquid);
        ok &= w.flowSetCount == 1 && w.flowSet[0] == 2;
        sb.AppendLine("R7 Буферы Flow для сухих чанков, соседей и спящей воды => " + (ok ? "PASS" : "FAIL"));
    }

    static void ParticleCrossing(StringBuilder sb, TestFixture fix, int size)
    {
        var e = fix.Make(2 * size, size, size);
        fix.Basin(e, 0);
        int src = e.w.Idx(size - 1, 5, size / 2);
        e.ops.Create(src, fix.idWater, 0.75f);
        double initial = TestFixture.SumMass(e.w);
        var p = new FreeParticles(e.w, e.ops, fix.reg, 100);
        try
        {
            bool balanced = initial == 0.75 && p.Emit(src, new Vector3(12, 0, 0))
                && e.w.g[src] == 0 && p.InFlightMass() == 0.75f;
            for (int t = 0; t < 180 && p.count > 0; t++)
            {
                balanced &= Math.Abs(TestFixture.SumMass(e.w) + p.InFlightMass() - initial) < 1e-5;
                p.Step(1f / 60);
            }
            bool across = false;
            for (int i = 0; i < e.w.Length; i++)
                if (e.w.g[i] == fix.idWater)
                {
                    e.w.Coords(i, out int x, out _, out _);
                    across |= x >= size;
                }
            balanced &= across && p.count == 0 && p.lostCount == 0 && p.landedCount == 1
                && Math.Abs(TestFixture.SumMass(e.w) - initial) < 1e-5;
            sb.AppendLine($"R6 Масса сетки и частицы через границу чанка, посадок {p.landedCount}, потерь {p.lostCount} => " + (balanced ? "PASS" : "FAIL"));
        }
        finally { p.Dispose(); }
    }

    static void CompareModes(StringBuilder sb, TestFixture fix, int size)
    {
        bool previous = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        try
        {
            var a = fix.Make(4 * size, size, 3 * size);
            var b = fix.Make(4 * size, size, 3 * size);
            foreach (var e in new[] { a, b })
            {
                fix.Basin(e, 2);
                for (int z = 4; z < 40; z++)
                    for (int x = 6; x < 42; x++)
                        e.ops.Create(e.w.Idx(x, 10, z), x % 3 == 0 ? fix.idSand : fix.idWater);
            }
            var sa = new ColumnStore(a.w);
            var sbStore = new ColumnStore(b.w);
            for (int t = 0; t < 600; t++)
            {
                if (t == 8) { sa.Unload(3, 1); sbStore.Unload(3, 1); }
                if (t == 16) { sa.Load(3, 1); sbStore.Load(3, 1); }
                SimulationManager.ParallelEnabled = false;
                a.sim.Step();
                SimulationManager.ParallelThreads = t < 16 ? 4 : 16;
                SimulationManager.ParallelEnabled = true;
                b.sim.Step();
                for (int i = 0; i < a.w.g.Length; i++)
                    if (a.w.g[i] != b.w.g[i] || a.w.mass[i] != b.w.mass[i] || a.w.state[i] != b.w.state[i])
                    {
                        sb.AppendLine($"R5 FAIL тик {t + 1}, индекс {i}");
                        return;
                    }
            }
            sb.AppendLine("R5 Последовательно и параллельно с выгрузкой и возвратом колонки => PASS");
        }
        finally
        {
            SimulationManager.ParallelEnabled = previous;
            SimulationManager.ParallelThreads = threads;
        }
    }

    static void RingCheck(TestFixture fix, int ring, out int viol, out int maxCx)
    {
        int cs = VoxelWorld.ChunkSize;
        var e = fix.Make(6 * cs, 32, 2 * cs);
        fix.Basin(e, 2);
        e.sim.borderRing = ring;
        var st = new ColumnStore(e.w);
        st.Unload(5, 0);
        st.Unload(5, 1);
        viol = 0;
        maxCx = -1;
        for (int t = 0; t < 60; t++)
        {
            e.sim.Step();
            viol += RingViolations(e.w, st, ring, ref maxCx);
        }
    }
}
