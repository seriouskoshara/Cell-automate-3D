#ifndef CELL_PIXELS_INCLUDED
#define CELL_PIXELS_INCLUDED

// Те же 10 бит, что в VoxelRenderer.Hash до деления на 1023.
uint CellPixelSeed(int3 cell)
{
    uint3 p = (uint3)cell * uint3(73856093u, 19349663u, 83492791u);
    uint h = p.x ^ p.y ^ p.z;
    h ^= h >> 13;
    h *= 0x5bd1e995u;
    h ^= h >> 15;
    return h & 1023u;
}

// Общая сетка зерна и следов. На ребре или углу у граней один и тот же кусочек.
uint3 CellPixelCoords(float3 local)
{
    return (uint3)clamp(floor(local * 4 + 2), 0, 3);
}

uint CellPixelIndex(float3 local)
{
    uint3 xyz = CellPixelCoords(local);
    return xyz.x | (xyz.y << 2) | (xyz.z << 4);
}

float CellPixelTone(uint seed, uint index)
{
    uint h = ((seed << 6) | index) * 0x45d9f3bu;
    h = (h ^ (h >> 16)) * 0x45d9f3bu;
    h ^= h >> 16;
    return (h & 255u) * (2.0 / 255.0) - 1;
}

float CellPixelGain(uint seed, uint index, float strength)
{
    return 1 + CellPixelTone(seed, index) * strength;
}

float CellPixelSurfaceGain(float3 local, uint seed, float strength)
{
    // Убираем зерно, когда квадратик занимает всего один-два пикселя экрана.
    float3 width = fwidth(local * 4);
    float footprint = max(width.x, max(width.y, width.z));
    float fade = 1 - smoothstep(.35, .9, footprint);
    return CellPixelGain(seed, CellPixelIndex(local), strength * fade);
}
#endif
