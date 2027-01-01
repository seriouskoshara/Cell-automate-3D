Shader "Hidden/ShotStreak"
{
    SubShader
    {
        Tags { "Queue"="Transparent+11" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One One
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            float _Range;
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "../PlayerView.hlsl"

            UNITY_INSTANCING_BUFFER_START(Strokes)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Streak)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Flame)
            UNITY_INSTANCING_BUFFER_END(Strokes)
            struct Input { float3 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output
            {
                float4 position : SV_POSITION;
                float3 uvHeight : TEXCOORD0;
                half4 color : TEXCOORD1;
                float4 flame : TEXCOORD2;
            };
            Output vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                // Local X spans the actual segment. Only the width faces the eye.
                float3 p = TransformObjectToWorld(float3(v.vertex.x,0,0));
                float3 axis = TransformObjectToWorldDir(float3(1,0,0));
                float3 across = cross(GetWorldSpaceNormalizeViewDir(p),axis);
                float width = length(TransformObjectToWorldDir(float3(0,1,0),false));
                p += across * rsqrt(max(.001,dot(across,across))) * v.vertex.y * width;
                o.position = TransformWorldToHClip(p);
                o.uvHeight = float3(v.vertex.x+.5,v.vertex.y*2,p.y);
                o.color = UNITY_ACCESS_INSTANCED_PROP(Strokes,_Streak);
                o.flame = UNITY_ACCESS_INSTANCED_PROP(Strokes,_Flame);
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.color.rgb = SRGBToLinear(o.color.rgb);
                    o.flame.rgb = SRGBToLinear(o.flame.rgb);
                #endif
                return o;
            }
            half4 frag(Output i) : SV_Target
            {
                if(_Range==0)PlayerViewClip(i.uvHeight.z);
                half x=i.uvHeight.x, y=abs(i.uvHeight.y);
                half aa=clamp(fwidth(i.uvHeight.y)*.55h,.015h,.6h);
                if(i.flame.w>0)
                {
                    // Irregular tongues narrow to a point as they leave the muzzle.
                    float phase=i.flame.w-19*x;
                    half drift=sin(phase)*.12h+sin(phase*2.7h)*.055h;
                    half radius=(.16h+.6h*saturate(x*5))*(1-x)*(1+drift);
                    half d=abs(i.uvHeight.y+drift*x);
                    half jet=1-smoothstep(radius-aa,radius+aa,d);
                    half heat=saturate(1-d/(radius+.02h)-x*.72h);
                    half3 hue=lerp(i.flame.rgb,i.color.rgb,heat);
                    half3 flame=hue*(jet+pow(saturate(1-d),3)*.52h)+heat*heat*2;
                    return half4(flame*(1-x*x)*i.color.a,0);
                }
                // Negative energy draws a continuous wave front, positive a tapered spark.
                half taper = i.color.a<0 ? 1 : smoothstep(0,1,x);
                half spine=1-smoothstep(.115h-aa,.115h+aa,y);
                half halo=saturate(1-y);
                half3 hot=lerp(i.color.rgb,half3(1,1,1),.31h*taper);
                half3 glow=hot*spine*.92h+i.color.rgb*(halo*halo*halo*.78h);
                return half4(glow*abs(i.color.a)*(.07h+.93h*taper),0);
            }
            ENDHLSL
        }
    }
}
