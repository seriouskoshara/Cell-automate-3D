Shader "CellAutomate/BlockSurface"
{
    Properties
    {
        [HideInInspector] _KeepInView("Camera target", Float) = 0
        [HideInInspector] _HeroWound("Impact and strength", Vector) = (0,0,0,0)
    }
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
            #include "../ResidentFabric.hlsl"

            #include "../PlayerView.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _KeepInView;
                float4 _HeroWound;
            CBUFFER_END
            float _ResidentDryWounds;

            struct InputVertex { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; float4 tag : TEXCOORD0; float4 rest : TEXCOORD1; };
            struct OutputVertex
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tint : TEXCOORD2;
                float4 rest : TEXCOORD3;
                float2 tag : TEXCOORD4;
            };
            OutputVertex vert(InputVertex v)
            {

                OutputVertex o;
                o.world = TransformObjectToWorld(v.vertex.xyz);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                o.tint = half4(v.color.rgb, 1-v.color.a);
                o.tag=v.tag.xy;
                o.rest=v.rest;
                return o;
            }
            half4 frag(OutputVertex i) : SV_Target
            {
                if (_KeepInView == 0) PlayerViewClip(i.world.y);
                float gloss=0,power=1,wrap=0,absorption=0;
                // Compact shells store exactly 256. Allow interpolation error.
                bool shell=abs(i.rest.w)>255.5;
                float wound=_ResidentDryWounds>.5?0:i.tint.a;
                // Только одежда героя. Центр следует за костью, рисунок за тканью.
                if(_KeepInView>0 && _HeroWound.w>0 && _ResidentDryWounds<.5 &&
                    shell && i.tag.x>=19 && i.tag.x<55)
                {
                    float3 offset=(i.world-_HeroWound.xyz)/.18;
                    float radius2=dot(offset,offset);
                    if(radius2<1.6)
                    {
                        float2 uv=i.rest.xy*16+i.rest.z*float2(6,-7);
                        float edge=TissueNoise(uv*.26);
                        float mark=1-smoothstep(.04,.53+edge,radius2);
                        wound=max(wound,mark*lerp(.27,.75,_HeroWound.w));
                    }
                }
                if(shell)i.tint.rgb=ResidentAlbedo(i.tint.rgb,i.rest.xyz*16,i.tag,wound,gloss,power,wrap,absorption);
                half4 color = CellLight(i.position, i.world, i.normal, i.tint.rgb, 0);
                half lightLevel=Luminance(color.rgb);
                half rim = 1 - saturate(dot(normalize(i.normal),GetWorldSpaceNormalizeViewDir(i.world)));
                half visibility = lerp(1 - _CellNightFill.w, 1, _KeepInView);
                half3 tint=lerp(i.tint.rgb,Luminance(i.tint.rgb)*half3(.45,.69,1.28),NightPaletteStrength());
                color.rgb += _CellNightFill.rgb * (.12h + .20h*_KeepInView) * (.48h*tint + rim*rim) * visibility;
                color.rgb += _CellNightFill.rgb * _CellNightFill.w * _KeepInView * tint;
                if(shell)
                {
                    float3 n=normalize(i.normal),eye=GetWorldSpaceNormalizeViewDir(i.world);
                    Light key=GetMainLight();
                    float spec=pow(saturate(dot(n,normalize(key.direction+eye))),power);
                    // Тонкая плёнка крови поглощает и рассеянный свет фонаря.
                    // На ткани свет проходит глубже, блик остаётся снаружи.
                    half red=color.r*.56h+Luminance(color.rgb)*.45h;
                    half3 blood=half3(red*(gloss<.18?.64:1),color.g*.035h,color.b*.095h);
                    color.rgb=lerp(color.rgb,blood,absorption);
                    // Сила блика берётся из уже освещённого пикселя. Срез
                    // в тени не получает отдельного источника света.
                    if(absorption>.01 && gloss>.22 && _ChestSource.w>0 && _ChestShadowIndex.y>0)
                    {
                        float3 toLamp=_ChestSource.xyz-i.world;
                        float axial=-dot(toLamp,_ChestAxis.xyz);
                        float fade=saturate(1-axial*_ChestSource.w);
                        float3 h=SafeNormalize(eye+SafeNormalize(toLamp));
                        float highlight=pow(saturate(dot(n,h)),power);
                        spec=max(spec,highlight*absorption*fade*step(.045,axial)*_ChestShadowIndex.y*3.6);
                    }
                    color.rgb+=lightLevel*(gloss*spec+wrap*rim*rim*(1-.65*absorption))*half3(1,.9,.81);
                }
                return color;
            }
            ENDHLSL
        }
        UsePass "CellAutomate/VoxelLit/SHADOWCASTER"
        UsePass "CellAutomate/VoxelLit/DEPTHONLY"
        UsePass "CellAutomate/VoxelLit/DEPTHNORMALS"
    }
}
