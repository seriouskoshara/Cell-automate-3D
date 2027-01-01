using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Cell Automate 3D/Block Model")]
public partial class BlockModel : ScriptableObject
{
    // Coordinates are in world cells, independent of the current editing grid.
    [Serializable]
    public struct Block
    {
        public Vector3 min;
        public int divisions;
        public int materialId;
        public bool clothPin;
        [SerializeField] internal byte houseFinish;
        // Zero = cube. A wedge keeps the half with dot(slope, localPosition) <= 0.
        public Vector3Int slope;
        public bool IsWedge => slope.sqrMagnitude == 2;
        public Vector3 Centroid => Box.center - (IsWedge ? (Vector3)slope * (Size / 6) : Vector3.zero);

        public void Turn(int axis)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            int tmp = slope[u];
            slope[u] = -slope[v];
            slope[v] = tmp;
        }

        public bool Hit(Ray ray, out float distance)
        {
            var box = Box;
            if (!box.IntersectRay(ray, out distance)) return false;
            if (!IsWedge) return true;
            float side = Vector3.Dot(slope, ray.GetPoint(distance) - box.center);
            if (side <= Size * .00001f) return true;
            float speed = Vector3.Dot(slope, ray.direction);
            if (speed >= -1e-7f) return false;
            distance -= side / speed;
            Vector3 p = ray.GetPoint(distance) - box.center;
            float limit = Size * .50005f;
            return Mathf.Abs(p.x) <= limit && Mathf.Abs(p.y) <= limit && Mathf.Abs(p.z) <= limit;
        }

        public bool OnSlope(Vector3 contact) => IsWedge &&
            Mathf.Abs(Vector3.Dot(slope, contact - Box.center)) <= Size * .0001f;

        public Vector3 FaceCenter(int axis, Vector3 contact)
        {
            if (OnSlope(contact)) return Box.center;
            var c = IsWedge && slope[axis] == 0 ? Centroid : Box.center;
            c[axis] = contact[axis] > Box.center[axis] ? Box.max[axis] : min[axis];
            return c;
        }
        public int partId; // 0 is the fixed base, including blocks from older assets.

        public float Size => 1f / divisions;
        public Bounds Box => new Bounds(min + Vector3.one * (Size / 2), Vector3.one * Size);

        public Block Reflected(int axis, float plane)
        {
            var copy = this;
            copy.min[axis] = 2 * plane - min[axis] - Size;
            copy.slope[axis] = -slope[axis];
            return copy;
        }

