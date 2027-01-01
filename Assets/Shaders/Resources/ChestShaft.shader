Shader "CellAutomate/ChestShaft"
{
    SubShader
    {
        Tags { "Queue"="Transparent-5" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Front ZWrite Off ZTest Always Blend One One
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float4 _ChestSource, _ChestAxis, _ChestShadowIndex, _BeamSpread;
            float4 _CellMoonAxis;
            struct V { float4 pos:SV_POSITION; float3 world:TEXCOORD0; };
            V vert(float3 p:POSITION)
            {
                V o;
                p.xy *= p.z+.5;
                o.world=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.world);
                return o;
            }
            // Пересекаем луч камеры с парами боковых плоскостей пучка в координатах фонаря.
            void ClipPair(float a,float b,float z,float dz,inout float lo,inout float hi)
            {
                float2 s=float2(z+a,z-a);
                float2 d=float2(dz+b,dz-b);
                float2 t=-s/(sign(d)*max(abs(d),1e-6)+1e-8);
                lo=max(lo,max(d.x>0?t.x:-1e5,d.y>0?t.y:-1e5));
                hi=min(hi,min(d.x<0?t.x:1e5,d.y<0?t.y:1e5));
            }
            float3 LocalRay(float3 d,float3 right,float3 up)
            {
                return float3(dot(d,right)/_BeamSpread.x,dot(d,up)/_BeamSpread.y,dot(d,_ChestAxis.xyz));
            }
            half4 frag(V i):SV_Target
            {
                if(_ChestShadowIndex.y<=0) return 0;
                bool ortho=unity_OrthoParams.w>.5;
                float3 ray=ortho ? GetViewForwardDir() : normalize(i.world-_WorldSpaceCameraPos);
                float3 origin=ortho ? i.world-ray*dot(i.world-_WorldSpaceCameraPos,ray) : _WorldSpaceCameraPos;
                float3 right=normalize(cross(float3(0,1,0),_ChestAxis.xyz));
                float3 up=cross(_ChestAxis.xyz,right);
                float3 a=LocalRay(origin-_ChestSource.xyz,right,up);
                float3 b=LocalRay(ray,right,up);
                float depth=SampleSceneDepth(GetNormalizedScreenSpaceUV(i.pos));
                float toSurface=ortho ? LinearDepthToEyeDepth(depth) :
                    LinearEyeDepth(depth,_ZBufferParams)/max(.001,-TransformWorldToViewDir(ray).z);
                float lo=0, hi=min(length(i.world-origin),toSurface);
                ClipPair(a.x,b.x,a.z,b.z,lo,hi);
                ClipPair(a.y,b.y,a.z,b.z,lo,hi);
                ClipPair((a.x+a.y)*.685,(b.x+b.y)*.685,a.z,b.z,lo,hi);
                ClipPair((a.x-a.y)*.685,(b.x-b.y)*.685,a.z,b.z,lo,hi);
                if(hi<=lo) return 0;
                float light=0;
                [unroll] for(int j=0;j<3;j++)
                {
                    float t=lerp(lo,hi,(j+.5)/3);
                    float z=max(.001,a.z+t*b.z);
                    float3 world=origin+t*ray;
                    half visibility=1;
                    if(_ChestShadowIndex.x>=0)
                        visibility=AdditionalLightRealtimeShadow((int)_ChestShadowIndex.x,world,normalize(_ChestSource.xyz-world));
                    light+=visibility*(1-smoothstep(.16,1,z*_ChestShadowIndex.z))/(.06+z*z);
                }
                // Взгляд вдоль оси луча. Не заливаем центр прицела светом
                // ближайшего к линзе воздуха.
                float scatter=lerp(1,.24,_CellMoonAxis.w);
                return half4(half3(1,.82,.53)*(_BeamSpread.w*_ChestShadowIndex.y*.145*light*(hi-lo)*scatter/3),0);
            }
            ENDHLSL
        }
    }
}
