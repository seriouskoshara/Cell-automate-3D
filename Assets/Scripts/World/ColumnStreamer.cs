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
    (int x, int z, int load, int unload, int version)? settled;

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
        if (maxOpsPerCall <= 0 || settled == (fcx, fcz, lr, ur, w.loadVersion))
            return lastOps = 0;
        settled = null;

        // Сначала загрузка (ближние колонки важнее), потом выгрузка
        // Кольца Чебышёва. Внутренние строки содержат только два края.
        int far = Math.Max(Math.Max(fcx, w.ncx - 1 - fcx), Math.Max(fcz, w.ncz - 1 - fcz));
        for (int r = 0; r <= Math.Min(lr, far) && ops < maxOpsPerCall; r++)
        {
            for (int z = Math.Max(0, fcz - r); z <= Math.Min(w.ncz - 1, fcz + r) && ops < maxOpsPerCall; z++)
            {
                if (Math.Abs(z - fcz) == r)
                {
                    for (int x = Math.Max(0, fcx - r); x <= Math.Min(w.ncx - 1, fcx + r) && ops < maxOpsPerCall; x++)
                        if (store.Load(x, z)) ops++;
                }
                else
                {
                    if ((uint)(fcx - r) < w.ncx && store.Load(fcx - r, z)) ops++;
                    if (ops < maxOpsPerCall && (uint)(fcx + r) < w.ncx && store.Load(fcx + r, z)) ops++;
                }
            }
        }

        for (int cz = 0; cz < w.ncz && ops < maxOpsPerCall; cz++)
            for (int cx = 0; cx < w.ncx && ops < maxOpsPerCall; cx++)
            {
                if (!store.IsLoaded(cx, cz)) continue;
                int d = Math.Max(Math.Abs(cx - fcx), Math.Abs(cz - fcz));
                if (d > ur && store.Unload(cx, cz)) ops++;
            }

        // Если исчерпан бюджет, ещё могут оставаться необработанные колонки.
        if (ops < maxOpsPerCall) settled = (fcx, fcz, lr, ur, w.loadVersion);
        lastOps = ops;
        return ops;
    }
}
