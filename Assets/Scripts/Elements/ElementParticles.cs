using System.Collections.Generic;
using UnityEngine;

namespace CellGame.Elements
{
    // Летящая материя. Клетка поднимается в частицу, летит, сталкивается и ложится обратно тем же материалом.
    public struct Particle
    {
        public ushort mat;
        public byte layer;
        public int wait;
        public int amount, birth;
        public int x, y, vx, vy;
    }

    public class ElementParticles
    {
        public const int FX = 256;
        const int SH = 8;
        const int L_SUB = ElementWorld.L_SUB, L_SURF = ElementWorld.L_SURF, L_LIQ = ElementWorld.L_LIQ;
        const int MaxSearch = 8;

        readonly ElementSim sim;
        ElementWorld W { get { return sim.W; } }
        PhysicsSettings P { get { return sim.set.physics ?? (sim.set.physics = new PhysicsSettings()); } }

        readonly List<Particle> list = new List<Particle>();
        public List<Particle> Items { get { return list; } }

        public int lost, crushed, fragments;

        static int[] offX, offY, offD2;

        public ElementParticles(ElementSim sim)
        {
            this.sim = sim;
            if (offX == null) BuildSpiral();
        }

        static void BuildSpiral()
        {
            var tmp = new List<int[]>();
            for (int dy = -MaxSearch; dy <= MaxSearch; dy++)
                for (int dx = -MaxSearch; dx <= MaxSearch; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 > MaxSearch * MaxSearch) continue;
                    int ang = Mathf.RoundToInt(Mathf.Atan2(dy, dx) * 1000f);
                    tmp.Add(new[] { dx, dy, d2, ang });
                }
            tmp.Sort((a, b) => a[2] != b[2] ? a[2].CompareTo(b[2]) : a[3].CompareTo(b[3]));
            offX = new int[tmp.Count]; offY = new int[tmp.Count]; offD2 = new int[tmp.Count];
            for (int k = 0; k < tmp.Count; k++) { offX[k] = tmp[k][0]; offY[k] = tmp[k][1]; offD2[k] = tmp[k][2]; }
        }

        public void Clear()
        {
            list.Clear();
            lost = 0; crushed = 0; fragments = 0;
        }

        // Поднять клетку слоя в частицу. Импульс в единицах "масса x клеток за тик".
        // Твёрдая материя (структуры) не поднимается: её только повреждают.
        public bool Lift(int i, int l, float ix, float iy)
        {
            if (l != L_SURF && l != L_LIQ) return false;
            ushort id = W.M[l][i];
            if (id == 0) return false;
            var d = W.Def(id);
            if (d == null) return false;
            if (l == L_SURF && d.category == MatCategory.Solid) return false;
            var ph = P;
            if (list.Count >= ph.maxParticles) return false;

            float imp = Mathf.Sqrt(ix * ix + iy * iy);
            if (imp <= 0f || imp < d.moveThreshold) return false;
            float mass = Mathf.Max(1, d.density);
            float vx = ix / mass, vy = iy / mass;
            float sp = Mathf.Sqrt(vx * vx + vy * vy);
            if (sp > ph.maxSpeed) { vx *= ph.maxSpeed / sp; vy *= ph.maxSpeed / sp; sp = ph.maxSpeed; }
            if (sp < ph.stopSpeed) return false;

            var p = new Particle
            {
                mat = id,
                layer = (byte)l,
                amount = W.A[l][i],
                birth = W.Birth[l][i],
                x = (i % W.width) * FX + FX / 2,
                y = (i / W.width) * FX + FX / 2,
                vx = Mathf.RoundToInt(vx * FX),
                vy = Mathf.RoundToInt(vy * FX),
                wait = 0
            };
            W.Clear(i, l);
            list.Add(p);
            return true;
        }

        public void Step()
        {
            for (int k = 0; k < list.Count;)
            {
                var p = list[k];
                if (StepOne(ref p))
                {
                    int last = list.Count - 1;
                    list[k] = list[last];
                    list.RemoveAt(last);
                }
                else
                {
                    list[k] = p;
                    k++;
                }
            }
        }

