using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class Shooter
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;
    readonly PlayerController player;
    readonly CameraController cam;
    readonly Projectiles proj;
    internal void QueueLights(VoxelRenderer renderer) => proj.QueueLights(renderer);

    public bool active;
    readonly Shotgun gun;
    readonly WeaponWorkshop workshop;
    public bool Editing => workshop.open;
    public void Draw() => workshop.Draw(gun);
    readonly WeaponMount mount;
    public void Dispose()
    {
        if (player.Actor) player.Actor.Posed -= DrawMounted;
        proj.Dispose();
    }

    void DrawMounted()
    {
        mount.SetVisible(active);
        if (!active || !mount.Ready) return;
        mount.Hinge(gun.Remaining > 0 ? 32 : 0);
        proj.DrawAttachments(mount,gun);
    }
    public void Clear() => proj.Clear();
    public string Label => "F огонь · G мастерская" + (active ?
        $" · ТОЗ-БМ {gun.Next + 1}/{gun.programs.Length} · L зарядить" +
        (gun.Remaining > 0 ? $" · зарядка {gun.Remaining:F1}" : "") : "");

    public Shooter(VoxelWorld world, MaterialRegistry registry, FreeParticles particles,
                   PlayerController p, CameraController c, CellOperations ops, MaterialLibrary library)
    {
        w = world; reg = registry; fp = particles; player = p; cam = c;
        mount = new WeaponMount(player.Actor);
        mount.SetVisible(false);
        if (player.Actor) player.Actor.Posed += DrawMounted;
        gun = new Shotgun(library, reg);
        workshop = new WeaponWorkshop(library, reg);
        proj = new Projectiles(w, reg, fp, ops, library);
    }

    public void Update(float dt, float vs, bool overUI,int viewLimit)
    {
        try { InputAndFire(dt,vs,overUI,viewLimit); }
        finally { player.PrepareRig(dt,vs); }
    }

    void InputAndFire(float dt, float vs, bool overUI,int viewLimit)
    {
        // Снаряды живут независимо от режима стрельбы
        gun.Tick(dt,player.life.surface.Reload);
        if (dt > 0 && !player.life.Dead && gun.Shield) fp.ReflectIncoming((player.pos + Vector3.up * player.height * .5f) / vs, player.height * .65f / vs);
        if (dt > 0) proj.Step(dt);
        proj.Render(vs);

        bool toggle = false, cyc = false, fire = false, reload = false;
        Vector2 mpos = Vector2.zero;
        bool typing = !Editing && GUIUtility.keyboardControl != 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) return;
        if (!typing) { toggle = kb.fKey.wasPressedThisFrame; cyc = kb.gKey.wasPressedThisFrame; }
        fire = ms.leftButton.wasPressedThisFrame;
        reload = !typing && kb.lKey.wasPressedThisFrame;
        mpos = ms.position.ReadValue();
#else
        if (!typing) { toggle = Input.GetKeyDown(KeyCode.F); cyc = Input.GetKeyDown(KeyCode.G); }
        fire = Input.GetMouseButtonDown(0);
        reload = !typing && Input.GetKeyDown(KeyCode.L);
        mpos = Input.mousePosition;
#endif

        if (cyc) workshop.open = !workshop.open;
        if (toggle && !Editing) active = !active;
        mount.SetVisible(active);
        if (player.life.Dead || dt <= 0 || !active || overUI || Editing || typing || cyc) { player.Aim(Vector3.zero); return; }

        // Точка прицеливания: первая клетка вещества под курсором, иначе точка на луче вдаль
        Ray ray = cam.cam.ScreenPointToRay(new Vector3(mpos.x, mpos.y, 0f));
        Vector3 target;
        int hx, hy, hz;
        if (Raycast(ray, vs, viewLimit, out hx, out hy, out hz))
            target = new Vector3(hx + 0.5f, hy + 0.5f, hz + 0.5f);
        else
            target = ray.origin / vs + ray.direction.normalized * 150f;

        if (fp.combat != null && fp.combat.Aim(ray,out var enemyPoint) && enemyPoint.y<viewLimit &&
            (enemyPoint*vs-ray.origin).sqrMagnitude <= (target*vs-ray.origin).sqrMagnitude)
            target = fp.combat.Enemy.Bounds.center/vs;
        // Колодка в клетках
        Vector3 muzzle = (player.pos + Vector3.up * (player.height * 0.7f)) / vs;
        Vector3 to = target - muzzle;
        float dist = to.magnitude;
        player.Aim(to);
        if (dist < .5f) return;
        Vector3 dir = to / dist;
        Quaternion aim = Quaternion.LookRotation(dir);
        if (reload && gun.Remaining <= 0)
        {
            gun.Reload();
            player.ShowReload();
        }
        if (!mount.Ready) proj.DrawGun(muzzle, aim, vs, gun);
        if (!fire || !gun.Fire(out var shot)) return;
        if (mount.Ready)
        {
            player.Actor.Apply();
            mount.Hinge(0);
        }
        var r = shot.round;
        // Приклад отклоняет весь веер, сохраняя интервалы между копиями.
        Vector2 fanSpread = shot.copies > 1 ? Random.insideUnitCircle * r.spread : Vector2.zero;
        for (int i = 0; i < shot.Count; i++)
        {
            int muzzleIndex = shot.Muzzle(i);
            float offset = (muzzleIndex - (gun.Muzzles - 1) * .5f) * .65f;
            Vector3 start = muzzle + aim * new Vector3(offset, 0, 0);
            Vector3 end = mount.Ready ? mount.Muzzle(muzzleIndex) / vs : start + dir * 5;
            if (mount.Ready) start = end - mount.Left.forward * (4 * mount.Scale / vs);
            Vector3 path = target - end;
            Quaternion launch = Vector3.Dot(path,dir) > 0 ? Quaternion.LookRotation(path) : aim;
            var split = shot.SplitOffset(i);
            Vector3 lateral = launch * new Vector3(split.x, split.y, 0);
            Vector3 aimPoint = target + lateral * path.magnitude;
            Vector2 spread = shot.copies > 1 ? fanSpread : Random.insideUnitCircle * r.spread;
            Vector3 localDir = new Vector3(split.x, split.y, 1).normalized;
            Vector3 velocity = launch * Quaternion.Euler(spread.x, spread.y, 0) * localDir * r.speed;
            velocity.y += .5f * r.gravity * path.magnitude / r.speed;
            proj.Spawn(start, velocity, aimPoint, r, end - start);
        }
        player.ShowShot(dir);
        if (gun.Remaining > 0) player.ShowReload();
    }

        bool IsSolidCell(int x, int y, int z)
    {
        if (BodyManager.IsBodyCell(x, y, z)) return true;
        byte id = w.g[w.Idx(x, y, z)];
        if (id == 0 || id >= reg.n) return false;
        MatKind k = reg.kind[id];
        return k == MatKind.Solid || k == MatKind.Powder || k == MatKind.Liquid;
    }

    // Шаг по лучу камеры в клетках; первая клетка вещества
    bool Raycast(Ray ray, float vs, int viewLimit, out int hx, out int hy, out int hz)
    {
        hx = hy = hz = 0;
        Vector3 o = ray.origin / vs;
        Vector3 d = ray.direction.normalized;
        const float step = 0.25f;
        const float maxDist = 1200f;
        for (float t = 0f; t < maxDist; t += step)
        {
            Vector3 p = o + d * t;
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            if (y>=viewLimit || !w.In(x, y, z)) continue;
            if (IsSolidCell(x, y, z)) { hx = x; hy = y; hz = z; return true; }
        }
        return false;
    }
}
