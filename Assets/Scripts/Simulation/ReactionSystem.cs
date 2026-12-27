using System;
using CellRules;
using static CellRules.RuleBook;

// Один и тот же набор участников для обхода клеток и проверки сна.
// Воздух и нежидкие материалы участвуют и при нулевой массе.
internal struct ReactionMaterials
{
    const float MinVolume = 1e-6f;
    readonly byte single;
    LiquidMix mix;
    internal readonly int Count;

    internal ReactionMaterials(VoxelWorld w, CellOperations ops, int i, byte material)
    {
        single = material;
        bool liquid = ops.IsLiquid(single);
        mix = liquid && w.IsMixed(i) ? w.Mixture(i) : default;
        Count = mix.Count;
        if (Count == 0 && (!liquid || w.mass[i] > MinVolume)) Count = 1;
    }

    internal bool TryGet(int k, out byte id)
    {
        if (mix.Count == 0) { id = single; return true; }
        id = mix.Id(k);
        return mix.Volume(k) > MinVolume;
    }
}

// Один экземпляр на воркер. Все ссылки на карточки ведут в снимок MaterialRegistry.
internal sealed class ReactionSystem
{
    internal readonly SimContext Context;
    readonly ReactionEvents events;
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly CellOperations ops;

    // id == 0: обычная клетка целиком. После слияния с одноимённой
    // жидкостью последующие строки по-прежнему затрагивают лишь свою долю.
    internal readonly struct Part
    {
        internal readonly byte id;
        internal readonly float volume;
        internal Part(byte id, float volume) { this.id = id; this.volume = volume; }
    }
    internal Part partX, partY;

    internal ReactionSystem(SimContext c, ReactionEvents queue)
    {
        Context = c; events = queue;
        w = c.w; reg = c.reg; ops = c.ops;
    }

    static bool Interior(int i)
    {
        const int bits = VoxelWorld.ChunkBits, mask = VoxelWorld.ChunkMask;
        int x = i & mask, z = (i >> bits) & mask, y = (i >> (2*bits)) & mask;
        return x > 0 && x < mask && z > 0 && z < mask && y > 0 && y < mask;
    }