        public bool SameVolume(Block other) => divisions == other.divisions && slope == other.slope &&
            (min - other.min).sqrMagnitude <= Size * Size * 1e-8f;
    }

    public MaterialLibrary library;
    [Min(.05f)] public float mountedScale=1;
    [HideInInspector] public bool residentGrid;
    [HideInInspector] public bool anatomyShell;
    [HideInInspector] public bool checkShirt;
    // Arm girth, leg girth and fat thickness, independent of clothing.
    [HideInInspector] public Vector3 tissueScale;
    public List<Block> blocks = new List<Block>();

    [Serializable]
    public class Part
    {
        public int id, parentId;
        [HideInInspector] public bool flexibleJoint;
        public string name;
        public Vector3 pivot; // model cells in the rest pose
        public int axis = 2;
        public Vector3 lower = Vector3.one * -180;
        public Vector3 upper = Vector3.one * 180;
        public int mirrorId;

        internal Part Copy()=>(Part)MemberwiseClone();
        public Vector3 Limit(Vector3 value) => Vector3.Max(lower, Vector3.Min(upper, value));
    }

    public List<Part> parts = new List<Part>();

    [Serializable]
    public struct JointAngle
    {
        public int id;
        public Vector3 degrees;
    }

    [Serializable]
    public class SavedPose
    {
        public string name;
        public List<JointAngle> joints = new List<JointAngle>();
    }

    public BlockRig rig = new BlockRig();
    public List<BlockMotion> motions = new List<BlockMotion>();
    public string idleClip = "Покой", walkClip = "Ходьба", jumpClip = "Прыжок", shotClip = "Выстрел";
    public string reloadClip = "Перезарядка";
    public List<SavedPose> savedPoses = new List<SavedPose>();
    [SerializeField, HideInInspector] int lastPartId;

    public int AllocatePartId()
    {
        foreach (var p in parts) lastPartId = Mathf.Max(lastPartId, p.id);
        return ++lastPartId;
    }

    public SavedPose Capture(string title, Dictionary<int, Vector3> angles)
    {
        var result = new SavedPose { name = title };
        foreach (var p in parts)
        {
            angles.TryGetValue(p.id, out var value);
            result.joints.Add(new JointAngle { id = p.id, degrees = p.Limit(value) });
        }
        return result;
    }

    public void Restore(SavedPose source, Dictionary<int, Vector3> angles, bool reflect = false)
    {
        angles.Clear();
        foreach (var joint in source.joints)
        {
            var p = GetPart(joint.id);
            if (p == null) continue;
            Vector3 value = joint.degrees;
            if (reflect)
            {
                p = GetPart(p.mirrorId) ?? p;
                value = new Vector3(value.x, -value.y, -value.z);
            }
            angles[p.id] = p.Limit(value);
        }
    }

    public Matrix4x4 JointPose(int id, Dictionary<int, Vector3> angles)
    {
        var pose = Matrix4x4.identity;
        for (int i = 0; id != 0 && i < parts.Count; i++)
        {
            var p = GetPart(id);
            if (p == null) break;
            if (angles.TryGetValue(id, out var value))
                pose = Matrix4x4.TRS(p.pivot, Quaternion.Euler(p.Limit(value)), Vector3.one)
                    * Matrix4x4.Translate(-p.pivot) * pose;
            id = p.parentId;
        }
        return pose;
    }

    [Serializable]
    public class Attachment
    {
        public string name;
        public string key;
        public BlockModel mounted;
        public string socketKey, socketName;

        internal Attachment Copy()=>(Attachment)MemberwiseClone();

        public bool Resolve(out Attachment socket)
        {
            socket = null;
            if (!mounted) return false;
            if (string.IsNullOrEmpty(socketName)) return true;
            socket = mounted.attachments.Find(p => string.IsNullOrEmpty(socketKey)
                ? p.name == socketName : p.key == socketKey);
            return socket != null;
        }
        public int partId;
        public Vector3 position, euler;

        public Matrix4x4 Rest => Matrix4x4.TRS(position, Quaternion.Euler(euler), Vector3.one);

        public void PlaceOnFace(Bounds box, int axis, Vector3 contact)
        {
            var normal = Vector3.zero;
            normal[axis] = contact[axis] >= box.center[axis] ? 1 : -1;
            position = box.center + normal * box.extents[axis];
            euler = Quaternion.LookRotation(normal, axis == 1 ? Vector3.forward : Vector3.up).eulerAngles;
        }

        public float MountScale => mounted && mounted.mountedScale>0 ? mounted.mountedScale : 1;
        // Масштабируем предмет вокруг его хвата. Точки редактора и позы
        // рук остаются в тех же координатах, что и у исходной модели.
        public Matrix4x4 Mount(Matrix4x4 ownerPose, Attachment guest)
            => ownerPose * Rest * Matrix4x4.Scale(Vector3.one*MountScale) *
                (guest == null ? Matrix4x4.identity : guest.Rest.inverse);
    }

    public List<Attachment> attachments = new List<Attachment>();
    public enum SwingPath { Sweep, Thrust, Overhead }
    [NonSerialized] public SwingPath swingPath;

    // Live growth replaces the entire voxel list. Instantiating the whole
    // resident first would serialize tens of thousands of discarded blocks.
    // Motion clips and saved poses are read-only during playback. Each actor
    // owns its skeleton, rig parameters and mount positions.
    internal BlockModel CloneRig()
    {
        var copy=CreateInstance<BlockModel>();
        copy.name=name+"(Clone)";
        copy.mountedScale=mountedScale;
        copy.residentGrid=residentGrid;copy.anatomyShell=anatomyShell;
        copy.checkShirt=checkShirt;copy.tissueScale=tissueScale;
        copy.rig=rig?.Copy();copy.lastPartId=lastPartId;
        foreach(var part in parts)copy.parts.Add(part.Copy());
        foreach(var socket in attachments)copy.attachments.Add(socket.Copy());
        copy.motions.AddRange(motions);copy.savedPoses.AddRange(savedPoses);
        copy.idleClip=idleClip;copy.walkClip=walkClip;copy.jumpClip=jumpClip;
        copy.shotClip=shotClip;copy.reloadClip=reloadClip;copy.swingPath=swingPath;
        return copy;
    }

    public bool CanMount(BlockModel guest)
    {
        if (!guest) return false;
        var seen = new HashSet<BlockModel>();
        var stack = new Stack<BlockModel>();
        stack.Push(guest);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (item == this) return false;
            if (!seen.Add(item)) continue;
            foreach (var socket in item.attachments)
                if (socket.mounted) stack.Push(socket.mounted);
        }
        return true;
    }

    public static bool TouchingFace(Block a, Block b) => Contact(a, b) == 1;

    // Axis-aligned faces, diagonal faces and pairs of diagonal edges have
    // separating axes with components in {-1,0,1}, up to scale and sign.
    static readonly Vector3[] extraAxes = {
        new Vector3(1,1,0), new Vector3(1,-1,0), new Vector3(1,0,1), new Vector3(1,0,-1),
        new Vector3(0,1,1), new Vector3(0,1,-1), new Vector3(1,1,1), new Vector3(1,1,-1),
        new Vector3(1,-1,1), new Vector3(1,-1,-1)
    };

    static float Support(Block b, Vector3 direction, float radius)
        => b.IsWedge && Vector3.Dot(b.slope, direction) == 2 ? radius - b.Size : radius;

    // -1 separated, 0 intersecting interiors, 1 common face, >=2 edge or corner.
    public static int Contact(Block a, Block b)
    {
        float epsilon = Mathf.Min(a.Size, b.Size) * .0001f;
        int contacts = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            float delta = b.min[axis] - a.min[axis];
            float overlap = Mathf.Min(a.Size, delta + b.Size) - Mathf.Max(0, delta);
            if (overlap < -epsilon) return -1;
            if (overlap <= epsilon) contacts++;
        }
        if (!a.IsWedge && !b.IsWedge) return contacts;
        Vector3 offset = b.Box.center - a.Box.center;
        foreach (var axis in extraAxes)
        {
            float half = axis.sqrMagnitude * .5f;
            float d = Vector3.Dot(offset, axis);
            float pos = Support(a, axis, half*a.Size) + Support(b, -axis, half*b.Size) - d;
            float neg = Support(a, -axis, half*a.Size) + Support(b, axis, half*b.Size) + d;
            float overlap = Mathf.Min(pos, neg);
            if (overlap < -epsilon) return -1;
            if (overlap <= epsilon) contacts++;
        }
        return contacts;
    }

    public Part GetPart(int id)
    {
        // Частый путь решателя ног и рук. У редакторских моделей порядок произвольный.
        if ((uint)(id-1)<parts.Count && parts[id-1].id==id) return parts[id-1];
        foreach (var part in parts) if (part.id==id) return part;
        return null;
    }

    public bool CanParent(int id, int parent)
    {
        if (id <= 0 || GetPart(id) == null) return false;
        for (int i = 0; i <= parts.Count; i++)
        {
            if (parent == 0) return true;
            if (parent == id) return false;
            var p = GetPart(parent);
            if (p == null) return false;
            parent = p.parentId;
        }
        return false;
    }

    public void AssignPart(IEnumerable<int> indices, int id)
    {
        if (id != 0 && GetPart(id) == null) return;
        foreach (int i in indices)
        {
            var b = blocks[i];
            b.partId = id;
            blocks[i] = b;
        }
    }

    public void DissolvePart(int id)
    {
        var part = GetPart(id);
        if (part == null) return;
        lastPartId = Mathf.Max(lastPartId, id);
        foreach (var p in parts) if (p.mirrorId == id) p.mirrorId = 0;
        foreach (var clip in motions)
        {
            foreach (var k in clip.keys) k.joints.RemoveAll(j => j.id == id);
            clip.keys.RemoveAll(k => k.joints.Count == 0);
        }
        foreach (var saved in savedPoses) saved.joints.RemoveAll(j => j.id == id);
        foreach (var child in parts)
            if (child.parentId == id) child.parentId = part.parentId;
        foreach (var point in attachments)
            if (point.partId == id) point.partId = part.parentId;
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.partId != id) continue;
            b.partId = part.parentId;
            blocks[i] = b;
        }
        parts.Remove(part);
    }

    public Matrix4x4 Pose(int id, Dictionary<int, float> angles)
    {
        var pose = Matrix4x4.identity;
        for (int i = 0; id != 0 && i < parts.Count; i++)
        {
            var p = GetPart(id);
            if (p == null) break;
            if (angles.TryGetValue(id, out float angle) && angle != 0)
            {
                var axis = Vector3.zero;
                axis[p.axis] = 1;
                pose = Matrix4x4.TRS(p.pivot, Quaternion.AngleAxis(angle, axis), Vector3.one)
                    * Matrix4x4.Translate(-p.pivot) * pose;
            }
            id = p.parentId;
        }
        return pose;
    }

    public int FindVolume(Block target)
    {
        for (int i = 0; i < blocks.Count; i++)
            if (blocks[i].SameVolume(target)) return i;
        return -1;
    }

    public bool CanPlacePair(Block first, Block second, int axis)
    {
        return CanPlace(first) && (first.SameVolume(second) ||
            (Contact(first, second) != 0 && CanPlace(second)));
    }

    public static Block At(Vector3 point, int grid, int brush, int materialId)
    {
        return new Block {
            min = (Vector3)Vector3Int.FloorToInt(point * grid) / grid,
            divisions = brush, materialId = materialId
        };
    }

    public bool CanPlace(Block next, HashSet<int> ignored = null)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            if (ignored != null && ignored.Contains(index)) continue;
            if (Contact(blocks[index], next) == 0) return false;
        }
        return true;
    }

    // Rigid quarter turns preserve all internal distances, including mixed block sizes.
    public bool PreviewGroup(HashSet<int> indices, Vector3 offset, Vector3Int turns,
        bool copy, List<Block> output)
    {
        output.Clear();
        Bounds bounds = default;
        bool first = true;
        foreach (int i in indices)
        {
            if (i < 0 || i >= blocks.Count) return false;
            if (first) bounds = blocks[i].Box;
            else bounds.Encapsulate(blocks[i].Box);
            first = false;
        }
        bool valid = !first;
        foreach (int i in indices)
        {
            var b = blocks[i];
            var p = b.Box.center - bounds.center;
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                for (int k = 0; k < (turns[axis] % 4 + 4) % 4; k++)
                {
                    float tmp = p[u];
                    b.Turn(axis);
                    p[u] = -p[v];
                    p[v] = tmp;
                }
            }
            if (turns != Vector3Int.zero) b.min = bounds.center + p - Vector3.one * (b.Size / 2);
            b.min += offset;
            output.Add(b);
            if (valid && (copy || indices.Count != blocks.Count) &&
                !CanPlace(b, copy ? null : indices)) valid = false;
        }
        return valid;
    }
}

