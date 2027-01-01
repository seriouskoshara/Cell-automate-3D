using System;
using CellRules;
using UnityEngine;
using Env = TestFixture.Env;

public static class ReactionTests
{
    static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    static TestFixture Fixture(MaterialLibrary lib)
    {
        for (int i = 0; i < lib.rules.Count; i++)
        {
            string error = RuleBook.Validate(lib, i);
            Check(error == null, "Карточка " + i + ": " + error);
        }
        var reg = new MaterialRegistry();
        reg.Build(lib, 30);
        return new TestFixture(reg, 777, 1, 3, 6, 30);
    }

    public static void Run()
    {
        bool parallel = SimulationManager.ParallelEnabled;
        int threads = SimulationManager.ParallelThreads;
        var lib = ScriptableObject.CreateInstance<MaterialLibrary>();
        try
        {
            SimulationManager.ParallelEnabled = false;
            lib.FillDefaults();
            Check(lib.materials[6].Stains==StainMode.Off && lib.materials[19].Stains==StainMode.Off &&
                lib.materials[31].Stains==StainMode.Liquid,"Следы воды и крови по умолчанию");
            lib.materials[6].stainMode=StainMode.Wet;
            lib.materials[6].wetness=.42f;
            lib.materials[31].stainMode=StainMode.Custom;
            lib.materials[31].stainColor=Color.red;
            lib.ImportJson(lib.ExportJson());
            Check(lib.materials[6].Stains==StainMode.Wet && lib.materials[6].Wetness==.42f &&
                lib.materials[31].Stains==StainMode.Custom && lib.materials[31].stainColor==Color.red,"Настройки следов в JSON");
            lib.FillDefaults();
            lib.materials.RemoveRange(21,lib.materials.Count-21);
            lib.rules.RemoveAll(r=>r.materialX=="Acid");
            var oldJson = lib.ExportJson();
            lib.FillDefaults();
            lib.ImportJson(oldJson);
            Check(lib.materials[21].name == "Asphalt" && lib.materials[21].id == 21 &&
                lib.materials[20].name == "Хлопок" && lib.materials[22].name == "Gravel" &&
                lib.materials[23].name == "RoadPaint" && lib.materials[24].name == ChainLink.Name &&
                lib.materials[25].name == "Провод" && lib.materials[25].id == 25 &&
                lib.materials[26].name == "Clay" && lib.materials[26].id == 26 &&
                lib.materials[27].name == "Glass" && lib.materials[27].id == 27, "Старые ID после добавления стекла");
            Check(lib.materials[28].name=="Acid" && lib.materials[29].name=="Hull" &&
                lib.materials[30].name=="Steel" && lib.materials[31].name=="Blood" &&
                lib.materials[31].kind==MatKind.Liquid,"Миграция состава деревни и крови");
            // В старой базе после пользовательского клона не было материалов забега.
            lib.materials.RemoveRange(28,4);
            lib.rules.RemoveAll(r=>r.materialX=="Acid");
            lib.materials[27].name="Старый клон";
            var withClone=lib.ExportJson();
            lib.FillDefaults();
            lib.ImportJson(withClone);
            Check(lib.materials[27].name=="Старый клон" && lib.materials[28].name=="Glass" &&
                lib.materials[28].id==28,"Стекло перезаписало пользовательский материал");
            lib.FillDefaults();
            lib.ImportJson(oldJson);
            lib.materials[24].kind=MatKind.Solid;
            lib.materials[24].clothHole=0;
            lib.ImportJson(lib.ExportJson());
            Check(lib.materials[24].kind==MatKind.Cloth && lib.materials[24].clothHole==5,"Обновление старой рабицы");
            var json = lib.ExportJson();
            lib.rules.Clear();
            lib.ImportJson(json);
            Check(lib.rules.Count == 21 && lib.rules.FindAll(r=>r.materialX=="Acid").Count==3 && lib.materials[15].stateKind == StateKind.Timer, "Библиотека JSON");
            var cotton = lib.materials[20];
            var fire = lib.rules.Find(r => r.materialX == cotton.name && r.materialY == "Fire");
            var water = lib.rules.Find(r => r.materialX == cotton.name && r.materialY == "Water");
            Check(cotton.kind == MatKind.Cloth && cotton.absorbency == .5f && cotton.strength == 8f &&
                fire?.sets[0].results[0].material == "Fire" &&
                water?.sets[0].results[0].mass == MassMode.Move &&
                water.sets[0].results[0].material == cotton.name, "Хлопок и реакции после JSON");
            StepRate(lib);
            Plants(lib);
            DistantBurning(lib);
            Burning(lib);
            Mass(lib);
            ContactVolume(lib);
            Mixtures(lib);
            Cards(lib);
            Weights(lib);
            ParallelWorlds(lib);
        }
        finally
        {
            SimulationManager.ParallelEnabled = parallel;
            SimulationManager.ParallelThreads = threads;
            if (Application.isPlaying) UnityEngine.Object.Destroy(lib);
            else UnityEngine.Object.DestroyImmediate(lib);
        }
    }

