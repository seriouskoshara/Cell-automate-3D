using UnityEngine;

public partial class PlayerController
{
    // Время до полной скорости, остановки и коррекции направления в прыжке.
    const float StartTime = .085f, BrakeTime = .06f, AirTime = .19f;
    const float EdgeGrace = .085f, JumpBuffer = .11f;
    Vector3 drive;
    float edgeTime, jumpIntent, impact;
    bool jumpHeld;

    const float SprintFactor = 1.6f;
    const double DoubleTapTime = .28;
    double lastShift = double.NegativeInfinity;
    internal void CancelShiftTap() => lastShift = double.NegativeInfinity;

    // Считаем фронты нажатия по реальному времени, независимо от лимита шага физики.
    internal bool PressShift(double now)
    {
        bool pair = now - lastShift <= DoubleTapTime;
        lastShift = pair ? double.NegativeInfinity : now;
        return pair;
    }

    const float DodgeTime = .22f, DodgePeriod = 1.05f;
    internal const float DefaultDodgeDistance = 3.5f;
    internal float dodgeDistance = DefaultDodgeDistance;
    float dodgeLeft, dodgeDelay, activeDistance;
    internal float DodgeSpeedLimit => Dodging ? 2 * activeDistance / DodgeTime : 0;
    Vector3 dodgeDirection;
    internal bool Dodging => dodgeLeft > 0;
    internal float DodgeReady => 1-dodgeDelay/DodgePeriod;
    Vector3 DodgePose => dodgeDirection * Mathf.Sin(Mathf.PI * dodgeLeft / DodgeTime);

    void ResetMovement()
    {
        CancelShiftTap();
        drive = travelled = Vector3.zero;
        edgeTime = jumpIntent = impact = 0;
        dodgeLeft = 0;
    }

    // Направление фиксируется в мире. Поворот камеры во время шага
    // меняет прицел, но не изгибает траекторию. Всё движение идёт через MoveHoriz.
    Vector3 GroundMove(Vector3 wish, Vector3 forward, float speed, bool dodge, bool sprint, float dt)
    {
        if (!faceCameraHeading) return wish * (speed*dt);
        dodgeDelay = Mathf.Max(0,dodgeDelay-dt);
        if (!grounded || inWater || life.surface.Walk <= 0) dodgeLeft = 0;
        if (dodge && dt>0 && grounded && !inWater && dodgeDelay<=0 && kickTime>=KickDuration &&
            jumpIntent<=0 && speed>0)
        {
            dodgeDirection = wish.sqrMagnitude>.01f ? wish.normalized : -forward;
            activeDistance = dodgeDistance;
            dodgeLeft = DodgeTime;
            dodgeDelay = DodgePeriod;
            drive = Vector3.zero;
            w.sound?.Play("Whoosh",SoundBus.Effect,pos,.34f,6,1.12f,local:true);
        }
        // Множитель действует на разгон, не на дистанцию рывка, течение или толчки.
        if (sprint && grounded && !inWater) wish *= SprintFactor;
        if (!Dodging) return MoveInput(wish,dt) * (speed*dt);

        // Интеграл убывающей скорости. Оставшуюся часть кадра отдаём ходьбе.
        float portion = Mathf.Min(dt,dodgeLeft);
        float t = dodgeLeft / DodgeTime;
        dodgeLeft -= portion;
        float next = dodgeLeft / DodgeTime;
        float distance = activeDistance*(t*t-next*next)*Mathf.Clamp01(speed/walkSpeed);
        return dodgeDirection*distance + MoveInput(wish,dt-portion)*(speed*(dt-portion));
    }

    // Интегрируем разгон только до достижения нужной скорости внутри кадра.
    // Покрытия, течение и внешние толчки применяются отдельно.
    Vector3 MoveInput(Vector3 wish, float dt)
    {
        if (!faceCameraHeading || dt <= 0) return wish;
        float duration = !grounded && !inWater ? AirTime :
            wish == Vector3.zero || Vector3.Dot(drive, wish) < 0 ? BrakeTime : StartTime;
        var before = drive;
        float ramp = Mathf.Min(dt, (wish - before).magnitude * duration);
        drive = Vector3.MoveTowards(before, wish, dt / duration);
        return drive + (before - drive) * (.5f * ramp / dt);
    }

    void ReadJump(bool held, bool pressed, float dt)
    {
        jumpIntent = pressed || (held && !jumpHeld) ? JumpBuffer : Mathf.Max(0, jumpIntent - dt);
        jumpHeld = held;
        if (inWater || Climbing) jumpIntent = edgeTime = 0;
        else if (grounded) edgeTime = EdgeGrace;
        else edgeTime = Mathf.Max(0, edgeTime - dt);
    }

