using UnityEngine;

// Один цикл для учебной цели и жителей. Видимость и дальность проверяет
// владелец боя, в том числе в кадре контакта, когда преграда уже могла измениться.
public partial class PlayerController
{
    PlayerController strikeTarget;
    Vector3 strikeHeading;
    float strikeTime, contactTime;
    const float FollowThrough = .21f;
    internal bool Striking => contactTime > 0;
    internal bool WindingUp => Striking && strikeTime < contactTime;
    internal float StrikeProgress => WindingUp ? strikeTime/contactTime : 0;
    bool inReach;
    internal bool Threatens(PlayerController hero) => WindingUp && inReach && strikeTarget==hero && !life.Dead;

    internal bool Strike(float dt, PlayerController target, bool close, ref float cooldown, float period)
    {
        if (life.Dead || dt<=0) return false;
        inReach = close;
        if (!Striking)
        {
            if (!close || cooldown>0 || target==null || target.life.Dead) return false;
            float lead = species switch
            {
                Species.Human => .32f,
                Species.Bull or Species.Boar or Species.Ram or Species.Buck or Species.Cow or Species.Horse => .4f,
                _ => .21f
            };
            cooldown = period;
            contactTime = Mathf.Min(lead,period*.55f);
            strikeTime = 0;
            strikeTarget = target;
            strikeHeading = Vector3.ProjectOnPlane(target.pos-pos,Vector3.up).normalized;
            if (strikeHeading == Vector3.zero) strikeHeading = Visual.forward;
            w.sound?.Play("Whoosh",SoundBus.Effect,pos,.36f,8,species==Species.Human?.78f:1.15f);
            return false;
        }

        bool pending = WindingUp;
        strikeTime += dt;
        if (strikeTime>=contactTime+FollowThrough) contactTime=0;
        if (!pending || WindingUp) return false;
        var victim = strikeTarget;
        strikeTarget = null;
        if (!close || victim==null || target!=victim || victim.life.Dead) return false;
        Vector3 offset = Vector3.ProjectOnPlane(victim.pos-pos,Vector3.up);
        return offset.sqrMagnitude < .0001f || Vector3.Dot(offset.normalized,strikeHeading)>=.65f;
    }

    internal void BreakStrike()
    {
        strikeTarget = null;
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
