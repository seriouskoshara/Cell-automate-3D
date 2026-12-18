using UnityEngine;
using UnityEngine.Rendering;

// Снаряды: физические объекты, летящие по клеткам мира.
// Позиции и скорости в клетках. Вызывать только когда фоновый тик не идёт.
public class Projectiles
{
    struct P
    {
        public Vector3 pos, vel;
        public float gravity, radius, power, debris, size, life;
    }

    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;

    P[] a = new P[256];
    int count;

    Mesh mesh;
    Material mat;
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    public int Count { get { return count; } }

    public Projectiles(VoxelWorld world, MaterialRegistry registry, FreeParticles particles)
    {
        w = world; reg = registry; fp = particles;

        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);

        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        mat = new Material(sh);
        Color c = new Color(1f, 0.75f, 0.2f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
        mat.enableInstancing = true;
    }

    public void Clear() { count = 0; }

    public void Spawn(Vector3 posCells, Vector3 velCells, float gravity,
                      float radius, float power, float debris, float size, float life)
    {
        if (count == a.Length) System.Array.Resize(ref a, count * 2);
        a[count++] = new P
        {
            pos = posCells, vel = velCells, gravity = gravity,
            radius = radius, power = power, debris = debris, size = size, life = life
        };
    }

    bool Passable(byte id)
    {
        if (id == 0) return true;
        return id < reg.n && reg.kind[id] == MatKind.Gas;
    }

    void Remove(int k)
    {
        a[k] = a[count - 1];
        count--;
    }

    public void Step(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        int k = 0;
        while (k < count)
        {
            if (Advance(k, dt)) Remove(k);
            else k++;
        }
    }

    // true - снаряд закончился (попал, вылетел или истёк по времени)
    bool Advance(int k, float dt)
    {
        P p = a[k];
        p.vel.y -= p.gravity * dt;
        p.life -= dt;

        float speed = p.vel.magnitude;
        int n = Mathf.Max(1, Mathf.CeilToInt(speed * dt / 0.5f));
        float h = dt / n;

        for (int s = 0; s < n; s++)
        {
            Vector3 np = p.pos + p.vel * h;
            int cx = Mathf.FloorToInt(np.x), cy = Mathf.FloorToInt(np.y), cz = Mathf.FloorToInt(np.z);

            if (cx < 0 || cz < 0 || cy < 0 || cx >= w.sx || cz >= w.sz) return true;
            if (cy >= w.sy) { p.pos = np; continue; }

            // Попадание: вещество мира или воксель тела
            if (!Passable(w.g[w.Idx(cx, cy, cz)]) || BodyManager.IsBodyCell(cx, cy, cz))
            {
                fp.Explode(cx, cy, cz, p.radius, p.power, p.debris, p.vel);
                return true;
            }
            p.pos = np;
        }

        a[k] = p;
        return p.life <= 0f;
    }

    public void Render(float vs)
    {
        if (count == 0) return;
        int n = 0;
        for (int k = 0; k < count; k++)
        {
            Vector3 v = a[k].vel;
            Quaternion rot = v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;
            float sz = a[k].size * vs;
            buf[n++] = Matrix4x4.TRS(a[k].pos * vs, rot, new Vector3(sz, sz, sz * 3f));
            if (n == buf.Length)
            {
                Graphics.DrawMeshInstanced(mesh, 0, mat, buf, n, null, ShadowCastingMode.Off, false);
                n = 0;
            }
        }
        if (n > 0)
            Graphics.DrawMeshInstanced(mesh, 0, mat, buf, n, null, ShadowCastingMode.Off, false);
    }
}