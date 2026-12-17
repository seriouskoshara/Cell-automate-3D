using System;
using System.Collections.Generic;
using UnityEngine;

namespace CellGame.Elements
{
    // Тип слоя паттерна. Слой выдаёт для клетки "модуль" (кирпич, доска, камень, пятно) и признак метки (шов, раствор, вкрапление).
    public enum LookPattern
    {
        Noise = 0,     // тон на блок size x size (size 1 = на клетку)
        Smooth = 1,    // плавный шум с масштабом size; метка там, где шум ниже density (пятна)
        Cells = 2,     // ячейки (булыжник, плитняк, камень): size - размер ячейки, seam - ширина шва
        Bricks = 3,    // кладка: size - длина, sizeB - высота ряда, rowOffset - сдвиг нечётных рядов
        Planks = 4,    // доски: sizeB - ширина доски, size - длина, стыки со случайным сдвигом по ряду
        Tiles = 5,     // плитка: size x sizeB, швы
        Stripes = 6,   // полосы шагом size, rowOffset - наклон (0 прямые, 1 диагональ)
        Speckle = 7,   // вкрапления: density - доля, size > 1 - вкрапления группами
        Grain = 8,     // волокно: короткие штрихи вдоль ряда длиной size, density - доля
        Rivets = 9     // заклёпки по углам листов size x sizeB
    }

    // Направление, откуда падает свет. Одно на весь мир.
    public enum LightDir { TopLeft = 0, Top = 1, TopRight = 2, Right = 3, BottomRight = 4, Bottom = 5, BottomLeft = 6, Left = 7 }

    [Serializable]
    public class LookLayer
    {
        public bool enabled = true;
        public LookPattern pattern = LookPattern.Noise;
        [Tooltip("Размер модуля вдоль (длина кирпича, доски, размер ячейки, масштаб шума)")]
        public int size = 8;
        [Tooltip("Размер модуля поперёк (высота ряда кирпича, ширина доски, высота плитки)")]
        public int sizeB = 4;
        [Range(0f, 1f)] public float rowOffset = 0.5f;
        [Range(0f, 1f)] public float density = 0.3f;
        [Tooltip("Ширина шва, клеток")]
        public int seam = 1;
        [Tooltip("Разброс тона модуля: +-шагов палитры")]
        public int toneRange = 1;
        [Tooltip("Сдвиг тона на метке (шов, раствор, вкрапление)")]
        public int markShift = -1;
        [Tooltip("Номер цвета палитры на метке вместо сдвига (-1 = сдвиг)")]
        public int markIndex = -1;
        [Tooltip("Фаска модуля: край со стороны света светлее, с другой стороны темнее, шагов палитры")]
        public int edgeShift = 0;

        public LookLayer Clone() { return (LookLayer)MemberwiseClone(); }
    }

    // Облик материала: палитра и стек слоёв паттерна. Паттерн выдаёт номер цвета палитры, а не произвольный цвет.
    [Serializable]
    public class MaterialLook
    {
        [Tooltip("Цвета от тёмного к светлому; на метках может использоваться любой номер")]
        public List<Color> palette = new List<Color>();
        [Tooltip("Номер цвета палитры, от которого считаются сдвиги")]
        public int baseIndex = 1;
        public List<LookLayer> layers = new List<LookLayer>();
        [Range(0f, 0.2f)] public float grain = 0.03f;

        [Header("Объём (только твёрдая поверхность)")]
        public bool volume = true;
        public bool outline = true;
        [Range(0, 4)] public int shadowLength = 2;

        [Header("Повреждение")]
        [Range(0f, 1f)] public float cracks = 0.6f;

        [Header("Анимация (жидкость, газ, эффект)")]
        public int animSpeed = 0;

        public bool IsSet { get { return palette != null && palette.Count > 0; } }

        public MaterialLook Clone()
        {
            var c = (MaterialLook)MemberwiseClone();
            c.palette = new List<Color>(palette);
            c.layers = new List<LookLayer>();
            foreach (var l in layers) c.layers.Add(l.Clone());
            return c;
        }
    }

    // Общие настройки облика мира: свет, тени, кромки.
    [Serializable]
    public class LookSettings
    {
        public LightDir light = LightDir.TopLeft;
        [Range(0f, 0.8f)] public float shadowStrength = 0.38f;
        [Range(0f, 0.6f)] public float edgeLight = 0.22f;
        [Range(0f, 0.8f)] public float edgeDark = 0.3f;
        [Range(0f, 1f)] public float outlineDark = 0.55f;

