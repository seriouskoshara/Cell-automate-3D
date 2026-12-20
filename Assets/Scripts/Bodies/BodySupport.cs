using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Опоры: после разрушения твёрдое, потерявшее связь с якорем, отделяется телом или рассыпается частицами.
// Якорь: твёрдая клетка слоя y = 0, неразрушаемые материалы и материалы из списка anchorMaterials.
// Запуск проверки: явный запрос CheckSupport (взрыв, кисть) и события SupportEvents.Lost (потеря твёрдой клетки).
// Часть класса BodyManager. Размеры мира по каждой оси должны быть меньше 1024.
public partial class BodyManager
{
    [Header("Опоры")]
    public bool supportEnabled = true;
    [Tooltip("Имена материалов-якорей (кроме слоя y = 0 и неразрушаемых)")]
    public string[] anchorMaterials = new string[0];
    [Tooltip("Неразрушаемые материалы (Bedrock и т.п.) считать якорями")]
    public bool indestructibleAnchors = true;
    [Tooltip("Если связная область больше этого числа клеток и якорь не найден, считаем её опёртой")]
    public int supportScanLimit = 60000;
    [Tooltip("Куски не больше этого числа клеток рассыпаются частицами, а не становятся телом")]
    public int tinyPieceCells = 4;
    [Tooltip("Сколько клеток обрушаемого рассыпается в частицы за кадр")]
    public int crumblePerFrame = 800;
    [Tooltip("Запас вокруг радиуса разрушения, в клетках")]
    public float supportMargin = 2f;
    public int maxSupportSuspects = 20000;
    [Tooltip("Проверять опоры автоматически при потере твёрдой клетки (выгорание, таяние, кисть, реакции)")]
    public bool supportFromEvents = true;
    [Tooltip("Сколько потерянных клеток разбирать за кадр. Остальные ждут в очереди")]
    public int supportEventsPerFrame = 3000;

    struct SupReq
    {
        public int cx, cy, cz;
        public float radius, power;
        public Vector3 dir;
    }

    struct SupGroup
    {
        public List<int> cells;
        public int req;
    }

    struct Crumble
    {
        public int cell;
        public Vector3 v;
    }

    readonly List<SupReq> supReqs = new List<SupReq>();
    readonly List<SupGroup> supGroups = new List<SupGroup>();
    readonly List<Crumble> crumbleQ = new List<Crumble>();
    readonly List<bool> supRes = new List<bool>();
    readonly List<int> supStack = new List<int>();
    readonly List<int> supComp = new List<int>();
    readonly List<int> evtCells = new List<int>();

    int[] supVis;
    int supCounter;
    int supBase;
    readonly bool[] anchorMat = new bool[256];

    FreeParticles fpRef;
    FieldInfo fpField;
    int supDetached;
    int supCrumbled;

    // Запрос проверки опор вокруг точки разрушения (клетки сетки). Вызывается из взрыва и кисти
    public static void CheckSupport(int cx, int cy, int cz, float radius, float power, Vector3 dir)
    {
        var m = Instance;
        if (m == null) { Debug.LogWarning("[Опоры] BodyManager.Instance не задан"); return; }
        if (!m.supportEnabled) { Debug.LogWarning("[Опоры] supportEnabled выключен в Inspector"); return; }
        if (m.w == null) { Debug.LogWarning("[Опоры] BodyManager ещё не инициализирован"); return; }
        if (m.supReqs.Count >= 64)
        {
            Debug.LogWarning("[Опоры] очередь переполнена: ProcessSupport не выполняется (смотрите красные ошибки выше)");
            return;
        }
        Debug.Log("[Опоры] запрос: " + cx + ", " + cy + ", " + cz + ", r = " + radius);
        m.supReqs.Add(new SupReq { cx = cx, cy = cy, cz = cz, radius = radius, power = power, dir = dir });
    }

    FreeParticles GetFp()
    {
        if (fpRef != null) return fpRef;
        if (fpField == null)
            fpField = typeof(WorldController).GetField("fp", BindingFlags.NonPublic | BindingFlags.Instance);
        if (fpField != null) fpRef = fpField.GetValue(wc) as FreeParticles;
        return fpRef;
    }

    void BuildAnchors()
    {
        System.Array.Clear(anchorMat, 0, anchorMat.Length);
        var lib = wc.library;
        if (lib == null) return;
        for (int i = 1; i < reg.n && i < lib.materials.Count; i++)
        {
            string nm = lib.materials[i].name;
            if (indestructibleAnchors &&
                float.IsPositiveInfinity(MaterialStrength.Get(nm, lib.materials[i].kind)))
                anchorMat[i] = true;
            if (anchorMaterials != null)
                for (int a = 0; a < anchorMaterials.Length; a++)
                    if (anchorMaterials[a] == nm) { anchorMat[i] = true; break; }
        }
    }

