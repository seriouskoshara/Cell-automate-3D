using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public partial class BodyManager
{
    [Range(2,32)] public int doorWidth = 5;
    [Range(2,48)] public int doorHeight = 10;
    [Range(1f, 160f)] public float doorOpenAngle = 105f;
    string mechanicsStatus = "";

    [Tooltip("Идентификаторы ключей персонажа на стенде")]
    public string[] doorKeys = System.Array.Empty<string>();

    // Соосные крепления ограничивают один и тот же поворот. Два сустава PhysX
    // на одном теле переопределили бы связь и боролись бы друг с другом.
    sealed class WorldHinge
    {
        public HingeJoint joint;
        public List<(Vector3Int cell, int voxel)> mounts = new(2);
        public Vector3 pivot, axis, localReference, localAnchor, localAxis, across;
        public Quaternion closedRotation, lastRotation;
        public Quaternion? blockedRotation;
        public float pushSpeed, pushUntil;
        public float minAngle, maxAngle, referenceAngle, damping = 1.1f, closer, buttonSpeed;
        public BlockModel.DoorLock lockType;
        public string keyId;
        public int lockVoxel = -1;
        public Vector3Int? strike;
        public bool locked;
        public bool soundedOpen;

        public float Angle(Quaternion rotation) =>
            Vector3.SignedAngle(closedRotation * localReference, rotation * localReference, axis);

        public Vector3 Position(Quaternion rotation) => pivot - rotation * localAnchor;

        public WorldHinge CopyForPiece()
        {
            var copy = (WorldHinge)MemberwiseClone();
            copy.mounts = new(2);
            return copy;
        }
    }

    static int NearestVoxel(Body b, Vector3 world)
    {
        Vector3 local = b.go.transform.InverseTransformPoint(world);
        int nearest = 0;
        float distance = float.PositiveInfinity;
        for (int k = 0; k < b.pointCount; k++)
        {
            float d = (b.pts[k] - local).sqrMagnitude;
            if (d < distance) { distance = d; nearest = k; }
        }
        return b.ptsVox[nearest];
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
        var body = bodies.Find(b => b.go == bodyObject);
        if (body == null || body.hinge != null || body.pointCount == 0) return false;
        var hinge = new WorldHinge
        {
            pivot = pivot, axis = axis.normalized, minAngle = minAngle, maxAngle = maxAngle
        };
        hinge.mounts.Add((anchorCell, NearestVoxel(body, pivot)));
        InstallHinge(body, hinge, 0f);
        return true;
    }

    bool AnchorPresent(Vector3Int p)
    {
        if (!w.In(p.x, p.y, p.z)) return false;
        int i = w.Idx(p.x, p.y, p.z);
        return w.chunkLoaded[w.ChunkOf(i)] && isSol[w.g[i]];
    }

    void MountDoor(Body body, Vector3Int anchor, Vector3Int direction, BlockModel.DoorDefinition door,
        Bounds bounds, Vector3 origin, Quaternion rotation, Vector3Int? strikePost=null, float widthScale=1f,
        float extraSwing=0f)
    {
        Vector3 World(Vector3 point)
        {
            point.x *= widthScale;
            return (origin + rotation * point) * body.vs;
        }
        var h = new WorldHinge
        {
            axis = Vector3.up, pivot = World(door.pivot), across = direction,
            minAngle = door.MinAngle + Mathf.Min(0,extraSwing), maxAngle = door.MaxAngle + Mathf.Max(0,extraSwing),
            buttonSpeed = door.buttonSpeed * (1f + Mathf.Abs(extraSwing)/90f),
            damping = Mathf.Max(0, door.damping), closer = Mathf.Max(0, door.closer),
            lockType = door.lockType, keyId = door.keyId?.Trim(),
            locked = door.lockType != BlockModel.DoorLock.None && door.startLocked
        };
        int VoxelRow(int voxel) => Mathf.RoundToInt(body.rb.position.y / body.vs - .5f * body.ny) + voxel / (body.nx * body.nz);
        void Mount(float height)
        {
            Vector3 point = World(door.Mount(bounds, height));
            int voxel = NearestVoxel(body, point);
            var cell = new Vector3Int(anchor.x, VoxelRow(voxel), anchor.z);
            if (AnchorPresent(cell) && (h.mounts.Count == 0 || h.mounts[0].voxel != voxel))
                h.mounts.Add((cell, voxel));
        }
        Mount(door.lowerHinge);
        Mount(door.upperHinge);
        // На стенде допускается одиночная опора под осью.
        if (h.mounts.Count == 0) h.mounts.Add((anchor, NearestVoxel(body, h.pivot)));
        if (h.lockType != BlockModel.DoorLock.None)
        {
            var point = World(door.LockPosition(bounds));
            h.lockVoxel = NearestVoxel(body, point);
            var strike = strikePost ?? anchor + direction * (1 + (direction.x != 0 ? body.nx : body.nz));
            strike.y = VoxelRow(h.lockVoxel);
            if (AnchorPresent(strike)) h.strike = strike;
        }
        InstallHinge(body, h, 0);
    }

    void InstallHinge(Body body, WorldHinge hinge, float referenceAngle)
    {
        var joint = body.go.AddComponent<HingeJoint>();
        joint.autoConfigureConnectedAnchor = false;
        joint.connectedAnchor = hinge.pivot;
        if (!hinge.joint)
        {
            hinge.closedRotation = body.rb.rotation;
            var inverse = Quaternion.Inverse(hinge.closedRotation);
            hinge.localAnchor = inverse * (hinge.pivot - body.rb.position);
            hinge.localAxis = inverse * hinge.axis;
            hinge.localReference = Vector3.Cross(hinge.localAxis,
                Mathf.Abs(hinge.localAxis.y) < .9f ? Vector3.up : Vector3.right).normalized;
        }
        joint.anchor = hinge.localAnchor;
        joint.axis = hinge.localAxis;
        if (hinge.across != Vector3.zero)
        {
            // Зазор у пола и косяков. Подрезаем только ближний край коллайдера,
            // чтобы угол створки не входил в косяк при повороте в любую сторону.
            var side = hinge.across;
            var sizeAxis = new Vector3(Mathf.Abs(side.x), 0, Mathf.Abs(side.z));
            body.trimmedShape = true;
            foreach (var box in body.go.GetComponents<BoxCollider>())
            {
                float edge = Vector3.Dot(box.center - joint.anchor, side) - Vector3.Dot(box.size, sizeAxis) * .5f;
                float trim = Mathf.Clamp(.5f * body.vs - edge, 0, .5f * body.vs);
                box.center += side * (.5f * trim);
                box.size -= Vector3.one * (.16f * body.vs) + sizeAxis * trim;
            }
        }
        hinge.lastRotation = body.rb.rotation;
        hinge.joint = joint;
        body.hinge = hinge;
        body.rb.solverIterations = Mathf.Max(body.rb.solverIterations, 12);
        SetHingeReference(body, referenceAngle);
    }

    void SetHingeReference(Body body, float referenceAngle)
    {
        var h = body.hinge;
        var joint = h.joint;
        h.blockedRotation = null;
        h.pushSpeed = 0;
        h.referenceAngle = referenceAngle;
        // При повторной загрузке от текущей позы до дальнего упора может быть больше 180°.
        joint.extendedLimits = true;
        var limits = joint.limits;
        limits.min = (h.locked ? 0 : h.minAngle) - referenceAngle;
        limits.max = (h.locked ? 0 : h.maxAngle) - referenceAngle;
        limits.bounciness = 0;
        limits.contactDistance = 0;
        joint.limits = limits;
        joint.useLimits = true;
        // Без доводчика нет целевого угла. Вязкое трение гасит только скорость.
        float inertia = HingeInertia(body);
        joint.spring = new JointSpring
        {
            spring = inertia * h.closer * h.closer,
            damper = inertia * (h.damping + 2 * h.closer),
            targetPosition = -referenceAngle
        };
        joint.useSpring = !h.locked && (h.closer > 0 || h.damping > 0);
        body.rb.WakeUp();
    }

    // Момент инерции относительно петли, включая смещение от центра масс.
    static float HingeInertia(Body body)
    {
        var rb = body.rb;
        var joint = body.hinge.joint;
        Vector3 axis = Quaternion.Inverse(rb.inertiaTensorRotation) * joint.axis;
        return Vector3.Dot(Vector3.Scale(rb.inertiaTensor, axis), axis)
            + rb.mass * Vector3.Cross(rb.centerOfMass - joint.anchor, joint.axis).sqrMagnitude;
    }

    // У неподвижной петли скорость равна нулю. Центр масс движется по касательной.
    // Задаём обе скорости сразу, в том числе при нескольких толчках до шага PhysX.
    static void SetDoorSpeed(Body b, float speed)
    {
        var h = b.hinge;
        Vector3 spin = h.axis * speed;
        b.rb.angularVelocity = spin;
        b.rb.linearVelocity = Vector3.Cross(spin, b.rb.worldCenterOfMass - h.pivot);
    }

    static void SetDoorPose(Body b, Quaternion rotation, float speed)
    {
        Vector3 position = b.hinge.Position(rotation);
        b.rb.position = position;
        b.rb.rotation = rotation;
        b.go.transform.SetPositionAndRotation(position, rotation);
        SetDoorSpeed(b, speed);
    }

    // После сильного удара решатель может оставить ошибку связи. Не переносим
    // её в следующий шаг или в позу, к которой откатимся при контакте с игроком.
    static void AlignDoor(Body b)
    {
        var h = b.hinge;
        var rotation = b.rb.rotation;
        float tolerance = .01f * b.vs;
        if ((b.rb.position - h.Position(rotation)).sqrMagnitude <= tolerance * tolerance &&
            (rotation * h.localAxis - h.axis).sqrMagnitude < 1e-6f) return;
        float angle = h.locked ? 0f : Mathf.Clamp(h.Angle(rotation), h.minAngle, h.maxAngle);
        SetDoorPose(b, Quaternion.AngleAxis(angle, h.axis) * h.closedRotation,
            h.locked ? 0f : Vector3.Dot(b.rb.angularVelocity, h.axis));
    }

    // Игрок ходит по сетке без коллайдера PhysX. Останавливаем створку
    // до записи штампа, по тем же границам клеток, что при ходьбе.
    static void StopDoorAtPlayer(Body b, PlayerController player)
    {
        var h = b.hinge;
        if (player == null || h.across == Vector3.zero) return;
        var t = b.go.transform;
        float reach = b.radius + b.vs;
        if (h.blockedRotation.HasValue || player.Bounds.SqrDistance(t.position) < reach * reach)
        {
            var cells = PlayerController.CellBox(player.pos, b.vs, player.radius, player.height);
            bool Overlaps(Vector3 position, Quaternion rotation)
            {
                foreach (var point in new System.ReadOnlySpan<Vector3>(b.pts,0,b.pointCount))
                {
                    var p = Vector3Int.FloorToInt((position + rotation * point) / b.vs);
                    if (cells.Contains(p)) return true;
                }
                return false;
            }
            if (Overlaps(t.position, t.rotation) && !Overlaps(h.Position(h.lastRotation), h.lastRotation))
            {
                float speed = Vector3.Dot(b.rb.angularVelocity, h.axis);
                if (Time.time < h.pushUntil && speed * h.pushSpeed > 0)
                {
                    h.blockedRotation = t.rotation;
                    h.pushSpeed = speed;
                }
                SetDoorPose(b, h.lastRotation, 0);
                return;
            }
            // Если игрок сразу отступил, продолжаем прерванное открытие
            // с остаточной скоростью. Обычный толчок при ходьбе не запоминаем.
            if (h.blockedRotation is Quaternion blocked)
            {
                if (Time.time >= h.pushUntil || h.locked || t.rotation != h.lastRotation)
                    h.blockedRotation = null;
                else if (!Overlaps(h.Position(blocked), blocked))
                {
                    h.blockedRotation = null;
                    SetDoorSpeed(b, h.pushSpeed);
                }
            }
        }
        h.lastRotation = t.rotation;
    }

    public bool TrySetDoorLocked(GameObject door, bool locked, string keyId = null)
    {
        var b = bodies.Find(item => item.go == door);
        var h = b?.hinge;
        if (h == null || !h.joint || h.lockType == BlockModel.DoorLock.None ||
            h.lockType == BlockModel.DoorLock.Key && h.keyId != keyId) return false;
        if (h.locked == locked) return true;
        if (locked && !BlockModel.DoorDefinition.CanLock(h.Angle(b.rb.rotation), h.joint.velocity)) return false;
        w?.sound?.Play("Latch",SoundBus.Impact,h.pivot,.48f,11,locked?.87f:1.13f);
        h.locked = locked;
        SetHingeReference(b, h.referenceAngle);
        return true;
    }

    bool SupportLost(Vector3Int p)
    {
        if (!w.In(p.x, p.y, p.z)) return false;
        int i = w.Idx(p.x, p.y, p.z);
        return w.chunkLoaded[w.ChunkOf(i)] && !isSol[w.g[i]];
    }

    void CheckHinges()
    {
        foreach (var b in bodies)
        {
            var h = b.hinge;
            if (h == null || b.go == null) continue;
            if (h.joint == null) { b.hinge = null; continue; }
            for (int i = h.mounts.Count - 1; i >= 0; i--)
                if (SupportLost(h.mounts[i].cell)) h.mounts.RemoveAt(i);
            if (h.mounts.Count == 0)
            {
                w.sound?.Play("Gate",SoundBus.Impact,h.pivot,.59f,21);
                Destroy(h.joint);
                b.hinge = null;
                b.rb.WakeUp();
                continue;
            }
            if (h.across != Vector3.zero) AlignDoor(b);
            if(w.sound!=null && h.across!=Vector3.zero && !h.locked)
            {
                float angle=Mathf.Abs(h.Angle(b.rb.rotation));
                if(!h.soundedOpen && angle>9)
                {
                    h.soundedOpen=true;
                    w.sound.Play("Door",SoundBus.Impact,h.pivot,.38f,16);
                }
                else if(h.soundedOpen && angle<2.5f)
                {
                    h.soundedOpen=false;
                    w.sound.Play("Shut",SoundBus.Impact,h.pivot,.51f,18);
                }
            }
            if (h.strike is Vector3Int strike && SupportLost(strike))
            {
                h.strike = null;
                h.lockType = BlockModel.DoorLock.None;
                h.locked = false;
                SetHingeReference(b, h.referenceAngle);
            }
        }
    }

    // У каждого фрагмента остаются только его собственные петли и замок.
    void TransferHinge(Body oldBody, Body piece, Vector3Int offset, Vector3 localCenter)
    {
        int Remap(int index)
        {
            if (index < 0) return -1;
            int t = index / oldBody.nx;
            int x = index % oldBody.nx - offset.x, y = t / oldBody.nz - offset.y, z = t % oldBody.nz - offset.z;
            if (x < 0 || y < 0 || z < 0 || x >= piece.nx || y >= piece.ny || z >= piece.nz) return -1;
            int mapped = (y * piece.nz + z) * piece.nx + x;
            return piece.vox[mapped] != 0 ? mapped : -1;
        }
        var h = oldBody.hinge.CopyForPiece();
        foreach (var mount in oldBody.hinge.mounts)
        {
            int voxel = Remap(mount.voxel);
            if (voxel >= 0) h.mounts.Add((mount.cell, voxel));
        }
        if (h.mounts.Count == 0) return;
        // Начало координат осколка сдвинулось в системе исходного полотна.
        // Повторная привязка по текущей мировой позе закрепила бы ошибку удара.
        h.localAnchor -= localCenter;
        h.lockVoxel = Remap(h.lockVoxel);
        if (h.lockVoxel < 0)
        {
            h.lockType = BlockModel.DoorLock.None;
            h.locked = false;
            h.strike = null;
        }
        InstallHinge(piece, h, h.Angle(piece.rb.rotation));
    }

    // Стендовая дверь. Клетка под курсором служит косяком или нижней опорой.
    bool SpawnDoor(Vector3Int anchor, Vector3Int direction)
    {
        if (!AnchorPresent(anchor) ||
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
        var paint=spawnMaterial=="Wood"?new byte[vox.Length]:null;
        for (int i = 0; i < vox.Length; i++)
        {
            vox[i] = mat;
            if(paint!=null)paint[i]=(byte)(i/width==height/4 || i/width==3*height/4?Finish.Umber:
                i%width%3==0?Finish.Oak:Finish.Boards);
        }
        float vs = wc.voxelSize;
        Vector3 center = ((Vector3)start + Vector3.one * .5f +
            (Vector3)direction * ((width - 1) * .5f) + Vector3.up * ((height - 1) * .5f)) * vs;
        var body = CreateBody(vox, new float[vox.Length], nx, height, nz, center,
            Quaternion.identity, Vector3.zero, Vector3.zero,paint:paint);
        if (body == null) return false;
        var bounds = new Bounds(Vector3.zero, new Vector3(nx, height, nz));
        var door = new BlockModel.DoorDefinition
        {
            pivot = (Vector3)direction * (-width * .5f), openAngle = doorOpenAngle
        };
        MountDoor(body, anchor, direction, door, bounds, center / vs, Quaternion.identity);
        return true;
    }

    static Vector3Int HorizontalDirection(Vector3 v)
    {
        return Mathf.Abs(v.x) >= Mathf.Abs(v.z)
            ? new Vector3Int(v.x >= 0f ? 1 : -1, 0, 0)
            : new Vector3Int(0, 0, v.z >= 0f ? 1 : -1);
    }

    internal static GameObject ResidentDoor(VoxelWorld world,int index)
    {
        var manager=InWorld(world);
        if(!manager || !manager.cellMap.TryGetValue(index,out var hit)) return null;
        var h=hit.b.hinge;
        if(h==null || !h.joint || h.locked || h.across==Vector3.zero) return null;
        // Открытое полотно у косяка теперь само ограничивает ширину прохода.
        return Mathf.Abs(h.Angle(hit.b.rb.rotation))<80 ? hit.b.go : null;
    }

    internal void OpenForResident(PlayerController resident,Vector3 direction,GameObject leaf)
    {
        if(!wc || !leaf) return;
        var door=NearestDoor(false,resident,direction,leaf);
        if(door!=null && door.hinge.buttonSpeed>0) PushDoorOpen(door,resident.CameraTarget());
    }

    Body NearestDoor(bool lockOnly,PlayerController resident=null,Vector3 direction=default,GameObject leaf=null)
    {
        var player = resident ?? wc.Player;
        if (player == null) return null;
        Vector3 hand = player.CameraTarget();
        float reach = player.radius + 6 * wc.voxelSize;
        Body target = null;
        foreach (var b in bodies)
        {
            if(leaf && b.go!=leaf) continue;
            var h = b.hinge;
            if (h == null || !h.joint || !b.go || h.across == Vector3.zero ||
                (b.rb.position - hand).magnitude > b.radius + reach) continue;
            if (lockOnly && h.lockType == BlockModel.DoorLock.None) continue;
            int voxel = lockOnly ? h.lockVoxel : NearestVoxel(b, hand);
            int k = System.Array.IndexOf(b.ptsVox, voxel,0,b.pointCount);
            if (k < 0) continue;
            Vector3 delta = b.go.transform.TransformPoint(b.pts[k]) - hand;
            float distance = delta.magnitude;
            if(resident!=null && (h.locked || Vector3.Dot(delta,direction)<=0)) continue;
            if (distance > reach) continue;
            bool blocked = false;
            for (float t = 0; t < distance; t += wc.voxelSize * .5f)
            {
                var cell = Vector3Int.FloorToInt((hand + delta * (t / distance)) / wc.voxelSize);
                if (AnchorPresent(cell)) { blocked = true; break; }
            }
            if (blocked) continue;
            reach = distance;
            target = b;
        }
        return target;
    }

    internal bool TryOpenNearestDoor()
    {
        var target = NearestDoor(false);
        if (target == null) { mechanicsStatus = "Подойдите к двери"; return false; }
        return PushDoorOpen(target, wc.Player.CameraTarget());
    }

    // Удар по фактической створке из шага коллизии. Усилие вдоль полотна
    // не поворачивает его, упор и запертый замок держат дверь.
    internal static bool ShoulderDoor(VoxelWorld world,Vector3Int cell,Vector3 velocity,float walkSpeed)
    {
        var manager = InWorld(world);
        if (!manager || !world.In(cell.x,cell.y,cell.z) ||
            !manager.cellMap.TryGetValue(world.Idx(cell.x,cell.y,cell.z),out var hit)) return false;
        var body = hit.b;
        var h = body.hinge;
        if (h==null || !h.joint || h.across==default || !body.rb || walkSpeed<=0) return false;

        float angle = h.Angle(body.rb.rotation);
        var tangent = Vector3.Cross(h.axis,Quaternion.AngleAxis(angle,h.axis)*h.across).normalized;
        float speed = Vector3.Dot(velocity,tangent);
        float sign = Mathf.Sign(speed);
        float limit = sign>0 ? h.maxAngle : h.minAngle;
        if (Mathf.Abs(angle)>55 || angle*sign < -5 || (limit-angle)*sign<5 ||
            velocity.magnitude<1.12f*walkSpeed || Mathf.Abs(speed)<.7f*velocity.magnitude) return false;

        if (h.locked) return false;
        float strength = Mathf.InverseLerp(.8f,1.6f,Mathf.Abs(speed)/walkSpeed);
        float target = Mathf.Lerp(4.3f,6.8f,strength);
        if (sign * Vector3.Dot(body.rb.angularVelocity,h.axis) >= target) return false;
        SetDoorSpeed(body, sign * target);
        world.sound?.Play("Strike",SoundBus.Impact,body.rb.position,.88f,22,.78f,local:true);
        manager.mechanicsStatus = "Удар плечом";
        return true;
    }

    bool PushDoorOpen(Body body, Vector3 hand)
    {
        var h = body.hinge;
        if (h.locked)
        {
            w.sound?.Play("Lock",SoundBus.Impact,h.pivot,.49f,9);
            mechanicsStatus = "Заперто. K у замка";
            return false;
        }
        if (h.buttonSpeed <= 0) { mechanicsStatus = "Эту дверь можно толкнуть при ходьбе"; return false; }

        float angle = h.Angle(body.rb.rotation);
        // Приоткрытую створку распахиваем дальше. Для закрытой выбираем ход
        // от игрока, если нет одностороннего упора.
        float sign;
        if (h.minAngle >= 0) sign = 1;
        else if (h.maxAngle <= 0) sign = -1;
        else if (Mathf.Abs(angle) > 3f) sign = Mathf.Sign(angle);
        else sign = Mathf.Sign(Vector3.Dot(h.pivot - hand, Vector3.Cross(h.axis, h.closedRotation * h.across)));

        float limit = sign > 0 ? h.maxAngle : h.minAngle;
        if ((limit - angle) * sign <= .25f) { mechanicsStatus = "Дверь уже открыта"; return false; }
        // Разовый импульс. Повторные нажатия не разгоняют полотно сверх заданной скорости.
        float speed = sign * Vector3.Dot(body.rb.angularVelocity, h.axis);
        if (speed >= h.buttonSpeed * Mathf.Deg2Rad) return false;
        h.blockedRotation = null;
        h.pushSpeed = sign * h.buttonSpeed * Mathf.Deg2Rad;
        h.pushUntil = Time.time + 1f;
        SetDoorSpeed(body, h.pushSpeed);
        mechanicsStatus = "Толчок двери";
        return true;
    }

    internal bool TryUseNearestLock()
    {
        var target = NearestDoor(true);
        if (target == null) { mechanicsStatus = "Подойдите к замку"; return false; }
        var hinge = target.hinge;
        if (hinge.lockType == BlockModel.DoorLock.Key &&
            (doorKeys == null || !System.Array.Exists(doorKeys, key => key?.Trim() == hinge.keyId)))
        {
            mechanicsStatus = "Нужен ключ «" + hinge.keyId + "»";
            return false;
        }
        if (!TrySetDoorLocked(target.go, !hinge.locked, hinge.keyId))
        {
            mechanicsStatus = "Сначала прикройте дверь";
            return false;
        }
        mechanicsStatus = hinge.locked ? "Заперто" : "Отперто";
        return true;
    }

    internal void HangSelectedCloth(Ray ray, MatDef fabric)
    {
        if (!RayGrid(ray, out Vector3 hit)) { mechanicsStatus = "Наведите курсор на стену"; return; }
        HangCurtain(Vector3Int.FloorToInt(hit / wc.voxelSize), HorizontalDirection(ray.origin - hit), fabric);
    }

    void HangCurtain(Vector3Int cell, Vector3Int outward, MatDef fabric)
    {
        if (!clothModel) clothModel = Resources.Load<BlockModel>("Штора");
        bool placed = fabric!=null && fabric.clothHole>0
            ? TryHangCloth(cell,outward,fabric)
            : clothModel ? TryHangClothModel(clothModel, cell, outward, fabric) : TryHangCloth(cell, outward);
        mechanicsStatus = placed ? "Ткань закреплена" : "Проверьте модель и открытую грань стены";
    }

    void HandleMechanicsInput()
    {
        if (wc.Player?.life.Dead == true || GUIUtility.keyboardControl != 0 || wc.EditingRules || wc.SettingsOpen) return;
        bool door, openDoor, useLock, cloth;
        Vector2 mouse;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current; var ms = Mouse.current;
        if (kb == null) return;
        door = kb.hKey.wasPressedThisFrame;
        openDoor = kb.uKey.wasPressedThisFrame;
        useLock = kb.kKey.wasPressedThisFrame;
        cloth = kb.jKey.wasPressedThisFrame;
        mouse = ms == null ? Vector2.zero : ms.position.ReadValue();
#else
        door = Input.GetKeyDown(KeyCode.H);
        openDoor = Input.GetKeyDown(KeyCode.U);
        useLock = Input.GetKeyDown(KeyCode.K);
        cloth = Input.GetKeyDown(KeyCode.J);
        mouse = Input.mousePosition;
#endif
        if (useLock) TryUseNearestLock();
        if (openDoor) TryOpenNearestDoor();
        if (wc.Population?.Run==true || !door && !cloth) return;
        Camera cam = Camera.main;
        if (cam == null && Camera.allCamerasCount > 0) cam = Camera.allCameras[0];
        if (cam == null) return;
        Ray ray = cam.ScreenPointToRay(mouse);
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
