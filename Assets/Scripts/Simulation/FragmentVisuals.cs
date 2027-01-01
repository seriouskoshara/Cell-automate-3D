using UnityEngine;
using UnityEngine.Rendering;

public partial class FreeParticles
{
    // Симуляция создаёт только метку. Библиотека и графика используются на главном потоке.
    struct FragmentVisual
    {
        public uint seed;
        public bool scattered, touchedActor, shard, fromMuzzle, bleeding;
        public float? shotDamage, elasticity;
        public float coating,shotPower;
        public Color32 light;
        public bool payload,contact,broken,collapse;
        public int detail;
        public bool represented=>detail!=0;
        public Vector3 origin;
        public ImpactWaves.Group group;
    }
    // Декоративные частицы никогда не записываются в сетку мира.
    internal ImpactWaves waves;
    struct Detail
    {
        public Vector3 position,velocity;
        public Color tint;
        public Color32 light;
        public ImpactWaves.Group group;
        public float age,lifetime,delay,rest,inverseMass,rebound;
        public Quaternion rotation;
        public Vector3 angular;
        public byte material;
        public int particle;
        public bool landed;
        public PixelBurst pixels;
    }

    FragmentVisual[] visuals;
    readonly Detail[] details=new Detail[4096];
    int detailCount;
    uint serial;
    public int detailBudget=2048;
    public bool animateFragments=true;
    public int DetailCount=>detailCount;
    internal Color32 FragmentLight(int k) => visuals[k].light;

    internal void ActorChip(Color tint,ImpactWaves.Group group)
    {
        ref var d=ref details[detailCount-1];
        d.tint=tint;
        if(group!=null)d.group=group;
    }

    internal void FragmentHalos(Projectiles shots,float unit)
    {
        int remaining=48;
        for(int i=detailCount-1;i>=Mathf.Max(0,detailCount-384) && remaining>0;i--)
        {
            ref var d=ref details[i];
            if(LightLevel(d)==0)continue;
            shots.Halo(d.position,unit,d.light,2.7f,.22f);
            remaining--;
        }
        for(int i=count-1;i>=Mathf.Max(0,count-384) && remaining>0;i--)
        {
            if(visuals[i].represented || visuals[i].light.a==0 || !w.ContainsXZ((int)px[i],(int)pz[i]))continue;
            shots.Halo(new Vector3(px[i],py[i],pz[i]),unit,visuals[i].light,3.2f,.34f);
            remaining--;
        }
    }

    internal void IlluminateLast(Color color,bool payload=true,bool contact=false)
    {
        ref var v=ref visuals[count-1];
        v.light=color;
        v.payload=payload;
        v.contact=contact || v.fromMuzzle;
        v.group=waves?.Current;
        if(waves?.Started==true)OnFirstFlight(count-1);
    }

    internal void IlluminateDebris(int firstParticle,int firstDetail,Color color)
    {
        for(int i=firstParticle;i<count;i++)
        {
            visuals[i].light=color;
            visuals[i].group=waves?.Current;
        }
        for(int i=firstDetail;i<detailCount;i++)
        {
            details[i].light=color;
            details[i].group=waves?.Current;
        }
        if(waves?.Started==true)
            for(int i=firstParticle;i<count;i++)OnFirstFlight(i);
    }

    void ParticleHit(int k,Vector3Int cell,Vector3Int normal)
    {
        ref var v=ref visuals[k];
        if(!v.contact || waves==null)return;
        v.contact=false;
        using var hit=waves.Begin(cell,normal,v.group);
        v.group=waves.Current;
    }

    int NewSlot()
    {
        int k = count++;
        visuals[k] = new FragmentVisual { seed = unchecked(++serial * 2654435761u) };
        return k;
    }

    // Не затрагиваем последовательность случайных чисел физики.
    static float Sample(ref uint seed)
    {
        seed = unchecked(seed * 1664525u + 1013904223u);
        return (seed >> 8) * (1f / 16777216f);
    }

    MatDef Definition(int k)
    {
        int id = pmat[k];
        return library != null && id < library.materials.Count ? library.materials[id] : null;
    }

