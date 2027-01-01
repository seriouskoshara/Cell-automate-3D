using System.Collections.Generic;
using UnityEngine;

// Удар смещает только видимые кубы. В сетке мира и в PhysX остаются
// исходные координаты. У подвижного предмета волна живёт в его локальной сетке.
internal sealed class ImpactWaves
{
    const int MaxSignals=32768;
    const float Duration=1.64f;
    internal const float Fade=.16f;
    internal sealed class Group { internal double until; }

    internal readonly struct Grid
    {
        internal readonly byte[] voxels;
        readonly int nx,ny,nz;
        internal Grid(byte[] data,int x,int y,int z) { voxels=data;nx=x;ny=y;nz=z; }
        internal int Index(Vector3Int p) =>
            (uint)p.x<nx && (uint)p.y<ny && (uint)p.z<nz ? (p.y*nz+p.z)*nx+p.x : -1;
    }

    readonly struct Face
    {
        internal readonly Vector3Int cell, normal;
        internal Face(Vector3Int p,Vector3Int n) { cell=p;normal=n; }
        internal Vector3Int Key => cell*2+Vector3Int.one+normal;
    }

    struct Contact
    {
        internal Face face;
        internal Grid grid;
        internal Group group;
        internal bool started;
    }

    internal readonly struct Scope : System.IDisposable
    {
        readonly ImpactWaves owner;
        readonly Contact previous;
        internal Scope(ImpactWaves owner) { this.owner=owner;previous=owner.contact; }
        public void Dispose() { if(owner!=null)owner.contact=previous; }
    }

    struct Signal
    {
        internal byte[] body;
        internal Vector3Int cell,normal;
        internal int index;
        internal double time;
        internal float delay,power,gain;
    }

    struct Sum
    {
        internal float load,overlap,bump,dent,settle,compression,spread;
        internal Vector3 direction;
    }

    internal readonly struct Pose
    {
        internal readonly Vector3 offset,scale;
        internal Pose(Vector3 normal,float depth,float gap)
        {
            // Задняя грань остаётся на месте, даже если у стены только один слой.
            offset=normal*(depth*.5f);
            scale=Vector3.one*(1-gap)+Vector3.Scale(normal,normal)*(depth+gap);
        }

        internal void Apply(ref Matrix4x4 matrix)
        {
            var center=matrix.MultiplyPoint3x4(offset);
            matrix.SetColumn(3,new Vector4(center.x,center.y,center.z,1));
            matrix.SetColumn(0,matrix.GetColumn(0)*scale.x);
            matrix.SetColumn(1,matrix.GetColumn(1)*scale.y);
            matrix.SetColumn(2,matrix.GetColumn(2)*scale.z);
        }
    }

    readonly VoxelWorld world;
    readonly MaterialRegistry reg;
    readonly List<Signal> signals=new(512);
    readonly List<(Face face,int steps)> queue=new(256);
    readonly HashSet<Vector3Int> visited=new();
    readonly HashSet<int> planned=new();
    readonly Dictionary<(byte[] body,int index),Sum> sums=new(256);
    readonly Dictionary<(byte[] body,int index),Pose> poses=new(256);
    readonly HashSet<int> chunks=new();
    readonly HashSet<int> gridMaterials=new();
    readonly Dictionary<int,Pose> gridPoses=new(256);
    readonly HashSet<byte[]> bodies=new();
    static readonly Vector3Int[] axes={Vector3Int.right,Vector3Int.left,Vector3Int.up,
        Vector3Int.down,Vector3Int.forward,Vector3Int.back};
    Contact contact;
    uint seed;
    internal double Now { get; private set; }
    internal Group Current => contact.group;
    internal bool Started => contact.started;
    internal int Count => signals.Count;
    internal int Radius=7;

    internal ImpactWaves(VoxelWorld w,MaterialRegistry reg) { world=w;this.reg=reg; }

    internal void ResetReplay() { Clear();seed=0;Now=0; }
    internal void Clear()
    {
        contact=default;
        signals.Clear();
        ClearFrame();
    }
    void ClearFrame()
    {
        sums.Clear();
        poses.Clear();
        gridPoses.Clear();
        gridMaterials.Clear();
        chunks.Clear();
        bodies.Clear();
    }
    void Remove(int i)
    {
        signals[i]=signals[signals.Count-1];
        signals.RemoveAt(signals.Count-1);
    }
    internal void Step(float dt)
    {
        if(dt<=0)return;
        Now+=dt;
        for(int i=signals.Count-1;i>=0;i--)
            if(Now-signals[i].time>=Duration)Remove(i);
        if(signals.Count==0 && (poses.Count>0 || gridPoses.Count>0))ClearFrame();
    }

