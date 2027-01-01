using System.Collections.Generic;
using UnityEngine;

// Mesh vertices stay in model-cell coordinates. Only faces of the same rigid part occlude each other.
public static class BlockModelMesh
{
    class Face
    {
        public List<Vector3> corners;
        public Vector3 normal;
        public Color color;
        public Bounds bounds;
        public float size;
    }

    static readonly Vector3[] unit = {
        new Vector3(0,0,0), new Vector3(1,0,0), new Vector3(0,1,0), new Vector3(1,1,0),
        new Vector3(0,0,1), new Vector3(1,0,1), new Vector3(0,1,1), new Vector3(1,1,1)
    };
    static readonly int[][] cube = { new[]{0,2,3,1}, new[]{4,5,7,6}, new[]{0,1,5,4},
        new[]{0,4,6,2}, new[]{1,3,7,5}, new[]{2,6,7,3} };
    static readonly int[][] wedge = { new[]{0,2,1}, new[]{4,5,6}, new[]{0,1,5,4}, new[]{0,4,6,2}, new[]{1,2,6,5} };

    // Signed permutation (no floating-point rotations on matching seams).
    static Vector3 Corner(BlockModel.Block b, int index)
    {
        Vector3 u = unit[index];
        if (!b.IsWedge) return b.min + u * b.Size;
        int i = b.slope.x == 0 ? 1 : 0;
        var x = Vector3.zero;
        x[i] = b.slope[i];
        var y = (Vector3)b.slope - x;
        Vector3 p = x*(u.x-.5f) + y*(u.y-.5f) + Vector3.Cross(x,y)*(u.z-.5f);
        return b.min + (p + Vector3.one*.5f)*b.Size;
    }

    static List<Vector3> Clip(List<Vector3> poly, Vector3 start, Vector3 inward, bool inside, float tolerance)
    {
        var result = new List<Vector3>();
        var a = poly[poly.Count-1];
        float D(Vector3 p)
        {
            float d = Vector3.Dot(p-start, inward);
            return Mathf.Abs(d) <= tolerance ? 0 : d;
        }
        float da = D(a);
        foreach (var b in poly)
        {
            float db = D(b);
            if (da*db < 0) result.Add(Vector3.Lerp(a,b,da/(da-db)));
            if (inside ? db >= 0 : db <= 0) result.Add(b);
            a = b;
            da = db;
        }
        return result;
    }

    static void Subtract(List<Vector3> poly, Face cut, List<List<Vector3>> output, float eps)
    {
        // Peel off the outside of each edge in order. Only the common interior is discarded.
        var remainder = poly;
        int initial = output.Count;
        var start = cut.corners[cut.corners.Count-1];
        foreach (var end in cut.corners)
        {
            var inward = Vector3.Cross(cut.normal, end-start).normalized;
            var outside = Clip(remainder, start, inward, false, eps);
            if (outside.Count >= 3) output.Add(outside);
            remainder = Clip(remainder, start, inward, true, eps);
            if (remainder.Count < 3)
            {
                output.RemoveRange(initial, output.Count-initial);
                output.Add(poly);
                return;
            }
            start = end;
        }
    }

    static (Vector3Int, int) Bucket(Face f, bool reverse)
    {
        var n = Vector3Int.RoundToInt(reverse ? -f.normal : f.normal);
        return (n, Mathf.RoundToInt(Vector3.Dot(n,f.corners[0])*1000));
    }

    public static Mesh Build(BlockModel model,int partId,out int originalTriangles)
        =>Build(model,partId,out originalTriangles,null);

    internal static Mesh Build(BlockModel model,int partId,out int originalTriangles,ActorMaterials substances,
        List<BlockModel.Block> group=null,bool game=false)
    {
        if(model.residentGrid && ResidentSurface.TryBuild(model,partId,out var surface,out originalTriangles,substances,group,game))
            return surface;
        var faces = new List<Face>();
        var byPlane = new Dictionary<(Vector3Int,int),List<Face>>();
        var palette = new Dictionary<int,Color>();
        if (model.library)
            foreach (var m in model.library.materials)
                if (m != null) palette[m.id] = m.color;
        originalTriangles = 0;
        var sourceSize=FurnitureFinish.SourceSize(model);
        foreach (var b in model.blocks)
        {
            if (b.partId != partId) continue;
            if (!palette.TryGetValue(b.materialId, out var color)) color = Color.magenta;
            var finish=FurnitureFinish.Source(model,b,sourceSize);
            if(finish!=Finish.Raw)color=VillagePalette.Color(finish);
            if(substances!=null) color=substances.Tint(b,color);
            foreach (var indices in b.IsWedge ? wedge : cube)
            {
                var points = new List<Vector3>(indices.Length);
                foreach (int i in indices) points.Add(Corner(b,i));
                originalTriangles += points.Count-2;
                var normal = Vector3.Cross(points[1]-points[0], points[2]-points[0]).normalized;
                var f = new Face { corners = points, normal = normal, color = color, size = b.Size,
                    bounds = new Bounds(points[0],Vector3.zero) };
                foreach (var p in points) f.bounds.Encapsulate(p);
                faces.Add(f);
                var key = Bucket(f,false);
                if (!byPlane.TryGetValue(key,out var list)) byPlane[key] = list = new List<Face>();
                list.Add(f);
            }
        }
        if (faces.Count == 0) return null;
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Color>();
        var indicesOut = new List<int>();
        foreach (var face in faces)
        {
            var fragments = new List<List<Vector3>> { face.corners };
            var key = Bucket(face,true);
            for (int k = -1; k <= 1 && fragments.Count > 0; k++)
            {
                if (!byPlane.TryGetValue((key.Item1,key.Item2+k),out var candidates)) continue;
                foreach (var cut in candidates)
                {
                    if (fragments.Count == 0) break;
                    float eps = Mathf.Min(face.size,cut.size)*.0001f;
                    if (Mathf.Abs(Vector3.Dot(face.normal,cut.corners[0]-face.corners[0])) > eps) continue;
                    var overlap = face.bounds.extents + cut.bounds.extents;
                    var d = face.bounds.center - cut.bounds.center;
                    int spans = 0;
                    for (int i=0;i<3;i++) if (overlap[i]-Mathf.Abs(d[i]) > eps) spans++;
                    if (spans < 2) continue;
                    var next = new List<List<Vector3>>();
                    foreach (var poly in fragments) Subtract(poly,cut,next,eps);
                    fragments = next;
                }
            }
            foreach (var poly in fragments)
            {
                int first = positions.Count;
                foreach (var p in poly) { positions.Add(p); normals.Add(face.normal); colors.Add(face.color); }
                for (int i=2;i<poly.Count;i++)
                {
                    if (Vector3.Cross(poly[i-1]-poly[0],poly[i]-poly[0]).sqrMagnitude == 0) continue;
                    indicesOut.Add(first); indicesOut.Add(first+i-1); indicesOut.Add(first+i);
                }
            }
        }
        var mesh = new Mesh { name = model.name + " #" + partId };
        if (positions.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(positions);
        mesh.SetColors(colors);
        mesh.SetNormals(normals);
        mesh.SetTriangles(indicesOut,0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
