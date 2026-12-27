using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal enum Intent { Idle, Patrol, Return, Investigate, Search, Pursue, Strike, Fetch, Strafe, Reload, Reposition, Cover, Call, Guard, Flank }

    internal sealed partial class Creature
    {
        internal Vector3 lastSeen,waypoint,spawn,facing,observedSpeed,aimPoint;
        internal float memory,think,routeDelay,cooldown,sampleAge,searchTime;
        internal bool visible;
        internal PlayerController target;
        internal Intent intent;
        internal double asleepSince;
        internal float rest,walkUntil;
        internal int patrolStep;
        internal Vector3 patrolPoint;
    }

    // В обычном забеге единственная цель — герой. Участники одной стороны
    // не попадают в этот список, но по-прежнему могут попасть под пулю.
    internal readonly List<PlayerController> opponents=new();

    static Vector3 Flat(Vector3 v) => new Vector3(v.x,0,v.z);
    static Vector3 Eyes(PlayerController b) => b.pos+Vector3.up*(b.height*.8f);

    void Alert(Creature c,Vector3 position,float duration)
    {
        bool same=c.memory>0 && Flat(c.lastSeen-position).sqrMagnitude<.25f;
        c.lastSeen=position;
        c.memory=Mathf.Max(c.memory,duration);
        if(!same) c.routeDelay=c.think=c.searchTime=c.walkUntil=0;
        if(c.body==null && clock!=null) c.asleepSince=clock.elapsed;
    }

    internal void Noise(Vector3 where,float range,int except=0)
    {
        foreach(var c in all)
        {
            if(!c.Alive || c.id==except || c.visible || (where-c.position).sqrMagnitude>range*range) continue;
            // Выстрел союзника не замещает более свежую информацию о самой цели.
            if(except!=0 && c.memory>0) continue;
            // За 6 с житель проходит около 14 м, а звук слышен на 48 м.
            // Дать время на дорогу к источнику и короткий осмотр, не обновляя
            // саму отметку при перемещении скрытого игрока.
            float travel=Flat(where-c.position).magnitude/Mathf.Max(1,c.speed);
            Alert(c,where,Mathf.Clamp(3+travel*1.25f,6,30));
            if(debug!=null)
            {
                debug.lastNoise[c.id]=where;
                debug.Log(c,$"Шум от #{except} • {where}");
            }
        }
    }

    // DDA в координатах клеток. На границе окна нельзя видеть неизвестную колонку.
    bool Clear(Vector3 a,Vector3 b,bool bullet=false)=>Clear(a,b,out _,bullet);

    bool Clear(Vector3 a,Vector3 b,out int obstacle,bool bullet=false)
    {
        obstacle=-1;
        Vector3 p=a/vs,q=b/vs,d=q-p;
        Vector3Int cell=Vector3Int.FloorToInt(p),end=Vector3Int.FloorToInt(q);
        int sx=d.x>0?1:-1,sy=d.y>0?1:-1,sz=d.z>0?1:-1;
        float Step(float v) => v==0 ? float.PositiveInfinity : 1/Mathf.Abs(v);
        float First(float x,int i,float v) => v==0 ? float.PositiveInfinity : (i+(v>0?1:0)-x)/v;
        float dx=Step(d.x),dy=Step(d.y),dz=Step(d.z);
        float tx=First(p.x,cell.x,d.x),ty=First(p.y,cell.y,d.y),tz=First(p.z,cell.z,d.z);
        while(true)
        {
            if(!world.In(cell.x,cell.y,cell.z)) return false;
            int index=world.Idx(cell.x,cell.y,cell.z);
            byte id=world.g[index];
            if(!world.chunkLoaded[world.ChunkOf(index)] || world.PaneAt(index) ||
               BodyManager.IsBodyCell(cell.x,cell.y,cell.z)) return false;
            if(bullet ? !Projectiles.Passable(registry,id,0) : registry.Walkable(id))
            {
                obstacle=index;
                return false;
            }
            if(cell==end) return true;
            if(cell.x==end.x) tx=float.PositiveInfinity;
            if(cell.y==end.y) ty=float.PositiveInfinity;
            if(cell.z==end.z) tz=float.PositiveInfinity;
            if(tx<=ty && tx<=tz) { cell.x+=sx;tx+=dx; }
            else if(ty<=tz) { cell.y+=sy;ty+=dy; }
            else { cell.z+=sz;tz+=dz; }
        }
    }

    bool See(Creature c,PlayerController foe,out Vector3 point)
    {
        var eye=Eyes(c.body);
        point=foe.Bounds.center;
        var to=point-eye;
        float radius=Sight(c);
        if(to.sqrMagnitude>radius*radius) return false;
        if(to.sqrMagnitude>CreatureProfile.NearSight*CreatureProfile.NearSight && c.memory<=0 &&
            Vector3.Dot(c.facing,Flat(to).normalized)<CreatureProfile.SightDot) return false;
        if(Clear(eye,point)) return true;
        point=Eyes(foe);
        if(Clear(eye,point)) return true;
        point=foe.pos+Vector3.up*(foe.height*.22f);
        return Clear(eye,point);
    }

    void ForgetSight(Creature c)
    {
        if(c.diving) PullUp(c);
        c.target=null;
        c.wing=0;
        c.support=false;
        c.visible=false;
        c.observedSpeed=default;
        c.strideTime=c.tacticTime=c.shotFlash=0;
        c.callTime=0;
        CancelAim(c);
    }

    void Sense(Creature c,float dt)
    {
        c.sampleAge+=dt;
        c.memory=Mathf.Max(0,c.memory-dt);
        c.think-=dt;
        if(c.target!=null && (c.target.life.Dead || !opponents.Contains(c.target))) c.think=0;
        if(c.think>0) return;
        c.think=(c.visible?.075f:.16f)+(c.id%5)*.009f;
        PlayerController found=null;
        Vector3 contact=default;
        float best=float.PositiveInfinity;
        foreach(var foe in opponents)
        {
            if(foe==null || foe.life.Dead || foe==c.body) continue;
            float score=(foe.pos-c.position).sqrMagnitude*(foe==c.target?.7f:1);
            if(score>=best || !See(c,foe,out var point)) continue;
            found=foe;
            contact=point;
            best=score;
        }
        if(found==null)
        {
            if(c.visible) ForgetSight(c);
            return;
        }
        if(found!=c.target)
        {
            ForgetSight(c);
            c.routeDelay=0;
        }
        else if(c.sampleAge>0)
        {
            var velocity=Flat(found.pos-c.lastSeen)/c.sampleAge;
            c.observedSpeed=velocity.sqrMagnitude>144 ? Vector3.zero : Vector3.Lerp(c.observedSpeed,velocity,.78f);
        }
        c.sampleAge=0;
        c.target=found;
        c.walkUntil=0;
        c.visible=true;
        c.aimPoint=contact;
        c.facing=Flat(contact-c.position).normalized;
        c.lastSeen=found.pos;
        c.memory=MemoryDuration(c);
        c.searchTime=0;
    }

    Vector3 Destination(Creature c,float dt)
    {
        if(c.visible) { c.intent=Intent.Pursue; return c.lastSeen; }
        if(c.memory>0)
        {
            if(c.searchTime<=0 && (c.position-c.lastSeen).sqrMagnitude>1.3f*1.3f)
            {
                c.intent=Intent.Investigate;
                return c.lastSeen;
            }
            c.intent=Intent.Search;
            c.searchTime+=dt;
            // Обследуем окрестность последней отметки. Координаты скрывшейся цели не читаются.
            int turn=Mathf.FloorToInt(c.searchTime/1.35f);
            var dir=Quaternion.Euler(0,c.id*137+turn*112,0)*Vector3.forward;
            return c.lastSeen+dir*(1.6f+.35f*(turn%3));
        }
        c.searchTime=0;
        if(c.meeting!=null && !c.meeting.pier)
        {
            bool near=Flat(c.position-c.spawn).sqrMagnitude<.09f;
            c.intent=near?Intent.Idle:Intent.Return;
            return near?c.position:c.spawn;
        }
        if(c.walkUntil>0)
        {
            c.walkUntil-=dt;
            if(Flat(c.position-c.patrolPoint).sqrMagnitude>.09f && c.walkUntil>0)
            {
                c.intent=Intent.Patrol;
                return c.patrolPoint;
            }
            c.walkUntil=0;
            c.rest=1.5f+.45f*(c.id%5);
        }
        // Короткие обходы своего двора. После тревоги сначала вернуться домой.
        if(Flat(c.position-c.spawn).sqrMagnitude>25 ||
            (c.intent!=Intent.Idle && c.intent!=Intent.Patrol && Flat(c.position-c.spawn).sqrMagnitude>.36f))
        {
            c.intent=Intent.Return;
            return c.spawn;
        }
        c.intent=Intent.Idle;
        if((c.rest-=dt)<=0)
        {
            c.rest=2+(c.id%6)*.5f;
            float radius=c.pen!=null ? 1.4f : c.Person ? 2.25f : 4;
            float yaw=(c.id*71+137*++c.patrolStep)%360;
            var point=c.spawn+Quaternion.Euler(0,yaw,0)*Vector3.forward*radius;
            if(Loaded(point) && c.body.Fits(point,vs) &&
                (c.kind==Species.Crow || !c.body.Fits(point-Vector3.up*vs,vs)) &&
                Clear(c.body.Bounds.center,point+Vector3.up*(c.body.height*.5f)))
            {
                c.patrolPoint=point;
                c.walkUntil=4;
            }
        }
        return c.position;
    }
}

