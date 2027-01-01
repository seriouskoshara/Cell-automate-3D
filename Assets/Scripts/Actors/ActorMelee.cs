using UnityEngine;

// Один цикл для учебной цели и жителей. Видимость и дальность проверяет
// владелец боя, в том числе в кадре контакта, когда преграда уже могла измениться.
public partial class PlayerController
{
    PlayerController strikeTarget;
    Vector3? strikePoint;
    internal Vector3? StrikePoint=>Striking || ContactFrame?strikePoint:null;
    int strikePart;
    Vector3 strikeHeading;
    float strikeTime, contactTime;
    const float FollowThrough = .21f;
    internal bool Striking => contactTime > 0;
    internal bool WindingUp => Striking && strikeTime < contactTime;
    internal float StrikeProgress => WindingUp ? strikeTime/contactTime : 0;
    bool inReach;
    internal bool ContactFrame { get; private set; }
    internal Vector3 StrikeHeading=>strikeHeading;
    internal bool Threatens(PlayerController hero) => WindingUp && inReach && strikeTarget==hero && !life.Dead;

    internal bool Strike(float dt, PlayerController target, bool close, ref float cooldown, float period,
        float windup=0,float dot=CreatureProfile.StrikeDot,Vector3? obstacle=null,int attacker=0,Vector3? aim=null)
    {
        ContactFrame=false;
        if (life.Dead || dt<=0) return false;
        inReach = close;
        if (!Striking)
        {
            if (cooldown>0 || !obstacle.HasValue && (!close || target==null || target.life.Dead)) return false;
            cooldown = period;
            contactTime = windup>0?windup:CreatureProfile.ContactTime(species,period);
            strikeTime = 0;
            strikeTarget = obstacle.HasValue?null:target;
            strikePart=attacker;
            strikePoint=aim;
            strikeHeading = Vector3.ProjectOnPlane((obstacle??target.pos)-pos,Vector3.up).normalized;
            if (strikeHeading == Vector3.zero) strikeHeading = Visual.forward;
            w.sound?.Play("Whoosh",SoundBus.Effect,pos,.36f,8,species==Species.Human?.78f:1.15f);
            return false;
        }

        // A reassessment may select a replacement arm. It cannot inherit
        // a windup that the lost or reassigned branch already started.
        if(strikeTarget!=null && strikePart!=attacker)
        {
            BreakStrike();
            return false;
        }
        bool pending = WindingUp;
        strikeTime += dt;
        if (strikeTime>=contactTime+FollowThrough) contactTime=0;
        if (!pending || WindingUp) return false;
        ContactFrame=true;
        var victim = strikeTarget;
        strikeTarget = null;
        if (!close || victim==null || target!=victim || victim.life.Dead) return false;
        Vector3 offset = Vector3.ProjectOnPlane(victim.pos-pos,Vector3.up);
        return offset.sqrMagnitude < .0001f || Vector3.Dot(offset.normalized,strikeHeading)>=dot;
    }

    internal bool StrikePath(Vector3 point,float cell)
    {
        var low=pos+Vector3.up*Mathf.Max(cell,point.y-pos.y);
        return SightLine.Clear(w,reg,cell,low,point,out _);
    }

    internal void BreakStrike()
    {
        strikeTarget = null;
        strikePart=0;
        strikePoint=null;
        ContactFrame=false;
        contactTime = strikeTime = 0;
    }

    // Втягиваем плечо, выносим его к моменту контакта, затем возвращаемся в стойку.
    void StrikePose(out float load, out float thrust)
    {
        float progress=StrikeProgress;
        load=WindingUp ? Mathf.SmoothStep(0,1,progress/.6f)*Mathf.SmoothStep(1,0,(progress-.64f)/.36f) : 0;
        thrust=!Striking ? 0 : WindingUp ? Mathf.SmoothStep(0,1,(progress-.64f)/.36f)
            : Mathf.SmoothStep(1,0,(strikeTime-contactTime)/FollowThrough);
    }
}
