public class PowderSystem
{
    readonly SimContext c;

    public PowderSystem(SimContext ctx) { c = ctx; }

    // [Э9] Сыпучее переходит в клетку j: из жидкости вытесняется масса соседям, остальное - обмен клеток
    void Move(int i, int j)
    {
        if (c.ops.IsLiquid(c.w.g[j])) c.ops.SinkInto(i, j);
        else c.ops.Swap(i, j);
    }

    public void Step(int x, int y, int z, int i, byte m)
    {
        if (y == 0) return;
        var w = c.w;
        int below = w.Idx(x, y - 1, z);
        if (c.Disp(m, below)) { Move(i, below); return; }

        float v = c.reg.visc[m];
        if (v > 0f && c.rnd.Rf() < v) return;

        int s = c.rnd.Ri(4);
        for (int k = 0; k < 4; k++)
        {
            int d = (s + k) & 3;
            int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
            if (!w.In(nx, y - 1, nz)) continue;
            int diag = w.Idx(nx, y - 1, nz);
            if (c.Pass(m, w.Idx(nx, y, nz)) && c.Disp(m, diag)) { Move(i, diag); return; }
        }
    }
}