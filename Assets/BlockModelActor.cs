using System;
using System.Collections.Generic;
using UnityEngine;

// Transient hierarchy: one transform and at most one mesh per rigid part.
// Model coordinates are converted to Unity units once, at the root.
[ExecuteAlways, DisallowMultipleComponent]
public class BlockModelActor : MonoBehaviour
{
    public BlockModel model;
    internal GrowthBody growthBody;
    internal GrowthMotor growthMotor;
    GrowthMotion growthMotion;
    internal GrowthMotion BalanceMotion=>growthMotion;
    internal bool CanReleaseSupport(GrowthMotor motor)=>growthMotion==null || growthMotion.CanRelease(motor);
    internal GrowthContact grown;
    [Min(.00001f)] public float cellSize = .25f;
    public string startClip;
    public bool fitPlayer;
    internal bool cameraTarget, controlled;
    public event Action<string> Marker;
    public string CurrentClip => motion?.name;
    public bool Running { get; private set; }
    bool frozen;
    readonly Dictionary<int,Quaternion> lastPose=new();
    float poseInterval;

    // Угловая скорость до выключения анимации. Пересчёт прицела без
    // продвижения времени не должен стирать последнюю фазу движения.
    internal Vector3 Spin(int id)
    {
        if(poseInterval<=0 || !lastPose.TryGetValue(id,out var before))return default;
        var q=Joint(id).localRotation*Quaternion.Inverse(before);
        q.ToAngleAxis(out float angle,out var axis);
        return angle<.001f?default:axis*Mathf.Clamp(Mathf.DeltaAngle(0,angle)*Mathf.Deg2Rad/poseInterval,-9,9);
    }

    internal void BeginFall()
    {
        if(!geometry)return;
        frozen=true;
        Running=false;
        advancedForWeapon=false;
        playerDelta=0;
    }

    internal void ResetReactions()
    {
        if(woundPart!=0 && material)material.SetVector(HeroWound,Vector4.zero);
        woundPart=0;
        input.hit=default;
        impactMotion=default;
        limpLeft=limpRight=0;
        lastPose.Clear();
        poseInterval=0;
        if(!frozen)return;
        input=default;
        growthMotion?.Reset();
        recoverTime=landingPeak=0;
        previousForward=default;
        wasGrounded=layered=advancedForWeapon=false;
        interrupted.Clear();
        if(geometry)geometry.SetLocalPositionAndRotation(restOffset,Quaternion.identity);
        Play(model.idleClip);
    }

    internal bool gameSkin;
    internal ActorMaterials substances;
    internal TissueBody tissue;
    internal readonly Dictionary<int,MeshFilter> Surfaces=new();

    internal void RefreshMaterial(int part)
    {
        if(!Surfaces.TryGetValue(part,out var surface) || !surface) return;
        if(tissue!=null && tissue.parts.TryGetValue(part,out var grid))
        {
            for(int k=0;k<grid.pages.Length;k++)if(grid.pages[k]!=null)grid.dirty.Add(k);
            RefreshWound(grid);
            return;
        }
        var mesh=BlockModelMesh.Build(model,part,out _,substances,game:gameSkin);
        ReplaceMesh(part,surface,mesh);
    }

    internal void RefreshWound(TissueBody.Grid grid)
    {
        if(!Surfaces.TryGetValue(grid.id,out var surface) || !surface || !surface.sharedMesh)return;
        if(!grid.Available){surface.gameObject.SetActive(false);return;}
        if(grid.dirty.Count==0)return;
        var mesh=ResidentSurface.Patch(model,grid,surface.sharedMesh,substances);
        ReplaceMesh(grid.id,surface,mesh);
    }

    internal void ReplaceMesh(int part,MeshFilter surface,Mesh mesh)
    {
        if(!mesh)return;
        mesh.hideFlags=HideFlags.HideAndDontSave;
        // Общую сетку оружия или вида животного освобождает поселение.
        // При индивидуальной замене материала создаём собственную копию.
        if(meshes.TryGetValue((model,part),out var owned)) Free(owned);
        meshes[(model,part)]=surface.sharedMesh=mesh;
        if(surface.TryGetComponent<SkinnedMeshRenderer>(out var skin))SetSkin(skin,mesh);
    }

    Transform geometry;
    // Иерархия нужна оружию, ранениям и портрету F8 даже вне обзора героя.
    readonly List<Renderer> renderers=new();
    internal IReadOnlyList<Renderer> Parts=>renderers;
    internal bool GeometryHidden { get; private set; }

    internal bool EyeView { get; private set; }
    static readonly int HeroWound=Shader.PropertyToID("_HeroWound");
    int woundPart;
    Vector3 woundLocal;
    float woundStrength;

