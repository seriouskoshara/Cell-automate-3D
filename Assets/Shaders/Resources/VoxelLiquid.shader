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
        [HideInInspector] _CellNature("Soil, grass, foliage", Float) = 0
        [HideInInspector] _PixelStrength("Cell pixel contrast", Float) = 0
        [HideInInspector] _PixelColor("Surface tint", Color) = (1,1,1,1)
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

        #ifdef UNITY_PROCEDURAL_INSTANCING_ENABLED
            struct PreparedCell { float4 position, wear, surface; };
            StructuredBuffer<PreparedCell> _VisibleCells;
            StructuredBuffer<float4x4> _CellTransforms;
            StructuredBuffer<float4> _CellTints;
            int _FirstCell;
            static float3 gpuColor;
            static float gpuVariant;

            void SetupVoxel()
            {
                PreparedCell cell=_VisibleCells[_FirstCell+unity_InstanceID];
                // Пыль использует время жизни в четвёртом компоненте.
                if (cell.surface.w>0)
                {
                    float age=cell.position.w, t=saturate(age/cell.surface.w);
                    cell.position.xyz=(cell.position.xyz+cell.wear.xyz*(1-exp(-3*age)))*cell.surface.z;
                    cell.position.w=max(.001,cell.surface.z*cell.wear.w*(.5+sqrt(t))*(1-smoothstep(0,1,t)));
                    cell.wear=0;
                }
                float3x3 rotation=(float3x3)_CellTransforms[(uint)cell.surface.x];
                float3x3 direct=rotation*cell.position.w;
                float3x3 inverse=transpose(rotation)/cell.position.w;
                // Upright grass stores negative height independently of width.
                if (cell.surface.w<0)
                {
                    direct[1][1]=-cell.surface.w;
                    inverse[1][1]=-rcp(cell.surface.w);
                }
                float3 p=cell.position.xyz;
                float3 t=mul(inverse,-p);
                unity_ObjectToWorld=float4x4(float4(direct[0],p.x),float4(direct[1],p.y),
                    float4(direct[2],p.z),float4(0,0,0,1));
                unity_WorldToObject=float4x4(float4(inverse[0],t.x),float4(inverse[1],t.y),
                    float4(inverse[2],t.z),float4(0,0,0,1));
                _Wear=cell.wear;
                _Corners=1;
                gpuColor=_CellTints[(uint)cell.surface.y].rgb;
                gpuVariant=cell.surface.z;
            }
            #define CELL_COLOR gpuColor
            #define CELL_VARIANT gpuVariant
        #else
            #define CELL_COLOR _BaseColor.rgb
            #define CELL_VARIANT _CellVariant
        #endif

        // Маска в локальных осях куба: -X,+X,-Y,+Y,-Z,+Z.
        float3 JoinedAxes(float3 p)
        {
            uint mask = (uint)UNITY_ACCESS_INSTANCED_PROP(Liquid, _Wear).z;
            uint3 bits = uint3(1,4,16) << uint3(p > 0);
            return float3((mask & bits) != 0);
        }

        void ShapeCell(inout float4 p, inout float3 n)
        {
            if (_JoinRadius > 0)
            {
                // RoundedBlock: core = .5-r, even a three-way bevel reaches .5-r+r/sqrt(3).
                // Close the entire rim at a joint, including the end of a convex edge.
                float3 joined = JoinedAxes(p.xyz);
                float3 rim = step(.5 - .5*_JoinRadius, abs(p.xyz));
                if (any(rim * joined))
                {
                    p.xyz = lerp(p.xyz, sign(p.xyz)*.5, rim);
                    float3 exposed = n * (1 - joined);
                    if (any(exposed)) n = normalize(exposed);
                }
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
            #pragma instancing_options procedural:SetupVoxel
            #pragma target 4.5 PROCEDURAL_INSTANCING_ON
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
            float _CellNature;
            float4 _Fabric, _SurfaceCondition_TexelSize;
            TEXTURE2D(_SurfaceCondition);
            SAMPLER(sampler_SurfaceCondition);
            #include "../SurfacePattern.hlsl"
            #include "../CellPixels.hlsl"
            #include "../CellHaze.hlsl"
            #include "../WorldIrradiance.hlsl"
            float4 _VoxelQuality;
            float _PixelStrength, _CellPixelsEnabled;
            float4 _PixelColor;
            static float4 cellPixel;

            bool UseCellPixels()
            {
                return _CellPixelsEnabled > .5 && _VoxelQuality.z < .5 && _PixelStrength > 0 && _Fabric.x == 0;
            }

            uint PixelSeedForInstance()
            {
                // У тел нижние шесть бит заняты маской стыков. У травы здесь высота или нажим.
                float joined = UNITY_ACCESS_INSTANCED_PROP(Liquid, _Wear).z;
                if (joined >= 64 && _CellNature != 2) return ((uint)joined >> 6) - 1u;
                float3 center = TransformObjectToWorld(float3(0,0,0));
                int3 cell = (int3)floor(center / max(.0001, _LightResponse.x));
                if (_CellNature == 2) cell.y = 0;
                return CellPixelSeed(cell);
            }

            // Ломаная растёт из середины грани. Поворот и изгиб не меняются с уроном.
            float Fracture(uint2 tile, uint seed, float damage)
            {
                if (seed & 1u) tile = tile.yx;
                if (seed & 2u) tile.x = 3u - tile.x;
                if (seed & 4u) tile.y = 3u - tile.y;
                // Сначала два центральных квадрата, затем выход к краям.
                if (tile.y == 0u) return tile.x == 2u ? saturate((damage-.3)*4) : 0;
                if (tile.y == 3u) return tile.x == ((seed >> 3) & 1u) ? saturate((damage-.48)*4) : 0;
                if (tile.x == 1u) return saturate((damage - (tile.y == 1u ? 0 : .12))*4);
                // При сильном ударе ответвление доходит до бокового края.
                if (tile.x >= 2u && tile.x + tile.y == 4u)
                    return saturate((damage - (tile.x == 2u ? .55 : .74))*4);
                return 0;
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
                if (code < 0) index = (uint)(-code) & 63u;
                else
                {
                    if (abs(n.y) > max(abs(n.x),abs(n.z))) return baseColor;
                    uint face = abs(n.z) >= abs(n.x) ? (n.z > 0 ? 0u : 2u) : (n.x > 0 ? 1u : 3u);
                    index = ((uint)code >> (face*6u)) & 63u;
                    if (index == 0u) return baseColor;
                }
                float4 paint = _VillagePalette[index];
                float3 color = paint.rgb * (UseCellPixels() ? 1 : .91 + CELL_VARIANT*.024);
                // Масштаб шва привязан к сетке. Ряды продолжаются через стыки чанков.
                if (!UseCellPixels() && paint.w > 1 && abs(n.y) < .5 && _VoxelQuality.z < .5)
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

            // Центр удара хранится с точностью 1/16, но покрытие едино для всего квадрата 1/4.
            void Stain(uint2 tile, uint face, uint shape, float packedDye, inout SurfaceData surface)
            {
                if ((shape & (1u<<face)) == 0) return;
                bool wall = (face >> 1) != 1u;
                float2 center = (float2((shape>>8)&15u,shape>>12)+.5)*.25;
                float2 d = (float2)tile + .5 - center;
                uint size = (shape>>6)&3u;
                float3 cell = floor(TransformObjectToWorld(float3(0,0,0))/max(.0001,_LightResponse.x));
                float2 seed = cell.xz + cell.y*float2(7,19);
                float grain = CellGrain(seed+tile);
                half cover;
                if (wall && size==0)
                {
                    // Одна непрерывная колонка по всей высоте со ступенчатым краем.
                    float stripe = 1 + floor(CellGrain(cell.xz+43)*2);
                    float halfWidth = grain > .68 ? 1 : 0;
                    cover = step(abs((float)tile.x-stripe),halfWidth);
                }
                else
                {
                    float radius = size==0 ? 2.2 : .52+.68*size;
                    float reach = radius*(.74+.42*grain);
                    cover = step(dot(d,d),reach*reach);
                    if (wall && tile.x == (uint)center.x && d.y < 0)
                        cover = max(cover,step(-d.y,radius+2*CellGrain(seed+23)));
                    // Редкие отдельные брызги тоже занимают целый квадрат.
                    cover = max(cover,step(.96,grain));
                }
                uint dye = (uint)abs(packedDye)>>8;
                half film = size==0 ? .55h : 1;
                // Бесцветная плёнка сохраняет оттенок, фактуру и рисунок стены.
                if (packedDye < 0)
                {
                    half amount = cover * film * (dye / 255.0h);
                    surface.albedo *= 1 - .53h * amount;
                    surface.smoothness = lerp(surface.smoothness,max(.92h,surface.smoothness),amount);
                    return;
                }
                half3 pigment = half3(dye&31u,(dye>>5)&31u,(dye>>10)&31u)/31;
                #ifndef UNITY_COLORSPACE_GAMMA
                    pigment = SRGBToLinear(pigment);
                #endif
                bool blood = (dye&32768u)!=0;
                half3 base = surface.albedo;
                half3 wet = base*.29h + pigment*(.38h + .36h*Luminance(base));
                if (blood) wet = pigment*(1.62h+.68h*grain+.5h*Luminance(base)) + base*.026h;
                surface.albedo = lerp(base,wet,cover*film);
                surface.smoothness = lerp(surface.smoothness,.78h,cover*film);
                surface.metallic *= 1-cover*film;
            }

            static half3 cellAlbedo;
            static half cellValue;
            static float lightKind;
            void InitializeVoxelSurface(float2 uv, float3 world, float3 normalWS, out SurfaceData surface)
            {
                float2 voxel = _Fabric.x > 0 ? floor((uv + .5) * .5) : 0;
                lightKind = _Fabric.x > 0 ? (_Fabric.z > 0 ? 2 : -1) : _CellNature;
                uv -= voxel * 2;
                #if defined(_MIXED_TINT)
                float4 tint = UNITY_ACCESS_INSTANCED_PROP(Liquid, _LiquidTint);
                #ifndef UNITY_COLORSPACE_GAMMA
                    tint.rgb = SRGBToLinear(tint.rgb);
                #endif
                #else
                float4 condition = UNITY_ACCESS_INSTANCED_PROP(Liquid, _Wear);
                // VillagePlan.FenceFlag. Фасады из крашеного дерева сохраняют
                // свою палитру. У ствола без отделки и забора остаётся материал.
                if (condition.w <= -64) lightKind = 2;
                else if (_CellNature == 4 && condition.w != 0) lightKind = 0;
                // Один цвет всей поверхности. Случайный оттенок целого куба проявлял сетку 4×4.
                float3 baseColor = UseCellPixels() ? _PixelColor.rgb : CELL_COLOR;
                float4 tint = float4(FinishColor(condition.w, normalWS, world, baseColor), _Pattern.w);
                tint.rgb *= 1 + .48 * min(0,condition.z);
                #endif
                // В тени палитру задаёт сама клетка, без мелкого зерна текстуры.
                cellValue = Luminance(tint.rgb);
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
                // У пиксельных материалов только один масштаб зерна, без второго рисунка.
                if (UseCellPixels())
                {
                    float gain = CellPixelSurfaceGain(cellPixel.xyz, (uint)round(cellPixel.w), _PixelStrength);
                    #ifndef UNITY_COLORSPACE_GAMMA
                        gain *= gain;
                    #endif
                    surface.albedo *= gain;
                }
                else if (_CustomMap > .5)
                    surface.albedo *= SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv / _Pattern.z).rgb;
                else if (_VoxelQuality.z < .5)
                {
                    float3 pattern = _Pattern.xyz;
                    if (condition.w != 0) pattern.y *= .32;
                    ApplyCellPattern(uv, world, pattern, CELL_VARIANT, surface);
                }
                float2 wear = condition.xy;
                bool stained = wear.x > 1;
                if (stained) wear = (uint2(abs(wear)) & 255u)/255.0;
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
                    float3 local = _Fabric.x > 0 ? float3(uv-.5,0) : cellPixel.xyz;
                    float tone = CellPixelTone((uint)round(cellPixel.w),CellPixelIndex(local));
                    float soot = saturate(wear.y * _VoxelQuality.y * (.89+.31*tone));
                    surface.albedo = lerp(surface.albedo,surface.albedo*half3(.18,.09,.04),soot);
                    surface.smoothness *= 1-soot;
                }
                if (stained || wear.x * _VoxelQuality.x > 0)
                {
                    // Порядок осей SurfaceStains.Splash. Скос нормали у ребра не сдвигает след.
                    float3 local = cellPixel.xyz;
                    float3 a = abs(local);
                    uint axis = a.y > max(a.x,a.z) ? 1u : a.x > a.z ? 0u : 2u;
                    uint face = axis*2u + (local[axis] < 0 ? 1u : 0u);
                    uint3 xyz = CellPixelCoords(local);
                    uint2 tile = axis==0 ? xyz.zy : axis==1 ? xyz.xz : xyz.xy;
                    if (stained) Stain(tile,face,(uint)condition.x>>8,condition.y,surface);
                    if (wear.x * _VoxelQuality.x > 0)
                    {
                        uint seed = (uint)round(cellPixel.w) ^ (face*13u);
                        surface.albedo *= 1 - Fracture(tile,seed,wear.x)*_VoxelQuality.x;
                    }
                }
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
                        float foam = saturate(.26*shore);
                        // Foam scatters incident light; it has no emission of its own.
                        surface.albedo = lerp(surface.albedo,half3(.82,.93,1),foam);
                        surface.smoothness *= 1-.7*foam;
                    }
                #endif
                #if defined(_NORMALMAP)
                surface.normalTS = UseCellPixels()?half3(0,0,1):UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,uv/_Pattern.z));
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

            half4 CellFragment(Varyings input, float4 pixel : TEXCOORD4) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                PlayerViewClip(input.positionWS.y);
                #if defined(_CELL_GAS)
                    // Gas and debris use the actual cube faces, with no depth fetch or volume integration.
                    half3 gas = _BaseColor.rgb;
                    float palette=NightPaletteStrength();
                    if (palette > 0)
                        gas = lerp(gas, WorldLight(gas,gas,gas*_Pattern.w,input.positionWS,normalize(input.normalWS)),palette);
                    return half4(CellHaze(gas,input.positionWS), saturate(1-_Transmission));
                #else
                    cellPixel = pixel;
                    float3 p = pixel.xyz;
                    float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                    if (_Bevel > 0 && _Fabric.x == 0)
                    {
                        float3 edge = p - clamp(p, -.5+_Bevel, .5-_Bevel);
                        // На общей плоскости соседних блоков нормаль не отклоняется.
                        edge *= 1 - JoinedAxes(p);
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
                        float4 dye = float4(UseCellPixels() ? _PixelColor.rgb : _BaseColor.rgb,_Pattern.w);
                    #endif
                    float soilTop=_CellNature==1 && input.normalWS.y>-.1 ?
                        saturate(.5-p.y)*_BeamSpread.z : -1;
                    lit.rgb = WorldLight(lit.rgb,cellAlbedo,dye.rgb*dye.w,input.positionWS,normalize(input.normalWS),
                        soilTop,lightKind,cellValue);
                    lit.rgb = CellHaze(lit.rgb,input.positionWS);
                    #if defined(_CELL_CLEAR)
                        float3 n = normalize(input.normalWS);
                        float fresnel = pow(1-saturate(dot(view,n)),5);
                        // ChestShaft рисуется до стекла, но после копирования непрозрачной сцены.
                        // Тонкий лист без преломления смешиваем с текущим цветом кадра.
                        if (_ThinPane > .5)
                            return half4(lit.rgb,1-_Transmission*(1-fresnel));
                        float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                        float front = -TransformWorldToView(input.positionWS).z;
                        float depth = max(0,EyeDepth(uv)-front);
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
                            slope += ripple*.18*sin(input.positionWS.xz*12+_Time.y*float2(2,-1.7));
                        }
                        float2 offset = clamp(uv+slope*.018*saturate(depth*4),.001,.999);
                        if (_VoxelQuality.w > .5) offset = uv;
                        else if (EyeDepth(offset) <= front) offset = uv;
                        float passThrough = transmission*(1-fresnel)*exp(-depth*.65);
                        lit.rgb = lerp(lit.rgb,SampleSceneColor(offset),passThrough);
                    #endif
                    return half4(lit.rgb,1);
                #endif
            }

            Varyings CellVertex(Attributes v, out float4 pixel : TEXCOORD4)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                ShapeCell(v.positionOS, v.normalOS);
                // Локальные координаты не теряют точность вдали от начала карты.
                pixel = float4(v.positionOS.xyz, UseCellPixels() ? PixelSeedForInstance() : 0u);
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
            #pragma instancing_options procedural:SetupVoxel
            #pragma target 4.5 PROCEDURAL_INSTANCING_ON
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
            #pragma instancing_options procedural:SetupVoxel
            #pragma target 4.5 PROCEDURAL_INSTANCING_ON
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
            #pragma instancing_options procedural:SetupVoxel
            #pragma target 4.5 PROCEDURAL_INSTANCING_ON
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
