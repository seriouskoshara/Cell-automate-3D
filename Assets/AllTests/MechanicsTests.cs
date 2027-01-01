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
            var e = fix.Make(16, 16, 16);
            probe.w = e.w; probe.ops = e.ops; probe.reg = fix.reg;
            probe.RefreshCollidable();
            probe.TestBurningBody(e,scene,report);
            probe.TestFallingDebris(fix,scene,report);
            e = fix.Make(32, 32, 32);
            probe.w = e.w; probe.ops = e.ops;
            probe.TestStationaryBody(fix,scene,report);
            probe.TestManyBodies(fix,scene,report);
            probe.TestWindowFootprint(fix,scene,report);
            probe.TestCables(fix,scene,report);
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
            void Push(float velocity)
            {
                Vector3 edge = body.rb.rotation * Vector3.right;
                body.rb.AddForceAtPosition(Vector3.Cross(Vector3.up, edge) * (body.rb.mass * velocity),
                    body.rb.worldCenterOfMass + edge * .45f, ForceMode.Impulse);
            }
            Push(.16f);
            for (int i = 0; i < 10; i++) physics.Simulate(.02f);
            float initial = body.hinge.Angle(body.rb.rotation);
            for (int i = 0; i < 240; i++) physics.Simulate(.02f);
            float free = body.hinge.Angle(body.rb.rotation);
            report.AppendLine($"Петля: свободный ход после толчка {initial:F1}° → {free:F1}° => " +
                (initial > 0 && free > initial + 2 && free < 50 ? "PASS" : "FAIL"));
            Push(1.5f);
            for (int i = 0; i < 250; i++) physics.Simulate(.02f);
            float opened = Quaternion.Angle(Quaternion.identity, body.rb.rotation);
            float drift = Vector3.Distance(body.rb.position + body.rb.rotation * body.hinge.joint.anchor, pivot);
            Push(-1.5f);
            for (int i = 0; i < 250; i++) physics.Simulate(.02f);
            float closed = Quaternion.Angle(Quaternion.identity, body.rb.rotation);
            report.AppendLine($"Петля PhysX: открытие {opened:F1}°, закрытие {closed:F1}°, смещение {drift:F4} м => " +
                (opened > 70f && opened < 90f && closed < 5f && drift < .02f ? "PASS" : "FAIL"));

            body.hinge.closer = 2f;
            probe.SetHingeReference(body, 0);
            Push(.9f);
            for (int i = 0; i < 20; i++) physics.Simulate(.02f);
            float peak = body.hinge.Angle(body.rb.rotation);
            for (int i = 0; i < 250; i++) physics.Simulate(.02f);
            float rest = body.hinge.Angle(body.rb.rotation);
            report.AppendLine($"Петля: доводчик {peak:F1}° → {rest:F1}° => " +
                (peak > 5 && Mathf.Abs(rest) < 3 ? "PASS" : "FAIL"));

            var savedInstance = Instance;
            try
            {
                e.w.SetWindow(2,2);
                probe.WindowChanged(probe.wc);
                bool parked = !body.go.activeSelf && probe.bodies.Count==0;
                e.w.SetWindow(0,0);
                probe.WindowChanged(probe.wc);
                probe.CheckHinges();
                report.AppendLine("Окно: выход и возврат двери с петлёй => " +
                    (parked && body.go.activeSelf && body.hinge!=null && probe.bodies.Count==1 ? "PASS" : "FAIL"));
            }
            finally { Instance=savedInstance; }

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
            Vector3 projected = probe.CollideCloth(p, p, .02f, 0);
            var q = Vector3Int.FloorToInt(projected / .25f);
            report.AppendLine("Ткань: выход из твёрдой клетки => " +
                (!probe.ClothSolid(null, q.x, q.y, q.z) ? "PASS" : "FAIL"));
            Vector3 center = (Vector3)anchor + Vector3.one * .5f;
            Vector3 swept = probe.ProjectClothGrid(center + 2 * Vector3.right, center - 2 * Vector3.right, null, .02f);
            report.AppendLine("Ткань: быстрый узел задержан перед стеной => " +
                (swept.x < anchor.x && swept.x > anchor.x - .1f ? "PASS" : "FAIL"));
            probe.TestFurnitureModels(fix, scene, report);
        }
        finally { SceneManager.UnloadSceneAsync(scene); }
    }

    void TestFenceCloth(TestFixture fix,Scene scene,StringBuilder report)
    {
        var a=new Vector3Int(3,3,16);
        var b=new Vector3Int(17,3,16);
        for (int y=4;y<=a.y+ChainLink.PostHeight;y++)
        {
            ops.Create(w.Idx(a.x,y,16),fix.idStone);
            ops.Create(w.Idx(b.x,y,16),fix.idStone);
        }
        bool manual=TryHangCloth(a+Vector3Int.up*9,Vector3Int.right,wc.library.materials[ChainLink.Id]);
        if (manual)
        {
            var cloth=clothSheets[0];
            SceneManager.MoveGameObjectToScene(cloth.go,scene);
            var axisY=(cloth.simulation.Rotation(0)*Vector3.right).y;
            manual=Mathf.Abs(axisY*axisY-.5f)<.001f;
            ClearCloth();
        }
        report.AppendLine("Рабица, поворот ячеек при установке вручную => "+(manual ? "PASS" : "FAIL"));
        var frame=new ChainLink.Frame(a,b,1);
        int railY=frame.Top;
        for (int x=a.x+1;x<b.x;x++)
        for (int y=frame.bottom;y<=railY;y++)
            if (x==a.x+1 || x==b.x-1 || y==frame.bottom || y==railY)
                ops.Create(w.Idx(x,y,a.z),fix.idStone);
        TestNetContacts(fix,scene,report,a,b);
        bool released=false;
        if (!InstallNet(wc,frame,()=>released=true)) throw new InvalidOperationException("Нет рабицы");
        void Move(int x) { w.SetWindow(x,0); WindowChanged(wc); }
        Move(3);
        if (!released || clothSheets.Count!=0 || distantCloth.Count!=0)
            throw new InvalidOperationException("Выгрузка целого полотна");
        Move(0);
        released=false;
        if (!InstallNet(wc,frame,()=>released=true)) throw new InvalidOperationException("Возврат рабицы");
        var sheet=clothSheets[0];
        SceneManager.MoveGameObjectToScene(sheet.go,scene);
        var sim=sheet.simulation;
        StepCloth(.02f);
        // В последнем полуряду ромбов может не быть крайнего узла.
        // Проверяем все крепления каждой стойки по их координатам.
        bool Pins(Vector3Int post,bool expected)
        {
            int found=0;
            foreach (int i in sheet.pinnedEdge)
            {
                if (sheet.anchors[i].x!=(post==a ? a.x+1 : b.x-1) ||
                    sheet.anchors[i].y==frame.Top || sheet.anchors[i].y==frame.bottom) continue;
                if (sim.IsPinned(i)!=expected) return false;
                found++;
            }
            return found>0;
        }
        var start=sim.Position(0)/wc.voxelSize;
        float step=sim.Size(0)/wc.voxelSize/Mathf.Sqrt(2);
        void Shoot(int x,int y) => TraceCloth(start+new Vector3(x,-y,0)*step-Vector3.forward,Vector3.forward*2,50);
        var pattern=new BlockModel.ClothDefinition { width=frame.Width, height=ChainLink.Height };
        var original=ChainLink.Generate(pattern,sim.Material(0),out _);
        double volume=0;
        int fullLength=0;
        for (int i=0;i<sim.Count;i++)
        {
            volume+=sim.Volume(i);
            sim.Segment(i,out _,out _,out var size);
            if (Mathf.Abs(Mathf.Max(size.x,size.y)-wc.voxelSize)<1e-5f) fullLength++;
        }
        float expected=original.Count*Mathf.Pow(original[0].Size*wc.voxelSize,3);
        // Узлы рамы не объединяются, иначе нельзя оторвать одно крепление.
        int pins=sheet.pinnedEdge.Length;
        bool packed=(sim.Count-pins)*2<original.Count-pins && fullLength>0 && Math.Abs(volume-expected)<expected*1e-4;
        bool left=false,right=false,top=false,bottom=false;
        foreach (int i in sheet.pinnedEdge)
        {
            if (!sim.IsPinned(i)) throw new InvalidOperationException("Свободный край целой рамы");
            var p=sheet.anchors[i];
            if (p.y==frame.Top) top=true;
            else if (p.y==frame.bottom) bottom=true;
            else if (p.x==a.x+1) left=true;
            else if (p.x==b.x-1) right=true;
        }
        report.AppendLine("Рабица, четыре закреплённые кромки => "+(left && right && top && bottom ? "PASS":"FAIL"));
        report.AppendLine($"Рабица, сохранение объёма, {original.Count} кубов → {sim.Count} сегментов => "+
            (packed ? "PASS" : "FAIL"));

        // Центр ромба и середина его наклонной стороны.
        Shoot(24,18);
        bool open=sheet.sleeping && sim.Holes==0 &&
            NetBlocks(w,new Bounds(sheet.origin+new Vector3(1,-1,0),Vector3.one));
        var axis=sim.Rotation(0)*Vector3.right;
        bool diagonal=Mathf.Abs(Mathf.Abs(axis.y)-1/Mathf.Sqrt(2))<.001f;
        Shoot(27,21);
        for (int t=0;t<25;t++) StepCloth(.02f);
        report.AppendLine("Рабица, выстрел сквозь ромб и попадание в наклонную перемычку => "+
            (open && diagonal && sim.Holes==1 && sim.BrokenLinks==0 ? "PASS" : "FAIL"));
        Move(3);
        var probe=new Bounds(sheet.origin+new Vector3(1,-1,0),Vector3.one);
        bool parked=clothSheets.Count==0 && distantCloth.Count==1 && !released && !NetBlocks(w,probe);
        Move(0);
        report.AppendLine("Рабица, выгрузка и возврат повреждённого полотна => "+
            (parked && clothSheets.Count==1 && clothSheets[0]==sheet && sim.Holes==1 && NetBlocks(w,probe) ? "PASS" : "FAIL"));
        for (int x=a.x+1;x<b.x;x++) ops.Clear(w.Idx(x,railY,a.z));
        StepCloth(.02f);
        var walker=new PlayerController(w,reg) { pos=probe.center-Vector3.up*.75f };
        var before=walker.pos;
        float netStep=walker.walkSpeed*.4f*.02f;
        walker.Step(.02f,0,wc.voxelSize,0,1,false);
        report.AppendLine("Рабица без верхней перекладины пропускает с замедлением => "+
            (!NetBlocks(w,probe,out bool loose) && loose && Mathf.Abs(walker.pos.z-before.z-netStep)<.001f ? "PASS":"FAIL"));
        for (int z=9;z<26;z++) ops.Create(w.Idx(10,3,z),fix.idStone);
        walker.pos=new Vector3(10,4,13)*wc.voxelSize;
        walker.height=12*wc.voxelSize;
        walker.radius=2.5f*wc.voxelSize;
        int steps=Mathf.CeilToInt(1.8f/netStep);
        for (int t=0;t<steps;t++) walker.Step(.02f,0,wc.voxelSize,0,1,false);
        report.AppendLine("Перешагивание нижней планки ослабленной рамы => "+
            (walker.pos.z-walker.radius>17*wc.voxelSize ? "PASS":"FAIL"));
        for (int z=9;z<26;z++) ops.Clear(w.Idx(10,3,z));
        walker.Dispose();
        for (int x=0;x<26;x++)
        for (int z=11;z<22;z++) ops.Create(w.Idx(x,2,z),fix.idStone);
        for (int x=a.x+1;x<b.x;x++) ops.Clear(w.Idx(x,frame.bottom,a.z));
        for (int y=4;y<=railY;y++) ops.Clear(w.Idx(a.x+1,y,16));
        for (int t=0;t<15;t++) StepCloth(.02f);
        report.AppendLine("Рабица, потеря одной из стоек => "+
            (Pins(a,false) && Pins(b,true) && sim.Position(0).y<sheet.origin.y-.1f ? "PASS" : "FAIL"));
        // Теперь перед падением стойки отрывается и весь верхний край.
        for (int t=0;t<500 && !sheet.sleeping;t++) StepCloth(.02f);
        bool settled=sheet.sleeping && clothSheets.Count==1 && Pins(b,true) && sim.BrokenLinks==0;
        for (int y=4;y<=railY;y++) ops.Clear(w.Idx(b.x-1,y,16));
        float delay=detachedClothLifetime;
        detachedClothLifetime=.05f;
        StepCloth(.02f);
        report.AppendLine("Рабица, сон на одной стойке и пробуждение при падении второй => "+
            (settled && !sheet.sleeping ? "PASS" : "FAIL"));
        bool falling=clothSheets.Count==1 && Pins(b,false);
        sheet.sleeping=true;
        StepCloth(.02f);
        falling &= clothSheets.Count==1;
        StepCloth(.02f);
        detachedClothLifetime=delay;
        report.AppendLine("Рабица, удаление после потери последней стойки даже во сне => "+
            (falling && clothSheets.Count==0 && !released ? "PASS" : "FAIL"));
        for (int y=4;y<=railY;y++)
        {
            ops.Clear(w.Idx(a.x,y,16));
            ops.Clear(w.Idx(b.x,y,16));
        }
        for (int x=0;x<26;x++)
        for (int z=11;z<22;z++) ops.Clear(w.Idx(x,2,z));
        ClearCloth();
    }

    void TestBurningBody(TestFixture.Env e, Scene scene, StringBuilder report)
    {
        var vox = new byte[9];
        Array.Fill(vox, (byte)15);
        var body = CreateBody(vox, new float[9], 3, 1, 3, Vector3.one * 2.125f,
            Quaternion.identity, Vector3.zero, Vector3.zero);
        SceneManager.MoveGameObjectToScene(body.go, scene);
        Array.Fill(body.cellState, (byte)60);
        body.cellState[4] = 1;
        var original = body.rb;
        CollectFootprint();
        int center = body.cellIdx[4], next = body.cellIdx[5];
        BuildStamps();
        StampAll();
        e.sim.Step();
        UnstampAll();
        ProcessLost();
        bool ok = bodies.Count == 1 && bodies[0].rb == original && w.g[center] == 16 &&
            body.pointCount == 8 && body.ptsVox[4] == 5 && body.cellState[5] == 59 && body.last[4] == next;
        int volume = 0;
        foreach (var box in original.GetComponents<BoxCollider>())
        {
            if (!box.enabled) continue;
            var size = box.size / body.vs;
            volume += Mathf.RoundToInt(size.x * size.y * size.z);
            ok &= !new Bounds(box.center, box.size).Contains(Vector3.zero);
        }
        report.AppendLine("Выгорание центра плиты, коллайдеры, таймеры и сохранение тела => " +
            (ok && volume == 8 ? "PASS" : "FAIL"));
        // Удаляем ещё один воксель. У боксов справа сдвигаются индексы
        // в списке, но сама форма правого края не меняется.
        var right=body.shape.Find(box=>box.first==5).box;
        body.vox[3]=0;
        Reshape(body,afterBurn:true);
        bool matches=right && body.shape.Exists(box=>box.first==5 && box.box==right);
        for (int i=0;i<9;i++)
        {
            var p=new Vector3(i%3-1,0,i/3-1)*body.vs;
            int hits=0;
            foreach (var box in original.GetComponents<BoxCollider>())
                if (box.enabled && new Bounds(box.center,box.size).Contains(p)) hits++;
            matches &= hits==(body.vox[i]==0 ? 0 : 1);
        }
        report.AppendLine("Повторное выгорание, точное покрытие и сохранение коллайдера края => "+
            (matches && original.automaticInertiaTensor ? "PASS" : "FAIL"));
        bodies.Remove(body);
        Destroy(body.go);
        fp.Clear();
        fpList.Clear();

        fpRef=new FreeParticles(w,ops,reg,100);
        try
        {
            var bar=new byte[9];
            var mass=new float[9];
            Array.Fill(bar,(byte)15);
            Array.Fill(mass,.25f);
            var beam=CreateBody(bar,mass,9,1,1,Vector3.one*2.125f,
                Quaternion.identity,Vector3.right,Vector3.zero);
            SceneManager.MoveGameObjectToScene(beam.go,scene);
            Array.Fill(beam.cellState,(byte)45);
            beam.vox[4]=0;
            Reshape(beam,afterBurn:true);
            report.AppendLine("Раскол горящей балки на щепки без новых тел, сохранение массы => "+
                (bodies.Count==0 && fpRef.count==8 && fpRef.InFlightMass()==2 ? "PASS" : "FAIL"));
        }
        finally { fpRef.Dispose(); fpRef=null; }
    }

    void TestNetContacts(TestFixture fix,Scene scene,StringBuilder report,Vector3Int a,Vector3Int b)
    {
        var offset=Vector3Int.back*8;
        if (!InstallNet(wc,new ChainLink.Frame(a,b,1),()=>{}) || !InstallNet(wc,new ChainLink.Frame(a+offset,b+offset,1),()=>{}))
            throw new InvalidOperationException("Не установлены соседние пролёты");
        var first=clothSheets[0];
        var second=clothSheets[1];
        SceneManager.MoveGameObjectToScene(first.go,scene);
        SceneManager.MoveGameObjectToScene(second.go,scene);
        var shared=first.mesh;
        int vertices=shared.vertexCount;
        bool copies=shared==second.mesh && vertices>0 && vertices<first.simulation.Count*24;
        var center=first.bounds.center+first.origin;
        var size=Vector3.one*wc.voxelSize*3;
        bool indexed=NetBlocks(w,new Bounds(center,size)) && NetBlocks(w,new Bounds(center+(Vector3)offset*wc.voxelSize,size));
        float vs=wc.voxelSize;
        var climber=new PlayerController(w,reg,cameraTarget:true)
            { pos=new Vector3(10,4,13)*vs, height=12*vs, radius=2.5f*vs };
        for (int z=9;z<26;z++) ops.Create(w.Idx(10,3,z),fix.idStone);
        climber.Step(0,0,vs,0,0,false);
        bool caught=false;
        for (int t=0;t<100;t++)
        {
            climber.Step(.02f,0,vs,0,caught ? 0 : 1,true);
            caught |= climber.Climbing;
        }
        report.AppendLine("Перелезание через рамку с натянутой рабицей => "+
            (caught && climber.pos.z-climber.radius>17*vs && climber.pos.y==4*vs ? "PASS":"FAIL"));
        for (int z=9;z<26;z++) ops.Clear(w.Idx(10,3,z));
        climber.Dispose();
        int kept=first.pinnedEdge.Length;
        foreach (int i in first.pinnedEdge)
        {
            if (first.anchors[i].y==first.railY) continue;
            if (kept==first.pinnedEdge.Length/2+1) break;
            first.simulation.SetPinned(i,false);
            kept--;
        }
        bool firm=NetBlocks(w,new Bounds(center,size));
        foreach (int i in first.pinnedEdge)
        {
            if (!first.simulation.IsPinned(i) || first.anchors[i].y==first.railY) continue;
            first.simulation.SetPinned(i,false);
            break;
        }
        bool slack=!NetBlocks(w,new Bounds(center,size),out bool slow) && slow;
        foreach (int i in first.pinnedEdge) first.simulation.SetPinned(i,true);
        report.AppendLine("Рабица, потеря половины креплений при целой перекладине => "+
            (firm && slack ? "PASS":"FAIL"));

        // Радиус вертикальной створки пересекает полотно, но её плоскость пока в стороне.
        var vox=new byte[12];
        Array.Fill(vox,fix.idStone);
        var gate=CreateBody(vox,new float[vox.Length],1,12,1,center+Vector3.forward*wc.voxelSize*3,
            Quaternion.identity,Vector3.zero,Vector3.zero);
        SceneManager.MoveGameObjectToScene(gate.go,scene);
        gate.rb.WakeUp();
        CaptureClothBodies();
        bool quiet=!ClothContact(first);
        gate.rb.position=center;
        CaptureClothBodies();
        bool touching=ClothContact(first);
        bodies.Remove(gate);
        Destroy(gate.go);
        CaptureClothBodies();
        GatherClothBodies(first);
        report.AppendLine("Рабица, покой рядом со створкой и контакт при касании => "+
            (quiet && touching ? "PASS" : "FAIL"));

        // Сравниваем с полным обходом на тех же узлах. Падающий край
        // выходит из первоначально свободной области и встречает пол.
        var reference=new ClothSimulation(first.simulation,first.origin);
        var fast=new ClothSimulation(first.simulation,first.origin);
        for (int x=0;x<22;x++) ops.Create(w.Idx(x,3,a.z),fix.idStone);
        foreach (int i in first.pinnedEdge)
            if (first.anchors[i].x==a.x+1) { reference.SetPinned(i,false); fast.SetPinned(i,false); }
        int skipped=0, full=0;
        Vector3 Project(int i,Vector3 p,Vector3 old)
        {
            full++;
            return first.project(i,p,old);
        }
        bool equal=true;
        for (int t=0;t<20;t++)
        {
            full=0;
            reference.Step(.02f,Physics.gravity,first.iterations,voxelCollision:Project);
            skipped+=full;
            full=0;
            fast.Step(.02f,Physics.gravity,first.iterations,voxelCollision:Project,freeRadius:first.freeRadius);
            skipped-=full;
            for (int i=0;i<fast.Count;i++) equal &= fast.Position(i).Equals(reference.Position(i));
        }
        for (int x=0;x<22;x++) ops.Clear(w.Idx(x,3,a.z));
        report.AppendLine("Рабица, совпадение позиций с полной проверкой столкновений => "+
            (equal && skipped>0 ? "PASS" : "FAIL"));

        ImpactCloth(first,first.simulation.Count/2,100,Vector3.zero);
        UpdateClothSurface(first);
        copies &= first.mesh!=shared && second.mesh==shared && second.mesh.vertexCount==vertices &&
            first.simulation.Holes==1 && second.simulation.Holes==0 && second.sleeping;
        ClearCloth();
        report.AppendLine($"Рабица, общая геометрия ({vertices} вершин), независимые разрывы и очистка индекса => "+
            (copies && indexed && !NetBlocks(w,new Bounds(center,size)) ? "PASS" : "FAIL"));

        // Второй пролёт без опор падает рядом с первым. Повторяем один и тот
        // же удар и сравниваем все узлы после нескольких шагов.
        Vector3[] SolvePair(bool parallel)
        {
            SimulationManager.ParallelEnabled=parallel;
            SimulationManager.ParallelThreads=2;
            if (!InstallNet(wc,new ChainLink.Frame(a,b,1),()=>{}) || !InstallNet(wc,new ChainLink.Frame(a+offset,b+offset,1),()=>{}))
                throw new InvalidOperationException("Не установлены пролёты для сравнения");
            foreach (var sheet in clothSheets)
            {
                SceneManager.MoveGameObjectToScene(sheet.go,scene);
                ImpactCloth(sheet,sheet.simulation.Count/2,100,Vector3.zero);
            }
            for (int tick=0;tick<4;tick++) StepCloth(.02f);
            var positions=new Vector3[2*first.simulation.Count];
            int n=0;
            foreach (var sheet in clothSheets)
                for (int i=0;i<sheet.simulation.Count;i++) positions[n++]=sheet.simulation.Position(i);
            ClearCloth();
            return positions;
        }
        bool enabledBefore=SimulationManager.ParallelEnabled;
        int threadsBefore=SimulationManager.ParallelThreads;
        try
        {
            var serial=SolvePair(false);
            var parallel=SolvePair(true);
            report.AppendLine("Рабица, совпадение позиций в одном и двух потоках => "+
                (serial.AsSpan().SequenceEqual(parallel) ? "PASS" : "FAIL"));
        }
        finally
        {
            SimulationManager.ParallelEnabled=enabledBefore;
            SimulationManager.ParallelThreads=threadsBefore;
        }
    }

    void TestCables(TestFixture fix,Scene scene,StringBuilder report)
    {
        var saved=Instance;
        wc.library=MaterialRegistry.Prepare(null);
        var a=new Vector3Int(3,24,16);
        var b=new Vector3Int(28,24,16);
        try
        {
            var thin=wc.library.materials[25].Copy();
            thin.size=.2f;
            var straight=ClothSimulation.Cable(Vector3.zero,Vector3.right*12,0,1,thin);
            var mesh=new Mesh();
            new ClothSurface().Build(mesh,straight,Vector3.zero);
            float volume=0;
            for (int i=0;i<straight.Count;i++) volume+=straight.Volume(i);
            bool compact=straight.SegmentCount==12 && straight.Count==13 && mesh.vertexCount==12*24 &&
                (mesh.bounds.size-new Vector3(12,.2f,.2f)).sqrMagnitude<1e-8f && Mathf.Abs(volume-.48f)<1e-5f;
            for (int i=0;i<straight.SegmentCount;i++)
            {
                straight.Segment(i,out var center,out _,out var size);
                compact &= (size-new Vector3(1,.2f,.2f)).sqrMagnitude<1e-8f &&
                    Mathf.Abs(center.x-i-.5f)<1e-5f;
            }
            Destroy(mesh);
            report.AppendLine("Провод 12 блоков, 12 сегментов сечением 0,2 × 0,2 => "+(compact ? "PASS" : "FAIL"));

            var start=new Vector3(1010,14,1000);
            var end=start+new Vector3(36,0,9);
            var line=ClothSimulation.Cable(start,end,1.15f,.25f,wc.library.materials[25]);
            int mid=line.Count/2;
            for (int tick=0;tick<150;tick++) line.Step(.02f,Physics.gravity,6);
            bool stable=line.SegmentCount==149 && line.BrokenLinks==0 && line.Position(0)==start &&
                line.Position(line.Count-1)==end && Mathf.Abs(line.Position(mid).y-12.85f)<.05f;
            line.Tear(mid);
            for (int tick=0;tick<100;tick++)
                line.Step(.02f,Physics.gravity,6,(p,old)=>new Vector3(p.x,Mathf.Max(8.25f,p.y),p.z));
            report.AppendLine("Провод 37 м, провис и падение двух концов => " +
                (stable && line.BrokenLinks==0 && line.Position(mid-1).y<=8.3f && line.Position(mid+1).y<=8.3f ? "PASS" : "FAIL"));

            void Move(int x) { w.SetWindow(x,0); WindowChanged(wc); }
            Move(0);
            ops.Create(w.Idx(a.x,a.y,a.z),fix.idStone);
            ops.Create(w.Idx(b.x,b.y,b.z),fix.idStone);
            TestFenceCloth(fix,scene,report);
            wc.library.materials[25].name="СИП";
            var copy=wc.library.materials[25].Copy();
            copy.id=wc.library.materials.Count;
            copy.name="Кабель";
            copy.size=.5f;
            wc.library.materials.Add(copy);
            if (!InstallCable(wc,a,b,2,copy.id)) throw new InvalidOperationException("Не создан провод из копии");
            var custom=clothSheets[0].simulation;
            report.AppendLine("Провод из клонированного материала и фильтр типов => " +
                (custom.Material(0)==copy && custom.Size(0)==.125f && !InstallCable(wc,a,b,2,fix.idStone) ? "PASS" : "FAIL"));
            ClearCloth();
            if (!InstallCable(wc,a,b,2,25)) throw new InvalidOperationException("Не создан провод");
            var sheet=clothSheets[0];
            SceneManager.MoveGameObjectToScene(sheet.go,scene);
            var sim=sheet.simulation;
            int k=sim.Count/2;
            StepCloth(.02f);
            bool intact=sheet.sleeping && sim.IsPinned(0) && sim.IsPinned(sim.Count-1);
            Move(1);
            StepCloth(.02f);
            bool partial=sheet.go.activeSelf && sim.Hidden>0 && sim.IsPinned(0) &&
                sheet.mesh.vertexCount==(sim.Count-sim.Hidden)*24;
            Move(0);
            var point=Vector3.Lerp(sim.Position(k),sim.Position(k+1),.2f)/wc.voxelSize;
            TraceCloth(point-Vector3.forward,Vector3.forward*2,50);
            for (int tick=0;tick<60;tick++) StepCloth(.02f);
            bool cut=!sim.Visible(k) && sim.BrokenLinks==1 && sim.Position(k).y<point.y*wc.voxelSize &&
                sheet.mesh.vertexCount==(sim.SegmentCount-1)*24;
            Move(3);
            bool parked=!sheet.go.activeSelf && clothSheets.Count==0;
            Move(0);
            report.AppendLine("Провод, граница окна и сохранение прострела => " +
                (intact && partial && cut && parked && sim.Hidden==0 && !sim.Visible(k) && clothSheets.Count==1 ? "PASS" : "FAIL"));
            ops.Clear(w.Idx(a.x,a.y,a.z));
            BlastCloth(sim.Position(5)/wc.voxelSize,1,50);
            StepCloth(.02f);
            report.AppendLine("Провод, потеря опоры и взрыв => " +
                (!sim.IsPinned(0) && sim.IsPinned(sim.Count-1) && !sim.Visible(5) ? "PASS" : "FAIL"));
        }
        finally
        {
            Instance=saved;
            ClearCloth();
            ops.Clear(w.Idx(b.x,b.y,b.z));
            Destroy(wc.library);
        }
    }

    void TestWindowFootprint(TestFixture fix,Scene scene,StringBuilder report)
    {
        var saved=Instance;
        var old=w;
        var oldOps=ops;
        var env=fix.Make(64,32,64);
        w=env.w;
        ops=env.ops;
        Body Add(float x)
        {
            var b=CreateBody(new[]{fix.idStone},new float[1],1,1,1,
                new Vector3(x,12.5f,40.5f)*wc.voxelSize,Quaternion.identity,Vector3.zero,Vector3.zero);
            SceneManager.MoveGameObjectToScene(b.go,scene);
            return b;
        }
        try
        {
            w.SetWindow(1,1);
            var first=Add(40.5f);
            RefreshFixtureCells();
            int address=w.Idx(40,12,40);
            w.SetWindow(2,1);
            CollectFootprint();
            bool ok=!mapDirty && !stampsDirty && stCount==1 && st[0].cell==address && cellMap[address].b==first;
            ok &= Occupies(address,0) && !Occupies(w.Idx(41,12,40),0);
            var second=Add(40.5f);
            RefreshFixtureCells();
            ok &= appendFrom==1 && stCount==2 && st[1].cell==address && cellMap[address].b==second;
            second.go.transform.position=new Vector3(31.5f,12.5f,40.5f)*wc.voxelSize;
            RefreshFixtureCells();
            ok &= cellMap[address].b==first && st[1].cell<0 && !second.footprintComplete;
            w.SetWindow(1,1);
            RefreshFixtureCells();
            int edge=w.Idx(31,12,40);
            ok &= st[1].cell==edge && second.footprintComplete && cellMap[edge].b==second;
            ok &= Occupies(edge,0) && Occupies(address,0);
            w.SetWindow(3,1);
            RefreshFixtureCells();
            ok &= cellMap.Count==0 && st[0].cell<0 && st[1].cell<0;
            ok &= !Occupies(address,0) && !Occupies(edge,0);
            report.AppendLine("Окно, общие клетки, наложение и возврат точек с края => "+(ok?"PASS":"FAIL"));
        }
        finally
        {
            foreach(var b in bodies) if(b.go) { b.go.SetActive(false); Destroy(b.go); }
            bodies.Clear();
            w=old;
            ops=oldOps;
            RefreshFixtureCells();
            Instance=saved;
        }
    }

    void TestManyBodies(TestFixture fix,Scene scene,StringBuilder report)
    {
        bool parallel=SimulationManager.ParallelEnabled;
        var saved=Instance;
        bool ok=true;
        var cells=new System.Collections.Generic.List<int>();
        try
        {
            // Отделяем 80 независимых плит через игровой путь. Выжигаем по центру
            // у каждой, проверяем карту и порядок точек при параллельной пересборке.
            for (int n=0;n<80;n++)
            {
                cells.Clear();
                for(int z=0;z<8;z++)
                for(int x=0;x<8;x++)
                {
                    int i=w.Idx((n%4)*8+x,2+n/16*3,(n/4%4)*8+z);
                    ops.Create(i,fix.idStone);
                    cells.Add(i);
                }
                if (!Detach(cells,wholeComponent:true)) { ok=false; break; }
                var b=bodies[bodies.Count-1];
                SceneManager.MoveGameObjectToScene(b.go,scene);
            }
            SimulationManager.ParallelEnabled=true;
            CollectFootprint();
            BuildStamps();
            for(int i=0;i<stCount;i++) if (st[i].vi==27) st[i].state=2;
            ProcessLost();
            CollectFootprint();
            BuildCellMap();
            BuildStamps();
            ok &= bodies.Count==80 && stCount==80*63 && cellMap.Count==stCount;
            foreach (var b in bodies)
                ok &= b.pointCount==63 && b.ptsVox[27]==28 && b.vox[27]==0 && b.shape.Count==4;
            if (ok)
            {
                var a=bodies[0];
                var b=bodies[1];
                var origin=a.go.transform.position;
                int index=a.cellIdx[0], shared=b.cellIdx[0];
                a.go.transform.position+=Vector3.up*wc.voxelSize;
                CollectFootprint();
                ok &= !mapDirty && !stampsDirty && st[0].cell==a.cellIdx[0] && !cellMap.ContainsKey(index);
                a.go.transform.position=b.go.transform.position;
                CollectFootprint(); BuildCellMap(); BuildStamps();
                ok &= cellMap[shared].b==b && st[0].cell==shared;
                a.go.transform.position=origin;
                CollectFootprint(); BuildCellMap(); BuildStamps();
                ok &= cellMap[shared].b==b && cellMap[index].b==a && st[0].cell==index;
            }
            report.AppendLine("80 тел, параллельное выгорание, карта, наложения и штампы => "+(ok?"PASS":"FAIL"));
        }
        finally
        {
            SimulationManager.ParallelEnabled=parallel;
            foreach(var b in bodies) if (b.go) { b.go.SetActive(false); Destroy(b.go); }
            bodies.Clear();
            CollectFootprint();
            BuildCellMap();
            BuildStamps();
            Instance=saved;
        }
    }

    void TestFallingDebris(TestFixture fix, Scene scene, StringBuilder report)
    {
        var saved = Instance;
        var room = fix.Make(32,32,32);
        w = room.w;
        ops = room.ops;
        float vs = wc.voxelSize;
        for (int x=0; x<32; x++)
        for (int z=0; z<32; z++)
        {
            ops.Create(w.Idx(x,3,z),fix.idStone);
            ops.Create(w.Idx(x,20,z),fix.idStone);
        }
        var start = new Vector3(16.5f,4,16.5f)*vs;
        var player = new PlayerController(w,reg,cameraTarget:true) { pos=start, height=12*vs, radius=2.5f*vs };
        var npc = new PlayerController(w,reg) { pos=start, height=player.height, radius=player.radius };
        var rock = CreateBody(new[]{fix.idStone,fix.idStone},new float[2],2,1,1,
            new Vector3(16,18.5f,16.5f)*vs,Quaternion.identity,Vector3.down*6,Vector3.zero);
        SceneManager.MoveGameObjectToScene(rock.go,scene);
        rock.rb.interpolation = RigidbodyInterpolation.None;
        try
        {
            var physics = scene.GetPhysicsScene();
            bool hit = false, safe = true;
            for (int i=0; i<12; i++)
            {
                physics.Simulate(.02f);
                RefreshFixtureCells();
                hit |= !player.Fits(start,vs);
                var beforePlayer = player.pos;
                var beforeNpc = npc.pos;
                player.Step(.02f,0,vs,0,0,false);
                npc.Step(.02f,0,vs,0,0,false);
                safe &= player.pos.y == start.y && npc.pos.y == start.y &&
                    (player.pos-beforePlayer).magnitude <= vs && (npc.pos-beforeNpc).magnitude <= vs;
            }
            report.AppendLine("Обломок PhysX падает на голову под потолком, игрок и NPC остались на полу => " +
                (hit && safe && player.Fits(player.pos,vs) && npc.Fits(npc.pos,vs) ? "PASS" : "FAIL"));
        }
        finally
        {
            player.Dispose();
            npc.Dispose();
            bodies.Remove(rock);
            rock.go.SetActive(false);
            Destroy(rock.go);
            RefreshFixtureCells();
            Instance = saved;
        }
    }

    void TestStationaryBody(TestFixture fix, Scene scene, StringBuilder report)
    {
        var saved=Instance;
        var p=new Vector3(15.5f,15.5f,15.5f)*wc.voxelSize;
        var b=CreateBody(new[]{fix.idStone},new float[1],1,1,1,p,Quaternion.identity,Vector3.zero,Vector3.zero);
        SceneManager.MoveGameObjectToScene(b.go,scene);
        int cell=w.Idx(15,15,15), side=w.Idx(16,15,15), above=w.Idx(15,16,15), sand=w.Idx(15,15,16);
        void Prepare()
        {
            CollectFootprint();
            BuildCellMap();
            ComputeFluid();
            ComputeBuoyancy();
            SandCompute();
            BuildStamps();
        }
        try
        {
            b.rb.Sleep();
            Prepare();
            bool dry=fp.Count==1 && cellMap.ContainsKey(cell) && fluid.Count==0 && sandMap.Count==0;
            StampAll();
            UnstampAll();
            ProcessLost();
            // Материал и состояние меняются без перемещения. Отдельно проверяем
            // воду сверху, когда ни в следе, ни сбоку ещё нет жидкости.
            ops.Create(above,fix.idWater,.25f);
            Prepare();
            bool upper=fluid.ContainsKey(above) && HasWaterSample(b);
            SetSolidMaterial(b,0,8);
            b.cellState[0]=27;
            b.vm[0]=.5f;
            StampAll();
            bool current=w.g[cell]==8 && w.state[cell]==27 && w.mass[cell]==.5f;
            UnstampAll();
            ProcessLost();
            ops.Clear(above);
            ops.Create(side,fix.idWater,.75f);
            ops.Create(sand,fix.idSand);
            Prepare();
            bool wet=fluid.TryGetValue(cell,out var sample) && sample.f==.75f &&
                sandMap.TryGetValue(b,out var state) && state.any;
            ops.Clear(side);
            ops.Clear(sand);
            Prepare();
            bool cleared=fluid.Count==0 && (!sandMap.TryGetValue(b,out state) || !state.any);
            report.AppendLine("Покой тела, смена материала, вода и песок за гранями чанка => "+
                (dry && upper && current && wet && cleared ? "PASS" : "FAIL"));

            b.go.transform.position=p+Vector3.right*wc.voxelSize;
            Prepare();
            bool moved=fp.Count==1 && !cellMap.ContainsKey(cell) && cellMap.ContainsKey(side);
            // Оба конца шага и диагональный сосед просыпаются даже без
            // инвалидации геометрии рельефа при проходе тела через воздух.
            Array.Fill(w.chunkSleep,true);
            Array.Clear(w.chunkDirty,0,w.chunkCount);
            Array.Clear(w.plantDirty,0,w.chunkCount);
            Array.Clear(w.lightDirty,0,w.chunkCount);
            StampAll();
            UnstampAll();
            ProcessLost();
            bool temporary=w.g[cell]==0 && w.g[side]==0;
            foreach(int ch in new[]{w.ChunkOf(cell),w.ChunkOf(side),w.ChunkOf(w.Idx(16,16,16))})
                temporary &= !w.chunkSleep[ch] && w.plantDirty[ch] && !w.chunkDirty[ch] && !w.lightDirty[ch];
            ops.Create(side,fix.idStone);
            temporary &= w.chunkDirty[w.ChunkOf(cell)] && w.chunkDirty[w.ChunkOf(side)] && w.lightDirty[w.ChunkOf(side)];
            ops.Clear(side);
            report.AppendLine("Штамп будит соседей, рельеф обновляется после изменения сетки => "+(temporary?"PASS":"FAIL"));
            var columns=new ColumnStore(w);
            columns.Unload(1,0);
            Prepare();
            bool absent=b.cellIdx[0]==-1 && fp.Count==0 && cellMap.Count==0;
            columns.LoadAll();
            Prepare();
            report.AppendLine("След тела после движения, выгрузки и возврата колонки => "+
                (moved && absent && cellMap.ContainsKey(side) && stCount==1 && st[0].cell==side ? "PASS" : "FAIL"));
        }
        finally
        {
            bodies.Remove(b);
            Destroy(b.go);
            Prepare();
            Instance=saved;
        }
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
        var saved=Instance;
        try
        {
            CollectFootprint();
            BuildCellMap();
            KickFromPlayer(w,new Vector3Int(20,20,20),Vector3.forward);
            physics.Simulate(.02f);
            report.AppendLine("Пинок передаёт импульс свободному телу PhysX => "+
                (body.rb.linearVelocity.z>4 ? "PASS":"FAIL"));
        }
        finally { Instance=saved; }
        bodies.Remove(body);
        Destroy(body.go);
    }

    void TestShoulder(TestFixture fix,Scene scene,BlockModel model,StringBuilder report)
    {
        var saved=Instance;
        float vs=wc.voxelSize;
        var anchor=new Vector3Int(11,0,16);
        var hero=new PlayerController(w,fix.reg,cameraTarget:true) {radius=vs,height=4*vs};
        ops.Create(w.Idx(anchor.x,anchor.y,anchor.z),fix.idStone);
        try
        {
            bool Run(bool sprint,bool locked,int fps,int sign)
            {
                model.door.startLocked=locked;
                if(!TryPlaceDoor(model,anchor,Vector3Int.right)) throw new InvalidOperationException("Дверь для проверки разбега");
                var b=bodies[^1];
                SceneManager.MoveGameObjectToScene(b.go,scene);
                var physics=scene.GetPhysicsScene();
                try
                {
                    CollectFootprint();
                    BuildCellMap();
                    hero.Respawn(vs);
                    hero.pos=new Vector3(b.rb.position.x,0,b.rb.position.z-sign*3);
                    float yaw=sign==1?0:180;
                    hero.Step(0,yaw,vs,0,0,false);
                    bool hit=false,contact=false;
                    for(int i=0;i<fps;i++)
                    {
                        float previous=hero.pos.z;
                        hero.Step(1f/fps,yaw,vs,0,1,false,sprint:sprint);
                        if (!hero.Fits(hero.pos,vs)) return false;
                        if (hero.Shouldering || hero.pos.z==previous)
                        {
                            hit=hero.Shouldering;
                            contact=true;
                            break;
                        }
                    }
                    for(int i=0;i<10;i++) physics.Simulate(.02f);
                    float angle=b.hinge.Angle(b.rb.rotation);
                    report.AppendLine($"Створка при {fps} кадрах/с, бег {sprint}, замок {locked}, контакт плечом {hit}, поворот {angle:F1}°");
                    if(!contact) return false;
                    if(locked) return !hit && b.hinge.locked && Mathf.Abs(angle)<1;
                    return sprint ? hit && angle*sign < -40 : !hit && Mathf.Abs(angle)<20;
                }
                finally
                {
                    bodies.Remove(b);
                    // Destroy завершится в конце кадра, а следующий опыт идёт
                    // сразу в том же проёме и в той же сцене PhysX.
                    b.go.SetActive(false);
                    Destroy(b.go);
                    CollectFootprint();
                    BuildCellMap();
                }
            }
            bool ok=Run(true,true,60,1) && Run(false,false,60,1) &&
                Run(true,false,30,1) && Run(true,false,120,-1);
            report.AppendLine("Дверь: разбег с обеих сторон, шаг и запертая створка => "+(ok?"PASS":"FAIL"));
        }
        finally
        {
            hero.Dispose();
            ops.Clear(w.Idx(anchor.x,anchor.y,anchor.z));
            Instance=saved;
        }
    }

    void TestDoorSwing(TestFixture fix, Scene scene, StringBuilder report)
    {
        var model = HouseFurniture.Create(wc.library, BlockModel.HouseRole.Door, 0);
        var anchor = new Vector3Int(3, 14, 16);
        int cell = w.Idx(anchor.x, anchor.y, anchor.z);
        ops.Create(cell, fix.idStone);
        var physics = scene.GetPhysicsScene();
        bool Run(int side, bool stepBack)
        {
            if (!TryPlaceDoor(model, anchor, Vector3Int.right)) return false;
            var b = bodies[^1];
            SceneManager.MoveGameObjectToScene(b.go, scene);
            try
            {
                var h = b.hinge;
                var offset = Vector3.forward * (side * 6 * b.vs);
                var hand = b.rb.position + offset;
                var player = PlayerController.Stationary(w, reg, b.rb.position - offset - Vector3.up);
                if (!PushDoorOpen(b, hand) || PushDoorOpen(b, hand)) return false;
                float drift = 0;
                void Step()
                {
                    physics.Simulate(.02f);
                    CheckHinges();
                    StopDoorAtPlayer(b, player);
                    float error = Vector3.Distance(b.rb.position + b.rb.rotation * h.joint.anchor, h.pivot);
                    drift = Mathf.Max(drift, error / b.vs);
                }
                for (int i = 0; i < 30; i++) Step();
                float stopped = side * h.Angle(b.rb.rotation);
                if (stopped < 5 || stopped > 60 || b.rb.angularVelocity.magnitude > .01f) return false;
                // Локальный Simulate не переводит часы игрового кадра.
                if (!stepBack) h.pushUntil = Time.time - 1;
                player.pos = hand;
                for (int i = 0; i < 120; i++) Step();
                float expected = stepBack ? model.door.openAngle : stopped;
                // Возмущение после контакта не должно менять точку крепления.
                b.rb.position += Vector3.right * (2 * b.vs);
                CheckHinges();
                return drift < .011f && Mathf.Abs(side * h.Angle(b.rb.rotation) - expected) < 1 &&
                    Vector3.Distance(b.go.transform.TransformPoint(h.joint.anchor), h.pivot) < .001f;
            }
            finally
            {
                bodies.Remove(b);
                b.go.SetActive(false);
                Destroy(b.go);
            }
        }
        try
        {
            bool ok = Run(1, true) && Run(-1, true) && Run(1, false);
            report.AppendLine("Дверь: ось, повторный толчок, короткий и долгий упор в игрока => " + (ok ? "PASS" : "FAIL"));
        }
        finally { ops.Clear(cell); Destroy(model); }
    }

    void TestFurnitureModels(TestFixture fix, Scene scene, StringBuilder report)
    {
        var model = ScriptableObject.CreateInstance<BlockModel>();
        var library = MaterialRegistry.Prepare(null);
        wc.library = library;
        try
        {
            TestDoorSwing(fix, scene, report);
            model.furnitureKind = BlockModel.FurnitureKind.Door;
            model.door.pivot = new Vector3(0, 2, .5f);
            model.door.openAngle = 75f;
            model.door.lockType = BlockModel.DoorLock.Key;
            model.door.keyId = "A";
            model.door.startLocked = true;
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 3; x++)
                    model.blocks.Add(new BlockModel.Block { min = new Vector3(x,y,0), divisions = 1, materialId = fix.idStone,
                        houseFinish=(byte)(x==2 && y==1?Finish.Brass:Finish.Teal) });
            var anchor = new Vector3Int(16, 4, 16);
            CreateSolidCell(anchor);
            CreateSolidCell(anchor + Vector3Int.up);
            CreateSolidCell(anchor + Vector3Int.up * 3);
            int before = bodies.Count;
            bool placed = TryPlaceDoor(model, anchor, Vector3Int.right);
            bool doorOk = placed && bodies.Count == before + 1 && bodies[^1].hinge != null &&
                bodies[^1].paint?[5]==(byte)Finish.Brass && bodies[^1].paint[0]==(byte)Finish.Teal;
            if (placed) SceneManager.MoveGameObjectToScene(bodies[bodies.Count - 1].go, scene);
            report.AppendLine("Модель двери: штамп, отделка и петля => " + (doorOk ? "PASS" : "FAIL"));

            if (doorOk)
            {
                var door = bodies[bodies.Count - 1];
                report.AppendLine("Целая дверь рисуется вокселями тела => "+
                    (door.surface.Count==12 && !door.go.GetComponentInChildren<MeshRenderer>() ? "PASS":"FAIL"));
                var physics = scene.GetPhysicsScene();
                var h = door.hinge;
                void PushDoor()
                {
                    door.rb.AddForceAtPosition(Vector3.forward * door.rb.mass, door.rb.worldCenterOfMass, ForceMode.Impulse);
                    for (int i = 0; i < 100; i++) physics.Simulate(.02f);
                }
                PushDoor();
                bool held = h.locked && Mathf.Abs(h.Angle(door.rb.rotation)) < 1 &&
                    !TrySetDoorLocked(door.go, false, "B") && TrySetDoorLocked(door.go, false, "A");
                report.AppendLine("Замок: удержание, чужой и свой ключ => " + (held ? "PASS" : "FAIL"));
                PushDoor();
                float angle = h.Angle(door.rb.rotation);
                report.AppendLine($"Дверь: толчок с обратной стороны {angle:F1}°, запрет запирания на ходу => " +
                    (angle < -10 && angle >= -77 && !TrySetDoorLocked(door.go, true, "A") ? "PASS" : "FAIL"));
                bool both = h.mounts.Count == 2;
                ops.Clear(w.Idx(anchor.x, anchor.y + 3, anchor.z));
                CheckHinges();
                bool retained = both && door.hinge != null && h.mounts.Count == 1;
                door.vox[h.lockVoxel] = 0;
                Reshape(door);
                var piece = bodies[bodies.Count - 1];
                SceneManager.MoveGameObjectToScene(piece.go, scene);
                bool broken = piece.hinge != null && piece.hinge.lockType == BlockModel.DoorLock.None;
                ops.Clear(w.Idx(anchor.x, anchor.y, anchor.z));
                CheckHinges();
                report.AppendLine("Дверь: потеря одной петли, блока замка и второй петли => " +
                    (retained && broken && piece.hinge == null ? "PASS" : "FAIL"));
            }

            TestShoulder(fix,scene,model,report);
            // Сторона игрока определяет направление только для двусторонней двери.
            model.door.startLocked = false;
            model.door.lockType = BlockModel.DoorLock.None;
            bool ButtonTest(int z, bool bothWays, float side, float expected, float speed = 140f)
            {
                var cell = new Vector3Int(22, 8, z);
                CreateSolidCell(cell);
                model.door.bothWays = bothWays;
                model.door.buttonSpeed = speed;
                if (!TryPlaceDoor(model, cell, Vector3Int.right)) return false;
                var leaf = bodies[bodies.Count - 1];
                SceneManager.MoveGameObjectToScene(leaf.go, scene);
                bool pushed = PushDoorOpen(leaf, leaf.rb.position + Vector3.forward * side);
                var physics = scene.GetPhysicsScene();
                for (int i = 0; i < 80; i++) physics.Simulate(.02f);
                float actual = leaf.hinge.Angle(leaf.rb.rotation);
                bodies.Remove(leaf);
                Destroy(leaf.go);
                ops.Clear(w.Idx(cell.x, cell.y, cell.z));
                return expected == 0 ? !pushed && Mathf.Abs(actual) < 1 :
                    pushed && Mathf.Abs(actual - expected) < 3;
            }
            bool button = ButtonTest(5, true, 1, 75) && ButtonTest(11, true, -1, -75)
                && ButtonTest(17, false, -1, 75) && ButtonTest(23, true, 1, 0, 0)
                && ButtonTest(28, true, 1, 22, 30);
            report.AppendLine("Дверь: U с двух сторон, односторонний упор и отключение кнопки => " +
                (button ? "PASS" : "FAIL"));

            model.furnitureKind = BlockModel.FurnitureKind.Cloth;
            model.cloth.materialId = 20;
            model.cloth.width = 3; model.cloth.height = 4;
            model.blocks.Clear();
            var cotton = library.materials[20];
            var generated = model.cloth.Generate(cotton);
            bool scale = generated.Count == 192 && generated[0].Size == .25f;
            model.blocks.AddRange(model.cloth.Generate(new MatDef { id=20, kind=MatKind.Cloth, size=1 }));
            var custom = new System.Collections.Generic.List<BlockModel.Block> {
                new BlockModel.Block { min=Vector3.zero, divisions=4, materialId=20, clothPin=true },
                new BlockModel.Block { min=Vector3.forward*.25f, divisions=4, materialId=fix.idStone },
                new BlockModel.Block { min=Vector3.right*.5f, divisions=4, materialId=20 }
            };
            var selected = new BlockModel.ClothDefinition { pins=BlockModel.ClothPins.Selected };
            var mixed = ClothSimulation.Create(selected,custom,library,null,1,Quaternion.identity,Vector3.zero);
            mixed.Step(.02f,Vector3.down*10,6);
            bool layers = mixed.IsPinned(0) && !mixed.IsPinned(1) && mixed.Mass(1)>mixed.Mass(0) &&
                mixed.Position(2).y < mixed.Position(0).y && mixed.Material(1).id==fix.idStone;
            var mesh = new Mesh();
            var surface = new ClothSurface();
            surface.Build(mesh,mixed,Vector3.zero);
            layers &= mesh.subMeshCount==2 && mesh.triangles.Length==108;
            mixed.SetMaterial(2,library.materials[fix.idStone]);
            surface.Build(mesh,mixed,Vector3.zero);
            layers &= mesh.GetIndexCount(1)==72;
            mixed.SetMaterial(2,cotton);
            mixed.Tear(1);
            surface.Build(mesh,mixed,Vector3.zero);
            layers &= mesh.triangles.Length==72 && mesh.GetIndexCount(1)==0;
            Destroy(mesh);
            report.AppendLine("Ткань: слои, отверстие, разные материалы и ручное крепление => " + (layers ? "PASS" : "FAIL"));
            var hanging = ClothSimulation.Create(new BlockModel.ClothDefinition { width=6, height=6,
                pins=BlockModel.ClothPins.Corners, materialId=20 },null,library,null,.25f,Quaternion.identity,Vector3.zero);
            float fabricVolume=0;
            for (int i=0;i<hanging.Count;i++) fabricVolume+=hanging.Volume(i);
            mesh=new Mesh();
            surface.Build(mesh,hanging,Vector3.zero);
            bool packed=hanging.Count==144 && mesh.vertexCount==144*24 &&
                (mesh.bounds.size-new Vector3(1.5f,1.5f,.0625f)).sqrMagnitude<1e-8f &&
                Mathf.Abs(fabricVolume-1.5f*1.5f*.0625f)<1e-5f;
            Destroy(mesh);
            report.AppendLine("Хлопок, сохранение размеров и объёма при объединении => "+(packed ? "PASS" : "FAIL"));
            for (int tick=0; tick<120; tick++) hanging.Step(.02f,Vector3.down*9.81f,6,wind:new Vector3(.3f,0,.15f));
            report.AppendLine("Штора 24 × 6 на двух углах под ветром => " +
                (hanging.Count==144 && hanging.BrokenLinks==0 && hanging.Position(143).y > -2 ? "PASS" : "FAIL"));
            var rail=new Vector3Int(9,14,9);
            for (int dx=-5;dx<=5;dx++) CreateSolidCell(rail+Vector3Int.right*dx);
            bool unload=false;
            if (!InstallCurtain(wc,rail,Vector3Int.forward,HousePlan.Room.Kitchen,777,()=>unload=true))
                throw new InvalidOperationException("Не установлена кухонная штора");
            var drape=clothSheets[0];
            SceneManager.MoveGameObjectToScene(drape.go,scene);
            bool folds=false;
            for (int i=1;i<drape.simulation.Count;i++)
                folds |= drape.simulation.Position(i).z>drape.simulation.Position(0).z+wc.voxelSize*.2f;
            bool cottonPanel=folds && drape.sleeping && !drape.fence && drape.simulation.Material(0)==cotton &&
                drape.simulation.IsPinned(0) && drape.pinnedEdge.Length==44;
            var twinRail=rail+Vector3Int.forward*8;
            for(int dx=-5;dx<=5;dx++) CreateSolidCell(twinRail+Vector3Int.right*dx);
            if(!InstallCurtain(wc,twinRail,Vector3Int.forward,HousePlan.Room.Kitchen,778,null))
                throw new InvalidOperationException("Не установлена вторая штора");
            var twin=clothSheets[1];
            SceneManager.MoveGameObjectToScene(twin.go,scene);
            twin.simulation.SetPinned(0,false);
            bool independent=curtainPatterns.Count==1 && twin.sharedMesh && twin.mesh==drape.mesh &&
                !twin.simulation.IsPinned(0) && drape.simulation.IsPinned(0) &&
                (twin.simulation.Position(0)-drape.simulation.Position(0)-Vector3.forward*8*wc.voxelSize).sqrMagnitude<1e-8f;
            UpdateClothSurface(twin);
            independent &= !twin.sharedMesh && twin.mesh!=drape.mesh && drape.sharedMesh && !drape.condition && twin.condition;
            report.AppendLine("Шторы одной выкройки, раздельные крепления и координаты => "+(independent?"PASS":"FAIL"));
            SetClothMode(twin,true,.02f);
            RigidShape(twin,.02f);
            bool fixedPanel=twin.rigid && twin.rigidBox.enabled && !twin.rigidBody;
            foreach(int pin in twin.pinnedEdge)twin.simulation.SetPinned(pin,false);
            RigidShape(twin,.02f);
            var beforeDrop=twin.simulation.Position(1);
            var dropOffset=Vector3.down*.25f;
            twin.rigidBody.position=twin.origin+dropOffset;
            twin.rigidBody.linearVelocity=Vector3.down;
            SyncRigidCloth(twin);
            bool dropped=twin.falling && (twin.simulation.Position(1)-beforeDrop-dropOffset).sqrMagnitude<1e-8f;
            SetClothMode(twin,false,.02f);
            bool resumed=!twin.rigid && !twin.rigidBox.enabled && twin.rigidBody.isKinematic &&
                (twin.simulation.MeanMotion()-Vector3.down*.02f).sqrMagnitude<1e-8f;
            report.AppendLine("Штора вне обзора, отрыв, перенос и возврат скорости => "+
                (fixedPanel && dropped && resumed?"PASS":"FAIL"));
            clothSheets.RemoveAt(1);
            DestroySheet(twin);
            for(int dx=-5;dx<=5;dx++) ops.Clear(w.Idx(twinRail.x+dx,twinRail.y,twinRail.z));
            var postCells=new byte[12];
            Array.Fill(postCells,fix.idStone);
            var point=drape.simulation.Position(10);
            var post=CreateBody(postCells,new float[12],1,12,1,point+Vector3.forward*wc.voxelSize*3,
                Quaternion.identity,Vector3.zero,Vector3.zero);
            SceneManager.MoveGameObjectToScene(post.go,scene);
            post.rb.WakeUp();
            StepCloth(.02f);
            bool stayedAsleep=drape.sleeping;
            post.rb.position=point;
            StepCloth(.02f);
            report.AppendLine("Штора, покой рядом со стойкой и пробуждение при касании => "+
                (stayedAsleep && !drape.sleeping ? "PASS" : "FAIL"));
            // Для проверки покоя касаемся закреплённой кромки торцом стойки.
            // Пронизывающая полотно стойка из первой проверки натягивает его постоянно.
            post.rb.position=drape.simulation.Position(drape.pinnedEdge[10])+Vector3.up*(6*wc.voxelSize);
            post.rb.WakeUp();
            for(int t=0;t<120 && !drape.sleeping;t++) StepCloth(.02f);
            bool stable=drape.sleeping && drape.supports.Count==1;
            string rest=$"сон={drape.sleeping}, опор={drape.supports.Count}";
            for(int t=0;t<48;t++) { post.rb.WakeUp(); StepCloth(.02f); stable &= drape.sleeping; }
            post.rb.rotation=Quaternion.Euler(0,0,10);
            StepCloth(.02f);
            report.AppendLine($"Штора, сон на активной опоре и пробуждение от поворота ({rest}, устойчиво={stable}) => "+
                (stable && !drape.sleeping ? "PASS" : "FAIL"));
            bodies.Remove(post);
            Destroy(post.go);
            for (int dx=-5;dx<=5;dx++) ops.Clear(w.Idx(rail.x+dx,rail.y,rail.z));
            StepCloth(.02f);
            report.AppendLine("Штора, хлопок, отрыв при разрушении карниза => " +
                (cottonPanel && !drape.simulation.IsPinned(0) && !drape.sleeping && !unload ? "PASS" : "FAIL"));
            ClearCloth();
            for (int x = 7; x <= 9; x++) CreateSolidCell(new Vector3Int(x, 10, 8));
            bool hung = TryHangClothModel(model, new Vector3Int(8,10,8), Vector3Int.forward);
            bool clothOk = hung && clothSheets.Count > 0;
            if (hung)
            {
                var sheet = clothSheets[clothSheets.Count - 1];
                SceneManager.MoveGameObjectToScene(sheet.go, scene);
                var previous = Instance;
                try
                {
                    w.SetWindow(2,2);
                    WindowChanged(wc);
                    bool parked = !sheet.go.activeSelf && clothSheets.Count==0;
                    w.SetWindow(0,0);
                    WindowChanged(wc);
                    report.AppendLine("Окно: возврат ткани на креплениях => " +
                        (parked && clothSheets.Count==1 && sheet.go.activeSelf && sheet.simulation.IsPinned(0) ? "PASS" : "FAIL"));
                }
                finally { Instance=previous; }
                int intact = sheet.mesh.triangles.Length;
                var sim = sheet.simulation;
                float volume = 0;
                for (int i = 0; i < sim.Count; i++) volume += NodeVolume(sheet,i);
                bool geometry = scale && Mathf.Abs(volume - 12) < 1e-5f && intact == 36*sim.Count &&
                    sheet.mesh.vertexCount == 24*sim.Count && Mathf.Abs(sheet.mesh.bounds.size.z-wc.voxelSize)<1e-5f &&
                    sheet.materials[0].shader == Resources.Load<Shader>("VoxelLiquid");
                report.AppendLine("Ткань: кубы, размер материала, объём и общий шейдер => " + (geometry ? "PASS" : "FAIL"));
                clothOk &= sim.Count == 12 && sim.IsPinned(0) && sim.IsPinned(1) && sim.IsPinned(2);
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
                bool soaked = sheet.condition.GetPixel(4,0).r > 0 && sheet.condition.GetPixel(0,0).r == 0 &&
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

            // Сброс через тот же путь, что при разрушении опоры в игре.
            ClearCloth();
            model.cloth.width = model.cloth.height = 6;
            model.blocks = model.cloth.Generate(cotton);
            for (int x=13; x<=29; x++)
            for (int z=13; z<=29; z++) CreateSolidCell(new Vector3Int(x,2,z));
            for (int x=17; x<=23; x++) CreateSolidCell(new Vector3Int(x,20,20));
            bool landed = TryHangClothModel(model,new Vector3Int(20,20,20),Vector3Int.forward);
            if (landed)
            {
                var drop = clothSheets[0];
                SceneManager.MoveGameObjectToScene(drop.go,scene);
                for (int x=17; x<=23; x++) ops.Clear(w.Idx(x,20,20));
                removeDetachedCloth = false;
                for (int tick=0; tick<110; tick++) StepCloth(.02f);
                removeDetachedCloth = true;
                var sim = drop.simulation;
                float min = float.PositiveInfinity, max = float.NegativeInfinity;
                for (int i=0; i<sim.Count; i++)
                {
                    float y = sim.Position(i).y / wc.voxelSize;
                    min = Mathf.Min(min,y);
                    max = Mathf.Max(max,y);
                }
                landed = clothSheets.Count==1 && sim.Count==144 && sim.BrokenLinks==0 && sim.Holes==0 &&
                    min>=3.12f && min<3.2f && max<8f;
                var cell = Vector3Int.FloorToInt(sim.Position(0)/wc.voxelSize);
                drop.water[0] = LiquidMix.Pure(fix.idWater,.005f);
                CreateSolidCell(cell);
                for (int d=0; d<6; d++) CreateSolidCell(cell + new Vector3Int(DX[d],DY[d],DZ[d]));
                detachedClothLifetime = 0;
                StepCloth(.02f);
                bool waiting = sim.Holes==sim.Count && !drop.renderer.enabled && drop.water[0].Total==.005f;
                report.AppendLine("Штора, немедленная уборка и сохранение воды без места для слива => " +
                    (waiting ? "PASS" : "FAIL"));
                int drain = w.Idx(cell.x,cell.y,cell.z);
                ops.Clear(drain);
                StepCloth(.02f);
                report.AppendLine("Штора, возврат впитанной воды в освободившуюся клетку => " +
                    (clothSheets.Count==0 && w.g[drain]==fix.idWater && Mathf.Abs(w.mass[drain]-.005f)<1e-6f ? "PASS" : "FAIL"));
            }
            report.AppendLine("Штора 24 × 6: падение на пол без разрыва и проваливания => " + (landed ? "PASS" : "FAIL"));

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
            int linen = lib.materials.Count;
            lib.materials.Add(new MatDef { id=linen, name="Лён", kind=MatKind.Cloth });
            rule.sets[0].results[0] = new CellRules.RuleResult { material="Лён" };
            engine = Build();
            var swap = engine.Apply(origin,-1,0,20,true,ref held,ref state,1,5);
            report.AppendLine("Ткань: замена материала куба реакцией => " +
                (swap==StoredReaction.Outcome.Changed && engine.ResultMaterial==linen ? "PASS" : "FAIL"));
        }
        finally { if (Application.isPlaying) Destroy(lib); else DestroyImmediate(lib); }
    }

    static void TestCloth(StringBuilder report)
    {
        ClothSimulation Grid(int width,int height,float size,Vector3 origin)
        {
            var c = new BlockModel.ClothDefinition { width=width, height=height };
            var blocks = c.Generate(new MatDef { kind=MatKind.Cloth, size=1 });
            return new ClothSimulation(c,blocks,new MatDef[blocks.Count],size,Quaternion.identity,origin-blocks[0].Box.center*size);
        }
        {
            var serial=Grid(19,24,.25f,Vector3.zero);
            var parallel=Grid(19,24,.25f,Vector3.zero);
            bool same=serial.Count>=192;
            float maxDelta=0;
            var fabric=new MatDef {kind=MatKind.Cloth,clothStretch=.15f,clothStiffness=.8f};
            for(int i=0;i<serial.Count;i++)
            {
                serial.SetMaterial(i,fabric);
                parallel.SetMaterial(i,fabric);
            }
            Vector3 Project(int index,Vector3 p,Vector3 old) => new Vector3(p.x,Mathf.Max(-5,p.y),p.z);
            for(int tick=0;tick<24;tick++)
            {
                if(tick==5){serial.Tear(95);parallel.Tear(95);}
                if(tick==10){serial.Impulse(231,Vector3.forward);parallel.Impulse(231,Vector3.forward);}
                serial.Step(.02f,Vector3.down*10,6,voxelCollision:Project);
                parallel.Step(.02f,Vector3.down*10,6,voxelCollision:Project,nodeWorkers:4);
                same &= serial.BrokenLinks==parallel.BrokenLinks && serial.Holes==parallel.Holes;
                for(int i=0;i<serial.Count;i++)
                    maxDelta=Mathf.Max(maxDelta,Vector3.Distance(serial.Position(i),parallel.Position(i)));
            }
            // Mono и Burst округляют промежуточные значения по-разному.
            // Для узлов допускаем до 1 мм, число разрывов проверяем точно.
            same &= maxDelta<=.001f;
            report.AppendLine($"Одиночное полотно, узлы и разрывы с Burst (дельта {maxDelta:G5}) => "+(same?"PASS":"FAIL"));
        }
        float Drift(float response)
        {
            var sim = Grid(3,3,1,Vector3.zero);
            var material = new MatDef { kind = MatKind.Cloth, currentResponse = response };
            for (int i=0; i<sim.Count; i++) sim.SetMaterial(i,material);
            for (int i = 0; i < sim.Count; i++)
                sim.SetFluid(i,1,1,1,4,Vector3.forward * 3);
            sim.Step(.02f,Vector3.zero,3);
            return sim.Position(7).z - sim.Position(1).z;
        }
        report.AppendLine("Течение: отклик ткани и нулевой коэффициент => " +
            (Drift(1) > 0 && Drift(0) == 0 ? "PASS" : "FAIL"));
        var cloth = Grid(6,5,.25f,new Vector3(0,2,0));
        var dry = Grid(3,3,1,Vector3.zero);
        var wet = Grid(3,3,1,Vector3.zero);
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
        dry.ResolveContacts();
        wet.ResolveContacts();
        report.AppendLine("Ткань: разделение двух полотен => " +
            (Vector3.Distance(dry.Position(4), wet.Position(4)) >= .0999f ? "PASS" : "FAIL"));
        dry.SetMaterial(4,new MatDef { kind = MatKind.Cloth, clothStretch = .1f });
        dry.Impulse(4, Vector3.forward * 2);
        dry.Step(.02f, Vector3.zero, 2);
        report.AppendLine("Ткань: разрыв при растяжении => " + (dry.BrokenLinks > 0 && dry.Holes == 0 ? "PASS" : "FAIL"));
        var strips = Grid(3,5,1,Vector3.zero);
        for (int i=9; i<12; i++) strips.Tear(i);
        bool separate = !strips.RemoveDetached(.02f,.03f);
        for (int i=3; i<6; i++) strips.Tear(i);
        separate &= strips.RemoveDetached(.02f,.03f) && strips.Torn(12) && !strips.Torn(6);
        separate &= strips.RemoveDetached(.02f,.03f) && strips.Torn(6) && strips.Holes==12;
        report.AppendLine("Ткань, независимые сроки удаления оторванных полос => " + (separate ? "PASS" : "FAIL"));
        Vector3 pin = cloth.Position(0);
        Vector3 Floor(Vector3 p, Vector3 old) { p.y = Mathf.Max(1.1f, p.y); return p; }
        for (int i = 0; i < 120; i++) cloth.Step(.02f, new Vector3(2f, -9.81f, 0f), 8, Floor);
        bool stable = cloth.Position(0) == pin;
        for (int i = 0; i < cloth.Count; i++)
        {
            Vector3 p = cloth.Position(i);
            stable &= p.y >= 1.099f && !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z);
            if (i % 6 != 0)
                stable &= Vector3.Distance(p, cloth.Position(i - 1)) < .34f;
        }
        for (int x = 0; x < 6; x++) cloth.SetPinned(x, false);
        for (int i = 0; i < 20; i++) cloth.Step(.02f, Vector3.down * 9.81f, 8);
        bool falls = cloth.Position(0).y < pin.y - .1f;
        report.AppendLine("Ткань: закрепление, длины, пол и освобождение => " + (stable && falls ? "PASS" : "FAIL"));
    }
}
