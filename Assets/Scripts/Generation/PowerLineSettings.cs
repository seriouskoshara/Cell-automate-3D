using UnityEngine;

[System.Serializable]
public sealed class PowerLineSettings
{
    public const int DefaultWire=25;
    public const int MinHeight=12, MaxHeight=48, MaxWires=4, MaxSpacing=6;
    public const int MinStep=32, MaxStep=200;
    public const float MaxSag=10;

    public bool enabled=true;
    [Range(MinHeight,MaxHeight)] public int height=24;
    public bool followPlots=true;
    [Tooltip("При отключённой привязке к участкам. Шаг вдоль улицы подстраивается под длину ряда и въезды.")]
    [Range(MinStep,MaxStep)] public int step=128;
    [Range(1,MaxWires)] public int count=2;
    [Range(1,MaxSpacing)] public int spacing=4;
    [Range(0,MaxSag)] public float minSag=2.8f;
    [Range(0,MaxSag)] public float maxSag=3.6f;
    public int wireId=DefaultWire;
    public int poleId=8;
    public int insulatorId=1;

    public static bool Matches(MaterialLibrary library,int id,MatKind kind) =>
        library && id>0 && id<255 && id<library.materials.Count && library.materials[id]?.kind==kind;

    public bool ValidMaterials(MaterialLibrary library) =>
        Matches(library,wireId,MatKind.Cloth) && Matches(library,poleId,MatKind.Solid) &&
        Matches(library,insulatorId,MatKind.Solid);

    // План читается фоновыми потоками. Изменения в интерфейсе вступают в силу при следующей генерации.
    internal PowerLineSettings Snapshot(MaterialLibrary library)
    {
        var copy=(PowerLineSettings)MemberwiseClone();
        copy.height=Mathf.Clamp(height,MinHeight,MaxHeight);
        copy.step=Mathf.Clamp(step,MinStep,MaxStep);
        copy.count=Mathf.Clamp(count,1,MaxWires);
        copy.spacing=Mathf.Clamp(spacing,1,MaxSpacing);
        copy.minSag=Mathf.Clamp(Mathf.Min(minSag,maxSag),0,MaxSag);
        copy.maxSag=Mathf.Clamp(Mathf.Max(minSag,maxSag),0,MaxSag);
        if (enabled && !ValidMaterials(library))
        {
            Debug.LogWarning("ЛЭП пропущены. Выберите ткань для провода и твёрдые материалы для опор и изоляторов.");
            copy.enabled=false;
        }
        return copy;
    }
}