        public void LightVector(out int lx, out int ly)
        {
            switch (light)
            {
                case LightDir.Top: lx = 0; ly = 1; break;
                case LightDir.TopRight: lx = 1; ly = 1; break;
                case LightDir.Right: lx = 1; ly = 0; break;
                case LightDir.BottomRight: lx = 1; ly = -1; break;
                case LightDir.Bottom: lx = 0; ly = -1; break;
                case LightDir.BottomLeft: lx = -1; ly = -1; break;
                case LightDir.Left: lx = -1; ly = 0; break;
                default: lx = -1; ly = 1; break;
            }
        }
    }

    // Цвет клетки как чистая функция (материал, координаты, состояние, соседи). Ядро симуляции про цвета не знает.
    public static class ElementLook
    {
        // Биты контекста клетки (считает ElementView по соседям)
        public const int CTX_LIT = 1;        // твёрдое: сосед со стороны света свободен
        public const int CTX_DARK = 2;       // твёрдое: сосед с теневой стороны свободен
        public const int CTX_EDGE = 4;       // твёрдое: есть свободный сосед по 4 направлениям
        public const int CTX_SHADOW_SHIFT = 3; // 2 бита: сила тени на нетвёрдой клетке 0..3

        struct Mod { public int id; public bool mark; public float f; }

        // Облик материала; для материалов без нового облика собирается из старых полей.
        public static MaterialLook Resolve(MaterialDef d)
        {
            if (d.look != null && d.look.IsSet) return d.look;
            if (d.legacyLook == null) d.legacyLook = FromLegacy(d);
            return d.legacyLook;
        }

        public static MaterialLook FromLegacy(MaterialDef d)
        {
            var L = new MaterialLook();
            Color a = d.colorA, b = d.colorB;
            L.palette.Add(Mul(b, 0.62f));
            L.palette.Add(Mul(b, 0.85f));
            L.palette.Add(Color.Lerp(a, b, 0.5f));
            L.palette.Add(a);
            L.palette.Add(Mul(a, 1.15f));
            L.baseIndex = 2;
            int ps = Mathf.Max(1, d.patternSize);
            int tone = Mathf.Clamp(Mathf.RoundToInt(d.noiseStrength * 6f), 0, 2);
            switch (d.pattern)
            {
                case PatternType.Noise:
                    L.layers.Add(new LookLayer { pattern = LookPattern.Noise, size = 1, toneRange = Mathf.Max(1, tone), markShift = 0 });
                    break;
                case PatternType.Bricks:
                    L.layers.Add(new LookLayer { pattern = LookPattern.Bricks, size = ps * 2, sizeB = ps, rowOffset = 0.5f, toneRange = 1, markShift = -2, edgeShift = 1 });
                    break;
                case PatternType.Planks:
                    L.layers.Add(new LookLayer { pattern = LookPattern.Planks, size = ps * 6, sizeB = ps, rowOffset = 1f, toneRange = 1, markShift = -2, edgeShift = 1 });
                    break;
            }
            L.grain = Mathf.Clamp(d.noiseStrength * 0.25f, 0f, 0.2f);
            L.volume = d.layer == MatLayer.Surface && d.category == MatCategory.Solid;
            L.outline = L.volume;
            L.shadowLength = L.volume ? 2 : 0;
            return L;
        }

        public static Color Mul(Color c, float k) { return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f); }

        public static Color Hex(string h)
        {
            int v = Convert.ToInt32(h, 16);
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
        }

        public static float Luma(Color c) { return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b; }

        // Средний цвет материала (обзорные карты, списки)
        public static Color BaseColor(MaterialDef d)
        {
            var L = Resolve(d);
            return L.palette[Mathf.Clamp(L.baseIndex, 0, L.palette.Count - 1)];
        }

        // ---------- шум ----------
        static float Smooth01(float t) { return t * t * (3f - 2f * t); }

        public static float ValueNoise(float x, float y, int s)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = Smooth01(x - xi), fy = Smooth01(y - yi);
            float a = ElementWorld.Hash01(xi, yi, s), b = ElementWorld.Hash01(xi + 1, yi, s);
            float c = ElementWorld.Hash01(xi, yi + 1, s), d = ElementWorld.Hash01(xi + 1, yi + 1, s);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static int Div(int a, int b) { return a >= 0 ? a / b : (a - b + 1) / b; }
        static int Mod0(int a, int b) { int m = a % b; return m < 0 ? m + b : m; }

        static void ToUV(int x, int y, int rot, out int u, out int v)
        {
            switch (rot & 3)
            {
                case 1: u = y; v = -x; break;
                case 2: u = -x; v = -y; break;
                case 3: u = -y; v = x; break;
                default: u = x; v = y; break;
            }
        }

        static int Key(int a, int b) { return (a * 73856093) ^ (b * 19349663); }

