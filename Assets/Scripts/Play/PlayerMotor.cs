using System;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.Play
{
    // Тестовые параметры игрока. Скорость и внешний вид не утверждены, подбираются в игре.
    [Serializable]
    public class PlayerSettings
    {
        [Tooltip("Диаметр игрока, клеток (паспорт: 4)")]
        public float diameter = 4f;
        [Tooltip("Скорость, клеток в секунду")]
        public float speed = 40f;
        public Color color = new Color(0.95f, 0.88f, 0.3f);
    }

    // Движение круглого игрока по клеткам мира с проверкой столкновений.
    // Непроходимость берётся из данных материала: твёрдая поверхность, а также
    // поверхность или подложка с выключенным walkable. Имена материалов не используются.
    public class PlayerMotor
    {
        const int L_SUB = ElementWorld.L_SUB, L_SURF = ElementWorld.L_SURF;
        readonly ElementWorld W;
        public Vector2 pos;           // координаты в клетках локации (центр игрока)
        public readonly float radius;

        public PlayerMotor(ElementWorld world, PlayerSettings s)
        {
            W = world;
            radius = Mathf.Max(0.5f, s.diameter * 0.5f - 0.05f);
        }

        public bool BlocksCell(int x, int y)
        {
            if (!W.InBounds(x, y)) return true;
            int i = y * W.width + x;
            var sub = W.Def(W.M[L_SUB][i]);
            if (sub != null && !sub.walkable) return true;
            var s = W.Def(W.M[L_SURF][i]);
            if (s != null && (s.category == MatCategory.Solid || !s.walkable)) return true;
            return false;
        }

        // Пересекает ли круг в точке p хотя бы одну непроходимую клетку.
        public bool Overlaps(Vector2 p)
        {
            int x0 = Mathf.FloorToInt(p.x - radius), x1 = Mathf.FloorToInt(p.x + radius);
            int y0 = Mathf.FloorToInt(p.y - radius), y1 = Mathf.FloorToInt(p.y + radius);
            float r2 = radius * radius;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float nx = Mathf.Clamp(p.x, x, x + 1) - p.x;
                    float ny = Mathf.Clamp(p.y, y, y + 1) - p.y;
                    if (nx * nx + ny * ny >= r2) continue;
                    if (BlocksCell(x, y)) return true;
                }
            return false;
        }

        // Если игрок оказался внутри препятствия (обломок лёг рядом, перестроили локацию),
        // переносим его в ближайшую свободную точку.
        public bool Unstick(int maxRadius)
        {
            if (!Overlaps(pos)) return true;
            for (int r = 1; r <= maxRadius; r++)
                for (int k = 0; k < 8 * r; k++)
                {
                    float a = k / (8f * r) * 6.2831853f;
                    var p = pos + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    if (!Overlaps(p)) { pos = p; return true; }
                }
            return false;
        }

        // Движение со скольжением вдоль стен: оси проверяются раздельно, шагами не больше половины клетки.
        public void Move(Vector2 velocity, float dt)
        {
            Unstick(6);
            Vector2 d = velocity * dt;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)) / 0.5f));
            Vector2 st = new Vector2(d.x / steps, d.y / steps);
            for (int k = 0; k < steps; k++)
            {
                var px = new Vector2(pos.x + st.x, pos.y);
                if (!Overlaps(px)) pos = px;
                var py = new Vector2(pos.x, pos.y + st.y);
                if (!Overlaps(py)) pos = py;
            }
        }
    }
}
