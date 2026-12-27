using UnityEngine;
using static GunPaint;

// IMGUI читает готовое состояние. Не проверяем клетки мира во время отрисовки.
internal sealed class CombatHud
{
    const float Lifetime = .62f;
    readonly (Vector3 source,float time)[] hits = new (Vector3,float)[4];
    Texture2D arrow;
    const float LossDuration=.78f;
    float lossTime,priorHP,flash;
    internal float Loss { get; private set; }

    internal void Hit(Vector3 impulse,float before,float amount)
    {
        bool burst=lossTime>LossDuration-.24f;
        priorHP=burst ? Mathf.Max(priorHP,before) : before;
        Loss=burst ? Loss+amount : amount;
        lossTime=LossDuration;
        flash=Mathf.Max(flash,Mathf.Lerp(.35f,1,amount/10));
        impulse.y=0;
        if (impulse.sqrMagnitude<.0001f) return;
        var source=-impulse.normalized;
        int slot=0;
        for(int i=0;i<hits.Length;i++)
        {
            // Дробь из одного направления обновляет один сектор.
            if (hits[i].time>0 && Vector3.Dot(hits[i].source,source)>.9f) { slot=i; break; }
            if (hits[i].time<hits[slot].time) slot=i;
        }
        hits[slot]=(source,Lifetime);
    }

    internal void Tick(float dt)
    {
        flash=Mathf.Max(0,flash-dt*3.2f);
        lossTime=Mathf.Max(0,lossTime-dt);
        if(lossTime<=0) Loss=0;
        for(int i=0;i<hits.Length;i++) hits[i].time=Mathf.Max(0,hits[i].time-dt);
    }

    internal void Reset()
    {
        lossTime=priorHP=flash=Loss=0;
        System.Array.Clear(hits,0,hits.Length);
    }
    internal void Dispose() { if (arrow) Object.Destroy(arrow); }

    internal Vector2 Direction(int index,Vector3 right)
    {
        if (hits[index].time<=0) return default;
        var source=hits[index].source;
        return new Vector2(Vector3.Dot(source,right),Vector3.Dot(source,Vector3.Cross(Vector3.up,right)));
    }

    static Vector2 ScreenPoint(Camera cam,Vector3 p)
    {
        var at=cam.WorldToScreenPoint(p);
        return new Vector2(at.x,Screen.height-at.y);
    }

    void Vitals(ActorLife life,Shotgun gun,Vector2 tip,float s)
    {
        string maximum=life.Max.ToString("0");
        string value=$"{Mathf.CeilToInt(life.HP)}/{maximum}";
        // Резервируем место для двух полных значений, чтобы ширина не
        // прыгала при 100 → 99 и последняя цифра не уходила на новую строку.
        float width=78+Mathf.Max(56,8*(2*maximum.Length+1));
        float x=tip.x-width*s*.5f, y=tip.y-43*s;
        bool loading=gun!=null && gun.Remaining>0;
        float hp=life.HP/life.Max;
        var fill=hp>.5f ? Mint : hp>.25f ? Gold : new Color(1,.24f,.16f);
        var alert=new Color(1,.16f,.09f);
        if(flash>0)
        {
            Box(0,0,Screen.width,Screen.height,new Color(1,.08f,.04f,flash*.12f));
            alert.a=flash*.87f;
            Box(0,0,Screen.width,9*s,alert);
            Box(0,Screen.height-9*s,Screen.width,9*s,alert);
            Box(0,0,9*s,Screen.height,alert);
            Box(Screen.width-9*s,0,9*s,Screen.height,alert);
        }
        Box(x,y,width*s,(loading?27:21)*s,Color.Lerp(Ink,new Color(.65f,.06f,.04f),flash));
        Box(x+4*s,y+6*s,66*s,9*s,Edge);
        if(lossTime>0)
        {
            float previous=Mathf.Clamp01(priorHP/life.Max);
            Box(x+4*s,y+6*s,66*s*Mathf.Lerp(hp,previous,Mathf.Clamp01(lossTime*3)),9*s,Red);
            float at=y-14*s*(1-lossTime/LossDuration);
            float lossX=x+(width+4)*s;
            Box(lossX,at,45*s,21*s,new Color(.45f,.04f,.02f,.95f));
            Label(lossX,at,45*s,21*s,"−"+Mathf.CeilToInt(Loss),Text,Mathf.RoundToInt(15*s),true,TextAnchor.MiddleCenter);
        }
        Box(x+4*s,y+6*s,66*s*hp,9*s,Color.Lerp(fill,Color.white,flash));
        Label(x+72*s,y,(width-74)*s,21*s,value,Text,
            Mathf.RoundToInt(12*s),true,TextAnchor.MiddleCenter);
        if(loading)
        {
            Box(x+4*s,y+20*s,(width-8)*s,4*s,Edge);
            Box(x+4*s,y+20*s,(width-8)*s*gun.ReloadProgress,4*s,Gold);
        }
    }

