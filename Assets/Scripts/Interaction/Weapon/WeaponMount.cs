using UnityEngine;

// The model editor owns the grip and muzzle positions. Only the runtime
// copy of the character gets a different item in its hand.
public sealed class WeaponMount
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
    readonly BlockModel.Attachment left, right, extra, handle;
    public Transform Left => actor ? actor.Frame(left) : null;
    public Transform Right => actor ? actor.Frame(right) : null;
    public Transform Handle => actor ? actor.Frame(handle) : null;
    public bool Ready => Left && Right;
    public float Scale => actor.ModelUnit;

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

    public void SyncReload(float progress)
    {
        float open=Shotgun.OpenAt(progress);
        Hinge(32*open);
        if (!actor) return;
        float insert=Mathf.SmoothStep(1,0,Mathf.Abs(progress-Shotgun.InsertAt)/.17f);
        actor.SyncReload(progress,open,insert);
    }

    public void Hinge(float angle)
    {
        if (Ready && left.partId != 0 && left.partId == right.partId)
            Left.parent.localRotation = Quaternion.Euler(angle,0,0);
    }
}
