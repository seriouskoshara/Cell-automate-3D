using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Один объект наполнения, уже поставленный в комнату.
    public struct FillObject
    {
        public int featureId;
        public int materialId;
        public bool substrate;     // true: меняет пол, false: ставится на поверхность
        public FillShape shape;
        public float ang, rad;     // центр в полярных координатах мира
        public float u, v;         // центр в координатах комнаты
        public float hu, hv;       // половины размера вдоль дуги и вдоль радиуса, клеток
        public float eu, ev;       // половины габарита для проверок пересечения
        public float extent;       // радиус описанной окружности самого объекта
        public float reach;        // радиус описанной окружности вместе с подсыпкой
        public float p1, p2;       // фазы неровности пятна
        public float frameT;       // толщина стенки полого прямоугольника
        public int gapSide;        // сторона проёма полого прямоугольника: 0 наружу, 1 внутрь, 2 по часовой, 3 против
        public float gapHalf;      // половина ширины проёма
        public float scatter;      // доля клеток россыпи
        public int salt;           // соль для россыпи и неровности каймы
        public byte rot;           // поворот узора объекта
        public int underlayId;     // подсыпка, 0 если нет
        public float underlayMargin, underlayJitter;
        public bool underlayWalkable;
        public bool avoid;         // объект участвует в проверке пересечений

        // постройка: клетки берутся из сетки заготовки с поворотом mk и отражением
        public bool building;
        public MapGrid map;
        public int mk;
        public bool mirror;
        public int ox, oy, mw, mh; // левый нижний угол в мире и размер после поворота
    }

    // Наполнение одной комнаты (клетки схемы).
    public class RoomContent
    {
        public int ring, cell, sector;
        public int kind = -1;                  // индекс вида комнаты в секторе, -1 если комната пустая
        public string kindName = "";
        public float rmid, thc, hv, halfAng;   // геометрия комнаты
        public byte floorRot;                  // поворот узора пола комнаты (вдоль дуги кольца)
        public readonly List<Vector2> openings = new List<Vector2>();   // входы в локальных координатах (u, v)
        public FillObject[] objects = new FillObject[0];
        public FillObject[] buildings = new FillObject[0];
        public readonly List<Vector4> paths = new List<Vector4>();   // проходы к входам построек: (u0, v0, u1, v1)
        public int rejected;                   // сколько объектов не прошли правила (для отчёта)
    }

    // Наполнение комнат по правилам FillSet. Каждая комната строится из своего потока случайности
    // (seed, номер клетки схемы), поэтому результат не зависит от порядка обращения и от чанков.
    // Правила (как ставить) - FillSet; из чего - сектор; сколько и какого размера - кольцо.
    public class RoomFiller
    {
        const int STREAM_ROOM = 40;
        readonly WorldScheme S;
        readonly WorldGenSet G;
        readonly FillSet F;
        readonly Dictionary<int, RoomContent> cache = new Dictionary<int, RoomContent>();
        readonly float corrHalf;
        readonly float TWO_PI = WorldScheme.TWO_PI;

        // пятна пола по секторам в порядке списка FillSet
        readonly FeatureDef[][] patches;
        readonly NoiseField[][] patchFields;
        readonly bool[][] patchWalkable;

        public RoomFiller(WorldScheme scheme)
        {
            S = scheme;
            G = scheme.G;
            F = G.fill;
            corrHalf = Mathf.Max(1, F != null ? F.corridorWidth : 14) * 0.5f;

            int X = G.sectors.Count;
            patches = new FeatureDef[X][];
            patchFields = new NoiseField[X][];
            patchWalkable = new bool[X][];
            for (int s = 0; s < X; s++)
            {
                var list = new List<FeatureDef>();
                var sd = G.sectors[s];
                if (F != null && sd.patches != null)
                    foreach (var f in F.features)
                    {
                        if (f.kind != FeatureKind.Patch || !sd.patches.Contains(f.id)) continue;
                        var m = Mat(f.materialId);
                        if (m == null || m.layer != MatLayer.Substrate) continue;
                        list.Add(f);
                    }
                patches[s] = list.ToArray();
                patchFields[s] = new NoiseField[list.Count];
                patchWalkable[s] = new bool[list.Count];
                for (int k = 0; k < list.Count; k++)
                {
                    patchFields[s][k] = F.FindField(list[k].fieldId);
                    patchWalkable[s][k] = Mat(list[k].materialId).walkable;
                }
            }
        }

        public int CachedRooms { get { return cache.Count; } }

        MaterialDef Mat(int id) { return G.elements != null ? G.elements.Find(id) : null; }

        static float WrapAngle(float a)
        {
            const float PI = 3.14159265f;
            while (a > PI) a -= 2f * PI;
            while (a < -PI) a += 2f * PI;
            return a;
        }

        static float Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)s * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        static int FloorToInt(float v) { int i = (int)v; return v < i ? i - 1 : i; }

        // Поворот узора вдоль дуги в точке с углом th: 0 - узор вдоль X, 1 - вдоль Y.
        public static byte TangentRot(float th)
        {
            return Mathf.Abs(Mathf.Sin(th)) > Mathf.Abs(Mathf.Cos(th)) ? (byte)0 : (byte)1;
        }

        // Поворот узора вдоль радиуса.
        public static byte RadialRot(float th)
        {
            return Mathf.Abs(Mathf.Cos(th)) >= Mathf.Abs(Mathf.Sin(th)) ? (byte)0 : (byte)1;
        }

        public RoomContent Get(int r, int i)
        {
            int f = S.Flat(r, i);
            RoomContent rc;
            if (cache.TryGetValue(f, out rc)) return rc;
            rc = Build(r, i);
            cache[f] = rc;
            return rc;
        }

        // ---------- пятна пола ----------
        // Чистая функция точки: пол сектора, к которому по порядку применены пятна сектора.
        public int PatchFloor(int sector, int ring, int cell, int floorId, int wx, int wy, float r, float th, ref byte rot)
        {
            if (F == null || sector < 0 || sector >= patches.Length) return floorId;
            var list = patches[sector];
            if (list.Length == 0) return floorId;
            int corr = -1;   // -1 не считали, 0 нет, 1 на проходе
            for (int k = 0; k < list.Length; k++)
            {
                var p = list[k];
                if (p.onFloors.Count > 0 && !p.onFloors.Contains(floorId)) continue;
                var fl = patchFields[sector][k];
                if (fl != null)
                {
                    float val = GenNoise.Field(fl, S.seed, wx + 0.5f, wy + 0.5f);
                    if (val < p.fieldMin || val > p.fieldMax) continue;
                }
                if (!patchWalkable[sector][k])
                {
                    if (corr < 0) corr = ring >= 0 && cell >= 0 && InCorridor(ring, cell, r, th) ? 1 : 0;
                    if (corr == 1) continue;
                }
                floorId = p.materialId;
                rot = RotFor(p.rotation, rot, (byte)(Hash(ring, cell, p.id) * 4f));
            }
            return floorId;
        }

        static byte RotFor(PlaceRotation mode, byte roomRot, byte random)
        {
            switch (mode)
            {
                case PlaceRotation.None: return 0;
                case PlaceRotation.AlongRoom: return roomRot;
                case PlaceRotation.AcrossRoom: return (byte)(roomRot ^ 1);
                default: return (byte)(random & 3);
            }
        }

        public bool InCorridor(int ring, int cell, float r, float th)
        {
            var rc = Get(ring, cell);
            float u = WrapAngle(th - rc.thc) * rc.rmid;
            float v = r - rc.rmid;
            return CorridorDist(rc, u, v) < corrHalf;
        }

        // ---------- построение комнаты ----------
        float ArcHalf(int ownerRing, int b)
        {
            var k = S.ArcKind(b);
            return S.BaseHalf(ownerRing, k) + S.Amp(ownerRing, k);
        }

        float RadialHalf(int r, int between)
        {
            if (S.isSafe[r] || S.linkCw[r][between]) return 0f;
            var k = S.RadialKind(r, between);
            return S.BaseHalf(r, k) + S.Amp(r, k);
        }

        struct Cand { public FeatureDef f; public MaterialDef m; public int order; public int use; }

        static int StepKey(FillStep s) { return s == FillStep.Buildings ? 0 : (int)s; }

        RoomContent Build(int r, int i)
        {
            var rc = new RoomContent { ring = r, cell = i, sector = S.SectorOf(r, i) };
            int C = S.C[r];
            rc.rmid = (S.rb[r] + S.rb[r + 1]) * 0.5f;
            rc.thc = (i + 0.5f) / C * TWO_PI;
            rc.hv = (S.rb[r + 1] - S.rb[r]) * 0.5f;
            rc.halfAng = TWO_PI * 0.5f / C;
            rc.floorRot = TangentRot(rc.thc);
            float hu = rc.halfAng * rc.rmid;

            // входы: середины открытых сторон и ворот
            int left = (i - 1 + C) % C;
            if (S.linkCw[r][left]) rc.openings.Add(new Vector2(-hu, 0f));
            if (S.linkCw[r][i]) rc.openings.Add(new Vector2(hu, 0f));
            bool inner = r > 0 ? S.linkIn[r][i] : i == S.centerGate;
            if (inner) rc.openings.Add(new Vector2(0f, -rc.hv));
            if (r < S.L - 1)
            {
                int q = S.ratio[r + 1];
                for (int k = 0; k < q; k++)
                {
                    int j = i * q + k;
                    if (!S.linkIn[r + 1][j]) continue;
                    float a = (j + 0.5f) / S.C[r + 1] * TWO_PI;
                    rc.openings.Add(new Vector2(WrapAngle(a - rc.thc) * rc.rmid, rc.hv));
                }
            }
            else if (i == S.startCell) rc.openings.Add(new Vector2(0f, rc.hv));

            // комната уже доступна через Get: проверки пятен внутри построения видят её входы и не уходят в рекурсию
            cache[S.Flat(r, i)] = rc;

            if (F == null) return rc;

            // вид комнаты из сектора
            var sd = G.sectors[rc.sector];
            if (sd.rooms == null || sd.rooms.Count == 0) return rc;
            var rng = new GenRng(S.seed, STREAM_ROOM, S.Flat(r, i));
            float wsum = 0f;
            foreach (var k in sd.rooms) wsum += Mathf.Max(0f, k.weight);
            if (wsum <= 0f) return rc;
            float pick = (float)rng.Value() * wsum;
            int kind = sd.rooms.Count - 1;
            for (int k = 0; k < sd.rooms.Count; k++)
            {
                pick -= Mathf.Max(0f, sd.rooms[k].weight);
                if (pick < 0f) { kind = k; break; }
            }
            var rk = sd.rooms[kind];
            rc.kind = kind;
            rc.kindName = rk.name;

            float sizeScale = Mathf.Max(0.1f, S.ring[r].fillSize);

            // доступные объекты вида комнаты
            var feats = new List<FeatureDef>();
            var mats = new List<MaterialDef>();
            var shares = new List<float>();
            var maxes = new List<int>();
            float ssum = 0f, meanArea = 0f;
            if (rk.uses != null)
                foreach (var use in rk.uses)
                {
                    var f = F.Find(use.featureId);
                    if (f == null || f.kind == FeatureKind.Patch || use.share <= 0f || f.sizeMax < 1) continue;
                    if (f.kind == FeatureKind.Building)
                    {
                        float bs;
                        if (!BuildingUsable(f, out bs)) continue;
                        feats.Add(f); mats.Add(null); shares.Add(use.share); maxes.Add(use.max);
                        ssum += use.share;
                        if (f.generator != BuildingGen.None) bs *= sizeScale;
                        meanArea += use.share * bs * bs * 0.8f;
                        continue;
                    }
                    var m = Mat(f.materialId);
                    if (m == null || (m.layer != MatLayer.Substrate && m.layer != MatLayer.Surface)) continue;
                    feats.Add(f); mats.Add(m); shares.Add(use.share); maxes.Add(use.max);
                    ssum += use.share;
                    float sz = (Mathf.Max(1, f.sizeMin) + f.sizeMax) * 0.5f * sizeScale;
                    float cover = f.shape == FillShape.Blob ? 0.8f : f.shape == FillShape.Block ? 1f : f.shape == FillShape.Frame ? 0.45f : 0.25f;
                    meanArea += use.share * sz * sz * cover;
                }
            if (feats.Count == 0 || ssum <= 0f) return rc;
            meanArea /= ssum;

            // внутренняя область комнаты до стен (без отступов: отступ задаёт каждый объект)
            float vMin0 = -rc.hv + ArcHalf(r, r);
            float vMax0 = rc.hv - ArcHalf(r, r + 1);
            float uMin0 = -hu + RadialHalf(r, left);
            float uMax0 = hu - RadialHalf(r, i);
            if (vMax0 <= vMin0 || uMax0 <= uMin0) return rc;

            float density = Mathf.Clamp01(S.ring[r].fillDensity);
            float area = (uMax0 - uMin0) * (vMax0 - vMin0);
            int count = Mathf.Min(Mathf.Max(0, F.maxObjectsPerRoom), Mathf.RoundToInt(density * area / Mathf.Max(1f, meanArea)));
            int tries = Mathf.Max(1, F.placeTries);

            // кандидаты по долям, затем строго по шагам (внутри шага - в порядке выбора)
            var cands = new List<Cand>();
            for (int n = 0; n < count; n++)
            {
                float p = (float)rng.Value() * ssum;
                int idx = feats.Count - 1;
                for (int k = 0; k < feats.Count; k++) { p -= shares[k]; if (p < 0f) { idx = k; break; } }
                cands.Add(new Cand { f = feats[idx], m = mats[idx], order = n, use = idx });
            }
            // постройки первыми, затем шаги по порядку
            cands.Sort((a, b) =>
            {
                int ka = a.f.kind == FeatureKind.Building ? 0 : StepKey(a.f.step), kb = b.f.kind == FeatureKind.Building ? 0 : StepKey(b.f.step);
                return ka != kb ? ka.CompareTo(kb) : a.order.CompareTo(b.order);
            });

            var list = new List<FillObject>();
            var blds = new List<FillObject>();
            var used = new int[feats.Count];
            var bounds = new Vector4(uMin0, uMax0, vMin0, vMax0);
            foreach (var c in cands)
            {
                var f = c.f;
                if (maxes[c.use] > 0 && used[c.use] >= maxes[c.use]) continue;
                if (f.kind == FeatureKind.Building)
                {
                    FillObject bo;
                    if (PlaceBuilding(rc, sd, f, ref rng, blds, bounds, sizeScale, tries, out bo)) { blds.Add(bo); used[c.use]++; }
                    else rc.rejected++;
                    continue;
                }
                int smin = Mathf.Max(1, Mathf.RoundToInt(f.sizeMin * sizeScale));
                int smax = Mathf.Max(smin, Mathf.RoundToInt(f.sizeMax * sizeScale));
                float size = smin + rng.Range(smax - smin + 1);
                var ul = f.underlayId > 0 ? Mat(f.underlayId) : null;

                var o = new FillObject
                {
                    featureId = f.id,
                    materialId = f.materialId,
                    substrate = c.m.layer == MatLayer.Substrate,
                    shape = f.shape,
                    p1 = (float)rng.Value() * TWO_PI,
                    p2 = (float)rng.Value() * TWO_PI,
                    salt = rng.Range(1 << 20),
                    scatter = Mathf.Clamp(f.scatterDensity, 0.02f, 1f),
                    underlayId = ul != null && ul.layer == MatLayer.Substrate ? ul.id : 0,
                    underlayMargin = Mathf.Max(0f, f.underlayMargin),
                    underlayJitter = Mathf.Max(0f, f.underlayJitter),
                    underlayWalkable = ul != null && ul.walkable,
                    avoid = f.avoidOthers && c.m.layer == MatLayer.Surface
                };
                o.rot = RotFor(f.rotation, rc.floorRot, (byte)rng.Range(4));
                float aspect = 0.6f + 0.8f * (float)rng.Value();
                switch (f.shape)
                {
                    case FillShape.Blob: o.hu = o.hv = size * 0.5f; o.extent = size * 0.5f * 1.35f; break;
                    case FillShape.Scatter: o.hu = o.hv = size * 0.5f; o.extent = size * 0.5f; break;
                    default:
                        o.hu = size * 0.5f; o.hv = Mathf.Max(1f, size * 0.5f * aspect);
                        o.extent = Mathf.Sqrt(o.hu * o.hu + o.hv * o.hv);
                        break;
                }
                if (f.shape == FillShape.Frame)
                {
                    o.frameT = Mathf.Max(2f, Mathf.Round(size / 7f));
                    o.gapSide = rng.Range(4);
                    o.gapHalf = Mathf.Max(G.minWall + 2, size / 3f) * 0.5f;
                }
                o.reach = o.extent + (o.underlayId > 0 ? o.underlayMargin + o.underlayJitter : 0f);
                bool round = f.shape == FillShape.Blob || f.shape == FillShape.Scatter;
                o.eu = round ? o.extent : o.hu;
                o.ev = round ? o.extent : o.hv;

                float gMin = Mathf.Max(0f, f.wallGapMin), gMax = f.wallGapMax;
                float uLo = uMin0 + gMin + o.eu, uHi = uMax0 - gMin - o.eu;
                float vLo = vMin0 + gMin + o.ev, vHi = vMax0 - gMin - o.ev;
                if (uHi <= uLo || vHi <= vLo) { rc.rejected++; continue; }
                float need = corrHalf + (f.shape == FillShape.Frame ? o.extent + 2f : o.extent * 0.5f);

                bool placed = false;
                for (int t = 0; t < tries && !placed; t++)
                {
                    float u, v;
                    if (gMax > 0f)
                    {
                        // у стены: выбрать сторону и зазор в пределах [gMin, gMax]
                        float g = gMin + (float)rng.Value() * Mathf.Max(0f, gMax - gMin);
                        int side = rng.Range(4);
                        u = uLo + (float)rng.Value() * (uHi - uLo);
                        v = vLo + (float)rng.Value() * (vHi - vLo);
                        if (side == 0) u = uMin0 + g + o.eu;
                        else if (side == 1) u = uMax0 - g - o.eu;
                        else if (side == 2) v = vMin0 + g + o.ev;
                        else v = vMax0 - g - o.ev;
                    }
                    else
                    {
                        u = uLo + (float)rng.Value() * (uHi - uLo);
                        v = vLo + (float)rng.Value() * (vHi - vLo);
                    }
                    if (CorridorDist(rc, u, v) < need) continue;

                    // пересечения с уже поставленными объектами поверхности
                    if (o.avoid)
                    {
                        bool hit = false;
                        foreach (var q in list)
                        {
                            if (!q.avoid) continue;
                            if (Mathf.Abs(q.u - u) < q.eu + o.eu + 1f && Mathf.Abs(q.v - v) < q.ev + o.ev + 1f) { hit = true; break; }
                        }
                        if (hit) continue;
                    }

                    float ang = rc.thc + u / rc.rmid, rad = rc.rmid + v;
                    int wx = FloorToInt(Mathf.Cos(ang) * rad), wy = FloorToInt(Mathf.Sin(ang) * rad);

                    // постройки: центр не в постройке, объекты с пересечением держатся от неё на габарит
                    bool nearB = false;
                    for (int b = 0; b < blds.Count && !nearB; b++)
                    {
                        var q = blds[b];
                        int qi;
                        if (BuildingCell(ref q, wx, wy, out qi)) nearB = true;
                        else if (o.avoid && Mathf.Abs(q.u - u) < q.eu + o.eu + 1f && Mathf.Abs(q.v - v) < q.ev + o.ev + 1f) nearB = true;
                    }
                    if (nearB) continue;

                    // поле шума в центре объекта
                    if (f.fieldId > 0)
                    {
                        var fl = F.FindField(f.fieldId);
                        if (fl != null)
                        {
                            float val = GenNoise.Field(fl, S.seed, wx + 0.5f, wy + 0.5f);
                            if (val < f.fieldMin || val > f.fieldMax) continue;
                        }
                    }

                    // пол в центре объекта: пол сектора, пятна, ранее поставленные объекты и их подсыпка
                    if (f.onFloors.Count > 0)
                    {
                        byte fr = rc.floorRot;
                        int floor = PatchFloor(rc.sector, r, i, sd.floorId, wx, wy, rad, ang < 0 ? ang + TWO_PI : ang, ref fr);
                        floor = FloorFromObjects(blds, list, floor, ang, rad, wx, wy);
                        if (!f.onFloors.Contains(floor)) continue;
                    }

                    o.u = u; o.v = v;
                    o.ang = ang;
                    o.rad = rad;
                    placed = true;
                }
                if (placed) { list.Add(o); used[c.use]++; } else rc.rejected++;
            }
            rc.objects = list.ToArray();
            rc.buildings = blds.ToArray();
            return rc;
        }

        // ---------- постройки ----------
        bool BuildingUsable(FeatureDef f, out float size)
        {
            size = 0f;
            if (f.generator != BuildingGen.None)
            {
                var m = Mat(f.materialId);
                if (m == null || m.layer != MatLayer.Surface) return false;
                size = (Mathf.Max(10, f.sizeMin) + Mathf.Max(f.sizeMin, f.sizeMax)) * 0.5f;
                return true;
            }
            if (f.maps == null) return false;
            int n = 0; float a = 0f;
            foreach (var md in f.maps)
            {
                if (md == null || md.grid == null || md.grid.width < 1 || md.grid.height < 1) continue;
                n++; a += md.grid.width * md.grid.height;
            }
            if (n == 0) return false;
            size = Mathf.Sqrt(a / n);
            return true;
        }

        // Клетка постройки o в точке мира: true, если точка в маске.
        static bool BuildingCell(ref FillObject o, int wx, int wy, out int idx)
        {
            idx = -1;
            int lx = wx - o.ox, ly = wy - o.oy;
            if (lx < 0 || ly < 0 || lx >= o.mw || ly >= o.mh) return false;
            int mx, my;
            o.map.ToMap(o.mk, o.mirror, lx, ly, out mx, out my);
            int i = my * o.map.width + mx;
            if (o.map.mask[i] == 0) return false;
            idx = i;
            return true;
        }

        void ToRoom(RoomContent rc, float wx, float wy, out float u, out float v)
        {
            float r = Mathf.Sqrt(wx * wx + wy * wy);
            float th = Mathf.Atan2(wy, wx);
            u = WrapAngle(th - rc.thc) * rc.rmid;
            v = r - rc.rmid;
        }

        void ToWorld(RoomContent rc, float u, float v, out int wx, out int wy)
        {
            float ang = rc.thc + u / rc.rmid, rad = rc.rmid + v;
            wx = FloorToInt(Mathf.Cos(ang) * rad);
            wy = FloorToInt(Mathf.Sin(ang) * rad);
        }

        // Точка заблокирована постройкой (непустая поверхность в маске).
        static bool BlockedBy(List<FillObject> blds, int wx, int wy)
        {
            for (int k = 0; k < blds.Count; k++)
            {
                var o = blds[k];
                int idx;
                if (BuildingCell(ref o, wx, wy, out idx) && o.map.surf[idx] != 0) return true;
            }
            return false;
        }

        bool PlaceBuilding(RoomContent rc, SectorDef sd, FeatureDef f, ref GenRng rng, List<FillObject> blds, Vector4 bounds,
                           float sizeScale, int tries, out FillObject o)
        {
            o = new FillObject();
            MapGrid g = null;
            if (f.generator != BuildingGen.None)
            {
                int smin = Mathf.Max(10, Mathf.RoundToInt(f.sizeMin * sizeScale));
                int smax = Mathf.Max(smin, Mathf.RoundToInt(f.sizeMax * sizeScale));
                int size = smin + rng.Range(smax - smin + 1);
                g = MapGen.Build(f.generator, f.materialId, f.genFloorId, f.genDetailId, size, f.doorWidth, ref rng);
            }
            else
            {
                var pool = new List<MapData>();
                foreach (var md in f.maps) if (md != null && md.grid != null && md.grid.width > 0 && md.grid.height > 0) pool.Add(md);
                if (pool.Count > 0) g = pool[rng.Range(pool.Count)].grid;
            }
            if (g == null) return false;
            g.Ensure();

            float uMin0 = bounds.x, uMax0 = bounds.y, vMin0 = bounds.z, vMax0 = bounds.w;
            float gap = Mathf.Max(0f, f.wallGapMin);
            float half = 0.5f * Mathf.Sqrt(g.width * g.width + g.height * g.height);
            float uLo = uMin0 + gap + half * 0.5f, uHi = uMax0 - gap - half * 0.5f;
            float vLo = vMin0 + gap + half * 0.5f, vHi = vMax0 - gap - half * 0.5f;
            if (uHi <= uLo || vHi <= vLo) return false;
            int step = Mathf.Max(1, Mathf.Min(g.width, g.height) / 12);
            float roomCx = Mathf.Cos(rc.thc) * rc.rmid, roomCy = Mathf.Sin(rc.thc) * rc.rmid;

            for (int t = 0; t < tries * 2; t++)
            {
                float u = uLo + (float)rng.Value() * (uHi - uLo);
                float v = vLo + (float)rng.Value() * (vHi - vLo);
                float ang = rc.thc + u / rc.rmid, rad = rc.rmid + v;
                float cx = Mathf.Cos(ang) * rad, cy = Mathf.Sin(ang) * rad;
                int cwx = FloorToInt(cx), cwy = FloorToInt(cy);

                // проверки центра: поле шума и пол
                if (f.fieldId > 0)
                {
                    var fl = F.FindField(f.fieldId);
                    if (fl != null)
                    {
                        float val = GenNoise.Field(fl, S.seed, cwx + 0.5f, cwy + 0.5f);
                        if (val < f.fieldMin || val > f.fieldMax) continue;
                    }
                }
                if (f.onFloors.Count > 0)
                {
                    byte fr = rc.floorRot;
                    float th = ang; while (th < 0) th += TWO_PI; while (th >= TWO_PI) th -= TWO_PI;
                    int floor = PatchFloor(rc.sector, rc.ring, rc.cell, sd.floorId, cwx, cwy, rad, th, ref fr);
                    if (!f.onFloors.Contains(floor)) continue;
                }

                // поворот: первый вход смотрит на центр комнаты
                int bestK = 0; bool bestM = false;
                float dirX = roomCx - cx, dirY = roomCy - cy;
                int kN = f.allowRotate ? 4 : 1, mN = f.allowMirror ? 2 : 1;
                int start = rng.Range(kN * mN);
                if (g.entrances.Count > 0)
                {
                    float best = float.MinValue;
                    for (int q = 0; q < kN * mN; q++)
                    {
                        int qq = (q + start) % (kN * mN);
                        int k = qq % kN; bool mir = qq / kN == 1;
                        int W, H; g.SizeFor(k, out W, out H);
                        int lx, ly; g.FromMap(k, mir, g.entrances[0].x, g.entrances[0].y, out lx, out ly);
                        float ex = lx + 0.5f - W * 0.5f, ey = ly + 0.5f - H * 0.5f;
                        float dot = ex * dirX + ey * dirY;
                        if (dot > best + 0.001f) { best = dot; bestK = k; bestM = mir; }
                    }
                }
                else { bestK = start % kN; bestM = start / kN == 1; }

                int mw, mh; g.SizeFor(bestK, out mw, out mh);
                o = new FillObject
                {
                    featureId = f.id, materialId = f.materialId, building = true, map = g, mk = bestK, mirror = bestM,
                    ox = Mathf.RoundToInt(cx - mw * 0.5f), oy = Mathf.RoundToInt(cy - mh * 0.5f), mw = mw, mh = mh,
                    u = u, v = v, ang = ang, rad = rad, eu = half, ev = half, extent = half + 1f, reach = half + 1f, avoid = true
                };

                // клетки маски: внутри комнаты с зазором, вне проходов и других построек
                bool ok = true;
                for (int my = 0; my < g.height && ok; my += step)
                    for (int mx = 0; mx < g.width && ok; mx += step)
                    {
                        int X = mx, Y = my;
                        if (mx + step >= g.width) X = g.width - 1;
                        if (my + step >= g.height) Y = g.height - 1;
                        if (g.mask[g.Index(X, Y)] == 0) continue;
                        int lx, ly; g.FromMap(bestK, bestM, X, Y, out lx, out ly);
                        int wx = o.ox + lx, wy = o.oy + ly;
                        float pu, pv; ToRoom(rc, wx + 0.5f, wy + 0.5f, out pu, out pv);
                        if (pu < uMin0 + gap || pu > uMax0 - gap || pv < vMin0 + gap || pv > vMax0 - gap) { ok = false; break; }
                        if (CorridorDist(rc, pu, pv) < corrHalf) { ok = false; break; }
                        for (int b = 0; b < blds.Count && ok; b++)
                        {
                            var q = blds[b];
                            int qi;
                            if (BuildingCell(ref q, wx, wy, out qi)) ok = false;
                        }
                    }
                if (!ok) continue;

                // проход от первого входа к центру комнаты: не через стены этой и других построек
                Vector4 path = Vector4.zero;
                bool hasPath = false;
                if (g.entrances.Count > 0)
                {
                    int lx, ly; g.FromMap(bestK, bestM, g.entrances[0].x, g.entrances[0].y, out lx, out ly);
                    float eu, ev; ToRoom(rc, o.ox + lx + 0.5f, o.oy + ly + 0.5f, out eu, out ev);
                    float len = Mathf.Sqrt(eu * eu + ev * ev);
                    blds.Add(o);
                    for (float s = 1.5f; s < len && ok; s += 1.5f)
                    {
                        float k2 = 1f - s / len;
                        int wx, wy; ToWorld(rc, eu * k2, ev * k2, out wx, out wy);
                        if (BlockedBy(blds, wx, wy)) ok = false;
                    }
                    blds.RemoveAt(blds.Count - 1);
                    if (!ok) continue;
                    path = new Vector4(eu, ev, 0f, 0f);
                    hasPath = true;
                }
                if (hasPath) rc.paths.Add(path);
                return true;
            }
            return false;
        }

        int FloorFromObjects(List<FillObject> blds, List<FillObject> list, int floor, float th, float r, int wx, int wy)
        {
            for (int k = 0; k < blds.Count; k++)
            {
                var b = blds[k];
                int bi;
                if (BuildingCell(ref b, wx, wy, out bi)) return b.map.floor[bi] > 0 ? b.map.floor[bi] : floor;
            }
            for (int k = list.Count - 1; k >= 0; k--)
            {
                var o = list[k];
                float du = WrapAngle(th - o.ang) * r, dv = r - o.rad;
                if (du > o.reach || du < -o.reach || dv > o.reach || dv < -o.reach) continue;
                if (o.substrate && Inside(ref o, du, dv, wx, wy)) return o.materialId;
                if (o.underlayId > 0 && InsideUnderlay(ref o, du, dv, wx, wy)) return o.underlayId;
            }
            return floor;
        }

        // Расстояние от точки (u, v) до ближайшего прохода «вход - центр комнаты».
        static float CorridorDist(RoomContent rc, float u, float v)
        {
            float best = float.MaxValue;
            for (int k = 0; k < rc.openings.Count; k++)
            {
                Vector2 a = rc.openings[k];
                float l2 = a.x * a.x + a.y * a.y;
                float t = l2 > 0f ? Mathf.Clamp01((u * a.x + v * a.y) / l2) : 0f;
                float dx = u - a.x * t, dy = v - a.y * t;
                float d = dx * dx + dy * dy;
                if (d < best) best = d;
            }
            for (int k = 0; k < rc.paths.Count; k++)
            {
                Vector4 p = rc.paths[k];
                float ax = p.z - p.x, ay = p.w - p.y;
                float l2 = ax * ax + ay * ay;
                float t = l2 > 0f ? Mathf.Clamp01(((u - p.x) * ax + (v - p.y) * ay) / l2) : 0f;
                float dx = u - p.x - ax * t, dy = v - p.y - ay * t;
                float d = dx * dx + dy * dy;
                if (d < best) best = d;
            }
            if (best == float.MaxValue) best = u * u + v * v;
            return Mathf.Sqrt(best);
        }

        // ---------- применение в точке ----------
        // Пол (floorId, floorRot) может замениться объектом подложки или подсыпкой;
        // surfId - объект поверхности в точке, 0 если нет.
        public void Apply(int ring, int cell, int wx, int wy, float r, float th,
                          ref int floorId, ref byte floorRot, out int surfId, out byte surfRot)
        {
            surfId = 0; surfRot = 0;
            var rc = Get(ring, cell);
            for (int k = 0; k < rc.buildings.Length; k++)
            {
                int bi;
                if (!BuildingCell(ref rc.buildings[k], wx, wy, out bi)) continue;
                var b = rc.buildings[k];
                if (b.map.floor[bi] > 0) { floorId = b.map.floor[bi]; floorRot = (byte)((b.map.floorRot[bi] + b.mk) & 3); }
                surfId = b.map.surf[bi];
                surfRot = (byte)((b.map.surfRot[bi] + b.mk) & 3);
                return;
            }
            if (rc.objects.Length == 0) return;

            float u = WrapAngle(th - rc.thc) * rc.rmid;
            float v = r - rc.rmid;
            bool inCorr = CorridorDist(rc, u, v) < corrHalf;
            bool surfDone = false, floorDone = false;

            for (int k = rc.objects.Length - 1; k >= 0; k--)
            {
                var o = rc.objects[k];
                float du = WrapAngle(th - o.ang) * r;
                float dv = r - o.rad;
                if (du > o.reach || du < -o.reach || dv > o.reach || dv < -o.reach) continue;
                bool near = !(du > o.extent || du < -o.extent || dv > o.extent || dv < -o.extent);
                if (!o.substrate)
                {
                    if (!surfDone && !inCorr && near && Inside(ref o, du, dv, wx, wy))
                    {
                        surfId = o.materialId; surfRot = o.rot; surfDone = true;
                    }
                }
                else if (!floorDone && !inCorr && near && Inside(ref o, du, dv, wx, wy))
                {
                    floorId = o.materialId; floorRot = o.rot; floorDone = true;
                }
                if (!floorDone && o.underlayId > 0 && (!inCorr || o.underlayWalkable) && InsideUnderlay(ref o, du, dv, wx, wy))
                {
                    floorId = o.underlayId; floorRot = rc.floorRot; floorDone = true;
                }
                if (surfDone && floorDone) break;
            }
        }

        static float BlobR(ref FillObject o, float du, float dv)
        {
            float a = Mathf.Atan2(dv, du);
            return o.hu * (1f + 0.22f * Mathf.Sin(3f * a + o.p1) + 0.12f * Mathf.Sin(5f * a + o.p2));
        }

        static bool Inside(ref FillObject o, float du, float dv, int wx, int wy)
        {
            switch (o.shape)
            {
                case FillShape.Blob:
                    return Mathf.Sqrt(du * du + dv * dv) < BlobR(ref o, du, dv);
                case FillShape.Block:
                    return Mathf.Abs(du) < o.hu && Mathf.Abs(dv) < o.hv;
                case FillShape.Frame:
                    {
                        float au = Mathf.Abs(du), av = Mathf.Abs(dv);
                        if (au >= o.hu || av >= o.hv) return false;
                        if (au < o.hu - o.frameT && av < o.hv - o.frameT) return false;
                        switch (o.gapSide)
                        {
                            case 0: if (dv > 0f && au < o.gapHalf) return false; break;
                            case 1: if (dv < 0f && au < o.gapHalf) return false; break;
                            case 2: if (du > 0f && av < o.gapHalf) return false; break;
                            default: if (du < 0f && av < o.gapHalf) return false; break;
                        }
                        return true;
                    }
                default:
                    return du * du + dv * dv < o.hu * o.hu && Hash(wx, wy, o.salt) < o.scatter;
            }
        }

        // Подсыпка: форма объекта, расширенная на кайму с плавной неровностью.
        static bool InsideUnderlay(ref FillObject o, float du, float dv, int wx, int wy)
        {
            float m = o.underlayMargin;
            if (o.underlayJitter > 0f) m += o.underlayJitter * (GenNoise.Value(wx * 0.3f, wy * 0.3f, o.salt) * 2f - 1f);
            if (m < 0f) m = 0f;
            switch (o.shape)
            {
                case FillShape.Blob:
                    return Mathf.Sqrt(du * du + dv * dv) < BlobR(ref o, du, dv) + m;
                case FillShape.Block:
                case FillShape.Frame:
                    return Mathf.Abs(du) < o.hu + m && Mathf.Abs(dv) < o.hv + m;
                default:
                    {
                        float R = o.hu + m;
                        return du * du + dv * dv < R * R;
                    }
            }
        }
    }
}
