using UnityEngine;
using UnityEngine.Rendering;

// Only called before the simulation starts. The GPU gets its own packed snapshot.
internal sealed class GridLighting
{
    readonly VoxelWorld w;
    readonly Vector4[] palette = new Vector4[256];
    ComputeShader shader;
    ComputeBuffer cells, table;
    RenderTexture first, second;
    uint[] packed;
    int seed, spread, lastSteps, version = -1;
    float next;
    bool changed = true, paletteDirty = true, unavailable;
    static readonly int Grid = Shader.PropertyToID("_GridLight");
    static readonly int Field = Shader.PropertyToID("_WorldIrradiance");
    public int dispatches { get; private set; }

    internal GridLighting(VoxelWorld world) { w = world; }

    internal void Refresh(MaterialLibrary lib)
    {
        palette[0] = new Vector4(0,0,0,1);
        for (int i=1; i<lib.materials.Count && i<256; i++)
        {
            var m = lib.materials[i];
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

    RenderTexture Volume()
    {
        var t = new RenderTexture(w.sx,w.sy,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = w.sz, enableRandomWrite = true,
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Cell lighting"
        };
        if (t.Create()) return t;
        Object.Destroy(t);
        return null;
    }

    bool Allocate()
    {
        if (first) return true;
        if (unavailable) return false;
        shader = Resources.Load<ComputeShader>("CellTransport");
        if (!shader || !SystemInfo.supportsComputeShaders || !SystemInfo.supports3DTextures ||
            !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf) ||
            Mathf.Max(w.sx,Mathf.Max(w.sy,w.sz)) > SystemInfo.maxTexture3DSize || (long)w.sx*w.sy*w.sz > 16777216 ||
            !(first = Volume()) || !(second = Volume()))
        {
            Dispose();
            unavailable = true;
            Debug.LogWarning("Cell lighting unavailable. Using point lights.");
            return false;
        }
        seed = shader.FindKernel("Seed");
        spread = shader.FindKernel("Spread");
        packed = new uint[w.g.Length / 4];
        cells = new ComputeBuffer(packed.Length,4);
        table = new ComputeBuffer(256,16);
        changed = paletteDirty = true;
        next = 0;
        return true;
    }

    internal bool Update(RenderOptions settings, float step, float day)
    {
        dispatches = 0;
        Shader.SetGlobalVector("_LightResponse",new Vector4(step,settings.caveBrightness,settings.bounce,day));
        if (!settings.cellLight || !Allocate())
        {
            if (first) Dispose();
            Shader.SetGlobalVector(Grid,Vector4.zero);
            return false;
        }
        int steps = Mathf.Clamp(settings.lightSteps,1,16);
        changed |= version != w.loadVersion || steps != lastSteps;
        if (!changed)
            for (int c=0;c<w.chunkCount;c++)
                if (w.chunkDirty[c] && w.chunkLoaded[c]) { changed = true; break; }
        if (changed && Time.unscaledTime >= next)
        {
            next = Time.unscaledTime + 1f/Mathf.Max(1,settings.updatesPerSecond);
            bool upload = paletteDirty || version != w.loadVersion || steps != lastSteps;
            if (!upload)
            {
                var old = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new System.Span<uint>(packed));
                upload = !System.MemoryExtensions.SequenceEqual<byte>(old,w.g);
            }
            if (upload)
            {
                System.Buffer.BlockCopy(w.g,0,packed,0,w.g.Length);
                cells.SetData(packed);
                if (paletteDirty) table.SetData(palette);
                shader.SetInts("_Size",w.sx,w.sy,w.sz);
                shader.SetBuffer(seed,"_Cells",cells);
                shader.SetBuffer(seed,"_Palette",table);
                shader.SetTexture(seed,"_Write",first);
                shader.Dispatch(seed,(w.sx+7)/8,(w.sz+7)/8,1);
                shader.SetFloat("_Falloff",Mathf.Pow(.13f,1f/steps));
                var src = first;
                var dst = second;
                for (int i=0;i<steps;i++)
                {
                    shader.SetTexture(spread,"_Read",src);
                    shader.SetTexture(spread,"_Write",dst);
                    shader.Dispatch(spread,(w.sx+7)/8,(w.sy+3)/4,(w.sz+3)/4);
                    (src,dst) = (dst,src);
                }
                Shader.SetGlobalTexture(Field,src);
                dispatches = 1+steps;
                lastSteps = steps;
                version = w.loadVersion;
                paletteDirty = false;
            }
            changed = false;
        }
        Shader.SetGlobalVector(Grid,new Vector4(1f/(step*w.sx),1f/(step*w.sy),1f/(step*w.sz),1));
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
        first = second = null;
        packed = null;
    }
}
