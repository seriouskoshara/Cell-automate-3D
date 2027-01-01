using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

// Постоянный рельеф и растительность на всю карту. Участок укладывается
// в 16-битный индекс даже при полной засадке обоих типов деревьев.
internal sealed partial class VillageVista
{
    const int Step=VillagePlan.GardenStep;
    const int Cells=30*Step;
    const int Side=(VoxelWorld.MapSide+Cells-1)/Cells;
    const int Count=Side*Side;
    readonly Mesh[] meshes=new Mesh[Count];
    readonly Bounds[] bounds=new Bounds[Count];
    readonly Plane[] planes=new Plane[6];
    readonly List<Mesh> visible=new(Count);
    VillagePlan source;
    float scale;
    int loaded;
    Task<Page[]> build;
    CancellationTokenSource cancel;

    internal bool Ready=>loaded==Count;

    // Рабочий поток читает только неизменяемый план. Объекты Unity и
    // список видимости принадлежат камере и меняются в основном потоке.
    internal void Prepare(VillagePlan plan,float unit)
    {
        if(source!=plan || unit!=scale)
        {
            Dispose();
            source=plan;
            scale=unit;
            if(plan==null)return;
            cancel=new CancellationTokenSource();
            var token=cancel.Token;
            build=Task.Run(()=>Build(plan,unit,token),token);
        }
        if(build==null || !build.IsCompleted)return;
        if(build.IsFaulted)
        {
            Debug.LogException(build.Exception);
            build=null;
            return;
        }
        var result=build.Result;
        // Загрузка ограничена числом участков и временем на кадр.
        double start=Time.realtimeSinceStartupAsDouble;
        int stop=Mathf.Min(Count,loaded+16);
        do
        {
            var p=result[loaded];
            var mesh=new Mesh {name="Village landscape",hideFlags=HideFlags.HideAndDontSave};
            mesh.SetVertices(p.positions);
            mesh.SetUVs(0,p.tones);
            mesh.SetTriangles(p.indices,0);
            meshes[loaded]=mesh;
            bounds[loaded]=mesh.bounds;
            mesh.UploadMeshData(true);
            result[loaded++]=null;
        } while(loaded<stop && Time.realtimeSinceStartupAsDouble-start<.0015);
        if(Ready)build=null;
    }

