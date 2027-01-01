using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

public partial class FreeParticles
{
    internal byte GraphMaterial(int i)=>pmat[i];
    internal uint GraphSerial(int i)=>visuals[i].seed;
    internal void GraphImpulse(int i,Vector3 delta){vx[i]+=delta.x;vy[i]+=delta.y;vz[i]+=delta.z;}
}
public partial class BodyManager
{
    internal IEnumerable<int> GraphCells=>cellMap.Keys;
    internal static Rigidbody GraphBody(VoxelWorld world,int i)
    {
        var m=InWorld(world);
        return m && m.cellMap.TryGetValue(i,out var hit)?hit.b.rb:null;
    }
}
internal sealed partial class ActorCombat
{
    internal float GraphUnit=>vs;
    internal PlayerController GraphPlayer=>player;
    internal IEnumerable<PlayerController> GraphActors()
    {
        if(player!=null && !player.life.Dead)yield return player;
        if(Enemy!=null && !Enemy.life.Dead)yield return Enemy;
        if(population==null)yield break;
        foreach(var c in population.active)if(c.Alive && c.body!=player && c.body!=Enemy)yield return c.body;
        foreach(var f in population.fragments)if(f.body!=null && !f.body.life.Dead)yield return f.body;
    }
}

public partial class Projectiles
{
    internal bool SameClass(byte id,byte other)=>id<reg.n && other<reg.n && reg.kind[id]==reg.kind[other];
    bool Loaded(Vector3Int p,out int i)
    {
        i=-1;
        if(!w.In(p.x,p.y,p.z))return false;
        i=w.Idx(p.x,p.y,p.z);return w.chunkLoaded[w.ChunkOf(i)];
    }
    readonly struct Candidate
    {
        internal readonly Vector3 point;
        internal readonly byte id;
        internal readonly int type,index;
        internal readonly PlayerController actor;
        internal readonly Rigidbody body;
        internal Candidate(Vector3 p,byte id,int type,int index=-1,PlayerController actor=null,Rigidbody body=null)
        {point=p;this.id=id;this.type=type;this.index=index;this.actor=actor;this.body=body;}
        internal long Key(FreeParticles fp)=>((long)type<<32) | (type==2?fp.GraphSerial(index):
            (uint)(actor?.GetHashCode()??(body?body.GetHashCode():index)));
        internal void Push(FreeParticles fp,Vector3 force)
        {
            if(type==2)fp.GraphImpulse(index,force);
            else if(actor!=null)actor.life.AddImpulse(actor.life.ExternalImpulse(force*fp.combat.GraphUnit));
            else if(body && !body.isKinematic)body.AddForce(force*.25f,ForceMode.VelocityChange);
        }
    }
    Candidate AtCell(Vector3Int c,int i)
    {
        if(BodyManager.ContactMaterial(w,i,out byte id,out _))
            return new Candidate(Center(c),id,1,i,body:BodyManager.GraphBody(w,i));
        return new Candidate(Center(c),w.g[i],0,i);
    }
    bool Accept(GunValues v,Node filter,Candidate item,int query=0)
    {
        if(filter==null)return true;
        switch(filter.kind)
        {
            case K.Target:return filter.value==item.type && (item.type!=0 || item.id!=0);
            case K.Filter:
                byte id=filter.links[1]!=0?v.Sample(filter,1).id:filter.links[0]!=0?v.Matter(filter,0):(byte)filter.interval;
                bool same=(filter.value&1)==0?item.id==id:SameClass(item.id,id);
                return same!=(filter.value>=2);
            case K.Inside:
                var shape=v.Shape(filter,0);
                var center=v.Vector(filter,1);
                if(item.type is 0 or 1)
                    return v.Mask(shape).Accept(CellAt(v.frame,item.point)-CellAt(v.frame,center),filter.value);
                Vector3 p=Quaternion.Inverse(v.Rotation)*(item.point-center);
                if(!shape.Contains(p))return filter.value==2;
                if(filter.value!=1)return filter.value==0;
                return !shape.Contains(p+Vector3.right) || !shape.Contains(p-Vector3.right) ||
                    !shape.Contains(p+Vector3.up) || !shape.Contains(p-Vector3.up) ||
                    !shape.Contains(p+Vector3.forward) || !shape.Contains(p-Vector3.forward);
            case K.Combine:
                // Один и тот же подфильтр может быть на обоих входах целого
                // дерева. Результат живёт строго до следующего кандидата.
                if(query==0)query=++v.filterQuery;
                if((v.filters??=new()).TryGetValue(filter.id,out var result) && result.query==query)return result.accepted;
                bool a=Accept(v,v.Input(filter,0),item,query);
                bool ok=filter.value==1?a || Accept(v,v.Input(filter,1),item,query):
                    a && Accept(v,v.Input(filter,1),item,query)==(filter.value==0);
                v.filters[filter.id]=(query,ok);
                return ok;
            default:return false;
        }
    }
    internal bool CheckPoint(GunValues v,Node filter,Vector3 point)
    {
        var c=CellAt(v.frame,point);
        if(!Loaded(c,out int i))return false;
        var item=AtCell(c,i);
        if((item.id!=0 || item.type==1) && Accept(v,filter,item))return true;
        foreach(var t in Moving(point,.88f))
            if((t.actor!=null && (point-t.point).sqrMagnitude<.0001f || Vector3Int.FloorToInt(t.point)==c) && Accept(v,filter,t))return true;
        return false;
    }
    IEnumerable<Candidate> Moving(Vector3 point,float radius,bool debris=true)
    {
        float r2=radius*radius;
        if(fp.combat!=null)foreach(var a in fp.combat.GraphActors())
        {
            float unit=fp.combat.GraphUnit;
            var at=a.Bounds.ClosestPoint(point*unit)/unit;
            if((point-at).sqrMagnitude<=r2)yield return new Candidate(at,0,a==fp.combat.GraphPlayer?4:3,actor:a);
        }
        if(!debris)yield break;
        for(int i=0;i<fp.count;i++)
        {
            var p=fp.Position(i);
            if((point-p).sqrMagnitude<=r2)yield return new Candidate(p,fp.GraphMaterial(i),2,i);
        }
    }
    static Vector3Int CellAt(GunFrame f,Vector3 p)=>f.contact && p==f.point?f.cell:Vector3Int.FloorToInt(p);
    static IEnumerable<Vector3Int> Region(GunValues v,GraphShape shape,Vector3 center,float radius)
    {
        var c=CellAt(v.frame,center);
        if(shape!=null)
        {
            foreach(var offset in v.Mask(shape).offsets)yield return c+offset;
            yield break;
        }
        int r=Mathf.FloorToInt(radius);
        for(int y=-r;y<=r;y++)for(int z=-r;z<=r;z++)for(int x=-r;x<=r;x++)
            if(x*x+y*y+z*z<=radius*radius)yield return c+new Vector3Int(x,y,z);
    }
    internal GraphShape ProjectSurface(GunValues v,Node n,GraphShape shape)
    {
        var points=new List<Vector3>();
        var f=v.frame;
        if(!f.contact)return GraphShape.Pack(points);
        var inward=-f.normal.normalized;
        var basis=Quaternion.FromToRotation(v.Rotation*Vector3.forward,inward)*v.Rotation;
        var unrotate=Quaternion.Inverse(v.Rotation);
        var columns=new HashSet<Vector2Int>();
        var surface=new Dictionary<Vector2Int,(int height,Vector3Int cell)>();
        var open=new Queue<Vector2Int>();
        var rotation=basis*Quaternion.AngleAxis(shape.roll,Vector3.forward);
        int depth=v.Set(n,0),step=v.Set(n,1);
        foreach(var lane in shape.lanes)
        {
            var xy=new Vector2Int(Mathf.RoundToInt(lane.offset.x*2),Mathf.RoundToInt(lane.offset.y*2));
            if(!columns.Add(xy))continue;
            var off=rotation*new Vector3(lane.offset.x,lane.offset.y,0);
            for(int j=-depth;j<=depth;j++)
            {
                var cell=f.cell+GraphShape.Mask.Cell(off+inward*j);
                if(!Loaded(cell,out int i))continue;
                var t=AtCell(cell,i);
                if(t.id==0 || reg.kind[t.id] is MatKind.Gas or MatKind.Effect)continue;
                if(Accept(v,v.Input(n,1),t))
                {
                    surface.Add(xy,(j,cell));
                    if(Mathf.Abs(j)<=step)open.Enqueue(xy);
                }
                break;
            }
        }
        // Глубина ограничивает луч, перепад — ступень между соседями.
        // На длинном склоне итоговый подъём может быть больше одной ступени.
        columns.Clear();
        Vector2Int[] sides={Vector2Int.left,Vector2Int.right,Vector2Int.up,Vector2Int.down};
        while(open.Count>0)
        {
            var xy=open.Dequeue();
            if(!columns.Add(xy))continue;
            var p=surface[xy];
            points.Add(Vector3Int.RoundToInt(unrotate*(Vector3)(p.cell-f.cell)));
            foreach(var d in sides)
            {
                var next=xy+d*2;
                if(surface.TryGetValue(next,out var q) && Mathf.Abs(q.height-p.height)<=step)open.Enqueue(next);
            }
        }
        return GraphShape.Pack(points);
    }
    bool Visible(Vector3 from,Vector3 to)
    {
        var first=Vector3Int.FloorToInt(from);
        var last=Vector3Int.FloorToInt(to);
        int steps=Mathf.CeilToInt((to-from).magnitude*3);
        for(int j=1;j<steps;j++)
        {
            var cell=Vector3Int.FloorToInt(Vector3.Lerp(from,to,(float)j/steps));
            if(cell==last)break;
            if(cell==first)continue;
            if(!Loaded(cell,out int i) || w.PaneAt(i) || reg.Walkable(w.g[i]) ||
                BodyManager.IsBodyCell(w,cell.x,cell.y,cell.z))return false;
        }
        return true;
    }

