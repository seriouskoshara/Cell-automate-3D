using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;

// Стенд работает только в отдельной копии. Физика, окно, враги и получение предметов штатные.
[InitializeOnLoad]
public static class LootPlayCheck
{
    const string Key="Cell.LootCheck";
    public static void Journey()=>Start("route");
    public static void NodeJourney()=>Start("nodes");
    public static void Workshop()=>EditorApplication.delayCall+=()=>
    {
        try {Start("bench");}
        catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
    };
    public static void Sources()=>Start("sources");
    public static void Balance()=>Start("balance");
    public static void Visits()=>Start("visits");
    static void Start(string mode)
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Только пакетный запуск");
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var owner=Object.FindAnyObjectByType<WorldController>();
        owner.randomSeed=false;
        owner.seed=777;
        owner.occupiedPercent=55;
        owner.villageCatalog.controlStreet=true;
        owner.windowRadius=mode=="visits"?11:9;
        owner.settlement=SettlementMode.Impact;
        owner.remasteredWeapons=mode=="nodes";
        SessionState.SetString(Key,mode);
        EditorApplication.EnterPlaymode();
    }
    static LootPlayCheck()
    {
        EditorApplication.playModeStateChanged+=state=>
        {
            string mode=SessionState.GetString(Key,"");
            if(state!=PlayModeStateChange.EnteredPlayMode || mode=="")return;
            SessionState.EraseString(Key);
            var owner=Object.FindAnyObjectByType<WorldController>();
            int frame=Time.frameCount,first=frame;
            var start=EditorApplication.timeSinceStartup;
            JourneyRun route=null;
            bool waiting=false;
            void Tick()
            {
                if(frame==Time.frameCount)return;
                frame=Time.frameCount;
                try
                {
                    if(EditorApplication.timeSinceStartup-start>360)throw new TimeoutException(mode);
                    if(frame<first+14)return;
                    owner.JoinSimulation();
                    if(mode=="balance")owner.Population.TestBalance();
                    else if(mode=="sources")
                    {
                        if(!waiting){owner.Population.TestFurniture();waiting=true;return;}
                        owner.Population.TestSources();
                    }
                    else if(mode=="bench")
                    {
                        owner.TestLootBench();
                        LootBenchView.Check(owner.fieldWorkshop,owner.Population);
                    }
                    else
                    {
                        route??=new JourneyRun(owner,mode=="visits");
                        if(!route.Tick())return;
                    }
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(0);
                }
                catch(Exception e)
                {
                    Debug.LogException(e);
                    EditorApplication.update-=Tick;
                    EditorApplication.Exit(1);
                }
            }
            EditorApplication.update+=Tick;
        };
    }

    sealed class JourneyRun
    {
        readonly WorldController owner;
        readonly VillagePlan v;
        readonly PlayerController hero;
        readonly Queue<Vector3> waypoints=new();
        readonly float vs;
        readonly List<float> frames=new();
        readonly Vector3Int street;
        Vector3 Pos=>hero.pos/vs;
        int phase,stuck,steps,shots,nextReport,detours,peak,markers;
        bool firstPlate;
        float doorWait;
        readonly int junction;
        readonly bool visits;
        public JourneyRun(WorldController world,bool visits)
        {
            this.visits=visits;
            owner=world;v=owner.TestVillage;hero=world.Player;vs=owner.voxelSize;
            hero.scriptedWalk=true;
            var h=v.home;
            street=v.StreetPoint(h);
            junction=street.x;
            for(int i=0;i<8;i++)junction=v.MainX(v.RouteZ(junction));
            var estate=h.estate;
            var seen=new HashSet<EstatePlan.Space>();
            var path=new List<Vector2Int>();
            bool Route(EstatePlan.Space room)
            {
                if(!seen.Add(room))return false;
                Vector2Int Bend(EstatePlan.Opening op)=>op.normal.x==0?
                    new Vector2Int(op.at.x,room.target.y):new Vector2Int(room.target.x,op.at.y);
                path.Add(room.target);
                if(room==estate.Front.a){path.Add(Bend(estate.Front));return true;}
                foreach(var op in estate.openings)
                {
                    if(op.b==null||op.window||op.boarded||op.a!=room&&op.b!=room)continue;
                    var other=op.a==room?op.b:op.a;
                    if(seen.Contains(other))continue;
                    path.Add(Bend(op));
                    path.Add(op.normal.x==0?new Vector2Int(op.at.x,other.target.y):new Vector2Int(other.target.x,op.at.y));
                    if(Route(other))return true;
                    path.RemoveRange(path.Count-2,2);
                }
                path.RemoveAt(path.Count-1);
                return false;
            }
            if(!Route(estate.First(HousePlan.Room.Bedroom)))throw new InvalidOperationException("Нет прохода к выходу");
            foreach(var pt in path)Push(h.World(pt.x-h.X,1,pt.y-h.Z));
            Push(h.World(estate.Front.at.x-h.X,1,7-h.Z));
            Debug.Log($"Лут · старт {Pos}, кровать {h.bed}, улица {street}, перекрёсток {junction}");
        }
        void Push(Vector3Int p)=>waypoints.Enqueue(p+new Vector3(.5f,0,.5f));
        void Door()
        {
            var doors=BodyManager.Instance;
            if(!doors.TryOpenNearestDoor() && (!doors.TryUseNearestLock() || !doors.TryOpenNearestDoor()))
                throw new InvalidOperationException($"Створка недоступна · этап {phase} · {Pos}");
            doorWait=Time.time+1.25f;
        }
        void Move(Vector3 target)
        {
            var d=target-Pos;
            var old=Pos;
            hero.Step(.01f,0,vs,d.x*.35f,d.z*.35f,false);
            steps++;
            if((Pos-old).sqrMagnitude<.0000001f)stuck++;else stuck=0;
            if(stuck>70 && phase==1 && detours++<3)
            {
                // После открытия створка может перекрывать начало плановой дорожки.
                // Строим обход по загруженным клеткам с реальными коллайдерами.
                Detour();
                stuck=0;
            }
            if(stuck>90)throw new InvalidOperationException($"Преграда · этап {phase} · {Pos} → {target}");
        }
        void Detour()
        {
            var start=Vector3Int.FloorToInt(Pos);
            var end=Vector3Int.FloorToInt(waypoints.Last());
            end.y=start.y;
            var open=new SortedSet<(int score,int x,int z)>();
            var previous=new Dictionary<Vector3Int,Vector3Int>{{start,start}};
            var tried=new HashSet<Vector3Int>{start};
            open.Add((0,start.x,start.z));
            Vector3Int[] dirs={Vector3Int.forward,Vector3Int.right,Vector3Int.back,Vector3Int.left};
            while(open.Count>0 && tried.Count<25000)
            {
                var next=open.Min;open.Remove(next);
                var here=new Vector3Int(next.x,start.y,next.z);
                if(here==end)
                {
                    var path=new Stack<Vector3Int>();
                    for(var a=end;a!=start;a=previous[a])path.Push(a);
                    waypoints.Clear();
                    foreach(var pt in path)Push(pt);
                    Debug.Log($"Лут · обход от {start} до {end}, клеток {path.Count}");
                    return;
                }
                foreach(var d in dirs)
                {
                    var q=here+d;
                    if(!tried.Add(q))continue;
                    // Как при MoveHoriz, допускаем подъём с грунта на одну клетку.
                    var at=(q+new Vector3(.5f,0,.5f))*vs;
                    if(!hero.Fits(at,vs) && !hero.Fits(at+Vector3.up*vs,vs))continue;
                    previous[q]=here;
                    open.Add(((q-end).sqrMagnitude,q.x,q.z));
                }
            }
            throw new InvalidOperationException($"Нет обхода {start} → {end}, проверено {tried.Count}");
        }
        public bool Tick()
        {
            if(owner.Window.Error!=null)throw owner.Window.Error;
            var run=owner.Population;
            run.TestPeak(ref peak,ref markers);
            if(!firstPlate && run.RunArtifacts>0)
            {
                firstPlate=true;
                Debug.Log($"Лут · первая пластина · ходьба {steps*.01f:F1} с");
            }
            if(hero.life.Dead)throw new InvalidOperationException($"Гибель в {Pos} · {hero.life.Last.source}");
            if(run.won)
            {
                frames.Sort();
                Debug.Log($"Лут · макс. меток {markers}, эффектов {peak}, пластин {run.RunArtifacts}");
                Debug.Log($"PASS Л11 выход из деревни · ходьба {steps*.01f:F1} с · выстрелов {shots}, сдвигов {owner.Window.Shifts}, p95 {frames[(int)(frames.Count*.95f)]:F1} мс, память {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576} МБ");
                return true;
            }
            frames.Add(Time.unscaledDeltaTime*1000);
            if(Time.time<doorWait || owner.Window.Busy)return false;
            var grid=owner.Grid;
            for(int i=0;i<120;i++)
            {
                var pos=Pos;
                int x=Mathf.FloorToInt(pos.x),z=Mathf.FloorToInt(pos.z);
                if(Math.Abs(x-grid.MinX-grid.sx/2)>37 || Math.Abs(z-grid.MinZ-grid.sz/2)>37)return false;
                if(waypoints.Count>0)
                {
                    var pt=waypoints.Peek();
                    if(new Vector2(pt.x-pos.x,pt.z-pos.z).sqrMagnitude<(phase==1?.8f:.0016f))waypoints.Dequeue();
                    else Move(pt);
                    continue;
                }
                if(phase==0)
                {
                    Door();
                    foreach(var pt in v.PathToStreet(v.home))
                    {
                        Push(pt);
                        if(pt.z-v.HomeWicket.z==6 && Math.Abs(pt.x-v.HomeWicket.x)<=1)break;
                    }
                    phase++;return false;
                }
                if(phase==1){Door();Push(street);phase++;return false;}
                if(phase==2 && visits)
                {
                    run.TestNearby();
                    return true;
                }
                if(phase==2 && run.RouteAssembly())
                {
                    float power=owner.TestGun.nodes?.barrels[0].program.power??owner.TestGun.ContactPreview(1).energy;
                    Debug.Log($"PASS Л08 · сборка {power}, ходьба {steps*.01f:F1} с, {Pos}");
                    phase++;
                }
                if(phase==2 || phase==3)
                {
                    if(phase==3 && Math.Abs(junction-x)<4){phase++;continue;}
                    int tx=x+(phase==2?5:Math.Sign(junction-x)*5);
                    Move(new Vector3(tx+.5f,0,v.RouteZ(tx)+.5f));
                    if(phase==2 && i>=34)return false;
                }
                else
                {
                    float distance=Vector2.Distance(new Vector2(pos.x,pos.z),new Vector2(v.impact.x,v.impact.z));
                    if(distance>nextReport){nextReport+=800;Debug.Log($"Лут · трасса {distance:F0} · {pos}");}
                    var target=new Vector3(v.MainX(z-6)+.5f,0,z-5.5f);
                    if(phase==4 && distance>=v.InsideRadius-13)
                    {
                        run.TestOpenBreach(target-pos,ref shots);
                        phase++;
                        return false;
                    }
                    Move(target);
                    if(phase==5)
                    {
                        run.CheckExit(hero.pos,hero.radius,.01f);
                        if(run.won)return false;
                    }
                }
            }
            return false;
        }
    }
}
