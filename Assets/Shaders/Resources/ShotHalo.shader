Shader "Hidden/ShotHalo"
{
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "../PlayerView.hlsl"
            UNITY_INSTANCING_BUFFER_START(Glow)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Halo)
            UNITY_INSTANCING_BUFFER_END(Glow)
            struct Input { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; half4 color : TEXCOORD1; float y : TEXCOORD2; };
            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                float3 center = TransformObjectToWorld(float3(0,0,0));
                float3 view = TransformWorldToView(center);
                float width = length(TransformObjectToWorldDir(float3(1,0,0),false));
                view.xy += v.vertex.xy * width;
                o.position = mul(UNITY_MATRIX_P, float4(view,1));
                o.y = center.y;
                o.uv = v.vertex.xy * 2;
                o.color = UNITY_ACCESS_INSTANCED_PROP(Glow,_Halo);
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.color.rgb = SRGBToLinear(o.color.rgb);
                #endif
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                PlayerViewClip(i.y);
                half d = dot(i.uv,i.uv);
                half falloff = saturate(1-d);
                return half4(i.color.rgb*i.color.a*falloff*falloff/(1+20*d),0);
            }
            ENDHLSL
        }
    }
}
