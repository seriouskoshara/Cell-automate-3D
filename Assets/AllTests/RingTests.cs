using System;
using System.Text;
using UnityEngine;

// Колонки: буферное кольцо и стриминг (4d-2). Активный чанк не подходит к выгруженной колонке.
public static class RingTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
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