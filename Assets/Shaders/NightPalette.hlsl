// x — сила палитры ночью, y — клеток на метр, z — яркость неба, w — есть точечные лампы.
float4 _NightPalette;
float4 _CellMoonAxis; // w=1 в первом лице у игровой камеры

// В первом лице цвет материала не зависит от того, попал ли он в луч.
// _NightPalette.w независимо управляет точечными источниками света.
float NightPaletteStrength()
{
    return _CellMoonAxis.w > 0 ? 0 : _NightPalette.x;
}

float PaletteSeed(float2 v)
{
    float3 p=frac(v.xyx*float3(.1031,.1030,.0973));
    p+=dot(p,p.yzx+33.33);
    return frac((p.x+p.y)*p.z);
}

float PalettePatch(float2 p)
{
    float2 cell=floor(p), t=frac(p);
    t=t*t*(3-2*t);
    return lerp(lerp(PaletteSeed(cell),PaletteSeed(cell+float2(1,0)),t.x),
                lerp(PaletteSeed(cell+float2(0,1)),PaletteSeed(cell+1),t.x),t.y);
}

half VoxelTone()
{
    float3 cell=floor(TransformObjectToWorld(float3(0,0,0))*_NightPalette.y);
    float2 p=cell.xz+cell.y*float2(.43,.67);
    float2 q=float2(p.x+.32*p.y,p.y-.32*p.x);
    float patch=lerp(PalettePatch(q*.105),PalettePatch(q*.32),.25);
    half tone=smoothstep(.19,.81,patch);
    // Соседние клетки собираются в пятна с пятью основными оттенками.
    return lerp(tone,round(tone*4)*.25h,.72h);
}

half3 NightColor(half tone, half3 normal, half material)
{
    const half3 shade=half3(.005,.009,.035);
    const half3 mid=half3(.013,.026,.097);
    const half3 light=half3(.028,.073,.245);
    half3 blue=lerp(lerp(shade,mid,saturate(2*tone)),light,saturate(2*tone-1));
    half moon=saturate(dot(normal,_MainLightPosition.xyz));
    return blue * ((.52h+.48h*moon) * material * _NightPalette.z);
}
