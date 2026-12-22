// The cell UV follows the rigid body. Only water uses continuous world space.
float CellGrain(float2 p)
{
    float3 q = frac(p.xyx * float3(.1031, .1030, .0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

void ApplyCellPattern(float2 uv, float3 world, float3 settings, float variant, inout SurfaceData s)
{
    float kind = settings.x;
    float2 p = uv / settings.z;
    float2 waveUV = world.xz / (max(.001, length(TransformObjectToWorldDir(float3(1,0,0), false))) * settings.z);
    float pixels = max(fwidth(p.x), fwidth(p.y));
    float strength = settings.y * (1 - smoothstep(.075, .32, pixels));
    if (kind < .5 || strength <= 0) return;
    float2 grid = floor(p * 16) + float2(variant * 5, variant * 3);
    float grain = CellGrain(grid) - .5;
    float value = 0;
    float glint = 0;
    if (kind < 1.5)
    {
        float2 band = floor(float2(grid.x, grid.y + floor(grid.x * .38)) / float2(6,3));
        float vein = abs(frac((grid.y + floor(grid.x * .38)) / 11) - .5);
        value = (CellGrain(band) - .5) * .85 + grain * .22 - .28 * step(vein, .06);
    }
    else if (kind < 2.5)
    {
        float clods = CellGrain(floor(grid / 3)) - .5;
        value = grain * .52 + clods * .7 + .25 * step(.37,grain);
    }
    else if (kind < 3.5)
    {
        value = grain * .55 + .13 * sin(grid.y * .87 + sin(grid.x * .35));
        glint = step(.45,grain) * .15;
    }
    else if (kind < 4.5 || kind > 6.5)
    {
        float stripe = grid.x + floor(.88 * sin(grid.y * .42 + grid.x * .3));
        float bark = CellGrain(float2(stripe, floor(grid.y * .14)));
        value = (bark - .52) * .86 + grain * .2 - .24 * step(bark,.17);
        if (kind > 6.5)
        {
            float hot = step(.72,bark) * (.85 + .15 * sin(_Time.y * 6 + grid.y));
            value -= .73 * (1 - hot);
            s.emission *= lerp(1, hot, strength);
            s.emission += half3(2.4,.51,.035) * strength * hot;
        }
    }
    else if (kind < 5.5)
    {
        float d = grid.x + grid.y + floor(.22 * grid.y);
        float edge = step(abs(frac((d+1)/24)*24-12),.25) + .6 * step(abs(frac((d-3)/24)*24-12),.25);
        value = grain * .12 + .25 * step(0, sin(d * .56)) - .18;
        glint = edge * .42;
    }
    else
    {
        float2 w = waveUV;
        grain = 0;
        float ripple = sin(w.y * 9 + sin(w.x * 2.4 + _Time.y) * 1.4 + _Time.y * 2)
                     + sin(w.x * 4.2 + w.y * 6.1 - _Time.y * 1.4);
        value = ripple * .13;
        glint = smoothstep(1.63, 1.94, ripple) * .56;
    }
    s.albedo = saturate(s.albedo * (1 + strength * value) + glint * strength);
    s.smoothness = saturate(s.smoothness + strength * (glint + grain * .12));
}
