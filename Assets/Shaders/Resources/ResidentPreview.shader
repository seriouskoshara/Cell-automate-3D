Shader "Hidden/ResidentPortrait"
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Pixel { float4 pos : SV_POSITION; float3 rgb : COLOR; };
            Pixel vert(appdata_full v)
            {
                Pixel o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 n = normalize(mul((float3x3)UNITY_MATRIX_IT_MV, v.normal));
                float key = saturate(dot(n, normalize(float3(-.6,.9,.72))));
                float edge = saturate(dot(n, normalize(float3(.9,.35,-.3))));
                float3 light = float3(.51,.56,.63) + float3(.85,.76,.64)*key + float3(.32,.3,.28)*edge;
                o.rgb = v.color.rgb * light;
                #ifndef UNITY_COLORSPACE_GAMMA
                o.rgb = GammaToLinearSpace(o.rgb);
                #endif
                return o;
            }
            half4 frag(Pixel i) : SV_Target { return half4(i.rgb,1); }
            ENDCG
        }
    }
}
