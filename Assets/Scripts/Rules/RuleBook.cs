using System;
using System.Collections.Generic;

namespace CellRules
{
    public enum ParamType { Number, Integer, Choice }

    public sealed class FuncInfo
    {
        public string name;
        public string[] paramNames;
        public ParamType[] types;
        public float[] defaults;
        public string[][] choices;
        public bool needsMaterial;
        public Func<RuleEnv, bool> fn;
    }

    // Контекст вызова действителен только во время выполнения строки.
    public readonly struct RuleEnv
    {
        internal readonly ReactionSystem engine;
        internal readonly CompiledResult row;
        public readonly int cell, x, y, owner;
        public readonly uint hash;
        public SimContext c => engine.Context;
        public byte Material => row.mat;
        public float Arg(int i) => row.src.args[i];
        public bool ChangeMaterial() => engine.Change(this, cell);

        internal RuleEnv(ReactionSystem engine, CompiledResult row, int cell, int x, int y, int owner, uint hash)
        {
            this.engine = engine; this.row = row; this.cell = cell;
            this.x = x; this.y = y; this.owner = owner; this.hash = hash;
        }
    }

    internal sealed class CompiledResult
    {
        internal RuleResult src;
        internal byte mat;
        internal FuncInfo function;
    }

    internal sealed class CompiledRule
    {
        internal int id, mx;
        internal bool surface;
        internal RuleCond x, y;
        internal float[] thresholds;
        internal CompiledResult[][] sets;
        internal CompiledResult pulse;
        internal byte residue;

        // Безусловный таймер горения. Любая другая структура карточки
        // остаётся у общего интерпретатора, включая условия и перенос массы.
        internal void CompileCountdown(MaterialRegistry reg)
        {
            if (reg.kind[mx] != MatKind.Solid || reg.stateKind[mx] != StateKind.Timer ||
                x.minMass != 0 || x.maxMass != 0 || x.stateOp != CmpOp.Any || x.spaces.Count != 0 ||
                sets.Length != 1 || thresholds[0] != 1 || sets[0].Length != 3) return;
            var rows = sets[0];
            var step = rows[0].src;
            var spawn = rows[1].src;
            var end = rows[2].src;
            if (step.target != ResultTarget.X || step.action != ResultAction.AddState ||
                step.stateMin != -1 || step.chance != 1 ||
                spawn.target != ResultTarget.X || spawn.action != ResultAction.Call ||
                spawn.function != "Spawn" || spawn.args[0] != 1 || spawn.args[1] != 0 || spawn.args[2] != 1 ||
                spawn.mass != MassMode.Keep || reg.kind[rows[1].mat] != MatKind.Effect ||
                end.target != ResultTarget.X || end.action != ResultAction.Call ||
                end.function != "TransformAtZero" || end.chance != 1 || end.mass != MassMode.Keep ||
                reg.kind[rows[2].mat] != MatKind.Powder || reg.stateKind[rows[2].mat] != StateKind.None) return;
            pulse = rows[1];
            residue = rows[2].mat;
        }
    }

    // Реестр функций общий, но таблицы, seed, тик и очереди принадлежат конкретному миру.
    public static class RuleBook
    {
        static readonly Dictionary<string, FuncInfo> funcs = new Dictionary<string, FuncInfo>();
        public static IEnumerable<FuncInfo> AllFuncs => funcs.Values;
        public static bool TryGetFn(string name, out FuncInfo f) => funcs.TryGetValue(name ?? "", out f);

