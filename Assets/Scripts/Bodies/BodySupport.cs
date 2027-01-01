using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Опоры: после разрушения твёрдое, потерявшее связь с якорем, отделяется телом или рассыпается частицами.
// Якорь: твёрдая клетка слоя y = 0, неразрушаемые материалы и материалы из списка anchorMaterials.
// Запуск проверки: явный запрос CheckSupport (взрыв, кисть) и события SupportEvents.Lost (потеря твёрдой клетки).
// Локальные индексы очереди должны быть разобраны до переиспользования слотов.
public partial class BodyManager
{
    public bool supportEnabled = true;
    [Tooltip("Имена материалов-якорей (кроме слоя y = 0 и неразрушаемых)")]
    public string[] anchorMaterials = new string[0];
    [Tooltip("Неразрушаемые материалы (Bedrock и т.п.) считать якорями")]
    public bool indestructibleAnchors = true;
    [Tooltip("Сколько клеток обрушаемого рассыпается в частицы за кадр")]
    public int crumblePerFrame = 800;
    [Tooltip("Запас вокруг радиуса разрушения, в клетках")]
    public float supportMargin = 2f;
    public int maxSupportSuspects = 20000;
    [Tooltip("Проверять опоры автоматически при потере твёрдой клетки (выгорание, таяние, кисть, реакции)")]
    public bool supportFromEvents = true;
    [Tooltip("Сколько потерянных клеток разбирать за кадр. Остальные ждут в очереди")]
    public int supportEventsPerFrame = 3000;
    [Min(1), Tooltip("После скольких новых тел от потери опоры отложить следующие события до нового кадра. Соседи одной клетки проверяются вместе")]
    public int supportBodiesPerFrame = 2;
    [Min(0), Tooltip("Горящие куски до этого размера осыпаются частицами. 0 оставляет обычный порог.")]
    public int burningPieceCells = 32;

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
        public bool body;
    }

    struct Crumble
    {
        public int cell;
        public Vector3 kick;
    }

    readonly List<SupReq> supReqs = new List<SupReq>();
    readonly List<SupGroup> supGroups = new List<SupGroup>();
    readonly List<Crumble> crumbleQ = new List<Crumble>();
    readonly List<bool> supRes = new List<bool>();
    readonly List<int> supStack = new List<int>();
    readonly List<int> supComp = new List<int>();

    // Положительные метки действуют один проход. Отрицательная живёт до выдачи
    // частицы: ещё видимая клетка уже не опора и не часть следующего обрушения.
    const int QueuedForCrumble = -1;
    CellPages<int> supVis;
    int supCounter;
    int supBase;
    readonly bool[] anchorMat = new bool[256];

    FreeParticles fpRef;
    FieldInfo fpField;
    int supDetached;
    int supCrumbled;

    // Запрос проверки опор вокруг точки разрушения (клетки сетки). Вызывается из взрыва и кисти
    public static void CheckSupport(int cx, int cy, int cz, float radius, float power, Vector3 dir, VoxelWorld source = null)
    {
        var m = Instance;
        if (source != null && (m == null || m.w != source)) return;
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

    bool SeenOrQueued(int i)
    {
        int mark = supVis[i];
        return mark == QueuedForCrumble || mark >= supBase;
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


    // Поиск в глубину от клетки si (сначала вниз). Опёрта ли связная область
    void CheckComponent(int si, int sy, int reqIndex)
    {
        int id = supBase + supRes.Count;
        supRes.Add(false);
        int myIdx = id - supBase;

        supComp.Clear();
        supStack.Clear();
        supVis[si] = id;
        supComp.Add(si);

        bool supported = IsAnchorCell(si, sy);
        if (!supported) supStack.Add(si);

        while (!supported && supStack.Count > 0)
        {
            int p = supStack[supStack.Count - 1];
            supStack.RemoveAt(supStack.Count - 1);
            w.Coords(p, out int x, out int y, out int z);

            for (int d = 0; d < 6; d++)
            {
                int j = NeighborCell(p, x, y, z, d);
                if (j < 0)
                {
                    int nx = x + DX[d], ny = y + DY[d], nz = z + DZ[d];
                    if (w.Windowed && (uint)nx < VoxelWorld.MapSide && (uint)nz < VoxelWorld.MapSide && (uint)ny < w.sy)
                    {
                        postponed.Add(VoxelWorld.WorldKey(x,y,z));
                        supported = true;
                        break;
                    }
                    continue;
                }
                // Выгруженный чанк считаем опорой
                if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) { supported = true; break; }
                if (!isSol[w.g[j]]) continue;

                int v = supVis[j];
                if (v == QueuedForCrumble) continue;
                if (v >= supBase)
                {
                    if (v != id && supRes[v - supBase]) { supported = true; break; }
                    continue;
                }

                if (IsAnchorCell(j, y + DY[d])) { supported = true; break; }

                supVis[j] = id;
                supComp.Add(j);
                supStack.Add(j);
            }
        }

        if (supported)
        {
            supRes[myIdx] = true;
            return;
        }

        supGroups.Add(new SupGroup { cells = new List<int>(supComp), req = reqIndex, body=FitsBody(supComp) });
    }

    bool FitsBody(List<int> cells)
    {
        int n=cells.Count;
        if (n>maxCutCells || n<=(wc ? wc.tinyPieceCells : 0)) return false;
        if (n<=burningPieceCells && reg!=null)
            foreach (int i in cells)
                if (reg.tickRules[w.g[i]]?.pulse!=null) return false;
        return true;
    }

    void ProcessSupport()
    {
        long start=PerfStats.Now();
        try {ProcessSupportQueue(start);}
        finally {PerfStats.supportTicks+=PerfStats.Now()-start;}
    }

    void ProcessSupportQueue(long start)
    {
        RunCrumble();
        if (supportEnabled && w.Windowed) ResumeSupport();
        SupportEvents.Enabled = supportEnabled && supportFromEvents;

        if (!supportEnabled)
        {
            supReqs.Clear();
            SupportEvents.Clear();
            return;
        }

        int events = supportFromEvents ? Mathf.Min(SupportEvents.Pending, supportEventsPerFrame) : 0;
        if (supReqs.Count == 0 && events <= 0) return;

        BuildAnchors();
        if (supVis == null || supVis.Length != w.Length || supCounter > int.MaxValue - w.Length - 1)
        {
            supVis = new CellPages<int>(w.chunkCount);
            foreach (var c in crumbleQ) supVis[c.cell] = QueuedForCrumble;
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
                        if (SeenOrQueued(i)) continue;
                        if (!TouchesOpen(x, y, z)) continue;
                        suspects++;
                        CheckComponent(i, y, ri);
                    }
        }

        // У события нет импульса. Пока не закончили всех шестерых соседей,
        // не прерываемся, иначе можно потерять одну из ветвей обрушения.
        if (events > 0)
        {
            int evtIdx = supReqs.Count;
            supReqs.Add(default);
            int candidates = 0;
            int budget = Mathf.Max(1, supportBodiesPerFrame);

            for (int e = 0; e < events && suspects <= maxSupportSuspects && candidates < budget; e++)
            {
                // Bound bursts of support searches. Never split the six faces
                // of a loss, consume at least one group, leave other events queued.
                if(e>0 && (e&15)==0 && PerfStats.ToMs(PerfStats.Now()-start)>=2)break;
                if (!SupportEvents.TryTake(out int ci)) break;
                if (ci < 0 || ci >= w.Length) continue;
                if (!w.chunkLoaded[ci >> VoxelWorld.ChunkShift]) continue;
                if (isSol[w.g[ci]]) continue;          // клетка снова твёрдая

                int x, y, z;
                w.Coords(ci, out x, out y, out z);
                int firstGroup = supGroups.Count;
                for (int d = 0; d < 6; d++)
                {
                    int j = NeighborCell(ci, x, y, z, d);
                    if (j < 0) continue;
                    if (!w.chunkLoaded[j >> VoxelWorld.ChunkShift]) continue;
                    if (!isSol[w.g[j]]) continue;
                    if (SeenOrQueued(j)) continue;
                    suspects++;
                    CheckComponent(j, y + DY[d], evtIdx);
                }
                for (int g = firstGroup; g < supGroups.Count; g++)
                    if (supGroups[g].body) candidates++;
            }
        }

        for (int gi = 0; gi < supGroups.Count; gi++)
        {
            var grp = supGroups[gi];
            var rq = supReqs[grp.req];
            int n = grp.cells.Count;
            bool done = false;

            if (grp.body)
            {
                if (Detach(grp.cells, wholeComponent: true))
                {
                    var nb = bodies[bodies.Count - 1];
                    ApplySupportImpulse(nb, rq);
                    if(w.sound!=null && nb.pointCount>0)
                        w.sound.Fragment(nb.rb.worldCenterOfMass,nb.ptsMat[0],Mathf.Sqrt(n)*.055f);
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
        for (int k = 0; k < b.pointCount; k++)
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
        Vector3 dn = rq.dir.sqrMagnitude > 1e-6f ? rq.dir.normalized : Vector3.zero;
        float sp = Mathf.Min(rq.power * 0.3f, 20f);

        for (int q = 0; q < cells.Count; q++)
        {
            int i = cells[q];
            Vector3 kick = Vector3.zero;
            if (sp > 0f)
            {
                w.Coords(i, out int x, out int y, out int z);
                Vector3 radial = new Vector3(x - rq.cx, y - rq.cy, z - rq.cz);
                radial = radial.sqrMagnitude > 1e-6f ? radial.normalized : Vector3.up;
                kick = (radial * 0.5f + dn * 0.5f) * sp * Random.Range(0.5f, 1.2f);
            }
            supVis[i] = QueuedForCrumble;
            crumbleQ.Add(new Crumble { cell = i, kick = kick });
        }
        supCrumbled += cells.Count;
    }

    void ClearCrumble()
    {
        foreach (var c in crumbleQ) supVis[c.cell] = 0;
        crumbleQ.Clear();
    }

    void RunCrumble()
    {
        if (crumbleQ.Count == 0) return;
        var fpr = GetFp();
        if (fpr == null) { ClearCrumble(); return; }

        int n = Mathf.Min(crumblePerFrame, crumbleQ.Count);
        for (int q = 0; q < n; q++)
        {
            var c = crumbleQ[crumbleQ.Count - 1];
            if (isSol[w.g[c.cell]])
            {
                if (fpr.count >= fpr.cap) break;
                Vector3 v = c.kick;
                v.x += Random.Range(-2f, 2f);
                v.y += Random.Range(0f, 1f);
                v.z += Random.Range(-2f, 2f);
                if (!fpr.Crumble(c.cell, v)) break;
            }
            supVis[c.cell] = 0;
            crumbleQ.RemoveAt(crumbleQ.Count - 1);
        }
    }
}
