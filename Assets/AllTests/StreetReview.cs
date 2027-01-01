#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;

// Только отдельный пакетный процесс. Ход часов ускоряется между отрезками,
// физика, Metal, камера и профайлер работают на одинаковых шагах времени.
[DefaultExecutionOrder(32000)]
public sealed class StreetReview:MonoBehaviour
{
    static int Number(string name,int fallback)
    {
        var args=Environment.GetCommandLineArgs();
        int i=Array.IndexOf(args,name);
        return i<0?fallback:int.Parse(args[i+1]);
    }
    static readonly int lot=Number("-streetSite",-1);
    static readonly int chance=Number("-streetRate",5);
    static readonly bool inspect=Number("-streetPanel",0)!=0;
    static readonly bool far=Number("-streetFar",0)!=0;
    public static bool Enabled=>Application.isBatchMode && (lot==4 || lot==17);
    public bool Done {get;private set;}
    public bool Failed {get;private set;}
    WorldController owner;
    RenderTexture surface;
    StreetPanel panel;
    sealed class StreetPanel:UnityEditor.EditorWindow
    {
        internal StreetReview review;
        void OnGUI()
        {
            if(!review || !review.owner.Inspecting) return;
            if(Event.current.type==EventType.MouseDown) review.clicks++;
            review.owner.inspector.Draw(review.owner.TestCamera);
            if(Event.current.type==EventType.Repaint) review.draws++;
        }
    }
    int frame,draws;
    readonly double[] times=new double[100];
    double last,peak;
    int[] roots;
    Vector3 start;
    VillagePopulation.Company meeting;
    VillagePopulation.Creature holder;
    VillagePopulation.Implement moved;
    int contacts,clicks;
    bool outside;
    public static void Prepare(WorldController world)
    {
        world.occupiedPercent=55;
        world.villageCatalog.controlStreet=true;
        world.villageCatalog.hour=19;
        world.evolution.division=chance*.01f;
        world.evolution.perLevel=.05f;
        world.graphics.cycle=true;
        world.graphics.hour=12;
        world.graphics.freezeTime=true;
        world.lockCameraDist=far?world.maxCameraDist:90;
    }
    internal static Vector3Int StartPoint(VillagePlan plan)
    {
        var p=plan.yards[lot].place;
        return p.center-p.inward*27+Vector3Int.up;
    }
    void Awake()
    {
        owner=GetComponent<WorldController>();
        Time.captureDeltaTime=1f/60;
    }
    // У пакетного редактора нет Game View. Тот же метод Draw исполняется
    // в отдельном окне IMGUI только внутри процесса контроля.
    void AttachPanel()
    {
        if(panel) return;
        panel=ScriptableObject.CreateInstance<StreetPanel>();
        panel.review=this;
        panel.position=new Rect(0,0,640,480);
        panel.ShowUtility();
    }
    void OnDestroy()
    {
        Time.captureDeltaTime=0;
        if(panel) panel.Close();
        if(!surface) return;
        if(owner && owner.TestCamera) owner.TestCamera.targetTexture=null;
        surface.Release();
        Destroy(surface);
    }
    void Save(string label)
    {
        var before=RenderTexture.active;
        var pixels=new Texture2D(surface.width,surface.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=surface;
            pixels.ReadPixels(new Rect(0,0,surface.width,surface.height),0,0);
            if(far) label+="-far";
            File.WriteAllBytes($"Logs/Site-{lot}-{chance}-{label}.png",pixels.EncodeToPNG());
        }
        finally { RenderTexture.active=before;Destroy(pixels); }
    }
    void LateUpdate()
    {
        if(Done || Failed || owner.Population==null) return;
        try { Advance(); }
        catch(Exception e) { Failed=true;Debug.LogException(e); }
    }
    void Advance()
    {
        owner.JoinSimulation();
        var p=owner.Population;
        var site=owner.TestVillage.yards[lot].place;
        var cam=owner.TestCamera;
        var player=owner.Player;
        if(!surface)
        {
            if(p.active.Count==0) return;
            start=player.pos;
            player.scriptedWalk=true;
            roots=p.active.Where(c=>c.meeting==site).Select(c=>c.root).ToArray();
            if(roots.Length!=site.seats.Count) throw new InvalidOperationException("С18 нет участников на площадке");
            if(site.garage) p.CheckAlcove(site);
            cam.enabled=false;
            cam.targetTexture=surface=new RenderTexture(1440,900,24);
            Debug.Log($"STREET №{lot} • участников {roots.Length} • сидят {p.active.Count(c=>c.seated>0)} • {SystemInfo.graphicsDeviceType}");
        }
        cam.Render();
        if(frame==1) { Save("meeting");p.Noise(player.pos,35); }
        if(frame==55) Save("exit");
        if(frame==100)
        {
            int left=p.active.Count(c=>roots.Contains(c.root) &&
                !site.Covers(Vector3Int.FloorToInt(c.position/owner.voxelSize)));
            Debug.Log($"STREET №{lot} • после шума с площадки вышли {left}/{roots.Length} • HP {player.life.HP}");
            if(left==0) throw new InvalidOperationException("С18 компания застряла");
        }
        if(lot==4 && frame>=100)
        {
            ReturnCheck(p,site);
            frame++;
            return;
        }
        if(frame>=100)
        {
            int minute=frame<230?63:127;
            int local=(frame-100)%130;
            if(local==0)
            {
                player.life.Reset();
                peak=0;draws=0;
                p.clock.Advance(minute*60-p.clock.elapsed,cycle=>
                {
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    p.Mutate(cycle);
                    peak=Math.Max(peak,timer.Elapsed.TotalMilliseconds);
                });
                owner.Inspect(inspect);
                if(inspect)
                {
                    owner.inspector.Select(p.active.FirstOrDefault(c=>c.Person));
                    AttachPanel();
                }
            }
            // Один и тот же отрезок вдоль дороги. Кадры прогрева в p95 не входят.
            player.pos=start+(Vector3)site.along*((local-65)*.55f*owner.voxelSize);
            if(local==27 && inspect) owner.inspector.Select(p.active.First(c=>c.Person));
            if(local==28 && minute==127) Save("crowd");
            if(panel)
            {
                panel.Repaint();
                panel.SendEvent(new Event {type=EventType.Repaint});
            }
            double now=Time.realtimeSinceStartupAsDouble;
            if(local>=30) times[local-30]=(now-last)*1000;
            last=now;
            if(local==129)
            {
                Array.Sort(times);
                Debug.Log($"STREET PERF lot={lot} minute={minute} rate={chance} F8={inspect} p95={times[94]:F2}ms median={times[49]:F2}ms heap={GC.GetTotalMemory(false)/1048576}MiB active={p.active.Count} far={p.all.Count-p.active.Count} archive={p.archive.Count} pulse={peak:F2}ms draws={draws}");
                if(inspect && draws<100) throw new InvalidOperationException($"С18 отрисовок панели {draws}");
                if(minute==127) Done=true;
            }
        }
        frame++;
    }

