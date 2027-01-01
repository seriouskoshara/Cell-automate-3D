using System;
using System.Text;
using UnityEngine;

// Этап 9: поверхность воды. W1 тонкая плёнка, W2 выравнивание и шахматка, W3 разброс отсечённой массы по seed,
// W4 движение воды (прорыв плотины) в четырёх режимах.
// Метрики считаются по колонкам: высота колонки h(x, z) = сумма масс воды по y.
public static class WaterSurfaceTests
{
#if UNITY_EDITOR
    // SurfaceCheck запускает эту проверку с настоящим графическим устройством.
    public static void CheckRendering(MaterialLibrary library, MaterialRegistry reg)
    {
        const int side = 96, depth = 16;
        var w = new VoxelWorld(side,32,side);
        w.SetWindow(29,31);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        int Cell(int x,int y,int z) => w.Idx(w.MinX+x,y,w.MinZ+z);
        for (int z=0;z<side;z++)
        for (int x=0;x<side;x++)
        {
            ops.Create(Cell(x,0,z),1);
            for (int y=1;y<=depth;y++) ops.Create(Cell(x,y,z),6);
        }
        var renderer = new VoxelRenderer(w,reg) { cullChunks=false, shadows=false };
        var light = new GridLighting(w);
        try
        {
            renderer.Refresh(library);
            renderer.Render();
            int shell = 2*side*side + (depth-1)*4*(side-1);
            if (renderer.drawn != shell)
                throw new InvalidOperationException($"Оболочка водоёма: {renderer.drawn} вместо {shell}");

            var options = new RenderOptions { cellLight=true };
            uint[] Read(float time)
            {
                if (!light.Update(options,.25f,1,time) || light.dispatches == 0)
                    throw new InvalidOperationException("Освещение воды не обновилось");
                var texture = Shader.GetGlobalTexture("_WorldIrradiance");
                var read = UnityEngine.Rendering.AsyncGPUReadback.Request(texture,0);
                read.WaitForCompletion();
                if (read.hasError) throw new InvalidOperationException("Ошибка чтения света воды");
                int length = read.GetData<uint>().Length;
                var data = new uint[read.layerCount*length];
                for (int i=0;i<read.layerCount;i++)
                    Unity.Collections.NativeArray<uint>.Copy(read.GetData<uint>(i),0,data,i*length,length);
                return data;
            }

            light.Refresh(library);
            foreach (int steps in new[] { 6, 7 })
            {
                options.lightSteps = steps;
                Read(steps);
                int cell = Cell(47,depth,15);
                if (steps == 6) ops.Clear(cell);
                else ops.Create(cell,6);
                var local = Read(steps+.5f);
                light.Refresh(library);
                if (!local.AsSpan().SequenceEqual(Read(steps+.75f)))
                    throw new InvalidOperationException($"Локальный свет воды отличается, шагов {steps}");
            }

            // Переиспользованные слоты после сдвига, светильник под крышей
            // и второй слой по Y. Сверяем каждое полуслово ARGBHalf с полным расчётом.
            int time=10;
            foreach (var move in new[] { (1,0), (0,-1), (-1,0), (0,1), (1,1), (-1,-1) })
            {
                w.SetWindow(w.MinX/16+move.Item1,w.MinZ/16+move.Item2);
                int x=move.Item1>0 ? side-2 : 1, z=move.Item2>0 ? side-2 : 1;
                ops.Create(Cell(x,17,z),1);
                ops.Create(Cell(x,3,z),10);
                var shifted=Read(time++);
                light.Refresh(library);
                if (!shifted.AsSpan().SequenceEqual(Read(time++)))
                    throw new InvalidOperationException($"Шов света при сдвиге {move}");
                ops.Clear(Cell(x,17,z));
                ops.Create(Cell(x,3,z),6);
                Read(time++);
            }

            // У воды и LeafWater совпадает оптика. Шахматный порядок
            // преобладающего ID не должен создавать внутренние грани на швах.
            for (int z=0;z<side;z++)
            for (int x=0;x<side;x++)
            for (int y=1;y<=depth;y++)
            {
                float share = ((x+y+z)&1) == 0 ? .25f : .75f;
                var mix = LiquidMix.Pure(6,share);
                mix.Add(19,1-share);
                w.SetMixture(Cell(x,y,z),mix);
            }
            w.MarkAllDirty();
            renderer.Render();
            if (renderer.drawn != shell)
                throw new InvalidOperationException($"Оболочка смеси воды: {renderer.drawn} вместо {shell}");

            int inside = Cell(48,depth-1,16);
            var oil = LiquidMix.Pure(6,.75f);
            oil.Add(7,.25f);
            w.SetMixture(inside,oil);
            w.MarkDirty(inside);
            renderer.Render();
            if (renderer.drawn != shell+1)
                throw new InvalidOperationException("Скрылась примесь с другой оптикой");

            // Move a plume across a chunk boundary, then compare the incremental
            // result to a full rebuild (including removal of the final emitter).
            int fire=Cell(15,21,30),smoke=Cell(16,21,30),air=Cell(17,21,30);
            int before=renderer.drawn;
            long narrow=PerfStats.plumeRebuilds;
            ops.Transform(fire,10);
            ops.Create(smoke,11);
            renderer.Render();
            if(renderer.drawn!=before+2 || PerfStats.plumeRebuilds<narrow+2)
                throw new InvalidOperationException("Огонь и дым обновили статическую геометрию");
            w.deferEvents=true;
            ops.Swap(fire,smoke);
            w.deferEvents=false;
            w.ApplyPendingFlags();
            ops.Swap(smoke,air);
            renderer.Render();
            int moved=renderer.drawn;
            w.MarkAllDirty();
            renderer.Render();
            if(moved!=before+2 || renderer.drawn!=moved)
                throw new InvalidOperationException("Потерян куб при перемещении дыма через шов");
            ops.Clear(fire);ops.Clear(air);
            renderer.Render();
            if(renderer.drawn!=before)throw new InvalidOperationException("После пожара осталась геометрия");
        }
        finally { light.Dispose(); renderer.Dispose(); }
        Debug.Log("WATER RENDER PASS");
    }
#endif

