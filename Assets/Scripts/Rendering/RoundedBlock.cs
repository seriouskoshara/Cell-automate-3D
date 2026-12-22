using UnityEngine;

// A face has one flat quad and a ring of bevels. Adjacent faces share positions
// and spherical edge normals but keep their own UVs and tangent directions.
internal static class RoundedBlock
{
    internal static Mesh Build(float radius)
    {
        float core = .5f-radius;
        float[] axis = { -.5f,-core,core,.5f };
        var points = new Vector3[96];
        var normals = new Vector3[96];
        var uv = new Vector2[96];
        var indices = new int[324];
        int n=0, t=0;
        foreach (var face in new[] {Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back})
        {
            Vector3 u = Vector3.Cross(Mathf.Abs(face.y)>.5f ? Vector3.forward : Vector3.up,face);
            Vector3 v = Vector3.Cross(face,u);
            for (int y=0;y<4;y++)
            for (int x=0;x<4;x++,n++)
            {
                Vector3 p = .5f*face + u*axis[x]+v*axis[y];
                Vector3 q = Vector3.Min(Vector3.one*core,Vector3.Max(-Vector3.one*core,p));
                normals[n] = (p-q).normalized;
                points[n] = q + radius*normals[n];
                uv[n] = new Vector2(axis[x]+.5f,axis[y]+.5f);
                if (x==3 || y==3) continue;
                indices[t++]=n; indices[t++]=n+1; indices[t++]=n+5;
                indices[t++]=n; indices[t++]=n+5; indices[t++]=n+4;
            }
        }
        var mesh = new Mesh { name="Rounded voxel", vertices=points, normals=normals, uv=uv, triangles=indices };
        mesh.RecalculateTangents();
        mesh.UploadMeshData(true);
        return mesh;
    }
}
