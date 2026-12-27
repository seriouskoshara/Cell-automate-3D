using System;
using System.Collections.Generic;
using UnityEngine;

// Transient hierarchy: one transform and at most one mesh per rigid part.
// Model coordinates are converted to Unity units once, at the root.
[ExecuteAlways, DisallowMultipleComponent]
public class BlockModelActor : MonoBehaviour
{
    public BlockModel model;
    [Min(.00001f)] public float cellSize = .25f;
    public string startClip;
    public bool fitPlayer;
    internal bool cameraTarget, controlled;
    public event Action<string> Marker;
    public string CurrentClip => motion?.name;
    public bool Running { get; private set; }
    bool frozen;

    // Сохраняем последнюю позу шага или выстрела и плавно расслабляем суставы.
    internal void FallPose(float progress)
    {
        frozen = true;
        Running = false;
        if (!geometry) return;
        float relax = Mathf.SmoothStep(0,1,progress);
        geometry.localRotation = Quaternion.identity;
        geometry.localPosition = restOffset + Vector3.up*(BodyDrop*geometry.localScale.x*(1-relax));
        foreach (var pair in joints)
            if (angles.TryGetValue(pair.Key,out var a))
                pair.Value.localRotation = Quaternion.Slerp(Quaternion.Euler(a),Quaternion.identity,relax);
    }

    internal ActorMaterials substances;
    internal readonly Dictionary<int,MeshFilter> Surfaces=new();

    internal void RefreshMaterial(int part)
    {
        if(!Surfaces.TryGetValue(part,out var surface) || !surface) return;
        var mesh=BlockModelMesh.Build(model,part,out _,substances);
        if(!mesh) return;
        mesh.hideFlags=HideFlags.HideAndDontSave;
        Free(surface.sharedMesh);
        meshes[(model,part)]=surface.sharedMesh=mesh;
    }

    Transform geometry;
    Material material;
    readonly Dictionary<int,Transform> joints = new Dictionary<int,Transform>();
    readonly Dictionary<BlockModel.Attachment,Transform> frames = new Dictionary<BlockModel.Attachment,Transform>();
    public Transform Frame(BlockModel.Attachment point)
        => point != null && frames.TryGetValue(point, out var frame) ? frame : null;
    public event Action Posed;
    public bool WeaponHidden { get; set; }
    readonly Dictionary<int,Vector3> angles = new Dictionary<int,Vector3>();
    readonly Dictionary<(BlockModel,int), Mesh> meshes = new Dictionary<(BlockModel,int), Mesh>();
    BlockMotion motion;
    float elapsed;
    bool refresh;
    Vector3 restOffset;
    BlockMotion locomotion;
    float gaitTime;
    bool layered;
    bool releaseTarget;
    bool timedReload;
    float playerDelta;
    BlockRig.Input input;
    readonly Dictionary<int,Vector3> secondary = new Dictionary<int,Vector3>();
    public float BodyDrop { get; private set; }
    public bool UsesRig => model && model.rig != null && model.rig.enabled;
    public float ModelUnit => geometry ? geometry.localScale.x : cellSize;

    internal void ResidentPose(float stoop,float seated,float seatHeight,float setback)
    {
        input.stoop=stoop;
        input.seated=seated;
        input.seatHeight=seatHeight/ModelUnit;
        input.setback=seated*setback/ModelUnit;
    }

    public static Bounds ModelBounds(BlockModel source)
    {
        if (!source || source.blocks.Count == 0) return default;
        var bounds = source.blocks[0].Box;
        foreach (var b in source.blocks) bounds.Encapsulate(b.Box);
        return bounds;
    }

