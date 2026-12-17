using System.Collections.Generic;
using UnityEngine;

namespace CellGame.Elements
{
    // Взрыв: энергия идёт лучами, гасится прочной материей, повреждает твёрдое,
    // поднимает поле в частицы и выталкивает газ. Материю не стирает.
    public class ElementBlast
    {
        const int L_SURF = ElementWorld.L_SURF, L_LIQ = ElementWorld.L_LIQ, L_GAS = ElementWorld.L_GAS;
        const int MaxBlastsPerTick = 6;
        const int MaxBlastQueue = 64;

        struct Blast
        {
            public int cell, radius, fillId;
            public float power;
        }

        struct GasMove
        {
            public int from, to, amount, birth;
            public ushort gid;
        }

        readonly ElementSim sim;
        ElementWorld W { get { return sim.W; } }

        readonly List<Blast> queue = new List<Blast>();
        readonly List<Vector3Int> hist = new List<Vector3Int>();
        readonly List<int> touched = new List<int>();
        readonly List<GasMove> gasMoves = new List<GasMove>();
        float[] energy;

        public int merged, dropped, total;
        public int QueueCount { get { return queue.Count; } }

        public ElementBlast(ElementSim sim) { this.sim = sim; }

        public void Clear()
        {
            queue.Clear();
            hist.Clear();
            merged = 0; dropped = 0; total = 0;
        }

        public void Queue(int ci, int radius, float power, int fillId)
        {
            int x = ci % W.width, y = ci / W.width;
            for (int k = 0; k < hist.Count; k++)
                if (TooClose(x, y, radius, hist[k].x, hist[k].y, hist[k].z)) { merged++; return; }
            for (int k = 0; k < queue.Count; k++)
            {
                int qx = queue[k].cell % W.width, qy = queue[k].cell / W.width;
                if (TooClose(x, y, radius, qx, qy, queue[k].radius)) { merged++; return; }
            }
            if (queue.Count >= MaxBlastQueue) { dropped++; return; }
            queue.Add(new Blast { cell = ci, radius = Mathf.Max(1, radius), power = power, fillId = fillId });
        }

        // Близкие взрывы считаются одним: бочка из многих клеток даёт один взрыв.
        static bool TooClose(int x1, int y1, int r1, int x2, int y2, int r2)
        {
            float lim = Mathf.Max(2f, Mathf.Min(r1, r2) * 0.5f);
            int dx = x1 - x2, dy = y1 - y2;
            return dx * dx + dy * dy < lim * lim;
        }

        public void Step()
        {
            hist.Clear();
            int done = 0;
            // Взрывы, вызванные этим тиком (цепная реакция), сработают в следующем.
            int limit = Mathf.Min(queue.Count, MaxBlastsPerTick);
            while (queue.Count > 0 && done < limit)
            {
                var b = queue[0];
                queue.RemoveAt(0);
                hist.Add(new Vector3Int(b.cell % W.width, b.cell / W.width, b.radius));
                Run(b);
                done++;
                total++;
            }
        }