    static void StepRate(MaterialLibrary lib)
    {
        var reg = new MaterialRegistry();
        reg.Build(lib, 30);
        int fire = lib.materials.FindIndex(m => m.name == "Fire");
        float chance = reg.lifeCh[fire];
        Check(reg.StepsPerSecond == 30 && chance > 0, "Распад при создании реестра");
        reg.SetStepRate(lib, 60);
        Check(reg.StepsPerSecond == 60 && Mathf.Approximately(reg.lifeCh[fire] * 2, chance) &&
            reg.lifeCh[0] == 0, "Время жизни при смене частоты тиков");
    }

    static void Plants(MaterialLibrary lib)
    {
        var copy = lib.materials[18].Copy();
        copy.passThrough = false;
        Check(lib.materials[18].passThrough && lib.materials[17].parting > 0 &&
            lib.materials[19].kind == MatKind.Liquid, "Растения после копирования и JSON");
        Check(lib.materials[9].pattern == SurfacePattern.Ice && lib.materials[10].kind == MatKind.Effect
            && lib.materials[6].pattern == SurfacePattern.Ripples, "Поверхности и огонь после JSON");
        var fixture = Fixture(lib);
        var stems = fixture.Make(2, 20, 1);
        for (int x = 0; x < 2; x++)
        {
            stems.ops.Create(stems.w.Idx(x, 13, 0), 2);
            for (int y = 14; y <= 18; y++) stems.ops.Create(stems.w.Idx(x, y, 0), 17);
        }
        stems.sim.Step();
        Check(stems.w.g[stems.w.Idx(0, 18, 0)] == 17, "Стебель через границу чанка");
        stems.ops.Clear(stems.w.Idx(0, 15, 0));
        for (int j = 0; j < 12; j++) stems.sim.Step();
        Check(stems.w.g[stems.w.Idx(0, 14, 0)] == 17 && stems.w.g[stems.w.Idx(0, 18, 0)] == 0 &&
            stems.w.g[stems.w.Idx(1, 18, 0)] == 17, "Срезанный стебель держится за соседний");
        stems.ops.Clear(stems.w.Idx(1, 13, 0));
        for (int j = 0; j < 12; j++) stems.sim.Step();
        Check(stems.w.g[stems.w.Idx(1, 18, 0)] == 0, "Высокая трава лишилась почвы");
        var e = fixture.Make(1, 3, 1);
        int middle = e.w.Idx(0, 1, 0);
        e.ops.Create(e.w.Idx(0, 2, 0), 8);
        e.ops.Create(middle, 18);
        e.ops.Create(0, 6, .375f);
        e.sim.Step();
        Check(e.w.g[middle] == 0 && e.w.g[0] == 19 && e.w.mass[0] == .375f &&
            e.ops.createdMass == 0 && e.ops.destroyedMass == 0, "Листва и неполная клетка воды");
        var tree = fixture.Make(18, 3, 1);
        var particles = new FreeParticles(tree.w, tree.ops, fixture.reg, 32);
        particles.SetLibrary(lib);
        tree.sim.SetParticles(particles);
        int trunk = tree.w.Idx(14, 1, 0), leaf = tree.w.Idx(16, 1, 0);
        tree.ops.Create(trunk, 8);
        tree.ops.Create(tree.w.Idx(15, 1, 0), 18);
        tree.ops.Create(leaf, 18);
        tree.ops.Create(tree.w.Idx(2, 0, 0), 2);
        int grass = tree.w.Idx(2, 1, 0);
        tree.ops.Create(grass, 17);
        tree.sim.Step();
        Check(tree.w.g[grass] == 17 && tree.w.g[leaf] == 18, "Опора кроны через границу чанка");
        tree.ops.Clear(trunk);
        tree.ops.Clear(tree.w.Idx(2, 0, 0));
        for (int j = 0; j < 12; j++) tree.sim.Step();
        Check(particles.DetailCount == 0, "Крона без опоры не создаёт осколков");
        particles.BodyDebris(Vector3.zero, 18, Vector3.up, 10);
        Check(particles.DetailCount == 0, "Листва не даёт осколков при взрыве");
        particles.BodyDebris(Vector3.zero, 8, Vector3.up, 10);
        Check(particles.DetailCount > 0, "Щепки древесины остались");
        particles.Dispose();
        Check(tree.w.g[grass] == 0 && tree.w.g[leaf] == 0, "Растения без опоры");
    }

