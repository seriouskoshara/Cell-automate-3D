Shader "Hidden/XenoHud"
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
            sampler2D _MainTex;
            struct V { float4 pos:SV_POSITION; float3 uv:TEXCOORD0; half4 color:COLOR; };
            V vert(float4 p:POSITION,float3 uv:TEXCOORD0,half4 color:COLOR)
            {
                V o;
                o.pos=UnityObjectToClipPos(p);
                o.uv=uv;
                o.color=color;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                if(i.uv.z>0)
                    return half4(i.color.rgb,i.color.a*saturate(i.uv.z+.5-abs(i.uv.x)));
                if(i.uv.z<0)
                {
                    float d=i.uv.x/i.uv.z;
                    float edge=smoothstep(0,.06,min(i.uv.y,1-i.uv.y));
                    return half4(i.color.rgb,i.color.a*exp2(-d*d)*edge);
                }
                float2 uv=i.uv.xy;
                float2 a=.24*(ddx(uv)+ddy(uv)), b=.24*(ddx(uv)-ddy(uv));
                half mask=.25*(tex2D(_MainTex,uv+a).a+tex2D(_MainTex,uv-a).a+
                               tex2D(_MainTex,uv+b).a+tex2D(_MainTex,uv-b).a);
                return half4(i.color.rgb,i.color.a*mask);
            }
            ENDHLSL
        }
    }
}