    // У героя остаётся обычное здоровье. След на одежде следует за суставом,
    // даже если контакт с капсулой зарегистрирован раньше контакта с тканью.
    internal void MarkWound(int part,Vector3 point,Vector3 direction,float loss)
    {
        if(!cameraTarget || part==0 || loss<=0 || !material ||
            !Surfaces.TryGetValue(part,out var surface) || !surface || !surface.sharedMesh)return;
        var inv=surface.transform.worldToLocalMatrix;
        var bounds=surface.sharedMesh.bounds;
        var ray=new Ray(inv.MultiplyPoint3x4(point-direction.normalized*ModelUnit),inv.MultiplyVector(direction));
        var contact=bounds.IntersectRay(ray,out float t) ? ray.GetPoint(t) : bounds.ClosestPoint(inv.MultiplyPoint3x4(point));
        woundPart=part;
        woundLocal=Joint(part).InverseTransformPoint(surface.transform.TransformPoint(contact));
        woundStrength=Mathf.Clamp(loss*.11f,.35f,1);
        UpdateWound();
    }

    void UpdateWound()
    {
        var p=Joint(woundPart).TransformPoint(woundLocal);
        material.SetVector(HeroWound,new Vector4(p.x,p.y,p.z,woundStrength));
    }
    List<(Renderer part,UnityEngine.Rendering.ShadowCastingMode mode)> eyeParts;
    internal void LookDown(float amount,bool aiming)
    {
        input.lookDown=amount;
        input.carry=aiming ? 0 : Mathf.Max(amount,input.kickWeight);
    }

    // Отдельно от видимости NPC. Вся геометрия скелета остаётся доступна оружию и теням.
    internal void SetEyeView(bool enabled)
    {
        EyeView=enabled;
        if(!enabled)input.lookDown=input.carry=0;
        if(!enabled)
        {
            if(eyeParts!=null)
                foreach(var (part,mode) in eyeParts)if(part)part.shadowCastingMode=mode;
            eyeParts?.Clear();
            return;
        }
        if(!UsesRig || !joints.TryGetValue(model.rig.head,out var head))return;
        eyeParts??=new();
        if(eyeParts.Count!=0)return;
        foreach(var r in renderers)
            if(r && r.transform.IsChildOf(head))
            {
                eyeParts.Add((r,r.shadowCastingMode));
                r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            }
    }

    internal void HideGeometry(bool hidden)
    {
        if(GeometryHidden==hidden) return;
        GeometryHidden=hidden;
        foreach(var renderer in renderers)
        {
            renderer.forceRenderingOff=hidden;
            // Keep the hierarchy for simulation, but remove hidden skins from
            // renderer updates (including skinning and shadow culling).
            if(gameSkin)renderer.enabled=!hidden;
        }
    }

    Material material;
    // Village actors carry colour, tissue and garment data on their meshes.
    // Only the camera target needs a separate _KeepInView material.
    static Material villageMaterial;
    static int villageUsers;
    bool sharedMaterial;
    readonly Dictionary<int,Transform> joints = new Dictionary<int,Transform>();
    internal Transform Joint(int id)=>joints.TryGetValue(id,out var node)?node:geometry;
    readonly Dictionary<BlockModel.Attachment,Transform> frames = new Dictionary<BlockModel.Attachment,Transform>();
    public Transform Frame(BlockModel.Attachment point)
        => point != null && frames.TryGetValue(point, out var frame) ? frame : null;
    public event Action Posed;
    bool weaponHidden;
    public bool WeaponHidden
    {
        get=>weaponHidden;
        set
        {
            if(weaponHidden==value)return;
            if(UsesRig && !model.rig.Animal && previousForward!=default) CapturePose(true);
            weaponHidden=value;
        }
    }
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
    bool advancedForWeapon;
    BlockRig.Input input;
    ImpactMotion impactMotion;
    float limpLeft,limpRight;
    float blendTime, blendDuration, landingPeak;
    Vector3 previousForward;
    float previousY;
    bool wasGrounded;
    readonly Dictionary<int,Vector3> blendFrom = new();
    readonly Dictionary<int,Quaternion> interrupted = new();
    float recoverTime;

    // У оружия и перелезания меняется сам способ расчёта рук, а не только клип.
    // При прерывании сохраняем фактические повороты после решения суставов.
    void CapturePose(bool upperOnly)
    {
        interrupted.Clear();
        foreach(var pair in joints)
            if(!upperOnly || !model.rig.IsLeg(pair.Key))
                interrupted.Add(pair.Key,pair.Value.localRotation);
        recoverTime=.15f;
    }
    readonly Dictionary<int,Vector3> secondary = new Dictionary<int,Vector3>();
    public float BodyDrop { get; private set; }
    public bool UsesRig => model && model.rig != null && model.rig.enabled;
    public float ModelUnit => geometry ? geometry.localScale.x : cellSize;