    static void DistantBurning(MaterialLibrary lib)
    {
        var fix = Fixture(lib);
        var e = fix.Make(48, 1, 1);
        e.sim.useLevels = e.sim.useSleep = true;
        e.sim.fullRadius = 0;
        e.sim.reducedPeriod = 32;
        e.sim.SetFocus(0, 0, 0);
        int i = e.w.Idx(40, 0, 0);
        e.ops.Create(i, 15);
        e.w.state[i] = 65;
        for (int t = 1; t <= 62; t++)
        {
            e.sim.Step();
            if (t == 30 || t == 62)
                Check(e.w.state[i] == 65 - t, "Дальний очаг учитывает прошедшие тики");
        }
        e.sim.Step();
        e.sim.Step();
        e.sim.SetFocus(40, 0, 0);
        e.sim.Step();
        Check(e.w.g[i] == 16 && e.w.state[i] == 0, "Догорание при переходе из Reduced в Full");

        e.sim.SetFocus(0, 0, 0);
        e.ops.Create(i, 15);
        e.w.state[i] = 60;
        for (int t = 66; t <= 126; t++) e.sim.Step();
        Check(e.w.g[i] == 16 && e.w.state[i] == 0, "Пепел без возвращения игрока");

        // Сравниваем с обычным исполнителем тех же строк, включая выбор места для пламени.
        var reference = Fixture(lib);
        reference.reg.tickRules[15].pulse = null;
        var a = fix.Make(18, 5, 6);
        var b = reference.Make(18, 5, 6);
        foreach (var scene in new[] { a, b })
            for (int x = 1; x < 18; x++)
            {
                int cell = scene.w.Idx(x, 1, 2);
                scene.ops.Create(cell, 15);
                scene.w.state[cell] = (byte)(50 + x);
            }
        for (int t = 0; t < 70; t++)
        {
            a.sim.Step();
            b.sim.Step();
            for (int j = 0; j < a.w.Length; j++)
                if (a.w.g[j] != b.w.g[j] || a.w.state[j] != b.w.state[j] || a.w.moved[j] != b.w.moved[j])
                    throw new InvalidOperationException($"Горение и карточка разошлись на тике {t}, клетка {j}");
        }
    }