internal sealed partial class VillagePopulation
{
    // Только стенд Village. Здесь нельзя читать сетку во время фоновой симуляции.
    internal void DrawBehaviour(Camera cam)
    {
        if(!cam || Event.current.type!=EventType.Repaint) return;
        var original=GUI.color;
        var matrix=GUI.matrix;
        Vector2 ScreenPoint(Vector3 point)
        {
            var p=cam.WorldToScreenPoint(point);
            return new Vector2(p.x,Screen.height-p.y);
        }
        void Line(Vector2 a,Vector2 b,Color color)
        {
            Vector2 d=b-a;
            if(d.sqrMagnitude<1) return;
            GUI.color=color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y,d.magnitude,2),Texture2D.whiteTexture);
            GUI.matrix=matrix;
        }
        foreach(var c in active)
        {
            if(!c.Alive) continue;
            var at=cam.WorldToViewportPoint(c.body.Bounds.center);
            if(at.z<=0 || at.x<0 || at.x>1 || at.y<0 || at.y>1) continue;
            var start=ScreenPoint(c.position);
            var from=start;
            for(int i=c.path.Count-1;i>=0;i--)
            {
                var next=ScreenPoint(c.path[i]);
                Line(from,next,Color.cyan);
                from=next;
            }
            if(c.path.Count==0 && c.intent!=Intent.Idle) Line(start,ScreenPoint(c.waypoint),Color.cyan);
            if(c.visible) Line(ScreenPoint(Eyes(c.body)),ScreenPoint(c.aimPoint),Color.red);
            else if(c.memory>0) Line(start,ScreenPoint(c.lastSeen),Color.yellow);
            string label=c.intent switch
            {
                Intent.Patrol=>"Обход", Intent.Return=>"Домой", Intent.Investigate=>"Проверка",
                Intent.Search=>"Поиск", Intent.Pursue=>"Погоня", Intent.Strike=>"Удар", Intent.Fetch=>"За ружьём",
                Intent.Strafe=>c.support?"Прикрытие":"Смещение", Intent.Reload=>"Заряжает", Intent.Reposition=>"Манёвр", Intent.Cover=>"В укрытие",
                Intent.Call=>"Зов", Intent.Guard=>"Защита", Intent.Flank=>"Фланг", _=>"Покой"
            };
            GUI.color=original;
            var top=ScreenPoint(Eyes(c.body));
            GUI.Box(new Rect(top.x-60,top.y-25,120,21),$"#{c.id} {label}"+(c.rifle!=null?$" · {c.rifle.rounds}":""));
        }
        GUI.color=original;
        GUI.Box(new Rect(Screen.width*.5f-210,96,420,22),$"Путь — голубой   Цель — красный   Память — жёлтый   Очередь {requests.Count}");
    }
}
