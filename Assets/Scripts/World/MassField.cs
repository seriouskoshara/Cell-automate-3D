using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

// Адрес клетки совпадает с VoxelWorld.Idx. Пустая страница представляет
// только нули. Текущая и рабочая массы не разделяют изменяемые массивы.
public sealed class MassField
{
    const int N = VoxelWorld.ChunkVolume;
    const int Shift = VoxelWorld.ChunkShift;
    static readonly byte[] zero = new byte[N*sizeof(float)];
    readonly float[][] pages;

    internal MassField(int count) => pages = new float[count][];
    public int Length => pages.Length * N;
    internal float[] Page(int chunk) => pages[chunk];

    // Разные воркеры могут одновременно заполнить разные клетки сухого
    // соседнего чанка. Освобождение страниц разрешено только между фазами.
    float[] Allocate(int chunk)
    {
        var page = new float[N];
        return Interlocked.CompareExchange(ref pages[chunk],page,null) ?? page;
    }

    public float this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var page = pages[index >> Shift];
            return page == null ? 0f : page[index & (N-1)];
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            int chunk = index >> Shift;
            var page = pages[chunk];
            if (page == null)
            {
                if (value == 0f) return;
                page = Allocate(chunk);
            }
            page[index & (N-1)] = value;
        }
    }

    internal void Clear() => Array.Clear(pages,0,pages.Length);
    internal void Forget(int ch) => pages[ch] = null;

    internal void CopyChunk(int ch, MassField source)
    {
        var page = source.pages[ch];
        if (page == null) { Forget(ch); return; }
        Array.Copy(page,pages[ch] ??= new float[N],N);
    }

    internal void Save(int ch, float[] destination, int offset)
    {
        var page = pages[ch];
        if (page == null) Array.Clear(destination,offset,N);
        else Array.Copy(page,0,destination,offset,N);
    }

    internal void Restore(int ch, float[] source, int offset)
    {
        if (MemoryMarshal.AsBytes(source.AsSpan(offset,N)).SequenceEqual(zero)) Forget(ch);
        else RestorePage(ch,source,offset);
    }

    internal void RestorePage(int ch, float[] source, int offset) =>
        Array.Copy(source,offset,pages[ch] ??= new float[N],0,N);

    public float[] ToArray()
    {
        var result = new float[Length];
        for (int ch=0; ch<pages.Length; ch++)
            if (pages[ch]!=null) Array.Copy(pages[ch],0,result,ch*N,N);
        return result;
    }
}
