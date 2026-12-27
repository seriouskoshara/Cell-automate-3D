using System.Text;
using UnityEngine;

// Персонаж (4c-0): падение, ходьба через чанки, стена и ступеньки.
public static class PlayerTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        float vs = 0.25f;

        {
            var e = fix.Make(16,16,16);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(6.5f, 4f, 6.5f) * vs;
            int center = e.w.Idx(6,6,6);
            e.ops.Create(center, fix.idWater);
            e.w.current.Record(e.w.Idx(5,6,6),center,.5f);
            Vector3 start = p.pos;
            p.Step(.02f,0,vs,0,0,false);
            bool drift = p.pos.x > start.x && p.pos.z == start.z;
            sb.AppendLine("Персонаж: снос потоком без ввода => " + (drift ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P1: падает и встаёт на пол
        {
            var e = FlatWorld(fix, 0, 0);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 12f * vs, 32.5f * vs);
            Walk(p, vs, 120, 0f, false);
            bool ok = Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P1 Падение на пол: высота " + p.pos.y.ToString("F3") + " (ожидается " + (4f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P2: ходьба через границы чанков по X
        {
            var e = FlatWorld(fix, 0, 0);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 180, 1f, false);
            bool ok = p.pos.x / vs > 75f && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P2 Ходьба 3 с через x=32 и x=64: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 75), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P3: стена высотой 10
        {
            var e = FlatWorld(fix, 50, 10);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 50f * vs && p.pos.x > 45f * vs;
            sb.AppendLine("P3 Стена: клетка X " + (p.pos.x / vs).ToString("F1") + " (между 45 и 50) => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P4: ступенька в 1 воксель берётся без прыжка
        {
            var e = FlatWorld(fix, 40, 1);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x > 45f * vs && Mathf.Abs(p.pos.y - 5f * vs) < 0.01f;
            sb.AppendLine("P4 Ступенька 1 воксель: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (ожидается " + (5f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P5: ступенька в 2 вокселя без прыжка не берётся
        {
            var e = FlatWorld(fix, 40, 2);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 40f * vs && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P5 Ступенька 2 вокселя без прыжка: клетка X " + (p.pos.x / vs).ToString("F1") + " (< 40), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P6: с прыжком ступеньку в 2 вокселя берёт
        {
            var e = FlatWorld(fix, 40, 2);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, true);
            bool ok = p.pos.x > 45f * vs && p.pos.y >= 6f * vs - 0.01f;
            sb.AppendLine("P6 Ступенька 2 вокселя с прыжком: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (>= " + (6f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }
        ClimbTests(sb,fix,vs);
        Controls(sb,fix,vs);
        Framing(sb);
        {
            var e=FlatWorld(fix,0,0);
            var trees=new TreeGenerator(fix.seed,8,18,17,e.w,e.ops);
            trees.Shrub(new Vector3Int(32,3,32),9);
            trees.Grow(new Vector3Int(46,3,32),TreeGenerator.Kind.Orchard,24,3,6,5);
            e.sim.Step();
            var p=new PlayerController(e.w,fix.reg) { pos=new Vector3(32.5f,4,32.5f)*vs };
            float start=p.pos.x;
            Walk(p,vs,1,1,false);
            bool slow=Mathf.Abs(p.pos.x-start-p.walkSpeed*.55f/60)<.001f;
            Walk(p,vs,39,1,false);
            bool crossed = p.pos.y==4*vs && p.pos.x>39*vs;
            Walk(p,vs,60,1,false);
            sb.AppendLine("Куст пропускает с замедлением, ствол дерева останавливает => "+
                (slow && crossed && p.pos.x>42*vs && p.pos.x<46*vs ? "PASS":"FAIL"));
            p.Dispose();
        }
    }

    static void Controls(StringBuilder log, TestFixture fix, float vs)
    {
        var e=FlatWorld(fix,64,8);
        var p=new PlayerController(e.w,fix.reg,cameraTarget:true);
        void Check(bool value,string label)
        {
            if (!value) throw new System.Exception("Управление: "+label);
        }
        void Start(float x,float y)
        {
            p.Respawn(vs);
            p.pos = new Vector3(x,y,32)*vs;
            p.Step(0,0,vs,0,0,false);
        }
        try
        {
            Check(!p.PressShift(1) && p.PressShift(1.2) && !p.PressShift(1.3),"пара и третье нажатие");
            Check(!p.PressShift(1.61),"слишком медленное второе нажатие");
            p.CancelShiftTap();
            Check(!p.PressShift(1.7),"отмена первого нажатия");
            foreach (int fps in new[] {30,60,120})
            {
                float dt=1f/fps;
                Start(20,4);
                var start=p.pos;
                for(int i=0;i<fps;i++) p.Step(dt,0,vs,1,1,false);
                var stop=p.pos;
                Check(Mathf.Abs((stop-start).magnitude-4.7875f)<.002f,"разгон по диагонали "+fps);
                for(int i=0;i<fps/3;i++) p.Step(dt,0,vs,0,0,false);
                Check(Mathf.Abs((p.pos-stop).magnitude-.15f)<.002f,"торможение "+fps);

                Start(20,4);
                start=p.pos;
                for(int i=0;i<fps;i++) p.Step(dt,0,vs,1,1,false,sprint:true);
                Check(Mathf.Abs((p.pos-start).magnitude-7.456f)<.002f && !p.Dodging,"бег по диагонали "+fps);

                Start(20,4);
                start=p.pos;
                p.Step(dt,0,vs,1,1,false,dodge:true);
                Check(p.Dodging && p.DodgeReady<.01f,"старт уклонения");
                for(int i=1;i<fps/2;i++) p.Step(dt,90,vs,0,0,false,dodge:true);
                var diagonal=new Vector3(1,0,1).normalized;
                Check(!p.Dodging && Vector3.Distance(p.pos-start,diagonal*3.5f)<.002f,
                    "направление, дальность и задержка уклонения "+fps);
                for(int i=0;i<fps;i++) p.Step(dt,90,vs,0,0,false);
                start=p.pos;
                p.Step(dt,90,vs,0,0,false,dodge:true);
                Check(p.Dodging && p.pos.x<start.x,"отскок без WASD");
                Start(20,4);
                p.dodgeDistance=5;
                start=p.pos;
                p.Step(dt,0,vs,1,0,false,dodge:true,sprint:true);
                p.dodgeDistance=PlayerController.DefaultDodgeDistance;
                for(int i=1;i<fps/2;i++) p.Step(dt,0,vs,0,0,false,sprint:true);
                Check(Mathf.Abs(p.pos.x-start.x-5)<.002f,"настройка дальности фиксируется при старте "+fps);
                Start(60,4);
                for(int i=0;i<fps/3;i++) p.Step(dt,0,vs,1,0,false,dodge:i==0);
                Check(p.pos.x+p.radius<=64*vs+.0001f && p.Fits(p.pos,vs),"уклонение у стены");
                Start(32,10);
                p.Step(dt,0,vs,1,0,false,dodge:true);
                Check(!p.Dodging && p.DodgeReady==1,"уклонение в воздухе");

                Start(63,12);
                for(int i=0;i<fps && p.pos.y>=12*vs;i++) p.Step(dt,0,vs,-1,0,false);
                Check(p.pos.y<12*vs,"сход с уступа "+fps);
                float edge=p.pos.y;
                p.Step(dt,0,vs,-1,0,true);
                Check(p.pos.y>edge,"прыжок после схода "+fps);
                for(int i=0;i<fps*2;i++) p.Step(dt,0,vs,0,0,true);
                Check(p.pos.y==4*vs,"нет автопрыжка "+fps);

                Start(32,8);
                for(int i=0;i<fps && p.pos.y>5*vs;i++) p.Step(dt,0,vs,0,0,false);
                p.Step(dt,0,vs,0,0,false,pressed:true);
                for(int i=0;i<fps/5;i++) p.Step(dt,0,vs,0,0,false);
                Check(p.pos.y>6*vs,"короткий клик перед приземлением "+fps);
            }
            log.AppendLine("PASS Разгон, остановка, диагональ, край и буфер прыжка при 30/60/120 кадрах/с");
            log.AppendLine("PASS Бег, двойной Shift, дальность рывка, поворот камеры, отскок назад, стена и задержка при 30/60/120 кадрах/с");
        }
        finally { p.Dispose(); }
    }

    static void Framing(StringBuilder log)
    {
        var camera = new GameObject("Проверка обзора").AddComponent<Camera>();
        camera.enabled = false;
        var view = new CameraController(camera);
        var hero = new Vector3(1000,10,1024);
        void Check(bool value,string label)
        {
            if (!value) throw new System.Exception("Камера: "+label);
        }
        Vector2 Frame(bool aim,Vector2 delta,float dt=1)
        {
            view.FramePlayer(.24f,.08f,aim,delta,dt);
            view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,dt);
            return camera.WorldToViewportPoint(hero);
        }
        try
        {
            foreach (bool ortho in new[]{false,true})
            foreach (float pitch in new[]{90f,55f})
            {
                camera.orthographic=ortho;
                camera.orthographicSize=12;
                camera.aspect=16f/9;
                view.pitch=pitch;
                view.yaw=137;
                var at=Frame(false,default);
                Check(Vector2.Distance(at,new Vector2(.5f,.24f))<.001f,"высота игрока");
                var forward=CameraController.Heading(view.yaw);
                Check(!view.OffscreenAhead(hero+forward*4,hero) &&
                    view.OffscreenAhead(hero+forward*100,hero) &&
                    !view.OffscreenAhead(hero-forward*100,hero),"границы огня спереди");
                var radius=view.VisibleRadiusCells(.25f);
                Check(Vector2.Distance(at,Frame(true,default))<.001f,"нет сдвига в центре");
                var first=Frame(true,Vector2.right*camera.pixelWidth,.016f);
                var tip=view.AimPoint;
                var edge=Frame(true,default);
                Check(edge.x<first.x && first.x<at.x && edge.x>.4f && view.AimPoint==tip &&
                    view.VisibleRadiusCells(.25f)>radius,"плавный сдвиг вправо и неподвижный прицел");
                var ray=camera.ScreenPointToRay(tip);
                Check(Vector2.Distance(tip,camera.WorldToScreenPoint(ray.GetPoint(8)))<.2f,"точка выстрела");
                var corner=Frame(true,new Vector2(-camera.pixelWidth,camera.pixelHeight));
                Check(corner.x>.5f && corner.y>.13f && corner.y<.24f,"верхний левый угол");
                Check(Vector2.Distance(at,Frame(false,default))<.001f && !view.Aiming,"возврат после ПКМ");
            }
            log.AppendLine("PASS Камера, края экрана, точка выстрела и видимость стрелка в двух проекциях");
        }
        finally { Object.Destroy(camera.gameObject); }
    }

    static void ClimbTests(StringBuilder log,TestFixture fix,float vs)
    {
        bool Run(int height, bool fence=false, bool roof=false, float jump=6.7f, int fps=60)
        {
            var e=fix.Make(32,48,32);
            for (int x=0;x<32;x++)
            for (int z=0;z<32;z++)
            {
                e.ops.Create(e.w.Idx(x,3,z),fix.idStone);
                if (x==14 || x>14 && !fence)
                    for (int y=4;y<4+height;y++) e.ops.Create(e.w.Idx(x,y,z),fix.idStone);
                if (roof && x>=14) e.ops.Create(e.w.Idx(x,4+height+11,z),fix.idStone);
            }
            var p=new PlayerController(e.w,fix.reg,cameraTarget:true)
                { pos=new Vector3(10.5f,4,16)*vs, height=12*vs, radius=2.5f*vs, jumpSpeed=jump };
            p.Step(0,90,vs,0,0,false);
            bool caught=false, clear=true;
            for (int i=0;i<2*fps;i++)
            {
                p.Step(1f/fps,90,vs,0,caught ? 0 : 1,true);
                caught |= p.Climbing;
                clear &= p.Fits(p.pos,vs);
            }
            bool ok = caught && clear && !p.Climbing && (fence
                ? p.pos.x-p.radius>=15*vs && p.pos.y==4*vs
                : p.pos.x>=14*vs && p.pos.y==(4+height)*vs);
            p.Dispose();
            if (!clear || caught && !ok) throw new System.Exception("Небезопасный путь через препятствие");
            return ok;
        }
        log.AppendLine("Захват края на 15 клетках, предел прыжка, низкий потолок, узкий забор => "+
            (Run(15,fps:30) && Run(15,fps:120) && !Run(16) && !Run(15,jump:3) &&
            !Run(12,roof:true) && Run(12,fence:true) ? "PASS":"FAIL"));
    }

    // Пол: камень на y<4. Платформа высотой ph начинается с клетки px по X (ph = 0 - без платформы)
    static TestFixture.Env FlatWorld(TestFixture fix, int px, int ph)
    {
        var e = fix.Make(128, 64, 64);
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 128; x++)
            {
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
                if (ph > 0 && x >= px)
                    for (int y = 4; y < 4 + ph; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
            }
        return e;
    }

    static void Walk(PlayerController p, float vs, int frames, float mz, bool jump)
    {
        for (int f = 0; f < frames; f++) p.Step(1f / 60f, 90f, vs, 0f, mz, jump);
    }
}