        void Run(Blast b)
        {
            int n = W.n, width = W.width, height = W.height;
            if (energy == null || energy.Length != n) energy = new float[n];
            touched.Clear();

            int x0 = b.cell % width, y0 = b.cell / width;
            int r = Mathf.Max(1, b.radius);

            int rays = Mathf.CeilToInt(2f * Mathf.PI * r * 2f) + 8;
            for (int k = 0; k < rays; k++)
            {
                float ang = k * (2f * Mathf.PI / rays);
                float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                float lost = 0f;
                int prev = -1;
                for (float t = 0f; t <= r; t += 0.5f)
                {
                    int px = Mathf.RoundToInt(x0 + dx * t);
                    int py = Mathf.RoundToInt(y0 + dy * t);
                    if (px < 0 || py < 0 || px >= width || py >= height) break;
                    int c = py * width + px;
                    if (c == prev) continue;
                    prev = c;

                    float e = b.power * (1f - t / r) - lost;
                    if (e <= 0f) break;

                    if (energy[c] <= 0f) touched.Add(c);
                    if (e > energy[c]) energy[c] = e;

                    var sd = W.Def(W.M[L_SURF][c]);
                    if (sd != null && sd.hp > 0 && sd.pierceCost > 0f)
                    {
                        float remain = Mathf.Max(0, sd.hp - W.A[L_SURF][c]);
                        lost += remain * sd.pierceCost;
                    }
                }
            }

            var ph = sim.set.physics ?? new PhysicsSettings();
            gasMoves.Clear();

            for (int q = 0; q < touched.Count; q++)
            {
                int c = touched[q];
                float e = energy[c];
                energy[c] = 0f;
                if (e <= 0f) continue;

                int cx = c % width, cy = c / width;
                float ddx = cx - x0, ddy = cy - y0;
                float dist = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                float dirX, dirY;
                if (dist < 0.01f)
                {
                    float a = W.R(c, 910) * 2f * Mathf.PI;
                    dirX = Mathf.Cos(a); dirY = Mathf.Sin(a);
                }
                else
                {
                    float jit = (W.R(c, 911) - 0.5f) * 0.5f;
                    float a = Mathf.Atan2(ddy, ddx) + jit;
                    dirX = Mathf.Cos(a); dirY = Mathf.Sin(a);
                }
                float imp = e * ph.blastImpulse;

                // Поверхность: твёрдое получает урон, остальное поднимается в частицы.
                ushort sid = W.M[L_SURF][c];
                if (sid != 0)
                {
                    var d = W.Def(sid);
                    if (d == null) W.Clear(c, L_SURF);
                    else
                    {
                        if (d.category == MatCategory.Solid && d.hp > 0)
                            sim.Rules.Damage(c, Mathf.CeilToInt(e));
                        if (W.M[L_SURF][c] != 0)
                            sim.Particles.Lift(c, L_SURF, dirX * imp, dirY * imp);
                    }
                }

                // Жидкость: брызги.
                if (W.M[L_LIQ][c] != 0)
                    sim.Particles.Lift(c, L_LIQ, dirX * imp, dirY * imp);

                // Газ: выталкивается наружу вдоль направления от центра.
                ushort gid = W.M[L_GAS][c];
                if (gid != 0)
                {
                    float push = Mathf.Min(e * ph.gasPush, r - dist + 2f);
                    int to = c;
                    for (float t = 0.5f; t <= push; t += 0.5f)
                    {
                        int px = Mathf.RoundToInt(cx + dirX * t);
                        int py = Mathf.RoundToInt(cy + dirY * t);
                        if (!W.InBounds(px, py)) break;
                        int j = py * width + px;
                        if (W.Blocked(j)) break;
                        to = j;
                    }
                    if (to != c)
                        gasMoves.Add(new GasMove { from = c, to = to, gid = gid, amount = W.A[L_GAS][c], birth = W.Birth[L_GAS][c] });
                }

                // Заливка (например, огонь) появляется там, куда дошла энергия.
                if (b.fillId > 0 && W.Def(b.fillId) != null)
                {
                    float chance = Mathf.Clamp01(e / b.power) * 0.8f;
                    if (W.R(c, 900) < chance) W.Place(c, b.fillId);
                }
            }
            touched.Clear();

            for (int k = 0; k < gasMoves.Count; k++)
            {
                var g = gasMoves[k];
                if (W.M[L_GAS][g.from] == g.gid) W.Clear(g.from, L_GAS);
            }
            for (int k = 0; k < gasMoves.Count; k++)
            {
                var g = gasMoves[k];
                if (PutGas(g.to, g.gid, g.amount, g.birth)) continue;
                if (PutGas(g.from, g.gid, g.amount, g.birth)) continue;
                W.lostCells++;
            }
            gasMoves.Clear();
        }

        bool PutGas(int c, ushort gid, int amount, int birth)
        {
            ushort m = W.M[L_GAS][c];
            if (m == gid)
            {
                W.A[L_GAS][c] = (ushort)Mathf.Min(ElementWorld.MaxAmt, W.A[L_GAS][c] + amount);
                return true;
            }
            if (m != 0) return false;
            return W.PlaceRaw(c, L_GAS, gid, amount, birth, 0);
        }
    }
}
