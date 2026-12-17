using System;
using System.Collections.Generic;
using UnityEngine;
using CellGame.Elements;

namespace CellGame.Play
{
    // Тестовое оружие. Система оружия проектируется отдельно (паспорт, раздел 11), это только заглушка
    // для проверки пробития материалов.
    [Serializable]
    public class GunSettings
    {
        [Tooltip("Выстрелов в секунду")]
        public float fireRate = 8f;
        [Tooltip("Скорость пули, клеток в секунду")]
        public float speed = 360f;
        [Tooltip("Энергия пули. Пробитие клетки стоит (оставшиеся HP x pierceCost материала)")]
        public float energy = 6f;
        [Tooltip("Дальность, клеток")]
        public float range = 420f;
        [Tooltip("Разброс, радиан")]
        public float spread = 0.03f;
        public Color color = new Color(1f, 0.95f, 0.6f);
    }

    public struct Bullet
    {
        public float x, y, dx, dy;   // позиция в клетках локации и единичное направление
        public float energy, dist;
        public int cell;             // последняя обработанная клетка
    }

    // Летящие пули (не хитскан). Пуля проходит клетки по одной; на клетке, которая задерживает пули,
    // тратит энергию и наносит урон через единую точку урона ElementRules.Damage.
    // Если энергии хватает на все оставшиеся HP клетки, клетка разрушается и пуля летит дальше.
    public class BulletSystem
    {
        const int L_SURF = ElementWorld.L_SURF;
        readonly ElementSim sim;
        readonly GunSettings gun;
        readonly int seed;
        readonly List<Bullet> list = new List<Bullet>();
        float cooldown;
        int shots;

        public List<Bullet> Items { get { return list; } }
        public int Shots { get { return shots; } }
        public int CellsBroken { get; private set; }

        public BulletSystem(ElementSim sim, GunSettings gun, int seed)
        {
            this.sim = sim;
            this.gun = gun;
            this.seed = seed;
        }

        public void Clear() { list.Clear(); cooldown = 0f; }

        // Детерминированный разброс: от seed и номера выстрела, не от общего Random.
        float Spread(int n)
        {
            float h = ElementWorld.Hash01(n, seed, 9173);
            return (h * 2f - 1f) * gun.spread;
        }

        // Один шаг симуляции длительностью dt.
        public void Tick(float dt, bool trigger, Vector2 muzzle, Vector2 aim)
        {
            if (cooldown > 0f) cooldown -= dt;
            if (trigger && aim.sqrMagnitude > 0.0001f)
            {
                float interval = 1f / Mathf.Max(0.1f, gun.fireRate);
                if (cooldown < 0f) cooldown = 0f;
                while (cooldown <= 0f)
                {
                    float a = Mathf.Atan2(aim.y, aim.x) + Spread(shots);
                    shots++;
                    list.Add(new Bullet
                    {
                        x = muzzle.x, y = muzzle.y, dx = Mathf.Cos(a), dy = Mathf.Sin(a),
                        energy = gun.energy, dist = 0f, cell = -1
                    });
                    cooldown += interval;
                }
            }

            float move = gun.speed * dt;
            var W = sim.W;
            for (int k = list.Count - 1; k >= 0; k--)
            {
                var b = list[k];
                bool alive = true;
                float left = move;
                while (left > 0f && alive)
                {
                    float st = Mathf.Min(0.5f, left);
                    left -= st;
                    b.x += b.dx * st; b.y += b.dy * st; b.dist += st;
                    if (b.dist > gun.range) { alive = false; break; }
                    int cx = Mathf.FloorToInt(b.x), cy = Mathf.FloorToInt(b.y);
                    if (!W.InBounds(cx, cy)) { alive = false; break; }
                    int i = cy * W.width + cx;
                    if (i == b.cell) continue;
                    b.cell = i;
                    if (Hit(ref b, i)) alive = false;
                }
                if (alive) list[k] = b;
                else list.RemoveAt(k);
            }
        }

        // true: пуля остановилась.
        bool Hit(ref Bullet b, int i)
        {
            var W = sim.W;
            var d = W.Def(W.M[L_SURF][i]);
            if (d == null || !d.blocksBullets) return false;
            if (d.hp <= 0) return true;                       // неразрушаемая клетка
            int hpLeft = Mathf.Max(1, d.hp - W.A[L_SURF][i]);
            float cost = Mathf.Max(0f, d.pierceCost);
            if (cost <= 0f) { sim.Rules.Damage(i, hpLeft); CellsBroken++; return false; }
            float need = hpLeft * cost;
            if (b.energy >= need)
            {
                sim.Rules.Damage(i, hpLeft);
                CellsBroken++;
                b.energy -= need;
                return b.energy <= 0.001f;
            }
            int dmg = Mathf.Max(1, Mathf.FloorToInt(b.energy / cost));
            sim.Rules.Damage(i, dmg);
            b.energy = 0f;
            return true;
        }
    }
}
