using System;
using Object = UnityEngine.Object;
using UnityEngine;
using UnityEngine.Rendering;

// Only called before the simulation starts. The GPU gets its own packed snapshot.
internal sealed class GridLighting
{
    readonly VoxelWorld w;
    readonly Vector4[] palette = new Vector4[256];
    ComputeShader shader;
    ComputeBuffer cells, table;
    RenderTexture first, second, scratch;
    const int PatchSide = 128;
    bool scratchUnavailable;
    uint[] packed;
    int height;
    Vector4 lightOrigin;
    readonly bool[] pending;
    readonly System.Collections.Generic.List<byte> glowing = new();
    readonly byte[] empty = new byte[VoxelWorld.ChunkVolume];
    static readonly int Origin = Shader.PropertyToID("_GridOrigin");
    int seed, spread, lastSteps, version = -1;
    float next;
    bool changed = true, paletteDirty = true, unavailable;
    static readonly int Grid = Shader.PropertyToID("_GridLight");
    static readonly int Field = Shader.PropertyToID("_WorldIrradiance");
    public int dispatches { get; private set; }

    internal GridLighting(VoxelWorld world) { w = world; pending = new bool[w.chunkCount]; }

    internal void Refresh(MaterialLibrary lib)
    {
        glowing.Clear();
        palette[0] = new Vector4(0,0,0,1);
        for (int i=1; i<lib.materials.Count && i<256; i++)
        {
            var m = lib.materials[i];
            if (m.glow>0) glowing.Add((byte)i);
            Color c = QualitySettings.activeColorSpace == ColorSpace.Linear ? m.color.linear : m.color;
            float pass = m.kind switch {
                MatKind.Gas or MatKind.Effect => 1,
                MatKind.Plant when m.passThrough => .84f,
                _ => m.transmission > 0 ? Mathf.Lerp(.6f,1,Mathf.Clamp01(m.transmission)) : 0
            };
            palette[i] = new Vector4(c.r*m.glow,c.g*m.glow,c.b*m.glow,pass);
        }
        paletteDirty = changed = true;
        next = 0;
    }

    RenderTexture Volume(int width, int depth)
    {
        var t = new RenderTexture(width,height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = depth, enableRandomWrite = true,
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Cell lighting"
        };
        if (t.Create()) return t;
        Object.Destroy(t);
        return null;
    }

