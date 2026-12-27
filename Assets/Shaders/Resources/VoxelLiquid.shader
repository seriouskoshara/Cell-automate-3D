Shader "CellAutomate/VoxelLiquid"
{
    Properties
    {
        [HideInInspector] _Corners("Corner heights", Vector) = (1,1,1,1)
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        _Transmission("Transmission", Range(0,1)) = 0
        [HideInInspector] _ThinPane("Thin glass", Float) = 0
        _Bevel("Bevel", Range(0,.2)) = 0
        _WriteDepth("Depth", Float) = 1
        [HideInInspector] _GrassStencil("Grass mask", Float) = 0
        _CustomMap("Use custom texture", Float) = 0
        _CellVariant("Variant", Float) = 0
        _BaseColor("Tint", Color) = (1,1,1,1)
        _Metallic("Metallic", Range(0,1)) = 0
        [HideInInspector] _SurfaceCondition("Wetness and heat", 2D) = "black" {}
        [HideInInspector] _Fabric("Voxel state and variation", Vector) = (0,0,0,0)
        _Pattern("Pattern, strength, scale, glow", Vector) = (0,0,1,0)
        _LiquidOptics("Transmission, smoothness, ripples, metallic", Vector) = (0,0,0,0)
        [HideInInspector] _Wear("Fracture, char, joined faces and finish", Vector) = (0,0,0,0)
        [HideInInspector] _JoinRadius("Rounded block radius", Float) = 0
        _LiquidTint("Liquid RGB and glow", Vector) = (1,1,1,0)
        [HideInInspector] _BaseMap("Base Map", 2D) = "white" {}
        [HideInInspector] _Smoothness("Smoothness", Float) = 0.1
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
        #include "../PlayerView.hlsl"
        UNITY_INSTANCING_BUFFER_START(Liquid)
            UNITY_DEFINE_INSTANCED_PROP(float4, _LiquidTint)
            UNITY_DEFINE_INSTANCED_PROP(float4, _LiquidOptics)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Corners)
            UNITY_DEFINE_INSTANCED_PROP(float4, _Wear)
        UNITY_INSTANCING_BUFFER_END(Liquid)

        float _JoinRadius;

        void ShapeCell(inout float4 p, inout float3 n)
        {
            if (_JoinRadius > 0)
            {
                // RoundedBlock: core = .5-r, even a three-way bevel reaches .5-r+r/sqrt(3).
                // Close the entire rim at a joint, including the end of a convex edge.
                uint mask = (uint)UNITY_ACCESS_INSTANCED_PROP(Liquid, _Wear).z;
                uint3 bits = uint3(1,4,16) << uint3(p.xyz > 0);
                float3 rim = step(.5 - .5*_JoinRadius, abs(p.xyz));
                if (any(rim * float3((mask & bits) != 0)))
                    p.xyz = lerp(p.xyz, sign(p.xyz)*.5, rim);
                return;
            }
            if (p.y <= 0) return;
            float4 h = abs(UNITY_ACCESS_INSTANCED_PROP(Liquid, _Corners));
            if (all(h == 1)) return;
            float2 t = p.xz + .5;
            p.y = lerp(lerp(h.x,h.y,t.x), lerp(h.z,h.w,t.x), t.y) - .5;
            if (n.y > .5)
                n = normalize(float3(lerp(h.x-h.y,h.z-h.w,t.y), 1,
                                     lerp(h.x-h.z,h.y-h.w,t.x)));
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Stencil { Ref 1 WriteMask [_GrassStencil] Comp Always Pass Replace }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_WriteDepth]
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex CellVertex
            #pragma fragment CellFragment
            #pragma multi_compile_local _ _NORMALMAP
            #pragma multi_compile_local_fragment _ _CELL_CLEAR _CELL_GAS
            #pragma multi_compile_instancing
            #pragma multi_compile_local_fragment _ _MIXED_TINT
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            float _Transmission, _Bevel, _ThinPane;
            float _CustomMap;
            float4 _Fabric, _SurfaceCondition_TexelSize;
            TEXTURE2D(_SurfaceCondition);
            SAMPLER(sampler_SurfaceCondition);
            #include "../SurfacePattern.hlsl"
            #include "../CellHaze.hlsl"
            #include "../WorldIrradiance.hlsl"
            float4 _VoxelQuality;
            int _VolumeSamples;

            // Distance to the bisector of the nearest pair of Voronoi sites.
            float Fracture(float2 uv, float damage)
            {
                float2 p = uv*4.5;
                float2 cell = floor(p);
                float best = 8, second = 8;
                [unroll] for (int j=-1;j<=1;j++)
                [unroll] for (int i=-1;i<=1;i++)
                {
                    float2 c = cell + float2(i,j);
                    float2 delta = c + .1 + .8*float2(CellGrain(c),CellGrain(c+17)) - p;
                    float d = dot(delta,delta);
                    second = min(second,max(best,d));
                    best = min(d,best);
                }
                float aa = max(.01, length(fwidth(p))*.48);
                float width = .025 + damage*.095;
                float lineMask = 1-smoothstep(width-aa,width+aa,second-best);
                return lineMask * (1-smoothstep(.04+damage*.58,.23+damage*.62,length(uv-.5)));
            }
            float4 _Pattern;
            float _CellVariant;
            float4 _VillagePalette[64];

            // Four 6-bit side indices in world order +Z, +X, -Z, -X.
            // Horizontal cuts expose the substrate. Trim and roof use one tint.
            float3 FinishColor(float code, float3 n, float3 world, float3 baseColor)
            {
                if (code == 0) return baseColor;
                uint index;
                if (code < 0) index = (uint)(-code);
                else
                {
                    if (abs(n.y) > max(abs(n.x),abs(n.z))) return baseColor;
                    uint face = abs(n.z) >= abs(n.x) ? (n.z > 0 ? 0u : 2u) : (n.x > 0 ? 1u : 3u);
                    index = ((uint)code >> (face*6u)) & 63u;
                    if (index == 0u) return baseColor;
                }
                float4 paint = _VillagePalette[index];
                float3 color = paint.rgb * (.91 + _CellVariant*.024);
                // Масштаб шва привязан к сетке. Ряды продолжаются через стыки чанков.
                if (paint.w > 1 && abs(n.y) < .5 && _VoxelQuality.z < .5)
                {
                    float unit = length(TransformObjectToWorldDir(float3(1,0,0),false));
                    float2 p = float2(abs(n.z) > abs(n.x) ? world.x : world.z,world.y) / unit;
                    float pixel = max(fwidth(p.x),fwidth(p.y));
                    float detail = 1 - smoothstep(.10,.35,pixel);
                    if (paint.w == 4)
                    {
                        // Тычки соседних рядов смещены на полкирпича.
                        float row = floor(p.y*2);
                        float2 edge = abs(frac(float2(p.x*.5+row*.5,p.y*2))-.5);
                        float seam = min((.5-edge.x)*2,(.5-edge.y)*.5);
                        float mortar = 1-smoothstep(.012,.036+pixel*.35,seam);
                        color = lerp(color,float3(.79,.70,.57),mortar*detail*.72);
                    }
                    else
                    {
                        bool timber = paint.w == 3;
                        float t = frac(p.y*(timber ? .5 : 1));
                        float joint = 1-smoothstep(.01,.055+pixel*.4,min(t,1-t));
                        float curve = timber ? .035-.18*(2*t-1)*(2*t-1) : 0;
                        color *= 1 + detail*(curve-.21*joint);
                    }
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                    color = SRGBToLinear(color);
                #endif
                return color;
            }

            static half3 cellAlbedo;
            void InitializeVoxelSurface(float2 uv, float3 world, float3 normalWS, out SurfaceData surface)
            {
                float2 voxel = _Fabric.x > 0 ? floor((uv + .5) * .5) : 0;
                uv -= voxel * 2;
                #if defined(_MIXED_TINT)
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Liquid, _LiquidTint);
                #ifndef UNITY_COLORSPACE_GAMMA
                    tint.rgb = SRGBToLinear(tint.rgb);
                #endif
                #else
                float4 condition = UNITY_ACCESS_INSTANCED_PROP(Liquid, _Wear);
                float4 tint = float4(FinishColor(condition.w, normalWS, world, _BaseColor.rgb), _Pattern.w);
                tint.rgb *= 1 + .48 * min(0,condition.z);
                #endif
                surface = (SurfaceData)0;
                surface.albedo = tint.rgb;
                surface.emission = tint.rgb * tint.a;
                #if defined(_MIXED_TINT)
                float4 optics = UNITY_ACCESS_INSTANCED_PROP(Liquid, _LiquidOptics);
                surface.smoothness = optics.y;
                surface.metallic = optics.w;
                if (_VoxelQuality.z < .5) ApplyCellPattern(uv, world, float3(6, optics.z, 1), 0, surface);
                #else
                surface.smoothness = _Smoothness;
                surface.metallic = _Metallic;
                #endif
                #if !defined(_MIXED_TINT)
                if (_CustomMap > .5)
                    surface.albedo *= SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv / _Pattern.z).rgb;
                else
                    if (_VoxelQuality.z < .5)
                    {
                        float3 pattern = _Pattern.xyz;
                        if (condition.w != 0) pattern.y *= .32;
                        ApplyCellPattern(uv, world, pattern, _CellVariant, surface);
                    }
                float2 wear = condition.xy;
                if (_Fabric.x > 0)
                {
                    surface.albedo *= 1 + (CellGrain(voxel) - .5) * _Fabric.y;
                    float2 st = (voxel + .5) * _SurfaceCondition_TexelSize.xy;
                    float2 state = SAMPLE_TEXTURE2D(_SurfaceCondition, sampler_SurfaceCondition, st).rg;
                    surface.albedo *= 1 - .38 * state.r;
                    surface.smoothness = lerp(surface.smoothness, 1, .32 * state.r);
                    wear.y = max(wear.y, state.g);
                }
                if (wear.y * _VoxelQuality.y > 0)
                {
                    float soot = saturate(wear.y * _VoxelQuality.y * (.58+.62*CellGrain(floor(uv*19))));
                    surface.albedo = lerp(surface.albedo,surface.albedo*half3(.18,.09,.04),soot);
                    surface.smoothness *= 1-soot;
                }
                if (wear.x * _VoxelQuality.x > 0)
                    surface.albedo *= 1 - Fracture(uv,wear.x)*_VoxelQuality.x;
                #endif
                #if defined(_CELL_CLEAR)
                    #if defined(_MIXED_TINT)
                    bool water = optics.z > 0;
                    #else
                    bool water = _Pattern.x == 6;
                    #endif
                    if (water && normalWS.y > .55)
                    {
                        float2 local = TransformWorldToObject(world).xz;
                        float4 edge = .5 + float4(local.x,-local.x,local.y,-local.y);
                        float4 banks = UNITY_ACCESS_INSTANCED_PROP(Liquid,_Corners);
                        float4 band = (1-smoothstep(.02,.16,edge)) * (1-step(0,banks));
                        float shore = max(max(band.x,band.y),max(band.z,band.w));
                        float foam = saturate(.26*shore + .55*ImpactWave(world));
                        // Foam scatters incident light; it has no emission of its own.
                        surface.albedo = lerp(surface.albedo,half3(.82,.93,1),foam);
                        surface.smoothness *= 1-.7*foam;
                    }
                #endif
                #if defined(_NORMALMAP)
                surface.normalTS = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,uv/_Pattern.z));
                #else
                surface.normalTS = half3(0, 0, 1);
                #endif
                cellAlbedo=surface.albedo;
                surface.occlusion = 1;
                surface.alpha = 1;
            }

            // Оставляем освещение URP Lit таким же, как у чистых жидкостей.
            #define InitializeStandardLitSurfaceData(uv, surface) InitializeVoxelSurface(uv, input.positionWS, input.normalWS, surface)
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            float EyeDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                return unity_OrthoParams.w > .5 ? LinearDepthToEyeDepth(raw) : LinearEyeDepth(raw, _ZBufferParams);
            }

            half4 CellFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                PlayerViewClip(input.positionWS.y);
                float3 p = TransformWorldToObject(input.positionWS);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #if defined(_CELL_GAS)
                    // Integrate density along the visible chord of the cell.
                    float3 ray = TransformWorldToObjectDir(-view);
                    float mid = -dot(p,ray);
                    float r2 = .25 - dot(p,p) + mid*mid;
                    clip(r2);
                    float radius = sqrt(max(0,r2));
                    float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                    float remaining = EyeDepth(uv) + TransformWorldToView(input.positionWS).z;
                    float dz = abs(TransformWorldToViewDir(TransformObjectToWorldDir(ray,false),false).z);
                    float stop = min(mid+radius, remaining/max(.0001,dz));
                    float density = 0;
                    int samples = _VolumeSamples == 0 ? 6 : _VolumeSamples;
                    [loop] for (int j=0;j<samples;j++)
                    {
                        float3 q = p + ray * (mid-radius+(j+.5)*(stop-mid+radius)/samples);
                        float3 wp = TransformObjectToWorld(q);
                        float3 phase = wp * 13 + float3(_Time.y*.6,-_Time.y*2,0);
                        float noise = sin(phase.x + sin(phase.y)) * cos(phase.z + phase.y);
                        noise += .5*sin(dot(phase,float3(1.7,-1.3,1.1)));
                        density += saturate(1-4*dot(q,q)) * (.72+.45*noise);
                    }
                    return half4(CellHaze(_BaseColor.rgb,input.positionWS), 1-exp(-max(0,stop-mid+radius)*density*(1-_Transmission)*2.52/samples));
                #else
                    if (_Bevel > 0 && _Fabric.x == 0)
                    {
                        float3 edge = p - clamp(p, -.5+_Bevel, .5-_Bevel);
                        if (dot(edge,edge) > 1e-8)
                            input.normalWS = TransformObjectToWorldNormal(normalize(edge));
                    }
                    half4 lit;
                    LitPassFragment(input,lit);
                    #if defined(_MIXED_TINT)
                        float4 dye = UNITY_ACCESS_INSTANCED_PROP(Liquid,_LiquidTint);
                        #ifndef UNITY_COLORSPACE_GAMMA
                            dye.rgb = SRGBToLinear(dye.rgb);
                        #endif
                    #else
                        float4 dye = float4(_BaseColor.rgb,_Pattern.w);
                    #endif
                    lit.rgb = WorldLight(lit.rgb,cellAlbedo,dye.rgb*dye.w,input.positionWS,normalize(input.normalWS));
                    lit.rgb = CellHaze(lit.rgb,input.positionWS);
                    #if defined(_CELL_CLEAR)
                        float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                        float front = -TransformWorldToView(input.positionWS).z;
                        float depth = max(0,EyeDepth(uv)-front);
                        float3 n = normalize(input.normalWS);
                        float2 slope = TransformWorldToViewDir(n).xy;
                        #if defined(_MIXED_TINT)
                        float4 optics = UNITY_ACCESS_INSTANCED_PROP(Liquid, _LiquidOptics);
                        float transmission = optics.x;
                        float ripple = optics.z > 0 ? 1 : 0;
                        #else
                        float transmission = _Transmission;
                        float ripple = _Pattern.x == 6 ? 1 : 0;
                        #endif
                        if (ripple > 0)
                        {
                            float wave = ImpactWave(input.positionWS);
                            float2 radial = input.positionWS.xz - _CellImpact.xz;
                            slope += wave * radial/max(.001,length(radial));
                            slope += ripple*.18*sin(input.positionWS.xz*12+_Time.y*float2(2,-1.7));
                        }
                        float2 offset = clamp(uv+slope*.018*saturate(depth*4),.001,.999);
                        if (_VoxelQuality.w > .5) offset = uv;
                        else if (EyeDepth(offset) <= front) offset = uv;
                        float fresnel = pow(1-saturate(dot(view,n)),5);
                        // Air behind a window adds no optical depth to the pane.
                        if (_ThinPane > .5) { offset = uv; depth = 0; }
                        float passThrough = transmission*(1-fresnel)*exp(-depth*.65);
                        lit.rgb = lerp(lit.rgb,SampleSceneColor(offset),passThrough);
                    #endif
                    return half4(lit.rgb,1);
                #endif
            }

            Varyings CellVertex(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                ShapeCell(v.positionOS, v.normalOS);
                return LitPassVertex(v);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma vertex CellVertex
            #pragma fragment CellShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"

            Varyings CellVertex(Attributes v, out float height : TEXCOORD1)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                ShapeCell(v.positionOS, v.normalOS);
                height = TransformObjectToWorld(v.positionOS.xyz).y;
                return ShadowPassVertex(v);
            }

            half4 CellShadow(Varyings input, float height : TEXCOORD1) : SV_Target
            {
                PlayerViewClip(height);
                return ShadowPassFragment(input);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma vertex CellVertex
            #pragma fragment CellDepth

            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"

            half CellDepth(Varyings input) : SV_Target
            {
                PlayerViewDepth(input.positionCS);
                return DepthOnlyFragment(input);
            }

            Varyings CellVertex(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 unused = 0;
                ShapeCell(v.position, unused);
                return DepthOnlyVertex(v);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma vertex CellVertex
            #pragma fragment CellNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"

            void CellNormals(Varyings input, out half4 normal : SV_Target0)
            {
                PlayerViewDepth(input.positionCS);
                DepthNormalsFragment(input,normal);
            }

            Varyings CellVertex(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                ShapeCell(v.positionOS, v.normal);
                return DepthNormalsVertex(v);
            }
            ENDHLSL
        }
    }
}
