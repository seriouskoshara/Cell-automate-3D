using System.Linq;
using UnityEngine;

namespace CellGame.Elements
{
    // Сетка мира: хранение клеток, запечённые таблицы и базовые операции.
    // Ничего не знает о конкретных материалах, только об ID и свойствах.
    public class ElementWorld
    {
        public const int LAYERS = 5;
        public const int L_SUB = 0, L_SURF = 1, L_LIQ = 2, L_GAS = 3, L_EFF = 4;
        public const int FP = 8;
        public const int MaxAmt = 60000;

        public static readonly int[] DX = { 1, -1, 0, 0 };
        public static readonly int[] DY = { 0, 0, 1, -1 };
        public static readonly int[] DX8 = { 1, -1, 0, 0, 1, 1, -1, -1 };
        public static readonly int[] DY8 = { 0, 0, 1, -1, 1, -1, 1, -1 };

        public readonly int width, height, n;
        public int seed;
        public ElementSet set;

        public ushort[][] M;
        public ushort[][] A;
        public byte[][] Rot;
        public int[][] Birth;

        public int tick;
        public int layoutVersion;

        // Активная область симуляции: правила и течение обходят только её.
        // По умолчанию это весь мир, поведение стенда не меняется.
        // Частицы и взрывы работают по своим спискам и областью не ограничиваются.
        public int actX0, actY0, actX1, actY1;   // x1, y1 не включительно
        public int lostCells;

        public int liquidSpawn = 30 * FP;
        public int gasSpawn = 6 * FP;

        public MaterialDef[] defs = new MaterialDef[1];
        public int N = 1;
        SupportBehavior[] supB;
        float[] supRate;
        int[] supRes;
        bool[] supHas;

        readonly int[] candBuf = new int[8];

        public ElementWorld(int width, int height, int seed)
        {
            this.width = width;
            this.height = height;
            this.seed = seed;
            n = width * height;
            M = new ushort[LAYERS][];
            A = new ushort[LAYERS][];
            Rot = new byte[LAYERS][];
            Birth = new int[LAYERS][];
            for (int l = 0; l < LAYERS; l++)
            {
                M[l] = new ushort[n];
                A[l] = new ushort[n];
                Rot[l] = new byte[n];
                Birth[l] = new int[n];
            }
            ResetActiveRect();
        }

        // Вся карта активна.
        public void ResetActiveRect()
        {
            actX0 = 0; actY0 = 0; actX1 = width; actY1 = height;
        }

        // Активен прямоугольник с левым нижним углом (x0, y0); обрезается по границам мира.
        public void SetActiveRect(int x0, int y0, int w, int h)
        {
            actX0 = Mathf.Clamp(x0, 0, width);
            actY0 = Mathf.Clamp(y0, 0, height);
            actX1 = Mathf.Clamp(x0 + w, actX0, width);
            actY1 = Mathf.Clamp(y0 + h, actY0, height);
        }

        public int ActiveCount { get { return (actX1 - actX0) * (actY1 - actY0); } }

        // k-я клетка активной области в порядке строк. Для всей карты совпадает с k.
        public int ActiveCell(int k)
        {
            int w = actX1 - actX0;
            return (actY0 + k / w) * width + actX0 + k % w;
        }

        public void Bake(ElementSet s)
        {
            set = s;
            N = set.nextId + 1;
            defs = new MaterialDef[N];
            foreach (var m in set.materials)
                if (m.id > 0 && m.id < N) defs[m.id] = m;

            supB = new SupportBehavior[N * N];
            supRate = new float[N * N];
            supRes = new int[N * N];
            supHas = new bool[N * N];
            for (int i = 0; i < supB.Length; i++) { supB[i] = set.defaultSupport; supRate[i] = 1f; supRes[i] = -1; }
            foreach (var e in set.support)
            {
                if (e.baseId < 0 || e.baseId >= N || e.topId < 0 || e.topId >= N) continue;
                int k = e.baseId * N + e.topId;
                supB[k] = e.behavior; supRate[k] = e.rate; supRes[k] = e.resultId; supHas[k] = true;
            }

            for (int l = 0; l < LAYERS; l++)
                for (int i = 0; i < n; i++)
                {
                    if (M[l][i] == 0) continue;
                    var d = Def(M[l][i]);
                    if (d == null || Li(d.layer) != l) { M[l][i] = 0; A[l][i] = 0; Birth[l][i] = 0; Rot[l][i] = 0; }
                }
            layoutVersion++;
        }

