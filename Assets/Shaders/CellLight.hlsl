#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

#include "CellHaze.hlsl"
#include "WorldIrradiance.hlsl"

half4 CellLight(float4 positionCS, float3 positionWS, half3 normalWS, half3 tint, half glow)
{
    InputData inputData = (InputData)0;
    inputData.positionCS = positionCS;
    inputData.positionWS = positionWS;
    inputData.normalWS = NormalizeNormalPerPixel(normalWS);
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    inputData.shadowCoord = TransformWorldToShadowCoord(positionWS);
    inputData.bakedGI = SampleSH(inputData.normalWS);
    inputData.shadowMask = half4(1,1,1,1);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);

    SurfaceData surface = (SurfaceData)0;
    #ifndef UNITY_COLORSPACE_GAMMA
        tint = SRGBToLinear(tint);
    #endif
    surface.albedo = tint;
    surface.emission = tint * glow;
    surface.smoothness = 0.1h;
    surface.normalTS = half3(0,0,1);
    surface.occlusion = 1;
    surface.alpha = 1;
    half4 lit = UniversalFragmentPBR(inputData, surface);
    lit.rgb = WorldLight(lit.rgb,tint,surface.emission,positionWS,inputData.normalWS);
    lit.rgb = CellHaze(lit.rgb,positionWS);
    return lit;
}