        // Возвращает true, если частица легла клеткой и её надо убрать из списка.
        bool StepOne(ref Particle p)
        {
            var d = W.Def(p.mat);
            if (d == null) { lost++; return true; }
            var ph = P;

            int ax = Mathf.Abs(p.vx), ay = Mathf.Abs(p.vy);
            int steps = Mathf.Max(1, (Mathf.Max(ax, ay) + FX / 2 - 1) / (FX / 2));
            int svx = p.vx, svy = p.vy;
            for (int s = 0; s < steps; s++)
            {
                int dx = svx * (s + 1) / steps - svx * s / steps;
                int dy = svy * (s + 1) / steps - svy * s / steps;
                if (dx != 0 && TryMove(ref p, ref d, dx, true)) break;
                if (dy != 0 && TryMove(ref p, ref d, dy, false)) break;
            }

            int cx = p.x >> SH, cy = p.y >> SH;
            int c = cy * W.width + cx;
            float fr = 0.5f;
            var dl = W.Def(W.M[L_LIQ][c]);
            var ds = W.Def(W.M[L_SUB][c]);
            if (dl != null) fr = dl.friction;
            else if (ds != null) fr = ds.friction;
            float dec = fr * ph.frictionScale * FX;
            float sp = Mathf.Sqrt((float)p.vx * p.vx + (float)p.vy * p.vy);
            if (sp <= dec) { p.vx = 0; p.vy = 0; sp = 0f; }
            else
            {
                float k = (sp - dec) / sp;
                p.vx = Mathf.RoundToInt(p.vx * k);
                p.vy = Mathf.RoundToInt(p.vy * k);
                sp -= dec;
            }

            if (sp >= ph.stopSpeed * FX) return false;

            p.vx = 0; p.vy = 0;
            if (TryLand(ref p, false)) return true;
            p.wait++;
            if (p.wait >= ph.landWaitTicks)
            {
                if (TryLand(ref p, true)) return true;
                lost++;
                return true;
            }
            return false;
        }

        // Сдвиг по одной оси. При столкновении возвращает true.
        bool TryMove(ref Particle p, ref MaterialDef d, int delta, bool axisX)
        {
            int nx = axisX ? p.x + delta : p.x;
            int ny = axisX ? p.y : p.y + delta;
            int ocx = p.x >> SH, ocy = p.y >> SH;
            int ncx = nx >> SH, ncy = ny >> SH;
            if (ncx == ocx && ncy == ocy)
            {
                p.x = nx; p.y = ny;
                return false;
            }
            int obstacle = -2;
            if (!W.InBounds(ncx, ncy)) obstacle = -1;
            else
            {
                int c = ncy * W.width + ncx;
                if (W.IsObstacle(c)) obstacle = c;
            }
            if (obstacle == -2)
            {
                p.x = nx; p.y = ny;
                return false;
            }
            Impact(ref p, ref d, axisX, obstacle);
            return true;
        }

        void Impact(ref Particle p, ref MaterialDef d, bool axisX, int obstacle)
        {
            var ph = P;
            float vn = (axisX ? p.vx : p.vy) / (float)FX;
            float vt = (axisX ? p.vy : p.vx) / (float)FX;
            float mass = Mathf.Max(1, d.density);
            float energy = 0.5f * mass * vn * vn;

            float wallFriction = 0.5f;
            if (obstacle >= 0)
            {
                var od = W.Def(W.M[L_SURF][obstacle]);
                if (od != null) wallFriction = od.friction;
                // Урон наносит только материя поверхности; жидкость разбивается о стену без урона.
                if (p.layer == L_SURF)
                {
                    int dmg = Mathf.FloorToInt(energy * ph.impactDamage);
                    if (dmg >= 1) sim.Rules.Damage(obstacle, dmg);
                }
            }

            if (d.hp > 0 && energy >= d.hp && d.fragmentResultId > 0)
            {
                var f = W.Def(d.fragmentResultId);
                if (f != null && ElementWorld.Li(f.layer) == p.layer)
                {
                    p.mat = (ushort)f.id;
                    p.amount = 0;
                    d = f;
                    fragments++;
                }
            }

            vn = -vn * d.restitution;
            vt *= 1f - 0.5f * wallFriction;
            if (axisX) { p.vx = Mathf.RoundToInt(vn * FX); p.vy = Mathf.RoundToInt(vt * FX); }
            else { p.vy = Mathf.RoundToInt(vn * FX); p.vx = Mathf.RoundToInt(vt * FX); }
        }