    static void Burning(MaterialLibrary lib)
    {
        lib.rules.Find(r => r.materialX == "Wood" && r.materialY == "Fire").sets[0].weight = 100;
        var fix = Fixture(lib);
        var e = fix.Make(2, 1, 1);
        e.sim.useSleep = true;
        e.sim.sleepAfter = 1;
        e.ops.Create(0, 10);
        e.ops.Create(1, 8);
        e.sim.Step();
        int life = e.w.state[1];
        Check(e.w.g[1] == 15 && life >= 60 && life <= 150, "Поджог и случайный таймер");
        e.ops.Clear(0);
        for (int k = life - 1; k > 0; k--)
        {
            e.sim.Step();
            Check(e.w.state[1] == k && !e.w.chunkSleep[0], "Таймер или сон горящего блока");
        }
        e.sim.Step();
        Check(e.w.g[1] == 16 && e.w.state[1] == 0, "Догорание до пепла");
        e.ops.Create(1, 15); e.w.state[1] = 1;
        e.ops.Create(0, 6, 0.375f);
        e.sim.Step();
        Check(e.w.g[1] == 8 && e.w.state[1] == 0 && e.w.g[0] == 12 && e.w.mass[0] == 0.375f,
            "Тушение до истечения таймера");
    }

    static void Mass(MaterialLibrary lib)
    {
        foreach (var card in lib.rules) card.sets[0].weight = 100;
        var e = Fixture(lib).Make(2, 1, 1);
        e.ops.Create(0, 6, 0.625f);
        e.ops.Create(1, 3);
        e.sim.Step();
        Check(e.w.g[0] == 0 && e.w.g[1] == 4 && e.w.mass[1] == 0.625f, "Впитывание воды");
        e.ops.Create(0, 10);
        e.sim.Step();
        Check(e.w.g[0] == 12 && e.w.mass[0] == 0.625f && e.w.g[1] == 3 && e.w.mass[1] == 0 &&
            e.ops.createdMass == 0 && e.ops.destroyedMass == 0, "Возврат той же массы в пар");
    }

    static void ContactVolume(MaterialLibrary lib)
    {
        var fix = Fixture(lib);
        foreach (float volume in new[] { 0.125f, 1f, 1.015625f })
        {
            var e = fix.Make(1, 4, 1);
            e.ops.Create(e.w.Idx(0, 0, 0), 3);
            e.ops.Create(e.w.Idx(0, 1, 0), 6, volume);
            e.ops.Create(e.w.Idx(0, 2, 0), 6, 1f);
            e.ops.Create(e.w.Idx(0, 3, 0), 6, .5f);
            e.sim.Step();
            // Поток сверху уже мог снова заполнить клетку контакта.
            Check(e.w.g[0] == 4 && e.w.mass[0] == volume &&
                Math.Abs(fix.LiquidMass(e) - 1.5f) < 1e-5f &&
                e.ops.createdMass == 0 && e.ops.destroyedMass == 0,
                "Мокрый песок получил ровно весь объём контактной клетки");
        }

        // Контакт через границу чанка до первого шага потока.
        var side = fix.Make(18, 1, 1);
        int dirt = side.w.Idx(15, 0, 0), source = side.w.Idx(16, 0, 0), next = side.w.Idx(17, 0, 0);
        side.ops.Create(dirt, 2);
        side.w.SetMixture(source, Mix(7, 6));
        side.ops.Create(next, 6, 1f);
        side.sim.adaptiveLiquid = true;
        side.sim.liquidRateMax = 1;
        side.sim.Step();
        Check(side.w.g[dirt] == 5 && side.w.mass[dirt] == .25f &&
            side.w.g[source] == 7 && side.w.mass[source] == .75f && !side.w.IsMixed(source) &&
            side.w.g[next] == 6 && side.w.mass[next] == 1f,
            "Грязь забирает всю воду из смеси, но не масло и не воду соседа");
    }

    static LiquidMix Mix(byte main, byte minor, float volume = 0.25f)
    {
        var mix = LiquidMix.Pure(main, 0.75f);
        Check(mix.Add(minor, volume), "Сборка смеси");
        return mix;
    }

