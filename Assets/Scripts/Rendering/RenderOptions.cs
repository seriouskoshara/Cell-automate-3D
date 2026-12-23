using UnityEngine;

[System.Serializable]
public sealed class RenderOptions
{
    [Header("Свет по клеткам")]
    public bool cellLight = true;
    [Tooltip("Лимит объёма света в клетках. Два поля ARGBHalf требуют 16 байт на клетку.")]
    [Min(1)] public int maxLightCells = 37748736;
    [Range(1,16)] public int lightSteps = 7;
    [Range(1,30)] public int updatesPerSecond = 10;
    [Range(0,1)] public float caveBrightness = .13f;
    [Range(0,3)] public float bounce = .85f;

    [Header("Геометрия")]
    public bool rounded = false;
    [Range(.01f,.25f)] public float radius = .075f;
    [Range(2,80)] public float roundDistance = 24;
    public bool frustumCulling = true;
    [InspectorName("Подготовка чанков за кадром"), Range(0,32)]
    [Tooltip("Лимит дополнительных пересборок за кадр в запасе обзора. Видимые чанки всегда готовы сразу.")]
    public int prebuildChunks = 8;

    [Header("Повреждения")]
    [Range(0,1)] public float cracks = .9f;
    [Range(0,1)] public float scorch = .65f;
    [Range(0,500)] public int dustLimit = 128;
    [Range(.1f,4)] public float dustSeconds = 1.1f;
    [Range(.3f,4)] public float dustSize = 1.8f;
    [Range(0,1)] public float dustDensity = .48f;
    public Color dustColor = new Color(.56f,.48f,.39f);

    [Header("Сутки")]
    public bool cycle;
    [Range(0,24)] public float hour = 12;
    [Min(1)] public float daySeconds = 600;
    public bool freezeTime;
    [Range(0,3)] public float daylight = 1;
    [Range(0,1)] public float moonlight = .09f;
    [Range(0,360)] public float azimuth = 145;
    public Color moonColor = new Color(.47f,.61f,1);

    [Header("GPU")]
    [Range(.5f,1.25f)] public float renderScale = 1;
    public bool softShadows = true;
    public bool simpleRoundedShadows = true;
    public bool chunkShadows = true;
    [Range(3,120)] public float shadowDistance = 36;
    public bool surfaceDetail = true;
    public bool refraction = true;
    [Range(2,8)] public int volumeSamples = 6;
    public bool counters;
}
