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
            Walk(p, vs, 225, 1f, false);
            bool ok = p.pos.x / vs > 75f && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P2 Ходьба 3,75 с через x=32 и x=64: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 75), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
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
        OverlapTests(sb,fix,vs);
        ClimbTests(sb,fix,vs);
        Controls(sb,fix,vs);
        Stances(sb,fix,vs);
        Framing(sb,fix);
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
            Walk(p,vs,49,1,false);
            bool crossed = p.pos.y==4*vs && p.pos.x>39*vs;
            Walk(p,vs,60,1,false);
            sb.AppendLine("Куст пропускает с замедлением, ствол дерева останавливает => "+
                (slow && crossed && p.pos.x>42*vs && p.pos.x<46*vs ? "PASS":"FAIL"));
            p.Dispose();
        }
    }

    static void OverlapTests(StringBuilder log, TestFixture fix, float vs)
    {
        var e = fix.Make(32,32,32);
        var start = new Vector3(16.5f,4,16.5f)*vs;
        var p = new PlayerController(e.w,fix.reg) { pos=start, height=12*vs, radius=2.5f*vs };
        void Stone(int x,int y,int z) => e.ops.Create(e.w.Idx(x,y,z),fix.idStone);
        try
        {
            for (int x=0; x<32; x++)
            for (int z=0; z<32; z++)
            {
                Stone(x,3,z);
                Stone(x,20,z);
            }
            p.Step(0,0,vs,0,0,false);
            Stone(16,4,16);
            p.Step(.02f,0,vs,0,0,false);
            bool step = p.pos == start + Vector3.up*vs && p.Fits(p.pos,vs);
            p.pos = start;
            Stone(16,16,16);
            Walk(p,vs,4,0,false);
            log.AppendLine("Одна клетка под ногами, шаг только при свободном потолке => " +
                (step && p.pos.y == start.y && p.Fits(p.pos,vs) ? "PASS" : "FAIL"));
            e.ops.Clear(e.w.Idx(16,4,16));
            e.ops.Clear(e.w.Idx(16,16,16));

            // Плита перекрывает всё сечение корпуса. Справа вплотную стена.
            p.pos = start;
            for (int x=14; x<=18; x++)
            for (int z=14; z<=18; z++) Stone(x,14,z);
            for (int y=4; y<20; y++) Stone(19,y,16);
            Walk(p,vs,45,1,true);
            bool held = p.pos == start;
            Walk(p,vs,24,-1,false);
            bool outLeft = p.pos.x+p.radius <= 14*vs && p.pos.y == start.y && p.Fits(p.pos,vs);
            Walk(p,vs,40,1,false);
            log.AppendLine("Под плитой нельзя пройти в стену или вверх, можно выйти вбок, обратно плита не пускает => " +
                (held && outLeft && p.pos.x+p.radius <= 14*vs && p.Fits(p.pos,vs) ? "PASS" : "FAIL"));

            p.pos = start + Vector3.up*3*vs;
            Walk(p,vs,30,0,false);
            log.AppendLine("Плита в корпусе не служит опорой в воздухе => " + (p.pos.y == start.y ? "PASS" : "FAIL"));
        }
        finally { p.Dispose(); }
    }

    static void Controls(StringBuilder log, TestFixture fix, float vs)
    {
        var e=FlatWorld(fix,64,8);
        // Нестандартная база и разная комплекция при одном и том же ID двора 0.
        var hero=new PlayerController(e.w,fix.reg,vitals:new VitalSettings {walkSpeed=3.6f},cameraTarget:true);
        try
        {
            foreach(var (build,pace) in new[]{(ResidentLook.Build.М1,3.9f),(ResidentLook.Build.Ж2,3.6f),(ResidentLook.Build.М3,3.15f)})
            {
                var resident=new VillagePopulation.Resident {look=new ResidentLook {build=build}};
                hero.SetResident(resident,null,5,vs);
                hero.Respawn(vs);
                hero.pos=new Vector3(20,4,32)*vs;
                hero.Step(0,0,vs,0,0,false);
                Check(Mathf.Abs(hero.walkSpeed-pace)<.0001f,"комплекция "+build);
                for(int i=0;i<15;i++) hero.Step(1f/60,0,vs,1,0,false,sprint:true);
                float from=hero.pos.x;
                for(int i=0;i<30;i++) hero.Step(1f/60,0,vs,1,0,false,sprint:true);
                Check(Mathf.Abs(hero.pos.x-from-.5f*1.6f*pace)<.001f,"бег после возрождения "+build);
            }
            log.AppendLine("PASS Скорость игрока из параметров, три комплекции и бег после возрождения");
        }
        finally { hero.Dispose(); }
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
                Check(Mathf.Abs((stop-start).magnitude-3.83f)<.002f,"разгон по диагонали "+fps);
                for(int i=0;i<fps/3;i++) p.Step(dt,0,vs,0,0,false);
                Check(Mathf.Abs((p.pos-stop).magnitude-.12f)<.002f,"торможение "+fps);

                Start(20,4);
                start=p.pos;
                for(int i=0;i<fps;i++) p.Step(dt,0,vs,1,1,false,sprint:true);
                Check(Mathf.Abs((p.pos-start).magnitude-5.9648f)<.002f && !p.Dodging,"бег по диагонали "+fps);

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

    static void Stances(StringBuilder log,TestFixture fix,float vs)
    {
        var e=FlatWorld(fix,64,12);
        for(int x=20;x<=30;x++)
        for(int z=24;z<40;z++) e.ops.Create(e.w.Idx(x,13,z),fix.idStone);
        var p=new PlayerController(e.w,fix.reg,cameraTarget:true) { height=12*vs,radius=2.5f*vs };
        void Check(bool ok,string reason)
        {
            if(!ok) throw new System.Exception("Стойка: "+reason);
        }
        try
        {
            foreach(int fps in new[]{30,60,120})
            {
                float dt=1f/fps;
                void Move(int frames,float x,float z,bool crouch=false,bool sprint=false)
                {
                    for(int i=0;i<frames;i++)
                    {
                        p.Step(dt,0,vs,x,z,false,sprint:sprint,crouch:crouch);
                        Check(p.Fits(p.pos,vs),"пересечение корпуса");
                    }
                }
                p.Respawn(vs);
                p.pos=new Vector3(15,4,32)*vs;
                p.Step(0,0,vs,0,0,false);
                Move(fps/2,1,0);
                Check(p.pos.x+p.radius<=20*vs+.0001f,"стоя под балку");
                float start=p.pos.x;
                Move(fps,1,0,true,true);
                Check(Mathf.Abs(p.Bounds.size.y-8.4f*vs)<.001f && Mathf.Abs(p.Bounds.min.y-4*vs)<.001f &&
                    p.CameraTarget().y<10*vs && p.pos.x>23*vs && p.pos.x-start<3,"присед и скорость");
                Move(fps/2,0,0);
                p.Step(dt,0,vs,0,0,true,dodge:true);
                Check(p.Crouching && !p.Dodging && p.Grounded && p.Fits(p.pos,vs),"подъём под низким потолком");
                Move(2*fps,1,0);
                Check(!p.Crouching && p.height==12*vs && p.pos.x>33*vs,
                    $"выход из-под балки при {fps} кадрах/с, x={p.pos.x/vs:F2}, рост={p.height/vs:F2}");
                p.pos=new Vector3(60,4,32)*vs;
                Move(fps/2,1,0);
                Check(p.WallNormal==Vector3.left && p.pos.x+p.radius<=64*vs+.001f,"вход в укрытие");
                float x=p.pos.x;
                Move(fps/2,1,1,true);
                Check(Mathf.Abs(p.pos.x-x)<.001f && p.pos.z>35*vs && p.Crouching,"приставной шаг вдоль стены");
                Move(fps/4,-1,0);
                Check(p.WallNormal==default && p.pos.x<x-.3f,"выход из укрытия");
                Move(fps/2,1,0);
                p.Step(dt,0,vs,0,0,true);
                Check(p.WallNormal==default && !p.Grounded,"прыжок от стены");
            }
            p.Respawn(vs);
            p.pos=new Vector3(61.5f,4,32)*vs;
            p.Step(0,0,vs,0,0,false);
            p.Step(.02f,0,vs,1,0,false);
            Check(p.WallNormal==Vector3.left,"опора");
            for(int y=4;y<16;y++)
            for(int z=28;z<=36;z++) e.ops.Clear(e.w.Idx(64,y,z));
            p.Step(.02f,0,vs,1,0,false);
            Check(p.WallNormal==default && p.pos.x>61.5f*vs,"разрушение стены");
            log.AppendLine("PASS Присед под балкой, укрытие, боковой шаг, прыжок и разрушение опоры при 30/60/120 кадрах/с");
        }
        finally { p.Dispose(); }
    }

    static void Framing(StringBuilder log,TestFixture fix)
    {
        var camera = new GameObject("Проверка обзора").AddComponent<Camera>();
        camera.enabled = false;
        // Пиксельный допуск обратной проекции не должен зависеть от размера окна Game.
        camera.pixelRect = new Rect(0,0,1280,720);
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
                Check(Vector2.Distance(at,Frame(false,default))<.001f && !view.Aiming,"возврат после наведения");

                Vector2 Aim(bool exact,Vector2 delta,float dt)
                {
                    view.FramePlayer(.42f,.08f,exact,delta,dt,true);
                    view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,dt);
                    return camera.ScreenToViewportPoint(view.AimPoint);
                }
                view.Turn(20,.18f);
                var start=Aim(false,default,1);
                Check(Mathf.Abs(view.yaw-140.6f)<.001f && Mathf.Abs(start.x-.5f)<.001f,"поворот мышью");
                var near=Aim(false,Vector2.down*camera.pixelHeight*.1f,.016f);
                Check(near.y<start.y && near.y>.42f && Vector2.Distance(Aim(true,default,.016f),near)<.001f,
                    "дальность и вход в Q без скачка");
                var free=Aim(true,new Vector2(camera.pixelWidth,-camera.pixelHeight),1);
                Check(free.x>.9f && free.y<.1f && view.Aiming,"Q в сторону и назад");
                var ahead=Aim(false,default,.016f);
                Vector2 pivot=camera.WorldToViewportPoint(hero);
                Check(!view.Aiming && Mathf.Abs(ahead.x-pivot.x)<.001f && ahead.y>pivot.y+.07f,
                    "сразу вперёд после Q, пока кадр возвращается");
            }
            var initial=view.dist;
            view.Zoom(1);
            Check(view.dist<initial,"приближение колёсиком");
            view.Zoom(-1);
            Check(Mathf.Approximately(view.dist,initial),"возврат масштаба");
            view.pitch=90;
            view.ResetView();
            Vector2 KickFrame(int steps)
            {
                view.FramePlayer(.42f,.08f,false,default,0,true);
                view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,0);
                view.Recoil(CameraController.Heading(view.yaw),1);
                for(int i=0;i<steps;i++)view.FramePlayer(.42f,.08f,false,default,.04f/steps,true);
                view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,.04f);
                return camera.WorldToViewportPoint(hero);
            }
            var kick=KickFrame(1);
            view.ResetView();
            Check(kick.y>.43f && Vector2.Distance(kick,KickFrame(4))<.0001f,"отдача камеры при разном FPS");
            view.FramePlayer(.42f,.08f,false,default,.38f,true);
            view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,.38f);
            Check(Mathf.Abs(camera.WorldToViewportPoint(hero).y-.42f)<.0001f,"возврат камеры после выстрела");
            log.AppendLine("PASS Камера, края экрана, точка выстрела и видимость стрелка в двух проекциях");

            var host=new GameObject("Проверка радиуса симуляции");
            host.SetActive(false);
            try
            {
                var world=host.AddComponent<WorldController>();
                var env=fix.Make(416,16,416);
                var w=env.w;
                w.SetWindow(237,243);
                var scheduler=new SimScheduler(env.ctx);
                float available=WorldController.WindowRadiusCells(w,hero,.25f,1);
                Check(available==175 && WorldController.WindowRadiusCells(w,hero+Vector3.right*8,.25f,1)==159,
                    "граница с учётом замороженного кольца и задержки сдвига");
                Check(world.FullRadiusFor(114)==9 && world.FullRadiusFor(112)==8,"запас до округления");
                camera.fieldOfView=60;
                float previous=0;
                foreach (float aspect in new[]{4f/3,16f/9,21f/9,32f/9})
                {
                    camera.aspect=aspect;
                    camera.orthographic=false;
                    view.ResetView();
                    view.pitch=74;
                    view.dist=30;
                    view.FramePlayer(.42f,.08f,false,default,1);
                    view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,1);
                    var floor=new Vector3(hero.x,0,hero.z);
                    float radius=view.GroundRadiusCells(floor,.25f);
                    Check(radius>previous,"рост радиуса при расширении кадра");
                    previous=radius;
                    foreach (bool ortho in new[]{false,true})
                    foreach (float angle in new[]{0f,35f,147f})
                    {
                        camera.orthographic=ortho;
                        view.yaw=angle;
                        view.dist=120;
                        view.FramePlayer(.42f,.08f,true,new Vector2(camera.pixelWidth,camera.pixelHeight),1);
                        view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,1,available/world.autoRadiusScale);
                        int full=world.FullRadiusFor(view.GroundRadiusCells(floor,.25f));
                        scheduler.Update(1,4000,4096,full,32,true,false);
                        for (int i=0;i<4;i++)
                        {
                            var ray=camera.ViewportPointToRay(new Vector3(i&1,i>>1,0));
                            Check(ray.direction.y<0,"луч направлен в мир");
                            Vector3 point=ray.GetPoint(-ray.origin.y/ray.direction.y)/.25f;
                            float distance=(point-floor/.25f).magnitude;
                            // На больших мировых координатах погрешность ViewportPointToRay
                            // достигает нескольких сотых клетки. До кольца оставлена целая клетка.
                            Check(distance*1.125f<=available+.1f && full<=11,"угол с запасом внутри окна "+aspect);
                            int ch=w.Slot(Mathf.FloorToInt(point.x/16),0,Mathf.FloorToInt(point.z/16));
                            Check(w.chunkActive[ch] && !w.chunkReduced[ch],"дальний угол в Full "+aspect);
                        }
                    }
                }
                camera.orthographic=false;
                camera.aspect=16f/9;
                view.ResetView();
                float ZoomedDistance(float limit)
                {
                    view.FramePlayer(.42f,.08f,false,default,1);
                    view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,1,limit);
                    return Vector3.Distance(hero,camera.transform.position)/.25f;
                }
                float max=ZoomedDistance(available/world.autoRadiusScale);
                Check(max<120 && Mathf.Abs(ZoomedDistance(float.PositiveInfinity)-120)<.01f,
                    "восстановление выбранной дистанции после снятия ограничения");
                ZoomedDistance(available/world.autoRadiusScale);
                view.Zoom(1);
                Check(Mathf.Abs(ZoomedDistance(available/world.autoRadiusScale)-(max-5))<.01f,
                    "первое деление колеса сразу приближает камеру");
                log.AppendLine("PASS Радиус Full и зум с прицелом от 4:3 до 32:9, поворот и граница окна");

                var player = new PlayerController(w,fix.reg) { pos=hero };
                try
                {
                    float near=camera.nearClipPlane, far=camera.farClipPlane, zoom=view.dist;
                    view.ToggleFirstPerson(player);
                    view.Zoom(1);
                    view.Turn(0,.18f,100);
                    view.FramePlayer(.18f,.08f,true,Vector2.right*camera.pixelWidth,1,true);
                    view.Follow(player.CameraTarget(),.25f,CameraController.HeightMode.Damped,0,.4f,1,available/world.autoRadiusScale);
                    Vector2 aim=camera.ScreenToViewportPoint(view.AimPoint);
                    Check(player.HiddenFromPlayer && camera.transform.forward.y>0 &&
                        Vector3.Distance(camera.transform.position,hero+Vector3.up*(player.height*.9f))<.001f &&
                        Vector2.Distance(aim,new Vector2(.5f,.5f))<.001f,"взгляд от первого лица и центр прицела");
                    Check(world.FullRadiusFor(view.GroundRadiusCells(hero,.25f))==11 &&
                        camera.farClipPlane<available*.25f,"горизонт в пределах активного окна");
                    float savedAspect=camera.aspect;
                    float savedYaw=view.yaw;
                    var corners=new Vector3[4];
                    foreach(float screen in new[]{1.49f,16f/9,32f/9})
                    foreach(float angle in new[]{0,30,-30,89,-89})
                    {
                        camera.aspect=screen;
                        view.Turn(13,1,180);
                        view.Turn(0,1,-89-angle);
                        view.Follow(player.CameraTarget(),.25f,CameraController.HeightMode.Direct,0,0,1,
                            available/world.autoRadiusScale,available);
                        Check(world.FullRadiusFor(view.GroundRadiusCells(hero,.25f))==11,
                            "расширение вида не увеличивает радиус симуляции");
                        // При координатах за 1000 и near=.03 обратная проекция
                        // из мирового пространства теряет до трети клетки.
                        camera.CalculateFrustumCorners(new Rect(0,0,1,1),1,Camera.MonoOrStereoscopicEye.Mono,corners);
                        foreach(var corner in corners)
                        {
                            var delta=camera.transform.TransformVector(corner*camera.farClipPlane)+
                                (camera.transform.position-hero);
                            Check(Mathf.Max(Mathf.Abs(delta.x),Mathf.Abs(delta.z))<=available*.25f+.001f,
                                "дальний угол первого лица в окне");
                        }
                    }
                    camera.aspect=savedAspect;
                    view.yaw=savedYaw;
                    view.Turn(0,1,-89);
                    view.Follow(player.CameraTarget(),.25f,CameraController.HeightMode.Direct,0,0,1,
                        available/world.autoRadiusScale,available);
                    var direction=CameraController.Heading(savedYaw);
                    Check(view.OffscreenAhead(hero+direction*(camera.farClipPlane+2),hero) &&
                        !view.OffscreenAhead(hero-direction*60,hero),"огонь из-за дальней плоскости спереди");
                    view.ToggleFirstPerson(player);
                    Check(!player.HiddenFromPlayer && camera.nearClipPlane==near && camera.farClipPlane==far &&
                        view.dist==zoom && Mathf.Abs(ZoomedDistance(available/world.autoRadiusScale)-(max-5))<.01f,
                        "возврат вида сверху");
                    log.AppendLine("PASS Переключение камеры от первого лица и обратно");
                }
                finally { view.ResetView(); player.Dispose(); }

                var model=BlockModelExample.Create(null);
                var visible=new PlayerController(w,fix.reg,model,.3f,5,cameraTarget:true) { pos=hero };
                try
                {
                    var actor=visible.Actor;
                    var head=actor.Joint(model.rig.head).GetComponentInChildren<Renderer>(true);
                    var normal=head.shadowCastingMode;
                    view.ToggleFirstPerson(visible);
                    Check(actor.EyeView && !visible.HiddenFromPlayer &&
                        head.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly,
                        "видны тело и оружие, скрыта голова");
                    view.Turn(0,1,-89);
                    view.Recoil(Vector3.up,1);
                    view.FramePlayer(.24f,.08f,false,default,.016f,true);
                    view.Follow(hero,.25f,CameraController.HeightMode.Direct,0,0,.016f,available);
                    Vector3 eyes=camera.transform.position-hero;
                    var ahead=CameraController.Heading(view.yaw);
                    Check(!view.OffscreenAhead(hero+ahead*6,hero) &&
                        view.OffscreenAhead(hero+ahead+Vector3.Cross(Vector3.up,ahead)*9,hero),
                        "взгляд на ноги не отменяет прицеливание стрелка впереди");
                    eyes.y=0;
                    Check(eyes.magnitude<=visible.radius &&
                        Vector2.Distance(camera.ScreenToViewportPoint(view.AimPoint),new Vector2(.5f,.5f))<.001f,
                        "взгляд вниз внутри коллизии и центр при отдаче");
                    view.ResetView();
                    Check(!actor.EyeView && !visible.HiddenFromPlayer && head.shadowCastingMode==normal,
                        "голова и тени восстановлены после O");
                    log.AppendLine("PASS Тело от первого лица, взгляд вниз и возврат головы");
                }
                finally
                {
                    view.ResetView();
                    visible.Dispose();
                    Object.Destroy(model.attachments[0].mounted);
                    Object.Destroy(model);
                }
            }
            finally { Object.Destroy(host); }
        }
        finally { Object.Destroy(camera.gameObject); }
    }

    static void ClimbTests(StringBuilder log,TestFixture fix,float vs)
    {
        bool Run(int height, bool fence=false, bool roof=false, float jump=6.7f, int fps=60,float yaw=90)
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
                p.Step(1f/fps,yaw,vs,0,caught ? 0 : 1,true);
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
        bool angles=Run(12,true,yaw:6) && Run(12,true,yaw:174) && Run(15,yaw:45);
        log.AppendLine("Перелезание вдоль забора с двух сторон и по диагонали => "+(angles?"PASS":"FAIL"));

        (float distance,bool caught) Jump(int fps,bool sprint,int wall=0,bool slope=false)
        {
            const int edge=56;
            var e=fix.Make(88,64,16);
            for(int x=0;x<88;x++)
            for(int z=0;z<16;z++)
            {
                e.ops.Create(e.w.Idx(x,3,z),fix.idStone);
                if(x<edge)continue;
                int top=4+wall+(slope?(x-edge)/2:0);
                for(int y=4;y<top;y++)e.ops.Create(e.w.Idx(x,y,z),fix.idStone);
            }
            var p=new PlayerController(e.w,fix.reg,cameraTarget:true)
                {pos=new Vector3(20,4,8)*vs,height=14*vs,radius=3*vs};
            try
            {
                p.Step(0,90,vs,0,0,false);
                for(int i=0;i<2*fps && p.pos.x<(edge-9)*vs;i++)
                    p.Step(1f/fps,90,vs,0,1,false,sprint:sprint);
                float start=p.pos.x;
                bool caught=false;
                for(int i=0;i<fps*2;i++)
                {
                    // Shift отпущен после толчка. В воздухе не отнимаем разбег.
                    p.Step(1f/fps,90,vs,0,caught?0:1,true,sprint:i==0 && sprint);
                    caught|=p.Climbing;
                    if(!p.Fits(p.pos,vs))throw new System.Exception("Корпус вошёл в склон");
                    if(i>0 && !p.Climbing && (p.pos.y<=4*vs || caught))break;
                }
                return (p.pos.x-start,caught && p.pos.x>=edge*vs && p.pos.y>=(4+wall)*vs);
            }
            finally {p.Dispose();}
        }
        foreach(int fps in new[]{30,60,120})
        {
            float walk=Jump(fps,false).distance,run=Jump(fps,true).distance;
            bool roof=Jump(fps,true,31,true).caught;
            bool safe=!Jump(fps,false,31).caught && !Jump(fps,true,41).caught;
            log.AppendLine($"Прыжок при {fps} кадрах/с • шаг {walk:F2} м, разбег {run:F2} м, скат {roof}, предел {safe} => "+
                (run>walk*1.6f && roof && safe?"PASS":"FAIL"));
        }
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
