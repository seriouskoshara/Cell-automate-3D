Shader "Hidden/ShotHalo"
{
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            float _Range;
            float _Smoke;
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
                if(_Range==0)PlayerViewClip(i.y);
                if(_Smoke>.5)
                {
                    // Soft centre with a stepped edge matching the voxel scale.
                    half2 uv=(floor(i.uv*5)+.5h)*.2h;
                    half opacity=saturate(1-dot(uv,uv))*i.color.a;
                    return half4(i.color.rgb*opacity,opacity);
                }
                half d = dot(i.uv,i.uv);
                half falloff = saturate(1-d);
                half glow = falloff*falloff/(1+20*d);
                // Negative intensity is the bright, depth-tested rim of a flying round.
                if(i.color.a<0)
                {
                    half r = sqrt(d);
                    half aa = clamp(fwidth(r)*.5h,.012h,.10h);
                    half rim = 1-smoothstep(.03h,.07h+aa,abs(r-.205h));
                    glow=falloff*falloff/(1+12*d)+rim*1.2h;
                }
                return half4(i.color.rgb*abs(i.color.a)*glow,0);
            }
            ENDHLSL
        }
    }
}
