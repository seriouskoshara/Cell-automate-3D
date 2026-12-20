using System.Collections.Generic;
using UnityEngine;

// Песок как среда для тел. Часть класса BodyManager.
// Глубина измеряется по песку вокруг тела (кольцо колонок), песок под телом вытесняется BodyDisplace.cs.
// Силы: пружина по глубине (плотность песка * sandDensityScale), квадратичное сопротивление, слабое линейное гашение.
// Удержание: когда тело не движется вниз, выталкивающая сила не больше его веса (песок не отдаёт энергию обратно).
// Работает через компонент SandRunner: свой Update и свой FixedUpdate.
public partial class BodyManager
{
    [Header("Песок")]
    public bool sandEnabled = true;
    [Tooltip("Множитель плотности песка для пружины по глубине. Доля погружения тела = плотность тела / (плотность песка * множитель)")]
    public float sandDensityScale = 5f;
    [Tooltip("Коэффициент квадратичного сопротивления песка (0,5 * плотность * Cd * площадь * v^2)")]
    public float sandCd = 1f;
    [Tooltip("Слабое линейное гашение скорости в песке, 1/с")]
    public float sandDrag = 2f;
    [Tooltip("Дополнительное гашение скорости вверх в песке, 1/с (убирает отскок)")]
    public float sandUpDrag = 30f;
    [Tooltip("Гашение вращения в песке, 1/с")]
    public float sandAngDrag = 6f;
    [Tooltip("Предел угловой скорости в песке, рад/с (0 - без предела)")]
    public float sandMaxAngVel = 3f;
    [Tooltip("Песок не выталкивает тело сильнее его веса, когда оно не движется вниз (убирает всплытие после удара)")]
    public bool sandHold = true;
    [Tooltip("Скорость вниз, ниже которой тело считается остановившимся, единиц/с")]
    public float sandHoldSpeed = 0.05f;

    class SandState
    {
        public float surf;    // средняя высота поверхности песка вокруг тела
        public float dens;    // эффективная плотность среды для пружины
        public float rho;     // настоящая плотность песка для сопротивления
        public bool any;
        public int frame;
    }

    readonly Dictionary<Body, SandState> sandMap = new Dictionary<Body, SandState>();
    readonly List<Body> sandStale = new List<Body>();
    bool[] sandCol;
    int sandFrame;

    // Раз в кадр: высота песка вокруг каждого тела (вызывается из SandRunner.Update)
    public void SandCompute()
    {
        if (!sandEnabled || w == null || isPow == null)
        {
            sandMap.Clear();
            return;
        }

        sandFrame++;
        float vs = wc.voxelSize;
        foreach (var b in bodies)
        {
            if (b.go == null) continue;

            int minx = int.MaxValue, minz = int.MaxValue, miny = int.MaxValue;
            int maxx = int.MinValue, maxz = int.MinValue, maxy = int.MinValue;
            for (int k = 0; k < b.pts.Length; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                int x, y, z;
                w.Coords(i, out x, out y, out z);
                if (x < minx) minx = x; if (x > maxx) maxx = x;
                if (y < miny) miny = y; if (y > maxy) maxy = y;
                if (z < minz) minz = z; if (z > maxz) maxz = z;
            }
            if (minx == int.MaxValue) continue;

            const int ring = 2;
            int x0 = Mathf.Max(0, minx - ring), x1 = Mathf.Min(w.sx - 1, maxx + ring);
            int z0 = Mathf.Max(0, minz - ring), z1 = Mathf.Min(w.sz - 1, maxz + ring);
            int nx = x1 - x0 + 1, nz = z1 - z0 + 1;
            int yHi = Mathf.Min(w.sy - 1, maxy + 1);
            int yLo = Mathf.Max(0, miny - 4);

            if (sandCol == null || sandCol.Length < nx * nz) sandCol = new bool[nx * nz];
            System.Array.Clear(sandCol, 0, nx * nz);
            for (int k = 0; k < b.pts.Length; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                int x, y, z;
                w.Coords(i, out x, out y, out z);
                sandCol[(z - z0) * nx + (x - x0)] = true;
            }

            double sum = 0.0;
            int cnt = 0;
            byte id = 0;
            float topSurf = float.NegativeInfinity;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    if (sandCol[(z - z0) * nx + (x - x0)]) continue;   // колонки под телом пропускаем
                    for (int y = yHi; y >= yLo; y--)
                    {
                        byte g = w.g[w.Idx(x, y, z)];
                        if (!isPow[g]) continue;
                        float sf = (y + 1) * vs;
                        sum += sf;
                        cnt++;
                        if (sf > topSurf) { topSurf = sf; id = g; }
                        break;
                    }
                }

            SandState s;
            if (!sandMap.TryGetValue(b, out s)) { s = new SandState(); sandMap[b] = s; }
            s.frame = sandFrame;
            s.any = cnt > 0;
            if (s.any)
            {
                float d = Mathf.Max(reg.dens[id], 0.1f);
                s.surf = (float)(sum / cnt);
                s.dens = d * sandDensityScale;
                s.rho = d * massScale;
            }
        }