    // Дальняя выборка идёт от ближних чанков. После находки более далёкие
    // чанки можно пропустить при поиске ближайшей цели.
    void SearchCells(Vector3 center,float range,bool nearest,ref float best,System.Action<Candidate> consider)
    {
        const int size=VoxelWorld.ChunkSize;
        var chunks=new List<(float distance,Vector3Int start)>();
        var low=Vector3Int.FloorToInt((center-Vector3.one*range)/size);
        var high=Vector3Int.FloorToInt((center+Vector3.one*range)/size);
        for(int y=low.y;y<=high.y;y++)for(int z=low.z;z<=high.z;z++)for(int x=low.x;x<=high.x;x++)
        {
            var p=new Vector3Int(x,y,z)*size;
            if(!Loaded(p,out _))continue;
            var q=Vector3.Min(Vector3.Max(center,p),(Vector3)p+Vector3.one*size);
            float d=Vector3.Distance(q,center);
            if(d<=range)chunks.Add((d,p));
        }
        chunks.Sort((a,b)=>a.distance.CompareTo(b.distance));
        var manager=BodyManager.InWorld(w);
        bool bodies=manager && manager.HasContacts(w);
        foreach(var chunk in chunks)
        {
            if(nearest && chunk.distance>best)break;
            var p=chunk.start;
            for(int y=p.y;y<p.y+size;y++)for(int z=p.z;z<p.z+size;z++)for(int x=p.x;x<p.x+size;x++)
            {
                if(!w.In(x,y,z))continue;
                int i=w.Idx(x,y,z);
                if(w.g[i]==0 && (!bodies || !BodyManager.IsBodyCell(w,x,y,z)))continue;
                consider(AtCell(new Vector3Int(x,y,z),i));
            }
        }
    }

