using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public partial class BodyManager
{
    [Header("Петли")]
    [Min(2)] public int doorWidth = 5;
    [Min(2)] public int doorHeight = 10;
    [Range(1f, 160f)] public float doorOpenAngle = 105f;
    string mechanicsStatus = "";

    // Угол отсчитывается от положения тела при установке петли.
    sealed class WorldHinge
    {
        public HingeJoint joint;
        public Vector3Int cell;
        public Vector3 pivot, axis, localReference;
        public Quaternion closedRotation;
        public float minAngle, maxAngle, referenceAngle;
        public int voxel;
        public bool open;
    }

    // Тело должно принадлежать этому менеджеру. Ось и точка заданы в мировых координатах.
    public bool TryAttachHinge(GameObject bodyObject, Vector3Int anchorCell, Vector3 pivot,
        Vector3 axis, float minAngle = 0f, float maxAngle = 105f)
    {
        if (w == null || wc == null || reg == null || isSol == null || bodyObject == null || axis.sqrMagnitude < 0.0001f ||
            minAngle > 0f || maxAngle < 0f || minAngle < -170f || maxAngle > 170f ||
            maxAngle - minAngle < 0.01f) return false;
        wc.JoinSimulation();
        if (!AnchorPresent(anchorCell)) return false;

        Body body = null;
        foreach (var b in bodies)
            if (b.go == bodyObject) { body = b; break; }
        if (body == null || body.hinge != null || body.pts.Length == 0) return false;

        Vector3 localPivot = body.go.transform.InverseTransformPoint(pivot);
        int nearest = 0;
        float distance = float.PositiveInfinity;
        for (int k = 0; k < body.pts.Length; k++)
        {
            float d = (body.pts[k] - localPivot).sqrMagnitude;
            if (d < distance) { distance = d; nearest = k; }
        }
        axis.Normalize();
        Vector3 localAxis = Quaternion.Inverse(body.rb.rotation) * axis;
        Vector3 reference = Vector3.Cross(localAxis,
            Mathf.Abs(localAxis.y) < .9f ? Vector3.up : Vector3.right).normalized;
        var hinge = new WorldHinge
        {
            cell = anchorCell, pivot = pivot, axis = axis, voxel = body.ptsVox[nearest],
            closedRotation = body.rb.rotation, localReference = reference,
            minAngle = minAngle, maxAngle = maxAngle
        };
        InstallHinge(body, hinge, 0f);
        return true;
    }

    bool AnchorPresent(Vector3Int p)
    {
        if (!w.In(p.x, p.y, p.z)) return false;
        int i = w.Idx(p.x, p.y, p.z);
        return w.chunkLoaded[w.ChunkOf(i)] && isSol[w.g[i]];
    }

    void InstallHinge(Body body, WorldHinge hinge, float referenceAngle)
    {
        var joint = body.go.AddComponent<HingeJoint>();
        joint.autoConfigureConnectedAnchor = false;
        joint.connectedAnchor = hinge.pivot;
        joint.anchor = body.go.transform.InverseTransformPoint(hinge.pivot);
        joint.axis = Quaternion.Inverse(body.rb.rotation) * hinge.axis;
        hinge.joint = joint;
        body.hinge = hinge;
        body.rb.solverIterations = Mathf.Max(body.rb.solverIterations, 12);
        SetHingeReference(body,referenceAngle);
    }

    void SetHingeReference(Body body, float referenceAngle)
    {
        var hinge=body.hinge;
        var joint=hinge.joint;
        var limits = joint.limits;
        limits.min = Mathf.Max(-180f, hinge.minAngle - referenceAngle);
        limits.max = Mathf.Min(180f, hinge.maxAngle - referenceAngle);
        limits.bounciness = 0f;
        joint.limits = limits;
        joint.useLimits = true;
        hinge.referenceAngle = referenceAngle;
        SetHingeTarget(body);
    }

    void SetHingeTarget(Body body)
    {
        var h = body.hinge;
        float openAngle = Mathf.Abs(h.maxAngle) >= Mathf.Abs(h.minAngle) ? h.maxAngle : h.minAngle;
        float inertia = Mathf.Max(1f, body.rb.mass * body.radius * body.radius);
        float strength = Mathf.Max(50f, inertia * 30f);
        var spring = h.joint.spring;
        spring.spring = strength;
        spring.damper = 1.8f * Mathf.Sqrt(strength * inertia);
        spring.targetPosition = (h.open ? openAngle : 0f) - h.referenceAngle;
        h.joint.spring = spring;
        h.joint.useSpring = true;
        body.rb.WakeUp();
    }

    public bool ToggleHinge(GameObject bodyObject)
    {
        foreach (var b in bodies)
        {
            if (b.go != bodyObject || b.hinge == null || b.hinge.joint == null) continue;
            b.hinge.open = !b.hinge.open;
            SetHingeTarget(b);
            return true;
        }
        return false;
    }

    void CheckHinges()
    {
        foreach (var b in bodies)
        {
            var h = b.hinge;
            if (h == null || b.go == null) continue;
            if (h.joint == null) { b.hinge = null; continue; }
            var p = h.cell;
            // Выгруженная клетка сохраняет связь до следующей загрузки.
            if (w.In(p.x, p.y, p.z))
            {
                int i = w.Idx(p.x, p.y, p.z);
                if (!w.chunkLoaded[w.ChunkOf(i)] || isSol[w.g[i]]) continue;
            }
            if (h.joint != null) Destroy(h.joint);
            b.hinge = null;
            b.rb.WakeUp();
        }
    }

    // При расколе петлю получает только фрагмент, содержащий её воксель.
    void TransferHinge(Body oldBody, Body piece, int newVoxel)
    {
        var h = oldBody.hinge;
        if (h == null) return;
        Vector3 closedRef = h.closedRotation * h.localReference;
        Vector3 currentRef = piece.rb.rotation * h.localReference;
        float angle = Vector3.SignedAngle(closedRef, currentRef, h.axis);
        h.voxel = newVoxel;
        oldBody.hinge = null;
        InstallHinge(piece, h, angle);
    }

    // Стендовая дверь. Клетка под курсором служит косяком или нижней опорой.
    bool SpawnDoor(Vector3Int anchor, Vector3Int direction)
    {
        if (bodies.Count >= maxBodies || !AnchorPresent(anchor) ||
            direction.y != 0 || Mathf.Abs(direction.x) + Mathf.Abs(direction.z) != 1) return false;
        int width = Mathf.Clamp(doorWidth, 2, 32);
        int height = Mathf.Clamp(doorHeight, 2, 48);
        var above = anchor + Vector3Int.up;
        int bottom = AnchorPresent(above) ? anchor.y : anchor.y + 1;
        var start = new Vector3Int(anchor.x + direction.x, bottom, anchor.z + direction.z);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var p = start + direction * x + Vector3Int.up * y;
                if (!w.In(p.x, p.y, p.z)) return false;
                int i = w.Idx(p.x, p.y, p.z);
                if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || cellMap.ContainsKey(i)) return false;
            }
        byte mat = FindMaterial(spawnMaterial);
        if (!isSol[mat]) return false;
        int nx = direction.x != 0 ? width : 1, nz = direction.z != 0 ? width : 1;
        var vox = new byte[nx * height * nz];
        for (int i = 0; i < vox.Length; i++) vox[i] = mat;
        float vs = wc.voxelSize;
        Vector3 center = ((Vector3)start + Vector3.one * .5f +
            (Vector3)direction * ((width - 1) * .5f) + Vector3.up * ((height - 1) * .5f)) * vs;
        var body = CreateBody(vox, new float[vox.Length], nx, height, nz, center,
            Quaternion.identity, Vector3.zero, Vector3.zero);
        Vector3 pivot = ((Vector3)anchor + Vector3.one * .5f + (Vector3)direction * .5f) * vs;
        if (body != null && TryAttachHinge(body.go, anchor, pivot, Vector3.up, 0f, doorOpenAngle)) return true;
        if (body != null) { Destroy(body.go); bodies.Remove(body); }
        return false;
    }

    static Vector3Int HorizontalDirection(Vector3 v)
    {
        return Mathf.Abs(v.x) >= Mathf.Abs(v.z)
            ? new Vector3Int(v.x >= 0f ? 1 : -1, 0, 0)
            : new Vector3Int(0, 0, v.z >= 0f ? 1 : -1);
    }

    bool ToggleHingeAt(Ray ray)
    {
        float closest = 30f;
        if (RayGrid(ray, out Vector3 wall, true)) closest = Mathf.Min(closest, Vector3.Distance(ray.origin, wall) + wc.voxelSize * .5f);
        Body target = null;
        foreach (var b in bodies)
        {
            if (b.hinge == null || b.go == null) continue;
            foreach (var col in b.go.GetComponents<Collider>())
                if (col.Raycast(ray, out RaycastHit hit, closest) && hit.distance < closest)
                { closest = hit.distance; target = b; }
        }
        return target != null && ToggleHinge(target.go);
    }

    internal void HangSelectedCloth(Ray ray, MatDef fabric)
    {
        if (!RayGrid(ray, out Vector3 hit)) { mechanicsStatus = "Наведите курсор на стену"; return; }
        HangCurtain(Vector3Int.FloorToInt(hit / wc.voxelSize), HorizontalDirection(ray.origin - hit), fabric);
    }

    void HangCurtain(Vector3Int cell, Vector3Int outward, MatDef fabric)
    {
        if (!clothModel) clothModel = Resources.Load<BlockModel>("Штора");
        bool placed = clothModel ? TryHangClothModel(clothModel, cell, outward, fabric) : TryHangCloth(cell, outward);
        mechanicsStatus = placed ? "Ткань закреплена" : "Проверьте модель и открытую грань стены";
    }

    void HandleMechanicsInput()
    {
        if (GUIUtility.keyboardControl != 0 || wc.EditingRules) return;
        bool door, toggle, cloth;
        Vector2 mouse;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null || ms == null) return;
        door = kb.hKey.wasPressedThisFrame;
        toggle = kb.uKey.wasPressedThisFrame;
        cloth = kb.jKey.wasPressedThisFrame;
        mouse = ms.position.ReadValue();
