using System.Collections.Generic;
using UnityEngine;

namespace CellGame.Elements
{
    // Отрисовка участка мира в массив пикселей: облик материалов, кромки и контур твёрдого, тени на пол,
    // поверх жидкость, газ и эффекты. Используется и стендом ElementLab, и игровой локацией.
    // Цвет подложки и поверхности кэшируется по клетке вместе с контекстом соседей и пересчитывается при изменении.
    public class ElementView
    {
        const int L_SUB = ElementWorld.L_SUB, L_SURF = ElementWorld.L_SURF, L_LIQ = ElementWorld.L_LIQ;
        const int L_GAS = ElementWorld.L_GAS, L_EFF = ElementWorld.L_EFF;
        const byte SOLID = 128;

        readonly ElementWorld W;
        readonly ElementSet set;
        readonly long[] key;
        readonly Color32[] col;
        readonly byte[] info;   // бит 7: твёрдая поверхность; биты 0..2: длина тени
        public LookSettings Look { get { return set.look ?? (set.look = new LookSettings()); } }
        public int CacheMisses { get; private set; }
        // Сдвиг координат узора: мировые координаты клетки (0, 0). Узор привязан к миру, а не к участку,
        // поэтому соседние участки и перестроенная локация стыкуются без швов.
        public int originX, originY;

        public ElementView(ElementWorld world, ElementSet set)
        {
            W = world;
            this.set = set;
            key = new long[W.n];
            col = new Color32[W.n];
            info = new byte[W.n];
            Invalidate();
        }

        // После правок ElementSet (облик, палитры, свет).
        public void Invalidate()
        {
            for (int i = 0; i < key.Length; i++) key[i] = -1;
            if (set != null) foreach (var m in set.materials) m.legacyLook = null;
        }

        byte InfoOf(int i)
        {
            var d = W.Def(W.M[L_SURF][i]);
            if (d == null || d.category != MatCategory.Solid) return 0;
            var L = ElementLook.Resolve(d);
            return (byte)(SOLID | Mathf.Clamp(L.shadowLength, 0, 4));
        }

        bool Solid(int x, int y)
        {
            if (x < 0 || y < 0 || x >= W.width || y >= W.height) return true;
            return (info[y * W.width + x] & SOLID) != 0;
        }

        int Context(int x, int y, int i, int lx, int ly)
        {
            if ((info[i] & SOLID) != 0)
            {
                int c = 0;
                bool litFree = (lx != 0 && !Solid(x + lx, y)) || (ly != 0 && !Solid(x, y + ly)) || (lx != 0 && ly != 0 && !Solid(x + lx, y + ly));
                bool darkFree = (lx != 0 && !Solid(x - lx, y)) || (ly != 0 && !Solid(x, y - ly)) || (lx != 0 && ly != 0 && !Solid(x - lx, y - ly));
                bool edge = !Solid(x + 1, y) || !Solid(x - 1, y) || !Solid(x, y + 1) || !Solid(x, y - 1);
                if (litFree) c |= ElementLook.CTX_LIT;
                if (darkFree) c |= ElementLook.CTX_DARK;
                if (edge) c |= ElementLook.CTX_EDGE;
                return c;
            }
            // тень: ищем твёрдое в сторону света
            for (int k = 1; k <= 4; k++)
            {
                int sx = x + lx * k, sy = y + ly * k;
                if (sx < 0 || sy < 0 || sx >= W.width || sy >= W.height) break;
                int b = info[sy * W.width + sx];
                if ((b & SOLID) != 0)
                {
                    int len = b & 7;
                    if (len >= k)
                    {
                        int s = Mathf.Clamp(len - k + 1, 1, 3);
                        return s << ElementLook.CTX_SHADOW_SHIFT;
                    }
                    break;
                }
            }
            return 0;
        }