    bool IsAnchorCell(int i, int y)
    {
        return y == 0 || anchorMat[w.g[i]];
    }

    bool TouchesOpen(int x, int y, int z)
    {
        for (int d = 0; d < 6; d++)
        {
            int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
            if (!w.In(nx, ny, nz)) continue;
            if (!isSol[w.g[w.Idx(nx, ny, nz)]]) return true;
        }
        return false;
    }

    static int Pack(int x, int y, int z) { return x | (y << 10) | (z << 20); }

    // Поиск в глубину от клетки si (сначала вниз). Опёрта ли связная область
    void CheckComponent(int sx, int sy, int sz, int si, int reqIndex)
    {
        int id = supBase + supRes.Count;
        supRes.Add(false);
        int myIdx = id - supBase;

        supComp.Clear();
        supStack.Clear();
        supVis[si] = id;
        supComp.Add(si);

        bool supported = IsAnchorCell(si, sy);
        if (!supported) supStack.Add(Pack(sx, sy, sz));

        while (!supported && supStack.Count > 0)
        {
            int p = supStack[supStack.Count - 1];
            supStack.RemoveAt(supStack.Count - 1);
            int x = p & 1023, y = (p >> 10) & 1023, z = (p >> 20) & 1023;

            for (int d = 0; d < 6; d++)
            {
                int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                if (!w.In(nx, ny, nz)) continue;
                int j = w.Idx(nx, ny, nz);

                // Выгруженный чанк считаем опорой
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) { supported = true; break; }
                if (!isSol[w.g[j]]) continue;

                int v = supVis[j];
                if (v >= supBase)
                {
                    if (v != id && supRes[v - supBase]) { supported = true; break; }
                    continue;
                }

                if (IsAnchorCell(j, ny)) { supported = true; break; }

                supVis[j] = id;
                supComp.Add(j);
                supStack.Add(Pack(nx, ny, nz));
                if (supComp.Count > supportScanLimit) { supported = true; break; }
            }
        }

        if (supported)
        {
            supRes[myIdx] = true;
            return;
        }