        static Mod Eval(LookLayer L, int u, int v, int salt)
        {
            Mod m = new Mod();
            int size = Mathf.Max(1, L.size), sizeB = Mathf.Max(1, L.sizeB), seam = Mathf.Max(0, L.seam);
            switch (L.pattern)
            {
                case LookPattern.Noise:
                    {
                        int bu = Div(u, size), bv = Div(v, size);
                        m.id = Key(bu, bv); m.f = ElementWorld.Hash01(bu, bv, salt);
                        break;
                    }
                case LookPattern.Smooth:
                    {
                        m.f = ValueNoise(u / (float)size, v / (float)size, salt);
                        int bands = Mathf.Max(1, L.toneRange * 2 + 1);
                        m.id = Mathf.Min(bands - 1, (int)(m.f * bands));
                        m.mark = L.density > 0f && m.f < L.density * 0.6f;
                        if (m.mark) m.id = -1;
                        break;
                    }
                case LookPattern.Cells:
                    {
                        int cu = Div(u, size), cv = Div(v, size);
                        float best = 1e9f, second = 1e9f; int bi = 0, bj = 0;
                        for (int j = -1; j <= 1; j++)
                            for (int i = -1; i <= 1; i++)
                            {
                                int gx = cu + i, gy = cv + j;
                                float px = (gx + 0.15f + 0.7f * ElementWorld.Hash01(gx, gy, salt)) * size;
                                float py = (gy + 0.15f + 0.7f * ElementWorld.Hash01(gx, gy, salt + 1)) * size;
                                float dx = u + 0.5f - px, dy = v + 0.5f - py;
                                float d = dx * dx + dy * dy;
                                if (d < best) { second = best; best = d; bi = gx; bj = gy; }
                                else if (d < second) second = d;
                            }
                        m.id = Key(bi, bj);
                        m.f = ElementWorld.Hash01(bi, bj, salt + 2);
                        m.mark = seam > 0 && (Mathf.Sqrt(second) - Mathf.Sqrt(best)) < seam;
                        break;
                    }
                case LookPattern.Bricks:
                    {
                        int row = Div(v, sizeB);
                        int off = (row & 1) * Mathf.RoundToInt(size * L.rowOffset);
                        int uu = u + off;
                        int col = Div(uu, size);
                        m.id = Key(col, row); m.f = ElementWorld.Hash01(col, row, salt);
                        m.mark = Mod0(v, sizeB) < seam || Mod0(uu, size) < seam;
                        break;
                    }
                case LookPattern.Planks:
                    {
                        int row = Div(v, sizeB);
                        int off = Mathf.FloorToInt(ElementWorld.Hash01(row, 7, salt) * size * L.rowOffset);
                        int uu = u + off;
                        int col = Div(uu, size);
                        m.id = Key(col, row); m.f = ElementWorld.Hash01(col, row, salt + 3);
                        m.mark = Mod0(v, sizeB) < seam || Mod0(uu, size) < seam;
                        break;
                    }
                case LookPattern.Tiles:
                    {
                        int row = Div(v, sizeB), col = Div(u, size);
                        m.id = Key(col, row); m.f = ElementWorld.Hash01(col, row, salt);
                        m.mark = Mod0(v, sizeB) < seam || Mod0(u, size) < seam;
                        break;
                    }
                case LookPattern.Stripes:
                    {
                        int w = v + Mathf.FloorToInt(u * L.rowOffset);
                        m.id = Div(w, size); m.f = ElementWorld.Hash01(m.id, 0, salt);
                        m.mark = Mod0(w, size) < Mathf.Max(1, seam);
                        break;
                    }
                case LookPattern.Speckle:
                    {
                        float h = ElementWorld.Hash01(u, v, salt);
                        if (size <= 1) m.mark = h < L.density;
                        else
                        {
                            int bu = Div(u, size), bv = Div(v, size);
                            m.mark = ElementWorld.Hash01(bu, bv, salt + 1) < L.density && h < 0.6f;
                        }
                        m.id = m.mark ? 1 : 0; m.f = h;
                        break;
                    }
                case LookPattern.Grain:
                    {
                        int seg = Div(u + Mathf.FloorToInt(ElementWorld.Hash01(v, 3, salt) * size), size);
                        m.mark = ElementWorld.Hash01(seg, v, salt + 1) < L.density;
                        m.id = m.mark ? 1 : 0; m.f = 0.5f;
                        break;
                    }
                case LookPattern.Rivets:
                    {
                        int a = Mod0(u, size), b = Mod0(v, sizeB);
                        int inset = Mathf.Max(1, seam + 1);
                        bool cu = a == inset || a == size - 1 - inset;
                        bool cv = b == inset || b == sizeB - 1 - inset;
                        m.mark = cu && cv;
                        m.id = m.mark ? 1 : 0; m.f = 0.5f;
                        break;
                    }
            }
            return m;
        }