    int Budget => Mathf.Clamp(detailBudget,0,details.Length);
    uint impactSeed;

    void Flash(Vector3 position,float radius)
    {
        if(!animateFragments || detailCount>=Budget)return;
        details[detailCount++]=new Detail {position=position,tint=new Color(1,.72f,.3f,3),lifetime=.09f};
    }

    internal void BodyImpact(Vector3 center,byte material,Vector3 velocity)
    {
        var normal=-velocity.normalized;
        BodyDebris(center+normal*.95f,material,normal,16,true);
    }

    internal void BodyDebris(Vector3 center,byte material,Vector3 outward,float energy,bool contact=false,
        Vector3Int pixelKey=default,Quaternion pixelBasis=default,float pixelStep=0,int finish=0)
    {
        if(!animateFragments || detailCount>=Budget || library==null ||
            material==0 || material>=library.materials.Count)return;
        var d=library.materials[material];
        if(d.anchor==PlantAnchor.Wood)return;
        if(contact && d.fragmentExtras<=0)return;
        BreakVoxel(center,material,DebrisKind.Blast,outward,-outward,energy,.75f,default,default,
            pixelKey,pixelBasis,contact?-1:pixelStep,finish);
    }

    void OnFirstFlight(int k)
    {
        if(visuals[k].scattered)return;
        ref var v=ref visuals[k];
        v.scattered=true;
        if(!v.represented && (v.shard || v.broken) &&
            reg.kind[pmat[k]]==MatKind.Solid && animateFragments && detailCount<Budget && Definition(k)!=null)
        {
            var position=v.shard?new Vector3(px[k],py[k],pz[k]):v.origin;
            var speed=new Vector3(vx[k],vy[k],vz[k]);
            if(v.collapse)
                BreakVoxel(position,pmat[k],DebrisKind.Collapse,default,default,0,.4f,
                    Vector3.ClampMagnitude(speed,3),v.light);
            else
            {
                var def=Definition(k);
                Cube(position,speed*motion.impulse,pmat[k],def,v.light,v.group,false,ref v.seed);
                if(v.broken && !v.shard)SplitPixels(ref details[detailCount-1],def,-speed,6);
            }
            LinkDebris(k);
        }
        Scatter(k,false);
    }

    void Scatter(int k,bool landing)
    {
        if(!animateFragments || detailCount>=Budget || visuals[k].represented || visuals[k].bleeding)return;
        var d=Definition(k);
        if(d==null)return;
        ref var v=ref visuals[k];
        uint seed=v.seed^(landing?0x91831u:0x2712u);
        var position=new Vector3(px[k],py[k],pz[k]);
        if(landing)
        {
            if(v.light.a!=0)
            {
                position.y=Mathf.Max(.5f,Mathf.Floor(position.y)+.5f);
                if(!BlockedDetail(position) && BlockedDetail(position-Vector3.up))
                    Cube(position,default,pmat[k],d,v.light,v.group,true,ref seed);
            }
            return;
        }
        if(d.anchor==PlantAnchor.Wood)return;
        var velocity=Vector3.ClampMagnitude(new Vector3(vx[k],vy[k],vz[k])*.38f,22);
        int number=Mathf.Clamp(d.fragmentExtras,0,5);
        for(int j=0;j<number && detailCount<Budget;j++)
        {
            var offset=new Vector3(Sample(ref seed)*2-1,.2f+Sample(ref seed),Sample(ref seed)*2-1);
            var origin=position+offset.normalized*.56f;
            var speed=velocity+offset*7;
            Cube(origin,speed,pmat[k],d,v.light,v.group,false,ref seed);
        }
    }

    bool BlockedDetail(Vector3 p)
    {
        var q=Vector3Int.FloorToInt(p);
        if(q.y<0)return true;
        if(!w.In(q.x,q.y,q.z))return false;
        int i=w.Idx(q.x,q.y,q.z);
        return w.chunkLoaded[w.ChunkOf(i)] && (reg.Walkable(w.g[i]) || w.PaneAt(i) ||
            (stepBodies ?? BodyManager.InWorld(w))?.Occupies(i,0)==true);
    }