        static RuleBook()
        {
            Register(new FuncInfo
            {
                name = "Spawn", needsMaterial = true,
                paramNames = new[] { "Количество", "Форма", "Радиус", "Направление" },
                defaults = new[] { 1f, 0f, 1f, 0f },
                types = new[] { ParamType.Integer, ParamType.Choice, ParamType.Integer, ParamType.Choice },
                choices = new string[][] { null, new[] { "Одна клетка", "Шар", "Поток" }, null,
                    new[] { "Любое", "Вверх", "Вниз", "Влево", "Вправо", "Вперёд", "Назад" } },
                fn = e => e.engine.Spawn(e)
            });
            Register(new FuncInfo
            {
                name = "Explode",
                paramNames = new[] { "Радиус", "Энергия", "Доля осколков (0–1)", "Разрушать твёрдое" },
                defaults = new[] { 3f, 50f, 0.25f, 1f },
                types = new[] { ParamType.Number, ParamType.Number, ParamType.Number, ParamType.Choice },
                choices = new string[][] { null, null, null, new[] { "Нет", "По прочности" } },
                fn = e => e.engine.Explode(e)
            });
            Register(new FuncInfo
            {
                name = "TransformAtZero", needsMaterial = true,
                fn = e => e.c.w.state[e.cell] == 0 && e.ChangeMaterial()
            });
        }

        public static void Register(FuncInfo f)
        {
            if (f == null || string.IsNullOrWhiteSpace(f.name) || f.fn == null)
                throw new ArgumentException("Нужны имя и обработчик функции");
            f.paramNames ??= Array.Empty<string>();
            int n = f.paramNames.Length;
            f.defaults ??= new float[n];
            f.types ??= new ParamType[n];
            f.choices ??= new string[n][];
            if (f.types.Length != n || f.defaults.Length != n || f.choices.Length != n)
                throw new ArgumentException("Не совпадает количество параметров " + f.name);
            for (int i = 0; i < n; i++)
                if (f.types[i] == ParamType.Choice && (f.choices[i] == null || f.choices[i].Length == 0))
                    throw new ArgumentException("Пустой список вариантов " + f.paramNames[i]);
            funcs.Add(f.name, f);
        }

        internal static uint Mix(uint x)
        {
            x ^= x >> 16; x *= 0x7FEB352Du;
            x ^= x >> 15; x *= 0x846CA68Bu;
            return x ^ (x >> 16);
        }

        internal static uint Hash(uint seed, int tick, int cell, int rule)
            => Mix(Mix(Mix(seed ^ (uint)tick * 0x85EBCA6Bu) ^ (uint)cell * 0xC2B2AE35u) ^ (uint)rule * 0x27D4EB2Fu);
        internal static float Roll(uint hash) => (hash & 0xFFFFFF) / 16777216f;

        internal static void Shuffle6(uint hash, Span<int> order)
        {
            for (int k = 0; k < 6; k++) order[k] = k;
            for (int a = 5; a > 0; a--)
            {
                int b = (int)(Mix(hash + (uint)a) % (uint)(a + 1));
                int t = order[a]; order[a] = order[b]; order[b] = t;
            }
        }

        static bool Between(float x, float min, float max) => x >= min && x <= max;
        static string Check(RuleCond c)
        {
            if (c == null || c.spaces == null) return "нет условий";
            if (c.stateOp > CmpOp.Ge) return "неизвестное сравнение";
            if (!Between(c.minMass, 0, float.MaxValue) || !Between(c.maxMass, 0, float.MaxValue) ||
                (c.maxMass > 0 && c.minMass > c.maxMass)) return "неверный диапазон массы";
            if (c.stateValue < 0 || c.stateValue > 255) return "состояние вне 0–255";
            // Даже при проверке со стороны Y области чтения двух одноцветных чанков не пересекаются.
            foreach (var s in c.spaces)
                if (s == null || s.direction > Direction.Back || s.count < 1 || s.radius < 1 || s.radius > VoxelWorld.ChunkSize / 2 - 1)
                    return "нужны радиус 1–7 и положительное число мест";
            return null;
        }

