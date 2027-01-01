using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Только решение о движении. Замах, перезарядка и пуля живут в прежнем такте.
    internal struct Tactics
    {
        internal Intent action,spacing;
        internal Vector3 point,direction,edge;
        internal Vector3 evade;
        internal float evadeTime;
        internal float next,left,lead,breath,retry,hp;
        internal bool reserve,holding,rush,checkedCover,sawReload;
        internal bool Withdrawing => action is Intent.Retreat or Intent.Flee or Intent.Hide or Intent.Regroup or Intent.SpringBack;
    }

    internal sealed partial class Creature
    {
        internal Tactics tactics;
        internal bool inCover;
    }

    // Доля HP для отхода, склонность к засаде, горизонт перехвата в секундах.
    static (float retreat,float ambush,float lead) Style(Creature c) => c.resident?.temper switch
    {
        "Осторожный" => (.46f, .85f, .55f),
        "Упрямый" => (.14f, .15f, .35f),
        "Агрессивный" => (.22f, .20f, .75f),
        "Безрассудный" => (0, 0, 0),
        "Пугливый" => (.62f, .65f, .3f),
        _ when c.kind is Species.Cat or Species.Fox => (.4f, .75f, .65f),
        _ when c.kind is Species.Dog or Species.Wolf => (.24f, .2f, .75f),
        _ => (0,0,.65f)
    };

    static void SetAction(Creature c,Intent action,Vector3 point,float seconds)
    {
        ref var t=ref c.tactics;
        t.action=action;
        if(t.Withdrawing || action==Intent.Ambush)
        {
            c.decision=default;
            c.decision.cause=action==Intent.Ambush ? DecisionCause.Search : DecisionCause.Danger;
            t.evadeTime=0;
        }
        t.spacing=Intent.Idle;
        t.point=point;
        t.left=seconds;
        t.breath=0;
        c.routeDelay=c.retry=0;
        c.ClearPath();
        c.requested=false;
        c.detour=default;
        c.waypoint=c.position;
    }

    static void EndAction(Creature c)
    {
        SetAction(c,Intent.Idle,c.position,0);
        c.tactics.next=0;
    }

    bool Footing(Creature c,Vector3 p) =>
        Loaded(p) && c.body.Fits(p,vs) && !c.body.Fits(p-Vector3.up*vs,vs);

    // До трёх коротких направлений. У стены лучше принять бой, чем бежать на месте.
    bool Backstep(Creature c,float distance,out Vector3 point,bool retreat=false)
    {
        var away=Flat(c.position-c.lastSeen).normalized;
        var side=Vector3.Cross(Vector3.up,away)*(c.id%2==0?1:-1);
        for(int i=0;i<3;i++)
        {
            var move=(i==0?away:away*.5f+side*(i==1?.86f:-.86f))*distance;
            point=c.position+move;
            if(retreat && (Unsafe(c,point) || !SafeSegment(c,c.position,point))) continue;
            if(move.sqrMagnitude>.1f && Footing(c,point) && Clear(c.body.Bounds.center,c.body.Bounds.center+move))
                return true;
        }
        point=c.position;
        return false;
    }

    void Withdraw(Creature c)
    {
        c.tactics.retry=10;
        // Запомнить место товарища в момент решения, без ссылки на выгружаемое тело.
        Creature friend=null;
        float best=64;
        foreach(var a in Near(c.position,8))
        {
            if(a==c || !a.Alive || a.growing>0 || a.morale.fleeing) continue;
            var offset=Flat(a.position-c.position);
            float d=offset.sqrMagnitude;
            if(d<4 || d>=best || Vector3.Dot(offset,c.facing)>=0) continue;
            if(!(c.company!=0 && a.company==c.company || a.root==c.owner || c.pack!=0 && a.pack==c.pack ||
                CloseTo(c,a))) continue;
            if(Unsafe(c,a.position) || !SafeSegment(c,c.position,a.position) ||
                !Clear(Eyes(c.body),Eyes(a.body))) continue;
            friend=a;
            best=d;
        }
        if(friend!=null) SetAction(c,Intent.Regroup,friend.position,4);
        else if(Backstep(c,3,out var point,true)) SetAction(c,Intent.Retreat,point,1.6f);
        else if(Unsafe(c,c.position) && ExitStep(c,false,out var step))
            SetAction(c,Intent.Retreat,step,1.6f);
    }

    // Край реальной преграды: с одной стороны ориентир закрыт, с другой виден.
    // Три точки, без поиска пути для каждой. По сплошной стене засады не расставляем.
    bool AmbushSpot(Creature c,out Vector3 point,out Vector3 edge)
    {
        point=c.position;
        edge=default;
        var eye=Eyes(c.body);
        var mark=c.lastSeen+Vector3.up*(6*vs);
        var side=Vector3.Cross(Vector3.up,Flat(mark-eye).normalized)*1.6f;
        bool exposed=Clear(eye,mark);
        for(int i=0;i<2;i++)
        {
            var offset=i==0?side:-side;
            if(!Footing(c,c.position+offset) || !Clear(eye,eye+offset) || Clear(eye+offset,mark)==exposed)
                continue;
            if(exposed) point+=offset;
            edge=(exposed?-offset:offset).normalized;
            return true;
        }
        return false;
    }

    void TryAmbush(Creature c,float chance)
    {
        ref var t=ref c.tactics;
        t.checkedCover=true;
        if(chance<=0 || c.memory<5 || c.rifle?.rounds==0 || Flat(c.position-c.lastSeen).sqrMagnitude<4) return;
        if(VoxelRenderer.Hash(village.Seed,c.id,c.patrolStep+c.cycle)>=chance) return;
        if(!AmbushSpot(c,out var point,out var edge)) return;
        int occupied=0;
        foreach(var a in Near(c.position,20))
            if(a.tactics.action==Intent.Ambush && a.Alive && (a.position-c.position).sqrMagnitude<400 &&
                (++occupied>=2 || (a.tactics.point-point).sqrMagnitude<4)) return;
        SetAction(c,Intent.Ambush,point,Mathf.Min(c.memory,5+c.id%8));
        t.edge=edge;
    }

    void ChooseTactic(Creature c,float dt)
    {
        ref var t=ref c.tactics;
        t.retry-=dt;
        if(ReactToMaterial(c,dt))return;
        if(c.morale.fleeing) { Escape(c); return; }
        if(!c.visible && c.memory<=0)
        {
            if(t.action!=Intent.Idle) EndAction(c);
            t.checkedCover=false;
            t.hp=c.life.HP/c.life.Max;
            return;
        }
        if(c.profile.CanDive || c.profile.CanCharge) return;
        if(t.action!=Intent.Idle && ((t.left-=dt)<=0 || c.anger>0)) EndAction(c);
        // Стрелкам нужно сразу знать о потере прикрывающего.
        if(c.visible && c.rifle!=null) Formation(c);
        // Ранение не ждёт дальнего такта. Обычная смена ролей остаётся редкой.
        if((t.next-=dt)>0 && (t.hp<=0 || c.life.HP>=t.hp*c.life.Max-.001f)) return;
        float distance=Flat(c.lastSeen-c.position).sqrMagnitude;
        t.spacing=Intent.Idle;
        t.next=(distance<100?.2f:distance<625?.4f:distance<2500?1:2)*(1+.025f*(c.id%7));
        var style=Style(c);
        t.rush=c.anger>0 || c.furious || c.traits.Contains(Mutation.Detonation);
        t.lead=c.traits.Contains(Mutation.Haste)?.85f:style.lead;
        if(c.visible && c.rifle==null) Formation(c);
        float hp=c.life.HP/c.life.Max;
        bool wounded=hp<(t.hp>0?t.hp:1);
        t.hp=hp;
        if(t.rush)
        {
            if(t.action!=Intent.Idle) EndAction(c);
            c.decision.delay=0;
            if(c.visible) ChooseApproach(c);
            return;
        }
        if(t.action==Intent.Ambush)
        {
            if(wounded || !Footing(c,t.point) ||
                Clear(t.point+Vector3.up*(.8f*c.body.height),c.lastSeen+Vector3.up*(6*vs))) EndAction(c);
            return;
        }
        if(t.Withdrawing)
        {
            if(Flat(t.point-c.position).sqrMagnitude<(t.action==Intent.Regroup?2.25f:.25f) || !Footing(c,t.point) ||
                t.action==Intent.Regroup && Unsafe(c,t.point) || !EscapePassage(c,c.position,t.point))
            {
                EndAction(c);
            }
            return;
        }
        if(!c.visible)
        {
            if(c.lightClue==LightClue.None && distance<=144 && !t.checkedCover && !wounded && !c.body.Striking)
                TryAmbush(c,style.ambush);
            return;
        }
        t.checkedCover=false;
        float threshold=style.retreat;
        if(c.traits.Contains(Mutation.Recovery)) threshold+=.15f;
        if(c.traits.Contains(Mutation.Vitality)) threshold*=.75f;
        if(wounded && t.retry<=0 && hp<threshold)
            Withdraw(c);
        if(t.Withdrawing) return;
        if(c.rifle==null && (t.reserve || Ranged(c))) SpaceOut(c,Mathf.Sqrt(distance));
        ChooseApproach(c);
    }
}