public static class BlockShapes
{
    public enum Shape { Single, Box, Sphere, Cylinder, Line }
    public const int Limit = 4096;

    // Integer offsets keep each shape on the first block's lattice even with a finer snap grid.
    public static bool Generate(Shape shape, Vector3Int end, int axis, List<Vector3Int> cells)
    {
        cells.Clear();
        if (shape == Shape.Single) { cells.Add(Vector3Int.zero); return true; }
        if (((Vector3)end).sqrMagnitude > 3f * Limit * Limit) return false;
        int n = Mathf.Max(Mathf.Abs(end.x), Mathf.Max(Mathf.Abs(end.y), Mathf.Abs(end.z)));
        if (n >= Limit) return false;
        if (shape == Shape.Line)
        {
            for (int i = 0; i <= n; i++)
                cells.Add(Vector3Int.RoundToInt((Vector3)end * (i / (float)Mathf.Max(n, 1))));
            return true;
        }

        var lo = Vector3Int.Min(Vector3Int.zero, end);
        var hi = Vector3Int.Max(Vector3Int.zero, end);
        int radius = 0;
        if (shape == Shape.Sphere || shape == Shape.Cylinder)
        {
            var radial = end;
            if (shape == Shape.Cylinder) radial[axis] = 0;
            radius = Mathf.RoundToInt(radial.magnitude);
            if (radius > 64) return false;
            for (int i = 0; i < 3; i++)
                if (shape == Shape.Sphere || i != axis) { lo[i] = -radius; hi[i] = radius; }
        }
        for (int x = lo.x; x <= hi.x; x++)
        for (int y = lo.y; y <= hi.y; y++)
        for (int z = lo.z; z <= hi.z; z++)
        {
            var p = new Vector3Int(x, y, z);
            var radial = p;
            if (shape == Shape.Cylinder) radial[axis] = 0;
            if (shape != Shape.Box && radial.sqrMagnitude > radius * radius) continue;
            if (cells.Count == Limit) { cells.Clear(); return false; }
            cells.Add(p);
        }
        return true;
    }

