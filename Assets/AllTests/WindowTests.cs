using System;
using System.IO;
using System.Threading;
using System.Text;
using UnityEngine;

internal static class WindowTests
{
    static void Check(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Trees(TestFixture fix)
    {
        const byte wood=8,leaves=18,grass=17;
        var root=new Vector3Int(32,2,32);
        var col=new WorldColumn(6);
        foreach (var kind in new[]{TreeGenerator.Kind.Orchard,TreeGenerator.Kind.Broadleaf,TreeGenerator.Kind.Spruce})
        {
            var e=fix.Make(64,96,64);
            var w=e.w;
            bool garden=kind==TreeGenerator.Kind.Orchard;
            int height=garden ? 32 : 68;
            void Grow(TreeGenerator generator) =>
                generator.Grow(root,kind,height,garden ? 4 : 6,garden ? 6 : 8,garden ? 7 : 11);
            Grow(new TreeGenerator(fix.seed,wood,leaves,grass,w,e.ops));
            int top=0,spread=0;
            // Корень на пересечении четырёх колонок. Сравниваем с цельным деревом.
            for (int cz=3;cz>=0;cz--)
            for (int cx=3;cx>=0;cx--)
            {
                col.Reset(cx,cz);
                Array.Clear(col.ids,0,col.ids.Length);
                Grow(new TreeGenerator(fix.seed,wood,leaves,grass,col));
                for (int i=0;i<col.ids.Length;i++)
                {
                    int x=cx*16+(i&15),z=cz*16+((i>>4)&15),y=i>>8;
                    byte id=col.ids[i];
                    Check(id==w.g[w.Idx(x,y,z)],"Разрыв дерева на шве");
                    if (id==leaves) top=Math.Max(top,y-root.y);
                    if (id==wood) spread=Math.Max(spread,Math.Max(Math.Abs(x-root.x),Math.Abs(z-root.z)));
                }
            }
            Check(top==height && spread>=5 && w.g[w.Idx(root.x+1,root.y+2,root.z)]==wood,"Высота, ветви и толщина ствола");
            int count=fix.CountId(e,leaves);
            e.sim.Step();
            Check(fix.CountId(e,leaves)==count,"Крона потеряла листья сразу после генерации");

            var cells=new System.Collections.Generic.Queue<Vector3Int>();
            cells.Enqueue(root+Vector3Int.up);
            while (cells.Count!=0)
            {
                var p=cells.Dequeue();
                int index=w.Idx(p.x,p.y,p.z);
                if (w.g[index]!=wood) continue;
                e.ops.Clear(index);
                for (int d=0;d<6;d++) cells.Enqueue(p+new Vector3Int(Dirs.NX[d],Dirs.NY[d],Dirs.NZ[d]));
            }
            Check(fix.CountId(e,wood)==0,"Ветка оторвана от ствола");
        }
    }

    static void CameraTurn()
    {
        var planes = new VoxelRenderer.ChunkPlane[6];
        var camera = new Vector3(1024,35,1024);
        var clip = Matrix4x4.Perspective(57,1.78f,.1f,80) * Matrix4x4.Scale(new Vector3(1,1,-1));
        int direct=0, shadow=0, hidden=0;
        foreach (var sweep in new[]{Vector3.zero, new Vector3(.65f,-1,-.38f)})
        for (int yaw=0; yaw<360; yaw+=15)
        {
            var rotation=Quaternion.Euler(yaw%2==0 ? 90 : 65,yaw,0);
            var frustum=GeometryUtility.CalculateFrustumPlanes(clip * Matrix4x4.TRS(camera,rotation,Vector3.one).inverse);
            for (int i=0; i<planes.Length; i++) planes[i]=new VoxelRenderer.ChunkPlane(frustum[i],sweep);
            for (int x=-10;x<=10;x+=2)
            for (int z=-10;z<=10;z+=2)
            for (int y=0;y<12;y+=3)
            {
                var b=new Bounds(new Vector3(1026+4*x,2+4*y,1026+4*z),Vector3.one*4.5f);
                bool visible=VoxelRenderer.InView(planes,frustum,b,sweep,.25f,out bool onlyShadow);
                bool onScreen=GeometryUtility.TestPlanesAABB(frustum,b);
                b.Encapsulate(new Bounds(b.center+sweep*(b.max.y+.25f),b.size));
                bool needed=onScreen || GeometryUtility.TestPlanesAABB(frustum,b);
                Check(visible==needed && (!visible || onlyShadow!=onScreen),"Отсечение чанка или тени при повороте");
                if (!visible) hidden++;
                else if (onlyShadow) shadow++;
                else direct++;
            }
        }
        Check(direct>0 && shadow>0 && hidden>0,"Не проверены все режимы видимости");
    }

    internal static void Run(StringBuilder log,TestFixture fix,MaterialLibrary library)
    {
        CameraTurn();
        log.AppendLine("PASS Поворот камеры, видимые чанки и тени за экраном совпадают с проверкой Unity");
        Trees(fix);
        log.AppendLine("PASS Масштаб деревьев, связность веток и крон, совпадение на стыках колонок");
        Check(VoxelWorld.FitsMassArray(384,VoxelWorld.MapHeight,384),"Рабочее окно 384 × 384");
        Check(!VoxelWorld.FitsMassArray(2560,VoxelWorld.MapHeight,2560),"Слишком большое окно 2560 × 2560");
        Check(!VoxelWorld.FitsMassArray(2047,256,1024),"Дополнение до чанка даёт массив 2 ГиБ");
        Check(!VoxelWorld.FitsMassArray(int.MaxValue,int.MaxValue,int.MaxValue),"Переполнение размера сетки");
        log.AppendLine("PASS Проверка размера массива массы до выделения памяти");

        foreach (int x in new[]{0,15,16,511,512,8191})
        foreach (int z in new[]{0,15,16,511,512,8191})
        foreach (int y in new[]{0,15,16,255})
        {
            long key=VoxelWorld.WorldKey(x,y,z);
            VoxelWorld.WorldCoords(key,out int a,out int b,out int c);
            Check(a==x && b==y && c==z,"Адрес карты");
        }
        Check(VoxelWorld.WorldKey(8191,255,8191)==(1L<<34)-1,"Последняя клетка");
        bool rejected=false;
        try { VoxelWorld.WorldKey(8192,0,0); }
        catch (ArgumentOutOfRangeException) { rejected=true; }
        Check(rejected,"Координата за картой");
        var test=new VoxelWorld(96,256,64);
        foreach (int start in new[]{0,1,2,31,32,31,506})
        {
            test.SetWindow(start,start);
            for (int ch=0;ch<test.chunkCount;ch++)
            {
                test.ChunkCoords(ch,out int x,out int y,out int z);
                Check(test.Slot(x,y,z)==ch,"Дублирование слота");
                for (int d=0;d<6;d++)
                {
                    int nx=x+(d==0?-1:d==1?1:0), nz=z+(d==2?-1:d==3?1:0), ny=y+(d==4?-1:d==5?1:0);
                    int expected=test.In(nx<<4,ny<<4,nz<<4) ? test.Slot(nx,ny,nz) : -1;
                    Check(test.Neighbor(ch,d)==expected,"Ошибочная грань кольца");
                }
                test.Coords(test.ChunkBase(ch)+4095,out x,out y,out z);
                Check(test.Idx(x,y,z)==test.ChunkBase(ch)+4095,"Индекс угла");
            }
        }
        log.AppendLine("PASS OM1 Мировые ключи, координаты чанков, шесть граней и края карты");

        string dir=Path.Combine(Application.temporaryCachePath,"VoxelTest-"+Guid.NewGuid().ToString("N"));
        try
        {
            var settings=new GenSettings();
            var profile=new StringBuilder(JsonUtility.ToJson(settings));
            for (int id=0;id<21;id++)
                profile.Append('|').Append(library.materials[id].name).Append('/').Append((int)library.materials[id].kind);
            var old=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            var current=WorldController.TerrainFolder(dir,fix.seed,settings,library);
            Directory.CreateDirectory(old);
            Check(current!=old && WorldController.TerrainFolder(dir,fix.seed,settings,library)==old,"Архив до добавления асфальта");
            profile.Append('|').Append(library.materials[21].name).Append('/').Append((int)library.materials[21].kind);
            var asphalt=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(asphalt);
            Check(WorldController.TerrainFolder(dir,fix.seed,settings,library)==asphalt,"Архив до добавления щебня");
            for (int id=22;id<24;id++)
                profile.Append('|').Append(library.materials[id].name).Append('/').Append((int)library.materials[id].kind);
            var roads=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(roads);
            Check(current!=roads && WorldController.TerrainFolder(dir,fix.seed,settings,library)==roads,"Архив до добавления рабицы");
            profile.Append('|').Append(library.materials[24].name).Append('/').Append((int)library.materials[24].kind);
            var mesh=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(mesh);
            Check(current!=mesh && WorldController.TerrainFolder(dir,fix.seed,settings,library)==mesh,"Архив до добавления провода");
            var solidProfile=profile.ToString().Substring(0,profile.Length-1)+(int)MatKind.Solid;
            var oldMesh=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(solidProfile));
            Directory.CreateDirectory(oldMesh);
            Check(WorldController.TerrainFolder(dir,fix.seed,settings,library)==oldMesh,"Архив с твёрдой рабицей");
            profile.Append('|').Append(library.materials[25].name).Append('/').Append((int)library.materials[25].kind);
            var cables=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(cables);
            Check(current!=cables && WorldController.TerrainFolder(dir,fix.seed,settings,library)==cables,"Архив до добавления глины");
            profile.Append('|').Append(library.materials[26].name).Append('/').Append((int)library.materials[26].kind);
            var clay=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(clay);
            Check(current!=clay && WorldController.TerrainFolder(dir,fix.seed,settings,library)==clay,"Архив до добавления стекла");
            for (int id=27;id<30;id++)
                profile.Append('|').Append(library.materials[id].name).Append('/').Append((int)library.materials[id].kind);
            var beforeSteel=Path.Combine(dir,"Terrain",ColumnGenerator.Version+"_"+fix.seed+"_"+Hash128.Compute(profile.ToString()));
            Directory.CreateDirectory(beforeSteel);
            Check(current!=beforeSteel && WorldController.TerrainFolder(dir,fix.seed,settings,library)==beforeSteel,"Архив до стальных стоек");
            Directory.CreateDirectory(current);
            Check(WorldController.TerrainFolder(dir,fix.seed,settings,library)==current,"Приоритет текущего архива");
            log.AppendLine("PASS OM6 Выбор старого архива после добавления асфальта");

            var e=fix.Make(64,32,64);
            var w=e.w;
            var generator=new ColumnGenerator(fix.seed,w.sy,new GenSettings { treeCount=240 },library);
            var archive=new ColumnArchive(dir,generator,fix.seed,w.ncy);
            var particles=new FreeParticles(w,e.ops,fix.reg,100);
            using var window=new WorldWindow(w,e.ops,particles,archive);
            window.Start(31,31);
            void Move(int x,int z)
            {
                int fx=(x+w.ncx/2)*16, fz=(z+w.ncz/2)*16;
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while (window.X!=x || window.Z!=z || window.Busy)
                {
                    window.Follow(fx,fz,1);
                    if (window.Error!=null) throw window.Error;
                    if (clock.ElapsedMilliseconds>10000) throw new TimeoutException("Ожидание окна");
                    if (window.Busy) Thread.Sleep(1);
                }
            }

            int i=w.Idx(496,28,497);
            byte other=0;
            for (int k=1;k<fix.reg.n;k++)
                if (k!=fix.idWater && e.ops.IsLiquid((byte)k)) { other=(byte)k; break; }
            Check(other!=0,"Нужна вторая жидкость");
            var mix=LiquidMix.Pure(fix.idWater,.25f);
            mix.Add(other,.5f);
            w.SetMixture(i,mix);
            w.state[i]=83;
            particles.charred[i]=fix.idStone;
            e.ops.Clear(w.Idx(497,1,497));
            int retained=w.Idx(530,27,530);
            e.ops.Create(retained,fix.idStone);
            window.Follow(34*16,34*16,1);
            Move(31,31);
            Check(window.Discarded==1 && window.Shifts==0,"Разворот");
            Move(32,32);
            Check(window.Allocated==14 && !w.IsMixed(i) && particles.charred[i]==0,"Переиспользование угла");
            Check(w.Idx(530,27,530)==retained && w.g[retained]==fix.idStone,"Сдвиг пересечения");
            Move(31,31);
            Check(w.state[i]==83 && w.mass[i]==.75f && w.Mixture(i).Amount(other)==.5f &&
                w.Mixture(i).Amount(fix.idWater)==.25f && particles.charred[i]==fix.idStone &&
                w.g[w.Idx(497,1,497)]==0,"Возврат колонки");
            log.AppendLine("PASS OM2–ОМ5 Разворот, диагональ, возврат пробоины, смеси, состояния и повреждения");
            window.Flush(true);
            var restored=new WorldColumn(w.ncy);
            restored.Reset(31,31);
            new ColumnArchive(dir,generator,fix.seed,w.ncy).Load(restored);
            Check(restored.mixes.Count==1 && restored.mixes[0].value.Amount(other)==.5f,"Файл региона");
            byte[] baseline=(byte[])w.g.Clone();
            for (int k=0;k<4;k++) { Move(32,31); Move(32,32); Move(31,32); Move(31,31); }
            Check(window.Allocated==14 && baseline.AsSpan().SequenceEqual(w.g),"Рост пула или шов генерации");
            log.AppendLine("PASS OM6–ОМ7 Повторное открытие, 16 сдвигов, стабильный пул и воспроизводимость рельефа");

            // Блокируем временное имя файлом-каталогом, не меняя предыдущий снимок.
            var file=Path.Combine(dir,"0_0","31_31.gz");
            var good=File.ReadAllBytes(file);
            Directory.CreateDirectory(file+".new");
            w.state[i]=94;
            bool failed=false;
            try { Move(32,31); }
            catch (Exception) when (window.Error is IOException || window.Error is UnauthorizedAccessException) { failed=true; }
            Check(failed && File.ReadAllBytes(file).AsSpan().SequenceEqual(good),"Сбой записи повредил старый снимок");
            Directory.Delete(file+".new");
            window.Retry();
            Move(31,31);
            Check(w.state[i]==94,"Потеря несохранённого состояния");
            Move(32,31);
            good=File.ReadAllBytes(file);
            File.WriteAllBytes(file,new byte[]{1,2,3});
            failed=false;
            int version=w.WindowVersion;
            try { Move(31,31); }
            catch (Exception) when (window.Error!=null) { failed=true; }
            Check(failed && version==w.WindowVersion,"Повреждённая полоса установлена");
            File.WriteAllBytes(file,good);
            window.Retry();
            Move(31,31);
            Check(w.state[i]==94,"Ошибка повтора чтения");
            log.AppendLine("PASS OM6 Ошибка записи, повреждённый файл, восстановление и повтор");

            window.Lifetimes=fix.reg;
            int fire=w.Idx(496,29,497), steam=w.Idx(497,29,497);
            int wood=w.Idx(498,29,497);
            e.ops.Create(wood,15);
            w.state[wood]=90;
            Move(32,31);
            w.SimulationTicks+=35;
            Move(31,31);
            Check(w.g[wood]==15 && w.state[wood]==55 && w.newState[wood]==55,"Таймер древесины за окном");
            e.ops.Create(fire,10);
            e.ops.Create(steam,12);
            w.mass[steam]=.5f;
            Move(32,31);
            w.SimulationTicks+=100000;
            Move(31,31);
            Check(w.g[wood]==16 && w.state[wood]==0 && w.newState[wood]==0,"Догорание за окном");
            Check(w.g[fire]==0 && w.g[steam]==fix.idWater && w.mass[steam]==.5f,"Время жизни за окном");
            Move(32,31);
            Move(31,31);
            Check(w.g[steam]==fix.idWater && w.mass[steam]==.5f,"Повтор события");
            log.AppendLine("PASS OM9 Догорание древесины, распад огня и дыма, конденсация пара с сохранением массы без повтора");

            // Квадратная предзагрузка выполняется даже на неподвижном игроке.
            window.Prefetch=2;
            window.TileSide=2;
            window.TilesPerBatch=1;
            void Warm(int x,int z)
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    window.Follow((x+2)*16,(z+2)*16,1);
                    if (window.Error!=null) throw window.Error;
                    if (timer.ElapsedMilliseconds>10000) throw new TimeoutException("Предзагрузка квадратов");
                    if (window.Busy) Thread.Sleep(1);
                } while (window.Busy);
            }
            Move(32,32);
            Warm(32,32);
            Check(window.Prepared==48,"Число колонок в запасе 8×8 минус 4×4");
            for (int z=30;z<38;z++)
            for (int x=30;x<38;x++)
                Check(window.PreparedAt(x,z)!=w.ContainsXZ(x*16,z*16),"Дыра или дубликат в квадрате");
            int mark=w.Idx(512,22,512);
            w.state[mark]=117;
            Check(!window.Follow(35*16,35*16,1,false) && window.X==32 && window.Z==32,"Сдвиг при запрете");
            Check(window.Follow(35*16,35*16,1) && window.LastInstalled==7,"Подготовленная диагональ ждёт чтения");
            Warm(33,33);
            Check(window.Follow(34*16,34*16,1) && w.state[mark]==117,"Устаревший снимок при развороте");
            Warm(32,32);
            window.Prefetch=0;
            Warm(32,32);
            Check(window.Prepared==0,"Отключение предзагрузки");
            log.AppendLine("PASS OM4 Квадрат по всем направлениям, запрет установки, немедленный сдвиг, повторное использование снимка");