    internal GunValues.Reading Sense(GunValues v,Node n)
    {
        var f=v.frame;
        var r=new GunValues.Reading();
        if(n.kind==K.Sample)
        {
            var start=v.Vector(n,0);var dir=v.Vector(n,1);
            int depth=v.Set(n,1);
            for(int j=0;j<depth;j++)
            {
                var c=CellAt(f,start+dir*(v.Set(n,0)+j));
                if(!Loaded(c,out int i))continue;
                var item=AtCell(c,i);
                if(item.id==0)continue;
                r.sample=item.id;r.state=w.state[i];r.found=true;break;
            }
            return r;
        }
        int slot=n.kind==K.Print?1:0;
        var center=v.Vector(n,slot+1);var shape=v.Shape(n,slot);var filter=v.Input(n,slot+2);
        var origin=CellAt(f,center);
        if(n.kind is K.Print or K.Scan)
        {
            int extent=n.kind==K.Print?2:v.Set(n,0),step=n.kind==K.Print?1:v.Set(n,2);
            var points=new HashSet<Vector3Int>();
            var rotation=v.Rotation;
            var mask=shape==null?null:v.Mask(shape);
            int depth=n.kind==K.Print?0:extent;
            for(int z=-depth;z<=depth;z++)for(int y=-extent;y<=extent;y++)for(int x=-extent;x<=extent;x++)
            {
                var local=new Vector3Int(x,y,z);
                var offset=GraphShape.Mask.Cell(rotation*(Vector3)local*step);
                if(mask!=null && !mask.Accept(offset,0))continue;
                var c=origin+offset;
                if(!Loaded(c,out int i))continue;
                var t=AtCell(c,i);
                if(t.id==0 || reg.kind[t.id] is MatKind.Gas or MatKind.Effect || !Accept(v,filter,t))continue;
                points.Add(local);
            }
            if(n.kind==K.Scan && n.interval==1)
            {
                var connected=new HashSet<Vector3Int>();
                void Flood(Vector3Int p)
                {
                    if(!points.Contains(p) || !connected.Add(p))return;
                    Flood(p+Vector3Int.left);Flood(p+Vector3Int.right);Flood(p+Vector3Int.up);Flood(p+Vector3Int.down);
                    Flood(p+Vector3Int.forward);Flood(p+Vector3Int.back);
                }
                Flood(default);points=connected;
            }
            if(points.Count>0)
            {
                try
                {
                    r.shape=GraphShape.Pack(new List<Vector3Int>(points).ConvertAll(p=>(Vector3)p));
                    r.found=true;
                }
                catch(System.InvalidOperationException ex){f.run.Report(n.Def.name+" · "+ex.Message);}
            }
            return r;
        }
        bool find=n.kind==K.FindTarget;
        float range=v.Set(n,0),best=float.PositiveInfinity;
        int total=0;
        var seen=new HashSet<long>();
        var accepted=new HashSet<long>();
        void Consider(Candidate t)
        {
            Vector3 delta=t.point-center;
            float distance=delta.magnitude;
            if(find)
            {
                if(distance>range || t.type==0 && t.id==0 || filter==null && t.type!=3)return;
                float score=n.values[2]==0?distance:1-Vector3.Dot(f.axis,delta.normalized)+distance*.0001f;
                if(score>=best || !Accept(v,filter,t) || n.interval==1 && !Visible(center,t.point))return;
                r.found=true;r.point=t.point;r.count=distance;best=score;
                return;
            }
            if(n.interval==1 && t.type==0)return;
            long key=n.interval==1?t.Key(fp):t.index;
            if(seen.Add(key))total++;
            if((t.type!=0 || t.id!=0) && Accept(v,filter,t) && accepted.Add(key))r.count++;
        }
        if(!find || filter!=null && !(filter.kind==K.Target && filter.value>=2))
        {
            if(find && shape==null)SearchCells(center,range,n.values[2]==0,ref best,Consider);
            else foreach(var c in Region(v,shape,center,range))
                if(Loaded(c,out int i))Consider(AtCell(c,i));
        }
        bool debris=filter==null?!find:filter.kind!=K.Target || filter.value==2;
        foreach(var t in Moving(center,shape!=null?56:range,debris))
        {
            if(shape!=null && !shape.Contains(Quaternion.Inverse(v.Rotation)*(t.point-center)))continue;
            if(find || n.interval==1)Consider(t);
            else if(Loaded(Vector3Int.FloorToInt(t.point),out int i) && seen.Contains(i) &&
                Accept(v,filter,t) && accepted.Add(i))r.count++;
        }
        r.fraction=total==0?0:r.count/total;
        return r;
    }
}
