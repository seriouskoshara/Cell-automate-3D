using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public partial class VoxelRenderer
{
    // Одинаковая раскладка с VoxelCull.compute. Геометрия чанка хранится в мировых
    // координатах, тела — в локальных. Меняющееся положение передаётся отдельно.
    internal struct GpuCell
    {
        public Vector4 position, wear, surface;
    }

    struct GpuWork
    {
        public int first, count, transform, lod;
    }

    sealed class GpuPage
    {
        public int revision=-1, offset, capacity, count, lastSeen, grassCount;
        public readonly List<(int material,int count)> groups=new();
        public bool eligible;
    }

    sealed partial class GpuBatch
    {
        const int Threads=128, Slots=512;
        readonly VoxelRenderer owner;
        readonly bool bodies;
        readonly ComputeShader shader;
        readonly int kernel, shadowKernel, copyKernel;
        readonly Dictionary<object,GpuPage> pages=new();
        readonly List<object> expired=new();
        readonly Dictionary<int,Stack<int>> free=new();
        readonly List<GpuWork> work=new();
        readonly List<Matrix4x4> transforms=new();
        readonly List<(int source,int target,int count)> dirty=new();
        readonly int[] totals=new int[Slots], offsets=new int[Slots], histogram=new int[256];
        readonly uint[] commands=new uint[Slots*5];
        readonly Vector4[] planes=new Vector4[6];
        readonly MaterialPropertyBlock props=new();
        // Reserve can resize source. Finish reserving pages before any worker
        // writes its disjoint range, and join all writers before Upload.
        readonly List<(Matrix4x4[] matrices,Vector4[] wear,int start,int count,int key,bool grass)> ranges=new();
        System.Action<int> packRange;
        GpuCell[] source=System.Array.Empty<GpuCell>();
        GraphicsBuffer cells, jobs, matrices, visible, starts, args, counters, colors, grassContacts;
        readonly GrassPressure.GpuHistory grass = new();
        int frame, used, submitted, written;
        Bounds bounds;

        public GpuBatch(VoxelRenderer owner,bool bodies,ComputeShader shader)
        {
            this.owner=owner;
            this.bodies=bodies;
            this.shader=shader;
            kernel=shader.FindKernel("Cull");
            shadowKernel=shader.FindKernel("ShadowArgs");
            copyKernel=shader.FindKernel("CopyCells");
        }

        public void ClearGrass() => grass.Clear();

        public void Begin(float elapsed=0)
        {
            if (!bodies)
            {
                if (owner.grassId>=0 && owner.parting[owner.grassId]>0)
                    grass.Begin(owner.contacts,elapsed,owner.settings.grassRecovery,owner.w,owner.voxelSize);
                else grass.Clear();
            }
            frame++;
            submitted=written=0;
            work.Clear();
            transforms.Clear();
            transforms.Add(Matrix4x4.identity);
            dirty.Clear();
            ranges.Clear();
            System.Array.Clear(totals,0,Slots);
            // Объекты, вышедшие из окна, не удерживают страницы навсегда.
            if ((frame&31)!=0) return;
            foreach (var pair in pages)
                if (frame-pair.Value.lastSeen>32) expired.Add(pair.Key);
            foreach (var key in expired) { Release(pages[key]); pages.Remove(key); }
            expired.Clear();
        }

        GpuPage Page(object key)
        {
            if (!pages.TryGetValue(key,out var p)) pages.Add(key,p=new GpuPage());
            p.lastSeen=frame;
            return p;
        }

        void Release(GpuPage page)
        {
            if (page.capacity==0) return;
            if (!free.TryGetValue(page.capacity,out var list)) free.Add(page.capacity,list=new Stack<int>());
            list.Push(page.offset);
            page.capacity=0;
        }

        // На CPU храним только изменённые экземпляры текущего кадра.
        // Для отрисовки страница сохраняет постоянный адрес на GPU.
        int Reserve(GpuPage page,int count)
        {
            if (count>page.capacity)
            {
                Release(page);
                int capacity=page.capacity=Mathf.NextPowerOfTwo(count);
                if (free.TryGetValue(capacity,out var stack) && stack.Count>0) page.offset=stack.Pop();
                else
                {
                    page.offset=used;
                    used+=capacity;
                }
            }
            page.groups.Clear();
            page.count=count;
            int first=written;
            written+=count;
            if(source.Length<written) System.Array.Resize(ref source,Mathf.NextPowerOfTwo(written));
            if(count>0) dirty.Add((first,page.offset,count));
            return first;
        }

        public void Chunk(int chunk,Bounds box,bool near,bool onlyShadow)
        {
            if (onlyShadow && owner.mergeShadows) return;
            var cache=owner.cc[chunk];
            var page=Page(cache);
            if (page.revision!=cache.revision)
            {
                int count=0;
                page.grassCount=0;
                foreach (int k in cache.keys)
                {
                    if (!owner.GridOnGpu(cache,k)) continue;
                    count+=cache.c[k];
                    if (k/S==owner.grassId) page.grassCount+=cache.c[k];
                }
                int firstCell=Reserve(page,count);
                // Стебли в конце страницы. Для них всегда нужен обычный куб,
                // независимо от скругления соседних блоков.
                int j=firstCell, blade=firstCell+count-page.grassCount;
                foreach (int k in cache.keys)
                {
                    if (!owner.GridOnGpu(cache,k)) continue;
                    var wear=cache.wear?[k];
                    bool isGrass=k/S==owner.grassId;
                    if (!isGrass) page.groups.Add((k/S,cache.c[k]));
                    int n=cache.c[k];
                    if(n==0)continue;
                    ranges.Add((cache.a[k],wear,isGrass ? blade : j,n,k,isGrass));
                    if(isGrass)blade+=n;else j+=n;
                }
                page.revision=cache.revision;
            }
            int solid=page.count-page.grassCount;
            if (solid>0) Submit(page,box,0,near ? 1 : 0,cache.deform?chunk:-1);
            if (onlyShadow || page.grassCount==0) return;

            int first=grass.selected.Count;
            grass.Select(chunk,box,owner.voxelSize);
            // lod >= 3 обозначает траву. Вместо индекса матрицы передаём
            // начало списка контактов, а в lod кодируем его длину.
            totals[owner.grassId*2]+=page.grassCount;
            box.Expand(owner.voxelSize);
            AddWork(page.offset+solid,page.grassCount,box,first,3+grass.selected.Count-first);
        }

        public bool Body(List<BodyVoxel> surface,int revision,Matrix4x4 matrix,Bounds box,float step,byte[] damage)
        {
            var page=Page(surface);
            if (page.revision!=revision)
            {
                page.revision=revision;
                page.eligible=true;
                foreach (var v in surface)
                    if (!owner.fullBlock[v.material] || owner.emission[v.material].w>0)
                    { page.eligible=false; break; }
                if (!page.eligible) return false;
                int j=Reserve(page,surface.Count);
                foreach (var v in surface)
                {
                    int id=v.material;
                    float a=damage!=null && v.index<damage.Length ? damage[v.index]/255f : 0;
                    source[j++]=new GpuCell {
                        position=new Vector4(v.center.x,v.center.y,v.center.z,step),
                        wear=new Vector4(a,a,PixelMask(v.joined,v.noise),-v.finish),
                        surface=new Vector4(id,v.noise,owner.reg.vari[id],0) };
                    histogram[id]++;
                }
                for (int id=1;id<histogram.Length;id++)
                {
                    if (histogram[id]==0) continue;
                    page.groups.Add((id,histogram[id]));
                    histogram[id]=0;
                }
            }
            if (!page.eligible) return false;
            if (page.count>0)
            {
                Submit(page,box,transforms.Count,owner.joinBlocks ? 2 : 0);
                transforms.Add(matrix);
            }
            return true;
        }

        void Submit(GpuPage page,Bounds box,int matrix,int lod,int deformChunk=-1)
        {
            // The page keeps its original order. Split the work only around
            // material runs that will be drawn with deformed CPU matrices.
            int first=page.offset, end=first;
            foreach (var group in page.groups)
            {
                if(deformChunk>=0 && owner.waveFrame.AffectsMaterial(deformChunk,group.material))
                {
                    if(end>first)AddWork(first,end-first,box,matrix,lod);
                    end+=group.count;
                    first=end;
                    continue;
                }
                int slot=group.material*2;
                if (lod!=1) totals[slot]+=group.count;
                if (lod!=0) totals[slot+1]+=group.count;
                end+=group.count;
            }
            if(end>first)AddWork(first,end-first,box,matrix,lod);
        }

        void AddWork(int offset,int count,Bounds box,int matrix,int lod)
        {
            if (submitted==0) bounds=box;
            else bounds.Encapsulate(box);
            submitted+=count;
            for (int j=0;j<count;j+=Threads)
                work.Add(new GpuWork { first=offset+j, count=Mathf.Min(Threads,count-j),
                    transform=matrix,lod=lod });
        }

        static bool Grow(ref GraphicsBuffer buffer,int count,int stride)
        {
            if (buffer!=null && buffer.count>=count) return false;
            buffer?.Dispose();
            buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.NextPowerOfTwo(count),stride);
            return true;
        }

        void UploadCells()
        {
            if (cells==null || cells.count<used)
            {
                var old=cells;
                cells=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.NextPowerOfTwo(used),48);
                if(old!=null)
                {
                    // У исходного и нового буферов разный размер. Переносим
                    // старые страницы на видеокарте, затем накладываем правки.
                    shader.SetBuffer(copyKernel,"_Cells",old);
                    shader.SetBuffer(copyKernel,"_Visible",cells);
                    shader.SetInt("_CopyCount",old.count);
                    const int batch=65535*Threads;
                    for(int first=0;first<old.count;first+=batch)
                    {
                        shader.SetInt("_First",first);
                        int n=Mathf.Min(batch,old.count-first);
                        shader.Dispatch(copyKernel,(n+Threads-1)/Threads,1,1);
                    }
                    old.Dispose();
                }
            }
            foreach (var range in dirty)
                cells.SetData(source,range.source,range.target,range.count);
            PerfStats.gpuUploadBytes+=written*48L;
        }

        void Upload()
        {
            UploadCells();
            if (colors==null)
            {
                var tints=new Vector4[owner.palette.Length];
                bool linear=QualitySettings.activeColorSpace==ColorSpace.Linear;
                for (int k=0;k<tints.Length;k++)
                {
                    Color tint=owner.palette[k];
                    tints[k]=linear ? tint.linear : tint;
                }
                colors=new GraphicsBuffer(GraphicsBuffer.Target.Structured,tints.Length,16);
                colors.SetData(tints);
            }
            Grow(ref jobs,work.Count,16);
            Grow(ref matrices,transforms.Count,64);
            jobs.SetData(work);
            matrices.SetData(transforms);
            Grow(ref grassContacts,Mathf.Max(1,grass.selected.Count),64);
            if (grass.selected.Count>0) grassContacts.SetData(grass.selected);
            int capacity=0;
            for (int k=0;k<Slots;k++)
            {
                if (totals[k]==0) continue;
                offsets[k]=capacity;
                capacity+=totals[k];
                var mesh=(k&1)==0 ? owner.cube : owner.rounded;
                commands[k*5]=mesh.GetIndexCount(0);
                commands[k*5+1]=0;
                commands[k*5+2]=mesh.GetIndexStart(0);
                commands[k*5+3]=mesh.GetBaseVertex(0);
            }
            Grow(ref visible,capacity,48);
            Grow(ref starts,Slots,4);
            starts.SetData(offsets);
            // D3D11 не позволяет привязать буфер косвенных команд как Raw UAV.
            // Записываем счётчики в обычный буфер и копируем команды на самой видеокарте.
            counters??=new GraphicsBuffer(GraphicsBuffer.Target.Structured|GraphicsBuffer.Target.CopySource,2*commands.Length,4);
            args??=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments|GraphicsBuffer.Target.CopyDestination,2*Slots,20);
            counters.SetData(commands);
        }

        void PackRange(int index)
        {
            var (matrices,wear,start,count,key,grass)=ranges[index];
            var surface=new Vector4(key/S,key%S,0,0);
            for (int i=0;i<count;i++)
            {
                ref var m=ref matrices[i];
                if(grass)surface.w=-m.m11;
                source[start+i]=new GpuCell {
                    position=new Vector4(m.m03,m.m13,m.m23,m.m00),
                    wear=wear!=null && i<wear.Length ? wear[i] : default,
                    surface=surface };
            }
        }

        public void Draw()
        {
            if (submitted==0) return;
            int workers=written>=8192 && ranges.Count>=4 && owner.parallelRebuild
                ? ParallelSwitch.FrameWorkers(owner.rebuildThreads>0 ? owner.rebuildThreads : Mathf.Min(8,System.Environment.ProcessorCount)) : 1;
            if(workers>1)
            {
                PerfStats.batchedCells+=written;
                owner.popt.MaxDegreeOfParallelism=workers;
                System.Threading.Tasks.Parallel.For(0,ranges.Count,owner.popt,packRange??=PackRange);
            }
            else for(int i=0;i<ranges.Count;i++)PackRange(i);
            long start=PerfStats.Now();
            Upload();
            bool cast=owner.shadows && (bodies || !owner.mergeShadows);
            for (int i=0;i<6;i++)
            {
                var p=owner.planes[i];
                planes[i]=new Vector4(p.normal.x,p.normal.y,p.normal.z,p.distance);
            }
            shader.SetVectorArray("_Planes",planes);
            shader.SetInt("_Cull",owner.visibilityCount>=0 ? 1 : 0);
            shader.SetVector("_Sweep",cast ? owner.visibilitySweep : Vector3.zero);
            shader.SetVector("_Eye",owner.eye);
            shader.SetVector("_Params",new Vector4(owner.voxelSize,owner.w.sy,owner.heightShade,
                owner.settings.roundDistance*owner.settings.roundDistance));
            shader.SetFloat("_GrassStrength",owner.grassId>=0 ? owner.parting[owner.grassId] : 0);
            shader.SetBuffer(kernel,"_GrassContacts",grassContacts);
            shader.SetBuffer(kernel,"_Cells",cells);
            shader.SetBuffer(kernel,"_Work",jobs);
            shader.SetBuffer(kernel,"_Transforms",matrices);
            shader.SetBuffer(kernel,"_Starts",starts);
            shader.SetBuffer(kernel,"_Visible",visible);
            shader.SetBuffer(kernel,"_Args",counters);
            for (int from=0;from<work.Count;from+=65535)
            {
                shader.SetInt("_First",from);
                shader.Dispatch(kernel,Mathf.Min(65535,work.Count-from),1,1);
            }
            bool simple=cast && owner.joinBlocks && owner.settings.simpleRoundedShadows;
            if (simple)
            {
                shader.SetBuffer(shadowKernel,"_Args",counters);
                shader.SetInt("_CubeIndices",(int)owner.cube.GetIndexCount(0));
                shader.Dispatch(shadowKernel,4,1,1);
            }
            Graphics.CopyBuffer(counters,args);
            props.SetBuffer("_VisibleCells",visible);
            props.SetBuffer("_CellTransforms",matrices);
            props.SetBuffer("_CellTints",colors);
            for (int k=0;k<Slots;k++)
            {
                if (totals[k]==0) continue;
                bool near=(k&1)!=0;
                props.SetInt("_FirstCell",offsets[k]);
                props.SetFloat("_JoinRadius",near ? owner.lastRadius : 0);
                var rp=new RenderParams(owner.mats[k/2*S]) {
                    worldBounds=bounds, matProps=props, receiveShadows=owner.shadows,
                    shadowCastingMode=cast && k/2!=owner.grassId ? ShadowCastingMode.On : ShadowCastingMode.Off };
                if (near && simple)
                {
                    rp.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
                    Graphics.RenderMeshIndirect(rp,owner.cube,args,1,k+Slots);
                    rp.shadowCastingMode=ShadowCastingMode.Off;
                }
                Graphics.RenderMeshIndirect(rp,near ? owner.rounded : owner.cube,args,1,k);
                if (near && !bodies) owner.curved+=totals[k];
            }
            owner.drawn+=submitted;
            PerfStats.cubes+=submitted;
            PerfStats.gpuInstances+=submitted;
            PerfStats.flushTicks+=PerfStats.Now()-start;
        }

        public void Dispose()
        {
            cells?.Dispose(); jobs?.Dispose(); matrices?.Dispose(); visible?.Dispose();
            starts?.Dispose(); args?.Dispose(); counters?.Dispose(); colors?.Dispose(); grassContacts?.Dispose();
        }
    }

    GpuBatch gridBatch, bodyBatch;
    bool gpuUnavailable;

    void ReleaseGpu()
    {
        gridBatch?.Dispose();
        bodyBatch?.Dispose();
        gridBatch=bodyBatch=null;
    }

    void BeginGpu(float elapsed)
    {
        if (settings==null || !settings.gpuInstances)
        {
            if (gridBatch!=null) ReleaseGpu();
            return;
        }
        if (gpuUnavailable) return;
        if (gridBatch==null)
        {
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing ||
                !SystemInfo.supportsIndirectArgumentsBuffer || GraphicsBuffer.IndirectDrawIndexedArgs.size!=20 ||
                SystemInfo.graphicsShaderLevel<45) { gpuUnavailable=true; return; }
            var shader=Resources.Load<ComputeShader>("VoxelCull");
            if (!shader || !shader.HasKernel("Cull") || !shader.HasKernel("CopyCells")) { gpuUnavailable=true; return; }
            gridBatch=new GpuBatch(this,false,shader);
            bodyBatch=new GpuBatch(this,true,shader);
        }
        gridBatch.Begin(elapsed);
        bodyBatch.Begin();
    }

    bool GridOnGpu(ChunkCache cache,int k) =>
        gridBatch!=null && (fullBlock[k/S] || k/S==grassId) && !(cache.special?.Contains(k)??false);

    internal bool BodyVisible(Bounds bounds)
    {
        return visibilityCount<0 || InView(chunkPlanes,planes,bounds,visibilitySweep,voxelSize,out _,shadowInset);
    }
}
