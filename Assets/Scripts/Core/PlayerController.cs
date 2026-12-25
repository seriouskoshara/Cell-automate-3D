using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Персонаж: ходьба WASD, прыжок (левый Shift), T - вернуться на старт
public class PlayerController
{
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly GameObject body;
    readonly BlockModelActor actor;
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

    public PlayerController(VoxelWorld world, MaterialRegistry registry, BlockModel source = null,
        float cellSize = .25f, float diameter = 5, VitalSettings vitals = null,bool cameraTarget=false)
    {
        life = new ActorLife(vitals);
        w = world;
        reg = registry;
        if (source && source.blocks.Count != 0)
        {
            height = 12 * cellSize;
            radius = Mathf.Clamp(diameter,4,6) * cellSize * .5f;
            body = new GameObject("Player");
            actor = body.AddComponent<BlockModelActor>();
            actor.model = source;
            actor.fitPlayer = true;
            actor.cameraTarget = cameraTarget;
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

    public void Dispose()
    {
        if (body != null) Object.Destroy(body);
        if (capsuleMaterial) Object.Destroy(capsuleMaterial);
    }

    bool SolidCell(int x, int y, int z)
    {
        if (!w.ContainsXZ(x,z) || y < 0) return true;
        if (y >= w.sy) return false;
        if (BodyManager.IsBodyCell(x, y, z)) return true;
        byte id = w.g[w.Idx(x, y, z)];
        if (id == 0 || id >= reg.n) return false;
        return reg.Walkable(id);
    }

    bool LiquidAt(Vector3 p, float vs)
    {
        int x = Mathf.FloorToInt(p.x / vs), y = Mathf.FloorToInt(p.y / vs), z = Mathf.FloorToInt(p.z / vs);
        if (!w.In(x, y, z)) return false;
        byte id = w.g[w.Idx(x, y, z)];
        return id != 0 && id < reg.n && reg.kind[id] == MatKind.Liquid;
    }

    bool Blocked(Vector3 p, float vs)
    {
        int x0 = Mathf.FloorToInt((p.x - radius) / vs);
        int x1 = Mathf.FloorToInt((p.x + radius - 0.0001f) / vs);
        int y0 = Mathf.FloorToInt(p.y / vs + Eps);
        int y1 = Mathf.FloorToInt((p.y + height - 0.0001f) / vs);
        int z0 = Mathf.FloorToInt((p.z - radius) / vs);
        int z1 = Mathf.FloorToInt((p.z + radius - 0.0001f) / vs);
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    if (SolidCell(x, y, z)) return true;
        return BodyManager.NetBlocks(w,new Bounds(p+Vector3.up*(height*.5f),new Vector3(2*radius,height,2*radius)));
    }

    // Контакт у центра персонажа, независимо от порядка обхода клеток и стороны петель.
    bool FindBodyCell(Vector3 p, float vs, out int bx, out int by, out int bz)
    {
        bx = by = bz = 0;
        int x0 = Mathf.FloorToInt((p.x - radius) / vs);
        int x1 = Mathf.FloorToInt((p.x + radius - 0.0001f) / vs);
        int y0 = Mathf.FloorToInt(p.y / vs + Eps);
        int y1 = Mathf.FloorToInt((p.y + height - 0.0001f) / vs);
        int z0 = Mathf.FloorToInt((p.z - radius) / vs);
        int z1 = Mathf.FloorToInt((p.z + radius - 0.0001f) / vs);
        float best = float.PositiveInfinity;
        Vector3 center = (p + Vector3.up * (height * .5f)) / vs;
        for (int y = y0; y <= y1; y++)
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!BodyManager.IsBodyCell(x, y, z)) continue;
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
        if (actor) { body.transform.position = pos; return; }
        body.transform.position = pos + Vector3.up * (height * 0.5f);
        body.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
    }

    public void ShowShot(Vector3 direction)
    {
        if (!actor) return;
        actor.Recoil();
        direction.y = 0;
        if (direction.sqrMagnitude > .0001f) body.transform.forward = direction;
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

    public void ShowReload()
    {
        if (!actor || !actor.UsesRig) return;
        var action = actor.model.motions.Find(m => m.name == actor.model.reloadClip);
        if (action != null && !action.loop) actor.PlayUpper(action.name);
    }

    public void PrepareRig(float dt, float vs)
    {
        if (!actor || !actor.UsesRig) return;
        terrainScale = vs;
        actor.PrepareRig(dt, travelled, grounded && !inWater, aiming, aimPitch, GroundHeight);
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

    public void Tick(float dt, float yaw, float vs, System.Action reset = null)
    {
        float mx = 0f, mz = 0f;
        bool jump = false, respawn = false;
        bool typing = GUIUtility.keyboardControl != 0;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && !typing)
        {
            if (kb.wKey.isPressed) mz += 1f;
            if (kb.sKey.isPressed) mz -= 1f;
            if (kb.dKey.isPressed) mx += 1f;
            if (kb.aKey.isPressed) mx -= 1f;
            jump = kb.leftShiftKey.isPressed;
            respawn = kb.tKey.wasPressedThisFrame;
        }
#else
        if (!typing)
        {
            if (Input.GetKey(KeyCode.W)) mz += 1f;
            if (Input.GetKey(KeyCode.S)) mz -= 1f;
            if (Input.GetKey(KeyCode.D)) mx += 1f;
            if (Input.GetKey(KeyCode.A)) mx -= 1f;
            jump = Input.GetKey(KeyCode.LeftShift);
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
        Step(dt, yaw, vs, mx, mz, jump);
    }

    // Один шаг движения (используется и тестами без ввода с клавиатуры)
    public void Step(float dt, float yaw, float vs, float mx, float mz, bool jump)
    {
        if (life.Dead) return;
        dt = Mathf.Min(dt, 0.05f);
        pushFound = false;

        if (Blocked(pos, vs)) Unstuck(vs);
        var previous = pos;

        Vector3 chest = pos + Vector3.up * (height * .4f);
        inWater = LiquidAt(chest, vs);
        Vector3 current = Vector3.zero;
        if (inWater && w.current.Settings.player)
        {
            var cell = Vector3Int.FloorToInt(chest / vs);
            current = w.current.Velocity(w.Idx(cell.x, cell.y, cell.z), reg) * vs;
        }

        float yawRad = yaw * Mathf.Deg2Rad;
        Vector3 fwd = new Vector3(Mathf.Sin(yawRad), 0f, Mathf.Cos(yawRad));
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        Vector3 wish = fwd * mz + right * mx;
        if (wish.sqrMagnitude > 1f) wish.Normalize();

        float speed = walkSpeed * life.surface.Walk * (inWater ? 0.5f : 1f);
        Vector3 d = (wish * speed + current + life.impulse) * dt;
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

        if (pushFound) BodyManager.PushFromPlayer(pushX, pushY, pushZ, pushDir, dt);

        if (inWater)
        {
            vy -= gravity * 0.2f * dt;
            if (jump) vy = Mathf.Min(vy + 30f * dt * life.surface.Jump, 3f);
            vy += (current.y - vy) * 2f * dt;
        }
        else
        {
            vy -= gravity * dt;
            if (jump && grounded && vy <= 0.01f) vy = jumpSpeed * life.surface.Jump;
        }
        vy = Mathf.Max(vy, -40f);

        float landing = -vy;
        MoveY(vy * dt, vs);
        if (!inWater && landing > 12 && vy == 0)
            life.Hit(new ActorHit((landing-12)*4,DamageType.Physical,"Падение",pos));

        Vector3 probe = pos;
        probe.y -= 0.02f;
        grounded = Blocked(probe, vs);

        travelled = pos - previous;
        travelled.y = 0;
        if (actor && (actor.UsesRig || !shooting || !actor.Running))
        {
            if (!actor.Running) shooting = false;
            var source = actor.model;
            bool moving = travelled.sqrMagnitude > .00000001f;
            if (moving && !aiming && wish.sqrMagnitude > .0001f) body.transform.forward = wish;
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
            if (!Blocked(sp, vs)) pos = sp;
        }
    }

    void MoveY(float dy, float vs)
    {
        if (Mathf.Abs(dy) < 1e-9f) return;
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(dy) / (vs * 0.5f)));
        float sdy = dy / n;
        for (int i = 0; i < n; i++)
        {
            Vector3 np = pos;
            np.y += sdy;
            if (!Blocked(np, vs)) { pos = np; continue; }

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
