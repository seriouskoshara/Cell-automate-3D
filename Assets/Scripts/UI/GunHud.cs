using UnityEngine;

internal static class GunPaint
{
    // IMGUI и Canvas принимают экранные цвета. В проекции те же акценты заданы в linear.
    internal static readonly Color Ink=new Color32(6,16,24,255), Panel=new Color32(12,30,41,255),
        Tile=new Color32(19,43,56,255), Edge=new Color32(49,83,98,255),
        Text=new Color32(235,245,242,255), Soft=new Color32(162,192,202,255),
        Gold=XenoHud.Amber.gamma, Mint=XenoHud.Mint.gamma, Ice=XenoHud.Ice.gamma,
        Copper=XenoHud.Copper.gamma, Red=new Color32(255,127,99,255);
    static GUIStyle style;

    internal static void Box(float x,float y,float width,float height,Color color)
    {
        if(Event.current.type!=EventType.Repaint || width<=0 || height<=0) return;
        var old=GUI.color;
        GUI.color=color;
        GUI.DrawTexture(new Rect(x,y,width,height),Texture2D.whiteTexture);
        GUI.color=old;
    }
    internal static void Label(float x,float y,float w,float h,string text,Color color,int size=15,
        bool bold=false,TextAnchor anchor=TextAnchor.MiddleLeft)
    {
        if(Event.current.type!=EventType.Repaint) return;
        style??=new GUIStyle(GUIStyle.none) {wordWrap=true,clipping=TextClipping.Clip};
        style.fontSize=size;
        style.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
        style.alignment=anchor;
        style.normal.textColor=color;
        GUI.Label(new Rect(x,y,w,h),text,style);
    }
    internal static void Shell(float x,float y,ShotAppearance look,float fill=1)
    {
        Box(x,y,18,36,Edge);
        Box(x+2,y+2,14,32,Ink);
        if(fill<=0) return;
        float h=fill*30;
        Box(x+2,y+32-h,14,h,Color.Lerp(Ink,look.core,.58f));
        Box(x+4,y+32-h,4,h,look.core);
        Box(x+13,y+32-h,3,h,look.edge);
        if(look.Coated)Box(x+9,y+32-h,3,h,look.coat);
        Box(x,y+29,18,8,Gold);
        Box(x-1,y+36,20,2,Text);
    }
}

internal sealed class GunHud
{
    bool aiming,hull;
    float leftEnergy,rightEnergy,blockedTime,missing;
    internal bool Risk { get; private set; }

    internal void Clear() { HideAim(); blockedTime=0; }
    internal void Tick(float dt) => blockedTime=Mathf.Max(0,blockedTime-dt);
    internal void Blocked(float amount) { missing=amount;blockedTime=1.1f; }
    internal void HideAim() { aiming=hull=Risk=false; }
    internal void Aim(Shotgun gun,bool wall,float range)
    {
        aiming=true;
        hull=wall;
        var left=gun.ContactPreview(0);
        var right=gun.ContactPreview(1);
        leftEnergy=left.energy;
        rightEnergy=right.energy;
        float danger=Mathf.Max(gun.HasRound(0) ? left.danger : 0,gun.HasRound(1) ? right.danger : 0);
        Risk=danger>0 && range<=danger;
    }

    internal string HullStatus(Shotgun gun,FreeParticles fp,out bool blocked)
    {
        blocked=false;
        if(!aiming || (!hull && blockedTime<=0)) return null;
        blocked=blockedTime>0 || !(gun.HasRound(0) && fp.HullDamage(leftEnergy)>0 ||
            gun.HasRound(1) && fp.HullDamage(rightEnergy)>0);
        if(blockedTime>0) return $"Не хватает {missing:0} ед.";
        string left=gun.HasRound(0) ? leftEnergy.ToString("0") : "—";
        string right=gun.HasRound(1) ? rightEnergy.ToString("0") : "—";
        return $"Л {left}   П {right}   •   Порог {fp.HullThreshold:0}";
    }

    internal string Status(Shotgun gun,MaterialLibrary library)
    {
        var next=gun.Preview(gun.Next);
        var r=next.round;
        if(Risk) return "Взрыв рядом";
        return gun.Remaining>0 && gun.Manual ? gun.PendingLoad==Shotgun.Both ? "Заряжаю оба" :
            gun.PendingLoad==0 ? "Закрываю" : gun.Loaded==0 ? "R ещё раз · второй" :
            gun.PendingLoad==Shotgun.Left ? "Заряжаю левый" : "Заряжаю правый" :
            gun.relic==GunRelic.Exchange ? gun.LastSwapStatus :
            gun.sample!=0 ? "Слепок · "+library.materials[gun.sample].name :
            gun.mark.HasValue ? "Q · к зарубке" : gun.BoostPending ? "Запасной ход" :
            gun.Loaded==0 ? "R один · R R оба" :
            gun.precision && !gun.moving ? "Стабилизация" :
            r.trigger==GunCard.Contact || r.trigger==GunCard.Empty ? GunNames.Shell(r.payload) : GunNames.Trigger(r);
    }
}
