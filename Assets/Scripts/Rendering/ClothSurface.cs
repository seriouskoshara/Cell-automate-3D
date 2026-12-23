using System.Collections.Generic;
using UnityEngine;

// Единицы размеров — клетки мира. Сетка отображения независима от сетки связей.
public sealed class ClothSurface
{
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector2> uv = new List<Vector2>();
    readonly List<int> indices = new List<int>();
    Vector3[] grid, offsets;
    bool[] visible;
    int nx, ny, stride;
    float dx, dy;

    public void Build(Mesh mesh, ClothSimulation sim, MatDef mat, Vector3 origin, float unit)
    {
        float size = Mathf.Clamp(mat?.size ?? 1, .2f, 1);
        float width = sim.RestWidth / unit, height = sim.RestHeight / unit;
        nx = Mathf.Clamp(Mathf.RoundToInt(width / size), sim.Width - 1, 96);
        ny = Mathf.Clamp(Mathf.RoundToInt(height / size), sim.Height - 1, 96);
        dx = width / nx; dy = height / ny;
        stride = nx + 1;
        int n = stride * (ny + 1);
        if (grid == null || grid.Length != n)
        {
            grid = new Vector3[n]; offsets = new Vector3[n]; visible = new bool[n];
        }
        float half = Mathf.Clamp(mat?.thickness ?? .0625f, .01f, .5f) * unit * .5f;
        for (int y = 0; y <= ny; y++)
        for (int x = 0; x <= nx; x++)
        {
            float u = x * (sim.Width - 1f) / nx, v = y * (sim.Height - 1f) / ny;
            int col = Mathf.Min((int)u, sim.Width - 2), row = Mathf.Min((int)v, sim.Height - 2);
            int i = row * sim.Width + col, j = i + sim.Width, k = y * stride + x;
            grid[k] = Vector3.Lerp(Vector3.Lerp(sim.Position(i), sim.Position(i+1), u-col),
                Vector3.Lerp(sim.Position(j), sim.Position(j+1), u-col), v-row) - origin;
            visible[k] = !sim.Torn(i) && !sim.Torn(i+1) && !sim.Torn(j) && !sim.Torn(j+1);
        }
        for (int y = 0; y <= ny; y++)
        for (int x = 0; x <= nx; x++)
        {
            int k = y * stride + x;
            var right = grid[x == nx ? k : k+1] - grid[x == 0 ? k : k-1];
            var down = grid[y == ny ? k : k+stride] - grid[y == 0 ? k : k-stride];
            offsets[k] = Vector3.Cross(right, down).normalized * half;
        }
        vertices.Clear(); indices.Clear(); uv.Clear();
        for (int y = 0; y < ny; y++)
        for (int x = 0; x < nx; x++)
        {
            int a = y * stride + x, b = a+1, c = b+stride, d = a+stride;
            if (!visible[a]) continue;
            Quad(Front(a), Front(b), Front(c), Front(d), x*dx, y*dy, dx, dy);
            Quad(Back(b), Back(a), Back(d), Back(c), (x+1)*dx, y*dy, -dx, dy);
            if (y == 0 || !visible[a-stride]) Edge(a,b,dx);
            if (x == nx-1 || !visible[b]) Edge(b,c,dy);
            if (y == ny-1 || !visible[d]) Edge(c,d,dx);
            if (x == 0 || !visible[a-1]) Edge(d,a,dy);
        }
        mesh.Clear();
        var format = vertices.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        if (mesh.indexFormat != format) mesh.indexFormat = format;
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(indices, 0);
        if (vertices.Count == 0) return;
        mesh.RecalculateNormals();
        if (mat != null && mat.normalMap) mesh.RecalculateTangents();

        Vector3 Front(int i) => grid[i] + offsets[i];
        Vector3 Back(int i) => grid[i] - offsets[i];
        void Edge(int a, int b, float length) =>
            Quad(Front(b), Front(a), Back(a), Back(b), 0, 0, length, 2*half/unit);
    }

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u, float v, float w, float h)
    {
        int i = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        uv.Add(new Vector2(u,v)); uv.Add(new Vector2(u+w,v));
        uv.Add(new Vector2(u+w,v+h)); uv.Add(new Vector2(u,v+h));
        indices.Add(i); indices.Add(i+1); indices.Add(i+2);
        indices.Add(i); indices.Add(i+2); indices.Add(i+3);
    }
}
