using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// URP строит карту теней прожектора. В WorldLight луч освещает материал
// отдельно от лунной экспозиции и рассеянного света по клеткам.
internal sealed class ChestLight : ScriptableRenderPass
{
    static readonly int Source = Shader.PropertyToID("_ChestSource");
    static readonly int Axis = Shader.PropertyToID("_ChestAxis");
    static readonly int Spread = Shader.PropertyToID("_BeamSpread");
    static readonly int ShadowIndex = Shader.PropertyToID("_ChestShadowIndex");
    Light spot;
    Transform device, shaft;
    Material lamp, air;
    float brightness, airLength;
    internal bool Active => spot && spot.enabled;

    internal ChestLight() => renderPassEvent = RenderPassEvent.BeforeRenderingOpaques;

    internal static Vector3 Position(PlayerController player, Vector3 forward)
    {
        var chest = player.pos + Vector3.up * (.72f * player.height);
        var actor = player.Actor;
        if (actor && actor.UsesRig)
        {
            var rig = actor.model.rig;
            var spine = actor.Joint(rig.spine);
            var neck = actor.Joint(rig.head);
            if (spine && neck && spine != neck)
                chest = Vector3.Lerp(spine.position, neck.position, .72f);
        }
        // При наклоне торса не выносим источник за коллизию игрока сквозь стену.
        var center = new Vector3(player.pos.x, chest.y, player.pos.z);
        // Левее приклада. Передний торец корпуса и источник света совпадают.
        var left = Vector3.Cross(forward,Vector3.up);
        return center + Vector3.ClampMagnitude(chest-center + (forward*.77f+left*.37f)*player.radius,
            .94f*player.radius);
    }

    internal static Vector3 Direction(Vector3 origin, Vector3 forward, Vector3? target, float tilt)
    {
        if (target.HasValue)
        {
            Vector3 delta=target.Value-origin;
            if (delta.sqrMagnitude>.0001f)
            {
                var horizontal=Vector3.ProjectOnPlane(delta,Vector3.up);
                tilt=-Mathf.Atan2(delta.y,horizontal.magnitude)*Mathf.Rad2Deg;
                if (Vector3.Dot(horizontal,forward)>.01f) forward=horizontal.normalized;
            }
        }
        return Quaternion.LookRotation(forward)*Quaternion.Euler(Mathf.Clamp(tilt,-75,75),0,0)*Vector3.forward;
    }

    Transform Part(string name, Material material)
    {
        var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
        part.name = name;
        part.hideFlags = HideFlags.HideAndDontSave;
        var collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        part.transform.SetParent(spot.transform, false);
        var renderer = part.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.allowOcclusionWhenDynamic = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return part.transform;
    }

