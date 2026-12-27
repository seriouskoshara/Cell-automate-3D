using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Группируем целые сегменты по материалу. При движении меняются только позиции и базисы граней.
public sealed class ClothSurface
{
    readonly List<MatDef> materials = new List<MatDef>();
    public IReadOnlyList<MatDef> Materials => materials;
    Vector3[] positions, directions;
    Vector4[] tangents;
    Vector2[] uv;
    List<List<int>> groups;
    ClothSimulation owner;
    Mesh target;
    int holes, materialVersion;
    public const int StateWidth = 128;

    public void Build(Mesh mesh, ClothSimulation sim, Vector3 origin, bool staticNet = false)
    {
        Prepare(mesh,sim,origin,staticNet);
        Upload(mesh);
    }

    // У каждого полотна свои буферы. Свойства Unity Mesh доступны только в Upload.
    internal void Prepare(Mesh mesh, ClothSimulation sim, Vector3 origin, bool staticNet = false)
    {
        bool changed = owner != sim || !ReferenceEquals(target, mesh);
        bool rebuild = staticNet || changed || holes != sim.Holes || materialVersion != sim.MaterialVersion;
        int[] hidden = staticNet ? new int[sim.SegmentCount] : null;
        if (rebuild)
        {
            if (changed) materials.Clear();
            owner = sim; target = mesh; holes = sim.Holes; materialVersion = sim.MaterialVersion;
            int n = 0;
            for (int i=0; i<sim.SegmentCount; i++)
            {
                if (!sim.Visible(i)) continue;
                n += 24;
                if (!staticNet) continue;
                int mask = hidden[i] = sim.CoveredFaces(i);
                for (; mask!=0; mask &= mask-1) n -= 4;
            }
            positions = new Vector3[n]; directions = new Vector3[n]; tangents = new Vector4[n];
            uv = new Vector2[n];
            groups = new List<List<int>>();
            foreach (var m in materials) groups.Add(new List<int>());
        }
        int vertex = 0;
        for (int i=0; i<sim.SegmentCount; i++)
        {
            if (!sim.Visible(i)) continue;
            List<int> indices = null;
            if (rebuild)
            {
                var m = sim.Material(i);
                int slot = materials.IndexOf(m);
                if (slot < 0) { slot = materials.Count; materials.Add(m); groups.Add(new List<int>()); }
                indices = groups[slot];
            }
            sim.Segment(i, out var center, out var rotation, out var size);
            center -= origin;
            Vector3 half = size*.5f;
            // Три оси и восемь углов общие для всех шести граней.
            var x = rotation * Vector3.right;
            var y = rotation * Vector3.up;
            var z = rotation * Vector3.forward;
            var dx = x * half.x;
            var dy = y * half.y;
            var dz = z * half.z;
            var a = center-dx-dy; var b = center+dx-dy;
            var c = center+dx+dy; var d = center-dx+dy;
            var a0 = a-dz; var b0 = b-dz; var c0 = c-dz; var d0 = d-dz;
            var a1 = a+dz; var b1 = b+dz; var c1 = c+dz; var d1 = d+dz;
            int mask = staticNet ? hidden[i] : 0;
            if ((mask & 1)==0) Face(x,-z,b1,b0,c0,c1);
            if ((mask & 2)==0) Face(-x,z,a0,a1,d1,d0);
            if ((mask & 4)==0) Face(y,-x,c0,d0,d1,c1);
            if ((mask & 8)==0) Face(-y,x,a0,b0,b1,a1);
            if ((mask & 16)==0) Face(z,x,a1,b1,c1,d1);
            if ((mask & 32)==0) Face(-z,-x,b0,a0,d0,c0);

            void Face(Vector3 normal, Vector3 right, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
            {
                positions[vertex] = p0; positions[vertex+1] = p1;
                positions[vertex+2] = p2; positions[vertex+3] = p3;
                directions[vertex] = directions[vertex+1] = directions[vertex+2] = directions[vertex+3] = normal;
                tangents[vertex] = tangents[vertex+1] = tangents[vertex+2] = tangents[vertex+3] =
                    new Vector4(right.x,right.y,right.z,1);
                if (rebuild)
                {
                    indices.Add(vertex); indices.Add(vertex+1); indices.Add(vertex+2);
                    indices.Add(vertex); indices.Add(vertex+2); indices.Add(vertex+3);
                    // Целые смещения UV кодируют адрес состояния сегмента.
                    var offset = new Vector2(i%StateWidth*2,i/StateWidth*2);
                    uv[vertex] = offset; uv[vertex+1] = offset + Vector2.right;
                    uv[vertex+2] = offset + Vector2.one; uv[vertex+3] = offset + Vector2.up;
                }
                vertex += 4;
            }
        }
        if (staticNet) owner = null;
    }

    internal void Upload(Mesh mesh)
    {
        if (groups != null)
        {
            mesh.Clear();
            mesh.indexFormat = positions.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        }
        mesh.vertices = positions; mesh.normals = directions; mesh.tangents = tangents;
        if (groups != null)
        {
            mesh.uv = uv;
            mesh.subMeshCount = groups.Count;
            for (int i=0; i<groups.Count; i++) mesh.SetTriangles(groups[i],i,false);
            groups = null;
            uv = null;
        }
        mesh.RecalculateBounds();
    }
}
