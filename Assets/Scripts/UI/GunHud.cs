using UnityEngine;
using static GunPaint;

internal static class GunPaint
{
    internal static readonly Color Ink=new Color32(20,30,33,255), Panel=new Color32(29,43,46,255),
        Edge=new Color32(60,82,83,255), Text=new Color32(243,241,231,255), Soft=new Color32(178,199,196,255),
        Gold=new Color32(255,195,108,255), Mint=new Color32(113,225,192,255), Red=new Color32(255,144,107,255);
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
    Vector2 point;
    bool precise,hull;
    float distance,radius,blockedTime,missing;

    internal void Clear() { HideAim(); blockedTime=0; }
    internal void Tick(float dt) => blockedTime=Mathf.Max(0,blockedTime-dt);
    internal void Blocked(float amount) { missing=amount;blockedTime=1.1f; }
    internal void HideAim() { precise=hull=false;point=default; }
    internal void Aim(Vector2 screen,bool exact,bool wall,float range,float size)
    {
        point=new Vector2(screen.x,Screen.height-screen.y);
        precise=exact;hull=wall;distance=range;radius=size;
    }

    internal void Draw(Shotgun gun,float rate,MaterialLibrary library,FreeParticles fp)
    {
        if(Event.current.type!=EventType.Repaint) return;
        var next=gun.Preview(gun.Next);
        var contact=gun.ContactPreview(gun.Next);
        bool risk=precise && contact.danger>0 && distance<=contact.danger;
        float ring=radius*contact.danger/4;
        if(risk)
        {
            for(int i=0;i<64;i++)
            {
                float a=i*Mathf.PI/32;
                Box(point.x+ring*Mathf.Cos(a)-2,point.y+ring*Mathf.Sin(a)-2,4,4,Red);
            }
            for(float i=-ring;i<ring;i+=7)
            {
                float span=Mathf.Sqrt(Mathf.Max(0,ring*ring-i*i));
                Box(point.x-span,point.y+i,2*span,2,new Color(1,.27f,.1f,.42f));
            }
        }
        if(point!=default && (hull || risk || blockedTime>0))
        {
            float x=Mathf.Clamp(point.x-132,0,Mathf.Max(0,Screen.width-264)), y=Mathf.Clamp(point.y+19,0,Screen.height-36);
            bool pass=fp.HullDamage(contact.energy)>0;
            string message=risk ? "ОПАСНО  •  Рядом взрыв" : blockedTime>0 ? $"Не хватает {missing:0} ед." :
                $"{contact.energy:0} / {fp.HullThreshold:0}   •   {(pass?"Есть урон":"Нет урона")}";
            Box(x,y,264,31,Ink);
            Label(x,y,264,31,message,risk || !pass || blockedTime>0 ? Red : Mint,15,true,TextAnchor.MiddleCenter);
        }
        float scale=Mathf.Clamp(Screen.height/850f,.84f,1.8f);
        var original=GUI.matrix;
        GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
        try { PanelHud(gun,rate,library,next,risk,Screen.width/scale-284,Screen.height/scale-106); }
        finally { GUI.matrix=original; }
    }

    static void PanelHud(Shotgun gun,float rate,MaterialLibrary library,(GunRound round,int Count) next,bool risk,
        float left,float top)
    {
        var r=next.round;
        Box(left,top,268,90,new Color(.05f,.09f,.10f,.94f));
        bool reload=gun.Remaining>0;
        for(int i=0;i<2;i++)
        {
            var a=gun.Preview(i);
            float x=left+22+i*40;
            Shell(x,top+15,gun.Appearance(a.round),reload ? 1-gun.Remaining/gun.ReloadDuration : i<gun.Next ? 0 : 1);
            if(!reload && i>=gun.Next && a.round.payload!=GunCard.Empty)
                Label(x-2,top+19,22,22,a.round.payload==GunCard.Blast ? "!" : "+",Text,17,true,TextAnchor.MiddleCenter);
            Label(x-10,top+55,38,22,(i+1)+(a.Count>1?" ×"+a.Count:""),Text,13,true,TextAnchor.MiddleCenter);
            if(i!=gun.Next || reload) continue;
            Box(x-7,top+8,32,2,Text);
            Box(x-7,top+8,2,12,Text);
            Box(x+23,top+8,2,12,Text);
        }
        string title=reload ? rate<=.001f ? "Зарядка остановлена" : $"Зарядка {gun.Remaining/rate:0.0} с" :
            risk ? "!   Взрыв рядом" : GunNames.Shell(r.payload);
        Label(left+105,top+9,159,35,title,risk ? Red : Gold,15,true);
        string sub=gun.relic==GunRelic.Exchange ? gun.LastSwapStatus :
            gun.sample!=0 ? "Слепок · "+library.materials[gun.sample].name :
            gun.mark.HasValue ? "ПКМ · к зарубке" : gun.BoostPending ? "Запасной ход" :
            r.trigger==GunCard.Immediate ? "Сразу у дула" : r.trigger==GunCard.Remote ? "По выстрелу" : r.trigger==GunCard.Timer ? $"Через {r.TimerSeconds:0.##} с" :
            next.Count>1 ? $"Пуль ×{next.Count}" : gun.precision && !gun.moving ? "Стабилизация" : "L  Перезарядить";
        Label(left+105,top+43,155,33,sub,Soft,14);
    }
}
