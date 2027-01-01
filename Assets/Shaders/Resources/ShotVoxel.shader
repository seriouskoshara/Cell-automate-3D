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
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "../CellLight.hlsl"
            #include "../CellPixels.hlsl"
            #include "../PlayerView.hlsl"
            float _KeepInView, _Fragment;
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:SetupDetail
            #pragma target 4.5 PROCEDURAL_INSTANCING_ON
            #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
                struct Detail { float4 position, rotation, tint, light, pixel; };
                StructuredBuffer<Detail> _Details;
                float _DetailScale;
                void SetupDetail() {}
                float3 Turn(float3 p,float4 q)
                {
                    return p+2*cross(q.xyz,cross(q.xyz,p)+q.w*p);
                }
            #endif
            UNITY_INSTANCING_BUFFER_START(Shot)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Tint)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotCore)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotEdge)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShotCoat)
                UNITY_DEFINE_INSTANCED_PROP(float4, _FragmentPixel)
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
                float4 pixel;
                #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
                    Detail d=_Details[unity_InstanceID];
                    o.world=(d.position.xyz+Turn(v.vertex.xyz*d.position.w,d.rotation))*_DetailScale;
                    pixel=d.pixel;
                    o.normal=Turn(v.normal,d.rotation);
                    o.tint=d.tint;
                    o.edge=o.coat=0;
                    o.core=d.light;
                #else
                    o.world = TransformObjectToWorld(v.vertex.xyz);
                    o.normal = TransformObjectToWorldNormal(v.normal);
                    o.tint = UNITY_ACCESS_INSTANCED_PROP(Shot, _Tint);
                    o.core = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotCore);
                    o.edge = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotEdge);
                    o.coat = UNITY_ACCESS_INSTANCED_PROP(Shot, _ShotCoat);
                    pixel = UNITY_ACCESS_INSTANCED_PROP(Shot, _FragmentPixel);
                #endif
                if(_Fragment>0 && pixel.z>0)
                {
                    if(pixel.w>0)o.edge.xy=pixel.xz;
                    else o.tint.rgb*=CellPixelGain((uint)pixel.x,(uint)pixel.y,pixel.z);
                    o.coat.w=1;
                }
                o.position = TransformWorldToHClip(o.world);
                o.face = v.vertex.xyz * (1 - abs(v.normal)) * 2;
                if(_Fragment>0 && pixel.w>0)o.face=v.vertex.xyz;
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.core.rgb = SRGBToLinear(o.core.rgb);
                    if(_Fragment==0)o.edge.rgb=SRGBToLinear(o.edge.rgb);
                    o.coat.rgb = SRGBToLinear(o.coat.rgb);
                #endif
                return o;
            }
            half4 frag(OutputVertex i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.world.y);
                bool intact=_Fragment>0 && i.coat.w>0 && i.edge.y>0;
                if(intact)i.tint.rgb*=CellPixelSurfaceGain(i.face,(uint)round(i.edge.x),i.edge.y);
                if(_KeepInView>0 && _Fragment>0 && i.core.w==0)
                {
                    half side=saturate(dot(i.normal,half3(-.43,.79,-.44)));
                    if(i.coat.w>0)
                    {
                        half3 c=i.tint.rgb*(.55+.58*side);
                        #ifndef UNITY_COLORSPACE_GAMMA
                            c=SRGBToLinear(c);
                        #endif
                        return half4(c,1);
                    }
                    return half4(i.tint.rgb*(.33+.65*side),1);
                }
                if(i.edge.w==0 && i.core.w==0)
                    return CellLight(i.position,i.world,i.normal,i.tint.rgb,i.tint.a);
                if(_Fragment>0)
                {
                    half side=saturate(.45+.58*dot(i.normal,half3(-.52,.81,-.26)));
                    float3 uv=abs(i.face);
                    half margin=max(uv.x,max(uv.y,uv.z));
                    half hot=1-smoothstep(.15,1,margin);
                    half3 lit=i.core.rgb*(.54+side*.97)+sqrt(i.core.rgb)*(.09+.44*side);
                    lit+=half3(.94,1,1)*(.012+.25*side*side+.078*hot);
                    return CellLight(i.position,i.world,i.normal,i.tint.rgb*.24,0,lit*i.core.w);
                }
                float3 uv = abs(i.face);
                float r = max(uv.x,max(uv.y,uv.z));
                float aa = clamp(fwidth(r)*.65,.015,.42);
                half edge = i.edge.w>0 && i.core.w>0 ? .69 : .83;
                half border = smoothstep(edge-aa,edge+aa,r);
                half band = smoothstep(edge-.25-aa,edge-.25+aa,r)*(1-border)*i.coat.w;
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
