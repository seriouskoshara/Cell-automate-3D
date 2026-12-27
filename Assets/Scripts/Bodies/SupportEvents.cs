using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

// Очередь событий «твёрдая клетка потеряна». Пишут воркеры тика и любой код, читает BodyManager.ProcessSupport
public static class SupportEvents
{
    // Включается BodyManager. Пока выключено, события не копятся (тесты без сцены)
    public static bool Enabled = false;
    // Защита от переполнения при массовых изменениях (перегенерация мира и т.п.)
    public static int MaxQueue = 200000;

    static readonly ConcurrentQueue<int> q = new ConcurrentQueue<int>();
    static int count;
    static int dropped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Enabled = false;
        Clear();
    }

    // Твёрдая клетка с индексом cell перестала быть твёрдой. Можно вызывать из любого потока
    public static void Lost(int cell)
    {
        if (!Enabled) return;
        if (Interlocked.Increment(ref count) > MaxQueue)
        {
            Interlocked.Decrement(ref count);
            Interlocked.Increment(ref dropped);
            return;
        }
        q.Enqueue(cell);
    }

    // Забираем только те события, которые успеем проверить в этом проходе.
    public static bool TryTake(out int cell)
    {
        if (!q.TryDequeue(out cell)) return false;
        Interlocked.Decrement(ref count);
        return true;
    }

    public static int Pending { get { return Volatile.Read(ref count); } }

    public static int Dropped { get { return Volatile.Read(ref dropped); } }

    public static void Clear()
    {
        int v;
        while (q.TryDequeue(out v)) { }
        Interlocked.Exchange(ref count, 0);
        Interlocked.Exchange(ref dropped, 0);
    }
}
