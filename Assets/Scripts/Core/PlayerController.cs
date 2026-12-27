using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// WASD — ходьба, Shift — бег, двойной Shift — рывок, пробел — прыжок, перелезание и всплытие, левый Ctrl — пинок.
public partial class PlayerController
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly GameObject body;
    readonly bool faceCameraHeading;
    internal Transform Visual => body.transform;
    readonly BlockModelActor actor;
    BlockModel residentModel;
    public BlockModelActor Actor => actor;
    bool shooting;
    Vector3 travelled;
    float terrainScale, aimPitch;
    bool aiming;

    public readonly ActorLife life;
    public Bounds Bounds => new Bounds(pos + Vector3.up * (.5f*height),new Vector3(radius*2,height,radius*2));
    internal bool Fits(Vector3 point,float vs) => !Blocked(point,vs);
    Material capsuleMaterial;
    public Vector3 pos;
    float vy;
    bool grounded;
    bool inWater;
    const float ShrubPace=.55f, NetPace=.4f;
    float terrainPace=1;

    internal float GroundSpeed(float speed,System.Collections.Generic.List<StatStep> steps=null)
    {
        var v=new StatValue(Stat.Speed,speed,steps);
        if(terrainPace==NetPace) v=v.Times(StatSource.Net,terrainPace,StatCondition.InNet);
        else if(terrainPace==ShrubPace) v=v.Times(StatSource.Shrub,terrainPace,StatCondition.InShrub);
        if(life.surface.Walk!=1) v=v.Times(StatSource.Coating,life.surface.Walk,StatCondition.Coated);
        if(inWater) v=v.Times(StatSource.Water,.5f,StatCondition.Immersed);
        return v.value;
    }
    internal Species species;
    float stride, hurtDelay;
    internal readonly CombatHud feedback;

    void Hurt(DamageType type)
    {
        if (actor) actor.React(life.Last.impulse);
        feedback?.Hit(life.Last.impulse,life.HP,life.LastLoss);
        if(!faceCameraHeading || w.sound==null || hurtDelay>0) return;
        hurtDelay=.46f;
        w.sound.Play(type==DamageType.Electric?"Arc":"Strike",SoundBus.Impact,pos,.57f,9,.68f,local:true);
    }

    // Толчок тела: клетка тела, в которую упёрся персонаж за этот шаг
    bool pushFound;
    int pushX, pushY, pushZ;
    Vector3 pushDir;

    public float height = 1.5f;
    public float radius = 0.3f;
    public float walkSpeed = 5f;
    public float gravity = 25f;
    public float jumpSpeed = 6.7f;

    const float Eps = 0.001f;

    // Стационарная цель полигона не создаёт модель, коллайдер или камеру в сцене.
    internal static PlayerController Stationary(VoxelWorld world,MaterialRegistry registry,Vector3 position)
        =>new PlayerController(world,registry,position);
    PlayerController(VoxelWorld world,MaterialRegistry registry,Vector3 position)
    {
        w=world;
        reg=registry;
        pos=position;
        height=3;
        radius=.625f;
        life=new ActorLife();
    }

    public PlayerController(VoxelWorld world, MaterialRegistry registry, BlockModel source = null,
        float cellSize = .25f, float diameter = 5, VitalSettings vitals = null,bool cameraTarget=false, ActorLife persistentLife=null,bool fitPlayer=true)
    {
        life = persistentLife ?? new ActorLife(vitals);
        faceCameraHeading = cameraTarget;
        if(cameraTarget) feedback = new CombatHud();
        life.Damaged+=Hurt;
        w = world;
        reg = registry;
        if (source && source.blocks.Count != 0)
        {
            height = 12 * cellSize;
            radius = Mathf.Clamp(diameter,4,6) * cellSize * .5f;
            body = new GameObject("Player");
            actor = body.AddComponent<BlockModelActor>();
            actor.model = source;
            actor.substances=life.substances;
            actor.fitPlayer = fitPlayer;
            actor.cameraTarget = cameraTarget;
            actor.controlled = true;
            actor.cellSize = cellSize;
            actor.startClip = source.idleClip;
            actor.Rebuild();
            return;
        }

        body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Player";
        var col = body.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);

        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        var mat = capsuleMaterial = new Material(sh);
        Color c = new Color(0.95f, 0.45f, 0.1f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
        body.GetComponent<Renderer>().sharedMaterial = mat;
    }

    internal void SetResident(VillagePopulation.Resident resident, BlockModel template, float diameter,float vs)
    {
        height=resident.look.HeightCells()*vs;
        radius=ResidentLook.DiameterCells(Mathf.Clamp(diameter,4,6))*.5f*vs;
        if (!actor) return;
        var previous = residentModel;
        residentModel = ResidentModel.Create(resident.look, default, template);
        residentModel.name = resident.fullName;
        actor.model = residentModel;
        actor.fitPlayer = false;
        actor.startClip = residentModel.idleClip;
        actor.Rebuild();
        ResidentModel.Release(previous);
    }

    public void Dispose()
    {
        life.Damaged-=Hurt;
        feedback?.Dispose();
        if (body != null) Object.Destroy(body);
        ResidentModel.Release(residentModel);
        if (capsuleMaterial) Object.Destroy(capsuleMaterial);
    }

    internal bool SolidCell(int x, int y, int z) => SolidCell(x,y,z,out _);

    bool SolidCell(int x,int y,int z,out bool shrub)=>SolidCell(w,reg,x,y,z,out shrub);

    static bool SolidCell(VoxelWorld w,MaterialRegistry reg,int x,int y,int z,out bool shrub,PlayerController moving=null)
    {
        shrub = false;
        if (!w.ContainsXZ(x,z) || y < 0) return true;
        if (y >= w.sy) return false;
        if (BodyManager.IsBodyCell(w,x,y,z,moving)) return true;
        int i = w.Idx(x,y,z);
        if (w.PaneAt(i)) return true;
        byte id = w.g[i];
        if (id == 0 || id >= reg.n) return false;
        shrub = reg.IsShrub(id,w.state[i]);
        return !shrub && reg.Walkable(id);
    }

    bool LiquidAt(Vector3 p, float vs)
    {
        int x = Mathf.FloorToInt(p.x / vs), y = Mathf.FloorToInt(p.y / vs), z = Mathf.FloorToInt(p.z / vs);
        if (!w.In(x, y, z)) return false;
        byte id = w.g[w.Idx(x, y, z)];
        return id != 0 && id < reg.n && reg.kind[id] == MatKind.Liquid;
    }

    bool Blocked(Vector3 p, float vs) => Blocked(p,vs,out _);

    bool Blocked(Vector3 p, float vs, out float pace)=>Blocked(w,reg,p,vs,radius,height,out pace,this);

    internal static bool Blocked(VoxelWorld w,MaterialRegistry reg,Vector3 p,float vs,float radius,float height,out float pace,PlayerController moving=null)
    {
        pace = 1;
        int x0 = Mathf.FloorToInt((p.x - radius + 0.0001f) / vs);
        int x1 = Mathf.FloorToInt((p.x + radius - 0.0001f) / vs);
        int y0 = Mathf.FloorToInt(p.y / vs + Eps);
        int y1 = Mathf.FloorToInt((p.y + height - 0.0001f) / vs);
        int z0 = Mathf.FloorToInt((p.z - radius + 0.0001f) / vs);
        int z1 = Mathf.FloorToInt((p.z + radius - 0.0001f) / vs);
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    if (SolidCell(w,reg,x,y,z,out bool shrub,moving)) return true;
                    if (shrub) pace = ShrubPace;
                }
        var box = new Bounds(p+Vector3.up*(height*.5f),new Vector3(2*radius,height,2*radius));
        if (BodyManager.NetBlocks(w,box,out bool loose)) return true;
        if (loose) pace = NetPace;
        return false;
    }

    // Контакт у центра персонажа, независимо от порядка обхода клеток и стороны петель.
    bool FindBodyCell(Vector3 p, float vs, out int bx, out int by, out int bz)
    {
        bx = by = bz = 0;
        int x0 = Mathf.FloorToInt((p.x - radius + 0.0001f) / vs);
        int x1 = Mathf.FloorToInt((p.x + radius - 0.0001f) / vs);
        int y0 = Mathf.FloorToInt(p.y / vs + Eps);
        int y1 = Mathf.FloorToInt((p.y + height - 0.0001f) / vs);
        int z0 = Mathf.FloorToInt((p.z - radius + 0.0001f) / vs);
        int z1 = Mathf.FloorToInt((p.z + radius - 0.0001f) / vs);
        float best = float.PositiveInfinity;
        Vector3 center = (p + Vector3.up * (height * .5f)) / vs;
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!BodyManager.IsBodyCell(w,x,y,z,this)) continue;
                    float distance = (new Vector3(x + .5f, y + .5f, z + .5f) - center).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    bx = x; by = y; bz = z;
                }
        return best < float.PositiveInfinity;
    }

    internal Vector3Int? houseSpawn;

    public void Respawn(float vs)
    {
        life.Reset();
        BreakStrike();
        feedback?.Reset();
        kickTime = KickPeriod;
        dodgeDelay = 0;
        climbDuration = jumpLimit = 0;
        releaseJump = false;
        jumpHeld = false;
        ResetMovement();
        stride=hurtDelay=0;
        terrainPace = 1;
        inWater = false;
        int cx = w.MinX + w.sx / 2, cz = w.MinZ + w.sz / 2;
        int top = 0;
        if (houseSpawn is Vector3Int p && w.ContainsXZ(p.x-4,p.z-4) && w.ContainsXZ(p.x+4,p.z+4))
        {
            cx=p.x; cz=p.z; top=p.y;
        }
        else
        {
            for (int y = w.sy - 1; y >= 0; y--)
            {
                byte id = w.g[w.Idx(cx, y, cz)];
                if (id != 0 && id < reg.n)
                {
                    var k = reg.kind[id];
                    if (reg.Walkable(id) || k == MatKind.Liquid) { top = y + 1; break; }
                }
            }
        }
        pos = new Vector3((cx + 0.5f) * vs, top * vs, (cz + 0.5f) * vs);
        vy = 0f;
        grounded = false;
        Unstuck(vs);
        UpdateBody();
    }

    void Unstuck(float vs)
    {
        for (int t = 0; t < 80 && Blocked(pos, vs); t++) pos.y += vs;
    }

    public Vector3 CameraTarget()
    {
        return pos + Vector3.up * (height * 0.6f);
    }

    // Клетка, в которой стоит персонаж (точка отсчёта уровней симуляции)
    public void CellPos(float vs, out int x, out int y, out int z)
    {
        x = Mathf.Clamp(Mathf.FloorToInt(pos.x / vs), w.MinX, w.MaxX - 1);
        y = Mathf.Clamp(Mathf.FloorToInt(pos.y / vs), 0, w.sy - 1);
        z = Mathf.Clamp(Mathf.FloorToInt(pos.z / vs), w.MinZ, w.MaxZ - 1);
    }

    void UpdateBody()
    {
        if(!body) return; // У манекена полигона нет объекта в основной сцене.
        if (actor) { body.transform.position = pos; return; }
        body.transform.position = pos + Vector3.up * (height * 0.5f);
        body.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
    }

    public void ShowShot(Vector3 direction)
    {
        if (!actor) return;
        actor.Recoil();
        direction.y = 0;
        if (!faceCameraHeading && direction.sqrMagnitude > .0001f) body.transform.forward = direction;
        var clip = actor.model.motions.Find(m => m.name == actor.model.shotClip);
        if (clip == null || clip.loop) return;
        actor.PlayUpper(clip.name);
        shooting = true;
    }

    public void Aim(Vector3 direction)
    {
        if (!actor || !actor.UsesRig) return;
        aiming = direction.sqrMagnitude > .0001f;
        if (!aiming) return;
        aimPitch = Mathf.Asin(Mathf.Clamp(direction.normalized.y,-1,1))*Mathf.Rad2Deg;
        direction.y = 0;
        if (direction.sqrMagnitude > .0001f) body.transform.forward = direction;
    }

    public void PrepareRig(float dt, float vs)
    {
        if (!actor) return;
        terrainScale = vs;
        StrikePose(out float load,out float thrust);
        actor.CombatPose(DodgePose,load,thrust);
        actor.PrepareRig(dt, travelled, grounded && !inWater, aiming, aimPitch, GroundHeight,
            KickWeight, Climbing ? climbTime : 0, impact, vy, inWater);
        if (faceCameraHeading) travelled = Vector3.zero;
        impact = 0;
    }

    float GroundHeight(Vector3 sample)
    {
        int x = Mathf.FloorToInt(sample.x / terrainScale);
        int z = Mathf.FloorToInt(sample.z / terrainScale);
        if (!w.ContainsXZ(x,z)) return float.NaN;
        int y0 = Mathf.RoundToInt(pos.y / terrainScale);
        int range = Mathf.CeilToInt(actor.model.rig.probe * actor.ModelUnit / terrainScale);
        for (int y = Mathf.Min(w.sy-1,y0+range-1); y >= Mathf.Max(0,y0-range-1); y--)
            if (SolidCell(x,y,z) && !SolidCell(x,y+1,z)) return (y+1)*terrainScale;
        return float.NaN;
    }

