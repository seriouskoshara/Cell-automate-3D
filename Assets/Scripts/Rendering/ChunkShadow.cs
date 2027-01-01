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
        int joined=JoinedFaces(w,solid,w.Idx(x,y,z),x,y,z);
        AddFaces(rows,x,y,z,y+1==viewLimit ? joined & ~8 : joined);
    }

    // Биты -X,+X,-Y,+Y,-Z,+Z. В том же чанке адрес известен даже
    // на внешнем слое. Таблица слотов нужна только при переходе через грань.
    internal static int JoinedFaces(VoxelWorld w,bool[] solid,int i,int x,int y,int z)
    {
        const int row=VoxelWorld.ChunkSize, plane=row*row, mask=row-1;
        var g=w.g;
        int a=x&mask, b=y&mask, c=z&mask;
        int neighbors=0;
        if(x>w.MinX && solid[g[a!=0 ? i-1 : w.Idx(x-1,y,z)]]) neighbors|=1;
        if(x+1<w.MaxX && solid[g[a!=mask ? i+1 : w.Idx(x+1,y,z)]]) neighbors|=2;
        if(y>0 && solid[g[b!=0 ? i-plane : w.Idx(x,y-1,z)]]) neighbors|=4;
        if(y+1<w.sy && solid[g[b!=mask ? i+plane : w.Idx(x,y+1,z)]]) neighbors|=8;
        if(z>w.MinZ && solid[g[c!=0 ? i-row : w.Idx(x,y,z-1)]]) neighbors|=16;
        if(z+1<w.MaxZ && solid[g[c!=mask ? i+row : w.Idx(x,y,z+1)]]) neighbors|=32;
        return neighbors;
    }

    // Та же маска соседей, что и у фаски куба. Открытые грани — нулевые биты.
    internal static void AddFaces(uint[] rows,int x,int y,int z,int joined)
    {
        if(joined==63) return;
        int a=x & (N-1), b=y & (N-1), c=z & (N-1);
        int px=a*N+c, py=2*Plane+b*N+a, pz=4*Plane+c*N+b;
        if ((joined&1)==0) rows[px] |= 1u << b;
        if ((joined&2)==0) rows[px+Plane] |= 1u << b;
        if ((joined&4)==0) rows[py] |= 1u << c;
        if ((joined&8)==0) rows[py+Plane] |= 1u << c;
        if ((joined&16)==0) rows[pz] |= 1u << a;
        if ((joined&32)==0) rows[pz+Plane] |= 1u << a;
    }

    // После поворота фонаря нет нужды пересобирать саму поверхность.
    internal bool BuildChunk(VoxelWorld w,bool[] solid,int chunk,int viewLimit)
    {
        var rows=Begin();
        w.ChunkCoords(chunk,out int cx,out int cy,out int cz);
        int bx=cx*N, by=cy*N, bz=cz*N;
        int nx=Mathf.Min(N,w.MaxX-bx), ny=Mathf.Min(N,w.sy-by), nz=Mathf.Min(N,w.MaxZ-bz);
        for(int y=0;y<ny;y++)
        for(int z=0;z<nz;z++)
        {
            int row=w.ChunkBase(chunk)+(y*N+z)*N;
            for(int x=0;x<nx;x++)
            {
                int i=row+x;
                if(!solid[w.g[i]])continue;
                int joined=JoinedFaces(w,solid,i,bx+x,by+y,bz+z);
                AddFaces(rows,bx+x,by+y,bz+z,by+y+1==viewLimit ? joined & ~8 : joined);
            }
        }
        return Build(rows);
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
