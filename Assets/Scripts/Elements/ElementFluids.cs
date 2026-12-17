using UnityEngine;

namespace CellGame.Elements
{
    // Течение жидкости и газа по количеству в клетке.
    public class ElementFluids
    {
        const int L_LIQ = ElementWorld.L_LIQ, L_GAS = ElementWorld.L_GAS;
        const int FP = ElementWorld.FP;
        const int Far = 1 << 20;
        const float K = 0.08f;
        const float KG = 0.1f;
        const int FlowPasses = 2;

        readonly ElementSim sim;
        ElementWorld W { get { return sim.W; } }

        int[] delta;
        ushort[] inMat;
        int[] inBirth;
        int[] bfsQueue;
        int[][] drainDist;
        int[] drainVer;

        static readonly int[] DX = ElementWorld.DX, DY = ElementWorld.DY;
        static readonly int[] DX8 = ElementWorld.DX8, DY8 = ElementWorld.DY8;

        public ElementFluids(ElementSim sim)
        {
            this.sim = sim;
            int n = sim.W.n;
            delta = new int[n];
            inMat = new ushort[n];
            inBirth = new int[n];
            bfsQueue = new int[n];
        }

        public void Bake()
        {
            drainDist = new int[W.N][];
            drainVer = new int[W.N];
            for (int k = 0; k < drainVer.Length; k++) drainVer[k] = int.MinValue;
        }

        public void Step()
        {
            for (int p = 0; p < FlowPasses; p++) FlowLiquid(p);
            PushPass();
            FlowGas();
        }

        int[] GetDist(int mm)
        {
            if (mm <= 0 || mm >= W.N) return null;
            if (drainDist[mm] != null && drainVer[mm] == W.layoutVersion) return drainDist[mm];
            int n = W.n, width = W.width, height = W.height;
            var d = drainDist[mm] ?? new int[n];
            var q = bfsQueue;
            int head = 0, tail = 0;
            for (int i = 0; i < n; i++)
            {
                d[i] = Far;
                if (W.Blocked(i)) continue;
                var b = W.SupFor(i, L_LIQ, mm);
                if (b == SupportBehavior.Forbidden) continue;
                if (ElementWorld.IsDrain(b)) { d[i] = 0; q[tail++] = i; }
            }
            while (head < tail)
            {
                int i = q[head++];
                int x = i % width, y = i / width;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + DX[k], ny = y + DY[k];
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int j = ny * width + nx;
                    if (d[j] != Far) continue;
                    if (W.Blocked(j)) continue;
                    if (W.SupFor(j, L_LIQ, mm) == SupportBehavior.Forbidden) continue;
                    d[j] = d[i] + 1;
                    q[tail++] = j;
                }
            }
            drainDist[mm] = d;
            drainVer[mm] = W.layoutVersion;
            return d;
        }

        // Рабочая область: активная область мира плюс одна клетка по краям,
        // потому что перенос идёт только к соседям клеток активной области.
        int ex0, ey0, ex1, ey1;

        void BeginPass()
        {
            ex0 = Mathf.Max(0, W.actX0 - 1); ey0 = Mathf.Max(0, W.actY0 - 1);
            ex1 = Mathf.Min(W.width, W.actX1 + 1); ey1 = Mathf.Min(W.height, W.actY1 + 1);
            int w = ex1 - ex0;
            if (w <= 0) return;
            for (int y = ey0; y < ey1; y++)
            {
                int a = y * W.width + ex0;
                System.Array.Clear(delta, a, w);
                System.Array.Clear(inMat, a, w);
            }
        }

        bool Reserve(int j, ushort mm, int birth)
        {
            if (inMat[j] == 0) { inMat[j] = mm; inBirth[j] = birth; return true; }
            return inMat[j] == mm;
        }

        void Transfer(int i, int j, int t)
        {
            delta[i] -= t;
            delta[j] += t;
        }

        void ApplyDelta(int l)
        {
            var M = W.M[l]; var A = W.A[l]; var B = W.Birth[l];
            for (int y = ey0; y < ey1; y++)
            for (int i = y * W.width + ex0, e = y * W.width + ex1; i < e; i++)
            {
                int dlt = delta[i];
                if (dlt == 0) continue;
                if (M[i] == 0)
                {
                    if (inMat[i] == 0 || dlt <= 0) continue;
                    M[i] = inMat[i];
                    A[i] = (ushort)Mathf.Min(ElementWorld.MaxAmt, dlt);
                    B[i] = inBirth[i];
                }
                else
                {
                    int v = A[i] + dlt;
                    if (v <= 0) W.Clear(i, l);
                    else A[i] = (ushort)Mathf.Min(ElementWorld.MaxAmt, v);
                }
            }
        }

