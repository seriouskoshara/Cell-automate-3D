using System.Text;
using UnityEngine;

// Персонаж (4c-0): падение, ходьба через чанки, стена и ступеньки.
public static class PlayerTests
{
    public static void Run(StringBuilder sb, TestFixture fix)
    {
        float vs = 0.25f;

        {
            var e = fix.Make(16,16,16);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(6.5f, 4f, 6.5f) * vs;
            int center = e.w.Idx(6,6,6);
            e.ops.Create(center, fix.idWater);
            e.w.current.Record(e.w.Idx(5,6,6),center,.5f);
            Vector3 start = p.pos;
            p.Step(.02f,0,vs,0,0,false);
            bool drift = p.pos.x > start.x && p.pos.z == start.z;
            sb.AppendLine("Персонаж: снос потоком без ввода => " + (drift ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P1: падает и встаёт на пол
        {
            var e = FlatWorld(fix, 0, 0);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 12f * vs, 32.5f * vs);
            Walk(p, vs, 120, 0f, false);
            bool ok = Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P1 Падение на пол: высота " + p.pos.y.ToString("F3") + " (ожидается " + (4f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P2: ходьба через границы чанков по X
        {
            var e = FlatWorld(fix, 0, 0);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 180, 1f, false);
            bool ok = p.pos.x / vs > 75f && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P2 Ходьба 3 с через x=32 и x=64: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 75), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P3: стена высотой 10
        {
            var e = FlatWorld(fix, 50, 10);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 50f * vs && p.pos.x > 45f * vs;
            sb.AppendLine("P3 Стена: клетка X " + (p.pos.x / vs).ToString("F1") + " (между 45 и 50) => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P4: ступенька в 1 воксель берётся без прыжка
        {
            var e = FlatWorld(fix, 40, 1);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x > 45f * vs && Mathf.Abs(p.pos.y - 5f * vs) < 0.01f;
            sb.AppendLine("P4 Ступенька 1 воксель: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (ожидается " + (5f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P5: ступенька в 2 вокселя без прыжка не берётся
        {
            var e = FlatWorld(fix, 40, 2);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, false);
            bool ok = p.pos.x < 40f * vs && Mathf.Abs(p.pos.y - 4f * vs) < 0.01f;
            sb.AppendLine("P5 Ступенька 2 вокселя без прыжка: клетка X " + (p.pos.x / vs).ToString("F1") + " (< 40), высота " + p.pos.y.ToString("F3") + " => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }

        // P6: с прыжком ступеньку в 2 вокселя берёт
        {
            var e = FlatWorld(fix, 40, 2);
            var p = new PlayerController(e.w, fix.reg);
            p.pos = new Vector3(20.5f * vs, 4f * vs, 32.5f * vs);
            Walk(p, vs, 240, 1f, true);
            bool ok = p.pos.x > 45f * vs && p.pos.y >= 6f * vs - 0.01f;
            sb.AppendLine("P6 Ступенька 2 вокселя с прыжком: клетка X " + (p.pos.x / vs).ToString("F1") + " (> 45), высота " + p.pos.y.ToString("F3") + " (>= " + (6f * vs).ToString("F3") + ") => " + (ok ? "PASS" : "FAIL"));
            p.Dispose();
        }
    }

    // Пол: камень на y<4. Платформа высотой ph начинается с клетки px по X (ph = 0 - без платформы)
    static TestFixture.Env FlatWorld(TestFixture fix, int px, int ph)
    {
        var e = fix.Make(128, 64, 64);
        for (int z = 0; z < 64; z++)
            for (int x = 0; x < 128; x++)
            {
                for (int y = 0; y < 4; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
                if (ph > 0 && x >= px)
                    for (int y = 4; y < 4 + ph; y++) e.ops.Create(e.w.Idx(x, y, z), fix.idStone);
            }
        return e;
    }

    static void Walk(PlayerController p, float vs, int frames, float mz, bool jump)
    {
        for (int f = 0; f < frames; f++) p.Step(1f / 60f, 90f, vs, 0f, mz, jump);
    }
}
