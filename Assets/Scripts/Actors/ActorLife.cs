using System;
using UnityEngine;

public enum DamageType { Physical, Blast, Fire, Electric, Chemical, Suffocation }

public readonly struct ActorHit
{
    public readonly DamageType type;
    public readonly float amount;
    public readonly string source;
    public readonly Vector3 point, impulse;
    public ActorHit(float amount, DamageType type, string source, Vector3 point = default, Vector3 impulse = default)
    {
        this.amount = amount;
        this.type = type;
        this.source = source;
        this.point = point;
        this.impulse = impulse;
    }
}

[Serializable]
public class VitalSettings
{
    internal VitalSettings Copy() => (VitalSettings)MemberwiseClone();
    [Min(1)] public float maxHP = 100;
    public float physical, blast, fire, electric, chemical, suffocation;
    public float Resistance(DamageType type) => type switch
    {
        DamageType.Physical => physical, DamageType.Blast => blast, DamageType.Fire => fire,
        DamageType.Electric => electric, DamageType.Chemical => chemical, _ => suffocation
    };
}

public sealed class ActorLife
{
    public VitalSettings settings { get; internal set; }
    public float Max => Mathf.Max(1,settings.maxHP);
    public float HP { get; private set; }
    public bool Dead => HP <= 0;
    public ActorHit Last { get; private set; }
    internal float LastLoss { get; private set; }
    internal event Action<DamageType> Damaged;
    internal void SetFraction(float fraction) => HP=Max*Mathf.Clamp01(fraction);
    public event Action<ActorHit> Died;
    public Vector3 impulse;
    internal float impulseScale = 1;
    internal bool braced;
    public float breath, impactDelay;
    public const float BreathTime = 8;
    internal readonly ActorMaterials substances=new();
    public readonly ActorSurface surface = new ActorSurface();

    public ActorLife(VitalSettings settings = null)
    {
        this.settings = settings ?? new VitalSettings();
        Reset();
    }

    public void Reset()
    {
        HP = Max;
        Last = default;
        LastLoss = 0;
        breath = BreathTime;
        impactDelay = 0;
        impulse = default;
        surface.Clear();
        substances.Clear();
    }

    public void Heal(float amount)
    {
        if (!Dead && amount > 0) HP = Mathf.Min(Max, HP + amount);
    }

    internal void AddImpulse(Vector3 force) => impulse+=force*(braced ? .5f : 1)*impulseScale;

    public void Hit(ActorHit hit)
    {
        if (Dead || !(hit.amount > 0)) return;
        // Сопротивление хранится полностью. Иммунитет не превращает удар в лечение.
        float loss = hit.amount * (1 - settings.Resistance(hit.type));
        if (!(loss > 0)) return;
        Last = hit;
        LastLoss = Mathf.Min(HP,loss);
        Damaged?.Invoke(hit.type);
        HP = Mathf.Clamp(HP - loss,0,Max);
        AddImpulse(hit.impulse);
        if (Dead) Died?.Invoke(hit);
    }

    public void Breathe(float dt, bool submerged, bool smoke, Vector3 head)
    {
        if (Dead) return;
        impactDelay = Mathf.Max(0, impactDelay - dt);
        if (!submerged && !smoke) { breath = Mathf.Min(BreathTime, breath + dt * 3); return; }
        float excess = Mathf.Max(0,dt - breath);
        breath = Mathf.Max(0,breath - dt);
        Hit(new ActorHit(excess * 12, DamageType.Suffocation, submerged ? "Под водой" : "Дым",head));
    }
}

// Значения относятся к полному покрытию. В старых библиотеках профиль берётся по имени.
public enum SurfaceRole { None, Coating, Water, Fuel, Fire, Dirt, Mud, Ice, Frozen, Sand, Smoke, Heat }

[Serializable]
public struct Exposure
{
    public bool custom;
    public SurfaceRole role;
    [Range(0,10)] public float gain, dry;
    [Range(0,1)] public float slow, jumpLoss, reloadLoss;
    [Range(0,100)] public float dps;
    public DamageType type;
    [Range(0,2)] public float transfer;

    public static Exposure Default(string name)
    {
        Exposure Profile(SurfaceRole role, float gain, float dry, float slow = 0, float jump = 0,
            float reload = 0, float transfer = 0, float dps = 0) =>
            new Exposure { role = role, gain = gain, dry = dry, slow = slow, jumpLoss = jump,
                reloadLoss = reload, transfer = transfer, dps = dps, type = DamageType.Fire };
        return name switch
        {
            "Water" or "LeafWater" => Profile(SurfaceRole.Water,1,.1f,.2f,.1f,0,.2f),
            "Acid" => new Exposure {role=SurfaceRole.Coating,gain=2,dry=.32f,dps=18,type=DamageType.Chemical},
            "Oil" => Profile(SurfaceRole.Fuel,.6f,.025f,.2f,.1f,.1f,.35f),
            "Fire" => Profile(SurfaceRole.Fire,4,.4f,0,0,0,1.5f,14),
            "BurningWood" => Profile(SurfaceRole.Heat,3,3),
            "Mud" or "WetSand" => Profile(SurfaceRole.Mud,.8f,.05f,.5f,.35f,.2f,.1f),
            "Dirt" or "Clay" => Profile(SurfaceRole.Dirt,1,1),
            "Sand" => Profile(SurfaceRole.Sand,1,1),
            "Ice" => Profile(SurfaceRole.Ice,1,1),
            "FrozenWater" => Profile(SurfaceRole.Frozen,1,.25f,1,1,.7f),
            "Smoke" => Profile(SurfaceRole.Smoke,0,0),
            _ => default
        };
    }
}