        void PushPass()
        {
            var ML = W.M[L_LIQ];
            var AL = W.A[L_LIQ];
            int width = W.width, height = W.height;
            for (int y0 = W.actY0; y0 < W.actY1; y0++)
            for (int i = y0 * width + W.actX0, e = y0 * width + W.actX1; i < e; i++)
            {
                ushort mm = ML[i];
                if (mm == 0) continue;
                var md = W.Def(mm);
                if (md == null) continue;
                int capF = Mathf.Max(2, md.fluidCapacity) * FP;
                int ai = AL[i];
                if (ai <= capF) continue;
                if (ElementWorld.IsDrain(W.SupFor(i, L_LIQ, mm))) continue;

                int x = i % width, y = i / width;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + DX[k], ny = y + DY[k];
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int j = ny * width + nx;
                    if (W.Blocked(j)) continue;
                    ushort mj = ML[j];
                    if (mj == 0 || mj == mm) continue;
                    if (ai <= AL[j]) continue;
                    if (W.SupFor(j, L_LIQ, mm) == SupportBehavior.Forbidden) continue;
                    if (!W.Displace(j, L_LIQ, i)) continue;

                    int t = Mathf.Max(1, (ai - capF) / 2);
                    ML[j] = mm;
                    AL[j] = (ushort)t;
                    W.Birth[L_LIQ][j] = W.Birth[L_LIQ][i];
                    ai -= t;
                    AL[i] = (ushort)ai;
                    if (ai <= capF) break;
                }
            }
        }

        void FlowLiquid(int pass)
        {
            BeginPass();
            var ML = W.M[L_LIQ];
            var AL = W.A[L_LIQ];
            var BL = W.Birth[L_LIQ];
            int width = W.width, height = W.height;

            for (int y0 = W.actY0; y0 < W.actY1; y0++)
            for (int i = y0 * width + W.actX0, e = y0 * width + W.actX1; i < e; i++)
            {
                ushort mm = ML[i];
                if (mm == 0) continue;
                int ai = AL[i];
                if (ai <= 0) continue;
                var md = W.Def(mm);
                if (md == null) continue;

                int capF = Mathf.Max(2, md.fluidCapacity) * FP;
                int thr = Mathf.Clamp(md.fluidTension, 0, 6) * FP;
                float coh = md.fluidCohesion;
                float pull = md.fluidDrainPull;

                int x = i % width, y = i / width;
                int bi = BL[i];
                bool srcDrain = ElementWorld.IsDrain(W.SupFor(i, L_LIQ, mm));
                int[] dist = pull > 0f ? GetDist(mm) : null;
                int left = ai;

                if (!srcDrain)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + DX[k], ny = y + DY[k];
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        int j = ny * width + nx;
                        if (W.Blocked(j)) continue;
                        ushort mj = ML[j];
                        if (mj != 0 && mj != mm) continue;
                        var nb = W.SupFor(j, L_LIQ, mm);
                        if (nb == SupportBehavior.Forbidden || !ElementWorld.IsDrain(nb)) continue;
                        if (mj == 0 && !Reserve(j, mm, bi)) continue;
                        Transfer(i, j, left);
                        left = 0;
                        break;
                    }
                }
                if (left <= 0) continue;

                if (ai <= thr)
                {
                    if (coh > 0f && W.R(i, 300 + pass) < coh)
                    {
                        int best = -1, bestAmt = ai;
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = x + DX8[k], ny = y + DY8[k];
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                            int j = ny * width + nx;
                            if (ML[j] != mm) continue;
                            if (srcDrain != ElementWorld.IsDrain(W.SupFor(j, L_LIQ, mm))) continue;
                            if (AL[j] > bestAmt) { best = j; bestAmt = AL[j]; }
                        }
                        if (best >= 0)
                        {
                            Transfer(i, best, left);
                            continue;
                        }
                    }
                    if (dist != null && !srcDrain && W.R(i, 310 + pass) < pull)
                    {
                        int moved = -1;
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + DX[k], ny = y + DY[k];
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                            int j = ny * width + nx;
                            if (dist[j] >= dist[i]) continue;
                            if (W.Blocked(j)) continue;
                            ushort mj = ML[j];
                            if (mj != 0 && mj != mm) continue;
                            if (W.SupFor(j, L_LIQ, mm) == SupportBehavior.Forbidden) continue;
                            if (mj == 0 && !Reserve(j, mm, bi)) continue;
                            moved = j;
                            break;
                        }
                        if (moved >= 0)
                        {
                            Transfer(i, moved, left);
                            continue;
                        }
                    }
                }

                int start = (int)(W.R(i, 3 + pass * 7) * 8f);
                for (int kk = 0; kk < 8; kk++)
                {
                    int dir = (start + kk) & 7;
                    int nx = x + DX8[dir], ny = y + DY8[dir];
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int j = ny * width + nx;
                    if (W.Blocked(j)) continue;
                    ushort mj = ML[j];
                    if (mj != 0 && mj != mm) continue;
                    var nb = W.SupFor(j, L_LIQ, mm);
                    if (nb == SupportBehavior.Forbidden) continue;
                    bool nDrain = ElementWorld.IsDrain(nb);
                    if (srcDrain != nDrain) continue;

                    int aj = mj == 0 ? 0 : AL[j];
                    int diff = ai - aj;
                    if (diff < 1) continue;

                    bool orth = dir < 4;
                    float w = orth ? 1f : 0.7f;
                    bool closer = dist != null && orth && dist[j] < dist[i];

                    int t = 0;
                    if (diff >= 2)
                    {
                        float xb = diff * w * K;
                        if (ai > capF) xb += w * 0.05f * (ai - capF);
                        t = Mathf.Max(1, (int)(xb + 0.5f));
                    }
                    if (closer && pull > 0f)
                    {
                        t += (int)(pull * 0.4f * FP + 0.5f);
                        if (t < 1) t = 1;
                    }
                    if (t <= 0) continue;
                    int tcap = diff >= 2 ? diff / 2 : 1;
                    if (t > tcap) t = tcap;
                    if (t > left) t = left;

                    if (mj == 0 && !srcDrain)
                    {
                        int tt = Mathf.Max(t, thr + 1);
                        if (left - tt < thr + 1) continue;
                        t = tt;
                    }
                    if (t <= 0) continue;
                    if (mj == 0 && !Reserve(j, mm, bi)) continue;
                    Transfer(i, j, t);
                    left -= t;
                    if (left <= 0) break;
                }
            }
            ApplyDelta(L_LIQ);
        }

        void FlowGas()
        {
            BeginPass();
            var MG = W.M[L_GAS];
            var AG = W.A[L_GAS];
            var BG = W.Birth[L_GAS];
            int width = W.width, height = W.height;

            for (int y0 = W.actY0; y0 < W.actY1; y0++)
            for (int i = y0 * width + W.actX0, e = y0 * width + W.actX1; i < e; i++)
            {
                ushort gid = MG[i];
                if (gid == 0) continue;
                int ai = AG[i];
                if (ai <= 0) continue;
                int x = i % width, y = i / width;
                int bi = BG[i];
                int left = ai;
                int start = (int)(W.R(i, 700) * 8f);
                for (int kk = 0; kk < 8; kk++)
                {
                    int dir = (start + kk) & 7;
                    int nx = x + DX8[dir], ny = y + DY8[dir];
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int j = ny * width + nx;
                    if (W.Blocked(j)) continue;
                    ushort mj = MG[j];
                    if (mj != 0 && mj != gid) continue;
                    if (W.SupFor(j, L_GAS, gid) == SupportBehavior.Forbidden) continue;
                    int aj = mj == 0 ? 0 : AG[j];
                    int diff = ai - aj;
                    if (diff < 2) continue;
                    float w = dir < 4 ? 1f : 0.7f;
                    int t = Mathf.Max(1, (int)(diff * w * KG + 0.5f));
                    int tcap = diff / 2;
                    if (t > tcap) t = tcap;
                    if (t > left) t = left;
                    if (t <= 0) continue;
                    if (mj == 0 && !Reserve(j, gid, bi)) continue;
                    Transfer(i, j, t);
                    left -= t;
                    if (left <= 0) break;
                }
            }
            ApplyDelta(L_GAS);
        }
    }
}