    internal void CoverPose(bool hiding,float dt)
    {
        input.cover=Mathf.MoveTowards(input.cover,hiding?1:0,dt*(hiding?4:7));
    }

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
        // Resident coordinates and sizes are exact sixteenths. Accumulate
        // their extrema directly, including internal cells and detached limbs.
        if(source.residentGrid)
        {
            var low=source.blocks[0].min;
            var high=low;
            foreach(var b in source.blocks)
            {
                float d=b.Size;
                var p=b.min;
                if(p.x<low.x)low.x=p.x;
                if(p.y<low.y)low.y=p.y;
                if(p.z<low.z)low.z=p.z;
                if(p.x+d>high.x)high.x=p.x+d;
                if(p.y+d>high.y)high.y=p.y+d;
                if(p.z+d>high.z)high.z=p.z+d;
            }
            var extent=new Bounds();
            extent.SetMinMax(low,high);
            return extent;
        }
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

    void Release(bool keepMotion=false)
    {
        if (geometry) { geometry.gameObject.SetActive(false); Free(geometry.gameObject); }
        foreach (var mesh in meshes.Values) Free(mesh);
        if(sharedMaterial)
        {
            sharedMaterial=false;
            if(--villageUsers==0){Free(villageMaterial);villageMaterial=null;}
        }
        else Free(material);
        material=null;
        meshes.Clear();
        renderers.Clear();
        eyeParts?.Clear();
        tissue?.ClearVolumes();
        Surfaces.Clear();
        joints.Clear();
        lastPose.Clear();
        poseInterval=0;
        frames.Clear();
        motion = null;
        input = default;
        if(!keepMotion)growthMotion?.Reset();
        impactMotion=default;
        limpLeft=limpRight=0;
        blendTime = blendDuration = landingPeak = 0;
        previousForward = default;
        wasGrounded = false;
        blendFrom.Clear();
        interrupted.Clear();
        recoverTime=0;
        releaseTarget = timedReload = false;
        playerDelta = 0;
        layered = false;
        locomotion = null;
        BodyDrop = 0;
        Running = false;
    }

    // Передаём только собственные поверхности модели. Навесное оружие
    // при следующем входе в окно может быть уже другим.
    internal void TransferSurface(int id,Dictionary<int,Mesh> next)
    {
        if(!Surfaces.TryGetValue(id,out var part) || !part || !part.sharedMesh ||
            !meshes.Remove((model,id)))return;
        next.Add(id,part.sharedMesh);
        if(part.TryGetComponent<SkinnedMeshRenderer>(out var skin))skin.sharedMesh=null;
        part.sharedMesh=null;
    }

    internal Dictionary<int,Mesh> TakeSurfaces()
    {
        var result=new Dictionary<int,Mesh>(Surfaces.Count);
        foreach(var pair in Surfaces)TransferSurface(pair.Key,result);
        return result;
    }

    public void Rebuild() => Rebuild(null,null,false);

    internal void ChangeAppearance(BlockModel next,Dictionary<int,Mesh> prepared=null)
    {
        var current=input;
        var reaction=impactMotion;
        var forward=previousForward;
        bool keep=UsesRig && next && next.rig?.enabled==true && model.rig.animal==next.rig.animal;
        var rotations=keep?new Dictionary<int,Quaternion>(joints.Count):null;
        if(keep)foreach(var pair in joints)rotations.Add(pair.Key,pair.Value.localRotation);
        model=next;
        Rebuild(prepared,null,false,keep);
        if(!keep)return;
        input=current;
        impactMotion=reaction;
        input.reload=input.releaseWeight=input.insert=0;
        previousForward=forward;
        foreach(var pair in rotations)interrupted.Add(pair.Key,pair.Value);
        recoverTime=.15f;
        Apply();
    }

