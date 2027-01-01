using UnityEngine;

// The model editor owns the grip and muzzle positions. Only the runtime
// copy of the character gets a different item in its hand.
public sealed partial class WeaponMount
{
    static BlockModel.Attachment Grip(BlockModel m)
        => m.rig?.MainPoint(m) ?? m.attachments.Find(p => p.key == "grip" || p.name == "Хват");

    public static BlockModel Equip(BlockModel character, BlockModel weapon)
    {
        if (Grip(character) == null) return null;
        var copy = Object.Instantiate(character);
        var host = Grip(copy);
        // Never keep the editor's try-on model alongside the fallback gun.
        host.mounted = null;
        host.socketKey = host.socketName = "";
        if (!weapon || !character.CanMount(weapon)) return copy;
        var handle = weapon.attachments.Find(p => p.key == "handle" || p.name == "Рукоять");
        if (handle == null || !weapon.attachments.Exists(p => p.key == "left") ||
            !weapon.attachments.Exists(p => p.key == "right")) return copy;
        host.mounted = weapon;
        host.socketKey = handle.key;
        host.socketName = handle.name;
        return copy;
    }

    readonly BlockModelActor actor;
    readonly BlockModel.Attachment host;
    readonly BlockModel.Attachment left, right, extra, handle, butt;
    public Transform Left => actor ? actor.Frame(left) : null;
    public Transform Right => actor ? actor.Frame(right) : null;
    public Transform Handle => actor ? actor.Frame(handle) : null;
    public bool Ready => Left && Right && Handle;
    internal BlockModel Model=>Ready ? host.mounted : null;
    public float Scale => actor.ModelUnit*(host?.MountScale??1);

    public WeaponMount(BlockModelActor actor)
    {
        this.actor = actor;
        if (!actor) return;
        host = Grip(actor.model);
        var weapon = host?.mounted;
        if (!weapon) return;
        left = weapon.attachments.Find(p => p.key == "left");
        right = weapon.attachments.Find(p => p.key == "right");
        extra = weapon.attachments.Find(p => p.key == "extra");
        butt = weapon.attachments.Find(p => p.key == "butt");
        handle = weapon.attachments.Find(p => p.key == "handle" || p.name == "Рукоять");
    }

    public void SetVisible(bool shooting)
    {
        if (!actor) return;
        var frame = actor.Frame(host);
        bool show = shooting && (Ready || host?.mounted && host.mounted.attachments.Exists(p=>p.key=="edge"));
        if (frame && frame.gameObject.activeSelf != show) frame.gameObject.SetActive(show);
        actor.WeaponHidden = !show;
    }

    public Vector3 Muzzle(int index)
    {
        if (index == 0) return Left.position;
        if (index == 1) return Right.position;
        var third = actor.Frame(extra);
        return third ? third.position : (Left.position + Right.position) * .5f - Left.up * (.5f * Scale);
    }

    internal Vector3 Breech(int side)
    {
        var t=side==0 ? Left : side==1 ? Right : actor.Frame(extra);
        return t ? t.position-t.forward*(t.localPosition.z*Scale) :
            Muzzle(side)-Left.forward*(Left.localPosition.z*Scale);
    }

    // Проверяем соединение с телом, приклад и каждый ствол отдельно.
    // Положение сокетов уже учитывает перелом, размер оружия и наклон рук.
    internal float Clearance(PlayerController owner,float vs,int count)
    {
        float unit=Scale;
        var hand=Handle.position;
        var stock=actor.Frame(butt);
        if (owner.WeaponContact(owner.Bounds.center,hand,.35f*unit,vs)<1 ||
            stock && owner.WeaponContact(stock.position,hand,.5f*unit,vs)<1) return 0;
        float free=1;
        for(int i=0;i<count;i++)
        {
            var tip=Muzzle(i);
            var start=Breech(i);
            if (owner.WeaponContact(hand,start,.38f*unit,vs)<1) return 0;
            free=Mathf.Min(free,owner.WeaponContact(start,tip,.38f*unit,vs));
        }
        return free;
    }

    float tuck;

    internal static float TuckAmount(float current,float free,float shoulder,float dt)
    {
        float required=free<1 ? Mathf.Lerp(1,.32f,free) : 0;
        return Mathf.Max(required,Mathf.Max(shoulder,current-8*dt));
    }

    // Сначала проверяем естественное положение оружия. Иначе отведённые
    // стволы каждый второй кадр давали бы ложное разрешение на выстрел.
    internal bool ResolvePose(PlayerController owner,float dt,float vs,int count)
    {
        actor.AdvanceForWeapon(dt);
        if(actor.growthMotor!=null)FitGrowth(actor.transform.forward,false);
        float free=Clearance(owner,vs,count);
        tuck=TuckAmount(tuck,free,owner.ShoulderPose,dt);
        if(tuck>0)
        {
            actor.TuckWeapon(tuck);
            if(tuck<1 && Clearance(owner,vs,count)<1)
            {
                // Промежуточный наклон может задеть балку даже при свободном
                // горизонтальном положении. Не зацикливаем возврат в стойку.
                tuck=free<1 ? 1 : 0;
                actor.TuckWeapon(tuck);
            }
        }
        return free<1;
    }

    public void SyncReload(float progress,float insert=-1,int side=0)
    {
        float open=Shotgun.OpenAt(progress);
        Hinge(32*open);
        if (!actor) return;
        if(insert<0) insert=Mathf.SmoothStep(1,0,Mathf.Abs(progress-Shotgun.InsertAt)/.17f);
        actor.SyncReload(progress,open,insert,side);
    }

    public void Hinge(float angle)
    {
        if (Ready && left.partId != 0 && left.partId == right.partId)
            Left.parent.localRotation = Quaternion.Euler(angle,0,0);
    }
}
