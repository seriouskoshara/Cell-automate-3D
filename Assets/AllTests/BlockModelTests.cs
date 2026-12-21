using System.Text;
using UnityEngine;

public static class BlockModelTests
{
    public static void Run(StringBuilder sb)
    {
        var model = ScriptableObject.CreateInstance<BlockModel>();
        try
        {
            var a = BlockModel.At(Vector3.zero, 2, 2, 1);
            model.blocks.Add(a);
            var b = BlockModel.At(new Vector3(.51f, .14f, .01f), 16, 3, 2);
            if (b.min != new Vector3(.5f, .125f, 0) || !model.CanPlace(b))
                throw new System.Exception("Manual snap / touching faces");
            model.blocks.Add(b);
            if (model.CanPlace(BlockModel.At(Vector3.one * .25f, 4, 8, 2)))
                throw new System.Exception("Overlap");
            var c = BlockModel.At(Vector3.left * .01f, 3, 3, 1);
            if (!model.CanPlace(c) || c.min.x != -1f/3 || model.blocks[0].Size != .5f)
                throw new System.Exception("Negative snap / geometry change");
            string json = JsonUtility.ToJson(model);
            model.blocks.Clear();
            JsonUtility.FromJsonOverwrite(json, model);
            if (model.blocks.Count != 2 || model.blocks[1].divisions != 3 || model.blocks[1].materialId != 2)
                throw new System.Exception("Serialization");
            model.blocks.Clear();
            for (int axis = 0; axis < 3; axis++)
            {
                var twin = b.Reflected(axis, b.min[axis]);
                if (!model.CanPlacePair(b, twin, axis) ||
                    !b.SameVolume(twin.Reflected(axis, b.min[axis])) ||
                    !b.SameVolume(b.Reflected(axis, b.Box.center[axis])) ||
                    model.CanPlacePair(b, b.Reflected(axis, b.min[axis] + b.Size / 4), axis))
                    throw new System.Exception("Reflection / partial overlap");
                model.blocks.Add(twin);
                if (model.FindVolume(twin) != 0 || model.CanPlacePair(b, twin, axis))
                    throw new System.Exception("Occupied mirror");
                model.blocks.Clear();
            }
            model.blocks.Add(a);
            if (model.FindVolume(BlockModel.At(Vector3.zero, 4, 4, 1)) != -1)
                throw new System.Exception("Different size");
            model.blocks.Clear();
            var cells = new System.Collections.Generic.List<Vector3Int>();
            var result = new System.Collections.Generic.List<BlockModel.Block>();
            var occupied = new System.Collections.Generic.HashSet<Vector3Int>();
            void Check(BlockShapes.Shape shape, Vector3Int end, int axis, int count)
            {
                if (!BlockShapes.Generate(shape, end, axis, cells) || cells.Count != count ||
                    new System.Collections.Generic.HashSet<Vector3Int>(cells).Count != count)
                    throw new System.Exception("Shape " + shape);
            }
            Check(BlockShapes.Shape.Sphere, Vector3Int.left, 1, 7);
            Check(BlockShapes.Shape.Line, new Vector3Int(-5, 2, 1), 1, 6);
            Check(BlockShapes.Shape.Line, Vector3Int.zero, 1, 1);
            for (int axis = 0; axis < 3; axis++)
            {
                var end = Vector3Int.zero;
                end[axis] = -2;
                end[(axis + 1) % 3] = 1;
                Check(BlockShapes.Shape.Cylinder, end, axis, 15);
            }
            if (BlockShapes.Generate(BlockShapes.Shape.Box, Vector3Int.one * 20, 1, cells))
                throw new System.Exception("Shape limit");
            Check(BlockShapes.Shape.Box, new Vector3Int(-1, 1, 2), 1, 12);
            if (!BlockShapes.Build(model, a, cells, 0, 0, result, occupied) || result.Count != 12 ||
                BlockShapes.Build(model, a, cells, 0, .1f, result, occupied))
                throw new System.Exception("Mirrored overlap");
            model.blocks.Add(a);
            if (BlockShapes.Build(model, a, cells, -1, 0, result, occupied) || model.blocks.Count != 1)
                throw new System.Exception("Occupied shape");
            model.blocks.Add(b);
            var group = new System.Collections.Generic.HashSet<int> { 0, 1 };
            if (model.PreviewGroup(group, Vector3.zero, Vector3Int.zero, true, result) ||
                !model.PreviewGroup(group, Vector3.right, Vector3Int.zero, true, result) ||
                result[1].materialId != b.materialId || result[1].divisions != b.divisions ||
                result[0].min != Vector3.right || model.blocks.Count != 2)
                throw new System.Exception("Group copy");
            var original = model.blocks.ToArray();
            for (int axis = 0; axis < 3; axis++)
            {
                var turn = Vector3Int.zero;
                turn[axis] = 1;
                for (int k = 0; k < 4; k++)
                {
                    if (!model.PreviewGroup(group, Vector3.zero, turn, false, result))
                        throw new System.Exception("Group rotation");
                    model.blocks[0] = result[0];
                    model.blocks[1] = result[1];
                }
                if (!result[0].SameVolume(original[0]) || !result[1].SameVolume(original[1]))
                    throw new System.Exception("Rotation drift");
            }
            group.Remove(1);
            if (model.PreviewGroup(group, Vector3.right * .5f, Vector3Int.zero, false, result) ||
                !model.PreviewGroup(group, Vector3.left * .1f, Vector3Int.zero, false, result))
                throw new System.Exception("Group collision");
            model.parts.Add(new BlockModel.Part { id = 1, pivot = Vector3.zero });
            model.parts.Add(new BlockModel.Part { id = 2, parentId = 1, pivot = Vector3.right });
            model.AssignPart(group, 2);
            if (model.CanParent(1, 2) || model.CanParent(2, 2) || !model.CanParent(2, 1))
                throw new System.Exception("Part hierarchy");
            var angles = new System.Collections.Generic.Dictionary<int, float> { {1, 90}, {2, 90} };
            if (model.Pose(2, angles).MultiplyPoint3x4(Vector3.right * 2) != new Vector3(-1, 1, 0))
                throw new System.Exception("Nested pivot");
            var socket = new BlockModel.Attachment { partId = 2, name = "Grip" };
            model.attachments.Add(socket);
            var guest = new BlockModel.Attachment { position = Vector3.up, euler = new Vector3(30, 60, 90) };
            for (int i = 0; i < 3; i++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var normal = Vector3.zero;
                normal[i] = sign;
                socket.PlaceOnFace(a.Box, i, a.Box.center + normal);
                if (socket.position != a.Box.center + normal * a.Size / 2 ||
                    socket.Rest.MultiplyVector(Vector3.forward) != normal)
                    throw new System.Exception("Face orientation");
                var pose = model.Pose(2, angles);
                var mount = socket.Mount(pose, guest);
                if (mount.MultiplyPoint3x4(guest.position) != pose.MultiplyPoint3x4(socket.position) ||
                    (mount * guest.Rest).MultiplyVector(Vector3.forward) != pose.MultiplyVector(normal))
                    throw new System.Exception("Mount pose");
            }
            model.DissolvePart(2);
            if (socket.partId != 1) throw new System.Exception("Attachment reassignment");
            if (model.blocks[0].partId != 1 || model.blocks.Count != 2 || model.blocks[1].partId != 0)
                throw new System.Exception("Dissolve part");
            if (!BlockModel.TouchingFace(a, b) ||
                BlockModel.TouchingFace(a, BlockModel.At(new Vector3(.5f,.5f,0), 4, 4, 1)) ||
                BlockModel.TouchingFace(a, BlockModel.At(Vector3.one * .5f, 4, 4, 1)))
                throw new System.Exception("Fill must cross faces only");
            var mounted = ScriptableObject.CreateInstance<BlockModel>();
            try
            {
                var grip = new BlockModel.Attachment { name = "Grip", key = "test-grip" };
                mounted.attachments.Add(grip);
                socket.mounted = mounted;
                socket.socketKey = grip.key;
                socket.socketName = grip.name;
                grip.name = "Renamed";
                if (!socket.Resolve(out var resolved) || resolved != grip ||
                    !model.CanMount(mounted) || mounted.CanMount(model) || model.CanMount(model))
                    throw new System.Exception("Assembly link or cycle");
                mounted.attachments.Clear();
                if (socket.Resolve(out _)) throw new System.Exception("Missing socket");
            }
            finally { Object.DestroyImmediate(mounted); }
            CheckWedges(model);
            model.parts.Clear();
            var left = new BlockModel.Part { id = 1, mirrorId = 2, upper = new Vector3(45,90,90) };
            model.parts.Add(left);
            model.parts.Add(new BlockModel.Part { id = 2, mirrorId = 1 });
            var xyz = new System.Collections.Generic.Dictionary<int,Vector3> { {1, new Vector3(80,20,30)} };
            var savedPose = model.Capture("Joint", xyz);
            model.Restore(savedPose, xyz, true);
            if (xyz[2] != new Vector3(45,-20,-30) || xyz[1] != Vector3.zero)
                throw new System.Exception("XYZ limits and pairing");
            model.Restore(savedPose, xyz);
            if (model.JointPose(1, xyz).MultiplyVector(Vector3.forward) != Quaternion.Euler(45,20,30)*Vector3.forward)
                throw new System.Exception("Pose restore");
            var clip = new BlockMotion { duration = 2, smooth = false };
            clip.SetKey(0, model.Capture("", xyz));
            xyz[1] = Vector3.zero;
            clip.SetKey(2, model.Capture("", xyz), 1);
            clip.Sample(model, 1, xyz);
            if (xyz[1] != new Vector3(22.5f,10,15)) throw new System.Exception("Motion sample");
            clip.events.Add(new BlockMotion.Marker { time = .25f, name = "step" });
            clip.Resize(4);
            clip.loop = true;
            int count = 0;
            float time = clip.Advance(3.75f, 5, _ => count++);
            if (count != 2 || time != .75f || clip.keys[1].time != 4) throw new System.Exception("Loop markers");
            CheckMesh(model);
            sb.AppendLine("BlockModel PASS");
        }
        finally { Object.DestroyImmediate(model); }
    }

