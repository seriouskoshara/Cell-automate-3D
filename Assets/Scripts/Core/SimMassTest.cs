using System;
using System.Text;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Тест сохранения массы при цикле лёд -> вода -> пар -> вода (клавиша F6)
public class SimMassTest : MonoBehaviour
{
    public MaterialLibrary library;
    public float stepsPerSecond = 30f;

    public byte idStone = 1;
    public byte idWater = 6;
    public byte idIce = 9;
    public byte idFire = 10;
    public byte idSteam = 12;

    public int ticks = 900;
    public int seed = 777;
    public float spikeThreshold = 0.2f;
    public float maxRemovedPercent = 1f;

    MaterialRegistry reg;

    void Update()
    {
        bool key = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null && kb.f6Key.wasPressedThisFrame) key = true;
#else
        if (Input.GetKeyDown(KeyCode.F6)) key = true;
#endif
        if (key) Run();
    }

    void OnGUI()
    {
        if (GUI.Button(new Rect(Screen.width - 190, Screen.height - 85, 180, 35), "Mass test (F6)")) Run();
    }

    [ContextMenu("Run Mass Test")]
    public void Run()
    {
        library = MaterialRegistry.Prepare(library);
        reg = new MaterialRegistry();
        reg.Build(library, stepsPerSecond);
        var sb = new StringBuilder("=== Тест сохранения массы ===\n");
        try { UnitCycle(sb); Chamber(sb); }
        catch (Exception e) { sb.AppendLine("ОШИБКА ТЕСТА " + e.GetType().Name + ": " + e.Message); }
        Debug.Log(sb.ToString());
    }

    void UnitCycle(StringBuilder sb)
    {
        var w = new VoxelWorld(3, 3, 3);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        int i = w.Idx(1, 1, 1);

        ops.Create(i, idWater, 0.25f);
        ops.Transform(i, idSteam); float steam = w.mass[i];
        ops.Transform(i, idWater); float back = w.mass[i];
        ops.Transform(i, idIce); float ice = w.mass[i];
        ops.Transform(i, idWater); float melt = w.mass[i];
        float created1 = ops.createdMass;

        ops.Create(i, idIce);
        ops.Transform(i, idWater);
        bool ok = Mathf.Approximately(steam, 0.25f) && Mathf.Approximately(back, 0.25f)
               && Mathf.Approximately(ice, 0.25f) && Mathf.Approximately(melt, 0.25f)
               && created1 == 0f && Mathf.Approximately(w.mass[i], 1f) && ops.createdMass == 1f;
        sb.AppendLine("Цикл 0,25: пар " + steam + ", вода " + back + ", лёд " + ice + ", вода " + melt
            + " | лёд без массы -> вода " + w.mass[i] + ", создано " + ops.createdMass
            + " => " + (ok ? "PASS" : "FAIL"));
    }

    void Chamber(StringBuilder sb)
    {
        var w = new VoxelWorld(7, 7, 7);
        var ops = new CellOperations(w);
        ops.SetKinds(reg.kind);
        var ctx = new SimContext(w, ops, reg, new SimRandom((uint)seed));
        var sim = new SimulationManager(ctx);

        for (int y = 0; y < 7; y++)
            for (int z = 0; z < 7; z++)
                for (int x = 0; x < 7; x++)
                    if (x == 0 || y == 0 || z == 0 || x == 6 || y == 6 || z == 6)
                        ops.Create(w.Idx(x, y, z), idStone);

        ops.Create(w.Idx(1, 1, 1), idWater, 1f);
        ops.Create(w.Idx(4, 1, 4), idWater, 1f);
        ops.Create(w.Idx(5, 1, 5), idWater, 1f);
        int ice1 = w.Idx(2, 1, 2), ice2 = w.Idx(3, 1, 2);
        ops.Create(ice1, idIce); w.mass[ice1] = 1f;
        ops.Create(ice2, idIce); w.mass[ice2] = 1f;

        float initial = Total(w);
        int f1 = w.Idx(2, 2, 2), f2 = w.Idx(3, 2, 2);
        float prevRemoved = 0f; int prevCells = 0;
        var spikes = new StringBuilder();
        var timeline = new StringBuilder();
        int spikeCount = 0;

        for (int t = 1; t <= ticks; t++)
        {
            if (t % 20 == 1)
            {
                if (w.g[f1] == 0) ops.Create(f1, idFire);
                if (w.g[f2] == 0) ops.Create(f2, idFire);
            }
            sim.Step();

            float dRem = ops.removedMass - prevRemoved;
            int dCells = ops.removedCells - prevCells;
            if (dRem > spikeThreshold && spikeCount < 15)
            {
                spikeCount++;
                spikes.AppendLine("  тик " + t + ": отсечено " + dRem.ToString("F3") + " за " + dCells
                    + " клеток | вода " + Count(w, idWater) + ", лёд " + Count(w, idIce)
                    + ", пар " + Count(w, idSteam) + ", огонь " + Count(w, idFire)
                    + " | масса " + Total(w).ToString("F3"));
            }
            prevRemoved = ops.removedMass; prevCells = ops.removedCells;

            if (t % 50 == 0)
                timeline.AppendLine("  тик " + t + ": масса " + Total(w).ToString("F3")
                    + ", отсечено " + ops.removedMass.ToString("F3") + " (" + ops.removedCells + " кл.)"
                    + ", вода " + Count(w, idWater) + ", лёд " + Count(w, idIce)
                    + ", пар " + Count(w, idSteam) + ", огонь " + Count(w, idFire));
        }

        float total = Total(w);
        float balance = initial + ops.createdMass - ops.destroyedMass - ops.removedMass - total;
        float removedPct = initial > 0f ? ops.removedMass / initial * 100f : 0f;
        bool ok = Mathf.Abs(balance) < 0.01f && ops.createdMass == 0f && ops.destroyedMass == 0f
               && removedPct <= maxRemovedPercent;
        sb.AppendLine("Камера 5x5x5, " + ticks + " тиков с огнём: начальная масса " + initial.ToString("F3")
            + ", конечная " + total.ToString("F3") + ", создано " + ops.createdMass.ToString("F3")
            + ", уничтожено " + ops.destroyedMass.ToString("F3") + ", отсечено " + ops.removedMass.ToString("F3")
            + " (" + removedPct.ToString("F1") + "%, " + ops.removedCells + " клеток), невязка учёта "
            + balance.ToString("F4") + " => " + (ok ? "PASS" : "FAIL"));
        sb.AppendLine("Таймлайн:\n" + timeline);
        sb.AppendLine("Всплески отсечения (> " + spikeThreshold + " за тик):\n" + (spikeCount == 0 ? "  нет\n" : spikes.ToString()));
    }

    float Total(VoxelWorld w)
    {
        double s = 0;
        for (int i = 0; i < w.Length; i++) s += w.mass[i];
        return (float)s;
    }

    int Count(VoxelWorld w, byte id)
    {
        int n = 0;
        for (int i = 0; i < w.Length; i++) if (w.g[i] == id) n++;
        return n;
    }
}