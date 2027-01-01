using System.Text;
using UnityEngine;

// Сон чанков (4c-2): каменный пол засыпает, правка будит соседа, столб воды сохраняет массу.
public static class SleepTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        // Все страницы одновременно подошли к проверке. После первого
        // пакета правка должна отменить ещё не обработанную заявку на сон.
        var wave=fix.Make(16*40,1,1);
        var scheduler=new SimScheduler(wave.ctx);
        for(int ch=0;ch<wave.w.chunkCount;ch++) wave.w.chunkActive[ch]=true;
        scheduler.UpdateSleep(2);
        scheduler.UpdateSleep(2);
        int first=scheduler.SleepingCount();
        int tail=wave.w.chunkCount-1;
        wave.w.MarkDirty(wave.w.ChunkBase(tail));
        scheduler.UpdateSleep(2);
        bool deferred=!wave.w.chunkSleep[tail];
        for(int t=0;t<6;t++)
        {
            for(int ch=0;ch<wave.w.chunkCount;ch++)
            {
                wave.w.chunkEvent[ch]=false;
                wave.w.chunkActive[ch]=!wave.w.chunkSleep[ch];
            }
            scheduler.UpdateSleep(2);
            if(t==0) deferred &= !wave.w.chunkSleep[tail];
        }
        bool fair=first>0 && first<wave.w.chunkCount && deferred && scheduler.SleepingCount()==wave.w.chunkCount;
        sb.AppendLine("S0 Очередь сна, отмена после правки и повторная проверка => "+(fair ? "PASS" : "FAIL"));

        // Дальний неподвижный чанк на физическом стыке кольцевого окна.
        // Контакт с водой через стык должен исключить быстрый сон.
        var area=fix.Make(128,16,128);
        var map=area.w;
        map.SetWindow(3,3);
        var zones=new SimScheduler(area.ctx);
        map.materials.Prepare(fix.reg);
        int edge=map.Idx(127,3,68), far=map.ChunkOf(edge);
        int next=map.Idx(128,3,68), near=map.Idx(68,3,68), middle=map.Idx(100,3,68);
        byte reactive=fix.idStone;
        for (int id=1; id<fix.reg.n; id++)
            if (fix.reg.kind[id]==MatKind.Solid && fix.reg.contacts[id*fix.reg.n+fix.idWater]!=null)
            { reactive=(byte)id; break; }
        area.ops.Create(edge,reactive);
        area.ops.Create(near,fix.idStone);
        area.ops.Create(middle,fix.idStone);
        for (int t=1;t<=4;t++) zones.Update(t,68,68,0,4,true,true);
        bool passive=map.chunkSleep[far] && !map.chunkActive[far] && map.chunkActive[map.ChunkOf(near)] &&
            map.chunkReduced[map.ChunkOf(middle)] && !map.chunkSleep[map.ChunkOf(middle)];
        area.ops.Create(next,fix.idWater);
        bool boundary=!map.chunkSleep[far];
        for (int t=5;t<=8;t++) zones.Update(t,68,68,0,4,true,true);
        bool pair=fix.reg.contacts[reactive*fix.reg.n+fix.idWater]!=null;
        boundary &= !map.chunkSleep[map.ChunkOf(next)] && (!pair || !map.chunkSleep[far]);
        area.ops.Create(map.Idx(126,5,68),fix.idSand);
        for (int t=9;t<=12;t++) zones.Update(t,68,68,0,4,true,true);
        boundary &= map.chunkReduced[far] && !map.chunkSleep[far];
        zones.Update(13,127,68,0,4,true,true);
        boundary &= map.chunkActive[far] && !map.chunkReduced[far];
        sb.AppendLine("S7 Дальний сон, граница окна, вода, песок и выход в Full => "+
            (passive && boundary ? "PASS" : "FAIL"));

        // S1: мир из одного камня засыпает целиком
        var e = fix.Make(64, 32, 64);
        e.sim.useSleep = true;
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 64; x++)
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
        for (int t = 0; t < 32; t++) e.sim.Step();
        bool ok1 = e.sim.sleepingChunks == e.w.chunkCount && e.sim.activeChunks == 0;
        sb.AppendLine("S1 Каменный пол: спит " + e.sim.sleepingChunks + " из " + e.w.chunkCount + ", активных " + e.sim.activeChunks
            + " (ожидается все спят, 0 активных) => " + (ok1 ? "PASS" : "FAIL"));

        // S2: правка на границе чанка будит чанк и соседа, песок падает, затем всё снова засыпает
        e.ops.Create(e.w.Idx(31, 10, 10), fix.idSand);
        e.sim.Step();
        int woke = e.sim.activeChunks;
        for (int t = 0; t < 80; t++) e.sim.Step();
        bool landed = e.w.g[e.w.Idx(31, 4, 10)] == fix.idSand && fix.CountId(e, fix.idSand) == 1;
        for (int t = 0; t < 60; t++) e.sim.Step();
        bool again = e.sim.sleepingChunks == e.w.chunkCount;
        bool ok2 = woke == 2 && landed && again;
        sb.AppendLine("S2 Песок на границе чанков: проснулось " + woke + " (ожидается 2), упал на пол " + landed
            + ", снова спят все " + again + " => " + (ok2 ? "PASS" : "FAIL"));

        // S3: вода из столба со сном сохраняет массу, часть чанков засыпает
        var c1 = fix.ColumnWorld();
        float m0 = fix.LiquidMass(c1);
        for (int t = 0; t < 600; t++) c1.sim.Step();
        float m1 = fix.LiquidMass(c1);
        float resid = m0 - m1 - c1.ops.removedMass;
        float pct = m0 > 0f ? Mathf.Abs(resid) / m0 * 100f : 0f;
        int slept = c1.sim.sleepingChunks;
        bool ok3 = pct <= 0.01f && slept >= 1;
        sb.AppendLine("S3 Столб воды 600 тиков со сном: масса " + m0.ToString("F3") + " -> " + m1.ToString("F3")
            + ", отсечено " + c1.ops.removedMass.ToString("F3") + ", невязка " + resid.ToString("F4")
            + ", спит " + slept + " из " + c1.w.chunkCount + " => " + (ok3 ? "PASS" : "FAIL"));

        // S4: детерминизм со сном
        var c2 = fix.ColumnWorld();
        for (int t = 0; t < 600; t++) c2.sim.Step();
        int dg = 0, dm = 0;
        for (int i = 0; i < c1.w.Length; i++)
        {
            if (c1.w.g[i] != c2.w.g[i]) dg++;
            if (Mathf.Abs(c1.w.mass[i] - c2.w.mass[i]) > 1e-6f) dm++;
        }
        sb.AppendLine("S4 Два прогона столба со сном: расхождений ID " + dg + ", масс " + dm + " => " + (dg == 0 && dm == 0 ? "PASS" : "FAIL"));

        foreach (float mass in new[] { .25f, .125f })
        {
            var drop = fix.Make(32, 32, 1);
            SlowWater(drop.sim);
            var w = drop.w;
            for (int x = 0; x < 32; x++) drop.ops.Create(w.Idx(x, 15, 0), fix.idStone);
            int src = w.Idx(17, 16, 0), dst = w.Idx(17, 0, 0);
            drop.ops.Create(src, fix.idWater, mass);
            for (int t = 0; t < 700; t++) drop.sim.Step();
            bool asleep = w.chunkSleep[w.ChunkOf(src)] && w.mass[src] == mass;
            drop.ops.Clear(w.Idx(17, 15, 0));
            bool awake = !w.chunkSleep[w.ChunkOf(src)];
            for (int t = 0; t < 32; t++) drop.sim.Step();
            bool fell = w.g[src] == 0;
            for (int t = 0; t < 1300; t++) drop.sim.Step();
            bool ok = asleep && awake && fell && w.g[dst] == fix.idWater && w.mass[dst] == mass
                && fix.LiquidMass(drop) == mass && w.chunkSleep[w.ChunkOf(dst)];
            sb.AppendLine($"S5 Вода {mass} после удаления опоры на границе чанков, падение и повторный сон => {(ok ? "PASS" : "FAIL")}");
        }

        var channel = fix.Make(48, 1, 1);
        SlowWater(channel.sim);
        channel.ops.Create(channel.w.Idx(15, 0, 0), fix.idStone);
        for (int x = 16; x < 47; x++)
            channel.ops.Create(channel.w.Idx(x, 0, 0), fix.idWater, x == 16 ? .5f : .25f);
        for (int t = 0; t < 800; t++) channel.sim.Step();
        bool flat = channel.sim.sleepingChunks == channel.w.chunkCount;
        for (int x = 16; x < 48; x++)
            flat &= channel.w.mass[channel.w.Idx(x, 0, 0)] == .25f;
        sb.AppendLine("S6 Выравнивание через два чанка Reduced с разными фазами => " + (flat ? "PASS" : "FAIL"));
    }

    static void SlowWater(SimulationManager sim)
    {
        sim.useSleep = sim.useLevels = sim.adaptiveLiquid = true;
        sim.sleepAfter = 20;
        sim.fullRadius = 0;
        sim.reducedPeriod = 32;
        sim.stepsPerSecond = 60;
        sim.liquidRateMin = sim.liquidRateMax = 15;
        sim.SetFocus(0, 0, 0);
    }
}
