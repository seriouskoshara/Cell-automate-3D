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
    PlayerController eyeTarget;
    internal bool FirstPerson => eyeTarget != null;
    internal float EyeMotion;
    float eyePitch, eyeRadius, savedNear, savedFar;
    bool savedOrtho;
    Vector2 cursor, pan, offset;
    internal bool Aiming { get; private set; }
    internal Vector2 AimPoint => cam.ViewportToScreenPoint(FirstPerson ? cursor : cursor+kick);
    Vector2 kick,kickVelocity;

    // Сдвиг проекции не трогает азимут, срез крыши или траекторию второго ствола.
    internal void Recoil(Vector3 direction,float strength)
    {
        var planar=new Vector2(Vector3.Dot(direction,cam.transform.right),Vector3.Dot(direction,cam.transform.up));
        if(planar.sqrMagnitude<.01f) planar=Vector2.up;
        planar.Normalize();
        planar.x/=Mathf.Max(.1f,cam.aspect);
        kickVelocity+=planar*(1.18f*strength);
    }

    void Settle(float dt)
    {
        if(dt<=0) return;
        // Точное решение затухающей пружины, одинаковое при 30 и 120 кадрах/с.
        const float k=28;
        float decay=Mathf.Exp(-k*dt);
        var v=kickVelocity+kick*k;
        kick=(kick+v*dt)*decay;
        kickVelocity=(kickVelocity-v*(k*dt))*decay;
        if(kick.sqrMagnitude<1e-10f && kickVelocity.sqrMagnitude<1e-7f) kick=kickVelocity=default;
    }

    // Ограничения зума в клетках; lockDist > 0 фиксирует расстояние (зум колесом отключается)
    public float minDist = 20f;
    public float maxDist = 250f;
    public float lockDist = 0f;
    float appliedDist;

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

    // При наклоне 90° transform.forward смотрит в землю. Направление по земле задаёт азимут.
    internal static Vector3 Heading(float yaw) => Quaternion.Euler(0, yaw, 0) * Vector3.forward;

    internal void Turn(float mouseX, float sensitivity, float mouseY = 0)
    {
        // Мышь уже передаёт перемещение за кадр.
        yaw = Mathf.Repeat(yaw + mouseX * sensitivity, 360f);
        if (FirstPerson) eyePitch = Mathf.Clamp(eyePitch - mouseY * sensitivity, -89f, 89f);
    }

    // Курсор виртуальный: в режиме оружия системная мышь заперта в центре.
    // Держим точку в координатах экрана, иначе сдвиг камеры сам толкает её от края.
    bool tracking;
    internal void FramePlayer(float screenY, float maxPan, bool aim, Vector2 pixels, float dt,bool weapon=false)
    {
        if (FirstPerson)
        {
            Aiming = aim;
            Settle(dt);
            cursor = new Vector2(.5f, .5f);
            return;
        }
        float aspect = Mathf.Max(.1f, cam.aspect);
        Vector2 target = default;
        if (aim || weapon)
        {
            if (!tracking) cursor = new Vector2(.5f, screenY + .24f) - pan;
            // Вперёд по азимуту камеры, мышь по вертикали выбирает дальность.
            // Q освобождает обе оси с текущей позиции прицела.
            cursor.x = aim ? Mathf.Clamp(cursor.x + pixels.x / Mathf.Max(1, cam.pixelWidth), .025f, .975f) : .5f;
            cursor.y = Mathf.Clamp(cursor.y + pixels.y / Mathf.Max(1, cam.pixelHeight), aim ? .025f : screenY+.075f, .975f);
            float Edge(float value) => Mathf.Sign(value-.5f) * Mathf.SmoothStep(0, 1,
                Mathf.InverseLerp(.36f, .475f, Mathf.Abs(value-.5f)));
            target = Vector2.ClampMagnitude(new Vector2(Edge(cursor.x), Edge(cursor.y)), 1) * maxPan;
            target.x /= aspect;
            target.y = Mathf.Min(target.y, screenY - .13f);
        }
        tracking=aim || weapon;
        Aiming = aim;
        pan = Vector2.Lerp(pan, target, 1 - Mathf.Exp(-12f * dt));
        if ((pan-target).sqrMagnitude < 1e-9f) pan = target;
        if(weapon) Settle(dt);
        else kick=kickVelocity=default;
        offset = new Vector2(0, screenY - .5f) - pan+kick;
        // Кадр ещё возвращается от края после Q, но ствол уже смотрит вперёд.
        if(weapon && !aim)
        {
            cursor.x=.5f-pan.x;
            cursor.y=Mathf.Max(cursor.y,screenY-pan.y+.075f);
        }
    }

    // Дальнобойный стрелок впереди должен войти в кадр. Уже летящие пули
    // и атаки со спины от поворота камеры не зависят.
    internal bool OffscreenAhead(Vector3 position, Vector3 player)
    {
        var forward=Heading(yaw);
        float distance=Vector3.Dot(position-player,forward);
        if(distance<=0)return false;
        if(FirstPerson)
        {
            // Осмотр собственной раны или земли не прерывает атаку спереди.
            float lateral=Vector3.Dot(position-player,Vector3.Cross(Vector3.up,forward));
            return Vector3.Dot(position-cam.transform.position,cam.transform.forward)>cam.farClipPlane ||
                Mathf.Abs(lateral)>distance*cam.aspect*Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad*.5f)*.96f;
        }
        var point = cam.WorldToViewportPoint(position);
        return point.z <= 0 || point.x < .02f || point.x > .98f || point.y < .02f || point.y > .98f;
    }

    internal void ToggleFirstPerson(PlayerController player)
    {
        bool entering = !FirstPerson;
        ResetView();
        if (!entering) return;
        eyeTarget = player;
        eyeTarget.SetEyeView(true);
        eyePitch = 0;
        savedNear = cam.nearClipPlane;
        savedFar = cam.farClipPlane;
        savedOrtho = cam.orthographic;
        cam.orthographic = false;
        cam.nearClipPlane = Mathf.Min(savedNear, .03f);
    }

    internal void ResetView()
    {
        if (FirstPerson)
        {
            eyeTarget.SetEyeView(false);
            eyeTarget = null;
            if (cam)
            {
                cam.farClipPlane = savedFar;
                cam.nearClipPlane = savedNear;
                cam.orthographic = savedOrtho;
            }
        }
        Aiming = tracking = hasFocus = false;
        appliedDist=0;
        offset = pan = kick = kickVelocity = default;
        if (cam) cam.ResetProjectionMatrix();
    }

    public void Zoom(float scroll)
    {
        if (FirstPerson) return;
        if (lockDist > 0f) { dist = lockDist; return; }
        if (scroll>0 && appliedDist>0) dist=Mathf.Min(dist,appliedDist);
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

    public float VisibleRadiusCells(float voxelSize) =>
        GroundRadiusCells(cam.transform.position+cam.transform.forward*(appliedDist*voxelSize),voxelSize);

    // Радиус описанной окружности с центром на игроке. Реальные лучи учитывают
    // широкую сторону трапеции в перспективе, сдвиг прицела и сглаживание высоты.
    public float GroundRadiusCells(Vector3 feet, float voxelSize)
    {
        if (FirstPerson) return eyeRadius;
        float squared = 0;
        for (int corner=0; corner<4; corner++)
        {
            Ray ray=cam.ViewportPointToRay(new Vector3(corner&1,corner>>1,0));
            if (ray.direction.y>=0) return VoxelWorld.MapSide;
            Vector3 delta=ray.origin-feet;
            squared=Mathf.Max(squared,delta.x*delta.x+delta.z*delta.z);
            delta=ray.GetPoint((feet.y-ray.origin.y)/ray.direction.y)-feet;
            squared=Mathf.Max(squared,delta.x*delta.x+delta.z*delta.z);
        }
        return Mathf.Min(VoxelWorld.MapSide,Mathf.Sqrt(squared)/voxelSize);
    }

    public void Apply(int sx, int sz, float voxelSize)
    {
        ResetView();
        Vector3 target = new Vector3(sx * 0.5f, 8f, sz * 0.5f) * voxelSize;
        Place(target, voxelSize);
    }

    // Камера следует за точкой в мировых единицах (метрах)
    public void Follow(Vector3 worldTarget, float voxelSize, HeightMode mode,
                       float baseLevel, float smoothTime, float deltaTime, float windowRadius=float.PositiveInfinity,
                       float drawRadius=0)
    {
        if (FirstPerson)
        {
            // При взгляде на горизонт лучи не пересекают землю. Вписываем
            // дальние углы кадра в доступную область активных колонок.
            eyeRadius = float.IsPositiveInfinity(windowRadius) ? maxDist : windowRadius;
            float halfHeight = Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            // Колонки ограничены только по XZ. Учитываем реальную проекцию
            // дальних углов на землю, включая вертикальную отдачу.
            float pitch=Mathf.Clamp(eyePitch-kick.y*34,-89,89);
            float radians=Mathf.Abs(pitch)*Mathf.Deg2Rad;
            float forward=Mathf.Cos(radians)+halfHeight*Mathf.Sin(radians);
            float side=halfHeight*cam.aspect;
            float heading=yaw+kick.x*34;
            float s=Mathf.Abs(Mathf.Sin(heading*Mathf.Deg2Rad));
            float c=Mathf.Abs(Mathf.Cos(heading*Mathf.Deg2Rad));
            // Full и окно квадратные (та же метрика, что в SimScheduler).
            // На прямой улице используем запас по бокам дальнего среза.
            float corner=Mathf.Max(1,Mathf.Max(forward*c+side*s,forward*s+side*c));
            var eyes = eyeTarget.EyePosition(Heading(yaw),eyePitch,voxelSize,Aiming,out float advance,EyeMotion);
            float radius=drawRadius>0 && !float.IsPositiveInfinity(drawRadius) ? drawRadius : eyeRadius;
            cam.farClipPlane = Mathf.Max(cam.nearClipPlane + .01f, (radius * voxelSize - advance) / corner);
            // Едва заметная отдача без постоянного дрейфа прицела.
            cam.transform.SetPositionAndRotation(eyes, Quaternion.Euler(
                pitch, heading, 0));
            return;
        }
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
        Place(worldTarget, voxelSize,windowRadius);
    }

    // Проверяем дальний угол вплоть до дна карты, чтобы при взгляде с холма
    // не открыть замороженную полосу. Все размеры в клетках, азимут не важен.
    void FitWindow(float radius,float height,float voxelSize,ref Matrix4x4 projection,ref float tilt)
    {
        float u=(1+2*Mathf.Abs(offset.x))/projection.m00;
        float v=(1+2*Mathf.Abs(offset.y))/projection.m11;
        bool ortho=cam.orthographic;
        if (ortho) { u/=voxelSize; v/=voxelSize; }
        float sin=Mathf.Sin(tilt*Mathf.Deg2Rad), cos=Mathf.Abs(Mathf.Cos(tilt*Mathf.Deg2Rad));
        bool Fits(float distance,float scale)
        {
            float down=sin-(ortho ? 0 : cos*v*scale);
            if (down<=0 || distance*cos>=radius) return false;
            float depth=ortho ? 1 : height+distance*sin;
            float x=u*scale*depth;
            if (ortho)
            {
                float near=distance*cos+v*scale*sin;
                if (x*x+near*near>radius*radius) return false;
            }
            float z=height*cos+v*scale*(ortho ? 1 : height*sin+distance);
            return x*x+z*z<=radius*radius*down*down;
        }
        if (Fits(dist,1)) return;
        float closest=Mathf.Min(dist,minDist);
        // При почти горизонтальном взгляде даже центральный луч может
        // выйти за загруженный участок. В этом случае увеличиваем наклон.
        if (!Fits(closest,0))
        {
            tilt=Mathf.Max(Mathf.Atan2(height,radius*.75f)*Mathf.Rad2Deg,
                Mathf.Acos(Mathf.Clamp01(radius*.75f/closest))*Mathf.Rad2Deg);
            sin=Mathf.Sin(tilt*Mathf.Deg2Rad);
            cos=Mathf.Abs(Mathf.Cos(tilt*Mathf.Deg2Rad));
        }
        // Обычно хватает ограничения дистанции. Для ортографической камеры
        // и очень широкого экрана на минимальной дистанции ограничиваем поле зрения.
        bool narrow=!Fits(closest,1);
        float lo=0,hi=1;
        for (int i=0;i<16;i++)
        {
            float k=(lo+hi)*.5f;
            if (narrow ? Fits(closest,k) : Fits(Mathf.Lerp(closest,dist,k),1)) lo=k;
            else hi=k;
        }
        appliedDist=narrow ? closest : Mathf.Lerp(closest,dist,lo);
        if (!narrow) return;
        projection.m00/=Mathf.Max(lo,.00001f);
        projection.m11/=Mathf.Max(lo,.00001f);
    }

    void Place(Vector3 target, float voxelSize,float windowRadius=float.PositiveInfinity)
    {
        appliedDist=dist;
        float tilt=pitch;
        cam.ResetProjectionMatrix();
        var projection = cam.projectionMatrix;
        if (windowRadius<float.PositiveInfinity)
            FitWindow(windowRadius,target.y/voxelSize,voxelSize,ref projection,ref tilt);
        Quaternion rot = Quaternion.Euler(tilt, yaw, 0f);
        cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * appliedDist * voxelSize,rot);
        // Сдвигаем кадр без наклона луча к герою, чтобы под крышами срез
        // по-прежнему проходил над его головой. Каждый раз берём исходную проекцию.
        if (!hasFocus) return;
        projection.SetRow(0, projection.GetRow(0) + 2 * offset.x * projection.GetRow(3));
        projection.SetRow(1, projection.GetRow(1) + 2 * offset.y * projection.GetRow(3));
        cam.projectionMatrix = projection;
    }
}
