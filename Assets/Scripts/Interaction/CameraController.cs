using UnityEngine;

public class CameraController
{
    public float yaw = 35f;
    public float pitch = 90f;
    public enum HeightMode
    {
        [InspectorName("Плавное слежение")] Damped,
        [InspectorName("Фиксированная высота")] Fixed,
        [InspectorName("Без сглаживания")] Direct
    }
    float focusY, verticalSpeed;
    bool hasFocus;
    public float dist = 90f;
    public readonly Camera cam;
    Vector2 cursor, pan, offset, vOffset;
    internal bool Aiming { get; private set; }
    internal Vector2 AimPoint => cam.ViewportToScreenPoint(cursor);

    // Ограничения зума в клетках; lockDist > 0 фиксирует расстояние (зум колесом отключается)
    public float minDist = 20f;
    public float maxDist = 250f;
    public float lockDist = 0f;

    // Кэш расчёта видимой области
    bool visValid;
    float vDist, vFov, vAspect, vPitch, vOrtho, vVoxel;
    bool vIsOrtho;
    float vResult;

    public CameraController(Camera camera = null)
    {
        cam = camera ? camera : Camera.main;
        if (cam == null)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            cam = go.AddComponent<Camera>();
        }
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.7f, 0.85f);
        cam.farClipPlane = 1000f;
    }

    public void Rotate(int dir, float dt)
    {
        yaw += dir * 90f * dt;
    }

    // При наклоне 90° transform.forward смотрит в землю. Направление по земле задаёт азимут.
    internal static Vector3 Heading(float yaw) => Quaternion.Euler(0, yaw, 0) * Vector3.forward;

    internal void Turn(float mouseX, float sensitivity)
    {
        // Мышь уже передаёт перемещение за кадр.
        yaw = Mathf.Repeat(yaw + mouseX * sensitivity, 360f);
    }

    // Курсор виртуальный: в режиме оружия системная мышь заперта в центре.
    // Держим точку в координатах экрана, иначе сдвиг камеры сам толкает её от края.
    internal void FramePlayer(float screenY, float maxPan, bool aim, Vector2 pixels, float dt)
    {
        float aspect = Mathf.Max(.1f, cam.aspect);
        Vector2 target = default;
        if (aim)
        {
            if (!Aiming) cursor = new Vector2(.5f, screenY + .24f) - pan;
            cursor.x = Mathf.Clamp(cursor.x + pixels.x / Mathf.Max(1, cam.pixelWidth), .025f, .975f);
            cursor.y = Mathf.Clamp(cursor.y + pixels.y / Mathf.Max(1, cam.pixelHeight), .025f, .975f);
            float Edge(float value) => Mathf.Sign(value-.5f) * Mathf.SmoothStep(0, 1,
                Mathf.InverseLerp(.36f, .475f, Mathf.Abs(value-.5f)));
            target = Vector2.ClampMagnitude(new Vector2(Edge(cursor.x), Edge(cursor.y)), 1) * maxPan;
            target.x /= aspect;
            target.y = Mathf.Min(target.y, screenY - .13f);
        }
        Aiming = aim;
        pan = Vector2.Lerp(pan, target, 1 - Mathf.Exp(-12f * dt));
        if ((pan-target).sqrMagnitude < 1e-9f) pan = target;
        offset = new Vector2(0, screenY - .5f) - pan;
    }

    // Дальнобойный стрелок впереди должен войти в кадр. Уже летящие пули
    // и атаки со спины от поворота камеры не зависят.
    internal bool OffscreenAhead(Vector3 position, Vector3 player)
    {
        if (Vector3.Dot(position-player, Heading(yaw)) <= 0) return false;
        var point = cam.WorldToViewportPoint(position);
        return point.z <= 0 || point.x < .02f || point.x > .98f || point.y < .02f || point.y > .98f;
    }

    internal void ResetView()
    {
        Aiming = hasFocus = false;
        offset = pan = default;
        if (cam) cam.ResetProjectionMatrix();
    }

    public void Zoom(float scroll)
    {
        if (lockDist > 0f) { dist = lockDist; return; }
        dist = Mathf.Clamp(dist - scroll * 5f, minDist, EffectiveMax());
    }

    // Применить ограничения (при смене lockDist/maxDist в Inspector)
    public void ApplyLimits()
    {
        if (lockDist > 0f) { dist = lockDist; return; }
        dist = Mathf.Clamp(dist, minDist, EffectiveMax());
    }

    float EffectiveMax()
    {
        return maxDist > minDist ? maxDist : minDist;
    }

    // Описанный радиус видимой области в клетках (от центра обзора до самого дальнего угла).
    // Учитывает расстояние, угол обзора, наклон и пропорции экрана; не зависит от поворота камеры.
    // Пересчитывается только при изменении входных данных.
    public float VisibleRadiusCells(float voxelSize)
    {
        float aspect = cam.aspect > 0.1f ? cam.aspect : 1.78f;
        float fov = cam.fieldOfView;
        float ortho = cam.orthographicSize;
        bool isOrtho = cam.orthographic;

        if (visValid && vDist == dist && vFov == fov && vAspect == aspect && vPitch == pitch
            && vOrtho == ortho && vIsOrtho == isOrtho && vVoxel == voxelSize && vOffset.Equals(offset))
            return vResult;

        float sinP = Mathf.Max(0.2f, Mathf.Sin(pitch * Mathf.Deg2Rad));
        float k = isOrtho
            ? ortho / Mathf.Max(0.0001f, voxelSize)
            : dist * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        float halfH = k * aspect * (1 + 2 * Mathf.Abs(offset.x));
        float halfV = k * (1 + 2 * Mathf.Abs(offset.y)) / sinP;
        vResult = Mathf.Sqrt(halfH * halfH + halfV * halfV);

        vDist = dist; vFov = fov; vAspect = aspect; vPitch = pitch;
        vOrtho = ortho; vIsOrtho = isOrtho; vVoxel = voxelSize;
        vOffset = offset;
        visValid = true;
        return vResult;
    }

    // Проекция углов кадра на уровень ног. В перспективе дальний край
    // шире ближнего. Учитываем реальный наклон, поворот и сглаживание высоты.
    public float GroundRadiusCells(Vector3 feet, float voxelSize)
    {
        float radius = 0;
        for (int corner=0; corner<4; corner++)
        {
            Ray ray=cam.ViewportPointToRay(new Vector3(corner&1,corner>>1,0));
            if (ray.direction.y>=0) return VoxelWorld.MapSide;
            Vector3 offset=ray.GetPoint((feet.y-ray.origin.y)/ray.direction.y)-feet;
            radius=Mathf.Max(radius,Mathf.Max(Mathf.Abs(offset.x),Mathf.Abs(offset.z)));
        }
        return radius/voxelSize;
    }

    public void Apply(int sx, int sz, float voxelSize)
    {
        ResetView();
        Vector3 target = new Vector3(sx * 0.5f, 8f, sz * 0.5f) * voxelSize;
        Place(target, voxelSize);
    }

    // Камера следует за точкой в мировых единицах (метрах)
    public void Follow(Vector3 worldTarget, float voxelSize, HeightMode mode,
                       float baseLevel, float smoothTime, float deltaTime)
    {
        if (mode == HeightMode.Damped && hasFocus)
        {
            if (deltaTime > 0f)
                focusY = Mathf.SmoothDamp(focusY, worldTarget.y, ref verticalSpeed,
                    smoothTime, Mathf.Infinity, deltaTime);
        }
        else
        {
            focusY = mode == HeightMode.Fixed ? baseLevel * voxelSize : worldTarget.y;
            verticalSpeed = 0f;
        }
        hasFocus = true;
        worldTarget.y = focusY;
        Place(worldTarget, voxelSize);
    }

    void Place(Vector3 target, float voxelSize)
    {
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.position = target - rot * Vector3.forward * dist * voxelSize;
        cam.transform.rotation = rot;
        // Сдвигаем кадр без наклона луча к герою, чтобы под крышами срез
        // по-прежнему проходил над его головой. Каждый раз берём исходную проекцию.
        if (!hasFocus) return;
        cam.ResetProjectionMatrix();
        var projection = cam.projectionMatrix;
        projection.SetRow(0, projection.GetRow(0) + 2 * offset.x * projection.GetRow(3));
        projection.SetRow(1, projection.GetRow(1) + 2 * offset.y * projection.GetRow(3));
        cam.projectionMatrix = projection;
    }
}
