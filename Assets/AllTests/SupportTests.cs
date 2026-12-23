using System;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class BodyManager
{
    internal static void TestLargeFall(TestFixture fix, StringBuilder report)
    {
        if (!Application.isPlaying) return;
        var scene = SceneManager.CreateScene("Large fall " + Guid.NewGuid(),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        try
        {
            var physics = scene.GetPhysicsScene();
            var host = new GameObject("Fall fixture");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host, scene);
            var bm = host.AddComponent<BodyManager>();
            bm.wc = host.AddComponent<WorldController>();
            bm.wc.voxelSize = 0.25f;
            var e = fix.Make(128, 64, 112);
            bm.w = e.w;
            bm.ops = e.ops;
            bm.reg = fix.reg;
            bm.RefreshCollidable();
            bm.haloGo = new GameObject("Test terrain");
            SceneManager.MoveGameObjectToScene(bm.haloGo, scene);
            bm.haloGo.AddComponent<Rigidbody>().isKinematic = true;
            var cells = new System.Collections.Generic.List<int>();
            for (int z = 0; z < e.w.sz; z++)
                for (int x = 0; x < e.w.sx; x++) e.ops.Create(e.w.Idx(x,0,z), fix.idStone);
            for (int y = 24; y < 26; y++)
                for (int z = 48; z < 64; z++)
                    for (int x = 24; x < 104; x++)
                    {
                        int i = e.w.Idx(x,y,z);
                        e.ops.Create(i, fix.idStone);
                        cells.Add(i);
                    }
            if (!bm.Detach(cells)) throw new InvalidOperationException("Detach plate");
            var plate = bm.bodies[0];
            SceneManager.MoveGameObjectToScene(plate.go, scene);
            var columns = new ColumnStore(e.w);
            float min = float.MaxValue;
            for (int tick = 0; tick < 150; tick++)
            {
                bm.BuildHalo(columns);
                physics.Simulate(0.02f);
                min = Mathf.Min(min, plate.rb.position.y);
                if (min < bm.killBelowY) break;
            }
            float height = plate.rb.position.y;
            bool ok = min > 0.4f && Mathf.Abs(height - .5f) < .05f && plate.rb.linearVelocity.magnitude < .1f;
            report.AppendLine($"S15 Падение плиты 80×2×16, min Y={min:F3}, Y={height:F3}, боксов {bm.haloUsed} => " + (ok ? "PASS" : "FAIL"));

            int floorBoxes = bm.haloUsed;
            for (int z = 0; z < e.w.ncz; z++)
                for (int x = 0; x < e.w.ncx; x++) columns.Unload(x, z);
            for (int tick = 0; tick < 40; tick++)
            {
                bm.BuildHalo(columns);
                physics.Simulate(.02f);
            }
            bool stored = floorBoxes > 0 && bm.haloUsed == floorBoxes && Mathf.Abs(plate.rb.position.y - .5f) < .05f;
            report.AppendLine("S16 Опора на выгруженных колонках => " + (stored ? "PASS" : "FAIL"));
            columns.LoadAll();
            plate.rb.Sleep();
            for (int z = 0; z < e.w.sz; z++)
                for (int x = 0; x < e.w.sx; x++) e.ops.Clear(e.w.Idx(x,0,z));
            for (int tick = 0; tick < 30; tick++)
            {
                bm.BuildHalo(columns);
                physics.Simulate(.02f);
            }
            bool dropped = bm.haloUsed == 0 && plate.rb.position.y < 0;
            report.AppendLine("S17 Удаление пола будит плиту и убирает коллайдеры => " + (dropped ? "PASS" : "FAIL"));
        }
        finally { SceneManager.UnloadSceneAsync(scene); }
    }

    // Изолированный стенд без регистрации менеджера в игровой сцене.
    internal static void TestSupports(TestFixture fix, StringBuilder report)
    {
        var host = new GameObject("Support test");
        host.SetActive(false);
        try
        {
            var probe = host.AddComponent<BodyManager>();
            var e = fix.Make(64, 32, 64);
            probe.w = e.w;
            probe.isSol = new bool[256];
            probe.isSol[fix.idStone] = true;
            probe.supVis = new CellPages<int>(e.w.chunkCount);
            int Detached(int x, int y, int z)
            {
                probe.supBase += probe.supRes.Count + 1;
                probe.supRes.Clear();
                probe.supGroups.Clear();
                probe.CheckComponent(x, y, z, e.w.Idx(x,y,z), 0);
                return probe.supGroups.Count == 0 ? 0 : probe.supGroups[0].cells.Count;
            }
            for (int y = 0; y < 5; y++) e.ops.Create(e.w.Idx(8,y,8), fix.idStone);
            for (int x = 8; x <= 32; x++) e.ops.Create(e.w.Idx(x,5,8), fix.idStone);
            bool bridge = Detached(32,5,8) == 0;
            e.ops.Clear(e.w.Idx(15,5,8));
            bridge &= Detached(16,5,8) == 17 && Detached(14,5,8) == 0;
            report.AppendLine("S10 Разрыв моста на границе чанков, связность обеих частей => " + (bridge ? "PASS" : "FAIL"));
            for (int x = 0; x < 4; x++) e.ops.Create(e.w.Idx(x,9,0), fix.idStone);
            report.AppendLine("S11 Обломок из четырёх клеток => " + (Detached(0,9,0) == 4 ? "PASS" : "FAIL"));
            for (int y = 16; y < 32; y++)
                for (int z = 0; z < 64; z++)
                    for (int x = 0; x < 64; x++) e.ops.Create(e.w.Idx(x,y,z), fix.idStone);
            report.AppendLine("S12 Без якоря, 65536 клеток => " + (Detached(0,16,0) == 65536 ? "PASS" : "FAIL"));
        }
        finally { UnityEngine.Object.Destroy(host); }
    }

    internal static void TestDebris(TestFixture fix, StringBuilder report)
    {
        var savedRandom = UnityEngine.Random.state;
        bool previous = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        try
        {
            var a = fix.Make(96, 16, 96);
            var b = fix.Make(96, 16, 96);
            foreach (var e in new[] { a, b })
            {
                SimulationManager.ParallelEnabled = e == b;
                SimulationManager.ParallelThreads = 4;
                fix.Basin(e, 0);
                var particles = new FreeParticles(e.w, e.ops, fix.reg, 5000);
                try
                {
                    for (int z = 16; z < 80; z++)
                        for (int x = 16; x < 80; x++)
                        {
                            int i = e.w.Idx(x, 3 + x % 6, z);
                            e.ops.Create(i, fix.idSand);
                            if (!particles.Emit(i, Vector3.zero)) throw new InvalidOperationException("Emit");
                        }
                    double initial = TestFixture.SumMass(e.w) + particles.InFlightMass();
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    for (int t = 0; t < 180 && particles.count > 0; t++) particles.Step(1f / 60);
                    timer.Stop();
                    report.AppendLine($"4096 частиц, parallel={e == b}, {timer.Elapsed.TotalMilliseconds:F2} мс, посадок {particles.landedCount}, потерь {particles.lostCount}");
                    if (particles.landedCount != 4096 || particles.lostCount != 0 || TestFixture.SumMass(e.w) != initial)
                        throw new InvalidOperationException("Баланс обломков");
                }
                finally { particles.Dispose(); }
            }
            for (int i = 0; i < a.w.Length; i++)
                if (a.w.g[i] != b.w.g[i] || a.w.mass[i] != b.w.mass[i] || a.w.state[i] != b.w.state[i])
                    throw new InvalidOperationException("Посадка обломков " + i);
            report.AppendLine("S13 Массовая посадка в двух режимах => PASS");
            foreach (bool parallel in new[] { false, true })
            {
                SimulationManager.ParallelEnabled = parallel;
                var e = fix.Make(64, 48, 64);
                var p = new FreeParticles(e.w, e.ops, fix.reg, 5000) { animateFragments = false };
                try
                {
                    for (int y = 16; y < 32; y++)
                        for (int z = 24; z < 40; z++)
                            for (int x = 24; x < 40; x++)
                                e.ops.Create(e.w.Idx(x,y,z), fix.idWater, 0.75f);
                    UnityEngine.Random.InitState(fix.seed);
                    double initial = TestFixture.SumMass(e.w);
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    int made = p.Explode(32,24,32,16,8,1,Vector3.zero);
                    timer.Stop();
                    report.AppendLine($"Взрыв, parallel={parallel}, {timer.Elapsed.TotalMilliseconds:F2} мс, частиц {made}");
                    if (initial != 3072 || made != 4096 || p.count != made || p.InFlightMass() != initial ||
                        TestFixture.SumMass(e.w) != 0)
                        throw new InvalidOperationException("Баланс взрыва");
                    p.Clear();
                    int ground = e.w.Idx(20,0,20);
                    e.ops.Create(ground, fix.idStone);
                    int source = e.w.Idx(20,8,20);
                    e.ops.Create(source, fix.idStone);
                    if (!p.Emit(source, Vector3.zero)) throw new InvalidOperationException("Камень");
                    for (int t = 0; t < 180 && p.count > 0; t++) p.Step(1f / 60);
                    if (p.count != 0 || p.lostCount != 0 || e.w.g[e.w.Idx(20,1,20)] != fix.idStone)
                        throw new InvalidOperationException("Посадка камня на опору");
                }
                finally { p.Dispose(); }
            }
            report.AppendLine("S14 Взрыв 4096 клеток и посадка камня на опору => PASS");
        }
        finally
        {
            UnityEngine.Random.state = savedRandom;
            SimulationManager.ParallelEnabled = previous;
            SimulationManager.ParallelThreads = threads;
        }
    }
}
