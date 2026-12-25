using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Группируем целые сегменты по материалу. При движении меняются только позиции и базисы граней.
public sealed class ClothSurface
{
    static readonly Vector3[] normals = { Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back };
    static readonly Vector2[] corners = { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
    readonly List<MatDef> materials = new List<MatDef>();
    public IReadOnlyList<MatDef> Materials => materials;
    Vector3[] positions, directions;
    Vector4[] tangents;
    ClothSimulation owner;
    Mesh target;
    int holes, materialVersion;
    public const int StateWidth = 128;

    public void Build(Mesh mesh, ClothSimulation sim, Vector3 origin)
    {
        bool rebuild = owner != sim || target != mesh || holes != sim.Holes || materialVersion != sim.MaterialVersion;
        Vector2[] uv = null;
        List<List<int>> groups = null;
        if (rebuild)
        {
            if (owner != sim || target != mesh) materials.Clear();
            owner = sim; target = mesh; holes = sim.Holes; materialVersion = sim.MaterialVersion;
            int n = 0;
            for (int i=0; i<sim.SegmentCount; i++)
                if (sim.Visible(i)) n += 24;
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
            foreach (var axis in normals)
            {
                Vector3 normal = rotation * axis;
                Vector3 localUp = axis.y == 0 ? Vector3.up : Vector3.forward;
                Vector3 localRight = Vector3.Cross(localUp,axis);
                Vector3 right = rotation * localRight;
                Vector3 face = center + normal * Mathf.Abs(Vector3.Dot(axis,half));
                Vector3 dx = right * Mathf.Abs(Vector3.Dot(localRight,half));
                Vector3 dy = rotation * localUp * Vector3.Dot(localUp,half);
                if (rebuild)
                {
                    indices.Add(vertex); indices.Add(vertex+1); indices.Add(vertex+2);
                    indices.Add(vertex); indices.Add(vertex+2); indices.Add(vertex+3);
                }
                foreach (var corner in corners)
                {
                    positions[vertex] = face + dx*(2*corner.x-1) + dy*(2*corner.y-1);
                    directions[vertex] = normal;
                    tangents[vertex] = new Vector4(right.x,right.y,right.z,1);
                    // Целые смещения UV кодируют адрес состояния сегмента, сохраняя локальную развёртку.
                    if (rebuild) uv[vertex] = corner + new Vector2(i%StateWidth*2,i/StateWidth*2);
                    vertex++;
                }
            }
        }
        if (rebuild)
        {
            mesh.Clear();
            mesh.indexFormat = vertex > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        }
        mesh.vertices = positions; mesh.normals = directions; mesh.tangents = tangents;
        if (rebuild)
        {
            mesh.uv = uv;
            mesh.subMeshCount = groups.Count;
            for (int i=0; i<groups.Count; i++) mesh.SetTriangles(groups[i],i,false);
        }
        mesh.RecalculateBounds();
    }
}
