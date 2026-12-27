Shader "CellAutomate/BlockSurface"
{
    Properties { [HideInInspector] _KeepInView("Camera target", Float) = 0 }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma target 3.5
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "../CellLight.hlsl"

            #include "../PlayerView.hlsl"
            float _KeepInView;

            struct InputVertex { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
            struct OutputVertex
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tint : TEXCOORD2;
            };
            OutputVertex vert(InputVertex v)
            {

                OutputVertex o;
                o.world = TransformObjectToWorld(v.vertex.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.tint = half4(v.color.rgb, 0);
                return o;
            }
            half4 frag(OutputVertex i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.world.y);
                return CellLight(i.position, i.world, i.normal, i.tint.rgb, i.tint.a);
            }
            ENDHLSL
        }
        UsePass "CellAutomate/VoxelLit/SHADOWCASTER"
        UsePass "CellAutomate/VoxelLit/DEPTHONLY"
        UsePass "CellAutomate/VoxelLit/DEPTHNORMALS"
    }
}