    static void Mixtures(MaterialLibrary lib)
    {
        var e = Fixture(lib).Make(2, 1, 1);
        e.ops.Create(0, 3);
        e.w.SetMixture(1, Mix(7, 6));
        e.sim.Step();
        Check(e.w.g[0] == 4 && e.w.mass[0] == 0.25f && e.w.g[1] == 7 && e.w.mass[1] == 0.75f &&
            !e.w.IsMixed(1) && e.ops.destroyedMass == 0, "Песок забрал только примесь воды");

        lib.rules.Clear();
        byte inert = (byte)lib.materials.Count;
        lib.materials.Add(new MatDef { id = inert, name = "Inert", kind = MatKind.Liquid });
        var card = new Rule { materialX = "Water", materialY = "Oil" };
        card.condX.maxMass = 0.25f;
        card.condY.minMass = card.condY.maxMass = 0.125f;
        card.sets.Add(new ResultSet { results = {
            new RuleResult { material = "Oil" },
            new RuleResult { target = ResultTarget.Y, material = "Air", mass = MassMode.Destroy }
        } });
        lib.rules.Add(card);
        e = Fixture(lib).Make(17, 1, 1);
        int x = e.w.Idx(16, 0, 0), y = e.w.Idx(15, 0, 0);
        e.w.SetMixture(x, Mix(inert, 6));
        e.w.SetMixture(y, Mix(inert, 7, 0.125f));
        var scheduler = new SimScheduler(e.ctx);
        scheduler.UpdateSleep(1);
        Check(!e.w.chunkSleep[0] && !e.w.chunkSleep[1], "Контакт двух примесей через грань допускает сон");
        // Проверяем доли в самих X/Y до выравнивания потоком.
        e.sim.adaptiveLiquid = true;
        e.sim.liquidRateMax = 1;
        e.sim.Step();
        Check(e.w.Mixture(x).Amount(7) == 0.25f && e.w.Mixture(x).Amount(inert) == 0.75f &&
            e.w.g[y] == inert && e.w.mass[y] == 0.75f && e.ops.destroyedMass == 0.125f,
            "Условия массы и изменение только выбранных долей X/Y");

        card.materialY = "Stone";
        card.condY = new RuleCond();
        card.sets[0].results.Clear();
        card.sets[0].results.Add(new RuleResult { material = "FrozenWater" });
        var fix = Fixture(lib);
        e = fix.Make(3, 1, 1);
        e.ops.Create(0, 1);
        e.w.SetMixture(1, Mix(7, 6));
        e.sim.Step();
        Check(e.w.g[1] == 13 && e.w.mass[1] == 0.25f && e.w.g[2] == 7 && e.w.mass[2] == 0.75f &&
            e.ops.destroyedMass == 0, "Замёрзла только вода, масло перемещено");
        e = fix.Make(2, 1, 1);
        e.ops.Create(0, 1);
        e.w.SetMixture(1, Mix(7, 6));
        e.sim.Step();
        Check(e.w.Mixture(1).Amount(6) == 0.25f && e.w.Mixture(1).Amount(7) == 0.75f &&
            e.ops.destroyedMass == 0, "Без места для масла замерзание отменяется");

        card.trigger = RuleTrigger.Tick;
        card.sets[0].results[0].target = ResultTarget.Area;
        e = Fixture(lib).Make(2, 1, 1);
        e.w.SetMixture(0, Mix(7, 6));
        e.sim.Step();
        Check(e.w.g[0] == 13 && e.w.mass[0] == 0.25f && e.w.g[1] == 7 && e.w.mass[1] == 0.75f,
            "Area не замораживает повторно вытесненное масло");
        card.sets[0].results.Clear();
        card.sets[0].results.Add(new RuleResult { material = "Oil", mass = MassMode.Create, amount = 0.125f });
        card.sets[0].results.Add(new RuleResult { material = "Air", mass = MassMode.Destroy });
        e = Fixture(lib).Make(1, 1, 1);
        e.w.SetMixture(0, Mix(7, 6));
        e.sim.Step();
        Check(e.w.g[0] == 7 && e.w.mass[0] == 0.75f && e.ops.createdMass == 0.125f &&
            e.ops.destroyedMass == 0.375f, "После слияния строка уничтожила только созданную долю");

        card.sets[0].results.Clear();
        card.sets[0].results.Add(new RuleResult { action = ResultAction.Call, function = "Spawn",
            material = "FrozenWater", mass = MassMode.Move, amount = 0.125f,
            args = new[] { 3f, 2f, 3f, (float)Direction.Right } });
        fix = Fixture(lib);
        e = fix.Make(4, 1, 1);
        e.w.SetMixture(0, Mix(7, 6));
        new SimScheduler(e.ctx).UpdateSleep(1);
        Check(!e.w.chunkSleep[0], "Таймер примеси не даёт чанку заснуть");
        e.sim.Step();
        Check(e.w.g[0] == 7 && e.w.mass[0] == 0.75f && e.w.g[1] == 13 && e.w.mass[1] == 0.125f &&
            e.w.g[2] == 13 && e.w.mass[2] == 0.125f && e.w.g[3] == 0 &&
            e.ops.createdMass == 0 && e.ops.destroyedMass == 0, "Отложенный Spawn исчерпал только примесь");
        e = fix.Make(1, 1, 1);
        e.w.SetMixture(0, Mix(7, 6, 1e-6f));
        new SimScheduler(e.ctx).UpdateSleep(1);
        Check(e.w.chunkSleep[0], "Доля на пороге не запускает карточку");
        lib.materials.RemoveAt(inert);
    }

