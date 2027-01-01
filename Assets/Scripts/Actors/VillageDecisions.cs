using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Долгая цель следует из контакта, памяти и самосохранения. Внутри боя
    // храним манёвр отдельно от текущего шага (Creature.intent).
    internal enum Purpose { Routine, Investigate, Fight, Protect, Survive }
    // Снимок после восприятия. Не читает тело скрытого противника.
    internal readonly struct Situation
    {
        internal readonly Vector3 mark;
        internal readonly float health,distanceSq,alcohol,fear;
        internal readonly int limbs,support,failedSide;
        internal readonly bool contact,remembered,exposed,angry,armed;

        internal Situation(Creature c)
        {
            contact=c.visible;
            remembered=contact || c.memory>0;
            mark=remembered?c.lastSeen:default;
            distanceSq=remembered?Flat(mark-c.position).sqrMagnitude:float.PositiveInfinity;
            health=c.life.HP/c.life.Max;
            limbs=c.missing;
            alcohol=c.alcohol;
            fear=c.morale.fear;
            support=c.friends;
            armed=c.rifle!=null;
            angry=c.anger>0 || c.furious;
            exposed=c.body!=null && !c.body.HiddenFromPlayer;
            failedSide=c.decision.failedTime>0?c.decision.failedSide:0;
        }
    }
    internal enum DecisionCause { None, Contact, Lost, Formation, Danger, Reload, Blocked,
        Exposed, Resume, Range, Weapon, Search, Passage, Ready, Injury }

    internal struct Decision
    {
        internal Intent plan;
        internal DecisionCause cause;
        internal float delay,remaining,exposure,sideTime,failedTime;
        internal float noiseDistance,followMark;
        internal int wing,side,failedSide;
        internal Vector3 failedAt;
        internal int reserveSteps;
        internal Vector3 reserveMark;
        internal bool flanking,intercepting;
        // Одна точка на текущий шаг стрелка. Пустая точка не превращается
        // в команду вернуться после толчка или смещения по инерции.
        internal Vector3? firePoint;
    }

    internal sealed partial class Creature
    {
        internal Decision decision;
        internal Situation situation;
        internal Purpose Objective;
        internal float taskHold;
        internal Creature ward;
    }

    // Задача задаёт допустимые действия. Смена позы, выстрел и шаг по
    // навигационному пути сами по себе не запускают новый выбор.
    static bool CanProtect(Creature c,Creature a,in Situation s,bool keeping)
    {
        if(a==null || a==c || a.body==null || !a.Alive || a.root==c.root) return false;
        if(c.Person)
            return c.tool!=null && a.Person && Flat(a.position-s.mark).sqrMagnitude<=(keeping?25:16);
        float radius=keeping?12:10;
        return (c.pack!=0 && c.pack==a.pack && Young(a.kind) ||
            c.kind==Species.Dog && c.owner!=0 && c.owner==a.root && a.morale.fleeing) &&
            Flat(a.position-c.position).sqrMagnitude<=radius*radius && Flat(a.position-s.mark).sqrMagnitude<=radius*radius;
    }

    Purpose SelectTask(Creature c,in Situation s,float dt)
    {
        c.taskHold=Mathf.Max(0,c.taskHold-dt);
        Purpose next;
        if(c.morale.fleeing || c.tactics.Withdrawing) next=Purpose.Survive;
        else if(!s.remembered) next=Purpose.Routine;
        else
        {
            next=s.contact?Purpose.Fight:Purpose.Investigate;
            bool guard=!Young(c.kind) && (c.pack!=0 || c.kind==Species.Dog && c.owner!=0 ||
                c.Person && c.tool!=null && s.contact && s.distanceSq>Mathf.Pow(Reach(c)+1,2)) &&
                !c.profile.CanDive && c.charge<=0 && c.tactics.action==Intent.Idle;
            if(guard && CanProtect(c,c.ward,s,true) && Clear(Eyes(c.body),Eyes(c.ward.body))) next=Purpose.Protect;
            else if(guard && (c.taskHold<=0 || c.Objective!=next))
            {
                foreach(var a in Near(s.mark,c.Person?4:10))
                    if(CanProtect(c,a,s,false) && (!c.Person || CloseTo(c,a)) && Clear(Eyes(c.body),Eyes(a.body)) &&
                        (!c.Person || c.body.Fits(Vector3.Lerp(a.position,s.mark,.6f),vs)))
                    {
                        c.ward=a;
                        next=Purpose.Protect;
                        break;
                    }
            }
        }
        if(next!=Purpose.Protect) c.ward=null;
        if(c.Objective!=next || c.taskHold<=0)
        {
            c.Objective=next;
            c.taskHold=next switch {
                Purpose.Survive=>c.morale.fleeing?(float)System.Math.Max(0,c.morale.holdUntil-dangerTime):c.tactics.left,
                Purpose.Fight or Purpose.Protect=>Commitment(c),
                Purpose.Investigate=>Mathf.Min(c.memory,1.35f),
                _=>0
            };
        }
        return next;
    }

    // Время до первого ответа и устойчивость решения независимы от частоты Sense.
    // Разброс одинаков для всех тел одной личности, без обращения к генератору мира.
    static float Reaction(Creature c)
    {
        float delay=c.kind switch
        {
            Species.Human when c.skill==Skill.Drunk => .62f,
            Species.Human when c.skill==Skill.Hunter => .19f,
            Species.Human when c.resident?.temper=="Пугливый" => .24f,
            Species.Human => .32f,
            Species.Dog or Species.Wolf or Species.Cat or Species.Fox => .11f,
            Species.Cow or Species.Horse => .38f,
            _ => .21f
        };
        delay+=.015f*(c.root%6)+.12f*Mathf.Min(c.alcohol,4);
        return delay/(1+.25f*c.Level(Mutation.Reflex));
    }

    static float Commitment(Creature c)
    {
        float seconds=c.resident?.temper switch
        {
            "Упрямый" => 2.8f,
            "Пугливый" => 1.15f,
            "Агрессивный" or "Безрассудный" => 1.6f,
            _ => c.Person ? 2 : 1.35f
        };
        return seconds+.08f*(c.root%5)+.2f*Mathf.Min(4,c.alcohol);
    }

    static void AdvanceDecision(Creature c,float dt)
    {
        ref var d=ref c.decision;
        if(d.delay>0) d.delay=Mathf.Max(0,d.delay-dt);
        if(d.followMark>0 && (d.followMark-=dt)<=0) EndFollowMark(c);
        if(d.remaining>0 && c.intent!=Intent.EvadeSight) d.remaining=Mathf.Max(0,d.remaining-dt);
        if(d.sideTime>0) d.sideTime=Mathf.Max(0,d.sideTime-dt);
        if(d.failedTime>0) d.failedTime=Mathf.Max(0,d.failedTime-dt);
        if(c.anger>0 || c.furious || c.tactics.rush) d.delay=0;
    }

    static void EndFollowMark(Creature c)
    {
        ref var d=ref c.decision;
        if(!c.visible && d.plan is (Intent.Strafe or Intent.Reposition))
        {
            d.firePoint=null;
            d.plan=Intent.Idle;
            d.remaining=c.tacticTime=0;
        }
        d.followMark=0;
    }

    // Состав первой тройки и смена оружия обязательны. Небольшие перестановки
    // внутри тройки не должны каждый раз разворачивать бойца на другой фланг.
    static void ChooseApproach(Creature c)
    {
        // У стрелка выбор зависит от реальной линии огня. Его фиксирует
        // Armed после проверки ствола, а не каждый новый расчёт строя.
        if(c.rifle!=null) return;
        ref var d=ref c.decision;
        ref var t=ref c.tactics;
        bool rush=t.rush || t.sawReload && (c.position-c.lastSeen).sqrMagnitude<64 &&
            c.resident?.temper!="Пугливый";
        if(rush || FailedSide(c,c.wing)) c.wing=0;
        var proposed=t.spacing!=Intent.Idle ? t.spacing :
            c.wing!=0 ? Intent.Flank : Intent.Pursue;
        if(!rush && d.remaining>0 && proposed is (Intent.Pursue or Intent.Flank) &&
            d.plan is (Intent.Pursue or Intent.Flank) && !FailedSide(c,d.wing))
        {
            c.wing=d.wing;
            return;
        }
        if(proposed==d.plan && c.wing==d.wing && d.remaining>0) return;
        d.plan=proposed;
        d.wing=c.wing;
        d.remaining=Commitment(c);
    }

    // Сторона всегда относительно направления от бойца к цели, в том числе
    // когда прицел игрока пересекает середину конуса.
    static void KeepSide(Creature c,int side)
    {
        ref var d=ref c.decision;
        if(d.side!=side || d.sideTime<=0) d.sideTime=Commitment(c);
        d.side=side;
    }

    static bool FailedSide(Creature c,int side)
    {
        ref var d=ref c.decision;
        return side!=0 && d.failedTime>0 && d.failedSide==side &&
            Flat(c.position-d.failedAt).sqrMagnitude<9;
    }

    static void RememberFailure(Creature c,int side)
    {
        ref var d=ref c.decision;
        d.failedSide=side;
        d.failedAt=c.position;
        d.failedTime=1.6f;
        d.sideTime=d.remaining=0;
        d.cause=DecisionCause.Blocked;
    }

    static float SidePreference(Creature c,int side)
    {
        if(FailedSide(c,side)) return -4;
        if(c.decision.sideTime<=0 || c.decision.side!=side) return 0;
        return c.resident?.temper switch { "Упрямый"=>2.6f, "Пугливый"=>.9f, _=>1.7f };
    }

    // Фиксируем результат только после движения. За один шаг навигация,
    // оружие и манёвр могут по очереди уточнить исполняемое действие.
    static DecisionCause Transition(Creature c,Intent prior) => c.intent switch
    {
        Intent.Assess => DecisionCause.Contact,
        Intent.Strike or Intent.Intercept or Intent.KeepRange => DecisionCause.Range,
        Intent.Ambush or Intent.Search => DecisionCause.Search,
        Intent.Investigate => prior==Intent.Assess || c.decision.cause==DecisionCause.Lost ?
            DecisionCause.Lost : DecisionCause.Search,
        Intent.OpenDoor or Intent.Climb or Intent.Chop or Intent.Detour => DecisionCause.Passage,
        Intent.EvadeSight => c.decision.failedTime>0 ? DecisionCause.Blocked : DecisionCause.Exposed,
        Intent.Fetch => DecisionCause.Weapon,
        Intent.Cover or Intent.Reload => DecisionCause.Reload,
        Intent.Flee or Intent.Hide or Intent.EscapeMaterial or Intent.Extinguish => DecisionCause.Danger,
        Intent.Regroup or Intent.Retreat => DecisionCause.Injury,
        Intent.Guard or Intent.SpringBack => DecisionCause.Danger,
        Intent.Reposition => DecisionCause.Blocked,
        Intent.Idle or Intent.Patrol or Intent.Return => DecisionCause.None,
        _ when prior==Intent.EvadeSight && c.visible && c.intent==c.decision.plan => DecisionCause.Resume,
        _ when prior==Intent.Assess => DecisionCause.Ready,
        _ when c.decision.failedTime>0 => DecisionCause.Blocked,
        _ => DecisionCause.Formation
    };
}
