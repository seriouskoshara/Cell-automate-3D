using UnityEngine;

// Снимок для одной ветви. Все оттенки здесь в том же пространстве, что и MatDef.color.
internal readonly struct ShotAppearance
{
    internal readonly Color surface, core, edge, coat;
    internal readonly float intensity;
    internal bool Coated => coat.a > 0;
    internal Color Impact => core;

    // У дроби мощность разделена между ветвями одного ствола.
    internal static float Pressure(GunRound round,int copies=1)
    {
        float power=Mathf.Max(0,round.power)*Mathf.Max(1,copies);
        float speed=Mathf.Sqrt(Mathf.Clamp(round.speed/160,.25f,2));
        return Mathf.Clamp(.52f+.48f*Mathf.Sqrt(power/32)*speed,.68f,1.42f);
    }

    static Color Shell(GunCard card) => card switch
    {
        GunCard.Buckshot => new Color(1f,.69f,.22f),
        GunCard.Blast => new Color(1f,.42f,.055f),
        GunCard.Absorber => new Color(.67f,.18f,1),
        GunCard.Compressor => new Color(.015f,1,.83f),
        GunCard.Replicator => new Color(.48f,1,.12f),
        GunCard.Exchange => new Color(1,.11f,.62f),
        GunCard.Reflector => new Color(.32f,.56f,1),
        GunCard.Convert => new Color(.94f,.22f,1),
        GunCard.Displacer => new Color(1,.27f,.16f),
        GunCard.Generator => new Color(.98f,.8f,.12f),
        _ => new Color(.04f,.88f,1)
    };

    internal static Color Neon(Color source, Color fallback)
    {
        Color.RGBToHSV(source,out float h,out float s,out float v);
        float weight=Mathf.Min(Mathf.InverseLerp(.1f,.3f,s),Mathf.InverseLerp(.08f,.2f,v));
        if(weight<=0) return fallback;
        if(weight>=1) return Color.HSVToRGB(h,Mathf.Max(.83f,s),1);
        Color.RGBToHSV(fallback,out float start,out float sat,out _);
        float hue=Mathf.Repeat(start+Mathf.DeltaAngle(start*360,h*360)*weight/360,1);
        return Color.HSVToRGB(hue,Mathf.Lerp(sat,.9f,weight),1);
    }

    internal ShotAppearance(Color color,GunCard shell,bool boosted,float glow,MatDef coating)
    {
        surface=color;
        edge=Shell(shell);
        core=Neon(color,edge);
        if(shell is GunCard.Open or GunCard.Empty) edge=core;
        coat=coating==null ? Color.clear : Neon(coating.color,edge);
        intensity=(boosted?5f:2.4f)+Mathf.Max(glow,coating?.glow??0);
    }

    internal static ShotAppearance Resolve(GunRound round,MaterialLibrary lib,MaterialRegistry reg)
    {
        byte id=round.materialId;
        if(id==0 && lib!=null && reg!=null)id=GunMaterial.Resolve(round.body,lib,reg);
        MatDef d=round.material??(id>0 && lib!=null && id<lib.materials.Count ? lib.materials[id] : null);
        return new ShotAppearance(d?.color??Color.white,round.payload,round.glow,d?.glow??0,
            round.effect>0 && lib!=null && round.effect<lib.materials.Count ? lib.materials[round.effect] : null);
    }
}
