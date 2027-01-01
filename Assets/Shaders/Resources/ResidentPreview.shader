Shader "Hidden/ResidentPortrait"
{
    SubShader
    {
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"
            #include "../ResidentFabric.hlsl"
            float _ShellMoving;
            float4x4 _ShellPose[512];
            struct Pixel { float4 pos : SV_POSITION; float3 rgb : COLOR; float3 n:TEXCOORD0; float4 rest:TEXCOORD1; float2 tag:TEXCOORD2; };
            Pixel vert(appdata_full v)
            {
                Pixel o;
                o.rest=v.texcoord1;
                o.tag=v.texcoord.xy;
                if(_ShellMoving>.5 && abs(o.rest.w)>=256 && v.texcoord.w>0)
                {
                    float4x4 delta=mul(unity_WorldToObject,_ShellPose[(uint)v.texcoord.z]);
                    v.vertex=lerp(v.vertex,mul(delta,v.vertex),v.texcoord.w);
                    v.normal=lerp(v.normal,mul((float3x3)delta,v.normal),v.texcoord.w);
                }
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 n = normalize(mul((float3x3)UNITY_MATRIX_IT_MV, v.normal));
                o.n=n;
                if(abs(o.rest.w)>=256){o.rgb=v.color.rgb;return o;}
                float key = saturate(dot(n, normalize(float3(-.6,.9,.72))));
                float edge = saturate(dot(n, normalize(float3(.9,.35,-.3))));
                float3 light = float3(.51,.56,.63) + float3(.85,.76,.64)*key + float3(.32,.3,.28)*edge;
                o.rgb = v.color.rgb * light;
                #ifndef UNITY_COLORSPACE_GAMMA
                o.rgb = GammaToLinearSpace(o.rgb);
                #endif
                return o;
            }
            half4 frag(Pixel i) : SV_Target
            {
                if(abs(i.rest.w)<255.5)return half4(i.rgb,1);
                float gloss,power,wrap;
                float3 albedo=ResidentAlbedo(i.rgb,i.rest.xyz*16,i.tag,gloss,power,wrap);
                float3 n=normalize(i.n),key=normalize(float3(-.6,.9,.72));
                float diffuse=saturate((dot(n,key)+wrap)/(1+wrap));
                float spec=pow(saturate(dot(n,normalize(key+float3(0,0,1)))),power);
                float rim=saturate(dot(n,normalize(float3(.94,.48,-.4))));
                float3 rgb=albedo*(float3(.35,.394,.51)+float3(.92,.82,.71)*diffuse);
                rgb+=gloss*spec*float3(1,.86,.78)+rim*rim*float3(.34,.48,.56)*(.35+albedo);
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb=GammaToLinearSpace(rgb);
                #endif
                return half4(rgb,1);
            }
            ENDCG
        }
    }
}