            using (var edge=new WorldWindow(w,e.ops,particles,archive) { Prefetch=2, TileSide=2, TilesPerBatch=1 })
            {
                edge.Start(0,0);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                do
                {
                    edge.Follow(0,0,1);
                    if (edge.Error!=null) throw edge.Error;
                    if (timer.ElapsedMilliseconds>10000) throw new TimeoutException("Край карты");
                    if (edge.Busy) Thread.Sleep(1);
                } while (edge.Busy);
                Check(edge.Prepared==20 && edge.PreparedAt(5,5) && !edge.PreparedAt(-1,0),"Край предзагрузки");
                log.AppendLine("PASS OM4 Обрезка квадратов на углу карты");
            }

            // Внутренний шов физических слотов 3 → 0. Вода должна перейти через него.
            w.Clear();
            w.SetWindow(30,30);
            e.sim.SetFocus(512,12,512);
            e.sim.useSleep=false;
            e.sim.useLevels=false;
            for (int x=508;x<=515;x++)
            for (int z=508;z<=515;z++)
                e.ops.Create(w.Idx(x,9,z),fix.idStone);
            for (int z=510;z<=513;z++) e.ops.Create(w.Idx(511,10,z),fix.idWater);
            for (int k=0;k<10;k++) e.sim.Step();
            float across=0;
            for (int z=508;z<=515;z++)
            for (int x=512;x<=515;x++) across+=w.mass[w.Idx(x,10,z)];
            Check(across>0 && Math.Abs(fix.LiquidMass(e)-4)<.0001f,"Перенос через шов");
            log.AppendLine("PASS OM8 Поток через физический шов без потери массы");
            particles.Dispose();
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