    internal void Draw(PlayerController hero,ActorCombat combat,Camera cam,Shotgun gun)
    {
        if (!cam || hero.life.Dead || Event.current.type!=EventType.Repaint) return;
        float s=Mathf.Clamp(Screen.height/1000f,.96f,1.8f);
        Vector2 center=ScreenPoint(cam,hero.Bounds.center);
        // При точном прицеливании дуга уходит к цели, здоровье остаётся у героя.
        var tip=AimArc.HipTip(cam.WorldToScreenPoint(hero.pos+Vector3.up*(hero.height*.7f)));
        Vitals(hero.life,gun,tip,s);
        if (gun!=null && hero.DodgeReady<1)
        {
            float y=ScreenPoint(cam,hero.pos).y+32*s;
            Box(center.x-23*s,y-s,46*s,5*s,Ink);
            Box(center.x-22*s,y,44*s*hero.DodgeReady,3*s,Mint);
        }
        for(int i=0;i<hits.Length;i++)
        {
            if (hits[i].time<=0) continue;
            var dir=Direction(i,cam.transform.right);
            float weight=hits[i].time/Lifetime;
            var color=new Color(1,.28f,.15f,Mathf.SmoothStep(0,1,weight*2));
            float radius=dir.y<-.65f ? Mathf.Max(115*s,center.y-tip.y+70*s) : 104*s;
            Pointer(center+dir*(radius+weight*14*s),Mathf.Atan2(dir.x,-dir.y)*Mathf.Rad2Deg, s,color);
        }

        Warning(combat.Enemy,hero,cam,s);
        if (combat.population!=null)
            foreach(var enemy in combat.population.active)
                if (enemy.visible && enemy.Alive) Warning(enemy.body,hero,cam,s,
                    enemy.diving && enemy.target==hero ? enemy.diveTime/enemy.diveDuration : -1);
    }

    void Warning(PlayerController enemy,PlayerController hero,Camera cam,float scale,float dive=-1)
    {
        if (enemy==null || dive<0 && !enemy.Threatens(hero)) return;
        Vector2 center=ScreenPoint(cam,enemy.Bounds.center);
        float t=dive>=0 ? Mathf.Clamp01(dive*1.25f) : enemy.StrikeProgress;
        float radius=Vector2.Distance(center,ScreenPoint(cam,enemy.Bounds.center+cam.transform.right*enemy.radius));
        float gap=Mathf.Max(10*scale,radius)+(22-16*t)*scale;
        Color tint=Color.Lerp(Gold,new Color(1,.22f,.09f),t);
        Pointer(center-Vector2.right*gap,90,scale*.48f,tint);
        Pointer(center+Vector2.right*gap,-90,scale*.48f,tint);
    }

    void Pointer(Vector2 at,float rotation,float scale,Color color)
    {
        if (!arrow) arrow=Chevron();
        var old=GUI.matrix;
        var tint=GUI.color;
        GUIUtility.RotateAroundPivot(rotation,at);
        GUI.color=color;
        GUI.DrawTexture(new Rect(at.x-29*scale,at.y-11*scale,58*scale,22*scale),arrow);
        GUI.color=tint;
        GUI.matrix=old;
    }

    static Texture2D Chevron()
    {
        var texture=new Texture2D(116,44,TextureFormat.RGBA32,false) { wrapMode=TextureWrapMode.Clamp };
        for (int y=0;y<44;y++)
        for (int x=0;x<116;x++)
        {
            float dx=Mathf.Abs(x-57.5f);
            float d=Mathf.Max(dx-52,Mathf.Abs(y-31+dx*.42f)-7+dx*.09f);
            float ink=Mathf.Clamp01(1-d);
            texture.SetPixel(x,y,new Color(ink,ink,ink,Mathf.Clamp01(4-d)));
        }
        texture.Apply(false,true);
        return texture;
    }
}
