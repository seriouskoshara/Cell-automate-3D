using UnityEngine;

public class LiquidSystem
{
    readonly SimContext c;

    public LiquidSystem(SimContext ctx) { c = ctx; }

    // Обмен целой клеткой: плотная жидкость тонет в более лёгкой
    public void StepSwap(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        int below = c.w.Idx(x, y - 1, z);
        byte t = c.w.g[below];
        if (t != 0 && t != m && c.Disp(m, below)) c.ops.Swap(i, below);
    }

    float Stable(float total)
    {
        float mc = c.maxCompress;
        if (total <= 1f) return 1f;
        if (total < 2f + mc) return (1f + total * mc) / (1f + mc);
        return (total + mc) * 0.5f;
    }

    bool CanFlow(byte m, int j)
    {
        byte t = c.w.g[j];
        return t == 0 || t == m;
    }

    public void Flow()
    {
        var w = c.w;
        var g = w.g;
        var kind = c.reg.kind;
        var visc = c.reg.visc;
        var dampOf = c.reg.dampOf;
        var minOf = c.reg.minMassOf;
        int n = c.reg.n;
        float minFlow = c.minFlow;
        float gDamp = c.flowDamping, gMin = c.minMass;

        // Копируем массу только в чанках, которых может коснуться поток
        w.BuildFlowSet();
        w.CopyMassForSet();
        float[] mass = w.mass;

        for (int y = 0; y < w.sy; y++)
        {
            int cy = y >> VoxelWorld.ChunkBits;
            for (int z = 0; z < w.sz; z++)
            {
                int cz = z >> VoxelWorld.ChunkBits;
                for (int cx = 0; cx < w.ncx; cx++)
                {
                    int chunk = (cy * w.ncz + cz) * w.ncx + cx;
                    if (!w.chunkActive[chunk]) continue;
                    int x0 = cx << VoxelWorld.ChunkBits;
                    int x1 = x0 + VoxelWorld.ChunkSize;
                    if (x1 > w.sx) x1 = w.sx;

                    for (int x = x0; x < x1; x++)
                    {
                        int i = w.Idx(x, y, z);
                        byte m = g[i];
                        if (m == 0 || m >= n || kind[m] != MatKind.Liquid || w.moved[i]) continue;

                        float rem = mass[i];
                        if (rem <= 0f) continue;
                        float vf = 1f - visc[m];
                        float damp = dampOf[m] > 0f ? dampOf[m] : gDamp;

                        if (y > 0)
                        {
                            int j = w.Idx(x, y - 1, z);
                            if (CanFlow(m, j))
                            {
                                float below = mass[j];
                                float f = Stable(rem + below) - below;
                                if (f > minFlow) f *= damp;
                                f = Mathf.Clamp(f, 0f, Mathf.Min(1f, rem));
                                if (f > 0f) { c.ops.Transfer(i, j, m, f); rem -= f; }
                            }
                        }
                        if (rem <= 0f) continue;

                        int s = c.rnd.Ri(4);
                        for (int k = 0; k < 4; k++)
                        {
                            int d = (s + k) & 3;
                            int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
                            if (!w.In(nx, y, nz)) continue;
                            int j = w.Idx(nx, y, nz);
                            if (!CanFlow(m, j)) continue;
                            float f = (rem - mass[j]) * 0.25f;
                            if (f > minFlow) f *= damp;
                            f = Mathf.Clamp(f * vf, 0f, rem);
                            if (f > 0f) { c.ops.Transfer(i, j, m, f); rem -= f; }
                            if (rem <= 0f) break;
                        }
                        if (rem <= 0f) continue;

                        if (y + 1 < w.sy)
                        {
                            int j = w.Idx(x, y + 1, z);
                            if (CanFlow(m, j))
                            {
                                float f = rem - Stable(rem + mass[j]);
                                if (f > minFlow) f *= damp;
                                f = Mathf.Clamp(f, 0f, rem);
                                if (f > 0f) { c.ops.Transfer(i, j, m, f); rem -= f; }
                            }
                        }
                    }
                }
            }
        }

        float[] nm = w.newMass;
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            if (!w.chunkActive[ch]) continue;
            int b = ch << VoxelWorld.ChunkShift;
            int e = b + VoxelWorld.ChunkVolume;
            for (int i = b; i < e; i++)
            {
                byte m = g[i];
                if (m != 0 && m < n && kind[m] == MatKind.Liquid)
                {
                    float mm = minOf[m] > 0f ? minOf[m] : gMin;
                    if (nm[i] < mm) c.ops.RemoveResidue(i);
                }
            }
        }

        // Возвращаем результат в mass только для затронутых чанков
        w.CommitMassForSet();
    }
}
