using System;
using System.IO;
using System.IO.Compression;

// Один владелец, только вне тика. В регионе 32×32 независимых атомарных файла.
// Пустые вертикальные чанки не записываются. Файл содержит только состояние сетки.
internal sealed class ColumnArchive
{
    const int Format = 3, N = VoxelWorld.ChunkVolume;
    readonly string folder;
    readonly ColumnGenerator generator;
    readonly WorldColumn baseline;
    readonly byte[] bytes = new byte[4*N];
    readonly byte[] zero = new byte[N];
    readonly int seed;
    readonly long session = DateTime.UtcNow.Ticks;

    internal ColumnArchive(string folder, ColumnGenerator generator, int seed, int layers)
    {
        this.folder = folder;
        this.generator = generator;
        this.seed = seed;
        baseline = new WorldColumn(layers);
    }

    string PathFor(WorldColumn c) => Path.Combine(folder, (c.x>>5)+"_"+(c.z>>5), c.x+"_"+c.z+".gz");

    bool Original(WorldColumn c)
    {
        if (c.mixes.Count != 0) return false;
        foreach (var page in c.wear) if (page != null) return false;
        foreach (var page in c.stains) if (page != null) return false;
        baseline.Reset(c.x,c.z);
        generator.Fill(baseline);
        return c.ids.AsSpan().SequenceEqual(baseline.ids) && c.state.AsSpan().SequenceEqual(baseline.state)
            && System.Runtime.InteropServices.MemoryMarshal.AsBytes(c.mass.AsSpan()).SequenceEqual(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(baseline.mass.AsSpan()));
    }

    internal void Save(WorldColumn c)
    {
        string file = PathFor(c);
        if (!File.Exists(file) && Original(c)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp = file+".new";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, true))
            using (var writer = new BinaryWriter(gzip))
            {
                writer.Write(Format);
                writer.Write(ColumnGenerator.Version);
                writer.Write(seed);
                writer.Write(c.x);
                writer.Write(c.z);
                writer.Write(c.ids.Length);
                writer.Write(session);
                writer.Write(c.savedTick);
                for (int i=0; i<c.ids.Length; i+=N)
                {
                    bool occupied = !c.ids.AsSpan(i,N).SequenceEqual(zero);
                    writer.Write(occupied);
                    if (!occupied) continue;
                    writer.Write(c.ids,i,N);
                    writer.Write(c.state,i,N);
                    Buffer.BlockCopy(c.mass,4*i,bytes,0,bytes.Length);
                    writer.Write(bytes);
                }
                foreach (var page in c.wear)
                {
                    writer.Write(page != null);
                    if (page != null) writer.Write(page);
                }
                foreach (var page in c.stains)
                {
                    writer.Write(page != null);
                    if (page == null) continue;
                    Buffer.BlockCopy(page,0,bytes,0,bytes.Length);
                    writer.Write(bytes);
                }
                writer.Write(c.mixes.Count);
                foreach (var mix in c.mixes)
                {
                    writer.Write(mix.offset);
                    writer.Write(mix.value.Count);
                    for (int k=0; k<mix.value.Count; k++)
                    {
                        writer.Write(mix.value.Id(k));
                        writer.Write(mix.value.Volume(k));
                    }
                }
                writer.Write(0x31444E45);
            }
            stream.Flush(true);
        }
        if (File.Exists(file)) File.Replace(temp,file,null);
        else File.Move(temp,file);
    }

    internal void Load(WorldColumn c)
    {
        string file = PathFor(c);
        if (!File.Exists(file)) { generator.Fill(c); c.IndexMaterials(); return; }
        using var stream = File.OpenRead(file);
        using var gzip = new GZipStream(stream,CompressionMode.Decompress);
        using var reader = new BinaryReader(gzip);
        void Read(byte[] data,int at,int count)
        {
            while (count>0)
            {
                int n=reader.Read(data,at,count);
                if (n==0) throw new EndOfStreamException(file);
                count-=n;
                at+=n;
            }
        }
        int format=reader.ReadInt32();
        if ((format!=2 && format!=Format) || reader.ReadInt32()!=ColumnGenerator.Version ||
            reader.ReadInt32()!=seed || reader.ReadInt32()!=c.x || reader.ReadInt32()!=c.z ||
            reader.ReadInt32()!=c.ids.Length) throw new InvalidDataException(file);
        long source = reader.ReadInt64(), saved = reader.ReadInt64();
        c.savedTick = source == session ? saved : -1;
        for (int i=0; i<c.ids.Length; i+=N)
        {
            if (!reader.ReadBoolean())
            {
                Array.Clear(c.ids,i,N);
                Array.Clear(c.state,i,N);
                Array.Clear(c.mass,i,N);
                continue;
            }
            Read(c.ids,i,N);
            Read(c.state,i,N);
            Read(bytes,0,bytes.Length);
            Buffer.BlockCopy(bytes,0,c.mass,4*i,bytes.Length);
        }
        for (int i=0;i<c.wear.Length;i++)
            if (reader.ReadBoolean()) Read(c.wear[i]=new byte[N],0,N);
        if (format>=3)
            for (int i=0;i<c.stains.Length;i++)
            {
                if (!reader.ReadBoolean()) continue;
                Read(bytes,0,bytes.Length);
                Buffer.BlockCopy(bytes,0,c.stains[i]=new uint[N],0,bytes.Length);
            }
        int count=reader.ReadInt32(), previous=-1;
        if ((uint)count>c.ids.Length) throw new InvalidDataException(file);
        for (int i=0; i<count; i++)
        {
            int offset=reader.ReadInt32(), parts=reader.ReadInt32();
            if (offset<=previous || offset>=c.ids.Length || parts<2 || parts>LiquidMix.Capacity)
                throw new InvalidDataException(file);
            LiquidMix mix=default;
            for (int k=0;k<parts;k++)
            {
                byte id=reader.ReadByte();
                float amount=reader.ReadSingle();
                if (id==0 || !(amount>0) || float.IsInfinity(amount) || !mix.Add(id,amount))
                    throw new InvalidDataException(file);
            }
            if (mix.Count!=parts || mix.Dominant!=c.ids[offset]) throw new InvalidDataException(file);
            c.mixes.Add((offset,mix));
            previous=offset;
        }
        if (reader.ReadInt32()!=0x31444E45 || gzip.ReadByte()!=-1) throw new InvalidDataException(file);
        c.IndexMaterials();
    }
}
