using UnityEngine;

// Вперёд по камере всегда соответствует верху экрана.
internal sealed class AimArc
{
    Texture2D texture;
    bool restoreCursor, precise;
    CursorLockMode previousLock;
    Vector2 point;
    internal bool narrow;
    internal bool Visible { get; private set; }
    const float HitDuration = .14f;
    float hitTime;
    internal void Hit() => hitTime = HitDuration;
    internal void Tick(float dt) => hitTime = Mathf.Max(0, hitTime-dt);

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
        hitTime = 0;
        if (!Visible) return;
        Visible = false;
        Cursor.lockState = previousLock;
        Cursor.visible = restoreCursor;
    }

    internal void Dispose()
    {
        Hide();
        if (texture) Object.Destroy(texture);
    }

    static float Scale => Mathf.Clamp(Screen.height / 1920f, .4f, 1f);
    internal static Vector2 HipTip(Vector2 muzzle) =>
        new(muzzle.x,Screen.height-muzzle.y-144*Scale);

    internal void Draw(Shotgun gun)
    {
        if (!Visible || Event.current.type != EventType.Repaint) return;
        if (!texture) texture = MakeArc();
        float scale = Scale;
        Vector2 tip = precise ? new Vector2(point.x, Screen.height - point.y) : HipTip(point);
        var color = GUI.color;
        bool reload = gun.Remaining > 0;
        GUI.color = reload ? new Color(.8f,.84f,.87f,.62f) :
            precise ? new Color(1f, .8f, .32f) : Color.white;
        float width=((narrow ? 88 : 128) + 52*gun.Recovery*gun.Recovery)*scale;
        GUI.DrawTexture(new Rect(tip.x-width*.5f,tip.y-24*scale,width,48*scale),texture);
        GUI.color = color;
        // Только подтверждённое попадание снаряда игрока в персонажа.
        if (hitTime <= 0) return;
        var matrix=GUI.matrix;
        GUIUtility.RotateAroundPivot(45,tip);
        float gap=(14+10*hitTime/HitDuration)*scale, size=11*scale;
        for (int i=0;i<4;i++)
        {
            GunPaint.Box(tip.x+gap-1,tip.y-2*scale-1,size+2,4*scale+2,GunPaint.Ink);
            GunPaint.Box(tip.x+gap,tip.y-2*scale,size,4*scale,GunPaint.Mint);
            GUIUtility.RotateAroundPivot(90,tip);
        }
        GUI.matrix=matrix;
    }

    // Один раз строим сглаженную дугу с центральной риской и тёмной обводкой.
    static Texture2D MakeArc()
    {
        var arc = new Texture2D(128, 48, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < arc.height; y++)
        for (int x = 0; x < arc.width; x++)
        {
            float dx = Mathf.Abs(x + .5f - 64), dy = y + .5f - 24;
            float ring = Mathf.Abs(new Vector2(dx, dy + 144).magnitude - 144);
            float tick = Mathf.Max(dx, Mathf.Abs(dy - 5) - 6);
            float d = Mathf.Min(Mathf.Max(ring, dx - 55), tick);
            float ink = Mathf.Clamp01(3 - d);
            arc.SetPixel(x, y, new Color(ink, ink, ink, Mathf.Clamp01(5 - d)));
        }
        arc.Apply(false, true);
        return arc;
    }
}