        static string Check(RuleResult r, RuleTrigger trigger, Dictionary<string, int> ids)
        {
            if (r == null || !Between(r.chance, 0, 1)) return "неверный шанс";
            if (r.direction > Direction.Back || r.target > ResultTarget.Area || r.action > ResultAction.SetState ||
                r.noSpace > NoSpaceMode.Displace || r.mass > MassMode.Destroy || r.stateMode > StateSetMode.Reset)
                return "неизвестный параметр результата";
            if (trigger == RuleTrigger.Tick && r.target == ResultTarget.Y) return "у тика нет Y";
            if (r.radius < 1 || r.radius > 32) return "радиус вне 1–32";
            if (!Between(r.amount, 0, float.MaxValue) || (r.mass == MassMode.Create && r.amount == 0))
                return "неверная масса";
            if (r.action == ResultAction.AddState)
                return Between(r.stateMin, -255, 255) ? null : "приращение вне −255…255";
            if (r.stateMode == StateSetMode.Random && !Between(r.stateMax, r.stateMin, 255))
                return "неверный диапазон состояния";
            if (!Between(r.stateMin, 0, 255)) return "состояние вне 0–255";
            if (r.action == ResultAction.SetState) return null;
            if (r.action == ResultAction.Call)
            {
                if (!TryGetFn(r.function, out var f)) return "неизвестная функция «" + r.function + "»";
                for (int k = 0; k < f.defaults.Length; k++)
                {
                    float v = Arg(r, f, k);
                    if (!Between(v, -float.MaxValue, float.MaxValue) ||
                        (f.types[k] != ParamType.Number && v != Math.Truncate(v)) ||
                        (f.choices[k] != null && !Between(v, 0, f.choices[k].Length - 1)))
                        return "параметр «" + f.paramNames[k] + "»";
                }
                if (f.name == "Spawn" && (!Between(Arg(r, f, 2), 1, 32) || !Between(Arg(r, f, 0), 1, 4096)))
                    return "Spawn: радиус 1–32, количество 1–4096";
                if (f.name == "Explode" && (!Between(Arg(r, f, 0), 0.5f, 32) ||
                    Arg(r, f, 1) <= 0 || !Between(Arg(r, f, 2), 0, 1)))
                    return "Explode: радиус 0,5–32, энергия > 0, осколки 0–1";
                if (!f.needsMaterial) return null;
            }
            if (!ids.TryGetValue(r.material ?? "", out int id)) return "неизвестный материал «" + r.material + "»";
            if (id == 0 && r.mass != MassMode.Destroy) return "для Air выберите уничтожение массы";
            if (id == 0 && r.action == ResultAction.Call && r.function == "Spawn") return "Spawn: выберите материал, отличный от Air";
            if (r.mass == MassMode.Move && trigger == RuleTrigger.Tick && r.target == ResultTarget.X &&
                !(r.action == ResultAction.Call && r.function == "Spawn")) return "нет источника Y";
            return null;
        }

        static float Arg(RuleResult r, FuncInfo f, int k)
            => r.args != null && k < r.args.Length ? r.args[k] : f.defaults[k];

        public static string Validate(MaterialLibrary lib, int ruleIndex)
        {
            var ids = new Dictionary<string, int>();
            for (int i = 0; i < lib.materials.Count && i < 255; i++)
            {
                string nm = lib.materials[i].name;
                if (!string.IsNullOrEmpty(nm) && !ids.ContainsKey(nm)) ids.Add(nm, i);
            }
            return Validate(lib, ruleIndex, ids);
        }

