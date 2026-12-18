using System.Collections.Generic;
using UnityEngine;

// Вода у тел: высота воды рядом с телом (раз в кадр) и плавучесть (на каждом физическом шаге).
// Часть класса BodyManager.
public partial class BodyManager
{
    [Header("Вода и плавучесть")]
    [Tooltip("Множитель выталкивающей силы")]
    public float buoyancyScale = 1f;
    [Tooltip("Гашение скорости в воде, 1/с (умножается на погружённую долю)")]
    public float waterDrag = 4f;
    [Tooltip("Гашение вращения в воде, 1/с")]
    public float waterAngDrag = 4f;

    struct Fluid
    {
        public float f;
        public byte id;
    }

    readonly Dictionary<int, Fluid> fluid = new Dictionary<int, Fluid>();
    readonly Queue<int> fluidQ = new Queue<int>();

    // Заполненность водой клеток следа тел: по соседям вокруг тела на той же высоте
    void ComputeFluid()
    {
        fluid.Clear();
        fluidQ.Clear();
        for (int q = 0; q < fpList.Count; q++)
        {
            int i = fpList[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            float f = 0f;
            byte id = 0;
            byte gi = w.g[i];
            if (isLiq[gi]) { f = Mathf.Min(1f, w.mass[i]); id = gi; }
            for (int d = 1; d <= 4; d++)
            {
                int nx = x + DX[d], nz = z + DZ[d];
                if (!w.In(nx, y, nz)) continue;
                int j = w.Idx(nx, y, nz);
                if (fp.Contains(j)) continue;
                byte gj = w.g[j];
                if (isLiq[gj])
                {
                    float fj = Mathf.Min(1f, w.mass[j]);
                    if (fj > f) { f = fj; id = gj; }
                }
            }
            if (f > 0.001f)
            {
                fluid[i] = new Fluid { f = f, id = id };
                fluidQ.Enqueue(i);
            }
        }

        while (fluidQ.Count > 0)
        {
            int i = fluidQ.Dequeue();
            Fluid fi = fluid[i];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            for (int d = 1; d <= 4; d++)
            {
                int nx = x + DX[d], nz = z + DZ[d];
                if (!w.In(nx, y, nz)) continue;
                int j = w.Idx(nx, y, nz);
                if (!fp.Contains(j)) continue;
                Fluid fj;
                if (fluid.TryGetValue(j, out fj) && fj.f >= fi.f) continue;
                fluid[j] = fi;
                fluidQ.Enqueue(j);
            }
        }
    }

    // Высота воды у каждого тела: по самому верхнему слою следа, в котором есть вода.
    // Если верхний слой тела полностью залит, тело целиком под водой
    void ComputeBuoyancy()
    {
        foreach (var b in bodies)
        {
            b.waterY = float.NegativeInfinity;
            b.fluidDens = 0f;
            if (b.go == null) continue;

            float vs = b.vs;
            int topY = int.MinValue;
            for (int k = 0; k < b.pts.Length; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                int x, y, z;
                w.Coords(i, out x, out y, out z);
                if (y > topY) topY = y;
            }
            if (topY == int.MinValue) continue;

            float surf = float.NegativeInfinity;
            byte id = 0;
            bool topFull = false;
            for (int k = 0; k < b.pts.Length; k++)
            {
                int i = b.cellIdx[k];
                if (i < 0) continue;
                Fluid fl;
                if (!fluid.TryGetValue(i, out fl) || fl.f <= 0.001f) continue;
                int x, y, z;
                w.Coords(i, out x, out y, out z);
                float s = (y + Mathf.Min(1f, fl.f)) * vs;
                if (s > surf) { surf = s; id = fl.id; }
                if (y == topY && fl.f >= 0.999f) topFull = true;
            }
            if (float.IsNegativeInfinity(surf)) continue;

            b.waterY = topFull ? float.PositiveInfinity : surf;
            b.fluidDens = Mathf.Max(reg.dens[id], 0.1f);
        }
    }

    // Плавучесть и гашение на каждом физическом шаге: сила считается по текущему положению вокселей
    // относительно высоты воды (без запаздывания по положению), суммируется в одну силу и один момент
    void FixedUpdate()
    {
        float g = Mathf.Abs(Physics.gravity.y);
        float dt = Time.fixedDeltaTime;

        foreach (var b in bodies)
        {
            if (b.go == null || float.IsNegativeInfinity(b.waterY))
            {
                b.subFrac = 0f;
                continue;
            }

            Matrix4x4 m = b.go.transform.localToWorldMatrix;
            float vs = b.vs;
            float fcell = b.fluidDens * vs * vs * vs * massScale * g * buoyancyScale;
            bool all = float.IsPositiveInfinity(b.waterY);
            Vector3 com = b.rb.worldCenterOfMass;

            Vector3 fsum = Vector3.zero;
            Vector3 tsum = Vector3.zero;
            float sub = 0f;
            for (int k = 0; k < b.pts.Length; k++)
            {
                Vector3 p = m.MultiplyPoint3x4(b.pts[k]);
                float s = all ? 1f : Mathf.Clamp01((b.waterY - (p.y - vs * 0.5f)) / vs);
                if (s <= 0f) continue;
                sub += s;
                Vector3 f = Vector3.up * (fcell * s);
                fsum += f;
                tsum += Vector3.Cross(p - com, f);
            }

            b.subFrac = b.pts.Length > 0 ? sub / b.pts.Length : 0f;
            if (sub <= 0f) continue;

            b.rb.AddForce(fsum, ForceMode.Force);
            b.rb.AddTorque(tsum, ForceMode.Force);

            b.rb.linearVelocity *= Mathf.Max(0f, 1f - waterDrag * b.subFrac * dt);
            b.rb.angularVelocity *= Mathf.Max(0f, 1f - waterAngDrag * b.subFrac * dt);
        }
    }
}