using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal Vector3 diveStart,diveEnd;
        internal float diveTime,diveDuration,climb;
        internal bool diving;
    }

    // Стая заходит по очереди. Пролёт одной птицы оставляет время на
    // восстановление пинка даже при максимальном размере стаи.
    float diveDelay;

    static void PullUp(Creature c)
    {
        c.diving=false;
        c.climb=CreatureProfile.ClimbTime;
        c.cooldown=DivePause(c);
    }

    void FlyCrow(Creature c,Vector3 goal,float dt)
    {
        var b=c.body;
        var target=c.target;
        var delta=Flat(goal-b.pos);
        float distance=delta.magnitude;
        var heading=distance>.01f ? delta/distance : Vector3.forward;
        if(!c.morale.fleeing && !c.diving && c.climb<=0 && target!=null && c.visible && c.cooldown<=0 && diveDelay<=0 &&
            distance>=CreatureProfile.DiveNear && distance<=CreatureProfile.DiveFar &&
            b.pos.y>=target.pos.y+target.height)
        {
            // Фиксируем линию пролёта до снижения. Последнюю треть пути
            // птица проходит на высоте ботинка и уже не доворачивает за игроком.
            c.diveStart=b.pos;
            c.diveEnd=target.pos+Vector3.up*(target.height*.32f-b.height*.5f);
            c.rush=heading;
            c.diveTime=0;
            c.diveDuration=distance/DiveSpeed(c);
            c.diving=true;
            diveDelay=c.diveDuration+1;
            world.sound?.Play("Whoosh",SoundBus.Effect,b.pos,.65f,12,1.18f);
        }
        if(c.diving)
        {
            c.intent=Intent.Strike;
            c.diveTime+=dt;
            float t=Mathf.Min(1,c.diveTime/c.diveDuration);
            var next=Vector3.Lerp(c.diveStart,c.diveEnd,t);
            next.y=Mathf.SmoothStep(c.diveStart.y,c.diveEnd.y,t/CreatureProfile.DiveContact);
            if(target==null || target.life.Dead || b.life.impulse.sqrMagnitude>1 ||
                !b.Fly(next,vs,dt))
            {
                PullUp(c);
                return;
            }
            var point=b.Bounds.center;
            if(t>=CreatureProfile.DiveContact && target.Bounds.SqrDistance(point)<=b.radius*b.radius &&
                Clear(point,target.Bounds.center))
            {
                b.life.surface.Exchange(target.life.surface,registry.surfaces,dt,b,target);
                target.life.Hit(new ActorHit(ContactDamage(c),DamageType.Physical,"Пикирование вороны",point,c.rush));
                PullUp(c);
            }
            else if(t>=1) PullUp(c);
            return;
        }

        float altitude=c.morale.fleeing ? Mathf.Max(goal.y,c.spawn.y) :
            c.visible ? goal.y+4.5f+.27f*(c.id%5) : c.spawn.y;
        Vector3 velocity;
        if(c.climb>0)
        {
            c.climb-=dt;
            velocity=c.rush*4.8f;
        }
        else if(!c.morale.fleeing && c.visible && distance<7)
        {
            var tangent=Vector3.Cross(Vector3.up,heading);
            velocity=tangent*2.7f+heading*Mathf.Clamp((distance-5)*2,-4,4);
        }
        else velocity=heading*Mathf.Min(c.speed,distance/dt);
        velocity.y=Mathf.Clamp((altitude-b.pos.y)*4,-3,5);
        if(!b.Fly(b.pos+velocity*dt,vs,dt))
        {
            // Если забор или стена преградили путь, сначала набираем высоту.
            b.Fly(b.pos+Vector3.up*(4*dt),vs,dt);
        }
        if(!c.visible && distance>.1f) c.facing=heading;
    }
}

public partial class PlayerController
{
    // В воздухе нет ступенек и наземного ускорения. Как при перелезании,
    // проверяем весь путь объёма, а не только конечную точку.
    internal bool Fly(Vector3 next,float vs,float dt)
    {
        if(dt<=0)return true;
        life.NextMotion(0);
        var flight=(next-pos)/dt;
        float decay=Mathf.Exp(-1.6f*dt);
        next+=life.impulse*((1-decay)/1.6f);
        travelled=default;
        if(next.y+height>=w.sy*vs || !ClearMove(pos,next,vs))
        {
            momentum=life.impulse=default;
            return false;
        }
        // В момент гибели сохраняем и направление пикирования, и остаток
        // толчка. Повторно включать толчок в скорость полёта нельзя.
        vy=0;
        momentum=flight;
        life.impulse*=decay;
        travelled=next-pos;
        var heading=Vector3.ProjectOnPlane(travelled,Vector3.up);
        if(heading.sqrMagnitude<.00001f)heading=Vector3.ProjectOnPlane(Visual.forward,Vector3.up).normalized*dt;
        heading.y=Mathf.Clamp(travelled.y*.45f,-heading.magnitude,heading.magnitude);
        Face(heading,dt,475);
        pos=next;
        UpdateBody();
        return true;
    }
}