        bool TryLand(ref Particle p, bool force)
        {
            var d = W.Def(p.mat);
            if (d == null) return false;
            var ph = P;
            int cx = p.x >> SH, cy = p.y >> SH;
            int l = p.layer;
            int r = force ? MaxSearch : Mathf.Min(MaxSearch, ph.landRadius + p.wait / 4);
            int r2 = r * r;

            for (int k = 0; k < offX.Length && offD2[k] <= r2; k++)
            {
                int x = cx + offX[k], y = cy + offY[k];
                if (!W.InBounds(x, y)) continue;
                int c = y * W.width + x;
                if (CanLand(c, l, p.mat)) return Put(c, ref p);
            }

            if (l != L_SURF) return false;
            // Давим лёгкую материю только после того, как свободное место не нашлось за половину ожидания.
            if (!force && p.wait < ph.landWaitTicks / 2) return false;

            int cr = force ? r : 1;
            int cr2 = cr * cr;
            for (int k = 0; k < offX.Length && offD2[k] <= cr2; k++)
            {
                int x = cx + offX[k], y = cy + offY[k];
                if (!W.InBounds(x, y)) continue;
                int c = y * W.width + x;
                ushort occ = W.M[L_SURF][c];
                if (occ == 0) continue;
                var od = W.Def(occ);
                if (od == null || od.category == MatCategory.Solid) continue;
                if (!force && od.density > d.density) continue;
                if (W.SupFor(c, L_SURF, p.mat) == SupportBehavior.Forbidden) continue;
                Crush(c);
                if (W.M[L_SURF][c] == 0 && Put(c, ref p)) return true;
            }
            return false;
        }

        bool CanLand(int c, int l, ushort mat)
        {
            if (l == L_SURF)
                return W.M[L_SURF][c] == 0 && W.SupFor(c, L_SURF, mat) != SupportBehavior.Forbidden;
            if (W.Blocked(c)) return false;
            ushort m = W.M[l][c];
            if (m != 0 && m != mat) return false;
            return W.SupFor(c, l, mat) != SupportBehavior.Forbidden;
        }

        bool Put(int c, ref Particle p)
        {
            int l = p.layer;
            if (l == L_LIQ && W.M[l][c] == p.mat)
            {
                W.A[l][c] = (ushort)Mathf.Min(ElementWorld.MaxAmt, W.A[l][c] + p.amount);
                return true;
            }
            return W.PlaceRaw(c, l, p.mat, p.amount, p.birth, 0);
        }

        // Лёгкую материю под упавшей частицей сдвигаем в ближайшее свободное место.
        // Если места нет, она раздавлена: срабатывают её правила разрушения.
        void Crush(int c)
        {
            int cx = c % W.width, cy = c / W.width;
            ushort occ = W.M[L_SURF][c];
            int r2 = P.landRadius * P.landRadius;
            for (int k = 1; k < offX.Length && offD2[k] <= r2; k++)
            {
                int x = cx + offX[k], y = cy + offY[k];
                if (!W.InBounds(x, y)) continue;
                int e = y * W.width + x;
                if (W.M[L_SURF][e] != 0) continue;
                if (W.SupFor(e, L_SURF, occ) == SupportBehavior.Forbidden) continue;
                int amt = W.A[L_SURF][c], birth = W.Birth[L_SURF][c];
                byte rot = W.Rot[L_SURF][c];
                W.Clear(c, L_SURF);
                W.PlaceRaw(e, L_SURF, occ, amt, birth, rot);
                return;
            }
            sim.Rules.Destroy(c);
            if (W.M[L_SURF][c] != 0) W.Clear(c, L_SURF);
            crushed++;
        }
    }
}
