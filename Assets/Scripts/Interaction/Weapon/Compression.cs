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
    readonly List<int> compressionCells=new();
    readonly List<(byte id,byte state,float mass)> captured=new();
    readonly List<Vector3Int> sphere=new();
    readonly List<(Body body,int index)> capturedParts=new();
    readonly List<Body> changedBodies=new();
    readonly HashSet<WindowPanes.Pane> sheets=new();

    // Если шар родился прямо в персонаже, обычная проверка застревания
    // телепортировала бы его наверх. Разрешаем выйти только из этого шара.
    static bool Overlaps(Body b,PlayerController actor)
    {
        if(actor==null || actor.life.Dead) return false;
        var bounds=actor.Bounds;
        var t=b.go.transform;
        float reach=b.radius+b.vs;
        if(bounds.SqrDistance(t.position)>reach*reach) return false;
        bounds.Expand(b.vs-.0002f);
        foreach(var p in b.pts)
            if(bounds.Contains(t.TransformPoint(p))) return true;
        return false;
    }

    // Снимок сетки и подвижных тел. До успешного создания нового Rigidbody
    // не меняем ни единой клетки. Внутренний шар центрирован на попадании.
    internal bool Compress(Vector3Int center,GunRound r,byte material,FreeParticles particles,
        ShotEffects effects=null,Color light=default)
    {
        if(BudgetedBodies>=maxBodies || center.y<=0 || !w.In(center.x,center.y,center.z)) return false;
        int origin=w.Idx(center.x,center.y,center.z);
        bool Protected(byte id)=>id!=0 && (id==particles.hull || float.IsInfinity(reg.strength[id]));
        if(!w.chunkLoaded[w.ChunkOf(origin)] || Protected(w.g[origin])) return false;
        float outer2=r.CompressionRadius*r.CompressionRadius, inner2=r.radius*r.radius;
        int limit=Mathf.FloorToInt(r.CompressionRadius);
        var middle=(Vector3)center+Vector3.one*.5f;
        compressionCells.Clear();
        captured.Clear();
        sphere.Clear();
        capturedParts.Clear();
        changedBodies.Clear();
        sheets.Clear();

        for(int y=-limit;y<=limit;y++)
        for(int z=-limit;z<=limit;z++)
        for(int x=-limit;x<=limit;x++)
        {
            var d=new Vector3Int(x,y,z);
            int distance=d.sqrMagnitude;
            if(distance>outer2) continue;
            var q=center+d;
            if(q.y<=0 || !w.In(q.x,q.y,q.z)) continue;
            int i=w.Idx(q.x,q.y,q.z);
            if(!w.chunkLoaded[w.ChunkOf(i)]) continue;
            byte id=w.g[i];
            if(Protected(id)) continue;
            if(distance<=inner2) sphere.Add(d);
            if(id!=0)
            {
                compressionCells.Add(i);
                captured.Add((id,w.state[i],w.mass[i]));
            }
            if(reg.glass!=0 && w.PaneAt(i))
            {
                sheets.Add(w.panes.At(i));
                captured.Add((reg.glass,0,0));
            }
        }

        // Повторное попадание поглощает и старый шар. Перебираем исходные
        // воксели, т.к. несколько повёрнутых вокселей могут попасть в одну клетку.
        float vs=wc.voxelSize;
        foreach(var b in bodies)
        {
            if(!b.go) continue;
            var t=b.go.transform;
            float bound=(r.CompressionRadius+1)*vs+b.radius;
            if((t.position-middle*vs).sqrMagnitude>bound*bound) continue;
            int before=capturedParts.Count;
            for(int k=0;k<b.pts.Length;k++)
            {
                int vi=b.ptsVox[k];
                byte id=b.vox[vi];
                if(id==0) continue;
                var q=Vector3Int.FloorToInt(t.TransformPoint(b.pts[k])/vs);
                int distance=(q-center).sqrMagnitude;
                if(distance>outer2 || q.y<=0 || !w.In(q.x,q.y,q.z)) continue;
                int i=w.Idx(q.x,q.y,q.z);
                if(!w.chunkLoaded[w.ChunkOf(i)] || Protected(w.g[i])) continue;
                if(Protected(id))
                {
                    if(distance<=inner2) return false;
                    continue;
                }
                capturedParts.Add((b,vi));
                captured.Add((id,b.cellState[vi],b.vm[vi]));
            }
            if(capturedParts.Count>before) changedBodies.Add(b);
        }

        // Две поглощённые клетки дают одну. Основа занимает первые V мест
        // и даёт минимальное ядро при срабатывании в воздухе.
        int core=Mathf.CeilToInt(r.volume);
        int size=Mathf.Min(sphere.Count,Mathf.Max(core,(captured.Count+1)/2));
        if(size==0) return false;
        sphere.Sort((a,b)=>a.sqrMagnitude.CompareTo(b.sqrMagnitude));
        int extent=Mathf.CeilToInt(Mathf.Sqrt(sphere[size-1].sqrMagnitude));
        int width=extent*2+1;
        var vox=new byte[width*width*width];
        var states=new byte[vox.Length];
        var mass=new float[vox.Length];
        for(int k=0;k<size;k++)
        {
            var d=sphere[k]+Vector3Int.one*extent;
            int i=(d.y*width+d.z)*width+d.x;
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
        var ball=CreateBody(vox,mass,width,width,width,middle*vs,Quaternion.identity,
            Vector3.zero,Vector3.zero,states,center-Vector3Int.one*extent);
        if(ball==null) return false;
        ball.compressed=true;
        if(effects!=null)
        {
            effects.Flash(middle,light,1.5f,10);
            for(int j=0;j<compressionCells.Count;j+=Mathf.Max(1,compressionCells.Count/84))
            {
                w.Coords(compressionCells[j],out int x,out int y,out int z);
                effects.Pull(new Vector3(x+.5f,y+.5f,z+.5f),middle,light);
            }
            for(int j=0;j<capturedParts.Count;j+=Mathf.Max(1,capturedParts.Count/32))
            {
                var (part,vi)=capturedParts[j];
                int k=System.Array.IndexOf(part.ptsVox,vi);
                if(k>=0) effects.Pull(part.go.transform.TransformPoint(part.pts[k])/vs,middle,light);
            }
            for(int j=0;j<ball.pts.Length;j+=Mathf.Max(1,ball.pts.Length/96))
                effects.OnBody(ball.go.transform,ball.pts[j],light);
        }
        foreach(int i in compressionCells)
        {
            ops.Clear(i);
            particles.ForgetDamage(i);
            w.TouchAwake(i);
        }
        // Сохраняем ту часть листа, которая лежит за пределами сферы.
        foreach(var sheet in sheets)
        {
            w.panes.Break(sheet,null,default);
            foreach(var q in sheet.area.allPositionsWithin)
            {
                if((q-center).sqrMagnitude<=outer2 || !w.In(q.x,q.y,q.z)) continue;
                int i=w.Idx(q.x,q.y,q.z);
                if(w.chunkLoaded[w.ChunkOf(i)] && w.g[i]==0) ops.Create(i,reg.glass);
            }
        }
        foreach(var (body,index) in capturedParts)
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
        return true;
    }

    internal void StepRange(float dt)
    {
        if(w.rangeBodies!=this || dt<=0 || bodies.Count==0) return;
        BuildHalo(null);
        gameObject.scene.GetPhysicsScene().Simulate(dt);
        CollectFootprint();
        RebuildCellMap();
    }

    internal void DrawRange(System.Action<Vector3,byte> draw)
    {
        foreach(var b in bodies)
        {
            if(!b.go) continue;
            for(int i=0;i<b.pts.Length;i++)
                draw(b.go.transform.TransformPoint(b.pts[i])/b.vs,b.ptsMat[i]);
        }
    }

    internal void CloseRange()
    {
        if(w.rangeBodies!=this) return;
        w.rangeBodies=null;
        SceneManager.UnloadSceneAsync(gameObject.scene);
    }
}
