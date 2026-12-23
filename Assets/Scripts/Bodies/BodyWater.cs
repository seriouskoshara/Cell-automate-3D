using System.Collections.Generic;
using UnityEngine;

// Вода у тел: локальные уровни и плотности (раз в кадр) и плавучесть (на каждом физическом шаге).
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
        public float density;
        public Vector3 velocity;
    }

    readonly Dictionary<int, Fluid> fluid = new Dictionary<int, Fluid>();
    readonly Queue<int> fluidQ = new Queue<int>();

    Fluid SampleLiquid(int i, int x, int y, int z)
    {
        if (!w.chunkLoaded[w.ChunkOf(i)] || !isLiq[w.g[i]] || w.mass[i] <= 0f) return default;
        var mix = w.Mixture(i);
        float volume = mix.Total;
        if (volume <= 0f) return default;
        bool capped = y + 1 < w.sy && isLiq[w.g[w.Idx(x, y + 1, z)]];
        return new Fluid
        {
            f = capped ? 1f : Mathf.Clamp01(w.mass[i]),
            density = mix.Weight(reg.dens) / volume,
            velocity = w.current.Velocity(i, reg) * wc.voxelSize
        };
    }

    // Сохраняем жидкость в самой клетке; если тело её вытеснило, берём пробы вокруг.
    void ComputeFluid()
    {
        fluid.Clear();
        fluidQ.Clear();
        for (int q = 0; q < fpList.Count; q++)
        {
            int i = fpList[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            Fluid sample = SampleLiquid(i, x, y, z);
            if (sample.f <= 0f)
            {
                float volume = 0f, weight = 0f;
                for (int d = 1; d <= 4; d++)
                {
                    int nx = x + DX[d], nz = z + DZ[d];
                    if (!w.In(nx, y, nz)) continue;
                    int j = w.Idx(nx, y, nz);
                    if (fp.Contains(j)) continue;
                    Fluid neighbor = SampleLiquid(j, nx, y, nz);
                    if (neighbor.f <= 0f) continue;
                    sample.f = Mathf.Max(sample.f, neighbor.f);
                    volume += w.mass[j];
                    weight += neighbor.density * w.mass[j];
                    sample.velocity += neighbor.velocity * w.mass[j];
                }
                if (volume <= 0f) continue;
                sample.density = weight / volume;
                sample.velocity /= volume;
            }
            fluid[i] = sample;
            fluidQ.Enqueue(i);
        }

        // Внутрь следа распространяем ближайшую пробу, не затирая локальные более высокими.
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
                if (!fp.Contains(j) || fluid.ContainsKey(j)) continue;
                fluid[j] = fi;
                fluidQ.Enqueue(j);
            }
        }
    }

    // Воксель тела может пересекать два слоя. Снимаем пробы над и под следом
    // до запуска фонового тика, чтобы FixedUpdate не читал меняющийся состав мира.
    void ComputeBuoyancy()
    {
        foreach (int i in fpList)
        {
            w.Coords(i, out int x, out int y, out int z);
            for (int dy = -1; dy <= 1; dy += 2)
            {
                int ny = y + dy;
                if (!w.In(x, ny, z)) continue;
                int j = w.Idx(x, ny, z);
                if (fp.Contains(j)) continue;
                Fluid sample = SampleLiquid(j, x, ny, z);
                if (sample.f > 0f) fluid[j] = sample;
            }
        }
    }

    Fluid CachedLiquid(int x, int y, int z)
    {
        if (w.In(x, y, z) && fluid.TryGetValue(w.Idx(x, y, z), out Fluid sample))
            return sample;
        return default;
    }

    // Силу и момент считаем по вытесненной массе каждого вокселя; сопротивление — по объёму.
    void ApplyWaterForces()
    {
        float g = Mathf.Abs(Physics.gravity.y);
        float dt = Time.fixedDeltaTime;

        foreach (var b in bodies)
        {
            b.waterY = float.NegativeInfinity;
            b.fluidDens = 0f;
            if (b.go == null || fluid.Count == 0)
            {
                b.subFrac = 0f;
                continue;
            }

            Matrix4x4 m = b.go.transform.localToWorldMatrix;
            float vs = b.vs;
            float fcell = vs * vs * vs * massScale * g * buoyancyScale;
            Vector3 com = b.rb.worldCenterOfMass;
            // Та же доля погружения, что у линейного сопротивления. Разные
            // скорости под краями тела создают момент, в том числе у створок.
            float dragMass = b.rb.mass / b.pts.Length * Mathf.Clamp(waterDrag, 0, 1f/dt);

            Vector3 fsum = Vector3.zero;
            Vector3 tsum = Vector3.zero;
            float sub = 0f, displaced = 0f;
            for (int k = 0; k < b.pts.Length; k++)
            {
                Vector3 p = m.MultiplyPoint3x4(b.pts[k]);
                int x = Mathf.FloorToInt(p.x / vs), z = Mathf.FloorToInt(p.z / vs);
                float bottom = p.y / vs - 0.5f;
                int y = Mathf.FloorToInt(bottom);
                float offset = bottom - y;
                Fluid lo = CachedLiquid(x, y, z);
                Fluid hi = CachedLiquid(x, y + 1, z);
                float lower = Mathf.Max(0f, (hi.f > 0f && lo.f > 0f ? 1f : lo.f) - offset);
                float upper = Mathf.Min(offset, hi.f);
                float s = lower + upper;
                if (s <= 0f) continue;

                float weight = lower * lo.density + upper * hi.density;
                sub += s;
                displaced += weight;
                float surface = hi.f > 0f ? y + 1 + hi.f : y + lo.f;
                b.waterY = Mathf.Max(b.waterY, surface * vs);
                Vector3 flow = w.current.Settings.enabled && w.current.Settings.bodies
                    ? lo.velocity * lower + hi.velocity * upper : Vector3.zero;
                Vector3 f = Vector3.up * (fcell * weight) + flow * (dragMass * reg.CurrentResponse(b.ptsMat[k]));
                fsum += f;
                tsum += Vector3.Cross(p - com, f);
            }

            b.subFrac = b.pts.Length > 0 ? sub / b.pts.Length : 0f;
            if (sub <= 0f) continue;
            b.fluidDens = displaced / sub;
            if (b.subFrac >= 1f) b.waterY = float.PositiveInfinity;

            b.rb.AddForce(fsum, ForceMode.Force);
            b.rb.AddTorque(tsum, ForceMode.Force);

            b.rb.linearVelocity *= Mathf.Max(0f, 1f - waterDrag * b.subFrac * dt);
            b.rb.angularVelocity *= Mathf.Max(0f, 1f - waterAngDrag * b.subFrac * dt);
        }
    }
}
