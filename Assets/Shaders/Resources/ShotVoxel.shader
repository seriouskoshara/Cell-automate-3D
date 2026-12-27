Shader "Hidden/ShotVoxel"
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
            #pragma multi_compile_instancing
            UNITY_INSTANCING_BUFFER_START(Shot)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotCore)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotEdge)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotCoat)
            UNITY_INSTANCING_BUFFER_END(Shot)
            struct InputVertex { float4 vertex : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct OutputVertex
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tint : TEXCOORD2;
                float3 face : TEXCOORD3;
                half4 core : TEXCOORD4;
                half4 edge : TEXCOORD5;
                half4 coat : TEXCOORD6;
            };
            OutputVertex vert(InputVertex v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                OutputVertex o;
                o.world = TransformObjectToWorld(v.vertex.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.tint = UNITY_ACCESS_INSTANCED_PROP(Shot, _Tint);
                o.face = v.vertex.xyz * (1 - abs(v.normal)) * 2;
                o.core = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotCore);
                o.edge = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotEdge);
                o.coat = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotCoat);
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.core.rgb = SRGBToLinear(o.core.rgb);
                    o.edge.rgb = SRGBToLinear(o.edge.rgb);
                    o.coat.rgb = SRGBToLinear(o.coat.rgb);
                #endif
                return o;
            }
            half4 frag(OutputVertex i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.world.y);
                if(i.edge.w==0 && i.core.w==0)
                    return CellLight(i.position,i.world,i.normal,i.tint.rgb,i.tint.a);
                float3 uv = abs(i.face);
                float r = max(uv.x,max(uv.y,uv.z));
                float aa = clamp(fwidth(r)*.65,.015,.42);
                half border = smoothstep(.83-aa,.83+aa,r);
                half band = smoothstep(.58-aa,.58+aa,r)*(1-border)*i.coat.w;
                // Negative width selects a hollow, depth-tested imprint of a missing voxel.
                if(i.edge.w<0) clip(border-.42);
                half3 emission = i.core.rgb*i.core.w*(1-.82*border)*(1-.9*band)
                    + i.edge.rgb*abs(i.edge.w)*border + i.coat.rgb*band*3;
                return CellLight(i.position, i.world, i.normal, i.tint.rgb, i.tint.a, emission);
            }
            ENDHLSL
        }

    }
}
