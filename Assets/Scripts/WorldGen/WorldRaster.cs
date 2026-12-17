using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen
{
    // Что лежит в точке мира по схеме.
    public struct WorldSample
    {
        public int floorId;     // материал подложки
        public int wallId;      // материал стены на поверхности, 0 если стены нет
        public int sector;      // индекс сектора по углу
        public int ring;        // индекс кольца от центра; -1 поле старта, -2 центр
        public bool onPath;     // клетка схемы лежит на основном пути
        public int cell;        // номер клетки схемы (комнаты) в кольце, -1 вне колец
        public int fillId;      // предмет наполнения на поверхности, 0 если нет
        public byte floorRot;   // поворот узора пола (0..3)
        public byte wallRot;    // поворот узора стены: вдоль стены
        public byte fillRot;    // поворот узора объекта наполнения
    }

    // Растеризация схемы в клетки. Результат в точке это чистая функция (seed, настройки, x, y):
    // нет швов на границах чанков и нет зависимости от порядка генерации.
    // Координаты мира в клетках, центр круга в (0, 0).
    public class WorldRaster
    {
        public readonly WorldScheme S;
        readonly WorldGenSet G;
        readonly int seed;
        readonly float minHalf;
        readonly float TWO_PI = WorldScheme.TWO_PI;

        // половина стороны квадрата мира (круг плюс зона старта)
        public readonly int Half;
        public int Size { get { return Half * 2; } }

        // Наполнение комнат. Выключается флагом fillRooms (например, для чистой схемы).
        public readonly RoomFiller Filler;
        public bool fillRooms = true;

        public WorldRaster(WorldScheme scheme)
        {
            S = scheme;
            G = scheme.G;
            seed = scheme.seed;
            minHalf = Mathf.Max(1, G.minWall) * 0.5f;
            Half = Mathf.CeilToInt(S.OuterRadius) + Mathf.Max(0, G.fieldMargin);
            Filler = new RoomFiller(scheme);
        }

        // ---------- гладкий шум от seed и координат мира ----------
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

        // значение в [-1, 1]
        float Noise(float x, float y, int salt)
        {
            int s = seed * 31 + salt;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(x0, y0, s), b = Hash(x0 + 1, y0, s);
            float c = Hash(x0, y0 + 1, s), d = Hash(x0 + 1, y0 + 1, s);
            float v = Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
            return v * 2f - 1f;
        }

        // Половина толщины стены с одной стороны: база плюс гладкое отклонение, не меньше половины минимума.
        // (px, py) это точка на оси стены, поэтому шум одинаков вдоль стены при любом разбиении на чанки.
        float SideHalf(int ownerRing, WallKind k, float px, float py, int salt)
        {
            var rd = S.ring[ownerRing];
            float wl = Mathf.Max(1f, rd.wavelength);
            float h = S.BaseHalf(ownerRing, k) + S.Amp(ownerRing, k) * Noise(px / wl, py / wl, salt);
            return h < minHalf ? minHalf : h;
        }

        public int CellAt(int r, float th)
        {
            int i = (int)(th / TWO_PI * S.C[r]);
            return i >= S.C[r] ? S.C[r] - 1 : (i < 0 ? 0 : i);
        }

        static float WrapAngle(float a)
        {
            const float PI = 3.14159265f;
            while (a > PI) a -= 2f * PI;
            while (a < -PI) a += 2f * PI;
            return a;
        }

        // Открыта ли дуговая граница b в точке (r, th). На границах зон и круга проём шириной gateWidth.
        bool ArcOpen(int b, float r, float th)
        {
            int j, cells;
            bool linked;
            if (b >= S.L) { cells = S.C[S.L - 1]; j = CellAt(S.L - 1, th); linked = j == S.startCell; }
            else if (b <= 0) { cells = S.C[0]; j = CellAt(0, th); linked = j == S.centerGate; }
            else { cells = S.C[b]; j = CellAt(b, th); linked = S.linkIn[b][j]; }
            if (!linked) return false;
            if (S.ArcKind(b) == WallKind.ArcInZone || G.gateWidth <= 0) return true;
            float center = (j + 0.5f) / cells * TWO_PI;
            return Mathf.Abs(WrapAngle(th - center)) * r < G.gateWidth * 0.5f;
        }

        // Стена дуговой границы b со стороны кольца ownerRing.
        bool ArcWall(int b, int ownerRing, float r, float th, float ct, float st)
        {
            float R0 = S.rb[b];
            float d = r - R0;
            int salt = d < 0 ? 13 : 14;
            if (d < 0) d = -d;
            var k = S.ArcKind(b);
            // быстрый отсев: дальше максимально возможной половины
            if (d >= S.BaseHalf(ownerRing, k) + S.Amp(ownerRing, k) && d >= minHalf) return false;
            float h = SideHalf(ownerRing, k, R0 * ct, R0 * st, salt);
            if (d >= h) return false;
            return !ArcOpen(b, r, th);
        }

        // Радиальные стены кольца лабиринта.
        bool RadialWall(int rr, float r, float th)
        {
            if (S.isSafe[rr]) return false;
            int c = S.C[rr];
            float f = th / TWO_PI * c;
            int idx = (int)f; if (idx >= c) idx = c - 1;
            float frac = f - idx, arc = TWO_PI * r / c;

            int left = (idx - 1 + c) % c;               // стена между left и idx, точка с её стороны +
            if (!S.linkCw[rr][left])
            {
                var k = S.RadialKind(rr, left);
                float dist = frac * arc;
                if (dist < S.BaseHalf(rr, k) + S.Amp(rr, k) || dist < minHalf)
                {
                    float phi = (float)idx / c * TWO_PI;
                    if (dist < SideHalf(rr, k, r * Mathf.Cos(phi), r * Mathf.Sin(phi), 11)) return true;
                }
            }
            if (!S.linkCw[rr][idx])                     // стена между idx и idx+1, точка с её стороны -
            {
                var k = S.RadialKind(rr, idx);
                float dist = (1f - frac) * arc;
                if (dist < S.BaseHalf(rr, k) + S.Amp(rr, k) || dist < minHalf)
                {
                    float phi = (float)(idx + 1) / c * TWO_PI;
                    if (dist < SideHalf(rr, k, r * Mathf.Cos(phi), r * Mathf.Sin(phi), 12)) return true;
                }
            }
            return false;
        }

        public void Sample(int wx, int wy, out WorldSample o)
        {
            float fx = wx + 0.5f, fy = wy + 0.5f;
            float r = Mathf.Sqrt(fx * fx + fy * fy);
            float th = Mathf.Atan2(fy, fx); if (th < 0) th += TWO_PI;
            float ct = r > 0.0001f ? fx / r : 1f, st = r > 0.0001f ? fy / r : 0f;
            int sec = (int)(th / TWO_PI * S.X); if (sec >= S.X) sec = S.X - 1;
            o.sector = sec;
            o.onPath = false;
            o.cell = -1;
            o.fillId = 0;
            o.floorRot = 0;
            o.fillRot = 0;
            o.wallRot = RoomFiller.TangentRot(th);
            bool wall;

            if (r < S.rb[0])
            {
                o.ring = -2;
                o.floorId = G.centerFloorId;
                wall = ArcWall(0, 0, r, th, ct, st);         // половина со стороны центра по кольцу 0
            }
            else if (r >= S.rb[S.L])
            {
                o.ring = -1;
                o.floorId = G.fieldFloorId;
                wall = ArcWall(S.L, S.L - 1, r, th, ct, st);  // половина со стороны поля по внешнему кольцу
            }
            else
            {
                int lo = 0, hi = S.L;
                while (hi - lo > 1) { int m = (lo + hi) >> 1; if (S.rb[m] <= r) lo = m; else hi = m; }
                o.ring = lo;
                o.cell = CellAt(lo, th);
                o.floorId = G.sectors[sec].floorId;
                o.onPath = S.onPath[lo][o.cell];
                // пол комнаты повёрнут вдоль дуги кольца, один поворот на комнату
                float thc = (o.cell + 0.5f) / S.C[lo] * TWO_PI;
                o.floorRot = RoomFiller.TangentRot(thc);
                bool arc = ArcWall(lo, lo, r, th, ct, st) || ArcWall(lo + 1, lo, r, th, ct, st);
                bool radial = !arc && RadialWall(lo, r, th);
                wall = arc || radial;
                if (radial) o.wallRot = RoomFiller.RadialRot(th);
                if (fillRooms)
                {
                    o.floorId = Filler.PatchFloor(sec, lo, o.cell, o.floorId, wx, wy, r, th, ref o.floorRot);
                    if (!wall) Filler.Apply(lo, o.cell, wx, wy, r, th, ref o.floorId, ref o.floorRot, out o.fillId, out o.fillRot);
                }
            }
            o.wallId = wall ? G.sectors[sec].wallId : 0;
        }

        // Записывает квадрат мира с левым нижним углом (x0, y0) в ElementWorld через его API.
        // Заполняются только подложка и поверхность (стены и наполнение комнат); огонь, пар и дым создаёт симуляция.
        // Возвращает число клеток, которые мир отказался принять.
        public int FillRegion(ElementWorld w, int x0, int y0)
        {
            int failed = 0;
            WorldSample s;
            for (int y = 0; y < w.height; y++)
                for (int x = 0; x < w.width; x++)
                {
                    int i = y * w.width + x;
                    for (int l = 0; l < ElementWorld.LAYERS; l++) w.Clear(i, l);
                    Sample(x0 + x, y0 + y, out s);
                    if (s.floorId > 0 && !w.Place(i, s.floorId, s.floorRot)) failed++;
                    if (s.wallId > 0 && !w.Place(i, s.wallId, s.wallRot)) failed++;
                    else if (s.fillId > 0 && !w.Place(i, s.fillId, s.fillRot)) failed++;
                }
            return failed;
        }
    }
}