    const int SX = 24, SY = 10, SZ = 24;
    const int TicksSettle = 900;
    const int TicksFilm = 600;
    const int TicksDam = 450;
    const int DamEvery = 15;
    // 1112 единиц на 484 колонках не делятся поровну на уровне ¼.
    const float RangeLimit = LiquidSystem.Unit;
    const float CheckerLimit = 0.05f;   // пробный порог разницы чёт/нечёт для W4, клеток

    struct Stats
    {
        public float range, maxStep, checker, rough, mass;
        public int wet, columns;
    }

    struct Mode
    {
        public string name;
        public bool adaptive, parallel, sleep;
        public float rateMax;
        public Mode(string name, bool adaptive, float rateMax, bool parallel, bool sleep)
        {
            this.name = name; this.adaptive = adaptive; this.rateMax = rateMax; this.parallel = parallel; this.sleep = sleep;
        }
    }

    public static void Run(StringBuilder sb, TestFixture fix)
    {
        TestCurrent(sb, fix);
        TestCurrentSettings(sb, fix);
        ThinFilm(sb, fix);
        Settle(sb, fix);
        SeedSpread(sb, fix);
        Moving(sb, fix);
    }

    static void TestCurrentSettings(StringBuilder sb, TestFixture fix)
    {
        var e = fix.Make(32,8,8);
        var w = e.w;
        var field = w.current;
        var particles = new FreeParticles(w,e.ops,fix.reg,100);
        int a = w.Idx(15,3,3), b = w.Idx(16,3,3), wall = w.Idx(17,3,3), bed = w.Idx(16,2,3);
        void Jet()
        {
            field.Advance(30);
            field.Record(a,b,1);
            field.Finish(e.ctx,particles);
        }
        void Reset(CurrentSettings options)
        {
            w.Clear(); particles.Clear();
            field.Configure(options);
            e.ops.Create(a,fix.idWater);
            e.ops.Create(b,fix.idWater);
        }
        bool Breaks(CurrentSettings options, int target, byte material)
        {
            Reset(options);
            e.ops.Create(target,material);
            for (int k = 0; k < 60 && w.g[target] == material; k++) Jet();
            return w.g[target] == 0 && particles.count == 1 && fix.LiquidMass(e) == 2;
        }
        var settings = CurrentSettings.Default;
        settings.vortices = false;
        Reset(settings);
        Jet();
        float speed = field.At(b).x;
        field.Advance(30);
        bool inertia = speed > 0 && field.At(b).x > 0 && field.At(b).x < speed;
        settings.inertia = false;
        field.Configure(settings);
        Jet(); field.Advance(30);
        bool instant = field.At(b) == Vector3.zero;
        settings.enabled = false;
        field.Configure(settings);
        Jet();
        bool disabled = field.At(b) == Vector3.zero;
        w.newMass[a] = 1; w.newMass[b] = 0;
        disabled &= e.ops.TransferLocal(b, b+1, .25f) == false && e.ops.TransferLocal(a,a-1,.25f)
            && w.newMass[a-1] == .25f && field.At(a) == Vector3.zero;
        sb.AppendLine("Течение: общий выключатель, обычное растекание и инерция => " +
            (inertia && instant && disabled ? "PASS" : "FAIL"));

        settings = CurrentSettings.Default;
        bool quiet = !Breaks(settings,bed,2) && !Breaks(settings,wall,8) && !Breaks(settings,wall,17);
        settings.erosion = true;
        bool erosion = Breaks(settings,bed,2) && !Breaks(settings,bed,1);
        settings.erosion = false; settings.pressure = true;
        bool impact = Breaks(settings,wall,8) && !Breaks(settings,wall,14);
        settings.pressure = false; settings.uproot = true;
        bool plant = Breaks(settings,wall,17) && !Breaks(settings,wall,8);
        sb.AppendLine("Течение: размывание грунта и защита каменного дна => " + (erosion ? "PASS" : "FAIL"));
        sb.AppendLine("Течение: напор на древесину и неразрушаемая порода => " + (impact ? "PASS" : "FAIL"));
        sb.AppendLine("Течение: отрыв растения и независимые выключатели => " + (quiet && plant ? "PASS" : "FAIL"));

        settings.uproot = false;
        settings.pressure = true;
        Reset(settings);
        e.ops.Create(wall,8);
        for (int k = 0; k < 5; k++) Jet();
        bool intact = w.g[wall] == 8;
        settings.enabled = false;
        field.Configure(settings);
        settings.enabled = true;
        field.Configure(settings);
        for (int k = 0; k < 5; k++) Jet();
        bool resetDamage = intact && w.g[wall] == 8;
        sb.AppendLine("Течение: выключение сбрасывает накопленный урон => " + (resetDamage ? "PASS" : "FAIL"));

        Reset(settings);
        e.ops.Create(wall,8);
        for (int k = 0; k < particles.cap; k++) particles.TryAddFragment(wall,Vector3.zero);
        for (int k = 0; k < 60; k++) Jet();
        sb.AppendLine("Течение: переполненный пул сохраняет преграду => " +
            (w.g[wall] == 8 && particles.count == particles.cap ? "PASS" : "FAIL"));

        float Turn(bool enabled)
        {
            var o = CurrentSettings.Default;
            o.vortices = enabled;
            Reset(o);
            e.ops.Create(wall,1);
            e.ops.Create(w.Idx(15,3,4),fix.idWater);
            int corner = w.Idx(16,3,4);
            e.ops.Create(corner,fix.idWater);
            Jet();
            return field.At(corner).z;
        }
        sb.AppendLine("Течение: боковой вихрь у преграды и его отключение => " +
            (Turn(true) > 0 && Turn(false) == 0 ? "PASS" : "FAIL"));
        particles.Dispose();
    }

