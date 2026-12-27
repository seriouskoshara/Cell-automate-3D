TEXTURE3D(_WorldIrradiance);
SAMPLER(sampler_WorldIrradiance);
float4 _GridOrigin;
float4 _GridLight; // inverse world dimensions, active
float4 _LightResponse; // voxel size, cave floor, bounce, time of day
half4 _CellNightFill;
half3 WorldLight(half3 lit, half3 albedo, half3 emission, float3 world, float3 normal)
{
    float daylight = _LightResponse.w > 0 ? _LightResponse.w : 1;
    float sky = 1;
    float3 indirect = 0;
    if (_GridLight.w > 0)
    {
        float3 uv = (world - _GridOrigin.xyz + normal * (_LightResponse.x * .16)) * _GridLight.xyz;
        if (all(uv >= 0) && all(uv < 1))
        {
            float4 field = SAMPLE_TEXTURE3D_LOD(_WorldIrradiance,sampler_WorldIrradiance,uv,0);
            if (field.a < 0)
                field = SAMPLE_TEXTURE3D_LOD(_WorldIrradiance,sampler_WorldIrradiance,uv+normal*(_LightResponse.x*.52)*_GridLight.xyz,0);
            sky = lerp(_LightResponse.y,1,saturate(field.a));
            indirect = field.rgb * _LightResponse.z;
        }
    }
    half3 fill = _CellNightFill.rgb * (.63h + .37h * saturate(normal.y));
    return max(0,lit-emission) * sky * daylight + emission + albedo * (indirect + fill);
}
