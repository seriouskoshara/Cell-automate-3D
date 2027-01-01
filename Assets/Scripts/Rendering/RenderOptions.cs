using UnityEngine;

[System.Serializable]
public sealed class RenderOptions
{
    public bool cellLight = true;
    [Tooltip("Лимит объёма света в клетках. Два поля ARGBHalf требуют 16 байт на клетку.")]
    [Min(1)] public int maxLightCells = 37748736;
    [Range(1,16)] public int lightSteps = 7;
    [Range(1,30)] public int updatesPerSecond = 10;
    [Range(0,1)] public float caveBrightness = .13f;
    [Range(0,3)] public float bounce = .85f;

    public bool rounded = false;
    [Range(.01f,.25f)] public float radius = .075f;
    [Range(2,80)] public float roundDistance = 24;
    public bool frustumCulling = true;
    public bool gpuInstances = true;
    [Range(0,32)]
    [Tooltip("Лимит дополнительных пересборок за кадр в запасе обзора. Видимые чанки всегда готовы сразу.")]
    public int prebuildChunks = 8;

    [Tooltip("Амплитуда волны на поверхности при попадании. 0 отключает деформацию, 100 сохраняет обычную силу. На урон и физику не влияет.")]
    [Range(0,200)] public int impactWaveStrength = 100;
    [Range(0,1)] public float cracks = .9f;
    [Range(0,1)] public float scorch = .65f;
    [Range(0,500)] public int dustLimit = 128;
    [Range(.1f,4)] public float dustSeconds = 1.1f;
    [Range(.3f,4)] public float dustSize = 1.8f;
    [Range(0,1)] public float dustDensity = .48f;
    public Color dustColor = new Color(.56f,.48f,.39f);

    public bool cycle;
    [Range(0,24)] public float hour = 12;
    [Min(1)] public float daySeconds = 600;
    public bool freezeTime;
    [Range(0,3)] public float daylight = 1;
    [Range(0,1)] public float moonlight = .09f;
    [Range(0,360)] public float azimuth = 145;
    public Color moonColor = new Color(.47f,.61f,1);

    public const float MinPanelDistance=1.8f, MaxPanelDistance=6f;
    public const float MinPanelReach=1.5f, MaxPanelReach=7f;
    [Header("Проекция Xeno")]
    [Range(MinPanelReach,MaxPanelReach)] public float panelReach=3.8f;
    [Range(MinPanelDistance,MaxPanelDistance)] public float panelDistance=2.1f;
    [Range(0,100)] public int panelTransparency=20;
    [Range(0,100)] public int tabTransparency=10;
    public bool xenoEstonian;

    [Header("Ночь и нагрудный фонарь")]
    [Range(0,100)] public int nightAmbient = 30;
    public bool chestLight = true;
    [Range(0,100)] public int beamBrightness = 55;
    [Range(20,140)] public int beamAngle = 68;
    [Tooltip("В виде сверху расширяет обзор за каждой гранью луча даже при выключенном фонаре. В первом лице обзор определяет камера.")]
    [Range(0,15)] public int sightMargin = 7;
    public const float MaxSightRadius=15;
    [Tooltip("Круговой обзор в виде сверху от центра игрока. 0 оставляет только сектор перед героем.")]
    [Range(0,MaxSightRadius)] public float sightRadius = 2.5f;
    public bool showSightRadius = true;
    [Tooltip("Как далеко враг замечает линзу ночью при яркости 100%. Ноль отключает реакцию на свет.")]
    [Range(0,80)] public int lampNoticeRange = 65;
    [Range(2,30)] public float beamRange = 14;
    [Range(-60,60)] public int beamTilt = 23;
    [Range(0,100)] public int beamScatter = 45;
    [Range(0,100)] public int groundShadowColor = 100;
    [UnityEngine.Serialization.FormerlySerializedAs("nightFoliage")]
    [Range(0,100)] public int nightPalette = 100;

    [Range(.5f,1.25f)] public float renderScale = 1;
    public bool softShadows = true;
    public bool simpleRoundedShadows = true;
    public bool chunkShadows = true;
    [Range(3,120)] public float shadowDistance = 36;
    public bool surfaceDetail = true;
    [Tooltip("Пиксельный рисунок на гранях и мелкие кубики при разрушении. Не меняет симуляцию.")]
    public bool pixelVoxels = true;
    [Range(0,1)] public float depthOutline = .78f;
    [Range(0,4)] public float grassRecovery = 1.2f;
    public bool refraction = true;
    public bool counters;
}
