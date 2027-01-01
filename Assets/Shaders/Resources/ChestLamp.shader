Shader "CellAutomate/ChestLamp"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 _ChestShadowIndex;
            struct V { float4 position:SV_POSITION; float3 local:TEXCOORD0; half3 normal:TEXCOORD1; };
            V vert(float3 p:POSITION, float3 n:NORMAL)
            {
                V o;
                o.position=TransformObjectToHClip(p);
                o.local=p;
                o.normal=n;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                half ring = step(.26,i.local.z);
                half3 metal = half3(.018,.024,.034) * (.5+.5*max(0,i.normal.y)+ring);
                float2 p=abs(i.local.xy);
                half lens = i.normal.z>.5 ? step(max(p.x,p.y),.39)*step(p.x+p.y,.64) :
                    step(.32,i.local.z);
                return half4(lerp(metal,half3(1,.78,.42)*_ChestShadowIndex.y*1.6,lens),1);
            }
            ENDHLSL
        }
    }
}
