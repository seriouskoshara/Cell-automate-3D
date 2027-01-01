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

    // Угли остаются красными, но освещают соседние поверхности тёплым светом.
    // Одинаковая палитра для сетки, оторвавшихся тел и режима без compute.
    internal static Color LightColor(MatDef material) =>
        material.Contact.role is SurfaceRole.Fire or SurfaceRole.Heat
            ? Color.Lerp(material.color,new Color(1f,.72f,.32f),.8f) : material.color;

    internal void Refresh(MaterialLibrary lib)
    {
        glowing.Clear();
        palette[0] = new Vector4(0,0,0,1);
        for (int i=1; i<lib.materials.Count && i<256; i++)
        {
            var m = lib.materials[i];
            if (m.glow>0) glowing.Add((byte)i);
            Color c=LightColor(m);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) c=c.linear;
            float pass = m.kind switch {
                MatKind.Gas or MatKind.Effect => 1,
                MatKind.Plant when m.passThrough => .84f,
                _ => m.transmission > 0 ? Mathf.Lerp(.6f,1,Mathf.Clamp01(m.transmission)) : 0
            };
            float power=m.glow*(m.Contact.role is SurfaceRole.Fire or SurfaceRole.Heat ? 2.4f : 1f);
            palette[i] = new Vector4(c.r*power,c.g*power,c.b*power,pass);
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
        scatter = shader.FindKernel("Scatter");
        shift = shader.FindKernel("Shift");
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
            if (w.Windowed ? NeedsLightVolume(c) : !new ReadOnlySpan<byte>(w.g,w.ChunkBase(c),VoxelWorld.ChunkVolume).SequenceEqual(empty))
                return Mathf.Min(w.sy,(c/layer+2)*VoxelWorld.ChunkSize);
        return Mathf.Min(w.sy,VoxelWorld.ChunkSize);
    }

    // Дым и пар пропускают свет как воздух. Рост такого столба не должен
    // пересоздавать обе 3D-текстуры или отключать свет по лимиту памяти.
    bool NeedsLightVolume(int chunk)
    {
        var flags=w.materials.Flags(chunk);
        if (flags==0) return false;
        if ((flags & (ChunkFlags.Solid|ChunkFlags.Plant|ChunkFlags.Powder|ChunkFlags.Liquid))!=0) return true;
        foreach (byte id in glowing)
            if (w.materials.Contains(chunk,id)) return true;
        return false;
    }

    bool HasEmitters()
    {
        if (!w.Windowed) return true;
        foreach (byte id in glowing)
            for (int c=0;c<w.chunkCount;c++)
                if (w.materials.Contains(c,id)) return true;
        return false;
    }

    // Соседние слоты отправляем одним диапазоном. Для разреженных изменений
    // пакет содержит адрес и 1024 слова на чанк. Распаковку выполняет GPU.
    readonly System.Collections.Generic.List<int> blocks = new();
    readonly System.Collections.Generic.List<RectInt> patches = new();
    ComputeBuffer delta;
    uint[] changes;
    int scatter, shift, previousX, previousZ;
    RenderTexture published;
    bool fragmented;
    int halo;

    static int Area(RectInt r) => r.width*r.height;
    void Dirty(RectInt rect)
    {
        if (fragmented || rect.width<=0 || rect.height<=0) return;
        for (int i=patches.Count-1;i>=0;i--)
        {
            var p=patches[i];
            int x=Math.Min(rect.x,p.x), z=Math.Min(rect.y,p.y);
            var union=new RectInt(x,z,Math.Max(rect.xMax,p.xMax)-x,Math.Max(rect.yMax,p.yMax)-z);
            // A dispatch reads two propagation radii outside the source.
            // Combine nearby fires only when that actually reduces texels.
            var merged=Expand(union,halo);
            if(Math.Min(merged.width,merged.height)>PatchSide ||
                Area(merged)>Area(Expand(rect,halo))+Area(Expand(p,halo)))continue;
            patches.RemoveAt(i);
            rect=union;
            i=patches.Count;
        }
        patches.Add(rect);
        fragmented=patches.Count>24;
    }

    bool Upload(bool all)
    {
        const int size=VoxelWorld.ChunkVolume, words=size/4;
        if (all)
        {
            Array.Clear(pending,0,pending.Length);
            Buffer.BlockCopy(w.g,0,packed,0,packed.Length*sizeof(uint));
            cells.SetData(packed);
            PerfStats.lightBytes+=packed.Length*4;
            return true;
        }

        blocks.Clear();
        var old=System.Runtime.InteropServices.MemoryMarshal.AsBytes(packed.AsSpan());
        for (int c=0;c<w.chunkCount;c++)
        {
            if (!pending[c]) continue;
            pending[c]=false;
            int offset=w.ChunkBase(c);
            if (offset>=old.Length) continue;
            var src=new ReadOnlySpan<byte>(w.g,offset,size);
            var dst=old.Slice(offset,size);
            if (src.SequenceEqual(dst)) continue;
            // Смена ID без изменения излучения и прозрачности не требует
            // пересчёта столбца. При смене палитры загружается весь снимок.
            int i=0;
            while (i<size && (src[i]==dst[i] || palette[src[i]].Equals(palette[dst[i]]))) i++;
            if (i==size) continue;
            // Keep the 4 KiB upload aligned, but restrict propagation to the
            // XZ footprint of changed light sources / transmission.
            const int mask=VoxelWorld.ChunkMask;
            int minX=mask,minZ=mask,maxX=0,maxZ=0;
            for(;i<size;i++)
            {
                if(src[i]==dst[i] || palette[src[i]].Equals(palette[dst[i]]))continue;
                int lx=i&mask,lz=(i>>VoxelWorld.ChunkBits)&mask;
                minX=Math.Min(minX,lx);minZ=Math.Min(minZ,lz);
                maxX=Math.Max(maxX,lx);maxZ=Math.Max(maxZ,lz);
                if(minX==0 && minZ==0 && maxX==mask && maxZ==mask)break;
            }
            src.CopyTo(dst);
            blocks.Add(offset/4);
            w.ChunkCoords(c,out int cx,out _,out int cz);
            int x=cx*VoxelWorld.ChunkSize-w.MinX, z=cz*VoxelWorld.ChunkSize-w.MinZ;
            Dirty(new RectInt(x+minX,z+minZ,maxX-minX+1,maxZ-minZ+1));
        }
        if (blocks.Count==0) return false;
        int firstWord=blocks[0], span=blocks[blocks.Count-1]+words-firstWord;
        if (span<=blocks.Count*words+words)
        {
            cells.SetData(packed,firstWord,firstWord,span);
            PerfStats.lightBytes+=span*4;
        }
        else
        {
            // Ограничиваем временный буфер, при плотных изменениях быстрее прямая копия.
            if (blocks.Count*words*2>=packed.Length)
            {
                cells.SetData(packed);
                PerfStats.lightBytes+=packed.Length*4;
                return true;
            }
            int batch=Math.Min(512,Mathf.NextPowerOfTwo(blocks.Count));
            if (changes==null || changes.Length<batch*(words+1))
            {
                delta?.Release();
                changes=new uint[batch*(words+1)];
                delta=new ComputeBuffer(changes.Length,4);
            }
            shader.SetBuffer(scatter,"_Delta",delta);
            shader.SetBuffer(scatter,"_Destination",cells);
            for (int start=0;start<blocks.Count;start+=batch)
            {
                int count=Math.Min(batch,blocks.Count-start);
                for (int k=0;k<count;k++)
                {
                    int target=k*(words+1), source=blocks[start+k];
                    changes[target]=(uint)source;
                    Array.Copy(packed,source,changes,target+1,words);
                }
                delta.SetData(changes,0,0,count*(words+1));
                shader.Dispatch(scatter,count,1,1);
                dispatches++;
                PerfStats.lightBytes+=count*(words+1)*4;
            }
        }
        return true;
    }

    RectInt Expand(RectInt rect, int radius)
    {
        int x = Math.Max(0,rect.x-radius), z = Math.Max(0,rect.y-radius);
        return new RectInt(x,z,Math.Min(w.sx,rect.xMax+radius)-x,Math.Min(w.sz,rect.yMax+radius)-z);
    }

    // Переносим только перекрытие, полосы по обоим краям считаем заново.
    // Два радиуса нужны для области записи и неизменного окружения.
    bool LocalRegions(int steps,int dx,int dz)
    {
        int x=Math.Abs(dx), z=Math.Abs(dz);
        if (!published || scratchUnavailable || x>=w.sx || z>=w.sz) return false;
        if (x>0)
        {
            Dirty(new RectInt(0,0,dx<0?x:1,w.sz));
            Dirty(new RectInt(w.sx-(dx>0?x:1),0,dx>0?x:1,w.sz));
        }
        if (z>0)
        {
            Dirty(new RectInt(0,0,w.sx,dz<0?z:1));
            Dirty(new RectInt(0,w.sz-(dz>0?z:1),w.sx,dz>0?z:1));
        }
        if (fragmented || patches.Count==0) return false;
        int cost=(x+z>0 ? w.sx*w.sz/(steps+1) : 0);
        foreach (var rect in patches)
        {
            var area=Expand(rect,steps*2);
            if (Math.Min(area.width,area.height)>PatchSide) return false;
            cost+=Area(area);
        }
        if (cost*5>=w.sx*w.sz*4) return false;
        if (!scratch)
        {
            scratch=Volume(Math.Max(w.sx,w.sz),Math.Min(PatchSide,Math.Min(w.sx,w.sz)));
            scratchUnavailable=!scratch;
        }
        return scratch;
    }

    void Transport(int steps,bool full)
    {
        int dx=w.MinX-previousX, dz=w.MinZ-previousZ;
        bool local=!full && LocalRegions(steps,dx,dz);
        if (local && (dx!=0 || dz!=0))
        {
            var target=published==first ? second : first;
            shader.SetInts("_Shift",dx,dz);
            shader.SetTexture(shift,"_Read",published);
            shader.SetTexture(shift,"_Write",target);
            shader.Dispatch(shift,(w.sx+7)/8,(height+3)/4,(w.sz+3)/4);
            dispatches++;
            published=target;
        }
        shader.SetBuffer(seed,"_Cells",cells);
        shader.SetBuffer(seed,"_Palette",table);
        shader.SetInt("_NoEmission",HasEmitters() ? 0 : 1);
        shader.SetFloat("_Falloff",Mathf.Pow(.13f,1f/steps));
        if (local)
        {
            foreach (var rect in patches) Region(rect,steps,true);
            PerfStats.lightPatches+=patches.Count;
        }
        else
        {
            Region(new RectInt(0,0,w.sx,w.sz),steps,false);
            PerfStats.lightFull++;
        }
        previousX=w.MinX;
        previousZ=w.MinZ;
        Shader.SetGlobalTexture(Field,published);
    }

    void Region(RectInt dirty,int steps,bool local)
    {
        var output=Expand(dirty,steps);
        var area=Expand(output,steps);
        // Длинная сторона полосы всегда по X временной текстуры.
        bool swap=local && area.width<area.height;
        // Основные текстуры могут быть прямоугольными. При транспонировании
        // координаты основной текстуры остаются в ориентации мира.
        var src=local ? (published==first ? second : first) : first;
        var dst=local ? scratch : second;
        shader.SetInts("_Region",area.x,area.y,area.width,area.height);
        shader.SetTexture(seed,"_Write",src);
        shader.Dispatch(seed,(area.width+7)/8,(area.height+7)/8,1);
        shader.SetInts("_OutputRect",output.x,output.y,output.xMax,output.yMax);
        for (int i=0;i<steps;i++)
        {
            bool publish=local && i==steps-1;
            if (publish) dst=published;
            shader.SetInt("_Publish",publish?1:0);
            shader.SetInt("_SwapRead",swap && src==scratch?1:0);
            shader.SetInt("_SwapWrite",swap && dst==scratch?1:0);
            shader.SetTexture(spread,"_Read",src);
            shader.SetTexture(spread,"_Write",dst);
            shader.Dispatch(spread,(area.width+7)/8,(height+3)/4,(area.height+3)/4);
            (src,dst)=(dst,src);
        }
        published=src;
        dispatches+=1+steps;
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
            if (w.Windowed ? w.lightDirty[c] : w.chunkDirty[c] || w.plumeDirty[c])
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
            bool full = paletteDirty || steps != lastSteps || (!w.Windowed && version != w.loadVersion);
            halo=2*steps;
            patches.Clear();
            fragmented=false;
            if (Upload(paletteDirty) || full || previousX!=w.MinX || previousZ!=w.MinZ)
            {
                lightOrigin = new Vector4(w.MinX*step,0,w.MinZ*step,0);
                shader.SetInts("_Slot", (w.MinX>>4)%w.ncx, (w.MinZ>>4)%w.ncz);
                if (paletteDirty) table.SetData(palette);
                shader.SetInts("_Size",w.sx,height,w.sz);
                Transport(steps,full);
                lastSteps = steps;
                version = w.loadVersion;
                paletteDirty = false;
            }
            version=w.loadVersion;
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
        delta?.Release();
        delta=null;
        changes=null;
        published=null;
        cells = table = null;
        if (first) { first.Release(); Object.Destroy(first); }
        if (second) { second.Release(); Object.Destroy(second); }
        if (scratch) { scratch.Release(); Object.Destroy(scratch); }
        first = second = scratch = null;
        packed = null;
    }
}
