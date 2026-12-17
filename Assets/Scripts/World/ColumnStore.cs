using System;
using System.Collections.Generic;

// Склад выгруженных колонок. Колонка = все чанки мира с одинаковыми (cx, cz) по всей высоте.
// Данные копируются побитно, масса не меняется. Буферы повторно используются через пул.
// В мире выгруженная колонка пуста и помечена как незагруженная (не считается и не рисуется).
public class ColumnStore
{
    class Column
    {
        public byte[] g;
        public float[] mass;
    }

    readonly VoxelWorld w;
    readonly int perColumn;
    readonly Column[] stored;
    readonly Stack<Column> pool = new Stack<Column>();

    // Сколько буферов создано за всё время (рост этого числа = новые выделения памяти)
    public int allocated;

    public ColumnStore(VoxelWorld world)
    {
        w = world;
        perColumn = w.ncy << VoxelWorld.ChunkShift;
        stored = new Column[w.ncx * w.ncz];
    }

    public int PoolFree { get { return pool.Count; } }

    public int StoredCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < stored.Length; i++) if (stored[i] != null) n++;
            return n;
        }
    }

    public bool IsLoaded(int cx, int cz)
    {
        return stored[cz * w.ncx + cx] == null;
    }

    int ChunkIndex(int cx, int cy, int cz)
    {
        return (cy * w.ncz + cz) * w.ncx + cx;
    }

    Column Take()
    {
        if (pool.Count > 0) return pool.Pop();
        var c = new Column();
        c.g = new byte[perColumn];
        c.mass = new float[perColumn];
        allocated++;
        return c;
    }

    // Убрать колонку из мира в склад. false, если колонки нет или она уже выгружена
    public bool Unload(int cx, int cz)
    {
        if (cx < 0 || cz < 0 || cx >= w.ncx || cz >= w.ncz) return false;
        int ci = cz * w.ncx + cx;
        if (stored[ci] != null) return false;

        Column col = Take();
        int v = VoxelWorld.ChunkVolume;
        for (int cy = 0; cy < w.ncy; cy++)
        {
            int chunk = ChunkIndex(cx, cy, cz);
            int b = chunk << VoxelWorld.ChunkShift;
            int o = cy << VoxelWorld.ChunkShift;
            Array.Copy(w.g, b, col.g, o, v);
            Array.Copy(w.mass, b, col.mass, o, v);
            Array.Clear(w.g, b, v);
            Array.Clear(w.mass, b, v);
            Array.Clear(w.newMass, b, v);
            Array.Clear(w.moved, b, v);
            w.chunkLoaded[chunk] = false;
            w.chunkActive[chunk] = false;
            w.chunkDirty[chunk] = true;
        }
        stored[ci] = col;
        w.loadVersion++;
        DirtyNeighbors(cx, cz);
        return true;
    }

    // Вернуть колонку из склада в мир. false, если колонка и так в мире
    public bool Load(int cx, int cz)
    {
        if (cx < 0 || cz < 0 || cx >= w.ncx || cz >= w.ncz) return false;
        int ci = cz * w.ncx + cx;
        Column col = stored[ci];
        if (col == null) return false;

        int v = VoxelWorld.ChunkVolume;
        for (int cy = 0; cy < w.ncy; cy++)
        {
            int chunk = ChunkIndex(cx, cy, cz);
            int b = chunk << VoxelWorld.ChunkShift;
            int o = cy << VoxelWorld.ChunkShift;
            Array.Copy(col.g, o, w.g, b, v);
            Array.Copy(col.mass, o, w.mass, b, v);
            Array.Copy(col.mass, o, w.newMass, b, v);
            Array.Clear(w.moved, b, v);
            w.chunkLoaded[chunk] = true;
            w.chunkDirty[chunk] = true;
            w.chunkEvent[chunk] = true;
            w.chunkSleep[chunk] = false;
            w.chunkQuiet[chunk] = 0;
        }
        stored[ci] = null;
        pool.Push(col);
        w.loadVersion++;
        DirtyNeighbors(cx, cz);
        return true;
    }

    // Вернуть все выгруженные колонки (например, перед пересозданием мира)
    public void LoadAll()
    {
        for (int cz = 0; cz < w.ncz; cz++)
            for (int cx = 0; cx < w.ncx; cx++)
                Load(cx, cz);
    }

    // Масса, лежащая в складе (для проверки сохранения массы)
    public double StoredMass()
    {
        double s = 0;
        for (int i = 0; i < stored.Length; i++)
        {
            var c = stored[i];
            if (c == null) continue;
            for (int k = 0; k < c.mass.Length; k++) s += c.mass[k];
        }
        return s;
    }

    // Соседи по граням перерисовываются: у них меняется вид на границе
    void DirtyNeighbors(int cx, int cz)
    {
        Dirty(cx - 1, cz);
        Dirty(cx + 1, cz);
        Dirty(cx, cz - 1);
        Dirty(cx, cz + 1);
    }

    void Dirty(int cx, int cz)
    {
        if (cx < 0 || cz < 0 || cx >= w.ncx || cz >= w.ncz) return;
        for (int cy = 0; cy < w.ncy; cy++) w.chunkDirty[ChunkIndex(cx, cy, cz)] = true;
    }
}