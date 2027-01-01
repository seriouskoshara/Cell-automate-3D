using System;
using UnityEngine;

public enum DamageType { Physical, Blast, Fire, Electric, Chemical, Suffocation }

public readonly struct ActorHit
{
    public enum Contact { Default, Blunt, Thrust, Chop, Sweep }
    public readonly Contact contact;
    public readonly DamageType type;
    public readonly float amount;
    public readonly string source;
    public readonly Vector3 point, impulse;
    internal readonly Vector3 shotDirection;
    internal bool FromShot => shotDirection != Vector3.zero;
    internal Vector3 WoundAxis => FromShot ? shotDirection : impulse.normalized;
    public ActorHit(float amount, DamageType type, string source, Vector3 point = default, Vector3 impulse = default,
        Vector3 shotDirection = default, Contact contact = Contact.Default)
    {
        this.amount = amount;
        this.type = type;
        this.source = source;
        this.point = point;
        this.impulse = impulse;
        this.shotDirection = shotDirection;
        this.contact = contact;
    }
}

[Serializable]
public class VitalSettings
{
    internal VitalSettings Copy() => (VitalSettings)MemberwiseClone();
    [Min(1)] public float maxHP = 100;
    [Min(.1f)] public float walkSpeed = 4f;
    public float physical, blast, fire, electric, chemical, suffocation;
    public float Resistance(DamageType type) => type switch
    {
        DamageType.Physical => physical, DamageType.Blast => blast, DamageType.Fire => fire,
        DamageType.Electric => electric, DamageType.Chemical => chemical, _ => suffocation
    };
}

public sealed class ActorLife
{
    internal Func<ActorHit,float> localProtection;
    internal TissueBody tissue;
    internal bool UsesTissue {get;private set;}
    internal int HitVersion {get;private set;}
    internal void BindTissue(TissueBody value)
    {
        tissue=value;
        UsesTissue=value!=null;
        if(value!=null && !Dead)HP=Max;
    }

    // Only projectile advancement batches damage. Position, material removal
    // and impulse are immediate. Publish the final topology once before AI.
    internal sealed class Volley
    {
        readonly System.Collections.Generic.List<ActorLife> touched=new();
        internal void Add(ActorLife life)
        {
            if(!life.queued){life.queued=true;touched.Add(life);}
        }
        internal void Flush()
        {
            foreach(var life in touched){life.queued=false;life.FinishTissue();}
            touched.Clear();
        }
    }
    bool queued;
    internal void FinishTissue()
    {
        var grid=tissue;
        if(grid==null || !grid.Pending || Dead)return;
        grid.Finish(Last);
        CheckBody();
    }
    internal void CheckBody()
    {
        if(tissue!=null && !tissue.Alive && !Dead)
        {
            HP=0;
            Died?.Invoke(Last);
        }
    }
    public VitalSettings settings { get; internal set; }
    public float Max => Mathf.Max(1,settings.maxHP);
    public float HP { get; private set; }
    public bool Dead => HP <= 0;
    public ActorHit Last { get; private set; }
    internal float LastLoss { get; private set; }
    internal event Action<DamageType> Damaged;
    internal void SetFraction(float fraction)
    {
        if(!UsesTissue)HP=Max*Mathf.Clamp01(fraction);
        else if(!Dead)HP=Max;
    }
    public event Action<ActorHit> Died;
    public Vector3 impulse;
    // Суммируем векторы за один шаг движения. Дробь преодолевает
    // сопротивление опоры всем зарядом, встречные толчки компенсируются.
    Vector3 shot,transferred,shotOrigin,shotTorque;
    float footing=1;
    bool hasContact;
    internal void NextMotion(float support)
    {
        shot=transferred=shotTorque=default;
        hasContact=false;
        footing=support;
    }

    // Сумма моментов не сводится к приложению всего заряда в последней
    // ране. Отсчёт от первой точки сохраняет точность вдали от начала мира.
    internal Vector3 AngularImpulse(Vector3 center,float size)
    {
        if(!hasContact)
        {
            var lever=Last.point==default?default:Vector3.ClampMagnitude(Last.point-center,size*.8f);
            return Vector3.Cross(lever,impulse);
        }
        var torque=shotTorque+Vector3.Cross(shotOrigin-center,shot);
        float factor=shot.sqrMagnitude>.0001f?Mathf.Clamp01(transferred.magnitude/shot.magnitude):0;
        return Vector3.ClampMagnitude(torque*Mathf.Lerp(.22f,1,factor),size*12);
    }

