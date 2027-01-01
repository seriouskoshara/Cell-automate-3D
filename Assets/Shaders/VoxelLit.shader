Shader "CellAutomate/VoxelLit"
{
    Properties { [HideInInspector] _KeepInView("Camera target", Float) = 0 }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        // Основной проход: солнце, тени, фоновое освещение; цвет берётся из вершин
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma target 3.5
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH

            #include "CellLight.hlsl"
            #include "PlayerView.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _KeepInView;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half4  color      : COLOR;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.positionWS.y);
                return CellLight(i.positionCS, i.positionWS, i.normalWS, i.color.rgb, i.color.a);
            }
            ENDHLSL
        }

        // Отбрасывание теней
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            // Обратная сторона закрывает редкие субпиксельные щели на стыках
            // мелких и крупных граней. Для камеры остаётся обычное отсечение.
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            #include "PlayerView.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _KeepInView;
            CBUFFER_END
            float3 _LightDirection;
            float3 _LightPosition;
            float4 _ChestSource;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct ShadowVaryings
            {
                float height : TEXCOORD0;
                float4 positionCS : SV_POSITION;
            };

            ShadowVaryings ShadowVert(ShadowAttributes i)
            {
                ShadowVaryings o;
                float3 positionWS = TransformObjectToWorld(i.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(i.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    if (_ChestSource.w > 0 && distance(_LightPosition, _ChestSource.xyz) < .001)
                    {
                        // Своё оружие и руки не закрывают фонарь. Тень героя от луны остаётся.
                        if (_KeepInView > 0)
                        {
                            o.positionCS = float4(0,0,0,1);
                            o.height = 0;
                            return o;
                        }
                        // У граней модели разные нормали на общем ребре. Смещение
                        // по ним рвёт силуэт в карте теней. Оставляем сдвиг вдоль луча.
                        normalWS = 0;
                    }
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.height = positionWS.y;
                o.positionCS = positionCS;
                return o;
            }

            half4 ShadowFrag(ShadowVaryings i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.height);
                return 0;
            }
            ENDHLSL
        }

        // URP с SSAO получает глубину в проходе нормалей до отрисовки цвета.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PlayerView.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _KeepInView;
            CBUFFER_END
            struct Output { float4 position : SV_POSITION; half3 normal : TEXCOORD0; };
            Output Vert(float3 position : POSITION, float3 normal : NORMAL)
            {
                Output o;
                o.position=TransformObjectToHClip(position);
                o.normal=TransformObjectToWorldNormal(normal);
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewDepth(i.position);
                return half4(normalize(i.normal),0);
            }
            ENDHLSL
        }

        // Глубина (для эффектов, использующих карту глубины)
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #include "PlayerView.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _KeepInView;
            CBUFFER_END
            struct DepthAttributes
            {
                float4 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVert(DepthAttributes i)
            {
                DepthVaryings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                return o;
            }

            half4 DepthFrag(DepthVaryings i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewDepth(i.positionCS);
                return 0;
            }
            ENDHLSL
        }
    }
}
