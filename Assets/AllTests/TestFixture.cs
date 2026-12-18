// Общий стенд проверок F9: мир, материалы и зерно. Сами тесты его только вызывают.
public class TestFixture
{
    public readonly MaterialRegistry reg;
    public readonly int seed;
    public readonly byte idStone;
    public readonly byte idSand;
    public readonly byte idWater;
    public readonly float stepsPerSecond;

    public TestFixture(MaterialRegistry reg, int seed, byte idStone, byte idSand, byte idWater, float stepsPerSecond)
    {
        this.reg = reg;
        this.seed = seed;
        this.idStone = idStone;
        this.idSand = idSand;
        this.idWater = idWater;
        this.stepsPerSecond = stepsPerSecond;
    }

    public class Env
    {
        public VoxelWorld w;
        public CellOperations ops;
        public SimContext ctx;
        public SimulationManager sim;
    }

    public Env Make(int sx, int sy, int sz)
    {
        var e = new Env();
        e.w = new VoxelWorld(sx, sy, sz);
        e.ops = new CellOperations(e.w);
        e.ops.SetKinds(reg.kind);
        e.ctx = new SimContext(e.w, e.ops, reg, new SimRandom((uint)seed));
        e.sim = new SimulationManager(e.ctx);
        return e;
    }

    public void Basin(Env e, int waterLayers)
    {
        var w = e.w;
        for (int y = 0; y < w.sy; y++)
            for (int z = 0; z < w.sz; z++)
                for (int x = 0; x < w.sx; x++)
                {
                    int i = w.Idx(x, y, z);
                    bool wall = x == 0 || z == 0 || x == w.sx - 1 || z == w.sz - 1;
                    if (y == 0 || (wall && y < w.sy - 1)) e.ops.Create(i, idStone);
                    else if (y <= waterLayers) e.ops.Create(i, idWater, 1f);
                }
    }

    public float LiquidMass(Env e)
    {
        double s = 0;
        for (int i = 0; i < e.w.Length; i++)
            if (e.ops.IsLiquid(e.w.g[i])) s += e.w.mass[i];
        return (float)s;
    }

    public int CountId(Env e, byte id)
    {
        int n = 0;
        for (int i = 0; i < e.w.Length; i++) if (e.w.g[i] == id) n++;
        return n;
    }

    // Столб воды над каменным полом. Сон включён: его используют S3, S4 и A1.
    public Env ColumnWorld()
    {
        var e = Make(40, 64, 40);
        e.sim.useSleep = true;
        Basin(e, 0);
        for (int y = 1; y <= 40; y++)
            for (int z = 28; z < 36; z++)
                for (int x = 28; x < 36; x++)
                    e.ops.Create(e.w.Idx(x, y, z), idWater, 1f);
        return e;
    }

    public static double SumMass(VoxelWorld w)
    {
        double s = 0;
        for (int i = 0; i < w.mass.Length; i++) s += w.mass[i];
        return s;
    }
}
