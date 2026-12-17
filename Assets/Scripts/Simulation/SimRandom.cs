public class SimRandom
{
    uint s;

    public SimRandom(uint seed) { s = seed | 1u; }

    uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }

    public float Rf() { return (Next() & 0xFFFFFF) / 16777216f; }

    public int Ri(int k) { return (int)(Next() % (uint)k); }
}