        public void ResetWorld()
        {
            for (int l = 0; l < LAYERS; l++)
            {
                System.Array.Clear(M[l], 0, n);
                System.Array.Clear(A[l], 0, n);
                System.Array.Clear(Rot[l], 0, n);
                System.Array.Clear(Birth[l], 0, n);
            }
            tick = 0;
            lostCells = 0;
            var subs = set.materials.Where(m => m.layer == MatLayer.Substrate).ToList();
            if (subs.Count > 0)
            {
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int part = x * 3 / width;
                        M[L_SUB][y * width + x] = (ushort)subs[part % subs.Count].id;
                    }
            }
            layoutVersion++;
        }

        public static int Li(MatLayer l)
        {
            switch (l)
            {
                case MatLayer.Substrate: return L_SUB;
                case MatLayer.Surface: return L_SURF;
                case MatLayer.Liquid: return L_LIQ;
                case MatLayer.Gas: return L_GAS;
                default: return L_EFF;
            }
        }

        public MaterialDef Def(int id) { return (id > 0 && id < N) ? defs[id] : null; }

        public bool IsFlam(int id)
        {
            var d = Def(id);
            return d != null && d.flammable;
        }

        public static bool IsDrain(SupportBehavior b)
        {
            return b == SupportBehavior.Absorbs || b == SupportBehavior.Vanishes || b == SupportBehavior.Sinks;
        }

        public SupportBehavior SupInfo(int i, int lt, int id, out float rate, out int res)
        {
            for (int l = lt - 1; l >= 0; l--)
            {
                int b = M[l][i];
                if (b == 0 || b >= N || id <= 0 || id >= N) continue;
                int k = b * N + id;
                if (supHas[k]) { rate = supRate[k]; res = supRes[k]; return supB[k]; }
            }
            rate = 1f; res = -1;
            return set.defaultSupport;
        }

        public SupportBehavior SupFor(int i, int lt, int id)
        {
            float r; int s;
            return SupInfo(i, lt, id, out r, out s);
        }

        // Препятствие для жидкости и газа.
        public bool Blocked(int j)
        {
            int s = M[L_SURF][j];
            if (s == 0) return false;
            var d = Def(s);
            return d != null && d.blocksLiquid;
        }

        // Препятствие для летящих частиц: твёрдая материя поверхности.
        public bool IsObstacle(int j)
        {
            int s = M[L_SURF][j];
            if (s == 0) return false;
            var d = Def(s);
            return d != null && d.category == MatCategory.Solid;
        }

        public bool InBounds(int x, int y) { return x >= 0 && y >= 0 && x < width && y < height; }

        public float R(int i, int salt)
        {
            uint h = (uint)i * 374761393u + (uint)tick * 668265263u + (uint)(seed + salt * 7919) * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        public static float Hash01(int x, int y, int s)
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)s * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        public void Clear(int i, int l)
        {
            M[l][i] = 0; A[l][i] = 0; Rot[l][i] = 0; Birth[l][i] = 0;
            if (l <= L_SURF) layoutVersion++;
        }

