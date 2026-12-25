using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Один бит на внешнюю грань. Поток сборки использует собственные строки,
// Unity Mesh обновляется только после завершения всех рабочих заданий.
internal sealed class ChunkShadow
{
    const int N = VoxelWorld.ChunkSize;
    const int Plane = N * N;
    [ThreadStatic] static uint[] scratch;
    uint[] previous;
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector3> normals = new List<Vector3>();
    readonly List<int> indices = new List<int>();
    Mesh mesh;
    bool pending;
    internal int Quads => indices.Count / 6;

    internal static uint[] Begin()
    {
        scratch ??= new uint[6 * Plane];
        Array.Clear(scratch, 0, scratch.Length);
        return scratch;
    }

    // Для каждой оси d координаты прямоугольника u,v идут циклически,
    // поэтому u × v всегда направлено вдоль положительной оси d.
    internal static void Add(uint[] rows, VoxelWorld w, bool[] solid, int x, int y, int z, int viewLimit=int.MaxValue)
    {
        int a = x & (N-1), b = y & (N-1), c = z & (N-1);
        int px = a*N + c, py = 2*Plane + b*N + a, pz = 4*Plane + c*N + b;
        if (x == w.MinX || !solid[w.g[w.Idx(x-1,y,z)]]) rows[px] |= 1u << b;
        if (x+1 == w.MaxX || !solid[w.g[w.Idx(x+1,y,z)]]) rows[px+Plane] |= 1u << b;
        if (y == 0 || !solid[w.g[w.Idx(x,y-1,z)]]) rows[py] |= 1u << c;
        if (y+1 == viewLimit || y+1 == w.sy || !solid[w.g[w.Idx(x,y+1,z)]]) rows[py+Plane] |= 1u << c;
        if (z == w.MinZ || !solid[w.g[w.Idx(x,y,z-1)]]) rows[pz] |= 1u << a;
        if (z+1 == w.MaxZ || !solid[w.g[w.Idx(x,y,z+1)]]) rows[pz+Plane] |= 1u << a;
    }

    internal bool Build(uint[] rows)
    {
        if (previous != null && rows.AsSpan().SequenceEqual(previous)) return false;
        previous ??= new uint[rows.Length];
        Array.Copy(rows, previous, rows.Length);
        vertices.Clear();
        normals.Clear();
        indices.Clear();
        for (int face = 0; face < 6; face++)
        {
            int d = face / 2, u = (d+1)%3, v = (d+2)%3;
            bool positive = (face & 1) != 0;
            Vector3 normal = Vector3.zero;
            normal[d] = positive ? 1 : -1;
            for (int slice = 0; slice < N; slice++)
            for (int row = 0; row < N; row++)
            {
                int start = face*Plane + slice*N + row;
                while (rows[start] != 0)
                {
                    uint bits = rows[start];
                    int col = CellOperations.PopFirst(ref bits);
                    int width = 1;
                    while (col+width < N && (bits & (1u << (col+width))) != 0) width++;
                    uint span = (uint.MaxValue >> (32-width)) << col;
                    int height = 0;
                    while (row+height < N && (rows[start+height] & span) == span)
                        rows[start+height++] &= ~span;
                    Vector3 p = Vector3.zero, du = Vector3.zero, dv = Vector3.zero;
                    p[d] = slice + (positive ? 1 : 0);
                    p[u] = col;
                    p[v] = row;
                    du[u] = width;
                    dv[v] = height;
                    int i = vertices.Count;
                    vertices.Add(p);
                    vertices.Add(p + (positive ? du : dv));
                    vertices.Add(p + du + dv);
                    vertices.Add(p + (positive ? dv : du));
                    for (int k = 0; k < 4; k++) normals.Add(normal);
                    indices.Add(i); indices.Add(i+1); indices.Add(i+2);
                    indices.Add(i); indices.Add(i+2); indices.Add(i+3);
                }
            }
        }
        pending = true;
        return true;
    }

    internal void Draw(Material material, Vector3 origin, float size)
    {
        if (indices.Count == 0) return;
        if (pending)
        {
            if (!mesh) mesh = new Mesh { name = "Chunk shadow" };
            mesh.Clear();
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(indices, 0);
            pending = false;
        }
        var rp = new RenderParams(material) { shadowCastingMode = ShadowCastingMode.ShadowsOnly,
            receiveShadows = false, lightProbeUsage = LightProbeUsage.Off };
        Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one * size));
    }

    internal void Dispose()
    {
        if (mesh) UnityEngine.Object.Destroy(mesh);
    }
}
