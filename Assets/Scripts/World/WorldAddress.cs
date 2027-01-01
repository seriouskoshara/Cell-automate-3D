using System;
using System.Runtime.CompilerServices;

// Игровые координаты и координаты PhysX всегда мировые. Только индекс массива локальный.
public partial class VoxelWorld
{
    public const int MapSide = 8192, MapHeight = 256, MapColumns = MapSide / ChunkSize;
    int firstX, firstZ, slotX, slotZ;
    public int MinX => firstX << ChunkBits;
    public int MinZ => firstZ << ChunkBits;
    public int MaxX => MinX + sx;
    public int MaxZ => MinZ + sz;
    public bool Windowed { get; private set; }
    internal long SimulationTicks;
    public int WindowVersion { get; private set; }

    public static long WorldKey(int x, int y, int z)
    {
        if ((uint)x >= MapSide || (uint)z >= MapSide || (uint)y >= MapHeight)
            throw new ArgumentOutOfRangeException();
        return ((long)y * MapSide + z) * MapSide + x;
    }

    public static void WorldCoords(long key, out int x, out int y, out int z)
    {
        if ((ulong)key >= (long)MapSide * MapSide * MapHeight) throw new ArgumentOutOfRangeException();
        x = (int)(key % MapSide);
        z = (int)(key / MapSide % MapSide);
        y = (int)(key / (MapSide * MapSide));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsXZ(int x, int z) => (uint)(x - MinX) < sx && (uint)(z - MinZ) < sz;

    // Как и Idx, требует проверки границ вызывающей стороной.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Slot(int cx, int cy, int cz)
    {
        if (Windowed)
        {
            cx += slotX - firstX;
            cz += slotZ - firstZ;
            if (cx >= ncx) cx -= ncx;
            if (cz >= ncz) cz -= ncz;
        }
        return (cy * ncz + cz) * ncx + cx;
    }

    // Чётное число чанков сохраняет раскраску восьми независимых групп воркеров.
    internal void SetWindow(int cx, int cz)
    {
        if (sx % 32 != 0 || sz % 32 != 0 || sy % ChunkSize != 0 || sy > MapHeight ||
            cx < 0 || cz < 0 || cx > MapColumns - ncx || cz > MapColumns - ncz)
            throw new ArgumentOutOfRangeException(nameof(cx), "Окно должно помещаться в карту, X/Z кратны 32, Y кратен 16");
        bool adjacent = Windowed && Math.Abs(cx-firstX)<=1 && Math.Abs(cz-firstZ)<=1;
        bool moveX = adjacent && cx!=firstX, moveZ = adjacent && cz!=firstZ;
        Windowed = true;
        firstX = cx;
        firstZ = cz;
        slotX = cx % ncx;
        slotZ = cz % ncz;
        BuildNeighbors(moveX,moveZ);
        WindowVersion++;
        loadVersion++;
    }

    internal void RecycleChunk(int ch)
    {
        current.Forget(ch);
        stains?.marks.Replace(ch,null);
        mixtures[ch] = null;
        materials.Reset(ch);
        chunkActive[ch] = chunkReduced[ch] = false;
        chunkMul[ch] = 1;
        chunkLoaded[ch] = true;
        pendWake[ch] = pendMixWake[ch] = 0;
        mixDirty[ch] = false;
        xCnt[ch] = 0;
        Array.Clear(moved, ChunkBase(ch), ChunkVolume);
        lightDirty[ch] = true;
        WakeSeam(ch);
    }

    internal void WakeSeam(int ch, bool redraw=true)
    {
        plantDirty[ch] = chunkEvent[ch] = true;
        if(redraw) chunkDirty[ch] = true;
        chunkSleep[ch] = false;
        chunkQuiet[ch] = 0;
    }
}
