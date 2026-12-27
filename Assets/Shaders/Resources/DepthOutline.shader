Shader "CellAutomate/DepthOutline"
{
    Properties { _DepthStep("Depth step",Float)=.375 _Opacity("Opacity",Float)=.78 }
    SubShader
    {
        Tags { "Queue"="Transparent-499" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off ColorMask RGB
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil { Ref 0 ReadMask 1 Comp Equal }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float _DepthStep, _Opacity;

            float4 Vert(uint id : SV_VertexID) : SV_POSITION
            {
                return GetFullScreenTriangleVertexPosition(id);
            }

            float Depth(float2 uv)
            {
                float raw=SampleSceneDepth(uv);
                return unity_OrthoParams.w>.5 ? LinearDepthToEyeDepth(raw) : LinearEyeDepth(raw,_ZBufferParams);
            }

            half4 Frag(float4 pos : SV_POSITION) : SV_Target
            {
                float2 uv=GetNormalizedScreenSpaceUV(pos);
                float2 pixel=rcp(_ScaledScreenParams.xy);
                float center=Depth(uv);
                float back=max(max(Depth(uv+pixel.x*float2(1,0)),Depth(uv-pixel.x*float2(1,0))),
                               max(Depth(uv+pixel.y*float2(0,1)),Depth(uv-pixel.y*float2(0,1))));
                // Только ближняя сторона уступа. Один пиксель при любом повороте камеры.
                half a=_Opacity*smoothstep(_DepthStep*.85,_DepthStep*1.15,back-center);
                return half4(0.009,0.006,0.009,a);
            }
            ENDHLSL
        }
    }
}