    internal void Update(WorldController world)
    {
        var o = world.graphics;
        var player = world.Player;
        var sight = world.Sight;
        if (!o.chestLight || o.beamBrightness <= 0 || sight.range <= 0 || player == null || player.life.Dead ||
            !player.Visual || !player.Visual.gameObject.activeInHierarchy)
        {
            if (Active) Suspend();
            return;
        }
        if (!spot)
        {
            var go = new GameObject("Нагрудный фонарь") { hideFlags = HideFlags.HideAndDontSave };
            spot = go.AddComponent<Light>();
            spot.type = LightType.Spot;
            // Цвет добавляет шейдер, иначе стандартный PBR осветит ближние грани дважды.
            spot.color = Color.black;
            spot.shadowNearPlane = .05f;
            spot.shadowBias = .15f;
            spot.shadowNormalBias = .2f;
            spot.renderMode = LightRenderMode.ForcePixel;
            lamp = new Material(Resources.Load<Shader>("ChestLamp")) { hideFlags=HideFlags.HideAndDontSave };
            air = new Material(Resources.Load<Shader>("ChestShaft")) { hideFlags=HideFlags.HideAndDontSave };
            device = Part("Линза", lamp);
            shaft = Part("Свет в воздухе", air);
        }
        var origin = sight.origin;
        var axis = sight.axis;
        var rotation = Quaternion.LookRotation(axis);
        spot.transform.SetPositionAndRotation(origin, rotation);
        float sx = sight.beamX, sy = sight.beamY, range = sight.range;
        // Атлас URP должен покрыть углы восьмигранного пучка.
        float diagonal = Mathf.Sqrt(Mathf.Max(sx*sx+.22f*sy*sy,sy*sy+.22f*sx*sx));
        spot.spotAngle = 2*Mathf.Atan(diagonal)*Mathf.Rad2Deg+1;
        spot.range = range*Mathf.Sqrt(1+diagonal*diagonal);
        spot.shadows = world.shadows ? LightShadows.Hard : LightShadows.None;
        if (!spot.gameObject.activeSelf) spot.gameObject.SetActive(true);
        spot.enabled = true;
        // Корпус линзы висит вплотную к глазам. Сам свет и его тень оставляем.
        if(device.gameObject.activeSelf==world.FirstPerson)device.gameObject.SetActive(!world.FirstPerson);
        Shader.SetGlobalVector(Source, new Vector4(origin.x, origin.y, origin.z, 1/range));
        Shader.SetGlobalVector(Axis, new Vector4(axis.x,axis.y,axis.z,o.groundShadowColor*.01f));
        Shader.SetGlobalVector(Spread,new Vector4(sx,sy,world.voxelSize,o.beamScatter*.01f));
        brightness = Mathf.Clamp01(o.beamBrightness * .01f);
        float size=player.radius*.42f;
        device.localPosition=Vector3.back*(size*.55f);
        device.localScale=new Vector3(size,size,size*1.1f);
        // Ограничиваем расчёт рассеяния ближней частью луча.
        airLength=Mathf.Min(6,range);
        if (shaft.gameObject.activeSelf != (o.beamScatter>0)) shaft.gameObject.SetActive(o.beamScatter>0);
        if(o.beamScatter<=0)return;
        shaft.localPosition=Vector3.forward*(airLength*.5f);
        shaft.localScale=new Vector3(2*airLength*sx,2*airLength*sy,airLength);
    }

    sealed class PassData { internal Vector4 light; }

    public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
    {
        var lights = frame.Get<UniversalLightData>();
        // Forward и Forward+ адресуют тени по списку видимых источников без солнца.
        int index = -1;
        for (int i = 0; i < lights.visibleLights.Length; ++i)
        {
            if (lights.visibleLights[i].light != spot) continue;
            int n = i - (lights.mainLightIndex >= 0 && lights.mainLightIndex < i ? 1 : 0);
            if (n < lights.additionalLightsCount && spot.shadows != LightShadows.None) index = n;
            break;
        }
        using var builder = graph.AddRasterRenderPass<PassData>("Chest light", out var data);
        data.light = new Vector4(index, brightness, 1/airLength, 0);
        builder.AllowGlobalStateModification(true);
        builder.AllowPassCulling(false);
        builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            ctx.cmd.SetGlobalVector(ShadowIndex, d.light));
    }

    // Индекс в атласе принадлежит одной камере. Не передаём его камере редактора.
    internal void ClearCamera() => Shader.SetGlobalVector(ShadowIndex, Vector4.zero);

    internal void Suspend()
    {
        if (spot)
        {
            spot.enabled = false;
            spot.gameObject.SetActive(false);
        }
        ClearCamera();
        Shader.SetGlobalVector(Source, Vector4.zero);
        Shader.SetGlobalVector(Axis, Vector4.zero);
        Shader.SetGlobalVector(Spread, Vector4.zero);
    }

    internal void Dispose()
    {
        Suspend();
        if (spot) Object.Destroy(spot.gameObject);
        if (lamp) Object.Destroy(lamp);
        if (air) Object.Destroy(air);
    }
}
