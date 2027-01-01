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
    internal readonly uint[][] stains;
    readonly uint[] materialBits;
    readonly bool[] hasMass;
    internal readonly List<(int offset, LiquidMix value)> mixes = new List<(int, LiquidMix)>();

    internal WorldColumn(int layers)
    {
        int length = layers * VoxelWorld.ChunkVolume;
        ids = new byte[length];
        state = new byte[length];
        mass = new float[length];
        wear = new byte[3 * layers][];
        stains = new uint[layers][];
        materialBits = new uint[8 * layers];
        hasMass = new bool[layers];
    }

    internal void Reset(int cx, int cz)
    {
        x = cx;
        z = cz;
        savedTick = -1;
        mixes.Clear();
        Array.Clear(wear, 0, wear.Length);
        Array.Clear(stains, 0, stains.Length);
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
            stains[y] = w.stains?.marks.Page(ch);
            if (particles == null) continue;
            wear[y*3] = particles.dmg.Page(ch);
            wear[y*3+1] = particles.dmgMat.Page(ch);
            wear[y*3+2] = particles.charred.Page(ch);
        }
    }

    // Снимок индексируется при чтении, генерации и возврате в резерв.
    // При сдвиге окна не сканируем повторно 16 КиБ массы каждого слоя.
    internal void IndexMaterials()
    {
        Array.Clear(materialBits,0,materialBits.Length);
        Array.Clear(hasMass,0,hasMass.Length);
        var bits=System.Runtime.InteropServices.MemoryMarshal.Cast<float,int>(mass.AsSpan());
        for (int k=0;k<ids.Length;k++)
        {
            int layer=k >> VoxelWorld.ChunkShift;
            if (bits[k]!=0) hasMass[layer]=true;
            byte m=ids[k];
            if (m!=0) materialBits[layer*8 + (m>>5)] |= 1u << (m&31);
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
            w.stains?.marks.Replace(ch,stains[y]);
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
            if (hasMass[y]) w.mass.RestorePage(ch,mass,offset);
            else w.mass.Forget(ch);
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
