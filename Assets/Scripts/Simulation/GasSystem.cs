public class GasSystem
{
    readonly SimContext c;

    public GasSystem(SimContext ctx) { c = ctx; }

    public void Step(int x, int y, int z, int i, byte m)
    {
        var w = c.w;
        var kind = c.reg.kind;
        var dens = c.reg.dens;

        if (y + 1 < w.sy && c.rnd.Rf() < c.reg.buoy[m])
        {
            int up = w.Idx(x, y + 1, z);
            byte t = w.g[up];
            bool ok = t == 0
                || ((kind[t] == MatKind.Gas || kind[t] == MatKind.Effect) && dens[t] > dens[m])
                || (kind[m] == MatKind.Gas && kind[t] == MatKind.Liquid);
            if (ok && !w.moved[up] && !w.PaneAt(up)) { c.ops.Swap(i, up); return; }
        }
        if (c.rnd.Rf() < 0.5f)
        {
            int d = c.rnd.Ri(4);
            int nx = x + Dirs.DX[d], nz = z + Dirs.DZ[d];
            if (!w.In(nx, y, nz)) return;
            int j = w.Idx(nx, y, nz);
            if (w.g[j] == 0 && !w.moved[j] && !w.PaneAt(j)) c.ops.Swap(i, j);
        }
    }
}
