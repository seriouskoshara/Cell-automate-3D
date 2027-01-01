using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// WASD — ходьба, Shift — бег, двойной Shift — рывок, пробел — прыжок, перелезание и всплытие, Ctrl — присесть, F — пинок.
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
    readonly Renderer capsuleRenderer;
    internal bool HiddenFromPlayer => actor ? actor.GeometryHidden : capsuleRenderer && capsuleRenderer.forceRenderingOff;

    internal void SetEyeView(bool enabled)
    {
        if(actor && actor.UsesRig && !actor.model.rig.Animal)
            actor.SetEyeView(enabled);
        else SetHiddenFromPlayer(enabled);
    }

    internal Vector3 EyePosition(Vector3 heading,float pitch,float vs,bool aiming,out float advance,float motion=0)
    {
        var eye=pos+Vector3.up*(height*.9f);
        advance=0;
        if(!actor || !actor.EyeView)return eye;
        float down=Mathf.SmoothStep(0,1,Mathf.InverseLerp(22,78,pitch));
        actor.LookDown(down,aiming);
        if(!aiming && motion>0)
            eye.y-=actor.GaitDip*height*.012f*Mathf.Clamp01(motion)*(1-down);
        // Размер опоры зависит от телосложения. Не выносим ближнюю плоскость за стену.
        advance=radius*Mathf.Lerp(.12f,.86f,down);
        advance*=WeaponContact(eye,eye+heading*advance,.09f,vs);
        return eye+heading*advance;
    }

    internal void SetHiddenFromPlayer(bool hidden)
    {
        if(actor) actor.HideGeometry(hidden);
        else if(capsuleRenderer && capsuleRenderer.forceRenderingOff!=hidden) capsuleRenderer.forceRenderingOff=hidden;
    }

    bool shooting;
    Vector3 travelled;
    float terrainScale, aimPitch;
    internal Vector3? LightTarget { get; private set; }
    System.Func<Vector3,float> groundProbe;
    bool aiming;
    internal bool Aiming=>aiming;
    Vector3 aimHeading;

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
        if(inWater) v=v.Times(StatSource.Water,.5f*life.swim,StatCondition.Immersed);
        return v.value;
    }
    internal Species species;
    float stride, hurtDelay;
    internal readonly CombatHud feedback;
    internal System.Action<ActorHit,float> injury;
    internal int ImpactPart {get;private set;}

    void Hurt(DamageType type)
    {
        ImpactPart=0;
        if(actor && type is DamageType.Physical or DamageType.Blast)
        {
            var hit=life.Last;
            var direction=hit.WoundAxis;
            if(direction==default && hit.point!=default)direction=(Bounds.center-hit.point).normalized;
            if(hit.point!=default && direction!=default && (hit.impulse!=default || hit.point!=pos))
                ImpactPart=life.tissue?.LastPart??VillagePopulation.StruckPart(actor,hit.point,direction);
            if(ImpactPart!=0)actor.MarkWound(ImpactPart,hit.point,direction,life.LastLoss);
            actor.React(ImpactPart,direction,hit.point,radius,
                life.LastLoss,hit.impulse.magnitude*life.impulseScale*(life.braced?.5f:1));
        }
        if(type is DamageType.Physical or DamageType.Blast && (life.Last.FromShot || life.Last.impulse.sqrMagnitude>.0001f))
            injury?.Invoke(life.Last,life.LastLoss);
        feedback?.Hit(life.Last.impulse,life.HP,life.LastLoss);
        if(!faceCameraHeading || w.sound==null || hurtDelay>0) return;
        w.sound.Music?.Activity.Raise(life.HP<=life.Max*.3f ? MusicState.Peak : MusicState.Pressure);
        hurtDelay=.46f;
        w.sound.Play(type==DamageType.Electric?"Arc":"Strike",SoundBus.Impact,pos,.57f,9,.68f,local:true);
    }

    // Толчок тела: клетка тела, в которую упёрся персонаж за этот шаг
    bool pushFound;
    int pushX, pushY, pushZ;
    Vector3 pushDir;

    float standingHeight = 1.5f;
    internal float StandingHeight=>standingHeight;
    Vector3 momentum;
    internal Vector3 FallVelocity=>life.impulse+Vector3.up*vy+momentum;
    FallenBody death;

    // У героя и мишени мастерской остаётся тот же контроллер.
    // После конца забега шагает только представление, мир остаётся на паузе.
    internal void StepDeath(float dt,float vs,Projectiles effects)
    {
        if(!life.Dead || !body || dt<=0)return;
        death??=new FallenBody(this,vs,effects:effects);
        death.Step(dt);
    }

    internal void LandSound(Vector3 point,float force)=>
        w.sound?.Play("Strike",SoundBus.Impact,point,.38f+.25f*force,19,.68f+.06f*force);

    public float height
    {
        get => standingHeight * (1 - CrouchDrop * crouchWeight);
        set => standingHeight = value;
    }
    public float radius = 0.3f;
    public float walkSpeed;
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
        walkSpeed=life.settings.walkSpeed;
    }

    public PlayerController(VoxelWorld world, MaterialRegistry registry, BlockModel source = null,
        float cellSize = .25f, float diameter = 5, VitalSettings vitals = null,bool cameraTarget=false, ActorLife persistentLife=null,bool fitPlayer=true)
        : this(world,registry,source,cellSize,diameter,persistentLife,fitPlayer,null,null,false,vitals,cameraTarget) { }

    internal PlayerController(VoxelWorld world,MaterialRegistry registry,BlockModel source,float cellSize,float diameter,
        ActorLife persistentLife,bool fitPlayer,System.Collections.Generic.Dictionary<int,Mesh> savedSurfaces,
        System.Collections.Generic.Dictionary<(BlockModel,int),Mesh> shared,bool shareModel,
        VitalSettings vitals=null,bool cameraTarget=false)
    {
        life = persistentLife ?? new ActorLife(vitals);
        faceCameraHeading = cameraTarget;
        walkSpeed = cameraTarget
            ? CreatureProfile.PlayerSpeed(life.settings.walkSpeed, Mathf.CeilToInt(Mathf.Clamp(diameter,4,6))-4)
            : life.settings.walkSpeed;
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
            actor.gameSkin=shared!=null;
            actor.fitPlayer = fitPlayer;
            actor.cameraTarget = cameraTarget;
            actor.controlled = true;
            actor.cellSize = cellSize;
            actor.startClip = source.idleClip;
            actor.Rebuild(savedSurfaces,shared,shareModel);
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
        capsuleRenderer=body.GetComponent<Renderer>();
        capsuleRenderer.sharedMaterial = mat;
    }

    internal void SetResident(VillagePopulation.Resident resident, BlockModel template, float diameter,float vs,
        MaterialLibrary library=null)
    {
        walkSpeed=CreatureProfile.PlayerSpeed(life.settings.walkSpeed,(int)resident.look.build);
        height=resident.look.HeightCells()*vs;
        radius=ResidentLook.DiameterCells(Mathf.Clamp(diameter,4,6))*.5f*vs;
        if (!actor) return;
        var previous = residentModel;
        residentModel = ResidentModel.Create(resident.look, default, template);
        if(library)library.BodySnapshot().Apply(residentModel.library,true);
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
        =>SolidCell(w,reg,x,y,z,BodyManager.InWorld(w),out shrub,moving);

    // One synchronous contact pass can sample hundreds of points. Resolve
    // the Unity object once, but always read current occupancy at each point.
    internal readonly struct ContactProbe
    {
        readonly PlayerController actor;
        readonly BodyManager bodies;
        internal ContactProbe(PlayerController actor)
        {
            this.actor=actor;
            bodies=BodyManager.InWorld(actor.w);
        }
        internal bool SolidCell(int x,int y,int z)
            =>PlayerController.SolidCell(actor.w,actor.reg,x,y,z,bodies,out _,null);
    }

    static bool SolidCell(VoxelWorld w,MaterialRegistry reg,int x,int y,int z,BodyManager bodies,out bool shrub,PlayerController moving)
    {
        shrub = false;
        if (!w.ContainsXZ(x,z) || y < 0) return true;
        if (y >= w.sy) return false;
        int i = w.Idx(x,y,z);
        if (bodies is not null && bodies.Occupies(i,0,moving)) return true;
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

    internal static BoundsInt CellBox(Vector3 p, float vs, float radius, float height)
    {
        int x0 = Mathf.FloorToInt((p.x - radius + 0.0001f) / vs);
        int x1 = Mathf.FloorToInt((p.x + radius - 0.0001f) / vs);
        int y0 = Mathf.FloorToInt(p.y / vs + Eps);
        int y1 = Mathf.FloorToInt((p.y + height - 0.0001f) / vs);
        int z0 = Mathf.FloorToInt((p.z - radius + 0.0001f) / vs);
        int z1 = Mathf.FloorToInt((p.z + radius - 0.0001f) / vs);
        return new BoundsInt(x0,y0,z0,x1-x0+1,y1-y0+1,z1-z0+1);
    }

    internal static bool Blocked(VoxelWorld w,MaterialRegistry reg,Vector3 p,float vs,float radius,float height,out float pace,
        PlayerController moving=null, BoundsInt occupied=default)
    {
        pace = 1;
        var cells = CellBox(p,vs,radius,height);
        var lo = cells.min;
        var hi = cells.max;
        // A one-axis substep can only enter a single slab. Clip the overlap
        // before iterating rows (often the entire box). Nets use the complete
        // continuous bounds even if both endpoints occupy exactly the same cells.
        if(occupied.size.x>0)
        {
            var from=occupied.min;
            var to=occupied.max;
            bool x=lo.x>=from.x && hi.x<=to.x;
            bool y=lo.y>=from.y && hi.y<=to.y;
            bool z=lo.z>=from.z && hi.z<=to.z;
            if(y && z)(lo.x,hi.x)=Clip(lo.x,hi.x,from.x,to.x);
            else if(x && z)(lo.y,hi.y)=Clip(lo.y,hi.y,from.y,to.y);
            else if(x && y)(lo.z,hi.z)=Clip(lo.z,hi.z,from.z,to.z);
        }
        static (int,int) Clip(int first,int end,int low,int high)
        {
            if(first>=low)first=Mathf.Max(first,high);
            else if(end<=high)end=Mathf.Min(end,low);
            return (first,end);
        }
        // Outside a loaded window retain the exact border and overlap rules.
        if(lo.x>=hi.x || lo.y>=hi.y || lo.z>=hi.z)
            return NetContact(w,p,radius,height,ref pace);
        if(lo.y<0 || !w.ContainsXZ(lo.x,lo.z) || !w.ContainsXZ(hi.x-1,hi.z-1))
        {
            for (int y=lo.y;y<hi.y;y++)
            for (int z=lo.z;z<hi.z;z++)
            for (int x=lo.x;x<hi.x;x++)
            {
                if(SolidCell(w,reg,x,y,z,out bool shrub,moving) && !occupied.Contains(new Vector3Int(x,y,z)))return true;
                if(shrub)pace=ShrubPace;
            }
        }
        else
        {
            var bodies=BodyManager.InWorld(w);
            var ignoreMin=occupied.min;
            var ignoreMax=occupied.max;
            const int bits=VoxelWorld.ChunkBits,mask=VoxelWorld.ChunkMask;
            int ceiling=Mathf.Min(hi.y,w.sy);
            // Adjacent x cells share a slot up to the chunk edge. Test pane
            // and rigid body coverage once per span, then read the grid directly.
            for(int y=lo.y;y<ceiling;y++)
            for(int z=lo.z;z<hi.z;z++)
            {
                bool overlap=y>=ignoreMin.y && y<ignoreMax.y && z>=ignoreMin.z && z<ignoreMax.z;
                int x=lo.x;
                while(x<hi.x)
                {
                    if(overlap && x>=ignoreMin.x && x<ignoreMax.x){x=ignoreMax.x;continue;}
                    int end=Mathf.Min(hi.x,(x|mask)+1);
                    if(overlap && x<ignoreMin.x)end=Mathf.Min(end,ignoreMin.x);
                    int cell=w.Idx(x,y,z);
                    int chunk=cell>>VoxelWorld.ChunkShift;
                    var rows=bodies?.BodyRows(chunk);
                    int row=rows==null?0:rows[(cell&(VoxelWorld.ChunkVolume-1))>>bits];
                    bool panes=w.panes!=null && w.panes.Revision(chunk)!=0;
                    for(;x<end;x++,cell++)
                    {
                        if((row&(1<<(x&mask)))!=0 && bodies.Occupies(cell,0,moving))return true;
                        if(panes && w.PaneAt(cell))return true;
                        byte id=w.g[cell];
                        if(id==0 || id>=reg.n)continue;
                        if(reg.IsShrub(id,w.state[cell]))pace=ShrubPace;
                        else if(reg.Walkable(id))return true;
                    }
                }
            }
        }
        return NetContact(w,p,radius,height,ref pace);
    }

    static bool NetContact(VoxelWorld w,Vector3 p,float radius,float height,ref float pace)
    {
        var box = new Bounds(p+Vector3.up*(height*.5f),new Vector3(2*radius,height,2*radius));
        if (BodyManager.NetBlocks(w,box,out bool loose)) return true;
        if (loose) pace = NetPace;
        return false;
    }

    // Контакт у центра персонажа, независимо от порядка обхода клеток и стороны петель.
    bool FindBodyCell(Vector3 p, float vs, out int bx, out int by, out int bz)
    {
        bx = by = bz = 0;
        var cells = CellBox(p,vs,radius,height);
        var bodies=BodyManager.InWorld(w);
        if(!bodies || !bodies.HasContacts(w))return false;
        float best = float.PositiveInfinity;
        Vector3 center = (p + Vector3.up * (height * .5f)) / vs;
        foreach (var cell in cells.allPositionsWithin)
        {
            if (!w.In(cell.x,cell.y,cell.z) || !bodies.Occupies(w.Idx(cell.x,cell.y,cell.z),0,this)) continue;
            float distance = ((Vector3)cell + Vector3.one * .5f - center).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            bx = cell.x; by = cell.y; bz = cell.z;
        }
        return best < float.PositiveInfinity;
    }

    internal Vector3Int? houseSpawn;

    public void Respawn(float vs)
    {
        LightTarget=null;
        if(death!=null)
        {
            death=null;
            Visual.rotation=Quaternion.identity;
            shooting=aiming=false;
        }
        if(actor)actor.ResetReactions();
        ImpactPart=0;
        momentum=default;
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
        if (Blocked(pos,vs)) ResolveOverlap(vs,spawning:true);
        UpdateBody();
    }

    // Сетка или подвижное тело могли войти в персонажа между шагами.
    // Ищем кратчайший выход через одну грань, не перенося корпус за препятствие.
    void ResolveOverlap(float vs, bool spawning = false)
    {
        var cells = CellBox(pos,vs,radius,height);
        var lo = cells.max;
        var hi = cells.min - Vector3Int.one;
        foreach (var c in cells.allPositionsWithin)
        {
            if (!SolidCell(w,reg,c.x,c.y,c.z,out _,this)) continue;
            lo = Vector3Int.Min(lo,c);
            hi = Vector3Int.Max(hi,c);
        }
        if (hi.y < lo.y) return;

        Vector3 best = default;
        void TryOffset(Vector3 offset)
        {
            if (best != default && offset.sqrMagnitude >= best.sqrMagnitude) return;
            var target = pos + offset;
            if (Blocked(target,vs)) return;
            if (grounded && offset.y == 0 && !Blocked(target - Vector3.up*.02f,vs)) return;
            best = offset;
        }

        // Только нижний слой может стать ступенькой. Удар сверху не даёт опоры.
        if (hi.y == cells.yMin) TryOffset(Vector3.up * ((hi.y + 1)*vs - pos.y));
        if (lo.y == cells.yMax - 1) TryOffset(Vector3.up * (lo.y*vs - height - pos.y));
        // Начальный и конечный объёмы перекрываются, поэтому между ними нет
        // непроверенного промежутка, в котором можно пропустить стену.
        float reach = Mathf.Min(2*radius, radius + vs);
        void Side(Vector3 axis,float distance)
        {
            if (Mathf.Abs(distance) <= reach) TryOffset(axis * distance);
        }
        Side(Vector3.right, lo.x*vs - radius - pos.x);
        Side(Vector3.right, (hi.x + 1)*vs + radius - pos.x);
        Side(Vector3.forward, lo.z*vs - radius - pos.z);
        Side(Vector3.forward, (hi.z + 1)*vs + radius - pos.z);
        // Широкого персонажа не сбрасываем вбок на весь радиус за один кадр.
        pos += spawning ? best : Vector3.ClampMagnitude(best,vs);
    }

    // Под широкой плитой разрешаем выход вбок и падение. Исключаем только
    // клетки текущего подшага. Освобождённая клетка сразу снова непроходима.
    // NPC vertical motion and the foot probe follow the full check at step
    // entry. As with horizontal motion, only newly entered cells need testing.
    bool MoveBlocked(Vector3 next, float vs, bool escaping) =>
        escaping || !faceCameraHeading ? Blocked(w,reg,next,vs,radius,height,out _,this,CellBox(pos,vs,radius,height)) : Blocked(next,vs);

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
        if (actor) { body.transform.position = pos; actor.tissue?.RootMoved(); actor.grown?.PoseChanged(); return; }
        body.transform.position = pos + Vector3.up * (height * 0.5f);
        body.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
    }

    public void ShowShot(Vector3 direction,float strength=1)
    {
        if (!actor) return;
        actor.Recoil(strength);
        direction.y = 0;
        // В упор направление от дула к цели может сильно отличаться от
        // направления корпуса. Наведённый стрелок уже развернулся до выстрела.
        if (!faceCameraHeading && !aiming && direction.sqrMagnitude > .0001f) body.transform.forward = direction;
        var clip = actor.model.motions.Find(m => m.name == actor.model.shotClip);
        if (clip == null || clip.loop) return;
        actor.PlayUpper(clip.name);
        shooting = true;
    }

    public void Aim(Vector3 direction,Vector3? target=null,bool trackElevation=true)
    {
        LightTarget = trackElevation && direction.sqrMagnitude > .0001f ? target : null;
        if (!actor || !actor.UsesRig) return;
        aiming = direction.sqrMagnitude > .0001f;
        if (!aiming) { actor.SightAt(null); return; }
        aimPitch = Mathf.Asin(Mathf.Clamp(direction.normalized.y,-1,1))*Mathf.Rad2Deg;
        direction.y = 0;
        aimHeading=direction;
        if ((faceCameraHeading || target.HasValue) && direction.sqrMagnitude > .0001f) body.transform.forward = direction;
        actor.SightAt(target);
    }

    internal void SyncStance()
    {
        if (actor && (faceCameraHeading || species==Species.Human))
            actor.PlayerPose(crouchWeight,standingHeight-height,wallPose,ShoulderPose,KickSlope);
    }

    public void PrepareRig(float dt, float vs, Vector3 skippedMovement = default,bool includeTravel=true)
    {
        if (!actor || life.Dead) return;
        terrainScale = vs;
        // У стрелка переводим взгляд вместе с корпусом. Нулевой шаг
        // перед проверкой линии огня выставляет точную ось в том же кадре.
        if(!faceCameraHeading && aiming && !Striking)Face(aimHeading,dt,680);
        StrikePose(out float load,out float thrust);
        SyncStance();
        actor.CombatPose(DodgePose,load,thrust,StrikePoint);
        actor.PrepareRig(dt, includeTravel?travelled+skippedMovement:skippedMovement, grounded && !inWater, aiming, aimPitch, groundProbe??=GroundHeight,
            KickWeight, Climbing ? climbTime : 0, impact, vy, inWater,
            Climbing ? Mathf.Clamp01((climbEdge.y-climbStart.y)/height-1) : 0,walkSpeed);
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
        bool jump = false, pressed = false, respawn = false, kick = false, crouch = false, sprint = false, shiftDown = false;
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
            kick = kb.fKey.wasPressedThisFrame;
            crouch = kb.ctrlKey.isPressed;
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
            kick = Input.GetKeyDown(KeyCode.F);
            crouch = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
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
        if (crouch || Crouching) CancelShiftTap();
        bool dodge = shiftDown && !crouch && !Crouching && !life.Dead && !Climbing && PressShift(Time.unscaledTimeAsDouble);
        Step(dt, yaw, vs, mx, mz, jump, pressed, dodge, sprint, crouch);
    }

    internal float landingSpeed;
    // Один шаг движения (используется и тестами без ввода с клавиатуры)
    public void Step(float dt, float yaw, float vs, float mx, float mz, bool jump, bool pressed = false,
        bool dodge = false, bool sprint = false, bool crouch = false, Vector3 combatFacing = default)
    {
        if (life.Dead) return;
        dt = Mathf.Min(dt, 0.05f);
        if(dt>0)
        {
            float support=grounded ? (actor ? actor.Support : 1)*(1+.36f*crouchWeight) : 0;
            life.NextMotion(support);
        }
        pushFound = false;
        if (faceCameraHeading || crouch || Crouching)
        {
            UpdateStance(dt,vs,crouch);
            if (Crouching) sprint = dodge = false;
        }

        bool escaping = false;
        if (Blocked(pos, vs, out float pace))
        {
            climbDuration = jumpLimit = 0;
            ResolveOverlap(vs);
            escaping = Blocked(pos,vs,out pace);
        }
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
        var settle = faceCameraHeading ? GuideAlongWall(ref wish,vs,sprint || dodge || jumpIntent>0,dt,speed) : default;
        float stagger=faceCameraHeading?0:Mathf.InverseLerp(1.7f,4.2f,life.impulse.magnitude);
        if(stagger>.6f)BreakStrike();
        Vector3 motion = GroundMove(wish,fwd,speed,dodge,sprint,dt)*(1-stagger);
        if(dt>0)momentum=Vector3.ClampMagnitude(motion/dt,walkSpeed*SprintFactor);
        if (faceCameraHeading) PrepareShoulder(motion,fwd,dt,vs,sprint);
        // Точный интеграл затухающей скорости. В полёте нет трения подошв.
        float drag=inWater?8:grounded?6:1.6f;
        float decay=Mathf.Exp(-drag*dt);
        Vector3 d = motion + settle + current*dt + life.impulse*((1-decay)/drag);
        ActorHit collision=default;
        vy += life.impulse.y;
        life.impulse.y = 0;
        d.y = 0;
        int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / (vs * 0.5f)));
        Vector3 dx = new Vector3(d.x, 0f, 0f) / n;
        Vector3 dz = new Vector3(0f, 0f, d.z) / n;
        for (int i = 0; i < n; i++)
        {
            if (MoveHoriz(dx, vs, escaping))
                StopAtWall(0,dx,i,n,decay,vs,ref collision);
            if (MoveHoriz(dz, vs, escaping))
                StopAtWall(2,dz,i,n,decay,vs,ref collision);
        }
        life.impulse*=decay;
        life.bodyPush.x*=decay;
        life.bodyPush.z*=decay;

        if (pushFound && !w.rangeBodies && !TryShoulder(motion,wish,fwd,dt,sprint,escaping))
            BodyManager.PushFromPlayer(pushX, pushY, pushZ, pushDir, dt);
        TrackRun(previous,wish,dt,sprint);
        // Не копим скорость поперёк стены. Вдоль неё движение продолжается.
        if (pos.x == previous.x && d.x != 0) drive.x = momentum.x = 0;
        if (pos.z == previous.z && d.z != 0) drive.z = momentum.z = 0;

        if (inWater)
        {
            vy -= gravity * 0.2f * dt;
            if (jump) vy = Mathf.Min(vy + 30f * dt * life.surface.Jump, 3f);
            vy += (current.y - vy) * 2f * dt;
        }
        else
        {
            vy -= gravity * dt*(vy<0?1-Mathf.Clamp(life.lift,0,.7f):1);
            bool launch = faceCameraHeading ? jumpIntent > 0 && edgeTime > 0 : jump && grounded;
            if (launch && !Crouching && !escaping && !Dodging && !releaseJump && vy <= 0.01f)
            {
                jumpIntent = edgeTime = 0;
                vy = jumpSpeed * life.surface.Jump * life.jump;
                life.bodyPush.y=0;
                // Ограничиваем высоту захвата даже при крупном шаге интегратора.
                if ((faceCameraHeading || plannedLanding.HasValue && species==Species.Human) && vy > 0 && gravity > 0)
                {
                    float run=faceCameraHeading ? Mathf.InverseLerp(.75f,2.4f,runDistance) : 0;
                    airSpeed=Mathf.Max(1,drive.magnitude);
                    vy*=1+.2f*run;
                    wallReach=height*1.14f*run*life.surface.Jump;
                    jumpLimit = pos.y + height + wallReach + vy * vy / (2 * gravity);
                    // Дальше MoveY использует скорость в середине шага.
                    vy-=gravity*dt*.5f;
                    runDistance=runGrace=0;
                }
            }
        }
        if (escaping) vy = Mathf.Min(vy, 0);
        vy = Mathf.Max(vy, -40f);

        float landing = -vy;
        // По вертикали толчок уже вошёл в vy. После вершины дуги остаётся обычное падение.
        life.bodyPush.y=Along(life.bodyPush.y,vy);
        if (MoveY(vy * dt, vs, jump && jumpLimit > 0 ? wish : Vector3.zero, escaping,out var blockedAt))
        {
            // Стоящий персонаж уже опирается на пол. Удар сверху не является вторым падением.
            if (!onFloor || landing<0) RecordCollision(1,blockedAt,life.bodyPush.y,vs,ref collision);
            life.bodyPush.y=0;
            if (!onFloor && !inWater && landing > 12 && (landing-12)*4>collision.amount)
                collision=new ActorHit((landing-12)*4,DamageType.Physical,"Падение",pos);
        }
        if(collision.amount>0)
        {
            // Локальная рана вычисляется относительно текущей позы, в том числе после длинного шага.
            if(life.tissue!=null) UpdateBody();
            life.Hit(collision);
        }

        Vector3 probe = pos;
        probe.y -= 0.02f;
        grounded = vy <= 0 && MoveBlocked(probe, vs, escaping);
        if (!onFloor && grounded && !wet && !inWater && landing > 3)
        {
            impact = Mathf.Clamp01(landing / 10f);
            if(landing>12)landingSpeed=landing;
        }
        if (grounded || inWater)
        {
            jumpLimit=airSpeed=wallReach=0;
            if(!onFloor || inWater)runDistance=runGrace=0;
        }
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
                    w.sound.Foot(pos,hero,species,Crouching ? .48f : 1,Crouching || speed<2.6f);
                }
            }
        }
        if (actor && (actor.UsesRig || !shooting || !actor.Running))
        {
            if (!actor.Running) shooting = false;
            var source = actor.model;
            bool moving = travelled.sqrMagnitude > .00000001f;
            if (Striking) Face(strikeHeading,dt,1000);
            else if (!faceCameraHeading && !aiming && combatFacing.sqrMagnitude>.0001f)
            {
                // В бою корпус ведёт цель, а риг шагает по фактическому
                // локальному смещению, в том числе вбок и назад.
                var target=Quaternion.LookRotation(combatFacing);
                var turn=Quaternion.Slerp(Visual.rotation,target,1-Mathf.Exp(-16*dt));
                Visual.rotation=Quaternion.RotateTowards(Visual.rotation,turn,420*dt);
            }
            else if (!faceCameraHeading && !plannedLanding.HasValue && moving && !aiming && wish.sqrMagnitude > .0001f)
                Face(wish,dt,species==Species.Human?570:435);
            if (source.rig?.Animal!=true)
            {
                string clip = !grounded && !inWater ? source.jumpClip : moving ? source.walkClip : source.idleClip;
                actor.SetLocomotion(clip);
            }
        }
        UpdateBody();
    }

    internal void Face(Vector3 direction,float dt,float degrees)
    {
        if(direction.sqrMagnitude<.000001f)return;
        var target=Quaternion.LookRotation(direction);
        Visual.rotation=dt>0?Quaternion.RotateTowards(Visual.rotation,target,degrees*dt):target;
    }

    static float Along(float component,float total) => Mathf.Clamp(component,Mathf.Min(0,total),Mathf.Max(0,total));

    void StopAtWall(int axis,Vector3 step,int i,int count,float decay,float vs,ref ActorHit collision)
    {
        float speed=life.impulse[axis];
        if(speed*step[axis]<=0)return;
        // Доля пройденного пути линейна по потере скорости при экспоненциальном торможении.
        RecordCollision(axis,pos+step,Along(life.bodyPush[axis],speed)*(1-(1-decay)*i/count),vs,ref collision);
        life.impulse[axis]=life.bodyPush[axis]=0;
    }

    void RecordCollision(int axis,Vector3 blockedAt,float speed,float vs,ref ActorHit collision)
    {
        float amount=.3f*(speed*speed-16);
        if(amount<=collision.amount)return;
        // Ищем на новой грани ближайшую к центру точку препятствия. Граница
        // загруженного окна и сам ударивший предмет не наносят второй удар.
        var old=CellBox(pos,vs,radius,height);
        var center=Bounds.center;
        float best=float.PositiveInfinity;
        foreach(var c in CellBox(blockedAt,vs,radius,height).allPositionsWithin)
        {
            if(old.Contains(c) || !w.In(c.x,c.y,c.z) || !SolidCell(w,reg,c.x,c.y,c.z,out _,this))continue;
            if(life.impactBody && BodyManager.GraphBody(w,w.Idx(c.x,c.y,c.z))==life.impactBody)continue;
            var lo=(Vector3)c*vs;
            var point=Vector3.Max(lo,Vector3.Min(center,lo+Vector3.one*vs));
            point[axis]=lo[axis]+(speed<0?vs:0);
            float distance=(point-center).sqrMagnitude;
            if(distance>=best)continue;
            best=distance;
            collision=new ActorHit(amount,DamageType.Physical,"Удар о препятствие",point);
        }
    }

    // Возвращает true только при остановке, после всех попыток перешагнуть препятствие.
    bool MoveHoriz(Vector3 d, float vs, bool escaping)
    {
        if (d.sqrMagnitude < 1e-12f) return false;
        Vector3 np = pos + d;
        // Step already checked the current volume, including when escaping a
        // new obstruction. Only the leading edge can introduce a new cell.
        if (!Blocked(w,reg,np,vs,radius,height,out _,this,CellBox(pos,vs,radius,height))) { pos = np; return false; }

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

        if (!escaping && (grounded || inWater))
        {
            Vector3 sp = np;
            sp.y = (Mathf.Floor(pos.y / vs + Eps) + 1f) * vs;
            if (!Blocked(sp, vs)) { pos = sp; return false; }
            // У поднятой рамы нижняя планка на клетку выше обычной ступеньки.
            // Перешагиваем её только в проходе с ослабленной сеткой.
            if (grounded && BodyManager.Instance)
            {
                var box=Bounds;
                box.center+=d+d.normalized*vs;
                BodyManager.NetBlocks(w,box,out bool loose,Mathf.RoundToInt(sp.y/vs));
                sp.y+=vs;
                if (loose && !Blocked(sp,vs) && !Blocked(new Vector3(pos.x,sp.y,pos.z),vs)) { pos=sp; return false; }
            }
        }
        return true;
    }

    bool MoveY(float dy, float vs, Vector3 wish, bool escaping,out Vector3 blockedAt)
    {
        blockedAt=default;
        if (Mathf.Abs(dy) < 1e-9f) return false;
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(dy) / (vs * 0.5f)));
        float sdy = dy / n;
        for (int i = 0; i < n; i++)
        {
            Vector3 np = pos;
            np.y += sdy;
            if (!MoveBlocked(np, vs, escaping)) { pos = np; continue; }

            // Перекладина шире проволоки. У самой сетки отводим корпус
            // на долю клетки, если иначе голова заденет выступ снизу.
            if (sdy > 0 && wish.sqrMagnitude > .01f && BackOffLedge(np,wish.normalized,vs))
                continue;
            if (sdy < 0f)
            {
                float top = (Mathf.Floor(np.y / vs + Eps) + 1f) * vs;
                Vector3 sn = pos;
                sn.y = top;
                if (top <= pos.y + 0.0001f && !MoveBlocked(sn, vs, escaping)) pos = sn;
            }
            vy = 0f;
            blockedAt=np;
            return true;
        }
        return false;
    }
}