        Color32 StaticColor(int x, int y, int i, int ctx)
        {
            int sub = W.M[L_SUB][i], surf = W.M[L_SURF][i];
            int dmg = Mathf.Min(1023, (int)W.A[L_SURF][i]);
            long k = ((long)sub << 40) | ((long)W.Rot[L_SUB][i] << 38) | ((long)surf << 24) | ((long)W.Rot[L_SURF][i] << 22)
                     | ((long)dmg << 12) | (long)ctx;
            if (key[i] == k) return col[i];
            CacheMisses++;
            var ls = Look;
            Color c = new Color(0.05f, 0.05f, 0.05f, 1f);
            var ds = W.Def(sub);
            int wx = x + originX, wy = y + originY;
            if (ds != null) c = ElementLook.CellColor(ds, ls, wx, wy, W.Rot[L_SUB][i], 0, 0, 0);
            var df = W.Def(surf);
            if (df != null) c = ElementLook.CellColor(df, ls, wx, wy, W.Rot[L_SURF][i], W.A[L_SURF][i], ctx, 0);
            c = ElementLook.ApplyShadow(c, ls, ctx);
            key[i] = k;
            col[i] = c;
            return col[i];
        }

        // Рисует прямоугольник мира (x0, y0, w, h) в pix (ширина строки stride, начало в pixOffset).
        // Клетки вне мира закрашиваются outside.
        public void Render(int x0, int y0, int w, int h, Color32[] pix, int stride, int pixOffset, Color32 outside)
        {
            var ls = Look;
            int lx, ly;
            ls.LightVector(out lx, out ly);

            // свойства соседей для кромок и теней: участок с запасом 5 клеток
            int ix0 = Mathf.Max(0, x0 - 5), iy0 = Mathf.Max(0, y0 - 5);
            int ix1 = Mathf.Min(W.width, x0 + w + 5), iy1 = Mathf.Min(W.height, y0 + h + 5);
            for (int y = iy0; y < iy1; y++)
                for (int x = ix0, i = y * W.width + ix0; x < ix1; x++, i++) info[i] = InfoOf(i);

            float gasRef = Mathf.Max(ElementWorld.FP, W.gasSpawn);
            for (int ty = 0; ty < h; ty++)
            {
                int y = y0 + ty;
                int row = pixOffset + ty * stride;
                for (int tx = 0; tx < w; tx++)
                {
                    int x = x0 + tx;
                    if (x < 0 || y < 0 || x >= W.width || y >= W.height) { pix[row + tx] = outside; continue; }
                    int i = y * W.width + x;
                    int ctx = Context(x, y, i, lx, ly);
                    Color32 sc = StaticColor(x, y, i, ctx);
                    int liq = W.M[L_LIQ][i], gas = W.M[L_GAS][i], eff = W.M[L_EFF][i];
                    if (liq == 0 && gas == 0 && eff == 0) { pix[row + tx] = sc; continue; }

                    Color c = sc;
                    int wx = x + originX, wy = y + originY;
                    var dl = W.Def(liq);
                    if (dl != null) c = Color.Lerp(c, ElementLook.CellColor(dl, ls, wx, wy, 0, W.A[L_LIQ][i], 0, W.tick), 0.85f);
                    var dg = W.Def(gas);
                    if (dg != null)
                    {
                        float alpha = Mathf.Clamp01(0.12f + 0.55f * W.A[L_GAS][i] / gasRef);
                        c = Color.Lerp(c, ElementLook.CellColor(dg, ls, wx, wy, 0, W.A[L_GAS][i], 0, W.tick), alpha);
                    }
                    var de = W.Def(eff);
                    if (de != null) c = Color.Lerp(c, ElementLook.CellColor(de, ls, wx, wy, 0, 0, 0, W.tick), 0.9f);
                    c.a = 1f;
                    pix[row + tx] = c;
                }
            }
        }

        // Частицы поверх участка (x0, y0, w, h).
        public void RenderParticles(ElementParticles parts, int x0, int y0, int w, int h, Color32[] pix, int stride, int pixOffset)
        {
            var ls = Look;
            var pl = parts.Items;
            for (int k = 0; k < pl.Count; k++)
            {
                var p = pl[k];
                int x = p.x >> 8, y = p.y >> 8;
                int tx = x - x0, ty = y - y0;
                if (tx < 0 || ty < 0 || tx >= w || ty >= h) continue;
                var d = W.Def(p.mat);
                if (d == null) continue;
                Color c = ElementLook.CellColor(d, ls, x + originX, y + originY, 0, 0, ElementLook.CTX_LIT, W.tick);
                c = Color.Lerp(c, Color.white, 0.12f);
                c.a = 1f;
                pix[pixOffset + ty * stride + tx] = c;
            }
        }
    }
}
