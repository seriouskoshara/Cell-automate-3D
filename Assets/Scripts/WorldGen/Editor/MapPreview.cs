using UnityEngine;
using CellGame.Elements;

namespace CellGame.WorldGen.EditorTools
{
    // Рисует сетку заготовки в текстуру тем же обликом материалов, что и в игре (ElementView).
    // Клетки вне маски - тёмная шахматка; клетки с полом «не трогать» - пол предпросмотра (previewFloorId) или серый.
    public static class MapPreview
    {
        public static Texture2D Render(MapGrid g, ElementSet es, int previewFloorId, Texture2D tex)
        {
            g.Ensure();
            int w = g.width, h = g.height;
            if (tex == null || tex.width != w || tex.height != h)
            {
                if (tex != null) Object.DestroyImmediate(tex);
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.hideFlags = HideFlags.HideAndDontSave;
            }
            var pix = new Color32[w * h];
            if (es != null)
            {
                var world = new ElementWorld(w, h, 1);
                world.Bake(es);
                for (int i = 0; i < g.Count; i++)
                {
                    if (g.mask[i] == 0) continue;
                    int f = g.floor[i] > 0 ? g.floor[i] : previewFloorId;
                    if (f > 0) world.Place(i, f, g.floor[i] > 0 ? g.floorRot[i] : 0);
                    if (g.surf[i] > 0) world.Place(i, g.surf[i], g.surfRot[i]);
                }
                var view = new ElementView(world, es);
                view.Render(0, 0, w, h, pix, w, 0, new Color32(20, 20, 20, 255));
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (g.mask[i] == 0)
                    {
                        byte c = (byte)((((x >> 2) + (y >> 2)) & 1) == 0 ? 28 : 38);
                        pix[i] = new Color32(c, c, (byte)(c + 6), 255);
                    }
                    else if (g.floor[i] <= 0 && previewFloorId <= 0 && g.surf[i] <= 0)
                        pix[i] = new Color32(90, 90, 96, 255);
                }
            tex.SetPixels32(pix);
            tex.Apply(false);
            return tex;
        }
    }
}
