using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

public partial class VoxelWorld
{
    internal BodyManager rangeBodies;
}

public partial class BodyManager
{
    internal static BodyManager InWorld(VoxelWorld world)
    {
        if(world.rangeBodies) return world.rangeBodies;
        return Instance && Instance.w==world ? Instance : null;
    }

    // Полигон получает собственную физическую сцену только при первом сжатии.
    // Неактивный хост не регистрирует себя менеджером живого мира.
    internal static BodyManager ForCompression(VoxelWorld world,CellOperations actions,MaterialRegistry registry)
    {
        var existing=InWorld(world);
        if(existing || !actions.previewOnly || !Application.isPlaying) return existing;
        var scene=SceneManager.CreateScene("WeaponRange "+System.Guid.NewGuid(),
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var host=new GameObject("Range bodies");
        host.SetActive(false);
        SceneManager.MoveGameObjectToScene(host,scene);
        var m=host.AddComponent<BodyManager>();
        m.wc=host.AddComponent<WorldController>();
        m.wc.voxelSize=.25f;
        m.w=world;
        m.ops=actions;
        m.reg=registry;
        m.RefreshCollidable();
        m.haloGo=new GameObject("Range terrain");
        SceneManager.MoveGameObjectToScene(m.haloGo,scene);
        return world.rangeBodies=m;
    }

    internal int AbsorbedCount { get; private set; }
    internal int CompressedSize { get; private set; }
    internal int BodyCount=>bodies.Count;
    internal float BodyUnit=>wc.voxelSize;
    readonly List<int> compressionCells=new();
    readonly List<(byte id,byte state,float mass)> captured=new();
    readonly List<Vector3Int> sphere=new();
    readonly List<(Body body,int index,int point)> capturedParts=new();
    readonly List<Body> changedBodies=new();
    readonly HashSet<WindowPanes.Pane> sheets=new();
    readonly HashSet<int> compressedGlass=new();
    readonly HashSet<Vector3Int> occupiedOffsets=new();

    // Если шар родился прямо в персонаже, даём выйти из него даже сквозь
    // несколько слоёв вещества. Другие препятствия остаются непроходимыми.
    static bool Overlaps(Body b,PlayerController actor)
    {
        if(actor==null || actor.life.Dead) return false;
        var bounds=actor.Bounds;
        var t=b.go.transform;
        float reach=b.radius+b.vs;
        if(bounds.SqrDistance(t.position)>reach*reach) return false;
        bounds.Expand(b.vs-.0002f);
        foreach(var p in new System.ReadOnlySpan<Vector3>(b.pts,0,b.pointCount))
            if(bounds.Contains(t.TransformPoint(p))) return true;
        return false;
    }

    // Снимок сетки и подвижных тел. До успешного создания нового Rigidbody
    // не меняем ни единой клетки. Область и результат независимы.
    internal Rigidbody Compress(Vector3Int center,GunRound r,byte material,FreeParticles particles,
        ShotEffects effects=null,Color light=default,int ratio=2,GraphShape.Mask area=null,
        GraphShape.Mask form=null,System.Func<Vector3Int,byte,bool,bool> accept=null,System.Action<string> report=null)
    {
        AbsorbedCount=CompressedSize=0;
        if(center.y<=0 || !w.In(center.x,center.y,center.z)) return null;
        int origin=w.Idx(center.x,center.y,center.z);
        bool Protected(byte id)=>id!=0 && (id==particles.hull || float.IsInfinity(reg.strength[id]));
        if(!w.chunkLoaded[w.ChunkOf(origin)] || Protected(w.g[origin])) return null;
        float outer2=r.CompressionRadius*r.CompressionRadius, inner2=r.radius*r.radius;
        int limit=Mathf.FloorToInt(r.CompressionRadius);
        var middle=(Vector3)center+Vector3.one*.5f;
        compressionCells.Clear();
        captured.Clear();
        sphere.Clear();
        capturedParts.Clear();
        changedBodies.Clear();
        sheets.Clear();
        compressedGlass.Clear();
        occupiedOffsets.Clear();
        float reach2=0;
        bool Inside(Vector3Int d)=>area!=null?area.Accept(d,0):d.sqrMagnitude<=outer2;

        void Capture(Vector3Int d)
        {
            var q=center+d;
            if(q.y<=0 || !w.In(q.x,q.y,q.z)) return;
            int i=w.Idx(q.x,q.y,q.z);
            if(!w.chunkLoaded[w.ChunkOf(i)]) return;
            byte id=w.g[i];
            if(Protected(id)) return;
            if(id!=0)
            {
                if(accept!=null && !accept(q,id,false))return;
                compressionCells.Add(i);
                captured.Add((id,w.state[i],w.mass[i]));
            }
            if(reg.glass!=0 && w.PaneAt(i))
            {
                if(accept!=null && !accept(q,reg.glass,false))return;
                sheets.Add(w.panes.At(i));
                compressedGlass.Add(i);
                captured.Add((reg.glass,0,0));
            }
            if(area==null && form==null && d.sqrMagnitude<=inner2)sphere.Add(d);
        }
        if(area!=null)
        {
            foreach(var d in area.offsets)
            {
                reach2=Mathf.Max(reach2,d.sqrMagnitude);
                Capture(d);
            }
        }
        else
        {
            reach2=outer2;
            for(int y=-limit;y<=limit;y++)
            for(int z=-limit;z<=limit;z++)
            for(int x=-limit;x<=limit;x++)
            {
                var d=new Vector3Int(x,y,z);
                if(d.sqrMagnitude<=outer2)Capture(d);
            }
        }

        // Произвольная форма может выходить за область захвата. Записывать
        // туда можно только в пустоту либо на место выбранного вещества.
        void Place(Vector3Int d)
        {
            var q=center+d;
            if(q.y<=0 || !w.In(q.x,q.y,q.z))return;
            int i=w.Idx(q.x,q.y,q.z);
            if(!w.chunkLoaded[w.ChunkOf(i)])return;
            byte id=w.g[i];
            if(id!=0 && (Protected(id) || !Inside(d) || accept!=null && !accept(q,id,false)))return;
            if(w.PaneAt(i) && !compressedGlass.Contains(i))return;
            sphere.Add(d);
        }
        if(form!=null)
        {
            foreach(var d in form.offsets)
            {
                reach2=Mathf.Max(reach2,d.sqrMagnitude);
                Place(d);
            }
        }
        else if(area!=null)
        {
            reach2=Mathf.Max(reach2,inner2);
            int inner=Mathf.FloorToInt(r.radius);
            for(int y=-inner;y<=inner;y++)
            for(int z=-inner;z<=inner;z++)
            for(int x=-inner;x<=inner;x++)
            {
                var d=new Vector3Int(x,y,z);
                if(d.sqrMagnitude<=inner2)Place(d);
            }
        }
        if(sphere.Count==0)return null;

        // Повторное попадание поглощает и старый шар. Перебираем исходные
        // воксели, т.к. несколько повёрнутых вокселей могут попасть в одну клетку.
        float vs=wc.voxelSize;
        float reach=Mathf.Sqrt(reach2);
        foreach(var b in bodies)
        {
            if(!b.go) continue;
            var t=b.go.transform;
            float bound=(reach+1)*vs+b.radius;
            if((t.position-middle*vs).sqrMagnitude>bound*bound) continue;
            int before=capturedParts.Count;
            for(int k=0;k<b.pointCount;k++)
            {
                int vi=b.ptsVox[k];
                byte id=b.vox[vi];
                if(id==0) continue;
                var q=Vector3Int.FloorToInt(t.TransformPoint(b.pts[k])/vs);
                var offset=q-center;
                if(offset.sqrMagnitude>reach2 || q.y<=0 || !w.In(q.x,q.y,q.z)) continue;
                int i=w.Idx(q.x,q.y,q.z);
                if(!w.chunkLoaded[w.ChunkOf(i)] || Protected(w.g[i])) continue;
                if(!Inside(offset) || Protected(id) || accept!=null && !accept(q,id,true))
                {
                    if(r.volume>0 && Protected(id) && offset.sqrMagnitude<=inner2)return null;
                    occupiedOffsets.Add(offset);
                    continue;
                }
                capturedParts.Add((b,vi,k));
                captured.Add((id,b.cellState[vi],b.vm[vi]));
            }
            if(capturedParts.Count>before) changedBodies.Add(b);
        }

        if(occupiedOffsets.Count!=0)sphere.RemoveAll(occupiedOffsets.Contains);
        // Только старая оболочка приносит с собой минимальное ядро.
        int core=Mathf.CeilToInt(r.volume);
        int size=Mathf.Min(sphere.Count,Mathf.Max(core,(captured.Count+ratio-1)/ratio));
        if(size==0) return null;
        sphere.Sort((a,b)=>a.sqrMagnitude.CompareTo(b.sqrMagnitude));
        Vector3Int min,max;
        if(form==null)
        {
            max=Vector3Int.one*Mathf.CeilToInt(Mathf.Sqrt(sphere[size-1].sqrMagnitude));
            min=-max;
        }
        else
        {
            min=max=sphere[0];
            for(int k=1;k<size;k++)
            {
                min=Vector3Int.Min(min,sphere[k]);
                max=Vector3Int.Max(max,sphere[k]);
            }
        }
        var dims=max-min+Vector3Int.one;
        int volume=dims.x*dims.y*dims.z;
        if(form!=null && volume>65536)
        {
            report?.Invoke("Сжатие вещества · габариты тела больше 65 536 клеток");
            return null;
        }
        var vox=new byte[volume];
        var states=new byte[vox.Length];
        var mass=new float[vox.Length];
        for(int k=0;k<size;k++)
        {
            var d=sphere[k]-min;
            int i=(d.y*dims.z+d.z)*dims.x+d.x;
            if(k<core)
            {
                vox[i]=material;
                if(isLiq[material]) mass[i]=Mathf.Min(1,r.volume-k);
            }
            else
            {
                // Равномерная выборка по всему захвату, включая дальнюю сторону.
                int sample=(int)((2L*(k-core)+1)*captured.Count/(2L*(size-core)));
                (vox[i],states[i],mass[i])=captured[sample];
            }
        }
        var position=middle+(Vector3)(min+max)*.5f;
        var ball=CreateBody(vox,mass,dims.x,dims.y,dims.z,position*vs,Quaternion.identity,
            Vector3.zero,Vector3.zero,states,center+min);
        if(ball==null) return null;
        ball.compressed=true;
        if(effects!=null)
        {
            effects.Flash(middle,light,1.5f,10);
            for(int j=0;j<compressionCells.Count;j+=Mathf.Max(1,compressionCells.Count/84))
            {
                w.Coords(compressionCells[j],out int x,out int y,out int z);
                effects.Pull(new Vector3(x+.5f,y+.5f,z+.5f),middle,light,true,ball.go.transform);
            }
            for(int j=0;j<capturedParts.Count;j+=Mathf.Max(1,capturedParts.Count/32))
            {
                var (part,_,k)=capturedParts[j];
                effects.Pull(part.go.transform.TransformPoint(part.pts[k])/vs,middle,light,true,ball.go.transform);
            }
            for(int j=0;j<ball.pointCount;j+=Mathf.Max(1,ball.pointCount/96))
                effects.OnBody(ball.go.transform,ball.pts[j],light);
        }
        foreach(int i in compressionCells)
        {
            ops.Clear(i);
            particles.ForgetDamage(i);
            w.TouchAwake(i);
        }
        // Сохраняем часть листа, не попавшую в выборку.
        foreach(var sheet in sheets)
        {
            w.panes.Break(sheet,null,default);
            foreach(var q in sheet.area.allPositionsWithin)
            {
                if(!w.In(q.x,q.y,q.z)) continue;
                int i=w.Idx(q.x,q.y,q.z);
                if(!compressedGlass.Contains(i) && w.chunkLoaded[w.ChunkOf(i)] && w.g[i]==0) ops.Create(i,reg.glass);
            }
        }
        foreach(var (body,index,_) in capturedParts)
        {
            body.vox[index]=body.cellState[index]=0;
            body.vm[index]=0;
        }
        foreach(var b in changedBodies)
        {
            // Отложенный Destroy не должен оставлять коллайдер в новом шаре.
            b.go.SetActive(false);
            Reshape(b);
        }
        changedBodies.Clear();
        capturedParts.Clear();
        stCount=0;
        CollectFootprint();
        RebuildCellMap();
        particles.combat?.VisitActors(actor=>{
            if(Overlaps(ball,actor)) (ball.insideAtCreation??=new()).Add(actor);
        });
        ball.rb.WakeUp();
        AbsorbedCount=captured.Count;
        CompressedSize=size;
        return ball.rb;
    }

    internal void StepRange(float dt)
    {
        if(w.rangeBodies!=this || dt<=0 || bodies.Count==0) return;
        BuildHalo(null);
        gameObject.scene.GetPhysicsScene().Simulate(dt);
        CollectFootprint(physicsStep:true);
        RebuildCellMap();
    }

    internal void DrawRange(System.Action<Vector3,byte> draw)=>DrawRange((p,id,_,_)=>draw(p,id),null);

    internal void DrawRange(System.Action<Vector3,byte,Quaternion,Vector3> draw,ImpactWaves waves)
    {
        foreach(var b in bodies)
        {
            if(!b.go) continue;
            bool deform=waves!=null && waves.AffectsBody(b.vox);
            var transform=b.go.transform;
            var rotation=transform.rotation;
            for(int i=0;i<b.pointCount;i++)
            {
                var p=b.pts[i];
                var scale=Vector3.one;
                if(deform && waves.TryBody(b.vox,b.ptsVox[i],out var pose))
                {
                    p+=pose.offset*b.vs;
                    scale=pose.scale;
                }
                draw(transform.TransformPoint(p)/b.vs,b.ptsMat[i],rotation,scale);
            }
        }
    }

    internal void CloseRange()
    {
        if(w.rangeBodies!=this) return;
        w.rangeBodies=null;
        SceneManager.UnloadSceneAsync(gameObject.scene);
    }
}