#else
        door = Input.GetKeyDown(KeyCode.H);
        toggle = Input.GetKeyDown(KeyCode.U);
        cloth = Input.GetKeyDown(KeyCode.J);
        mouse = Input.mousePosition;
#endif
        if (!door && !toggle && !cloth) return;
        Camera cam = Camera.main;
        if (cam == null && Camera.allCamerasCount > 0) cam = Camera.allCameras[0];
        if (cam == null) return;
        Ray ray = cam.ScreenPointToRay(mouse);
        if (toggle) mechanicsStatus = ToggleHingeAt(ray) ? "Петля переключена" : "Наведите курсор на дверь";
        if (!(door || cloth)) return;
        if (!RayGrid(ray, out Vector3 hit)) { mechanicsStatus = "Клетка под курсором не найдена"; return; }
        Vector3Int cell = Vector3Int.FloorToInt(hit / wc.voxelSize);
        if (door)
        {
            var direction = HorizontalDirection(cam.transform.right);
            bool placed = doorModel != null ? TryPlaceDoor(doorModel, cell, direction) : SpawnDoor(cell, direction);
            mechanicsStatus = placed ? "Дверь установлена" : "Не удалось установить дверь. Проверьте модель и место у опоры";
        }
        if (cloth) HangCurtain(cell, HorizontalDirection(ray.origin - hit), null);
    }
}