    static Transform Child(Transform parent, string title)
    {
        var go = new GameObject(title);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent,false);
        return go.transform;
    }

    void OnEnable() { refresh = true; }
    void OnValidate() { refresh = true; }
    void OnDisable() => Release();

    static void Free(UnityEngine.Object item)
    {
        if (!item) return;
        if (Application.isPlaying) Destroy(item);
        else DestroyImmediate(item);
    }

    void Release()
    {
        if (geometry) { geometry.gameObject.SetActive(false); Free(geometry.gameObject); }
        foreach (var mesh in meshes.Values) Free(mesh);
        Free(material);
        meshes.Clear();
        Surfaces.Clear();
        joints.Clear();
        frames.Clear();
        motion = null;
        input = default;
        releaseTarget = timedReload = false;
        playerDelta = 0;
        layered = false;
        locomotion = null;
        BodyDrop = 0;
        Running = false;
    }

    public void Rebuild()
    {
        refresh = false;
        Release();
        if (!model) return;
        Shader shader = Resources.Load<Shader>("BlockSurface");
        if (!shader) { Debug.LogError("Не найден BlockSurface", this); return; }
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        if (cameraTarget) material.SetFloat("_KeepInView",1);
        geometry = Child(transform, "Block geometry");
        var bounds = ModelBounds(model);
        float scale = cellSize;
        if (fitPlayer && bounds.size.y > 0) scale *= 12f / bounds.size.y;
        geometry.localScale = Vector3.one * scale;
        if (fitPlayer)
            geometry.localPosition = -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) * scale;
        restOffset = geometry.localPosition;
        Build(model, geometry, new HashSet<BlockModel>());
        Play(startClip);
    }

    void Build(BlockModel source, Transform root, HashSet<BlockModel> path)
    {
        if (!path.Add(source)) return;
        var nodes = new Dictionary<int,Transform> { [0] = root };
        foreach (var part in source.parts)
        {
            var node = Child(root, part.name);
            nodes[part.id] = node;
            if (source == model) joints[part.id] = node;
        }
        foreach (var part in source.parts)
        {
            var node = nodes[part.id];
            var parent = source.GetPart(part.parentId);
            if (parent != null && source.CanParent(part.id, part.parentId))
                node.SetParent(nodes[parent.id],false);
            node.localPosition = part.pivot - (node.parent == root ? Vector3.zero : parent.pivot);
        }
        foreach (var pair in nodes)
        {
            var key = (source,pair.Key);
            if (!meshes.TryGetValue(key,out var mesh))
            {
                mesh = BlockModelMesh.Build(source,pair.Key,out _,source==model ? substances : null);
                if (mesh) mesh.hideFlags = HideFlags.HideAndDontSave;
                meshes.Add(key,mesh);
            }
            if (!mesh) continue;
            var surface = Child(pair.Value,mesh.name);
            surface.localPosition = -(source.GetPart(pair.Key)?.pivot ?? Vector3.zero);
            var filter=surface.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh=mesh;
            if(source==model) Surfaces[pair.Key]=filter;
            surface.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
        }
        foreach (var socket in source.attachments)
        {
            if (!nodes.TryGetValue(socket.partId,out var owner)) continue;
            var frame = Child(owner, socket.name);
            frames[socket] = frame;
            frame.localPosition = socket.position - (source.GetPart(socket.partId)?.pivot ?? Vector3.zero);
            frame.localRotation = Quaternion.Euler(socket.euler);
            if (!socket.Resolve(out var grip) || path.Contains(socket.mounted)) continue;
            var child = Child(frame, socket.mounted.name);
            if (grip != null)
            {
                child.localRotation = Quaternion.Inverse(Quaternion.Euler(grip.euler));
                child.localPosition = -(child.localRotation * grip.position);
            }
            Build(socket.mounted,child,path);
        }
        path.Remove(source);
    }

    public void Play(string clip)
    {
        frozen = false;
        layered = false;
        releaseTarget = timedReload = false;
        motion = model && !string.IsNullOrEmpty(clip) ? model.motions.Find(m => m.name == clip) : null;
        elapsed = 0;
        Running = motion != null;
        Apply();
        if (motion != null && Application.isPlaying)
            foreach (var e in motion.events) if (e.time == 0) Emit(e.name);
    }

    void Emit(string name)
    {
        if (UsesRig)
        {
            if (name == model.rig.releaseEvent) releaseTarget = true;
            if (name == model.rig.grabEvent) releaseTarget = false;
        }
        Marker?.Invoke(name);
    }

    public void PlayUpper(string clip)
    {
        if (!layered) { locomotion = motion; gaitTime = elapsed; }
        Play(clip);
        layered = UsesRig && motion != null;
        if (layered) Apply();
    }

    public void SetLocomotion(string clip)
    {
        if (layered && Running)
        {
            if (locomotion?.name != clip) { locomotion = model.motions.Find(m => m.name == clip); gaitTime = 0; }
            return;
        }
        if (layered && locomotion?.name == clip)
        {
            motion = locomotion;
            elapsed = gaitTime;
            Running = motion != null && (motion.loop || elapsed < motion.duration);
            layered = releaseTarget = false;
            Apply();
        }
        else if (CurrentClip != clip) Play(clip);
    }

    public void Recoil() { input.recoil = 1; }

    internal void React(Vector3 impulse)
    {
        impulse.y=0;
        input.flinch=Vector3.ClampMagnitude(input.flinch + transform.InverseTransformDirection(impulse)/3,1);
    }

    internal void CombatPose(Vector3 dodge,float windup,float thrust)
    {
        input.dodge=transform.InverseTransformDirection(dodge);
        input.windup=windup;
        input.thrust=thrust;
    }

    // В момент нажатия уже нужен новый угол, даже если ПКМ и выстрел
    // пришли одним кадром. Фаза ног при этом не продвигается второй раз.
    internal void PoseForShot(Vector3 direction)
    {
        input.pitch = Mathf.Asin(Mathf.Clamp(direction.y,-1,1))*Mathf.Rad2Deg;
        input.aim = 1;
        input.reload = input.insert = input.releaseWeight = input.recoil = 0;
        Apply();
    }

    // Перелом, клип и маркеры руки следуют за таймером оружия, в том числе
    // при смене скорости зарядки. Первые 7% цикла оставляем для отдачи.
    internal void SyncReload(float progress, float opening, float insert)
    {
        if (!UsesRig) return;
        input.reload = opening;
        input.insert = insert;
        if (!timedReload)
        {
            if (progress <= .07f || progress >= 1) return;
            var clip = model.motions.Find(m => m.name == model.reloadClip);
            if (clip == null || clip.loop) return;
            PlayUpper(clip.name);
            timedReload = true;
        }
        float target = Mathf.InverseLerp(.07f,1,progress) * motion.duration;
        float delta = Mathf.Max(0,target-elapsed);
        elapsed = motion.Advance(elapsed,delta,Emit);
        input.releaseWeight = Mathf.MoveTowards(input.releaseWeight,releaseTarget ? 1 : 0,delta*8);
        if (progress >= 1)
        {
            timedReload = Running = releaseTarget = false;
            input.releaseWeight = 0;
        }
    }

    internal float StepLength => Mathf.Max(.1f, model.rig.stride) * (cameraTarget ? 1.55f : 1);

    // Called while WorldController owns the world, before the next background simulation step.
    public void PrepareRig(float dt, Vector3 movement, bool grounded, bool aiming, float pitch,
        System.Func<Vector3,float> groundHeight, float kickWeight = 0, float climb = 0,
        float impact = 0, float verticalSpeed = 0, bool swimming = false)
    {
        playerDelta = dt;
        if (!UsesRig && geometry)
        {
            // У животных цельная модель. Смещаем только геометрию, сохраняя
            // физические границы и отталкивание от других существ.
            float reach = input.thrust - .48f*input.windup;
            var shift = Vector3.forward*(1.9f*reach) + input.flinch*.85f;
            shift.y = Mathf.Abs(reach)*.65f;
            geometry.localPosition = restOffset + shift*ModelUnit;
            geometry.localRotation = Quaternion.Euler(7*reach,0,-8*input.flinch.x);
        }
        if (!UsesRig || !geometry) return;
        var rig = model.rig;
        input.kickWeight = kickWeight;
        input.climb = climb;
        input.grounded = grounded;
        input.pitch = pitch;
        input.aim = Mathf.MoveTowards(input.aim, aiming ? 1 : 0, dt * 8);
        input.landing = Mathf.Max(impact, Mathf.MoveTowards(input.landing,0,dt*4.5f));
        input.air = Mathf.MoveTowards(input.air, !grounded && !swimming && climb<=0 ? 1 : 0,dt*10);
        input.rise = Mathf.InverseLerp(-5,5,verticalSpeed);
        var local = transform.InverseTransformDirection(movement);
        local.y = 0;
        float distance = local.magnitude / geometry.localScale.x;
        // Через ноль при развороте, чтобы стопы не менялись местами за один кадр.
        var gait = Vector3.MoveTowards(input.direction * input.speed,
            grounded && distance > .0001f ? local.normalized : Vector3.zero, dt * 14);
        input.speed = gait.magnitude;
        input.direction = gait.normalized;
        input.stepLength = StepLength;
        if (grounded) input.phase = Mathf.Repeat(input.phase + distance / (2 * input.stepLength),1);
        input.leftGround = SampleFoot(rig.leftLeg,true,groundHeight);
        input.rightGround = SampleFoot(rig.rightLeg,false,groundHeight);
    }

    float SampleFoot(BlockRig.Chain leg, bool left, System.Func<Vector3,float> height)
    {
        if (!input.grounded || height == null || !leg.Valid(model)) return 0;
        var foot = model.GetPart(leg.end).pivot + model.rig.Step(input,left);
        var point = transform.TransformPoint(restOffset + foot * geometry.localScale.x);
        float level = height(point);
        float delta = (level-transform.position.y)/geometry.localScale.x;
        return Mathf.Abs(delta) <= model.rig.probe + .0001f ? delta : float.NaN;
    }

    public void Apply()
    {
        angles.Clear();
        motion?.Sample(model,elapsed,angles);
        if (layered)
        {
            secondary.Clear();
            locomotion?.Sample(model,gaitTime,secondary);
            CopyLeg(model.rig.leftLeg);
            CopyLeg(model.rig.rightLeg);
        }
        input.weaponHidden = WeaponHidden;
        BodyDrop = UsesRig ? model.rig.Evaluate(model,angles,input) : 0;
        if (geometry) geometry.localPosition = restOffset +
            (Vector3.up*BodyDrop-Vector3.forward*input.setback)*geometry.localScale.x;
        foreach (var pair in joints)
            pair.Value.localRotation = angles.TryGetValue(pair.Key,out var a) ? Quaternion.Euler(a) : Quaternion.identity;
    }

    void CopyLeg(BlockRig.Chain leg)
    {
        if (!leg.Valid(model)) return;
        CopyJoint(leg.upper);
        CopyJoint(leg.middle);
        CopyJoint(leg.end);
    }

    void CopyJoint(int id)
    {
        secondary.TryGetValue(id,out var angle);
        angles[id] = angle;
    }

    public void Advance(float dt)
    {
        if (!timedReload) input.releaseWeight = Mathf.MoveTowards(input.releaseWeight,releaseTarget ? 1 : 0,dt*7);
        if (!Running) { if (UsesRig) Apply(); return; }
        var current = motion;
        var next = timedReload ? elapsed : current.Advance(elapsed, dt, Emit);
        if (layered && locomotion != null) gaitTime = locomotion.Advance(gaitTime,dt,Emit);
        if (motion != current) return;
        elapsed = next;
        Apply();
        if (!current.loop && elapsed >= current.duration) Running = false;
    }

    void Update()
    {
        if (refresh) Rebuild();
    }

    void LateUpdate()
    {
        if (!Application.isPlaying || !geometry || frozen) return;
        float dt = controlled ? playerDelta : Time.deltaTime;
        playerDelta = 0;
        input.time += dt;
        if (dt > 0) Advance(dt);
        Posed?.Invoke();
        input.flinch = Vector3.MoveTowards(input.flinch,Vector3.zero,dt*4.8f);
        if (UsesRig) input.recoil *= Mathf.Exp(-dt * 3 / Mathf.Max(.03f, model.rig.recovery));
    }
}
