using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public partial class Shooter
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;
    readonly PlayerController player;
    readonly CameraController cam;
    readonly Projectiles proj;
    internal Projectiles Shots => proj;
    internal Transform PickupTarget => mount?.Handle;
    internal void RenderEffects(VoxelRenderer renderer,float dt) =>
        proj.RenderEffects(renderer,dt,active && !player.Climbing && !player.life.Dead ? mount : null);

    public bool active;
    Shotgun gun;
    internal Shotgun RunGun => gun;
    readonly MaterialLibrary library;
    readonly GunHud hud=new();
    float stillTime,focusTime;
    Vector3 previousPosition;
    bool onHull;
    internal bool CanBreach => gun.nodes!=null ? gun.nodes.barrels.Exists(b=>b.program!=null && fp.HullDamage(b.program.ContactPower)>0) :
        fp.HullDamage(gun.ContactPreview(0).energy)>0 ||
        fp.HullDamage(gun.ContactPreview(1).energy)>0;
    internal bool BreachReady(RunParts parts)=>parts.BreachReady(fp);
    readonly XenoHud projection=new();
    readonly XenoProjector projector=new();

    void ReadHud(ref XenoHud.Readout data)
    {
        if(gun.nodes!=null)
        {
            data.program=true;
            data.rate=ReloadRate;
            if(onHull && gun.nodes.Next>=0)
            {
                float power=gun.nodes.barrels[gun.nodes.Next].program.ContactPower;
                data.blocked=fp.HullDamage(power)==0;
                data.hull=$"ПОРОГ   {power:0.#} / {fp.HullThreshold:0.#}";
            }
            return;
        }
        data.risk=hud.Risk;
        data.hull=hud.HullStatus(gun,fp,out data.blocked);
        data.rate=ReloadRate;
        if(data.open>0) data.status=hud.Status(gun,library);
    }

    internal Material ProjectHud(RenderOptions options,XenoHud.Readout data,float vs)
    {
        if(!active || player.Climbing || player.life.Dead) return null;
        Vector3 tip=fallbackTip,axis=fallbackAxis;
        if(mount.Ready)
        {
            tip=(mount.Muzzle(0)+mount.Muzzle(1))*.5f;
            axis=(mount.Left.forward+mount.Right.forward).normalized;
        }
        if(axis.sqrMagnitude<.5f) return null;
        ReadHud(ref data);
        var beam=new XenoProjector.Beam(tip,axis,player.Visual.right,options);
        return projector.Prepare(beam,w,reg,vs,options,projection,player.life,gun,data);
    }

    internal void DrawRunHud(Camera camera,RenderOptions options,XenoHud.Readout data)
    {
        ReadHud(ref data);
        projection.DrawTab(camera,options,player.life,gun,data,cam?.FirstPerson==true ? default : projector.pose);
    }
    float ReloadRate => gun.coldGrip && player.life.surface[reg.surfaces.fire]>0 ? 1 : player.life.surface.Reload;
    internal void ResetRun(bool remaster=false)
    {
        player.life.Damaged-=gun.Wounded;
        gun=new Shotgun(library,reg){handControl=true};
        proj.Clear();
        if(remaster)
        {
            gun.nodes=new NodeWeapon(library,reg);
            gun.nodes.launch=LaunchNodeVolley;
            gun.nodes.discharged=NodeDischarged;
            gun.nodes.currentAim=()=>(
                mount.Ready?(mount.Muzzle(0)+mount.Muzzle(1))*(.5f/nodeUnit):aimOrigin+(aimTarget-aimOrigin).normalized*5,aimTarget);
        }
        player.life.Damaged+=gun.Wounded;
        proj.owner=gun;
        hud.Clear();
        stillTime=focusTime=0;
        Editing=false;
        active=true;
    }
    Vector3 nodeTarget;
    float nodeUnit;
    void LaunchNodeVolley(BarrelProgram plan)
    {
        var muzzle=(player.pos+Vector3.up*(player.height*.7f))/nodeUnit;
        var axis=(nodeTarget-muzzle).normalized;
        if(axis.sqrMagnitude<.5f)return;
        var end=mount.Ready?(mount.Muzzle(0)+mount.Muzzle(1))*(.5f/nodeUnit):muzzle+axis*5;
        if(Vector3.Dot(nodeTarget-end,axis)<=0)nodeTarget=end+axis*110;
        proj.LaunchGraph(gun.nodes,plan,end,nodeTarget);
    }
    void NodeDischarged(Vector3 end,Vector3 axis,GunRound round,int count)
    {
        w.sound?.Shot(end*nodeUnit,round,true,1,count);
        fp.combat?.population?.Noise(player.pos,48,threat:VillagePopulation.Threat.Shot);
        Kick(axis,ShotAppearance.Pressure(round,count));
    }
    void Kick(Vector3 axis,float force)
    {
        float kick=force*(gun.damper?.54f:1);
        player.ShowShot(axis,kick);
        cam?.Recoil(axis,kick);
        arc.Discharge(kick);
    }
    readonly WeaponWorkshop workshop;
    internal BlockModel MountedWeapon=>mount?.Model;
    internal bool RangeRequested=>workshop.RangeRequested;
    internal void OpenRange(DebrisRange range)
    {
        workshop.RangeRequested=false;
        range.OpenWeapon(gun,workshop.Selected);
    }
    public bool Editing { get=>workshop.open; internal set=>workshop.SetOpen(value,MountedWeapon); }
    public void Draw(Rect area)
    {
        workshop.Draw(gun,area);
    }
    WeaponMount mount;
    internal void BindWeapon()
    {
        fallbackAxis=Vector3.zero;
        mount = new WeaponMount(player.Actor);
        fallbackTuck=0;
        blockedTrigger=false;
        arc.obstructed=false;
        mount.SetVisible(active && !player.Climbing);
    }
    readonly AimArc arc = new AimArc();
    internal bool MouseLook => arc.Visible;
    internal bool OffscreenAhead(Vector3 position) => cam != null && cam.OffscreenAhead(position, player.pos);
    Vector3 aimOrigin, aimTarget;
    AimSurface aimSurface;
    float aimUnit;
    bool aimFocused;

    internal void DrawAim()
    {
        if (!arc.Visible || Event.current.type!=EventType.Repaint) return;
        // К этому моменту поза рук и положение обоих дул уже обновлены.
        bool onPlane=aimSurface.normal!=Vector3.zero;
        var center=onPlane ? aimSurface.point : aimTarget*aimUnit;
        var normal=aimSurface.normal;
        float radius=0;
        var path=aimTarget-aimOrigin;
        // В предельном наклоне глаз ось ствола может не дотянуться до
        // линии взгляда. Вторая отметка показывает только механику прицела.
        if(cam.FirstPerson && mount.Ready && !arc.obstructed &&
            Mathf.Abs(cam.cam.transform.forward.y)>Mathf.Sin(75*Mathf.Deg2Rad))
        {
            var start=(mount.Left.position+mount.Right.position)*.5f;
            var bore=(mount.Left.forward+mount.Right.forward).normalized;
            var p=cam.cam.WorldToScreenPoint(start+bore*Vector3.Distance(start,center));
            if(p.z>cam.cam.nearClipPlane && ((Vector2)p-cam.AimPoint).sqrMagnitude>100)
            {
                var previous=GUI.color;
                GUI.color=XenoHud.Amber;
                GUI.DrawTexture(new Rect(p.x-5,Screen.height-p.y-1,10,2),Texture2D.whiteTexture);
                GUI.color=previous;
            }
        }
        if(gun.nodes!=null)
        {
            int next=gun.nodes.Next;
            if(next>=0 && !arc.obstructed)
                radius=path.magnitude*aimUnit*Mathf.Tan(gun.nodes.barrels[next].program.spread*Mathf.Deg2Rad);
            arc.Draw(cam.cam,center,onPlane?normal:path.normalized,radius,false,next<0?0:Shotgun.Both);
            return;
        }
        if(path.sqrMagnitude>=.25f && !arc.obstructed)
        {
            var rotation=Quaternion.LookRotation(path);
            int count=gun.Manual ? 2 : gun.volley ? gun.Muzzles : 1;
            for(int i=0;i<count;i++)
            {
                if(gun.Manual && gun.Loaded!=0 && !gun.HasRound(i))continue;
                int index=gun.Manual ? i : gun.Next;
                int barrel=gun.volley ? i : index%gun.Muzzles;
                Barrel(barrel,aimOrigin,rotation,aimUnit,out _,out var end);
                if(Vector3.Dot(aimTarget-end,path)<=0)continue;
                // Один внешний контур для всех заряженных стволов.
                Vector3 axis=center-end*aimUnit;
                float r=axis.magnitude*gun.AimSlope(index,aimFocused,barrel);
                if(r<=radius)continue;
                radius=r;
                if(!onPlane)normal=axis.normalized;
            }
        }
        arc.Draw(cam.cam,center,normal,radius,hud.Risk,gun.Manual ? gun.Loaded : Shotgun.Both);
    }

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
        Editing=false;
        arc.Dispose();
        projection.Dispose();
        projector.Dispose();
        if(fp.combat?.effects==proj) fp.combat.effects=null;
        player.injury=null;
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
    public string Label => gun.nodes!=null?"G мастерская · ЛКМ огонь · R зарядить · Q точка":
        "E кисть / оружие · G мастерская" + (active ?
        (gun.Manual ? " · ЛКМ левый / ПКМ правый" : $" · ТОЗ-БМ {gun.Next + 1}/{gun.programs.Length} · ЛКМ огонь") +
        " · Q точка · Shift бег" + (gun.Manual ? " · R один · R R оба" : " · R зарядить") +
        (gun.Remaining > 0 ? $" · зарядка {gun.TimeToClose:F1}" : "") : "");

    public Shooter(VoxelWorld world, MaterialRegistry registry, FreeParticles particles,
                   PlayerController p, CameraController c, CellOperations ops, MaterialLibrary library)
    {
        w = world; reg = registry; fp = particles; player = p; cam = c;
        BindWeapon();
        if (player.Actor) player.Actor.Posed += DrawMounted;
        this.library=library;
        gun = new Shotgun(library, reg){handControl=true};
        foreach(var cards in gun.programs) cards[1]=GunCard.Buckshot;
        workshop = new WeaponWorkshop(library, reg);
        proj = new Projectiles(w, reg, fp, ops, library) { owner=gun, blocked=hud.Blocked, hitActor=arc.Hit };
        if(fp.combat!=null) fp.combat.effects=proj;
        if(fp.combat!=null) player.injury=fp.combat.PlayerWound;
    }

    internal bool Emit(Vector3 cell,byte material,Vector3 velocity,bool special=false)=>
        proj.EmitSubstance(cell,material,velocity,special);

    internal void Ram(Vector3 at,float strength)
    {
        var p=Vector3Int.FloorToInt(at);
        if(w.In(p.x,p.y,p.z)) fp.Explode(p.x,p.y,p.z,4,Mathf.Min(65,strength),.35f,Vector3.zero);
    }

    internal static GunRound ResidentRound => new GunRound { body=GunCard.Stone, speed=132,
        gravity=8, damage=1, range=145, size=.45f, radius=1.5f, power=24 };

    internal void EnemyShot(int id,Vector3 start,Vector3 barrel,Vector3 direction,Vector3 target)
    {
        var round=ResidentRound;
        w.sound?.Shot((start+barrel)*w.sound.Scale,round,false);
        proj.ResidentShot(id,start,barrel,direction,target);
    }

    public void Update(float dt, float vs, bool overUI,int viewLimit,bool observing=false)
    {
        proj.fromEyes=cam?.FirstPerson==true;
        blockedTrigger=false;
        try { InputAndFire(dt,vs,overUI,viewLimit,observing); }
        finally
        {
            if(!player.life.Dead)mount.SyncReload(gun.ReloadProgress,gun.InsertWeight,gun.InsertSide);
            player.PrepareRig(dt,vs);
            if (dt>0 && active && !player.Climbing && !player.life.Dead && mount.Ready)
                ResolveMounted(dt,vs);
        }
    }

    void InputAndFire(float dt, float vs, bool overUI,int viewLimit,bool observing)
    {
        // Снаряды живут независимо от режима стрельбы
        float reloadBefore=gun.Remaining;
        int loaded=gun.Loaded;
        int spent=gun.Spent;
        gun.Tick(dt,ReloadRate);
        if(!player.life.Dead && gun.nodes!=null)
        {
            bool loading=gun.nodes.Reloading;
            gun.nodes.Step(dt,ReloadRate);
            if(loading && !gun.nodes.Reloading)w.sound?.Reload(player.pos,true,true);
        }
        hud.Tick(dt);
        arc.Tick(dt);
        if(gun.Manual && spent!=gun.Spent && mount.Ready)
        {
            mount.Hinge(32);
            for(int side=0;side<2;side++) if((spent&(1<<side))!=0)
                proj.Eject(mount,side,vs);
        }
        float insert=gun.ReloadDuration*(1-Shotgun.InsertAt);
        if(gun.Manual ? loaded!=gun.Loaded : reloadBefore>insert && gun.Remaining<=insert)
            w.sound?.Play("Cartridge",SoundBus.Weapon,player.pos,.64f,12,local:true);
        if(reloadBefore>0 && gun.Remaining<=0) w.sound?.Reload(player.pos,true,true);
        if (dt > 0 && !player.life.Dead && gun.Shield) fp.ReflectIncoming((player.pos + Vector3.up * player.height * .5f) / vs, player.height * .65f / vs);
        proj.ownerPosition=(player.pos+Vector3.up*player.height*.7f)/vs;
        if (dt > 0) proj.Step(dt);
        proj.Render(vs);
        if(observing) { StopAiming(); return; }

        bool toggle = false, fire = false, right = false, reload = false, chord=false;
        bool precise = cam.Aiming;
        bool typing = !Editing && GUIUtility.keyboardControl != 0;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) { StopAiming(); return; }
        if (!typing) toggle = kb.eKey.wasPressedThisFrame;
        fire = ms.leftButton.wasPressedThisFrame;
        right = ms.rightButton.wasPressedThisFrame;
        chord = ms.leftButton.isPressed && ms.rightButton.isPressed;
        reload = !typing && kb.rKey.wasPressedThisFrame;
