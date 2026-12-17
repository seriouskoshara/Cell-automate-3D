using System;

// Политика загрузки колонок вокруг точки отсчёта (с гистерезисом).
// Колонка в радиусе loadRadius (по Чебышёву, в колонках) загружается.
// Колонка дальше loadRadius + unloadMargin выгружается. В промежутке ничего не меняется.
public class ColumnStreamer
{
    readonly VoxelWorld w;
    readonly ColumnStore store;

    // Радиус загрузки в колонках
    public int loadRadius = 6;
    // Y: на сколько колонок радиус выгрузки больше радиуса загрузки
    public int unloadMargin = 2;
    // Не больше стольких загрузок и выгрузок за один вызов (чтобы не было скачков времени кадра)
    public int maxOpsPerCall = 4;

    public int lastOps;

    public ColumnStreamer(VoxelWorld world, ColumnStore columnStore)
    {
        w = world;
        store = columnStore;
    }

    // fcx, fcz: колонка точки отсчёта. Возвращает число выполненных операций
    public int Update(int fcx, int fcz)
    {
        int ops = 0;
        int lr = Math.Max(0, loadRadius);
        int ur = lr + Math.Max(0, unloadMargin);

        // Сначала загрузка (ближние колонки важнее), потом выгрузка
        for (int cz = 0; cz < w.ncz && ops < maxOpsPerCall; cz++)
            for (int cx = 0; cx < w.ncx && ops < maxOpsPerCall; cx++)
            {
                if (store.IsLoaded(cx, cz)) continue;
                int d = Math.Max(Math.Abs(cx - fcx), Math.Abs(cz - fcz));
                if (d <= lr && store.Load(cx, cz)) ops++;
            }

        for (int cz = 0; cz < w.ncz && ops < maxOpsPerCall; cz++)
            for (int cx = 0; cx < w.ncx && ops < maxOpsPerCall; cx++)
            {
                if (!store.IsLoaded(cx, cz)) continue;
                int d = Math.Max(Math.Abs(cx - fcx), Math.Abs(cz - fcz));
                if (d > ur && store.Unload(cx, cz)) ops++;
            }

        lastOps = ops;
        return ops;
    }
}