    internal bool Apply(int x, int y, int z, int i, byte m, int tick)
    {
        int owner = i >> VoxelWorld.ChunkShift;
        events.Visit(i);
        // Даже при пропуске контактов посещение выше обязательно.
        int mask = w.materials.ContactMask(w,i,m,reg.n);
        bool mixed = w.IsMixed(i);
        bool contact = mask != 0;
        // Внутри чанка шесть адресов известны без пересчёта координат.
        // Shuffle6 использует хеш клетки и не сдвигает генератор воркера.
        if (contact && mask != -1 && Interior(i))
        {
            const int zStep = VoxelWorld.ChunkSize, yStep = zStep*zStep;
            var g = w.g;
            int adjacent = (1 << g[i-1]) | (1 << g[i+1]) |
                           (1 << g[i-zStep]) | (1 << g[i+zStep]) |
                           (1 << g[i-yStep]) | (1 << g[i+yStep]);
            contact = (mask & adjacent) != 0;
        }
        else if (contact && !mixed) contact = w.materials.CanContact(w,i,m,reg.n);
        if (!contact && !mixed && reg.tickRules[m] == null) return false;
        Span<int> order = stackalloc int[6];
        if (contact) Shuffle6(Hash(Context.rnd.WorldSeed, tick, i, 0), order);
        bool done = false;
        var here = new ReactionMaterials(w, ops, i, m);
        // Контакт до таймера: вода может потушить блок до очередного уменьшения.
        for (int k = 0; contact && k < 6; k++)
        {
            int d = order[k];
            int nx = x + Dirs.NX[d], ny = y + Dirs.NY[d], nz = z + Dirs.NZ[d];
            if (!w.In(nx, ny, nz)) continue;
            int j = w.Idx(nx, ny, nz);
            if ((mask & (1 << w.g[j])) == 0 || w.moved[j] || events.visited[j] ||
                !w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
            var there = new ReactionMaterials(w, ops, j, w.g[j]);
            for (int a = 0; a < here.Count && !w.moved[j]; a++)
            {
                if (!here.TryGet(a, out m) || m >= reg.n || !reg.hasRule[m]) continue;
                for (int b = 0; b < there.Count; b++)
                {
                    if (!there.TryGet(b, out byte other) || other >= reg.n) continue;
                    var card = reg.contacts[m * reg.n + other];
                    if (card == null) continue;
                    bool first = m == other ? i < j : m == card.mx;
                    done |= Run(card, first ? i : j, first ? j : i, first ? other : m, owner, tick);
                    if (w.moved[i]) return true;
                    if (w.moved[j]) break;
                }
            }
        }
        if (!mixed && reg.tickRules[m]?.pulse != null)
        {
            Burn(reg.tickRules[m], i, owner, tick);
            return true;
        }
        for (int a = 0; a < here.Count; a++)
        {
            if (!here.TryGet(a, out m) || m >= reg.n) continue;
            var timer = reg.tickRules[m];
            if (timer != null) done |= Run(timer, i, -1, 0, owner, tick);
            if (w.moved[i]) break;
        }
        return done;
    }

    // Контакты уже отработали, в том числе тушение. В Reduced списываем
    // сразу прошедшие тики, но выпускаем не более одной клетки пламени.
    void Burn(CompiledRule card, int i, int owner, int tick)
    {
        int life = w.state[i];
        int elapsed = Math.Min(life, w.timerTicks[owner]);
        w.state[i] = (byte)(life - elapsed);
        Mark(i, owner);
        float chance = card.pulse.src.chance;
        if (elapsed > 1) chance = 1f - (float)Math.Pow(1.0 - chance, elapsed);
        // Тот же хеш второй строки первого набора, что и в Run.
        uint h = Hash(Context.rnd.WorldSeed, tick, i, card.id);
        uint hash = Mix(Mix(h ^ 0x9E3779B9u) + 1u);
        if (Roll(hash) < chance)
        {
            partX = partY = default;
            Spawn(new RuleEnv(this, card.pulse, i, i, -1, owner, hash));
        }
        if (w.state[i] == 0) ops.TransformExact(i, card.residue, owner, w.mass[i]);
    }

    Part Select(int cell, byte id) => cell >= 0 && w.IsMixed(cell)
        ? new Part(id, w.Mixture(cell).Amount(id)) : default;

    internal StoredReaction stored;
    bool Check(RuleCond cond, int cell, Part part)
    {
        if (!cond.Check(part.id == 0 ? w.mass[cell] : part.volume, w.state[cell])) return false;
        foreach (var space in cond.spaces)
        {
            var world = stored?.world ?? w;
            var scan = new Neighborhood(world, stored == null ? cell : stored.Location(cell), space.radius, space.direction, 0);
            int left = space.count;
            while (scan.Next(out int j))
                if ((stored == null ? Free(j) : stored.Free(j)) && --left == 0) break;
            if (left != 0) return false;
        }
        return true;
    }

    internal bool Run(CompiledRule card, int x, int y, byte my, int owner, int tick)
    {
        partX = Select(x, (byte)card.mx);
        partY = Select(y, my);
        if (!Check(card.x, x, partX) || (y >= 0 && !Check(card.y, y, partY))) return false;
        for (int attempt = 0; attempt < Context.stepMul; attempt++)
        {
            uint h = Hash(Context.rnd.WorldSeed, tick - attempt, x, card.id);
            float roll = Roll(h);
            int k = 0;
            while (k < card.thresholds.Length && roll >= card.thresholds[k]) k++;
            if (k == card.sets.Length) continue;
            uint setHash = Mix(h ^ (uint)(k + 1) * 0x9E3779B9u);
            var set = card.sets[k];
            bool done = false;
            var glow=stored==null ? ops.weaponResidue : null;
            var tag=glow==null ? default : glow.Match(x,(byte)card.mx,y,my);
            for (int p = 0; p < set.Length; p++)
            {
                var result = set[p];
                var row = result.src;
                uint hash = Mix(setHash + (uint)p);
                if (Roll(hash) >= row.chance) continue;
                int t = row.target == ResultTarget.Y ? y : x;
                var env = new RuleEnv(this, result, t, x, y, owner, hash);
                if (stored != null && !stored.Supports(row)) return false;
                if (row.action == ResultAction.Call && (row.function == "Spawn" || row.function == "Explode"))
                    done |= result.function.fn(env);
                else if (row.target == ResultTarget.Area ||
                    (stored == null && row.target == ResultTarget.FreeNeighbor && row.radius > 1))
                    done |= events.Enqueue(env, AreaAction.Change);
                else
                {
                    if (row.target == ResultTarget.FreeNeighbor)
                    {
                        t = Place(env, row.direction);
                        if (t < 0) continue;
                    }
                    bool changed=Execute(env,t);
                    if(changed && tag.substance!=0)glow.React(t,tag);
                    done |= changed;
                }
            }
            if (done) return true;
        }
        return false;
    }

    internal bool Execute(RuleEnv e, int t)
    {
        var r = e.row.src;
        if (r.action == ResultAction.SetMaterial) return Change(e, t);
        if (r.action == ResultAction.Call)
            return e.row.function.fn(new RuleEnv(this, e.row, t, e.x, e.y, e.owner, e.hash));
        var part = Selected(e, t);
        byte id = part.id == 0 ? w.g[t] : part.id;
        if (part.id != 0 && (part.volume <= 0 || w.Mixture(t).Amount(id) <= 0)) return false;
        if (id == 0 || reg.stateKind[id] == StateKind.None) return false;
        byte old = w.state[t];
        w.state[t] = r.action == ResultAction.AddState
            ? (byte)Math.Max(0, Math.Min(255, old + r.stateMin))
            : State(e, t, old);
        if (old == w.state[t]) return false;
        Mark(t, e.owner);
        return true;
    }

    void Mark(int t, int owner)
    {
        w.SetMoved(t);
        if ((t >> VoxelWorld.ChunkShift) == owner) w.TouchAwake(t);
        else w.MarkDirtyFrom(owner, t);
    }

    byte State(RuleEnv e, int t, byte old)
    {
        var r = e.row.src;
        switch (r.stateMode)
        {
            case StateSetMode.Keep: return old;
            case StateSetMode.Random:
                return (byte)(r.stateMin + Mix(e.hash ^ (uint)t ^ 0x15C27Bu) % (uint)(1 + r.stateMax - r.stateMin));
            case StateSetMode.Set: return (byte)r.stateMin;
            default: return 0;
        }
    }

    Part Selected(RuleEnv e, int t) => t == e.x ? partX : t == e.y ? partY : default;

    void SetSelected(RuleEnv e, int t, Part part)
    {
        if (t == e.x) partX = part;
        else if (t == e.y) partY = part;
    }

    // Сначала рассчитываем обе стороны на копиях. Нельзя списать источник
    // Move или изменить счётчики, пока для остатка не нашлось места.
    bool Split(int t, Part part, float limit, out float amount, out LiquidMix rest)
    {
        if (part.id == 0)
        {
            rest = default;
            amount = limit > 0 ? Math.Min(limit, w.mass[t]) : w.mass[t];
            // У сторонней смеси в области действия не выбрана доля.
            return !w.IsMixed(t);
        }
        rest = w.Mixture(t);
        amount = rest.Remove(part.id, limit > 0 ? Math.Min(limit, part.volume) : part.volume);
        return amount > 0;
    }

    void SaveMix(int t, LiquidMix mix, int owner)
    {
        w.SetMixture(t, mix);
        w.MarkDirtyFrom(owner, t);
        w.SetMoved(t);
    }

    bool Relocate(RuleEnv e, int t, LiquidMix rest, int source)
    {
        var scan = new Neighborhood(w, t, 1, Direction.Any, e.hash);
        while (scan.Next(out int j))
        {
            if (j == source || ops.claim[j] != 0) continue;
            byte before = w.g[j];
            float volume = w.mass[j];
            if (!ops.TryDeposit(j, rest, w.state[t], e.owner)) continue;
            // Сосед тоже может быть участником (например, огонь уже погашен).
            // Не отдавать осевшую здесь жидкость следующей строке карточки.
            if ((j == e.x || j == e.y) && Selected(e, j).id == 0)
                SetSelected(e, j, new Part(before == 0 ? rest.Dominant : before, volume));
            if (e.row.src.target == ResultTarget.Area && j != e.x && j != e.y)
                events.ProtectDeposit(j);
            w.SetMoved(j);
            return true;
        }
        return false;
    }

    internal bool Change(RuleEnv e, int t)
    {
        var r = e.row.src;
        byte mat = e.Material;
        byte old = w.state[t];
        var target = Selected(e, t);
        if (!Split(t, target, 0, out float mass, out var rest)) return false;
        if (mat == 0)
        {
            if (rest.Count == 0)
            {
                ops.Clear(t, e.owner);
                w.SetMoved(t);
            }
            else
            {
                ops.AddDestroyed(e.owner, mass);
                SaveMix(t, rest, e.owner);
                SetSelected(e, t, new Part(target.id, 0));
            }
            return true;
        }
        int source = -1;
        float amount = 0, previous = mass;
        LiquidMix left = default;
        Part from = default;
        switch (r.mass)
        {
            case MassMode.Move:
                source = t == e.x ? e.y : e.x;
                if (source < 0) return false;
                // Без лимита переносим весь компонент из одной клетки контакта.
                from = Selected(e, source);
                float limit = r.amount;
                if (stored != null && t == 0)
                {
                    float room = stored.capacity - mass;
                    if (room <= 0) return false;
                    limit = limit > 0 ? Math.Min(limit, room) : room;
                }
                if (!Split(source, from, limit, out amount, out left) || amount <= 0) return false;
                mass += amount;
                break;
            case MassMode.Create:
                mass = r.amount;
                break;
            case MassMode.Destroy:
                if (ops.IsLiquid(mat)) return false;
                mass = 0;
                break;
            case MassMode.Keep:
                if (ops.IsLiquid(mat) && mass <= 0) return false;
                break;
        }
        bool combine = rest.Count > 0 && ops.IsLiquid(mat);
        if (combine)
        {
            if (!rest.Add(mat, mass)) return false;
        }
        else if (rest.Count > 0 && !Relocate(e, t, rest, source))
        {
            // В тесном объёме единственным приёмником может быть источник
            // Move. Проверяем вместимость после списания, всё ещё на копии.
            if (source < 0 || !ops.IsLiquid(w.g[source])) return false;
            if (from.id == 0)
            {
                from = new Part(w.g[source], w.mass[source]);
                left = LiquidMix.Pure(from.id, from.volume - amount);
            }
            float remaining = left.Total;
            for (int k = 0; k < rest.Count; k++)
                if (!left.Add(rest.Id(k), rest.Volume(k))) return false;
            w.state[source] = StateUtil.Merge(ops.mergeOf[left.Dominant], w.state[source], remaining, old, rest.Total);
        }

        if (source >= 0)
        {
            if (left.Count > 0)
            {
                SaveMix(source, left, e.owner);
                SetSelected(e, source, new Part(from.id, from.volume - amount));
            }
            else
            {
                w.mass[source] -= amount;
                if (w.mass[source] <= 0 && ops.IsLiquid(w.g[source])) ops.Clear(source, e.owner);
                else w.MarkDirtyFrom(e.owner, source);
                w.SetMoved(source);
            }
        }
        if (r.mass == MassMode.Create || r.mass == MassMode.Destroy)
        {
            if (previous > 0) ops.AddDestroyed(e.owner, previous);
            if (r.mass == MassMode.Create) ops.AddCreated(e.owner, mass);
        }
        if (combine)
        {
            SaveMix(t, rest, e.owner);
            SetSelected(e, t, new Part(mat, mass));
        }
        else
        {
            ops.TransformExact(t, mat, e.owner, mass);
            SetSelected(e, t, default);
        }
        if (reg.stateKind[mat] != StateKind.None) w.state[t] = State(e, t, old);
        w.SetMoved(t);
        return true;
    }

    internal bool Free(int j) => w.g[j] == 0 ? !w.PaneAt(j) : w.g[j] < reg.n && reg.kind[w.g[j]] == MatKind.Gas;

    internal bool CanPlace(RuleEnv e, int j, bool displace)
    {
        if (j == e.x || j == e.y || w.moved[j] || ops.claim[j] != 0 || w.g[j] >= reg.n) return false;
        return displace ? !Free(j) && !w.IsMixed(j) && Context.Disp(e.Material, j) : Free(j);
    }

    int Place(RuleEnv e, Direction direction)
    {
        if (stored != null) return stored.Place(e, direction);
        var scan = new Neighborhood(w, e.cell, 1, direction, e.hash);
        int fallback = -1;
        while (scan.Next(out int j))
        {
            if (CanPlace(e, j, false)) return j;
            if (fallback < 0 && e.row.src.noSpace == NoSpaceMode.Displace && CanPlace(e, j, true))
                fallback = j;
        }
        return fallback;
    }

    internal bool Spawn(RuleEnv e)
    {
        if (stored == null && (e.Arg(1) != 0 || e.Arg(2) > 1 || e.row.src.target == ResultTarget.Area))
            return events.Enqueue(e, AreaAction.Spawn);
        int target = Place(e, (Direction)e.Arg(3));
        return target >= 0 && Change(e, target);
    }

    internal bool Explode(RuleEnv e) => events.Enqueue(e, AreaAction.Explode);
}
