Shader "Hidden/ShotVoxel"
{
    SubShader
    {
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            UNITY_INSTANCING_BUFFER_START(Shot)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
            UNITY_INSTANCING_BUFFER_END(Shot)
            struct InputVertex { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct OutputVertex { float4 position : SV_POSITION; float3 tint : COLOR; };
            OutputVertex vert(InputVertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                OutputVertex o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.tint = UNITY_ACCESS_INSTANCED_PROP(Shot, _Tint).rgb *
                    (0.72 + 0.28 * UnityObjectToWorldNormal(v.normal).y);
                return o;
            }
            float4 frag(OutputVertex i) : SV_Target { return float4(i.tint,1); }
            ENDHLSL
        }
    }
}
