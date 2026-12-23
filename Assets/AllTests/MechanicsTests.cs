using System;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class BodyManager
{
    public static void TestMechanics(TestFixture fix, StringBuilder report)
    {
        TestCloth(report);
        TestStoredReactions(report);
        if (!Application.isPlaying)
        {
            report.AppendLine("Петля PhysX проверяется в Play Mode");
            return;
        }

        var scene = SceneManager.CreateScene("Hinge test " + Guid.NewGuid(),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        try
        {
            var physics = scene.GetPhysicsScene();
            var host = new GameObject("Hinge fixture");
            host.SetActive(false);
            SceneManager.MoveGameObjectToScene(host, scene);
            var probe = host.AddComponent<BodyManager>();
            probe.wc = host.AddComponent<WorldController>();
            probe.wc.voxelSize = .25f;
            var e = fix.Make(32, 32, 32);
            probe.w = e.w; probe.ops = e.ops; probe.reg = fix.reg;
            probe.RefreshCollidable();
            probe.TestBodyCurrent(fix,scene,physics,report);
            var anchor = new Vector3Int(8, 8, 8);
            int cell = e.w.Idx(anchor.x, anchor.y, anchor.z);
            e.ops.Create(cell, fix.idStone);
            Vector3 pivot = ((Vector3)anchor + new Vector3(1f, .5f, .5f)) * .25f;
            var vox = new byte[4 * 8];
            for (int i = 0; i < vox.Length; i++) vox[i] = fix.idStone;
            var body = probe.CreateBody(vox, new float[vox.Length], 4, 8, 1,
                pivot + new Vector3(.5f, 1f, 0f), Quaternion.identity, Vector3.zero, Vector3.zero);
            SceneManager.MoveGameObjectToScene(body.go, scene);
            body.rb.useGravity = false;
            bool attached = probe.TryAttachHinge(body.go, anchor, pivot, Vector3.up, 0f, 80f);
            if (!attached) throw new InvalidOperationException("Не создана петля");
            probe.ToggleHinge(body.go);
            for (int i = 0; i < 250; i++) physics.Simulate(.02f);
            float opened = Quaternion.Angle(Quaternion.identity, body.rb.rotation);
            float drift = Vector3.Distance(body.rb.position + body.rb.rotation * body.hinge.joint.anchor, pivot);
            probe.ToggleHinge(body.go);
            for (int i = 0; i < 250; i++) physics.Simulate(.02f);
            float closed = Quaternion.Angle(Quaternion.identity, body.rb.rotation);
            report.AppendLine($"Петля PhysX: открытие {opened:F1}°, закрытие {closed:F1}°, смещение {drift:F4} м => " +
                (opened > 70f && opened < 90f && closed < 5f && drift < .02f ? "PASS" : "FAIL"));

            for (int y = 0; y < 8; y++) body.vox[y * 4 + 2] = 0;
            probe.Reshape(body);
            Body hinged = null;
            int hingeCount = 0;
            foreach (var piece in probe.bodies)
            {
                SceneManager.MoveGameObjectToScene(piece.go, scene);
                if (piece.hinge == null) continue;
                hinged = piece;
                hingeCount++;
            }
            report.AppendLine("Петля остаётся на фрагменте с креплением => " + (hingeCount == 1 ? "PASS" : "FAIL"));
            if (hinged == null) throw new InvalidOperationException("Потеряна петля");
            e.w.chunkLoaded[e.w.ChunkOf(cell)] = false;
            probe.CheckHinges();
            bool retained = hinged.hinge != null;
            e.w.chunkLoaded[e.w.ChunkOf(cell)] = true;
            e.ops.Clear(cell);
            probe.CheckHinges();
            report.AppendLine("Петля: выгрузка и потеря косяка => " +
                (retained && hinged.hinge == null ? "PASS" : "FAIL"));

            e.ops.Create(cell, fix.idStone);
            Vector3 p = ((Vector3)anchor + Vector3.one * .5f) * .25f;
            Vector3 projected = probe.CollideCloth(p, p);
            var q = Vector3Int.FloorToInt(projected / .25f);
            report.AppendLine("Ткань: выход из твёрдой клетки => " +
                (!probe.ClothSolid(null, q.x, q.y, q.z) ? "PASS" : "FAIL"));
            Vector3 center = (Vector3)anchor + Vector3.one * .5f;
            Vector3 swept = probe.ProjectClothGrid(center + 2 * Vector3.right, center - 2 * Vector3.right, null);
            report.AppendLine("Ткань: быстрый узел задержан перед стеной => " +
                (swept.x < anchor.x && swept.x > anchor.x - .1f ? "PASS" : "FAIL"));
            probe.TestFurnitureModels(fix, scene, report);
        }
        finally { SceneManager.UnloadSceneAsync(scene); }
    }

    void TestBodyCurrent(TestFixture fix, Scene scene, PhysicsScene physics, StringBuilder report)
    {
        float vs = wc.voxelSize;
        Vector3 p = new Vector3(20.5f, 20.5f, 20.5f) * vs;
        var body = CreateBody(new byte[] { fix.idStone }, new float[1], 1,1,1, p,
            Quaternion.identity, Vector3.zero, Vector3.zero);
        SceneManager.MoveGameObjectToScene(body.go, scene);
        body.rb.useGravity = false;
        int cell = w.Idx(20,20,20);
        ops.Create(cell,fix.idWater);
        w.current.Record(w.Idx(19,20,20),cell,.5f);
        fluid[cell] = SampleLiquid(cell,20,20,20);
        ApplyWaterForces();
        physics.Simulate(.02f);
        report.AppendLine("Течение: горизонтальная сила на свободное тело PhysX => " +
            (body.rb.linearVelocity.x > 0 && Mathf.Abs(body.rb.linearVelocity.z) < 1e-5f ? "PASS" : "FAIL"));
        fluid.Clear();
        w.current.Clear();
        ops.Clear(cell);
        bodies.Remove(body);
        Destroy(body.go);
    }

    void TestFurnitureModels(TestFixture fix, Scene scene, StringBuilder report)
    {
        var model = ScriptableObject.CreateInstance<BlockModel>();
        var library = MaterialRegistry.Prepare(null);
        wc.library = library;
        try
        {
            model.furnitureKind = BlockModel.FurnitureKind.Door;
            model.door.pivot = new Vector3(0, 2, .5f);
            model.door.openAngle = 75f;
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 3; x++)
                    model.blocks.Add(new BlockModel.Block { min = new Vector3(x,y,0), divisions = 1, materialId = fix.idStone });
            var anchor = new Vector3Int(16, 4, 16);
            CreateSolidCell(anchor);
            int before = bodies.Count;
            bool placed = TryPlaceDoor(model, anchor, Vector3Int.right);
            bool doorOk = placed && bodies.Count == before + 1 && bodies[bodies.Count - 1].hinge != null;
            if (placed) SceneManager.MoveGameObjectToScene(bodies[bodies.Count - 1].go, scene);
            report.AppendLine("Модель двери: штамп и петля => " + (doorOk ? "PASS" : "FAIL"));

            model.furnitureKind = BlockModel.FurnitureKind.Cloth;
            model.cloth.materialId = 20;
            model.cloth.width = 2; model.cloth.height = 3;
            model.cloth.columns = 3; model.cloth.rows = 4;
            for (int x = 7; x <= 9; x++) CreateSolidCell(new Vector3Int(x, 10, 8));
            bool hung = TryHangClothModel(model, new Vector3Int(8,10,8), Vector3Int.forward);
            bool clothOk = hung && clothSheets.Count > 0;
            if (hung)
            {
                var sheet = clothSheets[clothSheets.Count - 1];
                SceneManager.MoveGameObjectToScene(sheet.go, scene);
                int intact = sheet.mesh.triangles.Length;
                var sim = sheet.simulation;
                var f = sheet.fabric;
                float size = f.size;
                float volume = 0;
                for (int i = 0; i < sim.Count; i++) volume += NodeVolume(sheet,i);
                bool geometry = Mathf.Abs(volume - 6*f.thickness) < 1e-5f &&
                    Mathf.Abs(sheet.mesh.bounds.size.z - f.thickness*wc.voxelSize) < 1e-5f;
                f.size = 1;
                UpdateClothSurface(sheet);
                geometry &= sheet.mesh.triangles.Length < intact && sheet.material.shader == Resources.Load<Shader>("VoxelLiquid");
                f.size = size;
                UpdateClothSurface(sheet);
                report.AppendLine("Ткань: размер элемента, толщина, объём и общий шейдер => " + (geometry ? "PASS" : "FAIL"));
                clothOk &= sim.Width == 3 && sim.Height == 4 && sim.IsPinned(0) && sim.IsPinned(1) && sim.IsPinned(2);
                ops.Clear(w.Idx(8,10,8));
                StepCloth(.02f);
                clothOk &= sim.IsPinned(0) && !sim.IsPinned(1) && sim.IsPinned(2);
                var curtain = Resources.Load<BlockModel>("Штора");
                bool asset = curtain && curtain.furnitureKind == BlockModel.FurnitureKind.Cloth &&
                    curtain.library && curtain.library.materials[curtain.cloth.materialId].kind == MatKind.Cloth;
                report.AppendLine("Штора и хлопок в библиотеке => " + (asset ? "PASS" : "FAIL"));
                int wet = w.Idx(8, 9, 9);
                var mix = LiquidMix.Pure(6, .5f);
                mix.Add(7, .25f);
                w.SetMixture(wet, mix);
                Soak(sheet, 4, wet, .25f);
                UpdateClothSurface(sheet);
                bool soaked = sheet.condition.GetPixel(1,1).r > 0 && sheet.condition.GetPixel(0,0).r == 0 &&
                    sim.Load(4) > 0 && w.Mixture(wet).Amount(7) == .25f &&
                    Mathf.Abs(w.mass[wet] + sheet.water[4].Total - .75f) < 1e-5f;
                var start = sim.Position(4) / wc.voxelSize - Vector3.forward;
                TraceCloth(start, Vector3.forward * 2, 1);
                bool resisted = !sim.Torn(4);
                TraceCloth(start, Vector3.forward * 2, 20);
                report.AppendLine("Хлопок: порог пробития снарядом => " + (resisted && sim.Torn(4) ? "PASS" : "FAIL"));
                ReleaseWater(sheet, 4, new Vector3Int(8,9,9));
                report.AppendLine("Хлопок: смесь и возврат воды при разрыве => " +
                    (soaked && sim.Torn(4) && sheet.water[4].Count == 0 && Mathf.Abs(w.mass[wet] - .75f) < 1e-5f ? "PASS" : "FAIL"));
                ops.Clear(wet);
                int heatSource = w.Idx(8,8,10);
                ops.Create(heatSource, 10);
                sheet.water[7] = LiquidMix.Pure(6, .015625f);
                for (int tick = 0; tick < 10 && w.g[heatSource] == 10; tick++)
                    InteractCloth(sheet, 1f/30);
                int steamCell = w.Idx(8,8,9);
                bool dried = w.g[heatSource] == 0 && w.g[steamCell] == 12 && w.mass[steamCell] == .015625f &&
                    sheet.water[7].Count == 0 && sim.Load(7) == 0 && !sim.Torn(7);
                report.AppendLine("Хлопок: испарение из узла без разрыва => " + (dried ? "PASS" : "FAIL"));
                ops.Clear(steamCell);
                ops.Create(w.Idx(8, 8, 9), 10);
                InteractCloth(sheet, .5f);
                report.AppendLine("Хлопок: огонь по карточке => " + (sim.Torn(7) ? "PASS" : "FAIL"));
                BlastCloth(sim.Position(0) / wc.voxelSize, 1, 50);
                StepCloth(.02f);
                report.AppendLine("Хлопок: взрыв и отверстия => " +
                    (sim.Torn(0) && sheet.mesh.triangles.Length < intact ? "PASS" : "FAIL"));
            }
            report.AppendLine("Модель ткани: размеры и потеря крепления => " + (clothOk ? "PASS" : "FAIL"));

            void CreateSolidCell(Vector3Int p) => ops.Create(w.Idx(p.x, p.y, p.z), fix.idStone);
        }
        finally
        {
            ClearCloth();
            ClearBodies();
            Destroy(model);
            Destroy(library);
        }
    }

    static void TestStoredReactions(StringBuilder report)
    {
        var lib = MaterialRegistry.Prepare(null);
        try
        {
            var registry = new MaterialRegistry();
            var fire = lib.rules.Find(r => r.materialX == "Fire" && r.materialY == "Water");
            fire.sets[0].weight = 100;
            var grid = new VoxelWorld(5,5,5);
            var cells = new CellOperations(grid);
            StoredReaction Build()
            {
                registry.Build(lib, 30f);
                cells.SetKinds(registry.kind);
                return new StoredReaction(grid, cells, registry, 123);
            }
            int origin = grid.Idx(2,2,2), neighbor = grid.Idx(2,2,3);
            byte state = 0;
            var held = LiquidMix.Pure(6,.015625f);
            held.Add(7,.01f);
            var engine = Build();
            cells.Create(neighbor,10);
            var status = engine.Apply(origin, neighbor, 10, 6, false, ref held, ref state, 1, 0);
            bool steam = status == StoredReaction.Outcome.Changed && grid.g[neighbor] == 0 &&
                grid.g[origin] == 12 && grid.mass[origin] == .015625f && held.Amount(7) == .01f &&
                held.Amount(6) == 0 && cells.destroyedMass == 0 && cells.createdMass == 0;
            report.AppendLine("Влага в предмете: Fire + Water, масса пара и остаток масла => " + (steam ? "PASS" : "FAIL"));

            held = LiquidMix.Pure(6,.02f);
            cells.Create(neighbor,10);
            for (int d = 0; d < 6; d++)
            {
                int j = grid.Idx(2+DX[d], 2+DY[d], 2+DZ[d]);
                if (j != neighbor) cells.Create(j,1);
            }
            engine.Apply(origin, neighbor, 10, 6, false, ref held, ref state, 1, 1);
            bool blocked = grid.g[neighbor] == 10 && held.Amount(6) == .02f && grid.g[origin] == 12;
            report.AppendLine("Влага в предмете: нет места для пара, обе стороны сохранены => " + (blocked ? "PASS" : "FAIL"));

            cells.Clear(origin);
            fire.enabled = false;
            engine = Build();
            engine.Apply(origin, neighbor, 10, 6, false, ref held, ref state, 1, 2);
            bool off = grid.g[neighbor] == 10 && held.Amount(6) == .02f && grid.g[origin] == 0;
            report.AppendLine("Влага в предмете: отключённая карточка => " + (off ? "PASS" : "FAIL"));

            var rule = new CellRules.Rule { materialX = "Water", trigger = CellRules.RuleTrigger.Tick };
            rule.sets.Add(new CellRules.ResultSet());
            rule.sets[0].results.Add(new CellRules.RuleResult { material = "Steam" });
            lib.rules.Add(rule);
            engine = Build();
            engine.Apply(origin, -1, 0, 6, false, ref held, ref state, 1, 3);
            report.AppendLine("Влага в предмете: высыхание по карточке тика => " +
                (held.Count == 0 && grid.g[origin] == 12 && grid.mass[origin] == .02f ? "PASS" : "FAIL"));
            rule.materialX = "Хлопок";
            rule.condX.minMass = .01f;
            rule.sets[0].results[0] = new CellRules.RuleResult
            {
                material = "Steam", target = CellRules.ResultTarget.FreeNeighbor,
                direction = CellRules.Direction.Up, mass = CellRules.MassMode.Move, amount = .005f
            };
            engine = Build();
            int above = grid.Idx(2,3,2);
            cells.Clear(above);
            held = LiquidMix.Pure(6,.02f);
            engine.Apply(origin,-1,0,20,true,ref held,ref state,1,4);
            bool partial = grid.g[above] == 12 && grid.mass[above] == .005f &&
                Math.Abs(held.Amount(6) - .015f) < 1e-6f;
            report.AppendLine("Хлопок: частичный перенос влаги вверх по таймеру => " + (partial ? "PASS" : "FAIL"));
        }
        finally { if (Application.isPlaying) Destroy(lib); else DestroyImmediate(lib); }
    }

    static void TestCloth(StringBuilder report)
    {
        float Drift(float response)
        {
            var sim = new ClothSimulation(3,3,1,Vector3.zero,Vector3.right,Vector3.down);
            sim.Configure(new MatDef { kind = MatKind.Cloth, currentResponse = response });
            for (int i = 0; i < sim.Count; i++)
                sim.SetFluid(i,1,1,1,4,Vector3.forward * 3);
            sim.Step(.02f,Vector3.zero,3);
            return sim.Position(7).z - sim.Position(1).z;
        }
        report.AppendLine("Течение: отклик ткани и нулевой коэффициент => " +
            (Drift(1) > 0 && Drift(0) == 0 ? "PASS" : "FAIL"));
        var cloth = new ClothSimulation(6, 5, .25f, new Vector3(0, 2, 0), Vector3.right, Vector3.down);
        var dry = new ClothSimulation(3, 3, 1f, Vector3.zero, Vector3.right, Vector3.down);
        var wet = new ClothSimulation(3, 3, 1f, Vector3.zero, Vector3.right, Vector3.down);
        for (int i = 0; i < dry.Count; i++)
        {
            dry.SetPinned(i, false); wet.SetPinned(i, false); wet.SetLoad(i, 2f);
        }
        dry.Step(.1f, Vector3.zero, 2, wind: Vector3.forward);
        wet.Step(.1f, Vector3.zero, 2, wind: Vector3.forward);
        report.AppendLine("Ткань: мокрая слабее отклоняется ветром => " +
            (wet.Position(4).z > 0 && wet.Position(4).z < dry.Position(4).z ? "PASS" : "FAIL"));
        for (int i = 0; i < dry.Count; i++)
        {
            dry.SetFluid(i, 1, 2, 1, 4);
            wet.SetFluid(i, 1, 2, .5f, 4);
        }
        dry.Step(.02f, Vector3.down * 10, 2);
        wet.Step(.02f, Vector3.down * 10, 2);
        report.AppendLine("Ткань: сухая всплывает, насыщенная погружается => " +
            (dry.Position(4).y > -1 && wet.Position(4).y < -1 ? "PASS" : "FAIL"));
        dry.Separate(4, wet, 4, .1f);
        report.AppendLine("Ткань: разделение двух полотен => " +
            (Vector3.Distance(dry.Position(4), wet.Position(4)) >= .0999f ? "PASS" : "FAIL"));
        dry.Configure(new MatDef { kind = MatKind.Cloth, clothStretch = .1f });
        dry.Impulse(4, Vector3.forward * 2);
        dry.Step(.02f, Vector3.zero, 2);
        report.AppendLine("Ткань: разрыв при растяжении => " + (dry.Holes > 0 ? "PASS" : "FAIL"));
        Vector3 pin = cloth.Position(0);
        Vector3 Floor(Vector3 p, Vector3 old) { p.y = Mathf.Max(1.1f, p.y); return p; }
        for (int i = 0; i < 120; i++) cloth.Step(.02f, new Vector3(2f, -9.81f, 0f), 8, Floor);
        bool stable = cloth.Position(0) == pin;
        for (int i = 0; i < cloth.Count; i++)
        {
            Vector3 p = cloth.Position(i);
            stable &= p.y >= 1.099f && !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z);
            if (i % cloth.Width != 0)
                stable &= Vector3.Distance(p, cloth.Position(i - 1)) < .34f;
        }
        for (int x = 0; x < cloth.Width; x++) cloth.SetPinned(x, false);
        for (int i = 0; i < 20; i++) cloth.Step(.02f, Vector3.down * 9.81f, 8);
        bool falls = cloth.Position(0).y < pin.y - .1f;
        report.AppendLine("Ткань: закрепление, длины, пол и освобождение => " + (stable && falls ? "PASS" : "FAIL"));
    }
}
