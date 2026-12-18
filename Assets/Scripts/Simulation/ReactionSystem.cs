public class ReactionSystem
{
    readonly SimContext c;

    public ReactionSystem(SimContext ctx) { c = ctx; }

    // Одна попытка реакции: выбирается случайный сосед, затем бросается шанс правила.
    // В режиме Reduced SimulationManager вызывает её несколько раз за расчёт.
    public bool Apply(int x, int y, int z, int i, byte m)
    {
        var w = c.w;
        int d = c.rnd.Ri(6);
        int nx = x + Dirs.NX[d], ny = y + Dirs.NY[d], nz = z + Dirs.NZ[d];
        if (!w.In(nx, ny, nz)) return false;
        int j = w.Idx(nx, ny, nz);
        if (w.moved[j]) return false;
        var list = c.reg.table[m * c.reg.n + w.g[j]];
        if (list == null) return false;
        for (int k = 0; k < list.Count; k++)
        {
            var r = list[k];
            if (c.rnd.Rf() < r.chance)
            {
                // Клетка j может лежать в соседнем чанке: пометки и счётчики идут в чанк клетки i
                int owner = i >> VoxelWorld.ChunkShift;
                if (r.ra >= 0) c.ops.Transform(i, (byte)r.ra, owner);
                if (r.rb >= 0) c.ops.Transform(j, (byte)r.rb, owner);
                w.moved[i] = true; w.moved[j] = true;
                return true;
            }
        }
        return false;
    }
}