        // Раздаёт жидкость или газ клетки соседям. Возвращает false, если некуда.
        public bool Displace(int i, int l, int except)
        {
            ushort yId = M[l][i];
            if (yId == 0) return true;
            int amount = A[l][i];
            int birth = Birth[l][i];
            int x0 = i % width, y0 = i / width;
            int c = 0;
            for (int k = 0; k < 8; k++)
            {
                int nx = x0 + DX8[k], ny = y0 + DY8[k];
                if (!InBounds(nx, ny)) continue;
                int j = ny * width + nx;
                if (j == except) continue;
                if (Blocked(j)) continue;
                ushort mj = M[l][j];
                if (mj != 0 && mj != yId) continue;
                if (SupFor(j, l, yId) == SupportBehavior.Forbidden) continue;
                candBuf[c++] = j;
            }
            if (c == 0) return false;

            int share = amount / c;
            int rem = amount - share * c;
            for (int q = 0; q < c; q++)
            {
                int j = candBuf[q];
                int add = share + (q == 0 ? rem : 0);
                if (M[l][j] == 0)
                {
                    M[l][j] = yId;
                    A[l][j] = (ushort)Mathf.Min(MaxAmt, add);
                    Birth[l][j] = birth;
                    Rot[l][j] = 0;
                }
                else A[l][j] = (ushort)Mathf.Min(MaxAmt, A[l][j] + add);
            }
            M[l][i] = 0; A[l][i] = 0; Birth[l][i] = 0; Rot[l][i] = 0;
            return true;
        }

        // Твёрдая поверхность вытесняет жидкость и газ в соседние клетки, а не стирает их.
        void SolidifyCell(int i)
        {
            for (int l = L_LIQ; l <= L_GAS; l++)
            {
                if (M[l][i] == 0) continue;
                if (!Displace(i, l, -1)) { Clear(i, l); lostCells++; }
            }
        }

        public bool Place(int i, int id) { return Place(i, id, 0); }

        // rot: поворот узора клетки шагами по 90 градусов (0..3). Влияет только на облик.
        public bool Place(int i, int id, int rot)
        {
            byte r = (byte)(rot & 3);
            var d = Def(id);
            if (d == null) return false;
            int l = Li(d.layer);
            if (l == L_SUB)
            {
                M[L_SUB][i] = (ushort)id; Rot[L_SUB][i] = r; layoutVersion++;
                return true;
            }
            int amount = l == L_LIQ ? Mathf.Min(MaxAmt, liquidSpawn) : (l == L_GAS ? Mathf.Min(MaxAmt, gasSpawn) : 0);
            if ((l == L_LIQ || l == L_GAS) && M[l][i] == id)
            {
                A[l][i] = (ushort)Mathf.Min(MaxAmt, A[l][i] + amount);
                return true;
            }
            if (SupFor(i, l, id) == SupportBehavior.Forbidden) return false;
            if (M[l][i] != 0)
            {
                if (l == L_LIQ) { if (!Displace(i, L_LIQ, -1)) return false; }
                else return false;
            }
            return PlaceRaw(i, l, id, amount, tick, r);
        }

        // Ставит материю в пустую клетку слоя с заданным состоянием.
        public bool PlaceRaw(int i, int l, int id, int amount, int birth, byte rot)
        {
            var d = Def(id);
            if (d == null || Li(d.layer) != l) return false;
            if (M[l][i] != 0) return false;
            if (l != L_SUB && SupFor(i, l, id) == SupportBehavior.Forbidden) return false;
            M[l][i] = (ushort)id;
            A[l][i] = (ushort)Mathf.Clamp(amount, 0, MaxAmt);
            Birth[l][i] = birth;
            Rot[l][i] = rot;
            if (l <= L_SURF)
            {
                layoutVersion++;
                if (l == L_SURF && d.blocksLiquid) SolidifyCell(i);
            }
            return true;
        }

        public void ReplaceCell(int i, int l, int newId)
        {
            int keep = A[l][i];
            Clear(i, l);
            if (Place(i, newId))
            {
                var nd = Def(newId);
                if (nd != null && Li(nd.layer) == l && l >= L_LIQ && keep > 0)
                    A[l][i] = (ushort)Mathf.Min(MaxAmt, keep);
            }
        }

        public void Spawn(int i, int id)
        {
            if (Place(i, id)) return;
            int x = i % width, y = i / width;
            for (int k = 0; k < 4; k++)
            {
                int nx = x + DX[k], ny = y + DY[k];
                if (!InBounds(nx, ny)) continue;
                if (Place(ny * width + nx, id)) return;
            }
        }
    }
}