    internal List<Mesh> Select(Camera camera,float depth)
    {
        if(!Ready)return null;
        visible.Clear();
        var projection=Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,
            Mathf.Max(.01f,camera.farClipPlane-.06f),depth);
        GeometryUtility.CalculateFrustumPlanes(projection*camera.worldToCameraMatrix,planes);
        for(int i=0;i<Count;i++)
            if(GeometryUtility.TestPlanesAABB(planes,bounds[i]))visible.Add(meshes[i]);
        return visible;
    }

    internal void Dispose()
    {
        cancel?.Cancel();
        cancel?.Dispose();
        cancel=null;
        build=null;
        for(int i=0;i<loaded;i++)
        {
            Object.Destroy(meshes[i]);
            meshes[i]=null;
        }
        loaded=0;
        source=null;
        visible.Clear();
    }

    static Page[] Build(VillagePlan plan,float unit,CancellationToken token)
    {
        var result=new Page[Count];
        for(int z=0;z<Side;z++)
        for(int x=0;x<Side;x++)
        {
            token.ThrowIfCancellationRequested();
            result[z*Side+x]=new Page(plan,unit,x*Cells,z*Cells);
        }
        return result;
    }

    // Внутри треугольника, в плоскости склона. Разный наклон отрезков
    // не даёт куртинам выстраиваться вдоль диагоналей регулярной сетки.
    internal static (Vector3 p,Vector3 q) Clump(Vector3 a,Vector3 b,Vector3 c,float seed)
    {
        float u=.10f+.73f*seed;
        float v=.08f+.76f*Mathf.Repeat(seed*23.417f,1);
        float t=.1f+.8f*Mathf.Repeat(seed*51.7f,1);
        var m=Vector3.LerpUnclamped(a,c,t);
        return seed<.5f ? (Vector3.LerpUnclamped(a,b,u),Vector3.LerpUnclamped(b,c,v)) :
            (Vector3.LerpUnclamped(a,b,u),m);
    }

    // Границы кратны обоим шагам посадки. У смежных участков общие
    // координаты граничных вершин, но у дерева всегда один владелец.
    sealed class Page
    {
        internal readonly List<Vector3> positions=new(6144);
        internal readonly List<Vector4> tones=new(6144);
        internal readonly List<int> indices=new(13824);

        internal Page(VillagePlan plan,float unit,int left,int bottom)
        {
            int right=Mathf.Min(left+Cells,VoxelWorld.MapSide);
            int top=Mathf.Min(bottom+Cells,VoxelWorld.MapSide);
            int w=(right-left+Step-1)/Step+1;
            int h=(top-bottom+Step-1)/Step+1;
            var meadow=new bool[w*h];
            for(int j=0;j<h;j++)
            for(int i=0;i<w;i++)
            {
                int x=Mathf.Min(left+i*Step,right),z=Mathf.Min(bottom+j*Step,top);
                var t=plan.DistantSurface(Mathf.Min(x,VoxelWorld.MapSide-1),Mathf.Min(z,VoxelWorld.MapSide-1));
                int a=positions.Count;
                positions.Add(new Vector3(x,t.y,z)*unit);
                tones.Add(new Vector4(t.wet?1:0,0,15,t.field?1:0));
                meadow[a]=t.meadow;
                if(i>0 && j>0)Quad(a-w-1,a-1,a,a-w);
            }
            // Одна куртина на участок. Ближе к игроку Meadow добавляет
            // более плотную траву на той же сетке высот.
            for(int j=0;j<h-1;j++)
            for(int i=0;i<w-1;i++)
            {
                int a=j*w+i;
                if(!meadow[a])continue;
                float seed=VoxelRenderer.Hash(left/Step+i,51,bottom/Step+j);
                int b=a+(seed<.5f ? w : 1);
                int c=a+w+1;
                if(!meadow[b] || !meadow[c])continue;
                int n=positions.Count;
                var (p,q)=Clump(positions[a],positions[b],positions[c],seed);
                float crop=tones[a].w;
                Blade(p,0);Blade(q,0);Blade(q,5);Blade(p,5);
                Quad(n,n+1,n+2,n+3);
                void Blade(Vector3 v,int y)
                {
                    positions.Add(v+Vector3.up*(unit*y));
                    tones.Add(new Vector4(crop,0,16,y));
                }
            }

            Plant(true,Step);
            Plant(false,VillagePlan.ForestStep);
            void Plant(bool garden,int step)
            {
                for(int z=bottom;z<top;z+=step)
                for(int x=left;x<right;x+=step)
                {
                    if(!plan.TreePosition(x/step,z/step,garden,out int tx,out int tz))continue;
                    int height=plan.TreeHeight(tx,tz,garden,out var root,out var kind);
                    if(height==0)continue;
                    float extent=kind==TreeGenerator.Kind.Orchard ? 8 :
                        kind==TreeGenerator.Kind.Spruce ? 11 : 15;
                    float offset=kind==TreeGenerator.Kind.Spruce ? 2 : 0;
                    var p=(Vector3)root+Vector3.one*.5f;
                    Cross(Vector3.right*extent,extent);
                    Cross(Vector3.forward*extent,-extent);
                    // По знаку ширины шейдер восстанавливает центр обеих
                    // плоскостей. Вся крона сменяет детализацию одновременно.
                    void Cross(Vector3 half,float width)
                    {
                        int n=positions.Count;
                        Vertex(p-half,0,0);Vertex(p+half,1,0);
                        Vertex(p+half,1,1);Vertex(p-half,0,1);
                        Quad(n,n+1,n+2,n+3);
                        void Vertex(Vector3 point,float u,float v)
                        {
                            positions.Add((point+Vector3.up*(v*(height+3)-3))*unit);
                            tones.Add(new Vector4(u,width*unit,14,offset+v));
                        }
                    }
                }
            }
        }

        void Quad(int a,int b,int c,int d)
        {
            indices.Add(a);indices.Add(b);indices.Add(c);
            indices.Add(a);indices.Add(c);indices.Add(d);
        }
    }
}
