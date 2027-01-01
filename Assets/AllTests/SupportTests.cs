using System;
using System.Collections.Generic;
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
            var cells = new List<int>();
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
            int overhead=e.w.Idx(44,12,53);
            e.ops.Create(overhead,fix.idSand);
            bm.BuildHalo(columns);
            bool powder=bm.haloUsed==floorBoxes;
            plate.rb.Sleep();
            bm.sandCollides=true;
            bm.BuildHalo(columns);
            bool distant=bm.haloUsed==floorBoxes+1 && plate.rb.IsSleeping();
            bm.sandCollides=false;
            bm.BuildHalo(columns);
            report.AppendLine("S16b Песок над плитой, смена коллизий без пробуждения плиты => "+
                (powder && distant && bm.haloUsed==floorBoxes ? "PASS" : "FAIL"));
            e.ops.Clear(overhead);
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

            for (int z=0;z<16;z+=2)
                for (int x=0;x<16;x+=2) e.ops.Create(e.w.Idx(x,1,z),fix.idStone);
            // Точный порядок важен для повторного использования коллайдеров.
            var random=new System.Random(777);
            var filled=new bool[VoxelWorld.ChunkVolume];
            var rows=new ushort[VoxelWorld.ChunkSize*VoxelWorld.ChunkSize];
            bool same=true;
            bool[] used=null;
            int[] reference=null;
            for(int density=0; density<=16 && same; density++)
            {
                Array.Clear(rows,0,rows.Length);
                for(int j=0;j<filled.Length;j++)
                {
                    filled[j]=random.Next(16)<density;
                    if(filled[j])rows[j>>VoxelWorld.ChunkBits]|=(ushort)(1<<(j&VoxelWorld.ChunkMask));
                }
                int n=VoxelWorld.ChunkSize;
                int count=Greedy(filled,n,n,n,ref used,ref reference);
                same=bm.TerrainBoxes(rows)==count;
                for(int j=0;j<count*6 && same;j++)same=reference[j]==bm.boxBuf[j];
            }
            report.AppendLine("S17a Разбиение чанка совпадает с обычным при 17 плотностях => "+(same?"PASS":"FAIL"));

            var chunk=new TerrainChunk();
            ulong corner=TerrainMask(0,0,0,3,3,3);
            bm.UpdateTerrain(0,chunk,.25f,columns,false,corner);
            bool filtered=chunk.boxes.Count==4;
            var neighbor=filtered ? chunk.boxes[1].box : null;
            e.ops.Clear(e.w.Idx(0,1,0));
            bm.UpdateTerrain(0,chunk,.25f,columns,false,corner);
            filtered &= chunk.boxes.Count==3 && chunk.boxes[0].box==neighbor;
            bm.UpdateTerrain(0,chunk,.25f,columns,false,TerrainMask(12,0,12,15,3,15));
            filtered &= chunk.boxes.Count==4 && chunk.boxes.TrueForAll(b=>b.box.center.x>=3 && b.box.center.z>=3);
            report.AppendLine("S17b Коллайдеры плотного чанка при выгорании и смещении тела => "+(filtered ? "PASS" : "FAIL"));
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
                probe.CheckComponent(e.w.Idx(x,y,z), y, 0);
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
            probe.TestCrumble(fix, e, report);
            probe.TestSharedCrown(fix, report);
        }
        finally { UnityEngine.Object.Destroy(host); }
    }

    // Используем плиту S12. Повторные запросы идут в тот же угол, который
    // рассыпается последним. Очередь событий живой сцены оставляем нетронутой.
    void TestCrumble(TestFixture fix, TestFixture.Env e, StringBuilder report)
    {
        var savedRandom = UnityEngine.Random.state;
        bool enabledBefore = SupportEvents.Enabled;
        try
        {
            SupportEvents.Enabled = supportFromEvents = false;
            wc = gameObject.AddComponent<WorldController>();
            reg = fix.reg;
            ops = e.ops;
            maxCutCells = 0; // В этом тесте даже маленькие куски идут в очередь осыпания.
            supportMargin = 0;
            supVis = null;
            crumblePerFrame = 800;
            fpRef = new FreeParticles(w, ops, reg, crumblePerFrame);
            void Check(int y)
            {
                supReqs.Add(new SupReq { cx = 0, cy = y, cz = 0 });
                ProcessSupport();
            }
            Check(16);
            bool ok = crumbleQ.Count == 65536 && !CanShift(wc);
            Check(16);
            int emitted = fpRef.count;
            supCounter = int.MaxValue;
            Check(16); // пул полон, метки должны пережить смену счётчика обхода
            ok &= emitted == 800 && fpRef.count == emitted && crumbleQ.Count == 65536 - emitted;
            int extra = w.Idx(0,15,0);
            ops.Create(extra, fix.idStone);
            Check(15); // новая клетка примыкает к уже обрушающейся плите
            ok &= supCrumbled == 65537 && crumbleQ.Count == 65537 - emitted;
            ops.Clear(extra);
            for (int tick = 0; tick < 82 && crumbleQ.Count > 0; tick++)
            {
                fpRef.Clear();
                Check(16);
                emitted += fpRef.count;
            }
            ok &= emitted == 65536 && supCrumbled == 65537 && CanShift(wc);
            ops.Create(extra, fix.idStone);
            Check(15);
            ok &= crumbleQ.Count == 1;
            ClearCrumble();
            Check(15);
            ok &= crumbleQ.Count == 1 && supCrumbled == 65539;
            ClearCrumble();
            report.AppendLine($"S18 Повторный обвал, полный пул и сброс очереди, частиц {emitted} => " + (ok ? "PASS" : "FAIL"));
        }
        finally
        {
            fpRef?.Dispose();
            UnityEngine.Random.state = savedRandom;
            SupportEvents.Enabled = enabledBefore;
        }
    }

    void TestSharedCrown(TestFixture fix, StringBuilder report)
    {
        var e = fix.Make(32,16,32);
        w = e.w;
        ops = e.ops;
        w.SetWindow(1,1);
        int wood = Array.FindIndex(reg.woody, v => v);
        int leaf = Array.IndexOf(reg.anchors, PlantAnchor.Wood);
        if (wood < 1 || leaf < 1) throw new InvalidOperationException("Материалы дерева");
        int Cell(int x) => w.Idx(x,8,24);
        for (int x = 30; x <= 34; x++)
            ops.Create(Cell(x), (byte)(x == 30 || x == 34 ? wood : leaf));
        // На стыке кольца индекс правого корня меньше. Спорный лист уходит ему.
        var right = new Body();
        AttachCrown(right, new List<int> { Cell(34) });
        bool ok = right.crown?.Count == 2 && w.g[Cell(31)] == leaf &&
                  w.g[Cell(32)] == 0 && w.g[Cell(33)] == 0 &&
                  right.crown[1].anchor == new Vector3Int(34,8,24);
        ops.Clear(Cell(34));
        var left = new Body();
        AttachCrown(left, new List<int> { Cell(30) });
        ok &= left.crown?.Count == 1 && w.g[Cell(31)] == 0;
        report.AppendLine("S19 Разделение общей кроны на стыке кольца и повторный срез => " + (ok ? "PASS" : "FAIL"));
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