        sandStale.Clear();
        foreach (var kv in sandMap)
            if (kv.Value.frame != sandFrame) sandStale.Add(kv.Key);
        for (int q = 0; q < sandStale.Count; q++) sandMap.Remove(sandStale[q]);
        sandStale.Clear();
    }

    // На каждом физическом шаге: пружина по глубине и сопротивление (вызывается из SandRunner.FixedUpdate)
    public void SandForces()
    {
        if (!sandEnabled || sandMap.Count == 0) return;

        float g = Mathf.Abs(Physics.gravity.y);
        float dt = Time.fixedDeltaTime;

        foreach (var kv in sandMap)
        {
            var b = kv.Key;
            var st = kv.Value;
            if (b.go == null || b.rb == null || !st.any) continue;

            Matrix4x4 m = b.go.transform.localToWorldMatrix;
            float vs = b.vs;
            float fcell = st.dens * vs * vs * vs * massScale * g;
            Vector3 com = b.rb.worldCenterOfMass;

            Vector3 fsum = Vector3.zero;
            Vector3 tsum = Vector3.zero;
            float sub = 0f;
            for (int k = 0; k < b.pts.Length; k++)
            {
                Vector3 p = m.MultiplyPoint3x4(b.pts[k]);
                float s = Mathf.Clamp01((st.surf - (p.y - vs * 0.5f)) / vs);
                if (s <= 0f) continue;
                sub += s;
                Vector3 f = Vector3.up * (fcell * s);
                fsum += f;
                tsum += Vector3.Cross(p - com, f);
            }
            if (sub <= 0f) continue;

            Vector3 v = b.rb.linearVelocity;

            // Удержание: песок не отдаёт энергию обратно и не выталкивает тело сильнее его веса,
            // пока оно не движется вниз
            if (sandHold && v.y >= -sandHoldSpeed)
            {
                float weight = b.rb.mass * g;
                if (fsum.y > weight && fsum.y > 1e-6f)
                {
                    float k = weight / fsum.y;
                    fsum *= k;
                    tsum *= k;
                }
            }

            b.rb.AddForce(fsum, ForceMode.Force);
            b.rb.AddTorque(tsum, ForceMode.Force);

            // Квадратичное сопротивление: площадь оценивается по погружённому объёму
            float sp = v.magnitude;
            if (sp > 1e-4f)
            {
                float vol = sub * vs * vs * vs;
                float area = Mathf.Pow(vol, 2f / 3f);
                float fd = 0.5f * st.rho * sandCd * area * sp * sp;
                float maxF = b.rb.mass * sp / dt * 0.9f;
                if (fd > maxF) fd = maxF;
                b.rb.AddForce(-v / sp * fd, ForceMode.Force);
            }

            // Слабое линейное гашение и отсутствие отскока вверх
            v *= Mathf.Max(0f, 1f - sandDrag * dt);
            if (v.y > 0f) v.y *= Mathf.Max(0f, 1f - sandUpDrag * dt);
            b.rb.linearVelocity = v;

            Vector3 av = b.rb.angularVelocity * Mathf.Max(0f, 1f - sandAngDrag * dt);
            if (sandMaxAngVel > 0f && av.magnitude > sandMaxAngVel)
                av = av.normalized * sandMaxAngVel;
            b.rb.angularVelocity = av;
        }
    }
}

// Запускает расчёт песка каждый кадр и каждый физический шаг, независимо от BodyWater.
// Порядок -95: после BodyManager.Update (-100), когда след тел уже посчитан.
[DefaultExecutionOrder(-95)]
public class SandRunner : MonoBehaviour
{
    BodyManager bm;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<SandRunner>() == null)
            new GameObject("SandRunner").AddComponent<SandRunner>();
    }

    void Update()
    {
        if (bm == null) bm = FindFirstObjectByType<BodyManager>();
        if (bm == null) return;
        bm.SandCompute();
    }

    void FixedUpdate()
    {
        if (bm == null) return;
        bm.SandForces();
    }
}