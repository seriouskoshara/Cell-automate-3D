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
    internal Projectiles Shots => proj;
    internal void RenderEffects(VoxelRenderer renderer,float dt) => proj.RenderEffects(renderer,dt);

    public bool active;
    Shotgun gun;
    internal Shotgun RunGun => gun;
    readonly MaterialLibrary library;
    readonly GunHud hud=new();
    float stillTime,focusTime;
    Vector3 previousPosition;
    bool onHull;
    internal bool CanBreach => fp.HullDamage(gun.ContactPreview(0).energy)>0 ||
        fp.HullDamage(gun.ContactPreview(1).energy)>0;
    internal void DrawRunHud() => hud.Draw(gun,ReloadRate,library,fp);
    float ReloadRate => gun.coldGrip && player.life.surface[reg.surfaces.fire]>0 ? 1 : player.life.surface.Reload;
    internal void ResetRun()
    {
        player.life.Damaged-=gun.Wounded;
        gun=new Shotgun(library,reg);
        player.life.Damaged+=gun.Wounded;
        proj.owner=gun;
        hud.Clear();
        stillTime=focusTime=0;
        workshop.open=false;
        active=true;
    }
    readonly WeaponWorkshop workshop;
    public bool Editing { get=>workshop.open; internal set=>workshop.open=value; }
    public void Draw(Rect area)
    {
        workshop.Draw(gun,area);
    }
    WeaponMount mount;
    internal void BindWeapon()
    {
        mount = new WeaponMount(player.Actor);
        mount.SetVisible(active && !player.Climbing);
    }
    readonly AimArc arc = new AimArc();
    internal bool MouseLook => arc.Visible;
    internal bool OffscreenAhead(Vector3 position) => cam != null && cam.OffscreenAhead(position, player.pos);
    internal void DrawAim() => arc.Draw(gun);

    internal void StopAiming()
    {
        arc.Hide();
        gun.CancelTrigger();
        player.life.braced=false;
        hud.HideAim();
        focusTime=0;
        player.Aim(Vector3.zero);
    }

    public void Dispose()
    {
        arc.Dispose();
        player.life.Damaged-=gun.Wounded;
        if (player.Actor) player.Actor.Posed -= DrawMounted;
        proj.Dispose();
    }

    void DrawMounted()
    {
        mount.SetVisible(active && !player.Climbing);
        if (!active || player.Climbing || !mount.Ready) return;
        proj.DrawAttachments(mount,gun);
    }
    public void Clear() => proj.Clear();
    public string Label => "F кисть / оружие · G мастерская" + (active ?
        $" · ТОЗ-БМ {gun.Next + 1}/{gun.programs.Length} · ПКМ прицел · Shift бег · 2×Shift рывок · L зарядить" +
        (gun.Remaining > 0 ? $" · зарядка {gun.Remaining:F1}" : "") : "");

    public Shooter(VoxelWorld world, MaterialRegistry registry, FreeParticles particles,
                   PlayerController p, CameraController c, CellOperations ops, MaterialLibrary library)
    {
        w = world; reg = registry; fp = particles; player = p; cam = c;
        BindWeapon();
        if (player.Actor) player.Actor.Posed += DrawMounted;
        this.library=library;
        gun = new Shotgun(library, reg);
        workshop = new WeaponWorkshop(library, reg);
        proj = new Projectiles(w, reg, fp, ops, library) { owner=gun, blocked=hud.Blocked, hitActor=arc.Hit };
    }

    internal bool Emit(Vector3 cell,byte material,Vector3 velocity) => fp.TryAddTrail(cell,material,velocity);

    internal void Ram(Vector3 at,float strength)
    {
        var p=Vector3Int.FloorToInt(at);
        if(w.In(p.x,p.y,p.z)) fp.Explode(p.x,p.y,p.z,4,Mathf.Min(65,strength),.35f,Vector3.zero);
    }

    internal static GunRound ResidentRound => new GunRound { body=GunCard.Stone, speed=132,
        gravity=8, damage=.55f, range=145, size=.45f, radius=1.5f, power=24 };

    internal void EnemyShot(int id,Vector3 start,Vector3 barrel,Vector3 direction,Vector3 target)
    {
        var round=ResidentRound;
        w.sound?.Shot((start+barrel)*w.sound.Scale,round,false);
        proj.MuzzleFlash(start+barrel,direction,round);
        proj.Spawn(start,direction*round.speed,target,round,barrel,id);
    }

    public void Update(float dt, float vs, bool overUI,int viewLimit,bool observing=false)
    {
        try { InputAndFire(dt,vs,overUI,viewLimit,observing); }
        finally
        {
            mount.SyncReload(gun.ReloadProgress);
            player.PrepareRig(dt,vs);
        }
    }

    void InputAndFire(float dt, float vs, bool overUI,int viewLimit,bool observing)
    {
        // Снаряды живут независимо от режима стрельбы
        float reloadBefore=gun.Remaining;
        gun.Tick(dt,ReloadRate);
        hud.Tick(dt);
        arc.Tick(dt);
        float insert=gun.ReloadDuration*(1-Shotgun.InsertAt);
        if(reloadBefore>insert && gun.Remaining<=insert)
            w.sound?.Play("Cartridge",SoundBus.Weapon,player.pos,.64f,12,local:true);
        if(reloadBefore>0 && gun.Remaining<=0) w.sound?.Reload(player.pos,true,true);
        if (dt > 0 && !player.life.Dead && gun.Shield) fp.ReflectIncoming((player.pos + Vector3.up * player.height * .5f) / vs, player.height * .65f / vs);
        proj.ownerPosition=(player.pos+Vector3.up*player.height*.7f)/vs;
        if (dt > 0) proj.Step(dt);
        proj.Render(vs);
        if(observing) { StopAiming(); return; }

        bool toggle = false, fire = false, reload = false;
        bool precise = cam.Aiming;
        bool typing = !Editing && GUIUtility.keyboardControl != 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) { StopAiming(); return; }
        if (!typing) toggle = kb.fKey.wasPressedThisFrame;
        fire = ms.leftButton.wasPressedThisFrame;
        reload = !typing && kb.lKey.wasPressedThisFrame;