    static void TestCurrent(StringBuilder sb, TestFixture fix)
    {
        var e = fix.Make(32, 8, 8);
        var w = e.w;
        int a = w.Idx(15,3,3), b = w.Idx(16,3,3);
        e.ops.Create(a, fix.idWater);
        w.newMass[a] = 1;
        w.current.Advance(30);
        int faceIndex = 3 * VoxelWorld.ChunkSize + 3;
        e.ops.TransferOut(a,0,1,faceIndex,b,.25f);
        bool deferred = w.current.At(a) == Vector3.zero && w.current.At(b) == Vector3.zero;
        e.ops.ApplyFlow();
        var flow = w.current.At(b);
        bool crossed = flow.x > 0 && flow.y == 0 && flow.z == 0 && w.current.At(a) == flow &&
            w.newMass[a] == .75f && w.newMass[b] == .25f;
        w.current.Clear();
        e.ops.TransferOut(a,0,1,faceIndex,b,1f);
        e.ops.ApplyFlow();
        bool rejected = w.current.At(a) == Vector3.zero && w.current.At(b) == Vector3.zero;
        sb.AppendLine("Течение: принятые и отклонённые заявки через границу чанка => " +
            (deferred && crossed && rejected ? "PASS" : "FAIL"));

        w.Clear();
        int high = w.Idx(4,4,4), low = w.Idx(4,3,4);
        e.ops.Create(high, fix.idWater);
        new LiquidSystem(e.ctx).Flow();
        bool falling = w.current.At(low).y < 0 && w.current.At(low).x == 0 &&
            Mathf.Abs(fix.LiquidMass(e) - 1f) < 1e-5f;
        for (int i = 0; i < 12; i++) w.current.Advance(30);
        sb.AppendLine("Течение: падение, сохранение массы и затухание => " +
            (falling && w.current.At(low) == Vector3.zero ? "PASS" : "FAIL"));

        w.Clear();
        int upstream = w.Idx(5,3,4), downstream = w.Idx(6,3,4);
        e.ops.Create(upstream,fix.idWater);
        e.ops.RelayQuarter(upstream,downstream);
        bool relay = w.current.Velocity(downstream,fix.reg).x > 0;
        w.current.Record(downstream,upstream,.25f);
        sb.AppendLine("Течение: выравнивание поверхности и встречный поток => " +
            (relay && w.current.At(downstream) == Vector3.zero ? "PASS" : "FAIL"));

        var particles = new FreeParticles(w,e.ops,fix.reg,100);
        Vector3 position = new Vector3(6.5f,3.5f,4.5f);
        bool calm = particles.Drift(position,Vector3.zero,fix.idStone,.02f) == Vector3.zero;
        w.current.Record(upstream,downstream,.5f);
        var drift = particles.Drift(position,Vector3.zero,fix.idStone,.02f);
        particles.Dispose();
        sb.AppendLine("Течение: свободный осколок в покое и в струе => " +
            (calm && drift.x > 0 && drift.y == 0 && drift.z == 0 ? "PASS" : "FAIL"));

        bool swept = true;
        foreach (byte id in new byte[] { fix.idSand, 10, 11 })
        {
            w.Clear();
            e.ops.Create(upstream, id);
            w.state[upstream] = 17;
            var mix = LiquidMix.Pure(fix.idWater,.75f);
            mix.Add(7,.25f);
            w.SetMixture(downstream,mix);
            w.state[downstream] = 31;
            w.current.Record(upstream,downstream,1);
            for (int step=0; step<512 && w.g[upstream]==id; step++)
                w.current.Carry(e.ctx,5,3,4,upstream,id,step);
            swept &= w.g[downstream] == id && w.state[downstream] == 17 && w.state[upstream] == 31 &&
                w.Mixture(upstream).Amount(7) == .25f && w.mass[upstream] == 1;
        }
        sb.AppendLine("Течение: порошок, эффект и газ, сохранение смеси и состояний => " +
            (swept ? "PASS" : "FAIL"));
    }

