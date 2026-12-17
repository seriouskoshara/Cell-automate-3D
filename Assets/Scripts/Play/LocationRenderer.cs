using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.Play
{
    // Рисует только окно вокруг камеры: 1 клетка = 1 пиксель = 1 единица мира Unity.
    // Клетки мира рисует общий ElementView (облик материалов, кромки, тени), поверх игрок, пули и прицел.
    public class LocationRenderer
    {
        readonly ElementWorld W;
        readonly ElementView view;
        public ElementView View { get { return view; } }
        public readonly int texW, texH;
        readonly Color32[] pix;
        readonly Texture2D tex;
        readonly Sprite spr;
        readonly SpriteRenderer sr;
        readonly GameObject go;
        static readonly Color32 Outside = new Color32(10, 10, 12, 255);

        public LocationRenderer(ElementWorld world, ElementSet set, int viewW, int viewH, Transform parent)
        {
            W = world;
            view = new ElementView(world, set);
            texW = viewW + 4; texH = viewH + 4;
            pix = new Color32[texW * texH];
            tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.hideFlags = HideFlags.DontSave;
            spr = Sprite.Create(tex, new Rect(0, 0, texW, texH), new Vector2(0f, 0f), 1f, 0, SpriteMeshType.FullRect);
            spr.hideFlags = HideFlags.DontSave;
            go = new GameObject("LocationView");
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, false);
            sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = spr;
        }

        public void Dispose()
        {
            if (go != null) Object.Destroy(go);
            if (spr != null) Object.Destroy(spr);
            if (tex != null) Object.Destroy(tex);
        }

        void Put(int x0, int y0, int x, int y, Color32 c)
        {
            int tx = x - x0, ty = y - y0;
            if (tx < 0 || ty < 0 || tx >= texW || ty >= texH) return;
            pix[ty * texW + tx] = c;
        }

        // (x0, y0): левый нижний угол окна в клетках локации.
        public void Draw(int x0, int y0, ElementParticles parts, List<Bullet> bullets, GunSettings gun,
                         Vector2 player, float radius, Color playerCol, Vector2 aimDir, Vector2 mouse, bool showActive,
                         int ax0, int ay0, int ax1, int ay1)
        {
            view.Render(x0, y0, texW, texH, pix, texW, 0, Outside);
            view.RenderParticles(parts, x0, y0, texW, texH, pix, texW, 0);

            // пули с коротким следом
            Color32 bc = gun.color;
            Color32 bt = Color.Lerp(gun.color, Color.black, 0.45f);
            for (int k = 0; k < bullets.Count; k++)
            {
                var b = bullets[k];
                for (int t = 3; t >= 0; t--)
                {
                    int x = Mathf.FloorToInt(b.x - b.dx * t), y = Mathf.FloorToInt(b.y - b.dy * t);
                    Put(x0, y0, x, y, t == 0 ? bc : bt);
                }
            }

            // граница активной области симуляции (отладка)
            if (showActive)
            {
                Color32 ac = new Color32(90, 200, 255, 255);
                for (int x = ax0; x < ax1; x += 2) { Put(x0, y0, x, ay0, ac); Put(x0, y0, x, ay1 - 1, ac); }
                for (int y = ay0; y < ay1; y += 2) { Put(x0, y0, ax0, y, ac); Put(x0, y0, ax1 - 1, y, ac); }
            }

            // игрок: временная заглушка-круг (рисуется руками позже) и метка прицела
            Color32 pc = playerCol;
            Color32 edge = Color.Lerp(playerCol, Color.black, 0.6f);
            int r = Mathf.CeilToInt(radius) + 1;
            int pcx = Mathf.FloorToInt(player.x), pcy = Mathf.FloorToInt(player.y);
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    float fx = pcx + dx + 0.5f - player.x, fy = pcy + dy + 0.5f - player.y;
                    float dd = Mathf.Sqrt(fx * fx + fy * fy);
                    if (dd <= radius + 0.25f) Put(x0, y0, pcx + dx, pcy + dy, dd > radius - 0.75f ? edge : pc);
                }
            if (aimDir.sqrMagnitude > 0.0001f)
            {
                for (int t = 4; t <= 6; t++)
                    Put(x0, y0, Mathf.FloorToInt(player.x + aimDir.x * t), Mathf.FloorToInt(player.y + aimDir.y * t), pc);
            }

            // перекрестие под курсором
            Color32 cc = new Color32(255, 255, 255, 255);
            int mx = Mathf.FloorToInt(mouse.x), my = Mathf.FloorToInt(mouse.y);
            for (int t = 2; t <= 4; t++)
            {
                Put(x0, y0, mx + t, my, cc); Put(x0, y0, mx - t, my, cc);
                Put(x0, y0, mx, my + t, cc); Put(x0, y0, mx, my - t, cc);
            }

            tex.SetPixels32(pix);
            tex.Apply(false);
            go.transform.localPosition = new Vector3(x0, y0, 0f);
        }
    }
}
