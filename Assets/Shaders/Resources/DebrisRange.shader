Shader "Hidden/DebrisRange"
{
    SubShader
    {
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "../CellPixels.hlsl"
            float _Weapon;
            UNITY_INSTANCING_BUFFER_START(Stage)
                UNITY_DEFINE_INSTANCED_PROP(float4,_Paint)
                UNITY_DEFINE_INSTANCED_PROP(float4,_Pixels)
            UNITY_INSTANCING_BUFFER_END(Stage)
            struct Input { float4 vertex:POSITION; float3 normal:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output {
                float4 position:SV_POSITION;
                float3 world:TEXCOORD0;
                float3 face:TEXCOORD1;
                float3 normal:TEXCOORD2;
                float4 ink:TEXCOORD3;
                float3 local:TEXCOORD4;
                nointerpolation float2 pixels:TEXCOORD5;
            };
            Output vert(Input i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Output o;
                o.world=TransformObjectToWorld(i.vertex.xyz);
                o.position=TransformWorldToHClip(o.world);
                o.face=i.vertex.xyz*2*(1-abs(i.normal));
                o.normal=TransformObjectToWorldNormal(i.normal);
                o.ink=UNITY_ACCESS_INSTANCED_PROP(Stage,_Paint);
                o.local=i.vertex.xyz;
                o.pixels=UNITY_ACCESS_INSTANCED_PROP(Stage,_Pixels).xy;
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                float3 c=i.ink.rgb;
                if(i.ink.a<0)
                {
                    float2 p=i.world.xz*lerp(1,4,_Weapon);
                    float2 a=abs(frac(p+.5)-.5)/max(fwidth(p),.001);
                    float grid=1-smoothstep(.15,.95,min(a.x,a.y));
                    float2 b=abs(frac(p*.25+.5)-.5)*4/max(fwidth(p),.001);
                    c=float3(.12,.19,.24)+(.025*grid+.066*(1-smoothstep(.3,1,min(b.x,b.y))));
                    if(_Weapon>0)
                    {
                        float rail=abs(p.y-16);
                        float nearWall=abs(p.x-66);
                        float2 aa=max(fwidth(p),.015);
                        float lane=1-smoothstep(.04,.04+aa.y,abs(rail-12));
                        float mark=1-smoothstep(.05,.05+aa.x,abs(frac((p.x-7.5)*.1+.5)-.5)*10);
                        c+=float3(.08,.33,.32)*(lane+mark*smoothstep(10.9,11.1,rail)*saturate(13-rail));
                        c+=float3(.68,.33,.07)*saturate(rail-12)*(1-smoothstep(.12,.12+aa.x,nearWall));
                        c*=lerp(.55,1,smoothstep(0,3,nearWall+max(0,rail-11)));
                    }
                    else c*=lerp(.42,1,smoothstep(0,5,abs(p.y-26.5)+max(0,abs(p.x-24.5)-10)));
                    if(i.ink.a< -2)c*=1-.76*(-2-i.ink.a)*(1-smoothstep(.25,1,length(i.face.xz)));
                }
                else
                {
                    c*=CellPixelSurfaceGain(i.local,(uint)i.pixels.x,i.pixels.y);
                    float3 f=abs(i.face);
                    float edge=i.pixels.y>0 ? 0 : smoothstep(.88,1,max(f.x,max(f.y,f.z)));
                    float key=saturate(dot(i.normal,float3(-.43,.79,-.44)));
                    c*=(.55+.58*key)*(1-.26*edge);
                    c+=i.ink.a*(c*.55+.21*key);
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    c=SRGBToLinear(c);
                #endif
                return half4(c,1);
            }
            ENDHLSL
        }
    }
}
