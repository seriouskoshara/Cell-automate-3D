using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal struct Passage
    {
        internal Intent action;
        internal Vector3Int from,axis;
        internal GameObject door;
        internal int remaining;
    }

    internal sealed partial class Creature
    {
        internal readonly List<Vector3> path=new();
        internal Vector3 goal, plannedGoal, progressAt;
        internal float progressTime, retry;
        internal bool requested;
        internal Passage passage;
        internal float waitAtDoor,avoidTime,doorDelay;
        internal GameObject stuckDoor;
        internal Vector3 avoid,detour;
        internal Vector3 jumpAxis;
        internal float jumpTime;
        internal Vector3 takeoff,landing;
        internal Passage cut;

        internal void ClearPath()
        {
            path.Clear();
            passage=default;
            waitAtDoor=0;
        }
    }

    // Индекс узла — минимальный угол основания. Это сохраняет проход ровно
    // в диаметр и для чётной, и для нечётной ширины. Координаты мировые.
    static readonly Vector3Int[] directions={Vector3Int.right,Vector3Int.forward,Vector3Int.left,Vector3Int.back};
    readonly Queue<Creature> requests=new();
    struct Column
    {
        internal int rise;
        internal GameObject door;
        internal bool wood;
    }
    readonly Dictionary<Vector3Int,Column> floors=new();
    readonly Dictionary<Vector3Int,(int rise,GameObject door)> strips=new();
    readonly Dictionary<Vector3Int,(bool valid,int rise,GameObject door)> footprints=new();
    readonly Dictionary<Vector3Int,(Vector3Int parent,int cost,Intent action,GameObject door)> visited=new();
    readonly List<(Vector3Int cell,int cost,int rank)> frontier=new();
    const int RouteBudget=480;

    void ResetSurvey()
    {
        floors.Clear();
        strips.Clear();
        footprints.Clear();
    }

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

    // В течение одного поиска кэшируем пол и верх преграды по всей высоте
    // корпуса. Створка не служит опорой. Стекло и подвижные тела не рубим.
    Column Floor(Creature c,Vector3Int p)
    {
        if(floors.TryGetValue(p,out var result))return result;
        return floors[p]=ScanColumn(c,p);
    }

    Column ScanColumn(Creature c,Vector3Int p)
    {
        Column result=default;
        int height=Mathf.CeilToInt(c.body.height/vs);
        var blocked=new Column {rise=int.MaxValue};
        if(!world.In(p.x,p.y-1,p.z) || p.y+height>world.sy) return blocked;
        result.rise=-3;
        result.wood=true;
        // A column stays in the same slot up to the next Y chunk boundary.
        // Query the body index and window coverage once per span, and keep
        // the original bottom-to-top order for thresholds and doors.
        var bodies=BodyManager.InWorld(world);
        const int bits=VoxelWorld.ChunkBits,mask=VoxelWorld.ChunkMask;
        for(int dy=-Mathf.Min(3,p.y);dy<height;)
        {
            int y=p.y+dy;
            int i=world.Idx(p.x,y,p.z),chunk=i>>VoxelWorld.ChunkShift;
            if(!world.chunkLoaded[chunk]) {result=blocked;break;}
            bool panes=world.panes!=null && world.panes.Revision(chunk)!=0;
            var rows=bodies?.BodyRows(chunk);
            int end=Mathf.Min(height,(y|mask)+1-p.y);
            for(;dy<end;dy++,i+=1<<(2*bits))
            {
                if(panes && world.PaneAt(i)) {result=blocked;break;}
                byte id=world.g[i];
                bool solid=id!=0 && registry.BlocksActor(id,world.state[i]);
                if(rows!=null && (rows[(i&(VoxelWorld.ChunkVolume-1))>>bits]&(1<<(p.x&mask)))!=0 &&
                    bodies.Occupies(i,0,c.body))
                {
                    var leaf=dy>=0 && c.Person && c.CanGrip && c.intent!=Intent.Patrol ?
                        BodyManager.ResidentDoor(world,i) : null;
                    if(leaf && leaf!=c.stuckDoor) result.door=leaf;
                    else if(dy>0) {result=blocked;break;}
                    else solid=true;
                }
                if(!solid)continue;
                if(dy>=0 && !registry.woody[id])result.wood=false;
                result.rise=dy+1;
            }
            if(result.rise==int.MaxValue)break;
        }
        return result;
    }

    int Width(Creature c)=>Mathf.CeilToInt(c.burialSize.x>0 && c.body!=null?2*c.body.radius/vs:c.diameter);

    // Первая полоса клеток перед корпусом. Та же геометрия используется при ударе.
    static Vector3Int Front(Vector3Int from,Vector3Int axis,int width,int offset) =>
        from+new Vector3Int(axis.x==0?offset:axis.x>0?width:-1,0,axis.z==0?offset:axis.z>0?width:-1);

    int MaxRise(Creature c)
    {
        if(c.memory<=0 && c.intent!=Intent.Return || c.body.life.surface.Jump<=0 || c.body.Crouching) return 1;
        if(c.motor!=null?c.motor.Crawling || c.motor.supports==0:c.Person && c.life.tissue?.CanWalk==false)return 1;
        if(c.Person && c.CanGrip && c.LegPace>=1) return Mathf.FloorToInt(c.body.height/vs);
        if(!c.profile.JumpsObstacles && !(c.effects?.spring>=1) || c.body.gravity<=0) return 1;
        float launch=c.body.jumpSpeed*c.body.life.surface.Jump*c.life.jump;
        return Mathf.FloorToInt(launch*launch/(2*c.body.gravity*vs));
    }

    bool Footprint(Creature c,Vector3Int p,out int support,out GameObject door)
    {
        // Соседние маршруты подходят к одной площадке с разных сторон.
        // Полную ширину и натяжение сетки достаточно проверить один раз.
        if(!footprints.TryGetValue(p,out var result))
        {
            bool valid=CheckFootprint(c,p,out int rise,out var leaf);
            footprints[p]=result=(valid,rise,leaf);
        }
        support=result.rise;
        door=result.door;
        return result.valid;
    }

    bool CheckFootprint(Creature c,Vector3Int p,out int support,out GameObject door)
    {
        support=-3;
        door=null;
        int width=Width(c);
        // Adjacent footprints share entire strips. Retain the last door in
        // the original X/Z traversal order. ResetSurvey bounds the cache
        // to a single actor, width, and snapshot of the obstacles.
        for(int x=0;x<width;x++)
        {
            var start=p+new Vector3Int(x,0,0);
            if(!strips.TryGetValue(start,out var strip))
            {
                strip=(-3,null);
                for(int z=0;z<width;z++)
                {
                    var column=Floor(c,start+new Vector3Int(0,0,z));
                    if(column.door is not null)strip.door=column.door;
                    strip.rise=Mathf.Max(strip.rise,column.rise);
                    if(strip.rise==int.MaxValue)break;
                }
                strips[start]=strip;
            }
            if(strip.rise==int.MaxValue)return false;
            if(strip.door is not null)door=strip.door;
            support=Mathf.Max(support,strip.rise);
        }
        // У рабицы захват возможен за верхнюю перекладину. Проверка
        // натянутого полотна для прохода выполняется на высоте движения.
        if(support>1) return true;
        return !NetAt(c,p);
    }

    bool NetAt(Creature c,Vector3Int p) => BodyManager.NetBlocks(world,
        new Bounds(CellCenter(c,p)+Vector3.up*(c.body.height*.5f),c.body.Bounds.size));

    bool Level(Creature c,Vector3Int p) =>
        Footprint(c,p,out int rise,out var door) && !door && rise<=0;

    // Узкая ограда — одно ребро до места приземления, широкий уступ —
    // до опоры под серединой корпуса. Не заканчиваем путь на краю над ямой.
    bool Landing(Creature c,Vector3Int from,Vector3Int axis,int rise,out Vector3Int to)
    {
        int width=Width(c);
        var up=Vector3Int.up*rise;
        to=from+axis*(width+1);
        if(!Level(c,from+up) || !Level(c,from+axis+up)) return false;
        if(Footprint(c,to,out int floor,out var door) && !door && floor>=-2 && floor<=0 &&
            Level(c,to+up))
        {
            to.y+=floor;
            return floor==0 || Level(c,to);
        }
        to=from+axis*(width/2+1)+up;
        var center=Front(from,axis,width,width/2)+up;
        return Floor(c,center).rise==0 && Floor(c,center+axis).rise==0 && Level(c,to);
    }

    bool Traverse(Creature c,Vector3Int from,Vector3Int axis,int limit,out Vector3Int to,
        out Intent action,out GameObject door)
    {
        to=from+axis;
        action=Intent.Idle;
        if(!Footprint(c,to,out int rise,out door)) return false;
        if(door) action=Intent.OpenDoor;
        if(rise>1)
        {
            if(door) return false;
            if(rise<=limit && Landing(c,from,axis,rise,out to))
            {
                action=Intent.Climb;
                return true;
            }
            if(!CanChop(c) || NetAt(c,from+axis)) return false;
            int width=Width(c);
            for(int i=0;i<width;i++)
            {
                var face=Floor(c,Front(from,axis,width,i));
                if(!face.wood || face.door) return false;
            }
            // За тонкой деревянной перегородкой нужно место для всего тела.
            to=from+axis*(width+1);
            action=Intent.Chop;
            return Footprint(c,to,out int landing,out door) && !door && landing==0;
        }
        if(rise< -2)
        {
            // Спуск с ограды. Проверяем каждый слой до опоры и ограничиваем
            // глубину тем же перепадом, который можем преодолеть вверх.
            if(limit<=2 || door) return false;
            bool found=false;
            for(int d=3;d<=limit;d+=3)
            {
                var lower=to-Vector3Int.up*d;
                if(!Footprint(c,lower,out int floor,out var leaf) || leaf || floor>0) return false;
                if(floor< -2) continue;
                rise=floor-d;
                if(-rise>limit) return false;
                found=true;
                break;
            }
            if(!found) return false;
        }
        to.y+=rise;
        if(rise==0) return true;
        return Level(c,rise>0?from+Vector3Int.up:to) && (rise<=0 || Level(c,to));
    }

    Vector3 NodeOffset(Creature c) => new Vector3(1,0,1)*(.5f*Width(c));

    Vector3 CellCenter(Creature c,Vector3Int p) => ((Vector3)p+NodeOffset(c))*vs;

    void Plan(Creature c)
    {
        c.ClearPath();
        ResetSurvey();
        visited.Clear();
        frontier.Clear();
        c.plannedGoal=c.goal;
        Vector3Int Node(Vector3 pos) => Vector3Int.RoundToInt(pos/vs-NodeOffset(c));
        var start=Node(c.position);
        var end=Node(c.goal);
        int Horizontal(Vector3Int p) => Mathf.Abs(end.x-p.x)+Mathf.Abs(end.z-p.z);
        int Distance(Vector3Int p) => Horizontal(p)+Mathf.Abs(end.y-p.y);
        var best=start;
        int bestDist=Distance(best);
        Push(start,0,bestDist);
        visited[start]=(start,0,Intent.Idle,null);
        int limit=MaxRise(c);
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
                if(!Traverse(c,node.cell,axis,limit,out var next,out var action,out var leaf)) continue;
                if(c.tactics.Withdrawing && !EscapePassage(c,CellCenter(c,node.cell),CellCenter(c,next))) continue;
                if(c.avoidTime>0 && Flat(CellCenter(c,node.cell+axis)-c.avoid).sqrMagnitude<vs*vs*.5f) continue;
                int extra=action switch
                {
                    Intent.OpenDoor when visited[node.cell].door!=leaf => 22,
                    Intent.Climb => 60+10*Width(c),
                    Intent.Chop => 280+10*Width(c),
                    _=>0
                };
                int cost=node.cost+10+Mathf.Abs(next.y-node.cell.y)*3+extra;
                if(visited.TryGetValue(next,out var old) && old.cost<=cost) continue;
                visited[next]=(node.cell,cost,action,leaf);
                Push(next,cost,cost+Horizontal(next)*12);
            }
        }
        // Исчерпали именно доступную область, а не бюджет поиска. Точка
        // за стеной с опорой ещё не выход. Если нельзя выиграть хотя бы метр,
        // смена стороны обхода лишь гоняет бойца из угла в угол.
        if(bestDist>1 && frontier.Count==0 &&
            c.tactics.action is (Intent.Flee or Intent.Retreat or Intent.Regroup) && !CanOpenDistance(c))
        {
            if(c.morale.fleeing) HoldCorner(c);
            else EndAction(c);
            return;
        }
        // Восстанавливаем весь обход, включая отрезки, уводящие от цели.
        if(bestDist==0) c.detour=default;
        else if(bestDist>1 && (best==start || c.detour!=default)) best=AlongWall(c,start,end);
        for(var p=best;p!=start;p=visited[p].parent)
        {
            var edge=visited[p];
            c.path.Add(CellCenter(c,p));
            if(edge.action==Intent.Idle) continue;
            var delta=p-edge.parent;
            c.passage=new Passage { action=edge.action,from=edge.parent,door=edge.door,
                axis=new Vector3Int(System.Math.Sign(delta.x),0,System.Math.Sign(delta.z)),remaining=c.path.Count };
        }
        c.waypoint=c.position;
        c.retry=c.path.Count==0?.55f:.18f;
        c.progressAt=c.position;
        c.progressTime=0;
    }

    bool CanOpenDistance(Creature c)
    {
        var threat=c.morale.threat;
        float distance=Flat(c.position-threat).magnitude+1;
        foreach(var cell in visited.Keys)
            if(Flat(CellCenter(c,cell)-threat).sqrMagnitude>=distance*distance) return true;
        return false;
    }

    // Бюджет закончился напротив глухой стены. Выбираем достижимую точку
    // вдоль неё и сохраняем сторону, даже когда отметка осталась сбоку.
    Vector3Int AlongWall(Creature c,Vector3Int start,Vector3Int end)
    {
        var forward=Flat(end-start).normalized;
        if(forward==default) forward=Vector3.forward;
        if(c.detour==default) c.detour=Vector3.Cross(Vector3.up,forward)*(c.id%2==0?1:-1);
        var best=start;
        for(int side=0;side<2;side++)
        {
            float score=0;
            foreach(var pair in visited)
            {
                if(pair.Value.cost>140 || pair.Value.action!=Intent.Idle || !Loaded(CellCenter(c,pair.Key))) continue;
                var delta=pair.Key-start;
                float value=Vector3.Dot(delta,c.detour)-.4f*Mathf.Abs(Vector3.Dot(delta,forward));
                if(value<=score) continue;
                best=pair.Key;
                score=value;
            }
            if(best!=start) break;
            c.detour=-c.detour;
        }
        return best;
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
            long begin=PerfStats.Now();
            Plan(c);
            PerfStats.crowd.Slowest(PerfStats.Now()-begin,c.id,"маршрут");
            budget--;
        }
    }

    bool Straight(Creature c,Vector3 goal)
    {
        if(!EscapePassage(c,c.position,goal)) return false;
        var flat=Flat(goal-c.position);
        float distance=flat.magnitude;
        if(distance<.001f) return Mathf.Abs(goal.y-c.position.y)<vs;
        if(!Clear(c.body.Bounds.center,goal+Vector3.up*(c.body.height*.5f))) return false;
        // На свободном участке проверяем ближайшие шаги. Прежде чем срезать
        // поворот уже найденного пути, проверяем весь отрезок.
        float length=c.path.Count>0 ? distance : Mathf.Min(distance,Mathf.Max(5*vs,.24f*c.body.walkSpeed));
        int steps=Mathf.CeilToInt(length/vs);
        Vector3 step=flat.normalized*(length/steps);
        // This is a synchronous sweep. The preceding clear box needs no
        // further voxel tests. Blocked still checks continuous nets every time.
        var body=c.body;
        BoundsInt clear=default;
        for(int i=1;i<=steps;i++)
        {
            var p=c.position+step*i;
            if(!Loaded(p) || PlayerController.Blocked(world,registry,p,vs,body.radius,body.height,out _,body,clear))return false;
            clear=PlayerController.CellBox(p,vs,body.radius,body.height);
            if(!PlayerController.Blocked(world,registry,p-Vector3.up*vs,vs,body.radius,body.height,out _,body,clear))return false;
        }
        return true;
    }

    void Replan(Creature c,bool failed=false)
    {
        if(failed)
        {
            bool atPassage=c.passage.action!=Intent.Idle && c.path.Count==c.passage.remaining;
            c.avoid=atPassage ? CellCenter(c,c.passage.from+c.passage.axis) :
                Vector3.MoveTowards(c.position,c.waypoint,vs);
            if(atPassage && c.passage.action==Intent.OpenDoor) c.stuckDoor=c.passage.door;
            c.avoidTime=c.stuckDoor?3:1.6f;
            if(c.decision.sideTime>0) RememberFailure(c,c.decision.side);
            c.decision.firePoint=null;
            c.tacticTime=c.tactics.evadeTime=0;
            c.drive=default;
        }
        c.ClearPath();
        c.waypoint=c.position;
        c.retry=c.routeDelay=c.progressTime=0;
        if(c.requested) return;
        c.requested=true;
        requests.Enqueue(c);
    }

    Vector3 Cross(Creature c,float dt)
    {
        var step=c.passage;
        var b=c.body;
        var axis=(Vector3)step.axis;
        var start=CellCenter(c,step.from);
        c.progressTime=0;
        c.waypoint=c.path[^1];
        if(!EscapePassage(c,c.position,c.waypoint) ||
            (c.position-start).sqrMagnitude>vs*vs*1.5f || step.action==Intent.Chop && !CanChop(c))
        {
            Replan(c);
            return default;
        }
        c.intent=step.action;
        if(step.action==Intent.OpenDoor)
        {
            if(b.Fits(c.waypoint,vs)) { Replan(c); return default; }
            if(!step.door || !c.CanGrip || (c.waitAtDoor+=dt)>1.65f)
            {
                Replan(c,true);
                return default;
            }
            if((c.doorDelay-=dt)<=0)
            {
                BodyManager.InWorld(world)?.OpenForResident(b,axis,step.door);
                c.doorDelay=.3f;
            }
            // Сохраняем контакт и для створок, открываемых только толчком.
            b.Face(axis,dt,540);
            return axis*.35f;
        }
        // Не начинать замах или прыжок издалека после толчка, смены оружия
        // или изменения стены. Перепроверяем именно выбранную грань.
        if(step.action==Intent.Chop && c.cooldown>0)
        {
            c.drive=default;
            b.Face(axis,dt,540);
            return default;
        }
        ResetSurvey();
        if(!Traverse(c,step.from,step.axis,MaxRise(c),out var to,out var action,out _) ||
            action!=step.action || CellCenter(c,to)!=c.waypoint)
        {
            Replan(c);
            return default;
        }
        c.drive=default;
        c.facing=axis;
        if(step.action==Intent.Climb)
        {
            if(!b.Grounded) { Replan(c,true);return default; }
            c.jumpAxis=axis;
            c.takeoff=b.pos;
            c.landing=c.waypoint;
            c.jumpTime=0;
            c.requested=false;
            c.ClearPath();
            CancelAim(c);
            return axis;
        }
        b.Face(axis,dt,540);
        var target=ChopDestination(c);
        if(!target.HasValue) { Replan(c,true);return default; }
        c.cut=step;
        b.Strike(dt,null,false,ref c.cooldown,c.attackDelay,Windup(c),StrikeDot(c),target);
        return default;
    }

    // Удерживаем направление только до приземления. Перемещение, захват
    // уступа и прерывание от удара остаются в PlayerController.
    void JumpStep(Creature c,float dt)
    {
        var b=c.body;
        c.intent=Intent.Climb;
        c.jumpTime+=Mathf.Min(.05f,dt);
        var axis=c.jumpAxis;
        b.StepToLedge(dt,vs,axis,c.landing);
        if(b.Climbing || !b.Grounded && c.jumpTime<2) return;
        bool failed=Flat(b.pos-c.takeoff).sqrMagnitude<vs*vs*.5f;
        c.jumpAxis=default;
        c.waypoint=c.takeoff+axis*vs;
        Replan(c,failed);
    }

    Vector3 Steer(Creature c,Vector3 goal,float dt,bool stop)
    {
        c.goal=goal;
        c.retry-=dt;
        if((c.avoidTime-=dt)<=0) c.stuckDoor=null;
        if(stop || Flat(goal-c.position).sqrMagnitude<.0064f && Mathf.Abs(goal.y-c.position.y)<vs)
        {
            c.requested=false;
            c.routeDelay=c.progressTime=0;
            c.detour=default;
            c.ClearPath();
            c.waypoint=c.position;
            return Vector3.zero;
        }
        if(c.requested && c.path.Count==0) return default;
        c.progressTime+=dt;
        if(c.progressTime>.55f)
        {
            if(Flat(c.position-c.progressAt).sqrMagnitude<vs*vs*.5f)
            {
                Replan(c,true);
                return default;
            }
            c.progressTime=0;
            c.progressAt=c.position;
        }
        bool moved=Flat(goal-c.plannedGoal).sqrMagnitude>2.25f;
        if(c.routeDelay<=0)
        {
            c.routeDelay=.18f;
            if(c.avoidTime<=0 && Straight(c,goal))
            {
                c.requested=false;
                c.ClearPath();
                c.detour=default;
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
            // Обход стены меняет путь бегства, а не задачу жителя.
            if(c.detour!=default && !c.morale.fleeing) c.intent=Intent.Detour;
            while(c.resident!=null && c.path.Count>c.passage.remaining+1 &&
                Flat(c.path[^1]-c.position).sqrMagnitude<vs*vs*2.25f && Straight(c,c.path[^2]))
                c.path.RemoveAt(c.path.Count-1);
            while(c.path.Count>c.passage.remaining && Flat(c.path[^1]-c.position).sqrMagnitude<vs*vs*.16f)
                c.path.RemoveAt(c.path.Count-1);
            if(c.path.Count==0) { c.routeDelay=0; return Vector3.zero; }
            if(c.path.Count==c.passage.remaining) return Cross(c,dt);
            c.waypoint=c.path[^1];
        }
        var delta=Flat(c.waypoint-c.position);
        if(delta.sqrMagnitude<.0001f) return Vector3.zero;
        // Зона могла расшириться уже после построения маршрута.
        if(!EscapePassage(c,c.position,c.waypoint))
        {
            Replan(c);
            c.morale.reviewAt=0;
            return default;
        }
        // При высоком темпе движения не перепрыгиваем узлы поворота.
        var dir=delta.normalized;
        if(c.path.Count>0 && !c.body.Fits(c.waypoint,vs))
        {
            Replan(c);
            return default;
        }
        return dir*Mathf.Min(1,delta.magnitude/Mathf.Max(.001f,c.body.walkSpeed*Mathf.Min(dt,.05f)));
    }
}
