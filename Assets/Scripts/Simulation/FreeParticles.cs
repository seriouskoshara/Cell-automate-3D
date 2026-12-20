using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Свободные частицы: вещество, вылетевшее из сетки (взрыв, выстрел).
// Позиции и скорости в клетках. Вызывать только когда фоновый тик не идёт.
// Здесь же накапливается урон твёрдых клеток от взрывов.
public class FreeParticles
{
    readonly VoxelWorld w;
    readonly CellOperations ops;
    readonly MaterialRegistry reg;

    public int cap;
    public int count;
    public float gravity = 60f;        // клеток/с^2
    public float drag = 0.02f;         // потеря скорости, 1/с
    public float restitution = 0.3f;   // доля скорости после отскока
    public float friction = 0.85f;     // множитель скорости по другим осям при ударе
    public float landSpeed = 8f;       // ниже этой скорости после удара об пол частица садится
    public int maxBounces = 3;
    public float maxAge = 8f;          // принудительная посадка, с
    public int landRadius = 3;         // радиус поиска свободной клетки при посадке

    public bool protectBottom = true;  // слой y = 0 не разрушается взрывами (как в кисти)

    public float lostMass;             // масса, которой не нашлось места
    public int lostCount;
    public int landedCount;

    // Прочность по ID материала (энергия до разрушения клетки), 0 = нет прочности
    readonly float[] strength = new float[256];

    // Накопленный урон клетки (0..254) и материал, для которого он накоплен
    readonly byte[] dmg;
    readonly byte[] dmgMat;

    float[] px, py, pz, vx, vy, vz, pm, page;
    byte[] pmat, pbounce, pstate;
    // Для чистой жидкости достаточно pmat и pm. Ключ смеси — текущий слот пула.
    readonly Dictionary<int, LiquidMix> mixtures = new Dictionary<int, LiquidMix>();

    Mesh mesh;
    readonly Material[] mats = new Material[3];
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    public FreeParticles(VoxelWorld world, CellOperations operations, MaterialRegistry registry, int capacity)
    {
        w = world;
        ops = operations;
        reg = registry;
        cap = Mathf.Max(100, capacity);
        px = new float[cap]; py = new float[cap]; pz = new float[cap];
        vx = new float[cap]; vy = new float[cap]; vz = new float[cap];
        pm = new float[cap]; page = new float[cap];
        pmat = new byte[cap]; pbounce = new byte[cap]; pstate = new byte[cap];

        dmg = new byte[w.Length];
        dmgMat = new byte[w.Length];

        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        UnityEngine.Object.Destroy(tmp);

        mats[0] = MakeMat(new Color(0.5f, 0.5f, 0.52f));   // твёрдое
        mats[1] = MakeMat(new Color(0.8f, 0.7f, 0.4f));    // сыпучее
        mats[2] = MakeMat(new Color(0.25f, 0.5f, 0.9f));   // жидкость
    }

