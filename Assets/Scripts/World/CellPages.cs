using System;

// Единственный писатель на страницу. Чтение отсутствующего чанка не выделяет память.
internal sealed class CellPages<T> where T : struct
{
    readonly T[][] pages;
    internal int Length => pages.Length * VoxelWorld.ChunkVolume;
    internal CellPages(int count) => pages = new T[count][];
    internal T[] Page(int chunk) => pages[chunk];
    internal void Replace(int chunk, T[] data) => pages[chunk] = data;
    internal void Clear() => Array.Clear(pages, 0, pages.Length);

    internal T this[int index]
    {
        get
        {
            var page = pages[index >> VoxelWorld.ChunkShift];
            return page == null ? default : page[index & (VoxelWorld.ChunkVolume - 1)];
        }
        set
        {
            int chunk = index >> VoxelWorld.ChunkShift;
            var page = pages[chunk] ??= new T[VoxelWorld.ChunkVolume];
            page[index & (VoxelWorld.ChunkVolume - 1)] = value;
        }
    }
}
