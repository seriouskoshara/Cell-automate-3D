using System;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

public partial class BodyManager
{
    public static void TestMechanics(TestFixture fix, StringBuilder report)
    {
        TestCloth(report);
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
            probe.TestFurnitureModels(fix, scene, report);
        }
        finally { SceneManager.UnloadSceneAsync(scene); }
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
                var sim = sheet.simulation;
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
                bool soaked = sim.Load(4) > 0 && w.Mixture(wet).Amount(7) == .25f &&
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
                ops.Create(w.Idx(8, 8, 9), 10);
                InteractCloth(sheet, .5f);
                report.AppendLine("Хлопок: огонь по карточке => " + (sim.Torn(7) ? "PASS" : "FAIL"));
                BlastCloth(sim.Position(0) / wc.voxelSize, 1, 50);
                StepCloth(.02f);
                report.AppendLine("Хлопок: взрыв и отверстия => " +
                    (sim.Torn(0) && sheet.mesh.triangles.Length < sheet.triangles.Length ? "PASS" : "FAIL"));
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

    static void TestCloth(StringBuilder report)
    {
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