    static TestFixture.Env MakeSeeded(TestFixture fix, int seed)
    {
        var e = new TestFixture.Env();
        e.w = new VoxelWorld(SX, SY, SZ);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(fix.reg.kind);
        e.ctx = new SimContext(e.w, e.ops, fix.reg, new SimRandom((uint)seed));
        e.sim = new SimulationManager(e.ctx);
        return e;
    }

    static void AddBlock(TestFixture fix, TestFixture.Env e, int x0, int x1, int y0, int y1, int z0, int z1)
    {
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    e.ops.Create(e.w.Idx(x, y, z), fix.idWater, 1f);
    }

    static Stats Measure(TestFixture fix, TestFixture.Env e)
    {
        var w = e.w;
        var h = new float[SX * SZ];
        for (int y = 0; y < w.sy; y++)
            for (int z = 0; z < w.sz; z++)
                for (int x = 0; x < w.sx; x++)
                {
                    int i = w.Idx(x, y, z);
                    if (w.g[i] == fix.idWater) h[z * SX + x] += w.mass[i];
                }

        var s = new Stats();
        float hMin = float.MaxValue, hMax = 0f;
        double evenSum = 0, oddSum = 0, roughSum = 0;
        int evenN = 0, oddN = 0, roughN = 0;
        for (int z = 1; z < SZ - 1; z++)
            for (int x = 1; x < SX - 1; x++)
            {
                float v = h[z * SX + x];
                s.columns++;
                s.mass += v;
                if (v > 0f) s.wet++;
                if (v < hMin) hMin = v;
                if (v > hMax) hMax = v;
                if (((x + z) & 1) == 0) { evenSum += v; evenN++; }
                else { oddSum += v; oddN++; }
                if (x + 1 < SX - 1) s.maxStep = Mathf.Max(s.maxStep, Mathf.Abs(v - h[z * SX + x + 1]));
                if (z + 1 < SZ - 1) s.maxStep = Mathf.Max(s.maxStep, Mathf.Abs(v - h[(z + 1) * SX + x]));
                if (x >= 2 && x <= SX - 3 && z >= 2 && z <= SZ - 3)
                {
                    float avg = 0.25f * (h[z * SX + x - 1] + h[z * SX + x + 1] + h[(z - 1) * SX + x] + h[(z + 1) * SX + x]);
                    roughSum += Mathf.Abs(v - avg);
                    roughN++;
                }
            }
        s.range = hMax - hMin;
        double ev = evenN > 0 ? evenSum / evenN : 0.0;
        double od = oddN > 0 ? oddSum / oddN : 0.0;
        s.checker = (float)Math.Abs(ev - od);
        s.rough = roughN > 0 ? (float)(roughSum / roughN) : 0f;
        return s;
    }