    static float LightLevel(in Detail d)
    {
        if(d.light.a==0)return 0;
        float t=d.rest/d.lifetime;
        return t>=.21f && t<.37f || t>=.58f && t<.75f ? 0 : 1;
    }

    static Quaternion Rotation(in Detail d)=>d.material==0?Quaternion.identity:d.rotation;

    readonly Vector4[] fragmentCores=new Vector4[1023];
    static Vector4 LightFragment(Color32 light,float level)
    {
        Color c=light;
        return new Vector4(c.r,c.g,c.b,level);
    }

    // У вытянутой капли два кольца и два полюса. Одна сетка на все
    // физические порции жидкости и лёгкие декоративные брызги.
    Mesh dropMesh;
    internal Mesh DropMesh
    {
        get
        {
            if(dropMesh)return dropMesh;
            const int sides=6;
            var vertices=new Vector3[2*sides+2];
            var faces=new int[12*sides];
            vertices[2*sides]=Vector3.back*.5f;
            vertices[2*sides+1]=Vector3.forward*.5f;
            int k=0;
            for(int i=0;i<sides;i++)
            {
                var radial=Quaternion.AngleAxis(360f*i/sides,Vector3.forward)*Vector3.right;
                vertices[i]=radial*.37f-Vector3.forward*.2f;
                vertices[sides+i]=radial*.47f+Vector3.forward*.16f;
                int j=(i+1)%sides;
                Triangle(2*sides,j,i);
                Triangle(i,j,i+sides);
                Triangle(j,j+sides,i+sides);
                Triangle(2*sides+1,i+sides,j+sides);
            }
            dropMesh=new Mesh {name="Капля", hideFlags=HideFlags.HideAndDontSave,vertices=vertices,triangles=faces};
            dropMesh.RecalculateNormals();
            return dropMesh;
            void Triangle(int a,int b,int c){faces[k++]=a;faces[k++]=b;faces[k++]=c;}
        }
    }

    void Flush(int n,Camera camera,Mesh shape=null)
    {
        properties.SetVectorArray("_Tint",colors);
        properties.SetVectorArray("_ShotCore",fragmentCores);
        Graphics.DrawMeshInstanced(shape?shape:mesh,0,particleMaterial,buf,n,properties,ShadowCastingMode.Off,true,camera?31:0,camera);
    }

    struct GpuDetail
    {
        public Vector4 position,rotation,tint,light,pixel;
        public GpuDetail(Vector3 pos,Quaternion q,Color color,Vector4 illumination,float scale,Vector4 grain)
        {
            position=new Vector4(pos.x,pos.y,pos.z,scale);
            rotation=new Vector4(q.x,q.y,q.z,q.w);
            tint=color;
            light=illumination;
            pixel=grain;
        }
    }
    readonly Vector4[] fragmentPixels=new Vector4[1023];
    GpuDetail[] visualData;
    GraphicsBuffer visualBuffer;
    MaterialPropertyBlock visualProps;