    internal void Rebuild(Dictionary<int,Mesh> saved,Dictionary<(BlockModel,int),Mesh> shared,bool shareModel,bool keepMotion=false)
    {
        refresh = false;
        Release(keepMotion);
        tissue=null;
        if (!model) return;
        if(saved!=null)
            foreach(var pair in saved) meshes.Add((model,pair.Key),pair.Value);
        bool share=gameSkin && !cameraTarget && Application.isPlaying;
        if(share && villageMaterial)material=villageMaterial;
        else
        {
            Shader shader=Resources.Load<Shader>("BlockSurface");
            if(!shader){Debug.LogError("Не найден BlockSurface",this);return;}
            material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            if(cameraTarget)material.SetFloat("_KeepInView",1);
        }
        if(share){villageMaterial=material;villageUsers++;sharedMaterial=true;}
        geometry = Child(transform, "Block geometry");
        var bounds = fitPlayer ? ModelBounds(model) : default;
        float scale = cellSize;
        if (fitPlayer && bounds.size.y > 0) scale *= 12f / bounds.size.y;
        geometry.localScale = Vector3.one * scale;
        if (fitPlayer)
            geometry.localPosition = -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) * scale;
        restOffset = geometry.localPosition;
        Build(model, geometry, new HashSet<BlockModel>(),shared,shareModel);
        if(EyeView)SetEyeView(true);
        Play(startClip);
    }

    static void SetSkin(SkinnedMeshRenderer skin,Mesh mesh)
    {
        skin.sharedMesh=mesh;
        var bounds=mesh.bounds;
        bounds.Expand(1.6f);
        skin.localBounds=bounds;
    }

    void Build(BlockModel source, Transform root, HashSet<BlockModel> path,
        Dictionary<(BlockModel,int),Mesh> shared,bool shareModel)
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
        var cache=shared!=null && (source!=model || shareModel) ? shared : meshes;
        var groups=source.residentGrid && !cache.ContainsKey((source,0)) ? ResidentSurface.Group(source) : null;
        foreach (var pair in nodes)
        {
            var key = (source,pair.Key);
            if (!cache.TryGetValue(key,out var mesh))
            {
                var group=groups!=null && (uint)pair.Key<groups.Length ? groups[pair.Key] : null;
                mesh = BlockModelMesh.Build(source,pair.Key,out _,source==model ? substances : null,group,gameSkin && source==model);
                if (mesh) mesh.hideFlags = HideFlags.HideAndDontSave;
                cache.Add(key,mesh);
            }
            if (!mesh) continue;
            var surface = Child(pair.Value,mesh.name);
            surface.localPosition = -(source.GetPart(pair.Key)?.pivot ?? Vector3.zero);
            var filter=surface.gameObject.AddComponent<MeshFilter>();
            filter.sharedMesh=mesh;
            if(source==model) Surfaces[pair.Key]=filter;
            Renderer renderer;
            if(source.anatomyShell && mesh.bindposeCount==3)
            {
                ResidentSurface.Neighbours(source,pair.Key,out var parent,out var child);
                var skin=surface.gameObject.AddComponent<SkinnedMeshRenderer>();
                skin.rootBone=surface;
                skin.bones=new[]{pair.Value,parent==null?pair.Value:nodes[parent.id],child==null?pair.Value:nodes[child.id]};
                skin.quality=SkinQuality.Bone2;
                SetSkin(skin,mesh);
                renderer=skin;
            }
            else renderer=surface.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.forceRenderingOff=GeometryHidden;
            if(gameSkin && GeometryHidden)renderer.enabled=false;
            renderers.Add(renderer);
        }
        foreach (var socket in source.attachments)
        {
            if (!nodes.TryGetValue(socket.partId,out var owner)) continue;
            var frame = Child(owner, socket.name);
            frames[socket] = frame;
            frame.localPosition = socket.position - (source.GetPart(socket.partId)?.pivot ?? Vector3.zero);
            frame.localRotation = Quaternion.Euler(socket.euler);
            BuildMount(socket,frame,path,shared,shareModel);
        }
        path.Remove(source);
    }

    void BuildMount(BlockModel.Attachment socket,Transform frame,HashSet<BlockModel> path,
        Dictionary<(BlockModel,int),Mesh> shared,bool shareModel)
    {
        if(!socket.Resolve(out var grip) || path.Contains(socket.mounted))return;
        var child=Child(frame,socket.mounted.name);
        child.localScale=Vector3.one*socket.MountScale;
        if(grip!=null)
        {
            child.localRotation=Quaternion.Inverse(Quaternion.Euler(grip.euler));
            child.localPosition=-(child.localRotation*grip.position)*socket.MountScale;
        }
        Build(socket.mounted,child,path,shared,shareModel);
    }

    // Only the equipment subtree changes. Body meshes (including pending
    // wound patches), joint transforms and tissue contacts keep their identity.
    internal bool Remount(BlockModel.Attachment socket,Dictionary<(BlockModel,int),Mesh> shared)
    {
        var frame=Frame(socket);
        if(!frame || !joints.TryGetValue(socket.partId,out var owner))return false;
        if(frame.childCount>0)
        {
            var removed=new List<BlockModel.Attachment>();
            foreach(var pair in frames)
                if(pair.Key!=socket && pair.Value.IsChildOf(frame))removed.Add(pair.Key);
            foreach(var key in removed)frames.Remove(key);
            for(int i=renderers.Count-1;i>=0;i--)
                if(renderers[i].transform.IsChildOf(frame))renderers.RemoveAt(i);
            for(int i=frame.childCount-1;i>=0;i--)
            {
                var old=frame.GetChild(i);
                old.gameObject.SetActive(false);
                old.SetParent(null,false);
                Free(old.gameObject);
            }
        }
        frame.SetParent(owner,false);
        frame.SetLocalPositionAndRotation(socket.position-(model.GetPart(socket.partId)?.pivot??Vector3.zero),
            Quaternion.Euler(socket.euler));
        BuildMount(socket,frame,new HashSet<BlockModel>{model},shared,false);
        input.reload=input.releaseWeight=input.insert=0;
        return true;
    }

    public void Play(string clip)
    {
        blendDuration=0;
        StartClip(FindClip(clip),false);
    }

    BlockMotion FindClip(string name)
    {
        if(model && !string.IsNullOrEmpty(name))
            foreach(var clip in model.motions)if(clip.name==name)return clip;
        return null;
    }

    void StartClip(BlockMotion clip,bool upper)
    {
        frozen = false;
        releaseTarget = timedReload = false;
        motion = clip;
        elapsed = 0;
        Running = motion != null;
        layered = upper && UsesRig && Running;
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
        CrossFade(.085f);
        if (!layered) { locomotion = motion; gaitTime = elapsed; }
        StartClip(FindClip(clip),true);
    }

    public void SetLocomotion(string clip)
    {
        if(!model || model.rig?.Animal==true) return;
        var target=FindClip(clip)??FindClip(model.idleClip);
        if (layered && Running)
        {
            if (locomotion!=target) { locomotion=target; gaitTime=0; }
            return;
        }
        if (layered && locomotion==target)
        {
            CrossFade(.14f);
            motion = locomotion;
            elapsed = gaitTime;
            Running = motion != null && (motion.loop || elapsed < motion.duration);
            layered = releaseTarget = false;
            Apply();
        }
        else if (motion!=target)
        {
            CrossFade(clip==model.jumpClip?.11f:.17f);
            StartClip(target,false);
        }
    }

    // Берём уже смешанную позу, даже если предыдущий переход ещё не закончен.
    // Решатель стоп и оружия применяется один раз, после смешивания клипов.
    void CrossFade(float duration)
    {
        SampleClips();
        blendFrom.Clear();
        foreach(var pair in angles) blendFrom.Add(pair.Key,pair.Value);
        blendTime=0;
        blendDuration=duration;
    }

    public void Recoil(float strength=1) { input.recoil = strength; }

    internal void SightAt(Vector3? world)
    {
        input.sight=world.HasValue ? (transform.InverseTransformPoint(world.Value)-restOffset)/ModelUnit : (Vector3?)null;
    }

    // Контакт происходит до следующего кадра отрисовки. Проверяем пик
    // выпада на тех же опорах, не продвигая шаг и не меняя словарь рендера.
    [System.ThreadStatic] static Dictionary<int,Vector3> contactAngles;
    internal bool StrikeTouches(Vector3 point,Bounds target,float extra)
    {
        if(growthBody==null || growthMotor==null || !model || model.rig==null)return false;
        var world=transform.localToWorldMatrix*Matrix4x4.TRS(restOffset,Quaternion.identity,Vector3.one*ModelUnit);
        var motion=growthMotion??=new GrowthMotion();
        var previous=motion.strikeTarget;
        motion.strikeTarget=world.inverse.MultiplyPoint3x4(point);
        var pose=input;
        pose.thrust=1;pose.windup=0;
        var buffer=contactAngles??=new();
        buffer.Clear();
        Vector3 offset;
        try{motion.Evaluate(model,growthBody,growthMotor,pose,buffer,out offset,sampleOnly:true);}
        finally{motion.strikeTarget=previous;}
        var root=Matrix4x4.TRS(offset,growthMotor.Pose,Vector3.one);
        if(!motion.TryStrikeContact(out var center,out var extents,model,buffer,root,growthMotor))return false;
        // Проверяем объём самой кисти, жала или обеих челюстей.
        Vector3 e=target.extents;
        var inverse=world.inverse;
        Vector3 x=inverse.MultiplyVector(Vector3.right*e.x);
        Vector3 y=inverse.MultiplyVector(Vector3.up*e.y);
        Vector3 z=inverse.MultiplyVector(Vector3.forward*e.z);
        var box=new Bounds(center,2*(extents+Abs(x)+Abs(y)+Abs(z)));
        float radius=extra/ModelUnit;
        return box.SqrDistance(inverse.MultiplyPoint3x4(target.center))<=radius*radius;

        static Vector3 Abs(Vector3 v)=>new(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z));
    }

    internal float Support=>growthBody!=null && growthMotion!=null ? growthMotion.Support :
        tissue!=null && !tissue.CanWalk?.35f:1-.26f*input.speed;

    internal void React(int part,Vector3 direction,Vector3 point,float radius,float loss,float push)
    {
        var local=transform.InverseTransformDirection(direction);
        var offset=point==default?default:transform.InverseTransformPoint(point);
        float impulse=ImpactMotion.Strength(loss,push);
        impactMotion.Transfer(this,part,point,direction,impulse);
        if(growthBody!=null && part>=32)
        {
            var contact=point==default?default:(offset-restOffset)/ModelUnit;
            (growthMotion??=new GrowthMotion()).Strike(growthBody,part,local,contact,impulse);
        }
        var center=growthMotion?.MassCenter??default;
        if(point!=default && growthBody!=null && center!=default)offset-=restOffset+center*ModelUnit;
        impactMotion.Strike(model.rig,part,local,offset/Mathf.Max(.01f,radius),loss,push,growthBody);
    }

    internal void PlayerPose(float crouch,float drop,Vector3 wall,float shoulder,float kickSlope)
    {
        input.crouch=crouch;
        input.tuck=0;
        input.crouchDrop=drop/ModelUnit;
        input.wall=transform.InverseTransformDirection(wall);
        input.shoulder=shoulder;
        input.kickSlope=kickSlope;
    }

    Vector3? strikePoint;
    internal void CombatPose(Vector3 dodge,float windup,float thrust,Vector3? aim=null)
    {
        strikePoint=aim;
        input.dodge=transform.InverseTransformDirection(dodge);
        input.windup=windup;
        input.thrust=thrust;
    }

    // В момент нажатия уже нужен новый угол, даже если ПКМ и выстрел
    // пришли одним кадром. Фаза ног при этом не продвигается второй раз.
    internal void PoseForShot(Vector3 direction)
    {
        recoverTime=0;
        input.carry=0;
        input.tuck=0;
        input.pitch = Mathf.Asin(Mathf.Clamp(direction.y,-1,1))*Mathf.Rad2Deg;
        input.aim = 1;
        input.reload = input.insert = input.releaseWeight = input.recoil = 0;
        ApplyForShot();
    }

    internal void ApplyForShot()
    {
        input.firing=true;
        try { Apply(); }
        finally { input.firing=false; }
    }

    // Проверка оружия читает мир только в Update, до фонового тика.
    // Сохраняем именно проверенную позу для LateUpdate и вспышек.
    internal void AdvanceForWeapon(float dt)
    {
        input.tuck=0;
        Advance(dt);
        advancedForWeapon=true;
    }

    internal void TuckWeapon(float amount)
    {
        input.tuck=amount;
        Apply();
    }

    // Перелом, клип и маркеры руки следуют за таймером оружия, в том числе
    // при смене скорости зарядки. Первые 7% цикла оставляем для отдачи.
    internal void SyncReload(float progress, float opening, float insert,int side=0)
    {
        if (!UsesRig) return;
        input.reload = opening;
        input.insert = insert;
        input.feedSide=side;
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

    internal float StepLength => model.rig.StepLength(input,cameraTarget);
    internal float GaitDip=>input.grounded && input.climb<=0 ?
        (.5f+.5f*Mathf.Cos(4*Mathf.PI*input.phase))*Mathf.Clamp01(input.speed)*(1-input.air)*(1-input.swim) : 0;

    // Called while WorldController owns the world, before the next background simulation step.
    public void PrepareRig(float dt, Vector3 movement, bool grounded, bool aiming, float pitch,
        System.Func<Vector3,float> groundHeight, float kickWeight = 0, float climb = 0,
        float impact = 0, float verticalSpeed = 0, bool swimming = false,float wallStep=0,float walkSpeed=5)
    {
        playerDelta = dt;
        if(!UsesRig && geometry) SimplePose();
        if (!UsesRig || !geometry) return;
        var rig=model.rig;
        bool flying=rig.animal==Species.Crow;
        bool feet=grounded && !flying;
        float unit=ModelUnit;
        var fwd=transform.forward;
        fwd.y=0;
        bool first=previousForward==default;
        float turn=first || dt<=0 ? 0 : Mathf.Clamp(Vector3.SignedAngle(previousForward,fwd,Vector3.up)/(310*dt),-1,1);
        input.turn=Mathf.Lerp(input.turn,turn,1-Mathf.Exp(-13*dt));
        previousForward=fwd;
        input.stepOffset*=Mathf.Exp(-18*dt);
        if(wasGrounded && feet)
        {
            float change=(transform.position.y-previousY)/unit;
            if(Mathf.Abs(change)<=2*rig.probe)input.stepOffset=Mathf.Clamp(input.stepOffset-change,-rig.probe,rig.probe);
        }
        previousY=transform.position.y;
        wasGrounded=feet;
        input.kickWeight=kickWeight;
        if(input.climb>0 && input.climb<.95f && climb<=0)CapturePose(false);
        recoverTime=Mathf.Max(0,recoverTime-dt);
        input.climb=climb;
        input.wallStep=wallStep;
        input.pitch=pitch;
        input.aim=Mathf.MoveTowards(input.aim,aiming?1:0,dt*8);
        landingPeak=Mathf.Max(impact,landingPeak-dt*4.2f);
        input.landing=Mathf.MoveTowards(input.landing,landingPeak,dt*12);
        input.air=Mathf.MoveTowards(input.air,!grounded && !swimming && climb<=0 && !flying?1:0,dt*8);
        input.swim=Mathf.MoveTowards(input.swim,swimming?1:0,dt*5);
        // Переход на воздушную позу идёт поверх последней наземной опоры.
        input.grounded=feet || input.air<1 && input.swim<1 && !flying;
        if(!grounded)input.rise=Mathf.Lerp(input.rise,Mathf.InverseLerp(-5,5,verticalSpeed),1-Mathf.Exp(-22*dt));
        float? playerSprint=cameraTarget?Mathf.InverseLerp(1.03f,1.58f,movement.magnitude/Mathf.Max(.001f,dt*walkSpeed)):null;
        rig.AdvanceGait(ref input,dt,transform.InverseTransformVector(movement),unit,feet,playerSprint);
        input.unsupported=0;
        if(!flying)
        {
            input.leftGround=SampleFoot(rig.leftLeg,false,true,input.leftGround);
            input.rightGround=SampleFoot(rig.rightLeg,false,false,input.rightGround);
            if(rig.Animal && !AnimalModel.Bird(rig.animal))
            {
                input.frontLeftGround=SampleFoot(rig.leftArm,true,true,input.frontLeftGround);
                input.frontRightGround=SampleFoot(rig.rightArm,true,false,input.frontRightGround);
            }
        }
        if(growthBody!=null && growthMotor!=null)
        {
            var world=transform.localToWorldMatrix*Matrix4x4.TRS(restOffset,Quaternion.identity,Vector3.one*unit);
            growthMotion??=new GrowthMotion();
            growthMotion.strikeTarget=strikePoint.HasValue?world.inverse.MultiplyPoint3x4(strikePoint.Value):null;
            growthMotion.Prepare(growthBody,growthMotor,rig,input,dt,world,groundHeight);
        }

        float SampleFoot(BlockRig.Chain leg,bool front,bool left,float current)
        {
            if(growthBody!=null && GrowthMotion.Rotated(growthMotor))return 0;
            float goal=0;
            if(feet && groundHeight!=null && leg.Valid(model))
            {
                var step=rig.Animal?AnimalRig.Step(rig,input,front,left,out _):rig.Step(input,left);
                var foot=model.GetPart(leg.end).pivot+step;
                var point=transform.TransformPoint(restOffset+foot*unit);
                float diff=(groundHeight(point)-transform.position.y)/unit;
                if(Mathf.Abs(diff)<=rig.probe+.0001f)goal=diff;
                else if(leg.end<32)input.unsupported|=1<<leg.end;
            }
            // За краем ступени убираем поправку постепенно, не выключая всю ногу.
            return first?goal:Mathf.Lerp(current,goal,1-Mathf.Exp(-23*dt));
        }
    }

    internal void AnimalAction(bool charge,bool dive,float dt)
    {
        input.charge=Mathf.MoveTowards(input.charge,charge?1:0,dt*5);
        input.dive=Mathf.MoveTowards(input.dive,dive?1:0,dt*7);
    }

    internal void SeedPose(int id)
    {
        input.time=Mathf.Repeat(id*.7341f,41);
        input.phase=Mathf.Repeat(id*.618034f,1);
    }

    void SampleClips()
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
        if(blendTime>=blendDuration) return;
        float weight=Mathf.SmoothStep(0,1,blendTime/blendDuration);
        foreach(var part in model.parts)
        {
            bool a=blendFrom.TryGetValue(part.id,out var start);
            bool b=angles.TryGetValue(part.id,out var end);
            if(a || b) angles[part.id]=part.Limit(Vector3.Lerp(start,end,weight));
        }
    }

    void SimplePose()
    {
        tissue?.PoseChanged();grown?.PoseChanged();
        float reach=input.thrust-.48f*input.windup;
        geometry.localPosition=restOffset+(Vector3.forward*(1.9f*reach)+input.hit.shift+
            Vector3.up*(Mathf.Abs(reach)*.65f))*ModelUnit;
        geometry.localRotation=Quaternion.Euler(Vector3.right*(7*reach)+input.hit.torso*.55f);
    }

    public void Apply()
    {
        BeginPose();
        EvaluatePose(UsesRig);
        CommitPose();
    }

    void BeginPose()
    {
        tissue?.PoseChanged();grown?.PoseChanged();
        SampleClips();
        input.weaponHidden = WeaponHidden;
        input.flinch=input.firing ? 0 : cameraTarget ? .28f : 1;
        input.singleHand=tissue!=null && tissue.human && tissue.Hands<2;
        input.leftStrike=input.singleHand && tissue.Hand==12;
    }

    Vector3 poseOffset;
    bool posedGrowth;

    // На рабочем потоке только математика и собственный словарь углов.
    // Модели и клипы не редактируются, пока группа вычисляет позы.
    internal void EvaluatePose(bool rig)
    {
        posedGrowth=rig && growthBody!=null && growthMotor!=null;
        if(posedGrowth)
            BodyDrop=(growthMotion??=new GrowthMotion()).Evaluate(model,growthBody,growthMotor,input,angles,out poseOffset);
        else
            BodyDrop=rig ? model.rig.Evaluate(model,angles,input) : 0;
    }

    internal void CommitPose()
    {
        if(geometry && posedGrowth)
            geometry.SetLocalPositionAndRotation(restOffset+poseOffset*ModelUnit,growthMotor.Pose);
        else if(geometry && UsesRig)
        {
            float scale=model.rig.Animal?model.rig.stride*.48f:1;
            float reach=model.rig.Animal?AnimalRig.Reach(model.rig,input):0;
            geometry.localPosition=restOffset+(Vector3.up*BodyDrop+
                Vector3.forward*(reach-input.setback-.48f*input.recoil)+input.hit.shift*scale)*ModelUnit;
        }
        if(!posedGrowth && geometry && tissue!=null && tissue.human && !tissue.CanWalk && tissue.Alive &&
            tissue.parts.TryGetValue(14,out var torso))
        {
            // Centre the prone torso on the controller. Even a motionless
            // survivor can still aim if a grip remains.
            var bounds=torso.bounds;
            var pose=Quaternion.Euler(84,0,0);
            var centre=pose*bounds.center;
            var shift=new Vector3(0,bounds.extents.z+.22f,-centre.z)-Vector3.up*centre.y;
            geometry.SetLocalPositionAndRotation(restOffset+shift*ModelUnit,pose);
            angles[5]=new Vector3(-62,0,0);
            if(input.weaponHidden && tissue.Pulls>0 && input.windup==0 && input.thrust==0)
            {
                float stroke=22*Mathf.Sin(input.phase*2*Mathf.PI)*Mathf.Clamp01(input.speed);
                angles[3]=new Vector3(-128+stroke,0,-18);
                angles[4]=new Vector3(-128-stroke,0,18);
                angles[10]=new Vector3(-52-stroke,0,0);
                angles[11]=new Vector3(-52+stroke,0,0);
            }
        }
        if(UsesRig)
        {
            if(limpLeft>0 && (!posedGrowth || growthMotor.SupportFor(growthBody,10)==0))
                LimpArm(model.rig.leftArm,-1,limpLeft);
            if(limpRight>0 && (!posedGrowth || growthMotor.SupportFor(growthBody,11)==0))
                LimpArm(model.rig.rightArm,1,limpRight);
            impactMotion.Deflect(model,angles,input.weaponHidden);
        }
        float weight=Mathf.SmoothStep(0,1,recoverTime/.15f);
        foreach (var pair in joints)
        {
            var target=angles.TryGetValue(pair.Key,out var a)?Quaternion.Euler(a):Quaternion.identity;
            pair.Value.localRotation=weight>0 && interrupted.TryGetValue(pair.Key,out var from)?
                Quaternion.Slerp(target,from,weight):target;
        }
        if(woundPart!=0 && material && geometry)UpdateWound();
    }

    // Потеря опоры кисти не всегда приводит к отрыву. Свободное
    // предплечье провисает, шаг слегка раскачивает его от плеча.
    void LimpArm(BlockRig.Chain arm,float side,float weight)
    {
        float swing=Mathf.Sin(input.phase*2*Mathf.PI-.8f)*input.speed*side;
        BlockRig.Bend(model,angles,arm,6+9*swing,-14-6*swing,28+7*swing,weight);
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
        if(frozen)return;
        long start=PerfStats.Now();
        AdvancePose(dt);
        PerfStats.advanceTicks+=PerfStats.Now()-start;
        PerfStats.poses++;
    }

    internal VillagePopulation poseGroup;
    internal bool CanBatch => controlled && playerDelta>0 && !advancedForWeapon && !frozen &&
        isActiveAndEnabled && geometry && UsesRig && Marker==null && Posed==null && !refresh;

    internal void BeginBatch()
    {
        AdvancePose(playerDelta,true);
        advancedForWeapon=true; // LateUpdate оставляет затухание отдачи, без второго Advance.
    }

    void AdvancePose(float dt,bool batch=false)
    {
        if(UsesRig && tissue!=null && tissue.human && tissue.Alive && tissue.CanWalk && tissue.Hands<2)
        {
            limpLeft=Mathf.MoveTowards(limpLeft,tissue.CanHold(12)?0:1,dt*5);
            limpRight=Mathf.MoveTowards(limpRight,tissue.CanHold(13)?0:1,dt*5);
        }
        else limpLeft=limpRight=0;
        if(dt>0 && UsesRig)
        {
            poseInterval=dt;
            foreach(var pair in joints)lastPose[pair.Key]=pair.Value.localRotation;
        }
        if(impactMotion.Active)
        {
            input.hit=impactMotion.Advance(dt);
            if(!UsesRig && geometry) SimplePose();
        }
        input.time+=dt;
        blendTime=Mathf.Min(blendDuration,blendTime+dt);
        if (!timedReload) input.releaseWeight = Mathf.MoveTowards(input.releaseWeight,releaseTarget ? 1 : 0,dt*7);
        if (!Running)
        {
            if(batch) BeginPose();
            else if(UsesRig || blendDuration>0) Apply();
            return;
        }
        var current = motion;
        var next = timedReload ? elapsed : current.Advance(elapsed, dt, Emit);
        if (layered && locomotion != null) gaitTime = locomotion.Advance(gaitTime,dt,Emit);
        if (motion != current) return;
        elapsed = next;
        if(batch) BeginPose(); else Apply();
        if (!current.loop && elapsed >= current.duration) Running = false;
    }

    void Update()
    {
        if (refresh) Rebuild();
    }

    void LateUpdate()
    {
        if (!Application.isPlaying || !geometry || frozen) return;
        if(playerDelta>0)poseGroup?.BatchPoses();
        float dt = controlled ? playerDelta : Time.deltaTime;
        playerDelta = 0;
        if (dt > 0 && !advancedForWeapon) Advance(dt);
        advancedForWeapon=false;
        Posed?.Invoke();
        if (UsesRig) input.recoil *= Mathf.Exp(-dt * 3 / Mathf.Max(.03f, model.rig.recovery));
    }
}
