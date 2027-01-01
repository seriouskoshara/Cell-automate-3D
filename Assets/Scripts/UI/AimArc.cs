using UnityEngine;

// Вперёд по камере всегда соответствует верху экрана.
internal sealed class AimArc
{
    bool restoreCursor, precise;
    CursorLockMode previousLock;
    Vector2 point;
    internal bool obstructed;
    readonly AimCone cone=new();
    internal bool Visible { get; private set; }
    const float HitDuration = .18f, KickDuration=.135f;
    float hitTime,kickTime,kick;
    internal void Discharge(float force){kick=force;kickTime=KickDuration;}
    internal void Hit() => hitTime = HitDuration;
    internal void Tick(float dt)
    {
        hitTime=Mathf.Max(0,hitTime-dt);
        kickTime=Mathf.Max(0,kickTime-dt);
    }

    internal void Show(Vector2 screenPoint, bool preciseAim)
    {
        point = screenPoint;
        precise = preciseAim;
        if (Visible && Cursor.lockState == CursorLockMode.Locked) return;
        if (!Visible)
        {
            previousLock = Cursor.lockState;
            restoreCursor = Cursor.visible;
        }
        Visible = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    internal void Hide()
    {
        hitTime = kickTime = 0;
        if (!Visible) return;
        Visible = false;
        Cursor.lockState = previousLock;
        Cursor.visible = restoreCursor;
    }

    internal void Dispose()
    {
        Hide();
        cone.Dispose();
    }

    internal void Draw(Camera camera,Vector3 center,Vector3 normal,float radius,bool risk,int loaded)
    {
        var color=obstructed || risk ? XenoHud.Alert : precise ? XenoHud.Cream : XenoHud.Amber;
        cone.Draw(camera,point,center,normal,radius,color,hitTime>0 ? XenoHud.Mint : color,loaded,
            kick:kick*kickTime/KickDuration,hit:hitTime/HitDuration);
    }
}
