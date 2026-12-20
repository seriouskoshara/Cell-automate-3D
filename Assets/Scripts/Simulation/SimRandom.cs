public class SimRandom
{
    uint s;
    uint baseSeed;
    public uint WorldSeed => baseSeed;

    public SimRandom(uint seed)
    {
        Reset(seed);
    }

    public void Reset(uint seed)
    {
        baseSeed = seed;
        s = seed | 1u;
    }

    // Новый генератор с тем же seed мира (для воркера). Состояние чанка задаётся через Seed
    public SimRandom Fork()
    {
        return new SimRandom(baseSeed);
    }

    // Состояние генератора для чанка: hash(seed мира, salt тика и прохода, номер чанка).
    // Результат не зависит от порядка обработки других чанков.
    public void Seed(int salt, int id)
    {
        uint h = baseSeed ^ ((uint)salt * 0x9E3779B1u) ^ ((uint)id * 0x85EBCA6Bu);
        h ^= h >> 16; h *= 0x7feb352du;
        h ^= h >> 15; h *= 0x846ca68bu;
        h ^= h >> 16;
        s = h | 1u;
        Next();
    }

    uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }

    public float Rf() { return (Next() & 0xFFFFFF) / 16777216f; }

    public int Ri(int k) { return (int)(Next() % (uint)k); }
}