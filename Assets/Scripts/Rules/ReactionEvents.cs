using System;
using System.Collections.Generic;
using UnityEngine;

namespace CellRules
{
    // Радиус 1 — ровно шесть соседей. При выбранном направлении сканируем луч
    // от ближней клетки к дальней, иначе шар со случайной стартовой позицией.
    internal struct Neighborhood
    {
        readonly VoxelWorld w;
        readonly int x, y, z, radius, side, size, axis;
        int cursor, left;
        static readonly int[] axes = { -1, 2, 3, 1, 0, 4, 5 };

        internal Neighborhood(VoxelWorld w, int cell, int radius, Direction direction, uint hash)
        {
            this.w = w;
            w.Coords(cell, out x, out y, out z);
            this.radius = radius;
            side = radius * 2 + 1;
            axis = axes[(int)direction];
            size = axis >= 0 ? radius : radius == 1 ? 6 : side * side * side;
            left = size;
            cursor = axis >= 0 ? 0 : (int)(RuleBook.Mix(hash) % (uint)size);
        }

        internal bool Next(out int cell)
        {
            while (left-- > 0)
            {
                int k = cursor;
                if (++cursor == size) cursor = 0;
                int dx, dy, dz;
                if (axis >= 0 || radius == 1)
                {
                    int d = axis >= 0 ? axis : k;
                    int scale = axis >= 0 ? k + 1 : 1;
                    dx = Dirs.NX[d] * scale; dy = Dirs.NY[d] * scale; dz = Dirs.NZ[d] * scale;
                }
                else
                {
                    dx = k % side - radius;
                    dy = k / side % side - radius;
                    dz = k / (side * side) - radius;
                    int d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 == 0 || d2 > radius * radius) continue;
                }
                if (!w.In(x + dx, y + dy, z + dz)) continue;
                cell = w.Idx(x + dx, y + dy, z + dz);
                if (w.chunkLoaded[cell >> VoxelWorld.ChunkShift]) return true;
            }
            cell = -1;
            return false;
        }
    }

    internal enum AreaAction { Spawn, Explode, Change }

    // Один писатель на чанк. До конца Plan ни один обработчик не изменяет мир.
    internal sealed class ReactionEvents
    {
        struct Request
        {
            public RuleEnv env;
            public ReactionSystem.Part partX, partY;
            public AreaAction action;
            public int sequence;

            public ReactionSystem.Part Selected(int t) => t == env.x ? partX : t == env.y ? partY : default;
        }
        struct Hit
        {
            public Request request;
            public int target;
            public Vector3 velocity;
        }
        readonly SimContext c;
        readonly VoxelWorld w;
        readonly List<Request>[] queues;
        readonly List<Hit> plan = new List<Hit>();
        readonly HashSet<int> occupied = new HashSet<int>();
        internal FreeParticles Particles;
        // Отдельно от moved: у пары мог сработать только Spawn или отложенный взрыв.
        // В отличие от переноса, посещение записывается только владельцем чанка.
        internal readonly CellPages<bool> visited;
        readonly bool[] touched;

        internal void Visit(int cell)
        {
            touched[cell >> VoxelWorld.ChunkShift] = true;
            visited[cell] = true;
        }

        internal ReactionEvents(SimContext context)
        {
            c = context; w = context.w;
            queues = new List<Request>[w.chunkCount];
            visited = new CellPages<bool>(w.chunkCount);
            touched = new bool[w.chunkCount];
        }

        internal bool Enqueue(RuleEnv e, AreaAction action)
        {
            var q = queues[e.owner] ??= new List<Request>();
            q.Add(new Request { env = e, action = action, sequence = q.Count,
                partX = e.engine.partX, partY = e.engine.partY });
            return true;
        }

        static int Compare(Request a, Request b)
        {
            int d = a.env.x.CompareTo(b.env.x);
            return d != 0 ? d : a.sequence.CompareTo(b.sequence);
        }

        // Только в серийном Resolve: сосед уже принял остаток смеси, хотя
        // в снимке Plan он ещё был пуст и мог получить тот же результат Area.
        internal void ProtectDeposit(int t) => occupied.Add(t);

        internal void Resolve()
        {
            for (int ch = 0; ch < queues.Length; ch++)
            {
                var q = queues[ch];
                if (q == null || q.Count == 0) continue;
                q.Sort(Compare);
                foreach (var request in q) Plan(request);
                q.Clear();
            }
            int owner = -1, sequence = -1;
            foreach (var hit in plan)
            {
                var e = hit.request.env;
                int i = hit.target;
                if (occupied.Contains(i)) continue;
                // Воркер успел рассмотреть другие карточки. Восстановить выбор
                // один раз на заявку, чтобы поток Spawn не забрал лишнее.
                if (owner != e.owner || sequence != hit.request.sequence)
                {
                    owner = e.owner; sequence = hit.request.sequence;
                    e.engine.partX = hit.request.partX;
                    e.engine.partY = hit.request.partY;
                }
                if (hit.request.action == AreaAction.Explode)
                {
                    var destroyed = w.g[i];
                    if (!ApplyBlast(hit)) continue;
                    if (destroyed != 0 && w.g[i] == 0 && (c.reg.kind[destroyed] == MatKind.Solid ||
                        c.reg.kind[destroyed] == MatKind.Powder)) Particles?.RecordBreak(i,destroyed);
                    w.SetMoved(i);
                }
                else
                {
                    int source = i == e.x ? e.y : e.x;
                    if (e.row.src.mass == MassMode.Move && occupied.Contains(source)) continue;
                    bool changed = hit.request.action == AreaAction.Spawn ? e.engine.Change(e, i) : e.engine.Execute(e, i);
                    if (!changed) continue;
                }
                occupied.Add(i);
            }
            plan.Clear();
            occupied.Clear();
            for (int ch=0; ch<touched.Length; ch++)
            {
                if (!touched[ch]) continue;
                Array.Clear(visited.Page(ch),0,VoxelWorld.ChunkVolume);
                touched[ch]=false;
            }
        }

        bool ApplyBlast(Hit hit)
        {
            int i = hit.target, owner = hit.request.env.owner;
            bool fragment = hit.velocity.sqrMagnitude > 0 && Particles != null;
            var part = hit.request.Selected(i);
            if (part.id != 0)
            {
                var original = w.Mixture(i);
                var rest = original;
                float amount = rest.Remove(part.id, part.volume);
                if (amount <= 0) return false;
                if (fragment)
                {
                    // Пул копирует состав клетки; передать ему только выбранную долю.
                    w.SetMixture(i, LiquidMix.Pure(part.id, amount));
                    if (!Particles.TryAddFragment(i, hit.velocity))
                    {
                        w.SetMixture(i, original);
                        return false;
                    }
                }
                else c.ops.AddDestroyed(owner, amount);
                w.SetMixture(i, rest);
                if (rest.Count == 0) c.ops.Clear(i, owner);
                else w.MarkDirtyFrom(owner, i);
                return true;
            }
            // При заполненном пуле осколок остаётся в мире.
            if (fragment)
            {
                if (!Particles.TryAddFragment(i, hit.velocity)) return false;
                w.mass[i] = 0; // масса уже в полёте, это не уничтожение
            }
            c.ops.Clear(i, owner);
            return true;
        }

        void Plan(Request req)
        {
            var e = req.env;
            var r = e.row.src;
            if (req.action == AreaAction.Explode)
            {
                int center = e.cell;
                if (r.target == ResultTarget.FreeNeighbor)
                {
                    var sites = new Neighborhood(w, e.cell, r.radius, r.direction, e.hash);
                    while (sites.Next(out center) && !e.engine.CanPlace(e, center, false)) { }
                    if (center < 0) return;
                }
                int reach = (int)Math.Ceiling(e.Arg(0));
                var area = new Neighborhood(w, center, reach, Direction.Any, 0);
                w.Coords(center, out int cx, out int cy, out int cz);
                Particles?.RecordImpact(cx,cy,cz,reach);
                Particles?.QueueBlastSound(cx,cy,cz,reach);
                Particles?.combat?.QueueBlast(cx,cy,cz,e.Arg(0),e.Arg(1));
                if (e.Arg(3)!=0) Particles?.BreakPanes(cx,cy,cz,e.Arg(0),e.Arg(1),Vector3.zero);
                Blast(req, center, cx, cy, cz);
                while (area.Next(out int t)) Blast(req, t, cx, cy, cz);
                return;
            }
            bool spawn = req.action == AreaAction.Spawn;
            int radius = spawn ? (int)e.Arg(2) : r.radius;
            var dir = spawn ? (Direction)e.Arg(3) : r.direction;
            bool stream = spawn && e.Arg(1) == 2;
            if (stream && dir == Direction.Any) dir = (Direction)(1 + e.hash % 6);
            if (!spawn && r.target == ResultTarget.Area)
            {
                var area = new Neighborhood(w, e.cell, radius, Direction.Any, 0);
                plan.Add(new Hit { request = req, target = e.cell });
                while (area.Next(out int t)) plan.Add(new Hit { request = req, target = t });
                return;
            }
            int count = spawn && e.Arg(1) != 0 ? (int)e.Arg(0) : 1;
            int passes = r.noSpace == NoSpaceMode.Displace ? 2 : 1;
            for (int pass = 0; pass < passes && count > 0; pass++)
            {
                var scan = new Neighborhood(w, e.cell, radius, dir, e.hash);
                while (count > 0 && scan.Next(out int t))
                {
                    if (!e.engine.CanPlace(e, t, pass == 1)) continue;
                    plan.Add(new Hit { request = req, target = t });
                    count--;
                }
            }
        }

        void Blast(Request req, int t, int cx, int cy, int cz)
        {
            var e = req.env;
            var part = req.Selected(t);
            byte m = part.id == 0 ? w.g[t] : part.id;
            if (part.id != 0 && (part.volume <= 0 || w.Mixture(t).Amount(m) <= 0)) return;
            if (m == 0 || m >= c.reg.n) return;
            var kind = c.reg.kind[m];
            if (kind == MatKind.Solid && e.Arg(3) == 0) return;
            w.Coords(t, out int x, out int y, out int z);
            Vector3 delta = new Vector3(x - cx, y - cy, z - cz);
            float distance = delta.magnitude;
            float energy = e.Arg(1) * (1f - distance / e.Arg(0));
            if (energy <= 0 || energy < c.reg.strength[m]) return;
            var hit = new Hit { request = req, target = t };
            if ((kind == MatKind.Solid || kind == MatKind.Powder || kind == MatKind.Liquid) &&
                RuleBook.Roll(RuleBook.Mix(e.hash ^ (uint)t)) < e.Arg(2))
                hit.velocity = (distance > 0 ? delta / distance : Vector3.up) * (float)Math.Sqrt(energy);
            plan.Add(hit);
        }
    }
}