#else
        if (!typing) toggle = Input.GetKeyDown(KeyCode.E);
        fire = Input.GetMouseButtonDown(0);
        right = Input.GetMouseButtonDown(1);
        chord = Input.GetMouseButton(0) && Input.GetMouseButton(1);
        reload = !typing && Input.GetKeyDown(KeyCode.R);
#endif

        if(fp.combat?.population?.Run==true)
        {
            toggle=false;
            stillTime=(player.pos-previousPosition).sqrMagnitude>.000001f ? 0 : stillTime+dt;
            previousPosition=player.pos;
            gun.moving=stillTime<.3f;
            focusTime=precise ? focusTime+dt : 0;
            if(fp.combat.population.Ended) { Editing=false; StopAiming(); return; }
        }
        if (player.life.Dead) { StopAiming(); return; }
        if (toggle && !Editing) active = !active;
        mount.SetVisible(active && !player.Climbing);
        if (player.Climbing || dt <= 0 || !active || overUI || Editing || typing || !Application.isFocused)
        {
            StopAiming();
            return;
        }

        Vector3 muzzle = (player.pos + Vector3.up * (player.height * .7f)) / vs;
        Vector2 point = cam.AimPoint;
        Vector3 target = AimTarget(cam.cam.ScreenPointToRay(point),muzzle,vs,viewLimit,precise || cam.FirstPerson,
            out bool trackElevation,out aimSurface);
        if (precise && gun.mark.HasValue && !reload)
        {
            target=gun.mark.Value;
            trackElevation=true;
            point=cam.cam.WorldToScreenPoint(target*vs);
            var c=Vector3Int.FloorToInt(target);
            aimSurface=c.y<viewLimit && w.In(c.x,c.y,c.z) && IsSolidCell(c.x,c.y,c.z)
                ? SurfaceAt(cam.cam.ScreenPointToRay(point),c,vs,viewLimit) : default;
            onHull=fp.hull!=0 && w.In(c.x,c.y,c.z) && w.g[w.Idx(c.x,c.y,c.z)]==fp.hull;
        }
        Vector3 to = target - muzzle;
        player.life.braced=precise && gun.brace;
        bool focused=precise && focusTime>=gun.FocusTime;
        aimOrigin=muzzle;
        aimTarget=target;
        aimUnit=vs;
        aimFocused=focused;
        arc.Show(point, precise);
        if(fp.combat?.population?.Run==true && gun.nodes==null)hud.Aim(gun,onHull,to.magnitude);
        player.Aim(to,target*vs,trackElevation);
        if(gun.nodes!=null)
        {
            if(reload && gun.nodes.Reload())w.sound?.Reload(player.pos,true,false);
            if(to.sqrMagnitude<.25f)return;
            if(!mount.Ready)DrawFallback(muzzle,Quaternion.LookRotation(to),dt,vs);
            if(fire && !gun.nodes.Busy)Fire(muzzle,target,vs,focused);
            return;
        }
        if (reload && (gun.Manual ? gun.LoadChamber() : gun.Remaining<=0))
        {
            if(!gun.Manual) gun.Reload();
            w.sound?.Reload(player.pos,true,false);
        }
        if (to.sqrMagnitude < .25f) { gun.CancelTrigger(); return; }
        if (!mount.Ready) DrawFallback(muzzle, Quaternion.LookRotation(to),dt,vs);
        if(gun.Manual)
        {
            int pressed=(fire?Shotgun.Left:0)|(right?Shotgun.Right:0);
            int mask=gun.Triggers(pressed,ReloadRate,chord);
            if(mask!=0) Fire(muzzle,target,vs,focused,mask);
            else if(pressed!=0 && (pressed&gun.Loaded)==0)
                w.sound?.Play("Latch",SoundBus.Weapon,player.pos,.33f,8,local:true);
        }
        else if (gun.Trigger(fire,ReloadRate)) Fire(muzzle,target,vs,focused);
        else if (fire && !gun.TriggerQueued && gun.Remaining > 0)
            w.sound?.Play("Latch",SoundBus.Weapon,player.pos,.33f,8,local:true);
    }

    internal Vector3 AimTarget(Ray ray,Vector3 muzzle,float vs,int viewLimit,bool exact) =>
        AimTarget(ray,muzzle,vs,viewLimit,exact,out _);

    internal Vector3 AimTarget(Ray ray,Vector3 muzzle,float vs,int viewLimit,bool exact,out bool trackElevation) =>
        AimTarget(ray,muzzle,vs,viewLimit,exact,out trackElevation,out _);

    internal Vector3 AimTarget(Ray ray,Vector3 muzzle,float vs,int viewLimit,bool exact,
        out bool trackElevation,out AimSurface face)
    {
        face=default;
        trackElevation=true;
        // На ровной земле не зарываем заряд под ноги.
        bool hitWorld=Raycast(ray,vs,viewLimit,out var surface);
        onHull=false;
        float nearest=hitWorld ? (surface*vs-ray.origin).sqrMagnitude : float.PositiveInfinity;
        var combat=fp.combat;
        bool hitActor=false;
        Vector3 enemyPoint=default;
        if (combat != null && combat.Aim(ray,out enemyPoint,out var enemyFace,exact) && enemyPoint.y<viewLimit &&
            (enemyPoint*vs-ray.origin).sqrMagnitude<=nearest)
        {
            hitActor=true;
            nearest=(enemyPoint*vs-ray.origin).sqrMagnitude;
            face=enemyFace;
        }
        float range=proj.FarRangeCells;
        // Спящий житель может быть в краевой полосе окна, перед загруженной стеной.
        if(range>0 && combat.FarAim(ray,out var distant) && distant.y<viewLimit &&
           (distant*vs-ray.origin).sqrMagnitude<nearest)
        {
            face=default;
            return distant;
        }
        if(hitActor)return enemyPoint;
        if(hitWorld)
        {
            var p=Vector3Int.FloorToInt(surface);
            onHull=fp.hull!=0 && w.g[w.Idx(p.x,p.y,p.z)]==fp.hull;
            if(exact || !onHull && surface.y>player.pos.y/vs+1)
            {
                face=SurfaceAt(ray,p,vs,viewLimit);
                return surface;
            }
        }
        if(range>0 && cam?.FirstPerson==true)return ray.origin/vs+ray.direction*range;
        if(ray.direction.y<-.001f)
        {
            float distance=(muzzle.y*vs-ray.origin.y)/ray.direction.y;
            if(distance>0)
            {
                // Условная точка на высоте ствола нужна для выстрела по ровной земле.
                // Без настоящей цели фонарь сохраняет походный наклон.
                trackElevation=false;
                return ray.GetPoint(distance)/vs;
            }
        }
        return ray.origin/vs+ray.direction*150;
    }

    internal void Fire(Vector3 muzzle,Vector3 target,float vs,bool focused=false,int triggers=0)
    {
        Vector3 dir = (target - muzzle).normalized;
        arc.obstructed=!CanShoot(muzzle,dir,vs);
        if (arc.obstructed)
        {
            blockedTrigger=true;
            gun.CancelTrigger();
            return;
        }
        if(gun.nodes!=null)
        {
            if(gun.nodes.Busy || triggers==Shotgun.Right)return;
            nodeTarget=target;nodeUnit=vs;
            if(gun.nodes.Pull())fp.combat?.PrepareDistantShot(target);
            else w.sound?.Play("Latch",SoundBus.Weapon,player.pos,.33f,8,local:true);
            return;
        }
        bool marked=gun.mark.HasValue && (cam==null || cam.Aiming);
        Shotgun.Shot shot,other=null;
        if(triggers==0) { if(!gun.Fire(out shot)) return; }
        else if(!gun.FireBarrels(triggers,out shot,out other)) return;
        if(shot==null) { shot=other;other=null; }
        fp.combat?.PrepareDistantShot(target);
        proj.ActivateRemote();
        w.sound?.Shot(muzzle*vs,shot.round,true,shot.muzzles+(other?.muzzles??0),shot.copies);
        Quaternion aim = Quaternion.LookRotation(dir);
        // A touching muzzle can already hit tissue while the pellets spawn.
        var combat=fp.combat;
        combat?.BeginShots();
        try
        {
            Send(shot);
            if(other!=null) Send(other);
        }
        finally { combat?.FinishShots(); }
        fp.combat?.population?.Noise(player.pos,48,threat:VillagePopulation.Threat.Shot);
        float pressure=ShotAppearance.Pressure(shot.round,shot.copies);
        if(other!=null)pressure=(pressure+ShotAppearance.Pressure(other.round,other.copies))*.5f;
        Kick(dir,Mathf.Min(1.8f,pressure*(other!=null || shot.muzzles>1 ? 1.55f : 1)));
        if (gun.Remaining > 0) w.sound?.Reload(player.pos,true,false);

        void Send(Shotgun.Shot shot)
        {
            float deviation=Shotgun.Deviation(shot.round,focused);
            Vector2 fanSpread = shot.copies > 1 ? Random.insideUnitCircle * deviation : Vector2.zero;
            for (int i = 0; i < shot.Count; i++)
            {
                var r=shot.Branch(i);
                if(marked) r.guided=true;
                int muzzleIndex = shot.Muzzle(i);
                Barrel(muzzleIndex,muzzle,aim,vs,out var start,out var end);
                // Первые снаряды обходят все стволы, затем идут копии от делителей.
                if (i < shot.muzzles) proj.MuzzleFlash(end,end-start,r,muzzleIndex,copies:shot.copies);
                Vector2 spread=shot.copies>1 ? fanSpread : Random.insideUnitCircle*deviation;
                Launch(proj,shot,i,r,start,end,target,dir,true,spread);
            }
        }
    }

    void Barrel(int index,Vector3 origin,Quaternion aim,float vs,out Vector3 start,out Vector3 end)
    {
        if(mount.Ready)
        {
            start=mount.Breech(index)/vs;
            end=mount.Muzzle(index)/vs;
            return;
        }
        float offset=(index-(gun.Muzzles-1)*.5f)*.65f;
        start=origin+aim*new Vector3(offset,0,0);
        end=start+aim*Vector3.forward*5;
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
        if(i==0)shot.wave=new ImpactWaves.Group();
        proj.SpawnVolley(start,velocity,aimPoint,r,end-start,0,shot.wave);
    }

    AimSurface SurfaceAt(Ray ray,Vector3Int cell,float vs,int viewLimit)
    {
        // За шаг Raycast (< 1 клетки) луч пересекает до трёх граней.
        // На стыке возвращаемся через внутренние грани к видимой поверхности.
        for(int step=0; ;step++)
        {
            int i=w.Idx(cell.x,cell.y,cell.z);
            if(w.panes?.At(i) is WindowPanes.Pane pane)
            {
                var b=pane.VisibleBounds(viewLimit);
                return AimSurface.Box(ray,new Bounds(b.center*vs,b.size*vs));
            }
            if(BodyManager.AimFace(w,i,ray,out var face))return face;
            var center=((Vector3)cell+Vector3.one*.5f)*vs;
            face=AimSurface.Box(ray,new Bounds(center,Vector3.one*vs));
            if(step==2 || face.normal==Vector3.zero)return face;
            cell+=Vector3Int.RoundToInt(face.normal);
            if(cell.y>=viewLimit || !w.In(cell.x,cell.y,cell.z) || !IsSolidCell(cell.x,cell.y,cell.z))
                return face;
        }
    }

    bool IsSolidCell(int x, int y, int z)
    {
        if (w.PaneAt(w.Idx(x,y,z)) || BodyManager.IsBodyCell(w,x,y,z)) return true;
        byte id = w.g[w.Idx(x, y, z)];
        if (id == 0 || id >= reg.n) return false;
        MatKind k = reg.kind[id];
        return k == MatKind.Solid || k == MatKind.Powder || k == MatKind.Liquid;
    }

    // Шаг по лучу камеры в клетках; первая клетка вещества
    bool Raycast(Ray ray, float vs, int viewLimit, out Vector3 surface)
    {
        surface=default;
        Vector3 o = ray.origin / vs;
        Vector3 d = ray.direction.normalized;
        const float step = 0.25f;
        const float maxDist = 1200f;
        float enter=d.y<-.001f ? Mathf.Max(0,(Mathf.Min(viewLimit,w.sy)-o.y)/d.y) : 0;
        for (float t = enter; t < maxDist; t += step)
        {
            Vector3 p = o + d * t;
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            // Дальняя часть луча обрабатывается отдельно. Луч, вышедший за
            // плоскость окна по ходу движения, в ближний мир уже не вернётся.
            if (y<0 && d.y<=0 || y>=viewLimit && d.y>=0 ||
                x<w.MinX && d.x<=0 || x>=w.MaxX && d.x>=0 ||
                z<w.MinZ && d.z<=0 || z>=w.MaxZ && d.z>=0) break;
            if (y>=viewLimit || !w.In(x,y,z) || !w.chunkLoaded[w.ChunkOf(w.Idx(x,y,z))]) continue;
            if (IsSolidCell(x, y, z)) { surface=p; return true; }
        }
        return false;
    }
}