    bool Allocate(int maxCells)
    {
        if (first) return true;
        if (unavailable) return false;
        // Солнечный свет над последней занятой клеткой равен 1. Добавляем весь радиус рассеяния.
        height = RequiredHeight();
        shader = Resources.Load<ComputeShader>("CellTransport");
        if (!shader || !SystemInfo.supportsComputeShaders || !SystemInfo.supports3DTextures ||
            !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf) ||
            Mathf.Max(w.sx,Mathf.Max(height,w.sz)) > SystemInfo.maxTexture3DSize || (long)w.sx*height*w.sz > maxCells ||
            !(first = Volume(w.sx,w.sz)) || !(second = Volume(w.sx,w.sz)))
        {
            Dispose();
            unavailable = true;
            Debug.LogWarning("Cell lighting unavailable. Using point lights.");
            return false;
        }
        seed = shader.FindKernel("Seed");
        spread = shader.FindKernel("Spread");
        // Слоты слоя Y идут подряд. Над объёмом света нет обращений MaterialAt.
        // При росте RequiredHeight оба буфера создаются заново с полной загрузкой.
        int layers=(height+VoxelWorld.ChunkMask)>>VoxelWorld.ChunkBits;
        packed = new uint[layers*w.ncx*w.ncz*(VoxelWorld.ChunkVolume/4)];
        cells = new ComputeBuffer(packed.Length,4);
        table = new ComputeBuffer(256,16);
        changed = paletteDirty = true;
        next = 0;
        return true;
    }

    int RequiredHeight()
    {
        int layer = w.ncx * w.ncz;
        for (int c=w.chunkCount-1; c>=0; c--)
            if (w.Windowed ? w.materials.Flags(c)!=0 : !new ReadOnlySpan<byte>(w.g,w.ChunkBase(c),VoxelWorld.ChunkVolume).SequenceEqual(empty))
                return Mathf.Min(w.sy,(c/layer+2)*VoxelWorld.ChunkSize);
        return Mathf.Min(w.sy,VoxelWorld.ChunkSize);
    }

    bool HasEmitters()
    {
        if (!w.Windowed) return true;
        foreach (byte id in glowing)
            for (int c=0;c<w.chunkCount;c++)
                if (w.materials.Contains(c,id)) return true;
        return false;
    }

    // На шве одна полоса может состоять из сотен несмежных слотов. Пакуем
    // изменения до отправки и делаем один SetData на обновление освещения.
    bool Upload(bool all, out RectInt dirty)
    {
        dirty = new RectInt(0,0,w.sx,w.sz);
        if (all)
        {
            Array.Clear(pending,0,pending.Length);
            Buffer.BlockCopy(w.g,0,packed,0,packed.Length*sizeof(uint));
            cells.SetData(packed);
            return true;
        }

        var old = System.Runtime.InteropServices.MemoryMarshal.AsBytes(packed.AsSpan());
        int first = w.g.Length, last = 0;
        int x0 = w.sx, z0 = w.sz, x1 = 0, z1 = 0;
        const int size = VoxelWorld.ChunkVolume;
        for (int c=0;c<w.chunkCount;c++)
        {
            if (!pending[c]) continue;
            pending[c] = false;
            int offset = w.ChunkBase(c);
            if (offset>=old.Length) continue;
            var src = new ReadOnlySpan<byte>(w.g,offset,size);
            var dst = old.Slice(offset,size);
            if (src.SequenceEqual(dst)) continue;
            src.CopyTo(dst);
            w.ChunkCoords(c, out int cx, out _, out int cz);
            int x = cx * VoxelWorld.ChunkSize - w.MinX;
            int z = cz * VoxelWorld.ChunkSize - w.MinZ;
            x0 = Math.Min(x0,x);
            z0 = Math.Min(z0,z);
            x1 = Math.Max(x1,x + VoxelWorld.ChunkSize);
            z1 = Math.Max(z1,z + VoxelWorld.ChunkSize);
            first = Math.Min(offset,first);
            last = offset + size;
        }
        if (last == 0) return false;
        dirty = new RectInt(x0,z0,Math.Min(w.sx,x1)-x0,Math.Min(w.sz,z1)-z0);
        cells.SetData(packed,first/4,first/4,(last-first)/4);
        return true;
    }

    RectInt Expand(RectInt rect, int radius)
    {
        int x = Math.Max(0,rect.x-radius), z = Math.Max(0,rect.y-radius);
        return new RectInt(x,z,Math.Min(w.sx,rect.xMax+radius)-x,Math.Min(w.sz,rect.yMax+radius)-z);
    }

    // Seed меняет всю вертикаль под водой. За N шагов свет уходит по X/Z
    // максимум на N клеток. Ещё N нужны для чтения неизменного окружения.
    bool UsePatch(RectInt area)
    {
        if (scratchUnavailable || area.width > PatchSide || area.height > PatchSide ||
            area.width * area.height * 2 >= w.sx * w.sz) return false;
        if (!scratch)
        {
            scratch = Volume(Math.Min(PatchSide,w.sx),Math.Min(PatchSide,w.sz));
            scratchUnavailable = !scratch;
        }
        return scratch;
    }

    void Transport(int steps, RectInt dirty, bool full)
    {
        var output = Expand(dirty,steps);
        var area = Expand(output,steps);
        bool local = !full && UsePatch(area);
        if (!local) area = new RectInt(0,0,w.sx,w.sz);

        // При локальном обновлении опубликованная текстура остаётся
        // нетронутой вплоть до записи центральной области последнего шага.
        var field = (steps & 1) == 0 ? first : second;
        var src = local ? (field == first ? second : first) : first;
        var dst = local ? scratch : second;
        shader.SetInts("_Region",area.x,area.y,area.width,area.height);
        shader.SetBuffer(seed,"_Cells",cells);
        shader.SetBuffer(seed,"_Palette",table);
        shader.SetTexture(seed,"_Write",src);
        shader.Dispatch(seed,(area.width+7)/8,(area.height+7)/8,1);
        shader.SetInt("_NoEmission",HasEmitters() ? 0 : 1);
        shader.SetFloat("_Falloff",Mathf.Pow(.13f,1f/steps));
        shader.SetInt("_Publish",0);
        for (int i=0;i<steps;i++)
        {
            if (local && i == steps-1)
            {
                shader.SetInt("_Publish",1);
                shader.SetInts("_OutputRect",output.x,output.y,output.xMax,output.yMax);
                dst = field;
            }
            shader.SetTexture(spread,"_Read",src);
            shader.SetTexture(spread,"_Write",dst);
            shader.Dispatch(spread,(area.width+7)/8,(height+3)/4,(area.height+3)/4);
            (src,dst) = (dst,src);
        }
        Shader.SetGlobalTexture(Field,field);
    }

    internal bool Update(RenderOptions settings, float step, float day, float now)
    {
        dispatches = 0;
        Shader.SetGlobalVector("_LightResponse",new Vector4(step,settings.caveBrightness,settings.bounce,day));
        if (!settings.cellLight || !Allocate(settings.maxLightCells))
        {
            if (first) Dispose();
            Shader.SetGlobalVector(Grid,Vector4.zero);
            return false;
        }
        int steps = Mathf.Clamp(settings.lightSteps,1,16);
        changed |= version != w.loadVersion || steps != lastSteps;
        for (int c=0;c<w.chunkCount;c++)
            if (w.Windowed ? w.lightDirty[c] : w.chunkDirty[c])
            {
                pending[c]=changed=true;
                w.lightDirty[c]=false;
            }
        if (changed && now >= next)
        {
            if (height < w.sy && RequiredHeight() > height)
            {
                Dispose();
                if (!Allocate(settings.maxLightCells)) return false;
            }
            next = now + 1f/Mathf.Max(1,settings.updatesPerSecond);
            bool full = paletteDirty || version != w.loadVersion || steps != lastSteps;
            if (Upload(paletteDirty, out var dirty) || full)
            {
                lightOrigin = new Vector4(w.MinX*step,0,w.MinZ*step,0);
                shader.SetInts("_Slot", (w.MinX>>4)%w.ncx, (w.MinZ>>4)%w.ncz);
                if (paletteDirty) table.SetData(palette);
                shader.SetInts("_Size",w.sx,height,w.sz);
                Transport(steps,dirty,full);
                dispatches = 1+steps;
                lastSteps = steps;
                version = w.loadVersion;
                paletteDirty = false;
            }
            changed = false;
        }
        Shader.SetGlobalVector(Origin,lightOrigin);
        Shader.SetGlobalVector(Grid,new Vector4(1f/(step*w.sx),1f/(step*height),1f/(step*w.sz),1));
        return true;
    }

    internal void Dispose()
    {
        Shader.SetGlobalVector(Grid,Vector4.zero);
        Shader.SetGlobalTexture(Field,null);
        cells?.Release(); table?.Release();
        cells = table = null;
        if (first) { first.Release(); Object.Destroy(first); }
        if (second) { second.Release(); Object.Destroy(second); }
        if (scratch) { scratch.Release(); Object.Destroy(scratch); }
        first = second = scratch = null;
        packed = null;
    }
}