    public static bool Build(BlockModel model, BlockModel.Block start, List<Vector3Int> cells,
        int mirrorAxis, float plane, List<BlockModel.Block> result, HashSet<Vector3Int> occupied)
    {
        result.Clear();
        occupied.Clear();
        bool valid = true;
        foreach (var p in cells)
        {
            var b = start;
            b.min += (Vector3)p / start.divisions;
            result.Add(b);
            occupied.Add(p);
            if (valid && !model.CanPlace(b)) valid = false;
        }
        if (mirrorAxis < 0) return valid;

        // Only the reflected axis can be off the source lattice.
        float shift = (plane - start.min[mirrorAxis]) * 2 * start.divisions - 1;
        int nearest = Mathf.RoundToInt(shift);
        bool aligned = Mathf.Abs(shift - nearest) <= .0001f;
        for (int i = 0; i < cells.Count; i++)
        {
            var p = cells[i];
            p[mirrorAxis] = nearest - p[mirrorAxis];
            if (aligned && occupied.Contains(p))
            {
                if (start.slope[mirrorAxis] != 0) valid = false;
                continue;
            }
            if (!aligned)
            {
                if (occupied.Contains(p)) valid = false;
                p[mirrorAxis] += shift > nearest ? 1 : -1;
                if (occupied.Contains(p)) valid = false;
            }
            var twin = result[i].Reflected(mirrorAxis, plane);
            result.Add(twin);
            if (valid && !model.CanPlace(twin)) valid = false;
        }
        return valid;
    }
}