#if UNITY_EDITOR
    internal bool scriptedWalk;
#endif

    internal void Observe(float dt,float yaw,float vs)
    {
#if UNITY_EDITOR
        if(scriptedWalk) return;
#endif
        if(dt>0) Step(dt,yaw,vs,0,0,false);
    }

    public void Tick(float dt, float yaw, float vs, System.Action reset = null)
    {
#if UNITY_EDITOR
        // На маршруте HouseCheck шаг уже делает сценарий. Нулевой ввод
        // вторым шагом за кадр гасил разгон героя перед дверью.
        if (scriptedWalk) return;
#endif
        float mx = 0f, mz = 0f;
        bool jump = false, pressed = false, respawn = false, kick = false, sprint = false, shiftDown = false;
        bool typing = GUIUtility.keyboardControl != 0 || !Application.isFocused;
        if (typing || dt <= 0 || life.Dead || Climbing) CancelShiftTap();
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && !typing)
        {
            if (kb.wKey.isPressed) mz += 1f;
            if (kb.sKey.isPressed) mz -= 1f;
            if (kb.dKey.isPressed) mx += 1f;
            if (kb.aKey.isPressed) mx -= 1f;
            jump = kb.spaceKey.isPressed;
            pressed = kb.spaceKey.wasPressedThisFrame;
            kick = kb.leftCtrlKey.wasPressedThisFrame;
            sprint = kb.shiftKey.isPressed;
            shiftDown = kb.shiftKey.wasPressedThisFrame;
            respawn = kb.tKey.wasPressedThisFrame;
        }