    const float KickPeriod = .65f, KickContact = .14f, KickDuration = .4f;
    float kickTime = KickPeriod;
    float KickWeight => Mathf.SmoothStep(0, 1,
        Mathf.Min(kickTime / KickContact, (KickDuration - kickTime) / (KickDuration - KickContact)));

    internal void BeginKick()
    {
        if (life.Dead || Climbing || Dodging || kickTime < KickPeriod) return;
        kickTime = 0;
        w.sound?.Play("Whoosh", SoundBus.Effect, pos, .4f, 7, .83f, local:true);
    }

    // Время ведёт ActorCombat. Даже длинный кадр пересекает момент удара только раз.
    internal bool AdvanceKick(float dt)
    {
        if (kickTime >= KickPeriod || life.Dead) return false;
        float before = kickTime;
        kickTime += dt;
        return before < KickContact && kickTime >= KickContact;
    }

    float jumpLimit, climbTime, climbDuration;
    bool releaseJump;
    Vector3 climbStart, climbEdge, climbEnd;
    internal bool Climbing => climbDuration > 0;

    // Проверяем тот же объём, что и при ходьбе, включая тела, рабицу и границы окна.
    bool ClearMove(Vector3 from, Vector3 to, float vs)
    {
        int steps = Mathf.CeilToInt((to - from).magnitude / (.5f * vs));
        for (int i = 1; i <= steps; i++)
            if (Blocked(Vector3.Lerp(from, to, (float)i / steps), vs)) return false;
        return true;
    }

    bool BackOffLedge(Vector3 next, Vector3 dir, float vs)
    {
        if (!Blocked(pos + dir * vs, vs)) return false;
        for (int i=1; i<=4; i++)
        {
            Vector3 offset = dir * (i * .25f * vs);
            if (Blocked(pos - offset, vs)) break;
            if (Blocked(next - offset, vs)) continue;
            pos = next - offset;
            return true;
        }
        return false;
    }

    void TryClimb(Vector3 dir, float vs)
    {
        Vector3 edge = pos + dir * (.75f * vs);
        if (!Blocked(edge, vs)) return;

        // Захват только в настоящем прыжке. Не прибавляем высоту прыжка второй раз.
        float reach = Mathf.Min(jumpLimit, pos.y + height);
        int top = Mathf.FloorToInt(reach / vs + Eps);
        for (int y = Mathf.FloorToInt(pos.y / vs + Eps) + 1; y <= top; y++)
        {
            edge.y = y * vs;
            if (Blocked(edge, vs)) continue;
            Vector3 above = new Vector3(pos.x, edge.y, pos.z);
            Vector3 end = edge + dir * radius;
            if (!ClearMove(pos, above, vs) || !ClearMove(above, end, vs)) return;

            // На широком уступе встаём. Узкую ограду переносим под собой целиком.
            Vector3 across = end + dir * (radius + 2 * vs);
            if (!Blocked(across - Vector3.up * vs, vs) && ClearMove(end, across, vs))
                end = across;

            climbStart = pos;
            climbEdge = edge;
            climbEnd = end;
            climbDuration = .26f + .38f * (edge.y - pos.y) / height;
            climbTime = 0;
            ResetMovement();
            releaseJump = true;
            jumpLimit = vy = 0;
            body.transform.forward = dir;
            w.sound?.Foot(pos, true, species, .7f, false);
            return;
        }
    }

    bool AdvanceClimb(float dt, float vs)
    {
        // Мир разрушаемый. Если убрали опору, прилетел удар или перекрыли путь,
        // возвращаем управление обычному движению и гравитации.
        float t = Mathf.Min(1, climbTime + dt / climbDuration);
        Vector3 above = new Vector3(climbStart.x, climbEdge.y, climbStart.z);
        const float pull = .62f;
        Vector3 next = t < pull
            ? Vector3.Lerp(climbStart, above, Mathf.SmoothStep(0, 1, t / pull))
            : Vector3.Lerp(above, climbEnd, Mathf.SmoothStep(0, 1, (t - pull) / (1 - pull)));
        bool crossing = climbTime < pull && t >= pull;
        if (inWater || life.impulse.sqrMagnitude > 1 ||
            (climbTime < pull && !Blocked(climbEdge - Vector3.up * vs, vs)) ||
            (crossing && !ClearMove(pos, above, vs)) || !ClearMove(crossing ? above : pos, next, vs))
        {
            climbDuration = 0;
            return false;
        }
        pos = next;
        climbTime = t;
        if (t >= 1)
        {
            climbDuration = 0;
            grounded = Blocked(pos - Vector3.up * .02f, vs);
            if (grounded) w.sound?.Foot(pos, true, species, 1, false);
        }
        return true;
    }
}
