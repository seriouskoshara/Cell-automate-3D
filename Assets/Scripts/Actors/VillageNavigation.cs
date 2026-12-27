using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal readonly List<Vector3> path=new();
        internal Vector3 goal, plannedGoal, progressAt;
        internal float progressTime, retry;
        internal bool requested;
    }

    // Индекс узла — минимальный угол основания. Это сохраняет проход ровно
    // в диаметр и для чётной, и для нечётной ширины. Координаты мировые.
    static readonly Vector3Int[] directions={Vector3Int.right,Vector3Int.forward,Vector3Int.left,Vector3Int.back};
    readonly Queue<Creature> requests=new();
    readonly Dictionary<Vector3Int,int> floors=new();
    readonly Dictionary<Vector3Int,(Vector3Int parent,int cost)> visited=new();
    readonly List<(Vector3Int cell,int cost,int rank)> frontier=new();
    const int RouteBudget=480;

    void Push(Vector3Int p,int cost,int rank)
    {
        int i=frontier.Count;
        frontier.Add(default);
        while(i>0)
        {
            int parent=(i-1)/2;
            if(frontier[parent].rank<=rank) break;
            frontier[i]=frontier[parent];
            i=parent;
        }
        frontier[i]=(p,cost,rank);
    }

    (Vector3Int cell,int cost,int rank) Pop()
    {
        var next=frontier[0];
        var last=frontier[^1];
        frontier.RemoveAt(frontier.Count-1);
        if(frontier.Count==0) return next;
        int i=0;
        while(2*i+1<frontier.Count)
        {
            int child=2*i+1;
            if(child+1<frontier.Count && frontier[child+1].rank<frontier[child].rank) child++;
            if(frontier[child].rank>=last.rank) break;
            frontier[i]=frontier[child];
            i=child;
        }
        frontier[i]=last;
        return next;
    }

    // Кэш высот живёт один поиск. Колонка сообщает высоту ближайшей
    // опоры, отсутствие пола (-3) или препятствие (2).
    int Floor(Creature c,Vector3Int p)
    {
        if(floors.TryGetValue(p,out int result)) return result;
        if(!world.In(p.x,p.y-1,p.z) || p.y+c.height>=world.sy) return 2;
        result=-3;
        for(int dy=-Mathf.Min(3,p.y);dy<=c.height;dy++)
        {
            int i=world.Idx(p.x,p.y+dy,p.z);
            if(!world.chunkLoaded[world.ChunkOf(i)]) { result=2;break; }
            bool solid=world.PaneAt(i) || registry.BlocksActor(world.g[i],world.state[i]);
            if(!solid && BodyManager.IsBodyCell(p.x,p.y+dy,p.z))
                solid=!c.Person || !BodyManager.ResidentPassage(world,i);
            if(!solid) continue;
            if(dy==c.height && result<=0) break;
            if(dy>0) { result=2;break; }
            result=dy+1;
        }
        floors[p]=result;
        return result;
    }

    bool Traverse(Creature c,Vector3Int from,Vector3Int axis,out Vector3Int to)
    {
        to=from+axis;
        int width=Mathf.CeilToInt(c.diameter);
        int support=-3;
        for(int x=0;x<width;x++)
        for(int z=0;z<width;z++)
        {
            int rise=Floor(c,to+new Vector3Int(x,0,z));
            if(rise>1) return false;
            support=Mathf.Max(support,rise);
        }
        if(support< -2) return false;
        to.y+=support;
        if(support!=0)
        {
            // При подъёме проверяем запас над головой, при спуске — низ ступени.
            var elevated=from+Vector3Int.up;
            var at=CellCenter(c,support>0?elevated:to);
            if(!c.body.Fits(at,vs)) return false;
        }
        var center=CellCenter(c,to)+Vector3.up*(c.body.height*.5f);
        return !BodyManager.NetBlocks(world,new Bounds(center,c.body.Bounds.size));
    }

    static Vector3 NodeOffset(Creature c) =>
        new Vector3(1,0,1)*(.5f*Mathf.CeilToInt(c.diameter));

    Vector3 CellCenter(Creature c,Vector3Int p) => ((Vector3)p+NodeOffset(c))*vs;

    void Plan(Creature c)
    {
        c.path.Clear();
        floors.Clear();
        visited.Clear();
        frontier.Clear();
        c.plannedGoal=c.goal;
        Vector3Int Node(Vector3 pos) => Vector3Int.RoundToInt(pos/vs-NodeOffset(c));
        var start=Node(c.position);
        var end=Node(c.goal);
        int Distance(Vector3Int p) => Mathf.Abs(end.x-p.x)+Mathf.Abs(end.z-p.z)+Mathf.Abs(end.y-p.y);
        var best=start;
        int bestDist=Distance(best);
        Push(start,0,bestDist);
        visited[start]=(start,0);
        int budget=RouteBudget;
        while(frontier.Count>0 && budget-->0)
        {
            var node=Pop();
            if(node.cost!=visited[node.cell].cost) continue;
            int dist=Distance(node.cell);
            if(dist<bestDist) { bestDist=dist;best=node.cell; }
            if(dist==0) break;
            foreach(var axis in directions)
            {
                if(!Traverse(c,node.cell,axis,out var next)) continue;
                int cost=node.cost+10+Mathf.Abs(next.y-node.cell.y)*3;
                if(visited.TryGetValue(next,out var old) && old.cost<=cost) continue;
                visited[next]=(node.cell,cost);
                Push(next,cost,cost+Distance(next)*12);
            }
        }
        // Восстанавливаем весь обход, включая отрезки, уводящие от цели.
        for(var p=best;p!=start;p=visited[p].parent) c.path.Add(CellCenter(c,p));
        c.retry=c.path.Count==0?.55f:.18f;
        c.progressAt=c.position;
        c.progressTime=0;
    }

    void ProcessRoutes()
    {
        int budget=2;
        while(requests.Count>0 && budget>0)
        {
            var c=requests.Dequeue();
            if(!c.requested) continue;
            c.requested=false;
            if(!c.Alive || c.body==null || !Loaded(c.position)) continue;
            Plan(c);
            budget--;
        }
    }

    bool Straight(Creature c,Vector3 goal)
    {
        var flat=Flat(goal-c.position);
        float distance=flat.magnitude;
        if(distance<.001f) return true;
        if(!Clear(c.body.Bounds.center,goal+Vector3.up*(c.body.height*.5f))) return false;
        // На свободном участке проверяем ближайшие шаги. Прежде чем срезать
        // поворот уже найденного пути, проверяем весь отрезок.
        float length=c.path.Count>0 ? distance : Mathf.Min(distance,Mathf.Max(5*vs,.24f*c.body.walkSpeed));
        int steps=Mathf.CeilToInt(length/vs);
        Vector3 step=flat.normalized*(length/steps);
        for(int i=1;i<=steps;i++)
        {
            var p=c.position+step*i;
            if(!c.body.Fits(p,vs) || c.body.Fits(p-Vector3.up*vs,vs)) return false;
        }
        return true;
    }

    Vector3 Steer(Creature c,Vector3 goal,float dt,bool stop)
    {
        c.goal=goal;
        c.retry-=dt;
        if(stop || Flat(goal-c.position).sqrMagnitude<.0064f)
        {
            c.requested=false;
            c.routeDelay=0;
            c.path.Clear();
            return Vector3.zero;
        }
        c.progressTime+=dt;
        if(c.progressTime>.55f)
        {
            if(Flat(c.position-c.progressAt).sqrMagnitude<vs*vs*.5f)
            {
                c.path.Clear();
                c.retry=c.routeDelay=0;
            }
            c.progressTime=0;
            c.progressAt=c.position;
        }
        bool moved=Flat(goal-c.plannedGoal).sqrMagnitude>2.25f;
        if(c.routeDelay<=0)
        {
            c.routeDelay=.18f;
            if(Straight(c,goal))
            {
                c.requested=false;
                c.path.Clear();
                c.waypoint=goal;
                c.plannedGoal=goal;
                c.retry=0;
            }
            else if(c.path.Count==0 || moved)
            {
                if(c.path.Count==0) c.waypoint=c.position;
                if(!c.requested && c.retry<=0)
                {
                    c.requested=true;
                    requests.Enqueue(c);
                }
            }
        }
        if(c.path.Count>0)
        {
            while(c.resident!=null && c.path.Count>1 &&
                Flat(c.path[^1]-c.position).sqrMagnitude<vs*vs*2.25f && Straight(c,c.path[^2]))
                c.path.RemoveAt(c.path.Count-1);
            while(c.path.Count>0 && Flat(c.path[^1]-c.position).sqrMagnitude<vs*vs*.16f)
                c.path.RemoveAt(c.path.Count-1);
            if(c.path.Count==0) { c.routeDelay=0; return Vector3.zero; }
            c.waypoint=c.path[^1];
        }
        var delta=Flat(c.waypoint-c.position);
        if(delta.sqrMagnitude<.0001f) return Vector3.zero;
        // При высоком темпе движения не перепрыгиваем узлы поворота.
        var dir=delta.normalized;
        if(c.path.Count>0 && !c.body.Fits(c.waypoint,vs))
        {
            c.path.Clear();
            c.routeDelay=0;
        }
        return dir*Mathf.Min(1,delta.magnitude/Mathf.Max(.001f,c.body.walkSpeed*Mathf.Min(dt,.05f)));
    }
}