// Контакт в метрах для проекции прицела. Баллистика по-прежнему получает
// точку внутри выбранной клетки или тела, а контур лежит на видимой грани.
internal readonly struct AimSurface
{
    internal readonly Vector3 point,normal;
    AimSurface(Vector3 point,Vector3 normal) { this.point=point;this.normal=normal; }

    internal static AimSurface Box(Ray ray,Bounds box,Transform frame=null)
    {
        if(frame)
        {
            var inv=frame.worldToLocalMatrix;
            ray=new Ray(inv.MultiplyPoint3x4(ray.origin),inv.MultiplyVector(ray.direction));
        }
        // Последняя из трёх плоскостей входа определяет грань. Ось вдоль
        // шва между вокселями не должна разворачивать прицел на 90 градусов.
        var o=ray.origin;
        var d=ray.direction;
        var min=box.min;
        var max=box.max;
        float enter=float.NegativeInfinity,exit=float.PositiveInfinity;
        int axis=0;
        for(int a=0;a<3;a++)
        {
            if(Mathf.Abs(d[a])<1e-7f)
            {
                if(o[a]<min[a] || o[a]>max[a])return default;
                continue;
            }
            float t0=(min[a]-o[a])/d[a],t1=(max[a]-o[a])/d[a];
            if(t1<t0)(t0,t1)=(t1,t0);
            if(t0>enter){enter=t0;axis=a;}
            exit=Mathf.Min(exit,t1);
        }
        if(enter<0 || enter>exit)return default;
        var p=ray.GetPoint(enter);
        var n=Vector3.zero;
        n[axis]=-Mathf.Sign(d[axis]);
        return frame ? new AimSurface(frame.TransformPoint(p),frame.TransformDirection(n)) : new AimSurface(p,n);
    }
}
