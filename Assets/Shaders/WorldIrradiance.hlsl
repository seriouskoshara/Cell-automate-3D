#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "NightPalette.hlsl"
#include "CellAmbient.hlsl"

TEXTURE3D(_WorldIrradiance);
SAMPLER(sampler_WorldIrradiance);
float4 _GridOrigin;
float4 _GridLight; // inverse world dimensions, active
float4 _ChestSource; // xyz в мире, w = 1 / дальность
float4 _ChestAxis;   // xyz направление, w = отражённый свет грунта
float4 _BeamSpread;  // xy тангенсы полууглов, z шаг сетки, w рассеяние
float4 _ChestShadowIndex; // x = индекс света URP, y = яркость
int _ShotLightCount;
float4 _ShotPositions[8]; // xyz в мире, w = 1 / радиус²
half4 _ShotColors[8];

half3 ShotLight(float3 world, float3 normal, half3 albedo)
{
    half3 light = 0;
    [loop] for (int i=0; i<_ShotLightCount; i++)
    {
        float3 delta = _ShotPositions[i].xyz - world;
        float d2 = dot(delta,delta);
        float r2 = d2 * _ShotPositions[i].w;
        if (r2 >= 1) continue;
        float facing = saturate(dot(normal,delta) * rsqrt(max(d2,1e-6)) + .14);
        float falloff = (1-r2)*(1-r2) / (1 + 12*r2);
        light += _ShotColors[i].rgb * (facing * falloff);
    }
    return light * (albedo + .064h);
}
half3 ChestBeam(float3 world, float3 normal, half3 albedo, float soilTop)
{
    if (_ChestShadowIndex.y <= 0 || _ChestSource.w <= 0) return 0;
    float3 delta = world - _ChestSource.xyz;
    float3 axis = _ChestAxis.xyz;
    float forwardDist = dot(delta,axis);
    float u = forwardDist*_ChestSource.w;
    if (forwardDist < .045 || u >= 1) return 0;
    float3 right = normalize(cross(float3(0,1,0),axis));
    float3 up = cross(axis,right);
    float2 edge = abs(float2(dot(delta,right),dot(delta,up)))/(forwardDist*_BeamSpread.xy);
    float ridge = (edge.x+edge.y)*.685;
    if (max(max(edge.x,edge.y),ridge)>1) return 0;

    float3 ray=normalize(delta);
    float facing=dot(normal,-ray);
    bool blocked=facing<=0;
    int lightIndex=(int)_ChestShadowIndex.x;
    if (lightIndex>=0 && !blocked)
        blocked=AdditionalLightRealtimeShadow(lightIndex,world,-ray)<.5h;
    if (blocked)
    {
        // Отражённый свет в неглубокой колее. В тени высокой преграды
        // верхняя проба также закрыта, там остаётся только ночное освещение.
        if (soilTop<0 || lightIndex<0 || _ChestAxis.w<=0) return 0;
        float3 raised=world+float3(0,soilTop+_BeamSpread.z*1.22,0);
        if (AdditionalLightRealtimeShadow(lightIndex,raised,normalize(_ChestSource.xyz-raised))<.5h) return 0;
        if (normal.y<.2) facing=-ray.y;
    }
    float fade=(1-smoothstep(.33,1,u))*(1-smoothstep(.967,1,edge.x));
    // У глаз героя пятно мягко слабеет к дальней границе. Длина конуса и
    // проверка видимости цели по PlayerSight остаются прежними.
    fade*=1-_CellMoonAxis.w*(.14+.66*smoothstep(.37,.84,u));
    fade *= (1-smoothstep(.58,1,edge.y))*(1-smoothstep(.91,1,ridge));
    fade *= (1-.32*edge.x*edge.x-.30*edge.y*edge.y);
    half incidence=min(.76h,.34h+.66h*saturate(facing));
    half3 tint=(albedo+.064h)*half3(1,.84,.59);
    if (blocked)
        tint=lerp(tint,Luminance(tint).xxx,.65h)*half3(.29h,.34h,.91h)*_ChestAxis.w;
    return tint*(fade*incidence*_ChestShadowIndex.y*2.35);
}

// В URP Lit точечный свет попадает под общее затемнение ночи.
// Восстанавливаем его цвет для движущихся тел и режима без сетки.
half3 LampLight(float3 world, half3 normal)
{
    half3 light=0;
    #if defined(_ADDITIONAL_LIGHTS) || USE_CLUSTER_LIGHT_LOOP
    UNITY_BRANCH
    if (_NightPalette.w>0)
    {
        InputData inputData=(InputData)0;
        inputData.positionWS=world;
        float4 screen=ComputeScreenPos(TransformWorldToHClip(world));
        inputData.normalizedScreenSpaceUV=screen.xy/screen.w;
        uint count=GetAdditionalLightsCount();
        LIGHT_LOOP_BEGIN(count)
            Light lamp=GetAdditionalLight(lightIndex,world);
            light+=lamp.color*lamp.distanceAttenuation*saturate(dot(normal,lamp.direction));
        LIGHT_LOOP_END
    }
    #endif
    return light;
}

// nature < 0 — модели и частицы, 0 — постройки, 1 — грунт.
// Растения и ограды (>=2) освещаются без подмены цвета вне луча.
half3 WorldLight(half3 lit, half3 albedo, half3 emission, float3 world, float3 normal,
                 float soilTop = -1, float nature = -1, half cellValue = -1)
{
    float daylight = CellExposure();
    float sky = 1;
    float3 indirect = 0;
    if (_GridLight.w > 0)
    {
        float3 uv = (world - _GridOrigin.xyz + normal * (_LightResponse.x * .16)) * _GridLight.xyz;
        if (all(uv >= 0) && all(uv < 1))
        {
            float4 field = SAMPLE_TEXTURE3D_LOD(_WorldIrradiance,sampler_WorldIrradiance,uv,0);
            if (field.a < 0)
                field = SAMPLE_TEXTURE3D_LOD(_WorldIrradiance,sampler_WorldIrradiance,uv+normal*(_LightResponse.x*.52)*_GridLight.xyz,0);
            sky = lerp(_LightResponse.y,1,saturate(field.a));
            indirect = field.rgb * _LightResponse.z;
        }
    }
    half3 baseLight=CellAmbient(max(0,lit-emission)*sky*daylight,albedo,normal.y,sky);
    half3 beam=ChestBeam(world,normal,albedo,soilTop);
    half3 local=emission+(albedo+.064h)*indirect+ShotLight(world,normal,albedo);
    half dimmed=saturate(1-sky*daylight*(1-_CellNightFill.w));
    if (dimmed>0)
        local+=(albedo+.064h)*LampLight(world,normal)*(dimmed*.31831h);
    float palette=NightPaletteStrength();
    UNITY_BRANCH
    if (palette>0 && nature<2)
    {
        // Берём фактический свет после проверки теней, включая свет от огня и выстрелов.
        half3 active=beam+local;
        half strength=max(active.r,max(active.g,active.b));
        half cold=palette*(1-smoothstep(.001h,.056h,strength));
        half value=saturate((cellValue<0 ? Luminance(albedo) : cellValue)*3.5h);
        // На стенах и мебели яркость материала помогает различать контуры.
        // Подвижные модели используют только цвет детали, без привязки к миру.
        half tone=.15h+.65h*value;
        if (nature>=0)
            tone=lerp(tone,VoxelTone(),.52h);
        half material=.36h+.84h*value;
        half3 night=NightColor(tone,normal,material)*sky;
        baseLight=lerp(baseLight,night,cold);
    }
    return baseLight+local+beam;
}