        // Номер цвета палитры для клетки с учётом всех слоёв.
        static int PaletteIndex(MaterialDef d, MaterialLook L, int x, int y, int rot, int lx, int ly)
        {
            int idx = L.baseIndex;
            int setIdx = -1;
            for (int k = 0; k < L.layers.Count; k++)
            {
                var ly0 = L.layers[k];
                if (!ly0.enabled) continue;
                int salt = d.id * 131 + k * 17 + 5;
                int u, v;
                ToUV(x, y, rot, out u, out v);
                var m = Eval(ly0, u, v, salt);
                if (m.mark)
                {
                    if (ly0.markIndex >= 0) setIdx = ly0.markIndex;
                    else idx += ly0.markShift;
                }
                else
                {
                    if (ly0.toneRange > 0)
                    {
                        int bands = ly0.toneRange * 2 + 1;
                        idx += Mathf.Min(bands - 1, (int)(m.f * bands)) - ly0.toneRange;
                    }
                    if (ly0.edgeShift != 0)
                    {
                        int nu, nv;
                        ToUV(x + lx, y + ly, rot, out nu, out nv);
                        var nl = Eval(ly0, nu, nv, salt);
                        if (nl.mark || nl.id != m.id) idx += ly0.edgeShift;
                        else
                        {
                            ToUV(x - lx, y - ly, rot, out nu, out nv);
                            var nd = Eval(ly0, nu, nv, salt);
                            if (nd.mark || nd.id != m.id) idx -= ly0.edgeShift;
                        }
                    }
                }
            }
            if (setIdx >= 0) idx = setIdx;
            return idx;
        }

        // Цвет клетки материала.
        // amount: урон для поверхности, количество для жидкости и газа; ctx: биты соседей от ElementView.
        public static Color CellColor(MaterialDef d, LookSettings ls, int x, int y, int rot, int amount, int ctx, int tick)
        {
            var L = Resolve(d);
            int lx, ly;
            ls.LightVector(out lx, out ly);
            int ax = x, ay = y;
            if (L.animSpeed != 0) { ax += (tick * L.animSpeed) >> 3; ay += (tick * L.animSpeed) >> 4; }
            int idx = PaletteIndex(d, L, ax, ay, rot, lx, ly);

            bool solidSurf = d.layer == MatLayer.Surface && d.category == MatCategory.Solid;
            if (d.layer == MatLayer.Surface && d.hp > 0 && amount > 0)
            {
                float fr = Mathf.Clamp01(amount / (float)d.hp);
                float n = ValueNoise(x / 3f, y / 3f, d.id * 7 + 11);
                if (Mathf.Abs(n - 0.5f) < fr * 0.2f * L.cracks + 0.001f * fr) idx -= 2;
                if (fr > 0.6f) idx -= 1;
            }
            else if (d.layer == MatLayer.Liquid)
            {
                float fr = amount / (float)(Mathf.Max(2, d.fluidCapacity) * ElementWorld.FP);
                if (fr > 1.3f) idx -= 1; else if (fr < 0.45f) idx += 1;
            }
            if (d.category == MatCategory.Effect && L.animSpeed == 0)
                idx += Mathf.FloorToInt(ElementWorld.Hash01(x + tick * 7, y, d.id) * 3f) - 1;

            int pc = L.palette.Count;
            Color c = L.palette[Mathf.Clamp(idx, 0, pc - 1)];
            if (L.grain > 0f) c = Mul(c, 1f + (ElementWorld.Hash01(x, y, d.id + 977) - 0.5f) * 2f * L.grain);

            if (solidSurf && L.volume)
            {
                if ((ctx & CTX_LIT) != 0) c = Color.Lerp(c, Color.white, ls.edgeLight);
                else if ((ctx & CTX_EDGE) != 0 && L.outline) c = Mul(c, 1f - ls.outlineDark);
                else if ((ctx & CTX_DARK) != 0) c = Mul(c, 1f - ls.edgeDark);
            }
            c.a = 1f;
            return c;
        }

        // Затемнение тенью: уровень 0..3 из бит контекста.
        public static Color ApplyShadow(Color c, LookSettings ls, int ctx)
        {
            int s = (ctx >> CTX_SHADOW_SHIFT) & 3;
            if (s == 0) return c;
            return Mul(c, 1f - ls.shadowStrength * (0.45f + 0.55f * s / 3f));
        }
    }
}
