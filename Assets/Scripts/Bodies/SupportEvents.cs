using System.Collections.Generic;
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

    // Забрать не больше max клеток (главный поток)
    public static int Drain(List<int> dst, int max)
    {
        int n = 0;
        int v;
        while (n < max && q.TryDequeue(out v))
        {
            dst.Add(v);
            Interlocked.Decrement(ref count);
            n++;
        }
        return n;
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