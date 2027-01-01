Shader "Hidden/ImpactWave"
{
    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual Offset -1,-1
            Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "../PlayerView.hlsl"
            UNITY_INSTANCING_BUFFER_START(Wave)
                UNITY_DEFINE_INSTANCED_PROP(float4,_WaveInk)
            UNITY_INSTANCING_BUFFER_END(Wave)
            struct Input { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output
            {
                float4 position : SV_POSITION;
                float2 local : TEXCOORD0;
                float height : TEXCOORD1;
                half4 ink : TEXCOORD2;
            };
            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                float3 world=TransformObjectToWorld(v.vertex.xyz);
                o.position=TransformWorldToHClip(world);
                o.local=v.vertex.xy*2;
                o.height=world.y;
                o.ink=UNITY_ACCESS_INSTANCED_PROP(Wave,_WaveInk);
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.ink.rgb=SRGBToLinear(o.ink.rgb);
                #endif
                return o;
            }
            float _Range, _Inset;
            half4 frag(Output i) : SV_Target
            {
                if(_Range==0)PlayerViewClip(i.height);
                half p=abs(i.ink.w);
                // Only a hit or a material change emits over the entire face.
                if(i.ink.w<0)
                {
                    half hot=saturate(1-dot(i.local,i.local));
                    return half4((i.ink.rgb*(1.55+.45*hot)+.32*hot*hot)*p,0);
                }
                float across=_Inset>0 ? (i.local.y+1)*.5 : i.local.y;
                float d=abs(across);
                float aa=clamp(fwidth(across)*.5,.015,1.8);
                half stripe=(1-smoothstep(.145-aa,.145+aa,d))*min(1,.48/aa);
                half halo=pow(saturate(1-d),2);
                return half4(p*(i.ink.rgb*(1.95*stripe+.54*halo)+.56*p*p*stripe),0);
            }
            ENDHLSL
        }
    }
}