    static Vector3Int Axis(Vector3 n)
    {
        float x=Mathf.Abs(n.x),y=Mathf.Abs(n.y),z=Mathf.Abs(n.z);
        if(x>y && x>z)return n.x>0?Vector3Int.right:Vector3Int.left;
        if(z>y)return n.z>0?Vector3Int.forward:Vector3Int.back;
        return n.y>=0?Vector3Int.up:Vector3Int.down;
    }

    int WorldIndex(Vector3Int p)
    {
        if(!world.In(p.x,p.y,p.z))return -1;
        int i=world.Idx(p.x,p.y,p.z);
        return world.chunkLoaded[world.ChunkOf(i)]?i:-1;
    }
    bool Solid(Vector3Int p)
    {
        var grid=contact.grid;
        int i=grid.voxels!=null?grid.Index(p):WorldIndex(p);
        if(i<0)return false;
        byte m=(grid.voxels??world.g)[i];
        return m!=0 && reg.Walkable(m);
    }

    internal Scope Begin(Vector3Int cell,Vector3Int normal,Group group=null,
        bool pellet=false,bool area=false)
    {
        var scope=new Scope(this);
        contact=new Contact {group=group??new Group(),face=new Face(cell,Axis(normal))};
        int index=WorldIndex(cell);
        if(index<0)return scope;
        if(BodyManager.WaveGrid(world,index,out var grid,out var local,out var rotation))
        {
            contact.grid=grid;
            contact.face=new Face(local,Axis(Quaternion.Inverse(rotation)*(Vector3)normal));
        }
        Plan(pellet,area);
        return scope;
    }

    // Материализация в воздухе может получить точку опоры только после записи.
    // Для уже запущенной волны превращённые соседи не порождают повторных ударов.
    internal void Changed(Vector3Int cell)
    {
        if(Current==null || Started || contact.grid.voxels!=null)return;
        contact.face=new Face(cell,contact.face.normal);
        Plan(false,true);
    }

    float Noise()
    {
        seed=unchecked(seed*1664525u+1013904223u);
        return (seed>>8)*(1f/16777216);
    }

    void Plan(bool pellet,bool area)
    {
        var f=contact.face;
        if(signals.Count>=MaxSignals || !Solid(f.cell))return;
        if(Solid(f.cell+f.normal))
        {
            foreach(var d in axes)
                if(!Solid(f.cell+d)) { f=new Face(f.cell,d);break; }
            if(Solid(f.cell+f.normal))return;
        }

        contact.started=true;
        contact.face=f;
        Current.until=System.Math.Max(Current.until,Now+.97);
        float radius=Mathf.Clamp(Radius,1,12)*(pellet?.61f:1);
        float inner=radius*(pellet?.39f:area?.66f:.57f);
        float speed=.081f+.014f*Noise();
        queue.Clear();
        visited.Clear();
        planned.Clear();
        queue.Add((f,0));
        visited.Add(f.Key);
        for(int k=0;k<queue.Count && signals.Count<MaxSignals;k++)
        {
            var (face,steps)=queue[k];
            var p=face.cell;
            var body=contact.grid.voxels;
            int index=body!=null?contact.grid.Index(p):WorldIndex(p);
            // Угол может быть достигнут с двух сторон. У одного выстрела
            // остаётся один вклад на куб, а у разных дробин вклады складываются.
            if(planned.Add(index))
            {
                float d=(p-f.cell).magnitude;
                float gain=steps==0?0:Noise()*Noise()*(pellet?.72f:1.2f);
                float power=.13f+.87f*Mathf.Pow(1-Mathf.Clamp01(d/radius),1.35f);
                float core=Mathf.SmoothStep(0,1,(inner+.84f-d)/1.64f);
                power*=.12f+.88f*Mathf.Max(core,Mathf.Clamp01(gain*1.65f));
                signals.Add(new Signal {body=body,index=index,cell=p,normal=face.normal,time=Now,
                    delay=steps==0?0:speed*(d+.31f*(steps-d))+.018f*Noise(),power=power,gain=gain});
            }
            if(steps+1>radius*1.65f)continue;
            foreach(var dir in axes)
            {
                if(Vector3.Dot(dir,face.normal)!=0)continue;
                // По открытым граням, с поворотом на выпуклом и вогнутом углу.
                var q=p+dir;
                var next=!Solid(q)?new Face(p,dir):Solid(q+face.normal)?
                    new Face(q+face.normal,-dir):new Face(q,face.normal);
                if(Vector3.Dot(next.normal,f.normal)<0 ||
                    (next.cell-f.cell).sqrMagnitude>radius*radius || !visited.Add(next.Key))continue;
                queue.Add((next,steps+1));
            }
        }
    }

