using CellRules;

// Контакт вне сетки. Слот 0 — вещество предмета, 1 — компонент мира,
// остальные — зарезервированные места для продуктов. Один буфер на менеджер.
// Выполнение и проверка вместимости происходят до записи в настоящий мир.
internal sealed class StoredReaction
{
    internal readonly VoxelWorld world;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;
    readonly MatKind[] kinds;
    readonly VoxelWorld local = new VoxelWorld(16, 1, 1);
    readonly CellOperations trial;
    readonly ReactionSystem engine;
    readonly int[] location = new int[16];
    int count;
    bool blocked;
    internal float capacity;
    internal byte ResultMaterial => local.g[0];

    internal StoredReaction(VoxelWorld world, CellOperations ops, MaterialRegistry reg, uint seed)
    {
        this.world = world;
        this.ops = ops;
        this.reg = reg;
        kinds = reg.kind;
        trial = new CellOperations(local) { previewOnly = true };
        trial.SetKinds(kinds);
        engine = new ReactionSystem(new SimContext(local, trial, reg, new SimRandom(seed)), null) { stored = this };
    }

    internal bool Matches(VoxelWorld w, CellOperations operations, MaterialRegistry registry) =>
        world == w && ops == operations && reg == registry && kinds == registry.kind;
    internal int Location(int slot) => location[slot];
    internal bool Free(int cell) => world.g[cell] == 0 ? !world.PaneAt(cell) : reg.kind[world.g[cell]] == MatKind.Gas;

    internal bool Supports(RuleResult row)
    {
        if (row.target == ResultTarget.Area || row.noSpace == NoSpaceMode.Displace) return false;
        if (row.action != ResultAction.Call) return true;
        return row.function == "TransformAtZero" ||
            (row.function == "Spawn" && row.args[0] == 1 && row.args[1] == 0);
    }

    void Init(int slot, int cell, byte id, float mass, byte state)
    {
        location[slot] = cell;
        local.g[slot] = id;
        local.mass[slot] = mass;
        local.state[slot] = state;
        local.moved[slot] = false;
    }

    bool Available(int cell)
    {
        if (world.g[cell] != 0 || ops.claim[cell] != 0 || world.PaneAt(cell)) return false;
        for (int i = 0; i < count; i++) if (location[i] == cell) return false;
        return true;
    }

    internal int Place(RuleEnv e, Direction direction)
    {
        int radius = e.row.src.action == ResultAction.Call ? (int)e.Arg(2) : e.row.src.radius;
        var scan = new Neighborhood(world, location[e.cell], radius, direction, e.hash);
        while (count < location.Length && scan.Next(out int j))
        {
            if (!Available(j)) continue;
            Init(count, j, 0, 0, 0);
            return count++;
        }
        blocked = true;
        return -1;
    }

    void Write(int slot, int cell)
    {
        int owner = world.ChunkOf(cell);
        // Уничтожение массы уже учтено пробным запуском.
        world.mass[cell] = 0;
        ops.TransformExact(cell, local.g[slot], owner, local.mass[slot]);
        world.state[cell] = world.newState[cell] = local.state[slot];
        world.newMass[cell] = world.mass[cell];
        world.MarkDirty(cell);
    }

    internal enum Outcome { None, Blocked, Pending, Changed, Removed }

    // Для оболочки передаётся её ID, для содержимого — ID выбранной жидкости.
    internal Outcome Apply(int origin, int cell, byte other, byte id, bool shell,
        ref LiquidMix contents, ref byte state, float limit, int tick, bool ready = true)
    {
        if (id >= reg.n || other >= reg.n) return Outcome.None;
        var card = cell < 0 ? reg.tickRules[id] : reg.contacts[id * reg.n + other];
        if (card == null) return Outcome.None;
        float mass = shell ? contents.Total : contents.Amount(id);
        if (!shell && mass <= 0) return Outcome.None;
        bool mixed = cell >= 0 && world.IsMixed(cell);
        var rest = mixed ? world.Mixture(cell) : default;
        float external = cell < 0 ? 0 : mixed ? rest.Remove(other, rest.Amount(other)) : world.mass[cell];
        if (cell >= 0 && ops.IsLiquid(other) && external <= 0) return Outcome.None;
        Init(0, origin, id, mass, state);
        Init(1, cell, other, external, cell < 0 ? (byte)0 : world.state[cell]);
        count = 2;
        capacity = limit;
        blocked = false;
        trial.createdMass = trial.destroyedMass = 0;
        bool first = card.mx == id;
        bool changed = engine.Run(card, first ? 0 : 1, cell < 0 ? -1 : first ? 1 : 0,
            first ? other : id, 0, tick);
        if (blocked) return Outcome.Blocked;
        if (!changed) return Outcome.None;

        byte result = local.g[0];
        bool removed = shell && result != id && reg.kind[result] != MatKind.Cloth;
        if (removed && !ready) return Outcome.Pending;
        var next = contents;
        float output = local.mass[0];
        bool emit = false;
        if (shell)
        {
            if (output > mass && (!ops.IsLiquid(other) || !next.Add(other, output - mass))) return Outcome.None;
            if (output < mass) next = contents.Scaled(output / mass);
            // Сохранившуюся влагу отделяем от разорванной оболочки.
            emit = removed && result != 0;
            if (emit && ops.IsLiquid(result)) next = default;
            else if (emit) local.mass[0] = 0;
        }
        else
        {
            next.Remove(id, mass);
            if (ops.IsLiquid(result))
            {
                if (output > 0 && !next.Add(result, output)) return Outcome.None;
            }
            else emit = result != 0;
        }

        int target = origin;
        if (emit && (origin == cell || world.g[origin] != 0 || ops.claim[origin] != 0))
        {
            var scan = new Neighborhood(world, origin, 1, Direction.Any, (uint)tick);
            target = -1;
            while (scan.Next(out int j))
                if (Available(j)) { target = j; break; }
            if (target < 0) return Outcome.Blocked;
        }
        if (cell >= 0 && local.moved[1])
        {
            if (mixed)
            {
                if (local.g[1] != 0 && (!ops.IsLiquid(local.g[1]) || !rest.Add(local.g[1], local.mass[1])))
                    return Outcome.None;
                world.SetMixture(cell, rest);
                world.newMass[cell] = world.mass[cell];
                world.MarkDirty(cell);
            }
            else Write(1, cell);
        }
        for (int k = 2; k < count; k++) if (local.moved[k]) Write(k, location[k]);
        if (emit) Write(0, target);
        contents = next;
        state = emit && next.Count == 0 ? (byte)0 : emit ? state : local.state[0];
        int owner = world.ChunkOf(origin);
        ops.AddCreated(owner, trial.createdMass);
        ops.AddDestroyed(owner, trial.destroyedMass);
        return removed ? Outcome.Removed : Outcome.Changed;
    }
}
