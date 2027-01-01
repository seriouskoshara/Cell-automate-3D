float4 _CellHaze;
half3 CellHaze(half3 color, float3 world)
{
    float distanceWS = length(GetCameraPositionWS() - world);
    float density = _CellHaze.a * max(0, distanceWS - 12);
    return lerp(color, _CellHaze.rgb, 1-exp2(-density*density));
}