#else
        if (!typing)
        {
            if (Input.GetKey(KeyCode.W)) mz += 1f;
            if (Input.GetKey(KeyCode.S)) mz -= 1f;
            if (Input.GetKey(KeyCode.D)) mx += 1f;
            if (Input.GetKey(KeyCode.A)) mx -= 1f;
            jump = Input.GetKey(KeyCode.Space);
            pressed = Input.GetKeyDown(KeyCode.Space);
            kick = Input.GetKeyDown(KeyCode.LeftControl);
            sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            shiftDown = Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift);
            respawn = Input.GetKeyDown(KeyCode.T);
        }
#endif
        if (respawn)
        {
            travelled = Vector3.zero;
            if (reset != null) reset(); else Respawn(vs);
            return;
        }
        if (dt <= 0) return;
        if (kick) BeginKick();
        bool dodge = shiftDown && !life.Dead && !Climbing && PressShift(Time.unscaledTimeAsDouble);
        Step(dt, yaw, vs, mx, mz, jump, pressed, dodge, sprint);
    }

    // Один шаг движения (используется и тестами без ввода с клавиатуры)
    public void Step(float dt, float yaw, float vs, float mx, float mz, bool jump, bool pressed = false,
        bool dodge = false, bool sprint = false)
    {
        if (life.Dead) return;
        dt = Mathf.Min(dt, 0.05f);
        pushFound = false;

        if (Blocked(pos, vs, out float pace)) Unstuck(vs);
        var previous = pos;

        Vector3 chest = pos + Vector3.up * (height * .4f);
        bool wet=inWater,onFloor=grounded;
        hurtDelay-=dt;
        feedback?.Tick(dt);
        inWater = LiquidAt(chest, vs);
        if (faceCameraHeading) ReadJump(jump, pressed, dt);
        if (!jump) releaseJump = false;
        if (Climbing && AdvanceClimb(dt,vs))
        {
            travelled = Vector3.zero;
            UpdateBody();
            return;
        }
        Vector3 current = Vector3.zero;
        if (inWater && w.current.Settings.player)
        {
            var cell = Vector3Int.FloorToInt(chest / vs);
            current = w.current.Velocity(w.Idx(cell.x, cell.y, cell.z), reg) * vs;
        }

        Vector3 fwd = CameraController.Heading(yaw);
        if (faceCameraHeading) body.transform.forward = fwd;
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        Vector3 wish = fwd * mz + right * mx;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        terrainPace = pace;
        float speed = GroundSpeed(walkSpeed);
        Vector3 d = GroundMove(wish,fwd,speed,dodge,sprint,dt) + (current + life.impulse)*dt;
        vy += life.impulse.y;
        life.impulse.y = 0;
        life.impulse *= Mathf.Exp(-6*dt);
        d.y = 0;
        int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / (vs * 0.5f)));
        Vector3 dx = new Vector3(d.x, 0f, 0f) / n;
        Vector3 dz = new Vector3(0f, 0f, d.z) / n;
        for (int i = 0; i < n; i++)
        {
            MoveHoriz(dx, vs);
            MoveHoriz(dz, vs);
        }

        if (pushFound && !w.rangeBodies) BodyManager.PushFromPlayer(pushX, pushY, pushZ, pushDir, dt);
        // Не копим скорость поперёк стены. Вдоль неё движение продолжается.
        if (pos.x == previous.x && d.x != 0) drive.x = 0;
        if (pos.z == previous.z && d.z != 0) drive.z = 0;

        if (inWater)
        {
            vy -= gravity * 0.2f * dt;
            if (jump) vy = Mathf.Min(vy + 30f * dt * life.surface.Jump, 3f);
            vy += (current.y - vy) * 2f * dt;
        }
        else
        {
            vy -= gravity * dt;
            bool launch = faceCameraHeading ? jumpIntent > 0 && edgeTime > 0 : jump && grounded;
            if (launch && !Dodging && !releaseJump && vy <= 0.01f)
            {
                jumpIntent = edgeTime = 0;
                vy = jumpSpeed * life.surface.Jump;
                // Ограничиваем высоту захвата даже при крупном шаге интегратора.
                if (faceCameraHeading && vy > 0 && gravity > 0)
                    jumpLimit = pos.y + height + vy * vy / (2 * gravity);
            }
        }
        vy = Mathf.Max(vy, -40f);

        float landing = -vy;
        MoveY(vy * dt, vs, jump && jumpLimit > 0 ? wish : Vector3.zero);
        if (!inWater && landing > 12 && vy == 0)
            life.Hit(new ActorHit((landing-12)*4,DamageType.Physical,"Падение",pos));

        Vector3 probe = pos;
        probe.y -= 0.02f;
        grounded = vy <= 0 && Blocked(probe, vs);
        if (!onFloor && grounded && !wet && !inWater && landing > 3)
            impact = Mathf.Clamp01(landing / 10f);
        if (grounded || inWater) jumpLimit = 0;
        if (jump && jumpLimit > 0 && vy <= 0 && wish.sqrMagnitude > .01f && kickTime >= KickDuration)
            TryClimb(wish.normalized, vs);

        travelled = pos - previous;
        travelled.y = 0;
        if(w.sound!=null && dt>0 && species!=Species.Crow)
        {
            bool hero=faceCameraHeading;
            if(inWater!=wet)
                w.sound.Play("Splash",SoundBus.Step,pos,.57f,17,inWater?1:1.28f,local:hero);
            if(!inWater && !wet && grounded!=onFloor && (grounded?landing>3:vy>2))
            {
                w.sound.Foot(pos,hero,species,grounded?1.32f:.63f,false);
                stride=0;
            }
            if(inWater || grounded)
            {
                stride+=travelled.magnitude;
                float length=hero && actor && actor.UsesRig && !inWater
                    ? actor.StepLength*actor.ModelUnit
                    : Mathf.Clamp(height*.34f,.48f,1.35f);
                if(stride>=length)
                {
                    stride%=length;
                    w.sound.Foot(pos,hero,species,1,speed<2.6f);
                }
            }
        }
        if (actor && (actor.UsesRig || !shooting || !actor.Running))
        {
            if (!actor.Running) shooting = false;
            var source = actor.model;
            bool moving = travelled.sqrMagnitude > .00000001f;
            if (Striking) body.transform.forward = strikeHeading;
            else if (!faceCameraHeading && moving && !aiming && wish.sqrMagnitude > .0001f) body.transform.forward = wish;
            string clip = !grounded && !inWater ? source.jumpClip : moving ? source.walkClip : source.idleClip;
            if (!source.motions.Exists(m => m.name == clip)) clip = source.idleClip;
            actor.SetLocomotion(clip);
        }
        UpdateBody();
    }

    void MoveHoriz(Vector3 d, float vs)
    {
        if (d.sqrMagnitude < 1e-12f) return;
        Vector3 np = pos + d;
        if (!Blocked(np, vs)) { pos = np; return; }

        if (!pushFound)
        {
            int bx, by, bz;
            if (FindBodyCell(np, vs, out bx, out by, out bz))
            {
                pushFound = true;
                pushX = bx; pushY = by; pushZ = bz;
                pushDir = d.normalized;
            }
        }

        if (grounded || inWater)
        {
            Vector3 sp = np;
            sp.y = (Mathf.Floor(pos.y / vs + Eps) + 1f) * vs;
            if (!Blocked(sp, vs)) { pos = sp; return; }
            // У поднятой рамы нижняя планка на клетку выше обычной ступеньки.
            // Перешагиваем её только в проходе с ослабленной сеткой.
            if (grounded && BodyManager.Instance)
            {
                var box=Bounds;
                box.center+=d+d.normalized*vs;
                BodyManager.NetBlocks(w,box,out bool loose,Mathf.RoundToInt(sp.y/vs));
                sp.y+=vs;
                if (loose && !Blocked(sp,vs) && !Blocked(new Vector3(pos.x,sp.y,pos.z),vs)) pos=sp;
            }
        }
    }

    void MoveY(float dy, float vs, Vector3 wish)
    {
        if (Mathf.Abs(dy) < 1e-9f) return;
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(dy) / (vs * 0.5f)));
        float sdy = dy / n;
        for (int i = 0; i < n; i++)
        {
            Vector3 np = pos;
            np.y += sdy;
            if (!Blocked(np, vs)) { pos = np; continue; }

            // Перекладина шире проволоки. У самой сетки отводим корпус
            // на долю клетки, если иначе голова заденет выступ снизу.
            if (sdy > 0 && wish.sqrMagnitude > .01f && BackOffLedge(np,wish.normalized,vs))
                continue;
            if (sdy < 0f)
            {
                float top = (Mathf.Floor(np.y / vs + Eps) + 1f) * vs;
                Vector3 sn = pos;
                sn.y = top;
                if (top <= pos.y + 0.0001f && !Blocked(sn, vs)) pos = sn;
            }
            vy = 0f;
            break;
        }
    }
}
