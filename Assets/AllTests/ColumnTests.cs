using System;
using System.Text;
using UnityEngine;

// Колонки: пул и склад (4d-1). Выгрузка обнуляет колонку и возвращает её побитно, масса не теряется.
public static class ColumnTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        // D1: выгрузка обнуляет колонку, остальной мир не трогает, загрузка возвращает всё побитно
        {
            var e = ColumnsWorld(fix);
            for (int t = 0; t < 100; t++) e.sim.Step();
            var g0 = (byte[])e.w.g.Clone();
            var m0 = (float[])e.w.mass.Clone();
            var st = new ColumnStore(e.w);

            bool un = st.Unload(1, 1);
            int nonzeroInColumn = 0;
            bool othersSame = true;
            int v = VoxelWorld.ChunkVolume;
            for (int c = 0; c < e.w.chunkCount; c++)
            {
                int cx, cy, cz;
                e.w.ChunkCoords(c, out cx, out cy, out cz);
                bool inCol = cx == 1 && cz == 1;
                int b = c << VoxelWorld.ChunkShift;
                for (int i = b; i < b + v; i++)
                {
                    if (inCol) { if (e.w.g[i] != 0 || e.w.mass[i] != 0f) nonzeroInColumn++; }
                    else if (e.w.g[i] != g0[i] || e.w.mass[i] != m0[i]) othersSame = false;
                }
            }
            bool stateUn = !st.IsLoaded(1, 1) && st.StoredCount == 1;
            bool again = st.Unload(1, 1);
            bool ld = st.Load(1, 1);
            bool loadAgain = st.Load(1, 1);
            bool same = SameBytes(e.w.g, g0) && SameFloats(e.w.mass, m0);
            bool ok = un && !again && ld && !loadAgain && stateUn && nonzeroInColumn == 0 && othersSame && same && st.StoredCount == 0;
            sb.AppendLine("D1 Выгрузка/загрузка колонки (1,1): обнулена " + (nonzeroInColumn == 0) + ", остальной мир без изменений " + othersSame
                + ", после загрузки побитно равно " + same + ", повторные вызовы отклонены " + (!again && !loadAgain)
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // D2: масса не теряется в складе, буферы пула используются повторно
        {
            var e = ColumnsWorld(fix);
            for (int t = 0; t < 60; t++) e.sim.Step();
            var g0 = (byte[])e.w.g.Clone();
            var m0 = (float[])e.w.mass.Clone();
            double before = TestFixture.SumMass(e.w);
            var st = new ColumnStore(e.w);

            st.Unload(0, 0);
            st.Unload(1, 1);
            double inWorld = TestFixture.SumMass(e.w);
            double inStore = st.StoredMass();
            bool massOk = Math.Abs(before - (inWorld + inStore)) < 1e-6 && inStore > 0.0;
            int allocTwo = st.allocated;
            int freeAfterUnload = st.PoolFree;

            st.Load(0, 0);
            st.Load(1, 1);
            int freeAfterLoad = st.PoolFree;
            st.Unload(0, 1);
            bool reuse = st.allocated == 2 && st.PoolFree == 1;
            st.Load(0, 1);

            bool same = SameBytes(e.w.g, g0) && SameFloats(e.w.mass, m0);
            bool ok = massOk && allocTwo == 2 && freeAfterUnload == 0 && freeAfterLoad == 2 && reuse && same;
            sb.AppendLine("D2 Масса: в мире " + inWorld.ToString("F3") + " + в складе " + inStore.ToString("F3") + " = " + before.ToString("F3")
                + ", буферов создано " + st.allocated + " (ожидается 2), свободных в пуле после загрузки " + freeAfterLoad
                + " (2), повторное использование " + reuse + ", мир после всех циклов побитно равен " + same
                + " => " + (ok ? "PASS" : "FAIL"));
        }

        // D3: выгрузка и сразу загрузка колонки между тиками не меняет ход симуляции
        {
            var a = ColumnsWorld(fix);
            var b = ColumnsWorld(fix);
            var st = new ColumnStore(b.w);
            for (int t = 0; t < 200; t++)
            {
                if (t == 100) { st.Unload(1, 1); st.Load(1, 1); }
                a.sim.Step();
                b.sim.Step();
            }
            int dg = 0, dm = 0;
            for (int i = 0; i < a.w.Length; i++)
            {
                if (a.w.g[i] != b.w.g[i]) dg++;
                if (Mathf.Abs(a.w.mass[i] - b.w.mass[i]) > 1e-6f) dm++;
            }
            sb.AppendLine("D3 Выгрузка + загрузка на тике 100 из 200: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));
        }
    }

    static TestFixture.Env ColumnsWorld(TestFixture fix)
    {
        var e = fix.Make(64, 64, 64);
        fix.Basin(e, 3);
        for (int y = 8; y < 14; y++)
            for (int z = 30; z < 36; z++)
                for (int x = 30; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idSand);
        for (int y = 20; y < 26; y++)
            for (int z = 40; z < 46; z++)
                for (int x = 20; x < 26; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);
        return e;
    }

    static bool SameBytes(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static bool SameFloats(float[] a, float[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }
}