    static Material MakeMat(Color c)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        m.enableInstancing = true;
        return m;
    }

    // Пересчитать таблицу прочности по библиотеке материалов (вызывать при смене таблиц)
    public void SetLibrary(MaterialLibrary lib)
    {
        Array.Clear(strength, 0, strength.Length);
        if (lib == null) return;
        int n = Mathf.Min(lib.materials.Count, 255);
        for (int i = 1; i < n; i++)
            strength[i] = MaterialStrength.Get(lib.materials[i].name, lib.materials[i].kind);
        // Накопленный урон относится к старым материалам: сбрасываем
        Array.Clear(dmg, 0, dmg.Length);
        Array.Clear(dmgMat, 0, dmgMat.Length);
    }

    public void Clear()
    {
        count = 0;
        mixtures.Clear();
    }

    public void ResetStats()
    {
        lostMass = 0f; lostCount = 0; landedCount = 0;
        Array.Clear(dmg, 0, dmg.Length);
        Array.Clear(dmgMat, 0, dmgMat.Length);
    }

    // Масса в полёте (входит в баланс: масса сетки + масса частиц)
    public float InFlightMass()
    {
        double s = 0.0;
        for (int k = 0; k < count; k++) s += pm[k];
        return (float)s;
    }

    bool Passable(byte id)
    {
        if (id == 0) return true;
        return id < reg.n && reg.kind[id] == MatKind.Gas;
    }

    bool IsLiquidId(byte id)
    {
        return id != 0 && id < reg.n && reg.kind[id] == MatKind.Liquid;
    }

    // Только данные пула. В серийной фазе реакций вызывающий код сам очищает
    // источник через CellOperations; никакие Unity-объекты здесь не нужны.
    internal bool TryAddFragment(int i, Vector3 v)
    {
        if (count >= cap) return false;
        byte m = w.g[i];
        if (m == 0 || m >= reg.n) return false;
        int x, y, z;
        w.Coords(i, out x, out y, out z);
        int k = count++;
        px[k] = x + 0.5f; py[k] = y + 0.5f; pz[k] = z + 0.5f;
        vx[k] = v.x; vy[k] = v.y; vz[k] = v.z;
        pmat[k] = m; pm[k] = w.mass[i]; pstate[k] = w.state[i];
        page[k] = 0f; pbounce[k] = 0;
        if (w.IsMixed(i)) mixtures[k] = w.Mixture(i);
        return true;
    }

    public bool Emit(int i, Vector3 v)
    {
        if (!TryAddFragment(i, v)) return false;
        ClearSource(i);
        return true;
    }

    // Масса перешла в частицу, поэтому не списываем её как уничтоженную.
    void ClearSource(int i)
    {
        w.ClearMixture(i);
        w.state[i] = 0;
        w.g[i] = 0;
        w.mass[i] = 0f;
        w.MarkDirty(i);
    }

    void Remove(int k)
    {
        int last = count - 1;
        mixtures.Remove(k);
        if (k != last)
        {
            if (mixtures.TryGetValue(last, out var mix))
            {
                mixtures[k] = mix;
                mixtures.Remove(last);
            }
            px[k] = px[last]; py[k] = py[last]; pz[k] = pz[last];
            vx[k] = vx[last]; vy[k] = vy[last]; vz[k] = vz[last];
            pm[k] = pm[last]; pmat[k] = pmat[last]; pstate[k] = pstate[last];
            page[k] = page[last]; pbounce[k] = pbounce[last];
        }
        count = last;
    }

    // Нормаль поверхности в точке: направление в сторону свободных клеток вокруг
    Vector3 SurfaceNormal(int cx, int cy, int cz)
    {
        Vector3 sum = Vector3.zero;
        for (int dz = -2; dz <= 2; dz++)
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    int x = cx + dx, y = cy + dy, z = cz + dz;
                    if (!w.In(x, y, z)) continue;
                    if (!Passable(w.g[w.Idx(x, y, z)])) continue;
                    Vector3 o = new Vector3(dx, dy, dz);
                    sum += o / o.sqrMagnitude;
                }
        if (sum.sqrMagnitude < 1e-6f) return Vector3.up;
        return sum.normalized;
    }

    // Урон твёрдой клетке i (материал m) с энергией e. true - клетка разрушена
    bool ApplyDamage(int i, byte m, float s, float e)
    {
        int add = Mathf.Max(1, Mathf.CeilToInt(e / s * 255f));
        int cur = (dmgMat[i] == m) ? dmg[i] : 0;
        cur += add;
        if (cur < 255)
        {
            dmg[i] = (byte)cur;
            dmgMat[i] = m;
            return false;
        }
        dmg[i] = 0;
        dmgMat[i] = 0;
        return true;
    }

    // ---- Взрыв: вырезает клетки шара с учётом прочности и выбрасывает часть как частицы ----
    // power - энергия взрыва в центре; энергия в клетке = power * (1 - d / radius).
    // impactDir - направление снаряда (может быть нулевым).
    public int Explode(int cx, int cy, int cz, float radius, float power, float debris, Vector3 impactDir)
    {
        // [тела] Взрыв ломает воксели тел и толкает их
        BodyManager.Blast(cx, cy, cz, radius, power, impactDir);

        int r = Mathf.CeilToInt(radius);
        int made = 0;
        float r2 = radius * radius;
        Vector3 nrm = SurfaceNormal(cx, cy, cz);
        Vector3 dirN = impactDir.sqrMagnitude > 1e-6f ? impactDir.normalized : Vector3.zero;

        for (int y = cy - r; y <= cy + r; y++)
        {
            if (y < 0 || y >= w.sy) continue;
            for (int z = cz - r; z <= cz + r; z++)
            {
                if (z < 0 || z >= w.sz) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= w.sx) continue;
                    float dx = x - cx, dy = y - cy, dz = z - cz;
                    float d2 = dx * dx + dy * dy + dz * dz;
                    if (d2 > r2) continue;

                    int i = w.Idx(x, y, z);
                    byte m = w.g[i];
                    if (m == 0 || m >= reg.n) continue;
                    MatKind k = reg.kind[m];
                    if (k != MatKind.Solid && k != MatKind.Powder && k != MatKind.Liquid) continue;

                    float d = Mathf.Sqrt(d2);
                    float t = 1f - d / Mathf.Max(0.01f, radius);

                    // Прочность: только у твёрдых материалов с ненулевым значением
                    float s = strength[m];
                    if (k == MatKind.Solid && s > 0f)
                    {
                        if (protectBottom && y == 0) continue;
                        if (float.IsPositiveInfinity(s)) continue;
                        float e = power * t;
                        if (e <= 0f) continue;
                        if (!ApplyDamage(i, m, s, e)) continue;
                    }

                    bool liquid = k == MatKind.Liquid;
                    bool toParticle = liquid || UnityEngine.Random.value < debris;
                    if (toParticle && count >= cap)
                    {
                        if (liquid) continue;      // жидкость без места не уничтожаем
                        toParticle = false;
                    }

                    float mass = (liquid || ops.Carries(m)) ? w.mass[i] : 0f;

                    if (toParticle)
                    {
                        Vector3 radial = d > 0.01f ? new Vector3(dx, dy, dz) / d : nrm;
                        float sp = power * (0.4f + 0.6f * t) * UnityEngine.Random.Range(0.7f, 1.3f);
                        Vector3 v = (radial * 0.5f + nrm * 0.5f + dirN * 0.35f) * sp;
                        v.x += UnityEngine.Random.Range(-1f, 1f) * power * 0.08f;
                        v.y += UnityEngine.Random.Range(0f, 1f) * power * 0.08f;
                        v.z += UnityEngine.Random.Range(-1f, 1f) * power * 0.08f;
                        if (!TryAddFragment(i, v)) continue;
                        made++;
                    }
                    else if (mass > 0f)
                    {
                        continue; // клетка с массой, не ставшая частицей, остаётся
                    }

                    ClearSource(i);
                }
            }
        }

        // [опоры] Проверить, не осталось ли рядом твёрдое без опоры
        BodyManager.CheckSupport(cx, cy, cz, radius, power, impactDir);
        return made;
    }

    // ---- Шаг частиц ----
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

    // true - частица приземлилась и удалена
    bool Advance(int k, float dt)
    {
        vy[k] -= gravity * dt;
        float damp = Mathf.Max(0f, 1f - drag * dt);
        vx[k] *= damp; vy[k] *= damp; vz[k] *= damp;

        page[k] += dt;
        if (page[k] > maxAge) { LandCurrent(k); return true; }

        float speed = Mathf.Sqrt(vx[k] * vx[k] + vy[k] * vy[k] + vz[k] * vz[k]);
        int n = Mathf.Max(1, Mathf.CeilToInt(speed * dt / 0.5f));
        float h = dt / n;

        for (int s = 0; s < n; s++)
        {
            if (MoveAxis(k, 0, h)) return true;
            if (MoveAxis(k, 1, h)) return true;
            if (MoveAxis(k, 2, h)) return true;
        }
        return false;
    }

    // Движение по одной оси с отскоком. true - частица села
    bool MoveAxis(int k, int axis, float h)
    {
        float x = px[k], y = py[k], z = pz[k];
        float v = axis == 0 ? vx[k] : (axis == 1 ? vy[k] : vz[k]);
        float d = v * h;
        if (axis == 0) x += d; else if (axis == 1) y += d; else z += d;

        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y), cz = Mathf.FloorToInt(z);

        if (cx < 0 || cz < 0 || cx >= w.sx || cz >= w.sz || cy < 0)
        {
            LandCurrent(k);
            return true;
        }
        if (cy >= w.sy)
        {
            px[k] = x; py[k] = y; pz[k] = z;
            return false;
        }

        int hit = w.Idx(cx, cy, cz);
        byte g = w.g[hit];

        // [тела] Воксель тела твёрдый для частицы
        if (Passable(g) && !BodyManager.IsBodyCell(cx, cy, cz))
        {
            px[k] = x; py[k] = y; pz[k] = z;
            return false;
        }

        // Жидкость поглощает частицу
        if (IsLiquidId(g))
        {
            LandCurrent(k, hit);
            return true;
        }

        // Твёрдое: отскок по этой оси, трение по остальным
        pbounce[k]++;
        if (axis == 0) { vx[k] = -vx[k] * restitution; vy[k] *= friction; vz[k] *= friction; }
        else if (axis == 2) { vz[k] = -vz[k] * restitution; vx[k] *= friction; vy[k] *= friction; }
        else
        {
            bool floor = vy[k] < 0f;
            vy[k] = -vy[k] * restitution;
            vx[k] *= friction; vz[k] *= friction;
            if (floor)
            {
                float sp = Mathf.Sqrt(vx[k] * vx[k] + vy[k] * vy[k] + vz[k] * vz[k]);
                if (sp < landSpeed || pbounce[k] >= maxBounces)
                {
                    LandCurrent(k);
                    return true;
                }
            }
        }
        if (pbounce[k] >= maxBounces * 2)
        {
            LandCurrent(k);
            return true;
        }
        return false;
    }

    void LandCurrent(int k, int hit = -1)
    {
        bool liquid = IsLiquidId(pmat[k]);
        LiquidMix mix = default;
        if (liquid)
        {
            if (!mixtures.TryGetValue(k, out mix)) mix = LiquidMix.Pure(pmat[k], pm[k]);
            // При ударе координаты частицы ещё в предыдущей (обычно пустой) клетке.
            if (hit >= 0 && ops.TryDeposit(hit, mix, pstate[k], w.ChunkOf(hit)))
            {
                landedCount++;
                return;
            }
        }

        int x = Mathf.Clamp(Mathf.FloorToInt(px[k]), 0, w.sx - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt(py[k]), 0, w.sy - 1);
        int z = Mathf.Clamp(Mathf.FloorToInt(pz[k]), 0, w.sz - 1);
        int i = FindLanding(x, y, z, liquid, mix);
        if (i < 0 || (liquid && !ops.TryDeposit(i, mix, pstate[k], w.ChunkOf(i))))
        {
            lostMass += pm[k];
            lostCount++;
            return;
        }
        if (!liquid)
        {
            if (w.mass[i] > 0) ops.Clear(i);
            ops.Create(i, pmat[k], pm[k]);
            w.state[i] = pstate[k];
            if (ops.Carries(pmat[k])) w.mass[i] = pm[k];
        }
        landedCount++;
    }

    bool CanLand(int i, bool liquid, LiquidMix mix)
    {
        if (!w.chunkLoaded[w.ChunkOf(i)]) return false;
        byte g = w.g[i];
        if (!liquid) return Passable(g);
        return g == 0 || (IsLiquidId(g) && w.Mixture(i).CanCombine(mix));
    }

    // Посадка: своя клетка, иначе ближайшая совместимая в радиусе landRadius.
    int FindLanding(int x, int y, int z, bool liquid, LiquidMix mix)
    {
        int i0 = w.Idx(x, y, z);
        if (CanLand(i0, liquid, mix)) return i0;

        int bi = -1;
        float bd = float.MaxValue;
        int R = landRadius;
        for (int dz = -R; dz <= R; dz++)
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                {
                    int xx = x + dx, yy = y + dy, zz = z + dz;
                    if (!w.In(xx, yy, zz)) continue;
                    float dd = dx * dx + dy * dy * 1.5f + dz * dz;
                    if (dd >= bd) continue;
                    int i = w.Idx(xx, yy, zz);
                    if (CanLand(i, liquid, mix)) { bi = i; bd = dd; }
                }
        return bi;
    }

    // ---- Отрисовка (инстансинг, три материала по типу вещества) ----
    public void Render(float vs)
    {
        if (count == 0) return;
        for (int group = 0; group < 3; group++)
        {
            int n = 0;
            for (int k = 0; k < count; k++)
            {
                MatKind kd = reg.kind[pmat[k]];
                int gi = kd == MatKind.Liquid ? 2 : (kd == MatKind.Powder ? 1 : 0);
                if (gi != group) continue;
                buf[n++] = Matrix4x4.TRS(
                    new Vector3(px[k], py[k], pz[k]) * vs,
                    Quaternion.identity,
                    Vector3.one * (vs * 0.8f));
                if (n == buf.Length)
                {
                    Graphics.DrawMeshInstanced(mesh, 0, mats[group], buf, n, null, ShadowCastingMode.Off, false);
                    n = 0;
                }
            }
            if (n > 0)
                Graphics.DrawMeshInstanced(mesh, 0, mats[group], buf, n, null, ShadowCastingMode.Off, false);
        }
    }
}