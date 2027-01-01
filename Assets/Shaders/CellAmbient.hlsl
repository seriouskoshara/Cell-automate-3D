float4 _LightResponse; // voxel size, cave floor, bounce, time of day
half4 _CellNightFill; // rgb = рассеянный свет, w = доля затемнения окружения

float CellExposure()
{
    return _LightResponse.w > 0 ? _LightResponse.w : 1;
}

// Одинаковое освещение материала по обе стороны дальней плоскости камеры.
// Локальные лампы, огонь и луч добавляются отдельно.
half3 CellAmbient(half3 reflected, half3 albedo, half up, half sky)
{
    half3 fill = _CellNightFill.rgb * (.63h + .37h * saturate(up));
    half3 ambient = reflected + albedo * fill;
    half3 scattered = _CellNightFill.rgb * half3(.04h,.064h,.145h) * (.25h + .75h*sky);
    ambient = lerp(ambient,Luminance(ambient)*half3(.5h,.82h,1.42h),saturate(_CellNightFill.b*3.4h));
    return (ambient+scattered)*(1-_CellNightFill.w);
}