    static float ResidPct(float m0, float m1, float removed)
    {
        float resid = m0 - m1 - removed;
        return m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
    }

    static TestFixture.Env FilmWorld(TestFixture fix, int seed)
    {
        var e = MakeSeeded(fix, seed);
        fix.Basin(e, 0);
        AddBlock(fix, e, 8, 15, 1, 6, 8, 15);
        return e;
    }

    // W1: тонкая плёнка. Критерий вердикта только по массе, поверхность выводится для анализа
    static void ThinFilm(StringBuilder sb, TestFixture fix)
    {
        var e = FilmWorld(fix, fix.seed);
        float m0 = fix.LiquidMass(e);
        for (int t = 0; t < TicksFilm; t++) e.sim.Step();
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var s = Measure(fix, e);
        bool ok = pct <= 0.01f;
        sb.AppendLine("W1 Тонкая плёнка, блок 8x6x8 растекается по полу " + TicksFilm + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + (m0 - m1 - e.ops.removedMass).ToString("F4")
            + ", мокрых колонок " + s.wet + " из " + s.columns + ", размах высоты " + s.range.ToString("F3")
            + ", макс. перепад соседей " + s.maxStep.ToString("F3") + ", разница чёт/нечёт " + s.checker.ToString("F3")
            + " => " + (ok ? "PASS" : "FAIL"));
    }