    void DrawDetails(float vs,int visible,Camera camera)
    {
        if (visualBuffer==null)
        {
            visualBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,visualData.Length,80);
            visualProps=new MaterialPropertyBlock();
            visualProps.SetBuffer("_Details",visualBuffer);
        }
        visualBuffer.SetData(visualData,0,0,visible);
        visualProps.SetFloat("_DetailScale",vs);
        var bounds=new Bounds(new Vector3(w.MinX+w.sx*.5f,w.sy*.5f,w.MinZ+w.sz*.5f)*vs,
            new Vector3(w.sx+128,w.sy+128,w.sz+128)*vs);
        var rp=new RenderParams(particleMaterial) { worldBounds=bounds, matProps=visualProps,
            shadowCastingMode=ShadowCastingMode.Off, receiveShadows=true, camera=camera, layer=camera?31:0 };
        Graphics.RenderMeshPrimitives(rp,mesh,0,visible);
    }

    readonly System.Collections.Generic.List<int> droplets=new();

    public void Render(float vs,bool gpuDetails=false,Camera camera=null)
    {
        TrimDetails();
        if (count == 0 && detailCount == 0) return;
        if (particleMaterial == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.Destroy(tmp);
            particleMaterial = new Material(Shader.Find("Hidden/ShotVoxel")) { enableInstancing = true };
            particleMaterial.SetFloat("_Fragment",1);
            properties = new MaterialPropertyBlock();
        }
        particleMaterial.SetFloat("_KeepInView",camera?1:0);
        int n = 0;
        droplets.Clear();
        for (int k = 0; k < count; k++)
        {
            if (w.Windowed && !w.ContainsXZ((int)px[k],(int)pz[k])) continue;
            var d = Definition(k);
            var color = d?.color ?? Color.white;
            OnFirstFlight(k);
            if(visuals[k].represented)continue;
            if(animateFragments && visuals[k].bleeding){droplets.Add(k);continue;}
            uint seed=visuals[k].seed;
            var rotation=Quaternion.identity;
            if(animateFragments && d!=null)
            {
                color*=1+(Sample(ref seed)-.5f)*d.colorVariation;
                float spin=page[k]*d.fragmentSpin*(.7f+Sample(ref seed)*.6f);
                rotation=Quaternion.Euler(spin,Sample(ref seed)*360+spin*.67f,spin*.4f);
            }
            // Кровь — дозированная жидкость, её объём по-прежнему виден.
            float size=visuals[k].bleeding?Mathf.Pow(pm[k],1f/3):1;
            var scale=Vector3.one*size;
            var light=visuals[k].light;
            fragmentCores[n]=LightFragment(light,light.a==0?0:1);
            color.a=d?.glow??0;
            colors[n] = color;
            buf[n++] = Matrix4x4.TRS(new Vector3(px[k], py[k], pz[k]) * vs, rotation, scale * vs);
            if (n == buf.Length) { Flush(n,camera); n = 0; }
        }
        if(droplets.Count>0)
        {
            if(n>0){Flush(n,camera);n=0;}
            foreach(int k in droplets)
            {
                var velocity=new Vector3(vx[k],vy[k],vz[k]);
                float stretch=1+1.6f*Mathf.InverseLerp(6,42,velocity.magnitude);
                float size=vs*Mathf.Pow(pm[k],1f/3);
                float width=size/Mathf.Sqrt(stretch);
                var rotation=stretch>1?Quaternion.FromToRotation(Vector3.forward,velocity):Quaternion.identity;
                var color=Definition(k)?.color??Color.red;
                color.a=0;
                colors[n]=color;
                fragmentCores[n]=default;
                buf[n++]=Matrix4x4.TRS(new Vector3(px[k],py[k],pz[k])*vs,rotation,new Vector3(width,width,size*stretch));
                if(n==buf.Length){Flush(n,camera,DropMesh);n=0;}
            }
            if(n>0){Flush(n,camera,DropMesh);n=0;}
        }
        if(n>0){Flush(n,camera);n=0;}
        if(detailCount==0)return;
        int visible=BuildDetails();
        if(visible==0)return;
        if (gpuDetails && SystemInfo.supportsInstancing &&
            SystemInfo.supportsComputeShaders && SystemInfo.graphicsShaderLevel>=45)
        {
            DrawDetails(vs,visible,camera);
            return;
        }
        for (int i = 0; i < visible; i++)
        {
            ref readonly var d=ref visualData[i];
            fragmentCores[n]=d.light;
            fragmentPixels[n]=d.pixel;
            colors[n]=d.tint;
            var r=d.rotation;
            buf[n++]=Matrix4x4.TRS((Vector3)d.position*vs,new Quaternion(r.x,r.y,r.z,r.w),Vector3.one*(vs*d.position.w));
            if(n==buf.Length || i==visible-1)
            {
                properties.SetVectorArray("_FragmentPixel",fragmentPixels);
                Flush(n,camera);
                n=0;
            }
        }
        properties.Clear();
    }
}
