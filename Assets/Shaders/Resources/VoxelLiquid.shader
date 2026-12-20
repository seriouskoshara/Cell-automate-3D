Shader "CellAutomate/VoxelLiquid"
{
    Properties
    {
        _LiquidTint("Liquid RGB and glow", Vector) = (1,1,1,0)
        [HideInInspector] _BaseMap("Base Map", 2D) = "white" {}
        [HideInInspector] _Smoothness("Smoothness", Float) = 0.1
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            UNITY_INSTANCING_BUFFER_START(Liquid)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LiquidTint)
            UNITY_INSTANCING_BUFFER_END(Liquid)

            // Цвет смешивается в пространстве палитры, затем переводится как обычный _BaseColor.
            void InitializeLiquidSurfaceData(float2 uv, out SurfaceData surface)
            {
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Liquid, _LiquidTint);
                #ifndef UNITY_COLORSPACE_GAMMA
                    tint.rgb = SRGBToLinear(tint.rgb);
                #endif
                surface = (SurfaceData)0;
                surface.albedo = tint.rgb;
                surface.emission = tint.rgb * tint.a;
                surface.smoothness = _Smoothness;
                surface.normalTS = half3(0, 0, 1);
                surface.occlusion = 1;
                surface.alpha = 1;
            }

            // Оставляем освещение URP Lit таким же, как у чистых жидкостей.
            #define InitializeStandardLitSurfaceData InitializeLiquidSurfaceData
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Lit/DEPTHNORMALS"
    }
}
