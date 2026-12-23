using System.Collections.Generic;

// Серийная проверка перед фазой обхода. У выгруженной границы ждём загрузки соседей.
internal sealed class PlantSupport
{
    readonly HashSet<int> seen = new HashSet<int>();
    readonly List<int> group = new List<int>();

    internal void Check(SimContext c, FreeParticles particles)
    {
        var w = c.w;
        var reg = c.reg;
        if (reg.anchors == null) return;
        seen.Clear();
        for (int ch = 0; ch < w.chunkCount; ch++)
        {
            // Участки за швом и соседние грани помечаются независимо от видимости.
            if (w.Windowed && !w.plantDirty[ch]) continue;
            w.plantDirty[ch]=false;
            if (!w.chunkLoaded[ch] || (w.materials.Flags(ch) & ChunkFlags.Plant) == 0) continue;
            int first = ch << VoxelWorld.ChunkShift;
            for (int i = first; i < first + VoxelWorld.ChunkVolume; i++)
            {
                byte m = w.g[i];
                if (m == 0 || m >= reg.n || reg.anchors[m] == PlantAnchor.None) continue;
                if (reg.anchors[m] == PlantAnchor.Ground)
                {
                    w.Coords(i, out int x, out int y, out int z);
                    if (y == 0) continue;
                    int below = w.Idx(x,y-1,z);
                    if (!w.chunkLoaded[w.ChunkOf(below)]) continue;
                    if (w.g[below] >= reg.n) continue;
                    if (!reg.Walkable(w.g[below])) c.ops.Clear(i);
                }
                else if (seen.Add(i)) CheckCrown(c, i, particles);
            }
        }
    }

    void CheckCrown(SimContext c, int start, FreeParticles particles)
    {
        var w = c.w;
        var reg = c.reg;
        group.Clear();
        group.Add(start);
        bool supported = false;
        for (int head = 0; head < group.Count; head++)
        {
            w.Coords(group[head], out int x, out int y, out int z);
            for (int side = 0; side < 6; side++)
            {
                int xx = x + Dirs.NX[side], yy = y + Dirs.NY[side], zz = z + Dirs.NZ[side];
                if (!w.In(xx, yy, zz))
                {
                    if (w.Windowed && (uint)xx < VoxelWorld.MapSide && (uint)zz < VoxelWorld.MapSide && (uint)yy < w.sy)
                        supported = true;
                    continue;
                }
                int j = w.Idx(xx, yy, zz);
                byte id = w.g[j];
                if (!w.chunkLoaded[w.ChunkOf(j)]) { supported = true; continue; }
                if (id == 0 || id >= reg.n) continue;
                if (reg.woody[id]) supported = true;
                if (reg.anchors[id] == PlantAnchor.Wood && seen.Add(j)) group.Add(j);
            }
        }
        if (supported) return;
        foreach (int i in group)
        {
            w.Coords(i, out int x, out int y, out int z);
            particles?.ShedLeaves(new UnityEngine.Vector3(x+.5f,y+.5f,z+.5f), w.g[i]);
            c.ops.Clear(i);
        }
    }
}
