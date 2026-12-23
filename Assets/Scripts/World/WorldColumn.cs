using System;
using System.Collections.Generic;

// Владелец снимка меняется только на границе задач. Индексы смесей относительны к колонке.
internal sealed class WorldColumn
{
    internal int x, z;
    internal long savedTick;
    internal readonly byte[] ids, state;
    internal readonly float[] mass;
    internal readonly byte[][] wear;
    readonly uint[] materialBits;
    internal readonly List<(int offset, LiquidMix value)> mixes = new List<(int, LiquidMix)>();

    internal WorldColumn(int layers)
    {
        int length = layers * VoxelWorld.ChunkVolume;
        ids = new byte[length];
        state = new byte[length];
        mass = new float[length];
        wear = new byte[3 * layers][];
        materialBits = new uint[8 * layers];
    }

    internal void Reset(int cx, int cz)
    {
        x = cx;
        z = cz;
        savedTick = -1;
        mixes.Clear();
        Array.Clear(wear, 0, wear.Length);
    }

    internal void Capture(VoxelWorld w, FreeParticles particles, int cx, int cz)
    {
        Reset(cx,cz);
        savedTick = w.SimulationTicks;
        const int n = VoxelWorld.ChunkVolume;
        for (int y = 0; y < w.ncy; y++)
        {
            int ch = w.Slot(cx,y,cz), start = w.ChunkBase(ch), offset = y*n;
            Array.Copy(w.g, start, ids, offset, n);
            w.mass.Save(ch,mass,offset);
            Array.Copy(w.state, start, state, offset, n);
            if (w.HasMixturePage(ch))
                for (int k = 0; k < n; k++)
                    if (w.IsMixed(start+k)) mixes.Add((offset+k, w.Mixture(start+k)));
            if (particles == null) continue;
            wear[y*3] = particles.dmg.Page(ch);
            wear[y*3+1] = particles.dmgMat.Page(ch);
            wear[y*3+2] = particles.charred.Page(ch);
        }
    }

    // Обход ID выполняется в том же потоке, что чтение и генерация колонки.
    internal void IndexMaterials()
    {
        Array.Clear(materialBits,0,materialBits.Length);
        for (int k=0;k<ids.Length;k++)
        {
            byte m=ids[k];
            if (m!=0) materialBits[(k >> VoxelWorld.ChunkShift)*8 + (m>>5)] |= 1u << (m&31);
        }
    }

    internal void Install(VoxelWorld w, CellOperations ops, FreeParticles particles)
    {
        const int n = VoxelWorld.ChunkVolume;
        int part = 0;
        for (int y = 0; y < w.ncy; y++)
        {
            int ch = w.Slot(x,y,z), start = w.ChunkBase(ch), offset = y*n;
            w.RecycleChunk(ch);
            ops.RecycleChunk(ch);
            if (particles != null)
            {
                particles.dmg.Replace(ch, wear[y*3]);
                particles.dmgMat.Replace(ch, wear[y*3+1]);
                particles.charred.Replace(ch, wear[y*3+2]);
            }
            while (part < mixes.Count && mixes[part].offset < offset+n)
            {
                var item = mixes[part++];
                w.SetMixture(start + item.offset - offset, item.value);
            }
            Array.Copy(ids, offset, w.g, start, n);
            w.mass.Restore(ch,mass,offset);
            w.newMass.CopyChunk(ch,w.mass);
            Array.Copy(state, offset, w.state, start, n);
            Array.Copy(state, offset, w.newState, start, n);
            bool empty=true;
            for (int k=0;k<8;k++)
            {
                uint bits=materialBits[y*8+k];
                while (bits!=0)
                {
                    byte m=(byte)((k<<5)+CellOperations.PopFirst(ref bits));
                    empty=false;
                    w.materials.Collect(ch,m);
                    if (ops.IsLiquid(m)) ops.chunkLiquid[ch]=true;
                }
            }
            if (empty) w.chunkSleep[ch]=true;
        }
    }
}