    static void CheckMesh(BlockModel m)
    {
        void Surface(float expected)
        {
            var mesh = BlockModelMesh.Build(m, 0, out _);
            try
            {
                var t = mesh.triangles;
                var v = mesh.vertices;
                float area = 0;
                for (int i = 0; i < t.Length; i += 3)
                    area += Vector3.Cross(v[t[i+1]]-v[t[i]], v[t[i+2]]-v[t[i]]).magnitude/2;
                if (Mathf.Abs(area-expected) > .0001f) throw new System.Exception("Mesh area " + area + " expected " + expected);
            }
            finally { Object.DestroyImmediate(mesh); }
        }
        m.blocks.Clear();
        var a = BlockModel.At(Vector3.zero, 1, 1, 1);
        m.blocks.Add(a);
        m.blocks.Add(BlockModel.At(Vector3.right, 1, 1, 2));
        Surface(10);
        m.blocks[1] = BlockModel.At(Vector3.right, 2, 2, 2);
        Surface(7);
        var b = m.blocks[1];
        b.partId = 1;
        m.blocks[1] = b;
        Surface(6);
        a.slope = new Vector3Int(1,1,0);
        m.blocks[0] = a;
        Surface(3 + Mathf.Sqrt(2));
        a.slope = -a.slope;
        m.blocks[1] = a;
        Surface(6);
    }