    static float Gaussian(float x,float at,float width)
    {
        float s=(x-at)/width;
        return Mathf.Exp(-s*s);
    }
    static float Saturate(float x)=>1-Mathf.Exp(-x);

    // Рассчитываем снимок заново по времени попаданий, в том числе на паузе
    // после удаления клетки. Сама симуляция никогда не читает эти смещения.
    internal void Evaluate(float gapLimit=.09f,int strengthPercent=100)
    {
        ClearFrame();
        float strength=Mathf.Clamp(strengthPercent,0,200)*.01f;
        for(int i=signals.Count-1;i>=0;i--)
        {
            var s=signals[i];
            byte material=(s.body??world.g)[s.index];
            if((s.body==null && WorldIndex(s.cell)!=s.index) || material==0 || !reg.Walkable(material))
            {
                Remove(i);
                continue;
            }
            // Даже при выключенной волне забываем удалённые клетки.
            if(strength==0)continue;
            float t=(float)(Now-s.time),a=t-s.delay;
            if(a<0)continue;
            float fade=1-Mathf.SmoothStep(0,1,(t-.97f)/.67f);
            float rise=Mathf.SmoothStep(0,1,a/.104f);
            float load=rise*fade*s.power;
            var key=(s.body,s.index);
            sums.TryGetValue(key,out var sum);
            sum.direction+=(Vector3)s.normal*(s.power*fade);
            sum.overlap+=sum.load*load;
            sum.load+=load;
            sum.compression+=rise*fade*(s.power*.82f+s.gain*.059f);
            float push=Gaussian(a,.193f,.094f)+.49f*Gaussian(a,.465f,.083f);
            sum.bump+=(push+.22f*rise)*fade*(s.power*.87f+s.gain*.17f);
            sum.dent+=Gaussian(a,.069f,.059f)*s.power;
            sum.spread+=rise*fade*Mathf.Min(.83f,s.gain*.57f);
            sum.settle+=s.power*Gaussian(t,1.31f,.121f);
            sums[key]=sum;
        }
        float crest=.74f+.26f*(float)System.Math.Sin(18*Now);
        foreach(var pair in sums)
        {
            var s=pair.Value;
            float mix=Saturate(4*s.overlap);
            float depth=.75f*Saturate(1.72f*s.bump)-.57f*Saturate(2.7f*s.dent)
                -.18f*Mathf.Min(1,s.settle)+1.08f*mix*crest-.093f*Saturate(1.25f*s.compression);
            float gap=Mathf.Min(gapLimit,.08f*Saturate(1.68f*s.load)+.145f*mix+.076f*Mathf.Clamp01(s.spread));
            // Меняем готовую форму после сложения ударов. При сильном вдавливании
            // передняя грань не должна пересечь заднюю, зазор ограничен отдельно.
            depth=Mathf.Max(-.9f,depth*strength);
            gap=Mathf.Min(gapLimit,gap*strength);
            if(Mathf.Abs(depth)<.001f && gap<.001f)continue;
            var key=pair.Key;
            var pose=new Pose(Axis(s.direction),depth,gap);
            if(key.body==null)
            {
                int chunk=world.ChunkOf(key.index);
                chunks.Add(chunk);
                gridMaterials.Add((chunk<<8)|world.g[key.index]);
                gridPoses.Add(key.index,pose);
            }
            else
            {
                poses.Add(key,pose);
                bodies.Add(key.body);
            }
        }
    }

    internal bool AffectsChunk(int c)=>chunks.Contains(c);
    internal bool AffectsMaterial(int chunk,int material)=>gridMaterials.Contains((chunk<<8)|material);
    internal bool AffectsBody(byte[] voxels)=>bodies.Contains(voxels);
    internal bool TryBody(byte[] voxels,int index,out Pose pose)=>voxels==null?
        gridPoses.TryGetValue(index,out pose):poses.TryGetValue((voxels,index),out pose);
    internal bool TryCell(Vector3Int p,out Pose pose)=>gridPoses.TryGetValue(WorldIndex(p),out pose);
}