    void Receive(ActorHit hit)
    {
        if(!hit.FromShot){AddImpulse(hit.impulse);return;}
        var push=hit.impulse*impulseScale*(braced?.5f:1);
        if(push==default)return;
        if(!hasContact){shotOrigin=hit.point;hasContact=true;}
        shotTorque+=Vector3.Cross(hit.point-shotOrigin,push);
        shot+=push;
        // Удельная кинетическая энергия после передачи импульса. Работа
        // против опоры расходуется до начала скольжения. Масштаб игровой.
        float speed2=shot.sqrMagnitude;
        float barrier=footing*1.35f;
        float excess=Mathf.Max(0,speed2-barrier*barrier);
        // Ограничиваем отдачу всей очереди за шаг, не каждого осколка.
        var next=shot.normalized*Mathf.Min(8.5f,Mathf.Sqrt(excess));
        impulse=Vector3.ClampMagnitude(impulse+next-transferred,19);
        transferred=next;
    }
    internal float impulseScale = 1;
    internal float bodyMass=1;
    // У взрывов и направленных полей нет контакта с массой из ActorSweep.
    // Пинки, пули и сжиматель уже передают изменение скорости цели.
    internal Vector3 ExternalImpulse(Vector3 force)=>force/Mathf.Max(.5f,bodyMass);
    internal bool braced;
    public float breath, impactDelay;
    internal Rigidbody impactBody;
    internal Vector3 bodyPush;
    public const float BreathTime = 8;
    internal float airFactor=1,swim=1,lift,jump=1;
    internal bool gills;
    internal float conceal;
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
        impactBody=null;
        bodyPush=default;
        impulse = default;
        NextMotion(1);
        surface.Clear();
        substances.Clear();
    }

    public void Heal(float amount)
    {
        if (!UsesTissue && !Dead && amount > 0) HP = Mathf.Min(Max, HP + amount);
    }

    internal void AddImpulse(Vector3 force) => impulse+=force*(braced ? .5f : 1)*impulseScale;

    public void Hit(ActorHit hit)=>Hit(hit,null);

    internal void ApplyMaterial(byte id,float dose,SurfaceCatalog catalog,Vector3 point)
    {
        surface.Apply(id,dose,catalog);
        if(!Dead && dose>0)tissue?.Splash(point,id,dose,catalog);
    }

    // The local reaction has already paid resistance and removed the layer.
    // Publish the batch once without excavating a second wound at the chest.
    internal void PublishReaction(ActorHit hit)
    {
        HitVersion++;
        Last=hit;
        LastLoss=hit.amount;
        FinishTissue();
        Damaged?.Invoke(hit.type);
    }

    internal void Hit(ActorHit hit,Volley volley,in TissueShot shape=default,in BodyManager.Strike strike=default)
    {
        if (Dead || !(hit.amount > 0)) return;
        // Сопротивление хранится полностью. Иммунитет не превращает удар в лечение.
        float loss = hit.amount * (1 - settings.Resistance(hit.type));
        if(localProtection!=null)loss*=localProtection(hit);
        if (!(loss > 0)) return;
        if(UsesTissue && (tissue==null || !tissue.Damage(hit,loss,shape,strike)))return;
        HitVersion++;
        Last = hit;
        LastLoss = UsesTissue?loss:Mathf.Min(HP,loss);
        if(UsesTissue)
        {
            Receive(hit);
            if(volley==null)FinishTissue();else volley.Add(this);
            Damaged?.Invoke(hit.type);
            return;
        }
        Damaged?.Invoke(hit.type);
        HP = Mathf.Clamp(HP - loss,0,Max);
        Receive(hit);
        if (Dead) Died?.Invoke(hit);
    }

    public void Breathe(float dt, bool submerged, bool smoke, Vector3 head)
    {
        if (Dead) return;
        impactDelay = Mathf.Max(0, impactDelay - dt);
        if(impactDelay==0)impactBody=null;
        if(UsesTissue)return;
        if(gills && submerged && !smoke){breath=BreathTime;return;}
        breath=Mathf.Min(breath,BreathTime*airFactor);
        if (!submerged && !smoke) { breath = Mathf.Min(BreathTime*airFactor, breath + dt * 3); return; }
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
