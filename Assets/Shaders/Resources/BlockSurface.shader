Shader "CellAutomate/BlockSurface"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct App { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct Out { float4 position : SV_POSITION; float3 color : COLOR; };
            Out vert(App v)
            {
                Out o;
                o.position = UnityObjectToClipPos(v.vertex);
                float3 n = UnityObjectToWorldNormal(v.normal);
                float3 c = v.color.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                c = GammaToLinearSpace(c);
                #endif
                o.color = c * (0.50 + 0.62 * saturate(dot(n,normalize(float3(-0.4,0.8,-0.5)))) + 0.1*n.y);
                return o;
            }
            fixed4 frag(Out i) : SV_Target { return fixed4(i.color,1); }
            ENDCG
        }
        UsePass "CellAutomate/VoxelLit/SHADOWCASTER"
    }
}
