float4 _CellHaze;
float4 _CellImpact;
float _CellImpactAge;
float ImpactWave(float3 world)
{
    if (_CellImpact.w <= 0) return 0;
    float d = distance(world,_CellImpact.xyz)/_CellImpact.w - 4*_CellImpactAge;
    return exp2(-6*d*d) * saturate(1-_CellImpactAge);
}
half3 CellHaze(half3 color, float3 world)
{
    float distanceWS = length(GetCameraPositionWS() - world);
    float density = _CellHaze.a * max(0, distanceWS - 12);
    return lerp(color, _CellHaze.rgb, 1-exp2(-density*density));
}
