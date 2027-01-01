Shader "Hidden/AimCone"
{
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct V { float4 pos:SV_POSITION; float3 edge:TEXCOORD0; half4 color:COLOR; };
            V vert(float4 p:POSITION,float3 edge:TEXCOORD0,half4 color:COLOR)
            {
                V o;
                o.pos=UnityObjectToClipPos(p);
                o.edge=edge;
                o.color=color;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                float d=length(i.edge.xy)-i.edge.z;
                half3 rgb=lerp(half3(.016,.022,.025),i.color.rgb,saturate(.5-d));
                return half4(rgb,i.color.a*saturate(1.45-d));
            }
            ENDHLSL
        }
    }
}