        supGroups.Add(new SupGroup { cells = new List<int>(supComp), req = reqIndex });
    }

    void ProcessSupport()
    {
        RunCrumble();
        SupportEvents.Enabled = supportEnabled && supportFromEvents;

        if (!supportEnabled)
        {
            supReqs.Clear();
            SupportEvents.Clear();
            return;
        }

        evtCells.Clear();
        if (supportFromEvents && w != null)
            SupportEvents.Drain(evtCells, supportEventsPerFrame);

        if (supReqs.Count == 0 && evtCells.Count == 0) return;

        BuildAnchors();
        if (supVis == null || supVis.Length != w.Length)
        {
            supVis = new int[w.Length];
            supCounter = 0;
        }
        supBase = supCounter + 1;
        supRes.Clear();
        supGroups.Clear();

        int suspects = 0;
        for (int ri = 0; ri < supReqs.Count && suspects <= maxSupportSuspects; ri++)
        {
            var rq = supReqs[ri];
            float rr = rq.radius + supportMargin;
            float rr2 = rr * rr;
            int R = Mathf.CeilToInt(rr);
            for (int dy = -R; dy <= R && suspects <= maxSupportSuspects; dy++)
                for (int dz = -R; dz <= R && suspects <= maxSupportSuspects; dz++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        if (dx * dx + dy * dy + dz * dz > rr2) continue;
                        int x = rq.cx + dx, y = rq.cy + dy, z = rq.cz + dz;
                        if (!w.In(x, y, z)) continue;
                        int i = w.Idx(x, y, z);
                        if (!isSol[w.g[i]]) continue;
                        if (supVis[i] >= supBase) continue;
                        if (!TouchesOpen(x, y, z)) continue;
                        suspects++;
                        CheckComponent(x, y, z, i, ri);
                    }
        }

        // События: твёрдые соседи потерянных клеток. Импульса нет (power = 0)
        if (evtCells.Count > 0)
        {
            int ex, ey, ez;
            w.Coords(evtCells[0], out ex, out ey, out ez);
            int evtIdx = supReqs.Count;
            supReqs.Add(new SupReq { cx = ex, cy = ey, cz = ez, radius = 0f, power = 0f, dir = Vector3.zero });

            for (int e = 0; e < evtCells.Count && suspects <= maxSupportSuspects; e++)
            {
                int ci = evtCells[e];
                if (ci < 0 || ci >= w.Length) continue;
                if (!w.chunkLoaded[ci >> VoxelWorld.ChunkShift]) continue;
                if (isSol[w.g[ci]]) continue;          // клетка снова твёрдая

                int x, y, z;
                w.Coords(ci, out x, out y, out z);
                for (int d = 0; d < 6; d++)
                {
                    int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                    if (!w.In(nx, ny, nz)) continue;
                    int j = w.Idx(nx, ny, nz);
                    if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
                    if (!isSol[w.g[j]]) continue;
                    if (supVis[j] >= supBase) continue;
                    suspects++;
                    CheckComponent(nx, ny, nz, j, evtIdx);
                }
            }
        }

        for (int gi = 0; gi < supGroups.Count; gi++)
        {
            var grp = supGroups[gi];
            var rq = supReqs[grp.req];
            int n = grp.cells.Count;
            bool done = false;

            if (n > tinyPieceCells && n <= maxCutCells && bodies.Count < maxBodies)
            {
                if (Detach(grp.cells))
                {
                    var nb = bodies[bodies.Count - 1];
                    ApplySupportImpulse(nb, rq);
                    supDetached++;
                    done = true;
                }
            }
            if (!done) QueueCrumble(grp.cells, rq);
        }

        if (supGroups.Count > 0)
            status = "Опоры: отделено тел " + supDetached + ", рассыпано клеток " + supCrumbled;

        supCounter = supBase + supRes.Count;
        supGroups.Clear();
        supReqs.Clear();
    }

    // Импульс отделившемуся телу от взрыва или выстрела
    void ApplySupportImpulse(Body b, SupReq rq)
    {
        if (rq.power <= 0f || b.go == null) return;
        float vs = wc.voxelSize;
        Vector3 c = new Vector3(rq.cx + 0.5f, rq.cy + 0.5f, rq.cz + 0.5f) * vs;
        var t = b.go.transform;

        float best = float.MaxValue;
        Vector3 hp = t.position;
        for (int k = 0; k < b.pts.Length; k++)
        {
            Vector3 p = t.TransformPoint(b.pts[k]);
            float d2 = (p - c).sqrMagnitude;
            if (d2 < best) { best = d2; hp = p; }
        }

        float r = Mathf.Max((rq.radius + supportMargin) * vs, 1e-4f);
        float fall = 1f - Mathf.Clamp01(Mathf.Sqrt(best) / r);
        Vector3 dn = rq.dir.sqrMagnitude > 1e-6f ? rq.dir.normalized : Vector3.zero;
        Vector3 radial = hp - c;
        radial = radial.sqrMagnitude > 1e-8f ? radial.normalized : Vector3.up;
        Vector3 push = radial * 0.5f + dn * 0.5f;
        push = push.sqrMagnitude > 1e-6f ? push.normalized : radial;

        float dvm = blastImpulse * rq.power * fall / Mathf.Max(b.rb.mass, 1f);
        dvm = Mathf.Min(dvm, blastMaxSpeed);
        Vector3 dv = push * dvm;

        b.rb.linearVelocity += dv;
        Vector3 lever = hp - b.rb.worldCenterOfMass;
        float l2 = lever.sqrMagnitude;
        if (l2 > 1e-6f)
            b.rb.angularVelocity += Vector3.Cross(lever, dv) / Mathf.Max(l2, vs * vs);
        b.rb.WakeUp();
    }

    // Клетки неопёртой области ставятся в очередь на рассыпание частицами
    void QueueCrumble(List<int> cells, SupReq rq)
    {
        Vector3 c = new Vector3(rq.cx + 0.5f, rq.cy + 0.5f, rq.cz + 0.5f);
        Vector3 dn = rq.dir.sqrMagnitude > 1e-6f ? rq.dir.normalized : Vector3.zero;
        float sp = Mathf.Min(rq.power * 0.3f, 20f);

        for (int q = 0; q < cells.Count; q++)
        {
            int i = cells[q];
            int x, y, z;
            w.Coords(i, out x, out y, out z);
            Vector3 radial = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - c;
            radial = radial.sqrMagnitude > 1e-6f ? radial.normalized : Vector3.up;
            Vector3 v = (radial * 0.5f + dn * 0.5f) * sp * Random.Range(0.5f, 1.2f);
            v.x += Random.Range(-1f, 1f) * 2f;
            v.y += Random.Range(0f, 1f);
            v.z += Random.Range(-1f, 1f) * 2f;
            crumbleQ.Add(new Crumble { cell = i, v = v });
        }
        supCrumbled += cells.Count;
    }

    void RunCrumble()
    {
        if (crumbleQ.Count == 0) return;
        var fpr = GetFp();
        if (fpr == null) { crumbleQ.Clear(); return; }

        int n = Mathf.Min(crumblePerFrame, crumbleQ.Count);
        for (int q = 0; q < n; q++)
        {
            var c = crumbleQ[crumbleQ.Count - 1];
            crumbleQ.RemoveAt(crumbleQ.Count - 1);
            if (!isSol[w.g[c.cell]]) continue;
            if (!fpr.Emit(c.cell, c.v))
            {
                crumbleQ.Add(c);   // частицам нет места, повторим в следующем кадре
                break;
            }
        }
    }
}