    static void CheckWedges(BlockModel model)
    {
        var directions = new System.Collections.Generic.List<Vector3Int>();
        for (int zero = 0; zero < 3; zero++)
        for (int i = -1; i <= 1; i += 2)
        for (int j = -1; j <= 1; j += 2)
        {
            var n = Vector3Int.zero;
            n[(zero + 1) % 3] = i;
            n[(zero + 2) % 3] = j;
            directions.Add(n);
        }
        var cube = BlockModel.At(Vector3.zero, 1, 1, 1);
        foreach (var n in directions)
        {
            var wedge = cube;
            wedge.slope = n;
            model.blocks.Clear();
            model.blocks.Add(wedge);
            if (model.CanPlace(cube)) throw new System.Exception("Cube overlaps wedge");
            foreach (var other in directions)
            {
                var half = wedge;
                half.slope = other;
                half.materialId = 2;
                if (model.CanPlace(half) != (other == -n) ||
                    BlockModel.TouchingFace(wedge, half) != (other == -n))
                    throw new System.Exception("Wedge contact " + n + " / " + other);
            }
            for (int axis = 0; axis < 3; axis++)
            {
                var turned = wedge;
                turned.Turn(axis);
                if (!directions.Contains(turned.slope) ||
                    !wedge.Reflected(axis, 0).Reflected(axis, 0).SameVolume(wedge))
                    throw new System.Exception("Wedge orientation");
                if (n[axis] != 0) continue;
                var dir = Vector3.zero;
                dir[axis] = 1;
                if (wedge.Hit(new Ray(cube.Box.center + (Vector3)n * .25f - dir, dir), out _) ||
                    !wedge.Hit(new Ray(cube.Box.center - (Vector3)n * .25f - dir, dir), out _))
                    throw new System.Exception("Wedge picking");
            }
            var ray = new Ray(cube.Box.center + (Vector3)n, -(Vector3)n);
            if (!wedge.Hit(ray, out float distance) || !wedge.OnSlope(ray.GetPoint(distance)))
                throw new System.Exception("Slope picking");
            var small = cube;
            small.divisions = 2;
            small.min = cube.Box.center + (Vector3)n * .25f - Vector3.one * .25f;
            if (!model.CanPlace(small)) throw new System.Exception("Free wedge corner");
            small.min -= (Vector3)n * .1f;
            if (model.CanPlace(small)) throw new System.Exception("Mixed resolution overlap");
        }
        var first = model.blocks[0];
        var second = first;
        second.slope = -first.slope;
        second.materialId = 2;
        model.blocks.Add(second);
        string json = JsonUtility.ToJson(model);
        model.blocks.Clear();
        JsonUtility.FromJsonOverwrite(json, model);
        if (model.FindVolume(first) != 0 || model.FindVolume(second) != 1 ||
            model.blocks[0].materialId != 1 || model.blocks[1].materialId != 2)
            throw new System.Exception("Wedge serialization");
        var pair = new System.Collections.Generic.HashSet<int> { 0, 1 };
        var rotated = new System.Collections.Generic.List<BlockModel.Block>();
        if (!model.PreviewGroup(pair, Vector3.up, Vector3Int.right, false, rotated) ||
            rotated[0].slope != -rotated[1].slope || rotated[0].slope == first.slope ||
            !BlockModel.TouchingFace(rotated[0], rotated[1]))
            throw new System.Exception("Wedge pair transform");
    }

    public static void Batch()
    {
        var sb = new StringBuilder();
        Run(sb);
        Debug.Log(sb.ToString());
    }
}