        static string Validate(MaterialLibrary lib, int index, Dictionary<string, int> ids)
        {
            var r = lib.rules[index];
            if (r == null || r.sets == null) return "пустая карточка";
            if (r.trigger > RuleTrigger.Tick) return "неизвестный триггер";
            if (!ids.TryGetValue(r.materialX ?? "", out int x)) return "X: неизвестный материал «" + r.materialX + "»";
            bool contact = r.trigger == RuleTrigger.Contact;
            if (contact && !ids.ContainsKey(r.materialY ?? "")) return "Y: неизвестный материал «" + r.materialY + "»";
            if (x == 0 && (!contact || ids[r.materialY] == 0)) return "пустая клетка не тикает";
            for (int k = 0; k < index; k++)
            {
                var other = lib.rules[k];
                if (other == null || !other.enabled || other.trigger != r.trigger) continue;
                if ((other.materialX == r.materialX && (!contact || other.materialY == r.materialY)) ||
                    (contact && other.materialX == r.materialY && other.materialY == r.materialX))
                    return "дубль карточки №" + (k + 1);
            }
            string err = Check(r.condX);
            if (err != null) return "X: " + err;
            if (contact && (err = Check(r.condY)) != null) return "Y: " + err;
            double sum = 0;
            for (int k = 0; k < r.sets.Count; k++)
            {
                var set = r.sets[k];
                string tag = "Набор " + (k + 1) + ": ";
                if (set == null || set.results == null || !Between(set.weight, 0, 100)) return tag + "некорректный вес";
                if ((sum += set.weight) > 100.00001) return tag + "сумма весов больше 100%";
                for (int j = 0; j < set.results.Count; j++)
                {
                    var row = set.results[j];
                    err = Check(row, r.trigger, ids);
                    if (err == null && (row.action == ResultAction.SetMaterial ||
                        (row.action == ResultAction.Call && funcs[row.function].needsMaterial)) &&
                        lib.materials[ids[row.material]].kind == MatKind.Liquid)
                    {
                        if (row.mass == MassMode.Destroy) err = "у жидкости должна быть масса";
                        else if (row.mass == MassMode.Keep && (row.target == ResultTarget.FreeNeighbor ||
                            (row.action == ResultAction.Call && row.function == "Spawn")))
                            err = "для новой жидкости выберите создание или перенос массы";
                    }
                    if (err != null)
                        return tag + "строка " + (j + 1) + ": " + err;
                }
            }
            return null;
        }

        internal static void Build(MaterialLibrary lib, MaterialRegistry reg, Dictionary<string, int> ids)
        {
            int n = reg.n;
            reg.tickRules = new CompiledRule[n];
            reg.contacts = new CompiledRule[n * n];
            for (int i = 0; i < lib.rules.Count; i++)
            {
                var source = lib.rules[i];
                if (source != null && !source.enabled) continue;
                string error = Validate(lib, i, ids);
                if (error != null) { reg.warnings.Add("Карточка №" + (i + 1) + ": " + error); continue; }

                // Полный снимок: UI может менять даже вложенные списки во время фонового шага.
                var r = UnityEngine.JsonUtility.FromJson<Rule>(UnityEngine.JsonUtility.ToJson(source));
                int x = ids[r.materialX];
                var cr = new CompiledRule { surface = !r.worldOnly, id = i + 1, mx = x, x = r.condX, y = r.condY,
                    thresholds = new float[r.sets.Count], sets = new CompiledResult[r.sets.Count][] };
                float sum = 0;
                for (int k = 0; k < r.sets.Count; k++)
                {
                    cr.thresholds[k] = (sum += r.sets[k].weight) * 0.01f;
                    var rows = r.sets[k].results;
                    cr.sets[k] = new CompiledResult[rows.Count];
                    for (int j = 0; j < rows.Count; j++)
                    {
                        var row = rows[j];
                        var result = new CompiledResult { src = row };
                        if (row.action == ResultAction.Call)
                        {
                            var f = result.function = funcs[row.function];
                            var args = new float[f.defaults.Length];
                            for (int p = 0; p < args.Length; p++) args[p] = Arg(row, f, p);
                            row.args = args;
                        }
                        if (ids.TryGetValue(row.material ?? "", out int m)) result.mat = (byte)m;
                        cr.sets[k][j] = result;
                    }
                }
                if (sum == 0) continue;
                reg.hasRule[x] = true;
                if (r.trigger == RuleTrigger.Tick)
                {
                    cr.CompileCountdown(reg);
                    reg.tickRules[x] = cr;
                }
                else
                {
                    int y = ids[r.materialY];
                    reg.contacts[x * n + y] = reg.contacts[y * n + x] = cr;
                    reg.hasRule[y] = true;
                }
            }
        }
    }
}