    // Уходим до выгрузки столешницы и возвращаемся через обычное окно мира.
    void ReturnCheck(VillagePopulation p,VillagePlan.StreetPlace site)
    {
        var grid=owner.Grid;
        var t=site.Top;
        var player=owner.Player;
        float vs=owner.voxelSize;
        if(frame==100)
        {
            owner.Inspect(true);
            AttachPanel();
            meeting=p.groups.Single(g=>g.place==site && g.Active(19));
            contacts=p.ties.Count;
            holder=p.active.First(c=>c.meeting==site && c.rifle==null && c.Alive);
            moved=p.tools.First(a=>a.holder==0);
            moved.position=holder.position;
            if(!p.TakeTool(holder,moved)) throw new InvalidOperationException("С18 не взят предмет");
            owner.inspector.Select(holder);
            owner.TestOperations.Clear(grid.Idx(t.x,t.y,t.z));
            return;
        }
        if(frame==108)
        {
            var point=new Vector2(30,40);
            foreach(var type in new[]{EventType.MouseDown,EventType.MouseUp})
                panel.SendEvent(new Event {type=type,mousePosition=point,button=0});
            if(clicks!=1 || owner.inspector.Focus!=holder)
                throw new InvalidOperationException($"С04 событие окна • кликов {clicks}");
            Debug.Log("PASS С04 MouseDown/MouseUp через IMGUI, выбор сохранён");
        }
        if(frame<126) return;
        if(!meeting.cancelled && meeting.place==site) throw new InvalidOperationException("С18 место всё ещё активно");
        bool loaded=grid.ContainsXZ(t.x,t.z);
        if(!loaded && !outside && holder.body==null)
        {
            outside=true;
            owner.inspector.ChooseYard(site.center);
            Debug.Log("STREET №4 • участок и держатель выгружены");
        }
        if(outside && loaded && grid.ContainsXZ(t.x-24,t.z) && grid.ContainsXZ(t.x+24,t.z))
        {
            if(grid.g[grid.Idx(t.x,t.y,t.z)]!=0 || moved.holder!=holder.id || holder.tool!=moved ||
               !p.lostSites.Contains(site.id) || meeting.initial!=site || p.ties.Count!=contacts ||
               !meeting.members.Contains(holder.root))
                throw new InvalidOperationException("С18 изменился снимок, предмет или разрушенный стол");
            Debug.Log("PASS С18 возврат • разрушение, предмет, исходная встреча и связи");
            Done=true;
            return;
        }
        int target=outside?t.x:t.x+grid.sx;
        int x=Mathf.Clamp(target,grid.MinX+32,grid.MaxX-32);
        int z=owner.TestVillage.RouteZ(x);
        player.pos=new Vector3(x+.5f,owner.TestVillage.WalkHeight(x,z)+1,z+.5f)*vs;
    }
}
internal sealed partial class VillagePopulation
{
    internal void CheckAlcove(VillagePlan.StreetPlace site)
    {
        Vector3 Point(int a,int b)=>((Vector3)site.Point(a,10,b)+Vector3.one*.5f)*vs;
        var target=Point(VillagePlan.StreetPlace.LeftSeat,0);
        var side=Point(-20,0);
        var road=Point(VillagePlan.StreetPlace.LeftSeat,-15);
        if(Clear(side,target) || Clear(side,target,true) || !Clear(road,target) || !Clear(road,target,true))
            throw new InvalidOperationException("С18 сектор за стеной и подход с дороги");
        Debug.Log("PASS С18 стена закрывает обзор и выстрел сбоку, вход с дороги виден");
    }
}
#endif