    static void Cards(MaterialLibrary lib)
    {
        lib.rules.Clear();
        var rule = new Rule { materialX = "Wood", materialY = "Stone" };
        lib.rules.Add(rule);
        lib.rules.Add(new Rule { materialX = "Stone", materialY = "Wood" });
        Check(RuleBook.Validate(lib, 1) != null, "Обратный дубль не отклонён");
        lib.rules.RemoveAt(1);
        rule.condX.minMass = 0.1f;
        rule.condX.maxMass = 0.7f;
        rule.condY.spaces.Add(new SpaceCondition { direction = Direction.Up });
        rule.condY.stateOp = CmpOp.Eq;
        rule.condY.stateValue = 7;
        rule.sets.Add(new ResultSet { weight = 0, results = { new RuleResult { material = "Dirt" } } });
        var row = new RuleResult { action = ResultAction.Call, function = "Missing" };
        rule.sets.Add(new ResultSet { results = { row } });
        Check(RuleBook.Validate(lib, 0) != null, "Неизвестная функция");
        row.action = ResultAction.SetMaterial; row.material = "BurningWood";
        row.stateMode = StateSetMode.Set; row.stateMin = 2;
        rule.sets[0].weight = 1;
        Check(RuleBook.Validate(lib, 0) != null, "Превышение суммы весов");
        rule.sets[0].weight = 0;
        rule.sets[1].results.Add(new RuleResult { action = ResultAction.AddState, stateMin = 4 });
        rule.sets[1].results.Add(new RuleResult { material = "Dirt", chance = 0 });
        var e = Fixture(lib).Make(2, 2, 1);
        row.material = "Dirt"; rule.sets.Clear(); // активный снимок не должен измениться
        e.ops.Create(0, 1); e.ops.Create(1, 8);
        e.w.state[0] = 7; e.w.mass[1] = 0.8f;
        e.sim.Step();
        Check(e.w.g[1] == 8, "Верхняя граница массы X");
        e.w.mass[1] = 0.5f;
        e.ops.Create(e.w.Idx(0, 1, 0), 1);
        e.sim.Step();
        Check(e.w.g[1] == 8, "Место над Y занято");
        e.ops.Clear(e.w.Idx(0, 1, 0));
        e.sim.Step();
        Check(e.w.g[1] == 15 && e.w.state[1] == 6, "Условия, набор, порядок строк и снимок");
    }