    // W2: выравнивание. Два слоя воды плюс блок сверху; после выравнивания поверхность должна быть ровной
    static void Settle(StringBuilder sb, TestFixture fix)
    {
        var e = MakeSeeded(fix, fix.seed);
        fix.Basin(e, 2);
        AddBlock(fix, e, 9, 14, 3, 6, 9, 14);
        float m0 = fix.LiquidMass(e);
        for (int t = 0; t < TicksSettle; t++) e.sim.Step();
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var s = Measure(fix, e);
        float mean = s.columns > 0 ? s.mass / s.columns : 0f;
        bool ok = pct <= 0.01f && s.range <= RangeLimit;
        sb.AppendLine("W2 Выравнивание " + TicksSettle + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", средняя высота " + mean.ToString("F3")
            + ", размах " + s.range.ToString("F3") + " (порог " + RangeLimit.ToString("F2") + "), макс. перепад соседей " + s.maxStep.ToString("F3")
            + ", разница чёт/нечёт " + s.checker.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
    }

    // W3: та же плёнка при разных seed: отсечённая масса не должна прыгать, невязка всегда в допуске
    static void SeedSpread(StringBuilder sb, TestFixture fix)
    {
        const int runs = 8;
        float minRem = float.MaxValue, maxRem = 0f, maxPct = 0f;
        for (int k = 0; k < runs; k++)
        {
            var e = FilmWorld(fix, fix.seed + k * 101 + 1);
            float m0 = fix.LiquidMass(e);
            for (int t = 0; t < TicksFilm; t++) e.sim.Step();
            float m1 = fix.LiquidMass(e);
            float rem = e.ops.removedMass;
            if (rem < minRem) minRem = rem;
            if (rem > maxRem) maxRem = rem;
            float pct = ResidPct(m0, m1, rem);
            if (pct > maxPct) maxPct = pct;
        }
        bool ok = maxPct <= 0.01f;
        sb.AppendLine("W3 Плёнка при " + runs + " разных seed, " + TicksFilm + " тиков: отсечено мин. " + minRem.ToString("F3")
            + ", макс. " + maxRem.ToString("F3") + ", макс. невязка " + maxPct.ToString("F4") + "% => " + (ok ? "PASS" : "FAIL"));
    }

    // W4: движение воды. Прорыв плотины: блок воды у левой стенки стекает по полу.
    // Каждые DamEvery тиков замеряется шахматка (разница чёт/нечёт), шероховатость и перепад соседей
    static void Moving(StringBuilder sb, TestFixture fix)
    {
        var modes = new[]
        {
            new Mode("обычный режим", false, 60f, false, false),
            new Mode("адаптивная вода 15 шаг/с, ограничение множителя до 1", true, 15f, false, false),
            new Mode("параллельное ядро", false, 60f, true, false),
            new Mode("сон чанков", false, 60f, false, true)
        };
        bool prevPar = SimulationManager.ParallelEnabled;
        try
        {
            for (int k = 0; k < modes.Length; k++)
                Dam(sb, fix, modes[k], (char)('a' + k));
        }
        finally
        {
            SimulationManager.ParallelEnabled = prevPar;
        }
    }

    static void Dam(StringBuilder sb, TestFixture fix, Mode mode, char letter)
    {
        var e = MakeSeeded(fix, fix.seed);
        fix.Basin(e, 0);
        AddBlock(fix, e, 1, 6, 1, 6, 1, SZ - 2);
        e.sim.useSleep = mode.sleep;
        if (mode.adaptive)
        {
            e.sim.stepsPerSecond = fix.stepsPerSecond;
            e.sim.adaptiveLiquid = true;
            e.sim.liquidRateMax = mode.rateMax;
            e.sim.liquidRateMin = 5f;
            e.sim.liquidShare = 0.25f;
            e.sim.liquidSpeedComp = true;
            e.sim.liquidSpeedMax = 2f;
        }
        SimulationManager.ParallelEnabled = mode.parallel;

        float m0 = fix.LiquidMass(e);
        float maxChecker = 0f, maxRough = 0f, maxStep = 0f;
        int tChecker = 0;
        for (int t = 1; t <= TicksDam; t++)
        {
            e.sim.Step();
            if (t % DamEvery != 0) continue;
            var s = Measure(fix, e);
            if (s.checker > maxChecker) { maxChecker = s.checker; tChecker = t; }
            if (s.rough > maxRough) maxRough = s.rough;
            if (s.maxStep > maxStep) maxStep = s.maxStep;
        }
        float m1 = fix.LiquidMass(e);
        float pct = ResidPct(m0, m1, e.ops.removedMass);
        var fin = Measure(fix, e);
        bool ok = pct <= 0.01f && maxChecker <= CheckerLimit;
        sb.AppendLine("W4" + letter + " Прорыв плотины, " + mode.name + ", " + TicksDam + " тиков: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + e.ops.removedMass.ToString("F3") + ", невязка " + (m0 - m1 - e.ops.removedMass).ToString("F4")
            + ", макс. чёт/нечёт " + maxChecker.ToString("F3") + " (тик " + tChecker + ", порог " + CheckerLimit.ToString("F2") + ")"
            + ", макс. шероховатость " + maxRough.ToString("F3") + ", макс. перепад соседей " + maxStep.ToString("F3")
            + ", в конце: размах " + fin.range.ToString("F3") + ", чёт/нечёт " + fin.checker.ToString("F3")
            + " => " + (ok ? "PASS" : "FAIL"));
    }
}