#else
        if (!typing) toggle = Input.GetKeyDown(KeyCode.F);
        fire = Input.GetMouseButtonDown(0);
        reload = !typing && Input.GetKeyDown(KeyCode.L);
#endif

        if(fp.combat?.population?.Run==true)
        {
            toggle=false;
            stillTime=(player.pos-previousPosition).sqrMagnitude>.000001f ? 0 : stillTime+dt;
            previousPosition=player.pos;
            gun.moving=stillTime<.3f;
            focusTime=precise ? focusTime+dt : 0;
            if(focusTime<gun.FocusTime) precise=false;
            if(fp.combat.population.Ended) { workshop.open=false; StopAiming(); return; }
        }
        if (toggle && !Editing) active = !active;
        mount.SetVisible(active && !player.Climbing);
        if (player.life.Dead || player.Climbing || dt <= 0 || !active || overUI || Editing || typing || !Application.isFocused)
        {
            StopAiming();
            return;
        }

        Vector3 muzzle = (player.pos + Vector3.up * (player.height * .7f)) / vs;
        Vector2 point = cam.cam.WorldToScreenPoint(muzzle * vs);
        Vector3 target = muzzle + CameraController.Heading(cam.yaw);
        if (precise)
        {
            point = cam.AimPoint;
            target = PreciseTarget(cam.cam.ScreenPointToRay(point), muzzle, vs, viewLimit);
        }
        if (precise && gun.mark.HasValue && gun.Next==1 && !reload)
        {
            target=gun.mark.Value;
            point=cam.cam.WorldToScreenPoint(target*vs);
            var c=Vector3Int.FloorToInt(target);
            onHull=fp.hull!=0 && w.In(c.x,c.y,c.z) && w.g[w.Idx(c.x,c.y,c.z)]==fp.hull;
        }
        Vector3 to = target - muzzle;
        player.life.braced=precise && gun.brace;
        arc.narrow=gun.precision && !gun.moving;
        arc.Show(point, precise);
        if(fp.combat?.population?.Run==true)
        {
            float radius=Vector2.Distance(cam.cam.WorldToScreenPoint(target*vs),
                cam.cam.WorldToScreenPoint((target+cam.cam.transform.right*4)*vs));
            hud.Aim(point,precise,precise && onHull,to.magnitude,radius);
        }
        player.Aim(to);
        if (reload && gun.Remaining <= 0)
        {
            gun.Reload();
            w.sound?.Reload(player.pos,true,false);
        }
        if (to.sqrMagnitude < .25f) { gun.CancelTrigger(); return; }
        if (!mount.Ready) proj.DrawGun(muzzle, Quaternion.LookRotation(to), vs, gun);
        if (gun.Trigger(fire,ReloadRate)) Fire(muzzle,target,vs,precise);
        else if (fire && !gun.TriggerQueued && gun.Remaining > 0)
            w.sound?.Play("Latch",SoundBus.Weapon,player.pos,.33f,8,local:true);
    }

    internal Vector3 PreciseTarget(Ray ray, Vector3 muzzle, float vs, int viewLimit)
    {
        // Точка прицеливания: первая клетка вещества под дугой, иначе точка на луче вдаль
        Vector3 target;
        int hx, hy, hz;
        bool hitWorld=Raycast(ray, vs, viewLimit, out hx, out hy, out hz);
        if (hitWorld)
            target = new Vector3(hx + 0.5f, hy + 0.5f, hz + 0.5f);
        else
            target = ray.origin / vs + ray.direction.normalized * 150f;

        if (fp.combat != null && fp.combat.Aim(ray,out var enemyPoint) && enemyPoint.y<viewLimit &&
            (enemyPoint*vs-ray.origin).sqrMagnitude <= (target*vs-ray.origin).sqrMagnitude)
        {
            target = fp.combat.aimCenter;
            hitWorld=false;
        }
        onHull=hitWorld && fp.hull!=0 && w.In(hx,hy,hz) && w.g[w.Idx(hx,hy,hz)]==fp.hull;
        if(onHull) target.y=muzzle.y;
        return target;
    }

    internal void Fire(Vector3 muzzle,Vector3 target,float vs,bool precise = false)
    {
        bool marked=precise && gun.mark.HasValue && gun.Next==1;
        if (!gun.Fire(out var shot)) return;
        proj.ActivateRemote();
        w.sound?.Shot(muzzle*vs,shot.round,true,shot.muzzles,shot.copies);
        Vector3 dir = (target - muzzle).normalized;
        Quaternion aim = Quaternion.LookRotation(dir);
        if (mount.Ready)
        {
            player.Actor.PoseForShot(dir);
            mount.Hinge(0);
        }
        // Приклад отклоняет весь веер, сохраняя интервалы между копиями.
        float deviation=precise ? .2f : shot.round.spread;
        Vector2 fanSpread = shot.copies > 1 ? Random.insideUnitCircle * deviation : Vector2.zero;
        for (int i = 0; i < shot.Count; i++)
        {
            var r=shot.Branch(i);
            if(marked) r.guided=true;
            int muzzleIndex = shot.Muzzle(i);
            float offset = (muzzleIndex - (gun.Muzzles - 1) * .5f) * .65f;
            Vector3 start = muzzle + aim * new Vector3(offset, 0, 0);
            Vector3 end = mount.Ready ? mount.Muzzle(muzzleIndex) / vs : start + dir * 5;
            if (mount.Ready) start = end - mount.Left.forward * (4 * mount.Scale / vs);
            // Первые снаряды обходят все стволы, затем идут копии от делителей.
            if (i < shot.muzzles) proj.MuzzleFlash(end,end-start,r,muzzleIndex);
            Vector2 spread=shot.copies>1 ? fanSpread : Random.insideUnitCircle*deviation;
            Launch(proj,shot,i,r,start,end,target,dir,precise,spread);
        }
        fp.combat?.population?.Noise(player.pos,48);
        player.ShowShot(dir);
        if (gun.Remaining > 0)
        {
            w.sound?.Reload(player.pos,true,false);
        }
    }

    internal static void Launch(Projectiles proj,Shotgun.Shot shot,int i,GunRound r,Vector3 start,
        Vector3 end,Vector3 target,Vector3 dir,bool precise,Vector2 spread)
    {
        Quaternion aim=Quaternion.LookRotation(dir);
        // Прямой выстрел идёт параллельно прицелу из каждого дула.
        Vector3 aimPoint = precise ? target : end + dir * r.range;
        Vector3 path = aimPoint - end;
        Quaternion launch = precise && Vector3.Dot(path,dir) > 0 ? Quaternion.LookRotation(path) : aim;
        var split = shot.SplitOffset(i);
        Vector3 lateral = launch * new Vector3(split.x, split.y, 0);
        aimPoint += lateral * path.magnitude;

        if (!precise) spread.x = 0;
        Vector3 localDir = new Vector3(split.x, split.y, 1).normalized;
        Vector3 velocity = launch * Quaternion.Euler(spread.x, spread.y, 0) * localDir * r.speed;
        if (precise) velocity.y += .5f * r.gravity * path.magnitude / r.speed;
        proj.Spawn(start, velocity, aimPoint, r, end - start);
    }

    bool IsSolidCell(int x, int y, int z)
    {
        if (w.PaneAt(w.Idx(x,y,z)) || BodyManager.IsBodyCell(x, y, z)) return true;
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
