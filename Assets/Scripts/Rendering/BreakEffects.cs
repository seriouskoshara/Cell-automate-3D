using UnityEngine;

// The simulation only queues cell coordinates. No Unity resources or physical RNG in that path.
public partial class FreeParticles
{
    readonly Vector3[] broken = new Vector3[512];
    readonly byte[] brokenMaterials=new byte[512];
    int breaks;

    internal void RecordBreak(Vector3 cell,byte material)
    {
        if (breaks>=broken.Length) return;
        brokenMaterials[breaks]=material;
        broken[breaks++]=cell;
    }

    internal void RecordBreak(int index,byte previous=0)
    {
        w.Coords(index,out int x,out int y,out int z);
        RecordBreak(new Vector3(x+.5f,y+.5f,z+.5f),previous!=0?previous:w.g[index]);
        for (int d=0;d<6;d++)
        {
            int a=x+Dirs.NX[d], b=y+Dirs.NY[d], c=z+Dirs.NZ[d];
            if (!w.In(a,b,c)) continue;
            int j=w.Idx(a,b,c);
            byte id=w.g[j];
            if (id == 0 || id >= reg.n || reg.kind[id] != MatKind.Solid) continue;
            charred[j]=id;
            w.chunkDirty[w.ChunkOf(j)]=true;
        }
    }

    internal Vector4 Wear(int i,byte id)
    {
        float damage = dmgMat[i] == id ? dmg[i]/255f : 0;
        return new Vector4(damage,charred[i] == id ? 1 : damage,0,0);
    }

    internal void DrainDust(BreakDust dust)
    {
        w.sound?.Debris(broken,brokenMaterials,breaks);
        for (int i=0;i<breaks;i++) dust.Add(broken[i]);
        breaks=0;
    }
}

internal sealed class BreakDust
{
    struct Puff { public Vector3 start, velocity; public float age; }
    readonly Puff[] puffs = new Puff[500];
    readonly Matrix4x4[] matrices = new Matrix4x4[500];
    int count, serial, limit;
    Material material;
    GraphicsBuffer puffBuffer, identity, white;
    VoxelRenderer.GpuCell[] data;
    MaterialPropertyBlock props;

    void DrawDust(Mesh cube,float size,RenderOptions options)
    {
        if (puffBuffer==null)
        {
            data=new VoxelRenderer.GpuCell[puffs.Length];
            puffBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,data.Length,48);
            identity=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,64);
            identity.SetData(new[]{Matrix4x4.identity});
            white=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,16);
            white.SetData(new[]{Vector4.one});
            props=new MaterialPropertyBlock();
            props.SetBuffer("_VisibleCells",puffBuffer);
            props.SetBuffer("_CellTransforms",identity);
            props.SetBuffer("_CellTints",white);
        }
        var bounds=new Bounds(puffs[0].start*size,Vector3.zero);
        for (int i=0;i<count;i++)
        {
            ref var puff=ref puffs[i];
            bounds.Encapsulate(puff.start*size);
            data[i]=new VoxelRenderer.GpuCell {
                position=new Vector4(puff.start.x,puff.start.y,puff.start.z,puff.age),
                wear=new Vector4(puff.velocity.x,puff.velocity.y,puff.velocity.z,options.dustSize),
                surface=new Vector4(0,0,size,Mathf.Max(.1f,options.dustSeconds)) };
        }
        bounds.Expand(size*(4+options.dustSize*2));
        puffBuffer.SetData(data,0,0,count);
        var rp=new RenderParams(material) { worldBounds=bounds, matProps=props,
            shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off };
        Graphics.RenderMeshPrimitives(rp,cube,0,count);
    }

    internal void Add(Vector3 position)
    {
        if (count >= limit) return;
        float angle = ++serial * 2.39996f;
        puffs[count++] = new Puff { start=position,
            velocity=new Vector3(Mathf.Cos(angle),1.1f+.4f*Mathf.Sin(angle*3),Mathf.Sin(angle)) };
    }

    public void Render(FreeParticles fp, RenderOptions options, Mesh cube, float size)
    {
        limit = Mathf.Clamp(options.dustLimit,0,puffs.Length);
        count = Mathf.Min(limit,count);
        fp?.DrainDust(this);
        if (count == 0) return;
        if (!material)
        {
            material = new Material(Resources.Load<Shader>("VoxelLiquid")) {enableInstancing=true,renderQueue=3060};
            material.EnableKeyword("_CELL_GAS");
            material.SetFloat("_WriteDepth",0);
            material.SetShaderPassEnabled("ShadowCaster",false);
        }
        material.SetColor("_BaseColor",options.dustColor);
        material.SetFloat("_Transmission",1-options.dustDensity);
        bool gpu=options.gpuInstances && SystemInfo.supportsComputeShaders &&
            SystemInfo.graphicsShaderLevel>=45 && SystemInfo.supportsInstancing;
        int n=0;
        for (int i=count-1;i>=0;i--)
        {
            var p=puffs[i];
            p.age+=Time.deltaTime;
            float t=p.age/Mathf.Max(.1f,options.dustSeconds);
            if (t>=1) { puffs[i]=puffs[--count]; continue; }
            puffs[i]=p;
            if (gpu) continue;
            float r=size*options.dustSize*(.5f+Mathf.Sqrt(t))*Mathf.SmoothStep(1,0,t);
            matrices[n++]=Matrix4x4.TRS((p.start+p.velocity*(1-Mathf.Exp(-3*t)))*size,Quaternion.identity,Vector3.one*Mathf.Max(.001f,r));
        }
        if (gpu && count>0) DrawDust(cube,size,options);
        if (n>0) Graphics.RenderMeshInstanced(new RenderParams(material) {shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off},cube,0,matrices,n);
    }

    internal void Clear() => count=0;
    internal void Dispose()
    {
        puffBuffer?.Dispose(); identity?.Dispose(); white?.Dispose();
        puffBuffer=identity=white=null;
        if (material) Object.Destroy(material);
    }
}