    static void Weights(MaterialLibrary lib)
    {
        lib.rules.Clear();
        var card = new Rule { trigger = RuleTrigger.Tick, materialX = "Wood" };
        card.sets.Add(new ResultSet { weight = 25, results = { new RuleResult { material = "Stone" } } });
        card.sets.Add(new ResultSet { weight = 35, results = { new RuleResult { material = "Dirt" } } });
        lib.rules.Add(card);
        var e = Fixture(lib).Make(16, 1, 16);
        for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++) e.ops.Create(e.w.Idx(x, 0, z), 8);
        e.sim.Step();
        var seen = new bool[9];
        for (int i = 0; i < 256; i++)
        {
            float roll = RuleBook.Roll(RuleBook.Hash(777, 1, i, 1));
            int expected = roll < .25f ? 1 : roll < .6f ? 2 : 8;
            Check(e.w.g[i] == expected, "Выбор набора с остатком до 100%");
            seen[expected] = true;
        }
        Check(seen[1] && seen[2] && seen[8], "Оба набора и пустой исход");
    }

    static void ParallelWorlds(MaterialLibrary lib)
    {
        lib.FillDefaults();
        lib.rules.Add(new Rule { trigger = RuleTrigger.Tick, materialX = "Dirt",
            sets = { new ResultSet { results = {
                new RuleResult { action = ResultAction.Call, function = "Explode",
                    target = ResultTarget.Area, args = new[] { 4f, 100f, 0f, 1f } }
            } } } });
        lib.rules.Add(new Rule { trigger = RuleTrigger.Tick, materialX = "Ice",
            sets = { new ResultSet { results = {
                new RuleResult { action = ResultAction.Call, function = "Spawn", material = "Water",
                    mass = MassMode.Create, amount = 0.25f, args = new[] { 3f, 2f, 3f, (float)Direction.Right } },
                new RuleResult { material = "Stone" }
            } } } });
        var fix = Fixture(lib);
        var a = Build(fix); var b = Build(fix);
        double start = TestFixture.SumMass(a.w);
        SimulationManager.ParallelThreads = 4;
        for (int tick = 0; tick < 80; tick++)
        {
            SimulationManager.ParallelEnabled = false;
            a.sim.Step();
            SimulationManager.ParallelEnabled = true;
            b.sim.Step();
            for (int i = 0; i < a.w.Length; i++)
                if (a.w.g[i] != b.w.g[i] || a.w.state[i] != b.w.state[i] || a.w.moved[i] != b.w.moved[i] ||
                    BitConverter.SingleToInt32Bits(a.w.mass[i]) != BitConverter.SingleToInt32Bits(b.w.mass[i]))
                    throw new InvalidOperationException($"Расхождение потоков: тик {tick}, клетка {i}");
            Check(a.ops.createdMass == b.ops.createdMass && a.ops.destroyedMass == b.ops.destroyedMass &&
                a.ops.removedMass == b.ops.removedMass, "Расхождение счётчиков");
            double balance = start + a.ops.createdMass - a.ops.destroyedMass - a.ops.removedMass - TestFixture.SumMass(a.w);
            Check(Math.Abs(balance) < 0.0001 * start, "Баланс массы: " + balance);
            if (tick == 0)
            {
                Check(a.w.g[a.w.Idx(16, 4, 1)] == 0 && a.w.g[a.w.Idx(17, 4, 1)] == 14, "Взрыв через грань и прочность");
                Check(a.ops.createdMass == 1.5f && a.ops.destroyedMass == 1f, "Поток Spawn и взрыв");
            }
        }
    }

    static Env Build(TestFixture fix)
    {
        var e = fix.Make(64, 9, 6);
        e.sim.useSleep = true;
        for (int x = 0; x < 64; x += 32)
        {
            e.ops.Create(e.w.Idx(x + 15, 4, 1), 2);
            int wall = e.w.Idx(x + 16, 4, 1);
            e.ops.Create(wall, 1); e.w.mass[wall] = 0.5f;
            e.ops.Create(e.w.Idx(x + 17, 4, 1), 14);
            e.ops.Create(e.w.Idx(x + 15, 8, 5), 9);
            int fire = e.w.Idx(x + 5, 5, 2);
            e.ops.Create(fire, 15); e.w.state[fire] = 47;
            e.ops.Create(e.w.Idx(x + 6, 5, 2), 8);
            e.ops.Create(e.w.Idx(x + 25, 3, 3), 6, 1f);
            e.ops.Create(e.w.Idx(x + 25, 5, 3), 3);
        }
        return e;
    }
}
