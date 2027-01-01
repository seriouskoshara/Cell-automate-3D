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

    int displayedHp=-1,displayedMax=-1;
    string hpText;
    void Vitals(ActorLife life,Shotgun gun,Vector2 tip,float s,bool projected)
    {
        if(projected && flash<=0 && lossTime<=0) return;
        int maximum=Mathf.RoundToInt(life.Max),current=Mathf.CeilToInt(life.HP);
        if(maximum!=displayedMax || current!=displayedHp)
        {
            displayedHp=current;
            displayedMax=maximum;
            hpText=$"{current}/{maximum}";
        }
        // Резервируем место для двух полных значений, чтобы ширина не
        // прыгала при 100 → 99 и последняя цифра не уходила на новую строку.
        float width=78+Mathf.Max(56,8*hpText.Length);
        float x=tip.x-width*s*.5f, y=tip.y-43*s;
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
        if(lossTime>0)
        {
            float at=y-14*s*(1-lossTime/LossDuration);
            float lossX=x+(width+4)*s;
            Box(lossX,at,45*s,21*s,new Color(.45f,.04f,.02f,.95f));
            Label(lossX,at,45*s,21*s,"−"+Mathf.CeilToInt(Loss),Text,Mathf.RoundToInt(15*s),true,TextAnchor.MiddleCenter);
        }
        if(projected) return;
        bool loading=gun!=null && gun.Remaining>0;
        float hp=life.HP/life.Max;
        var fill=hp>.5f ? Mint : hp>.25f ? Gold : new Color(1,.24f,.16f);
        Box(x,y,width*s,(loading?27:21)*s,Color.Lerp(Ink,new Color(.65f,.06f,.04f),flash));
        Box(x+4*s,y+6*s,66*s,9*s,Edge);
        if(lossTime>0)
        {
            float previous=Mathf.Clamp01(priorHP/life.Max);
            Box(x+4*s,y+6*s,66*s*Mathf.Lerp(hp,previous,Mathf.Clamp01(lossTime*3)),9*s,Red);
        }
        Box(x+4*s,y+6*s,66*s*hp,9*s,Color.Lerp(fill,Color.white,flash));
        Label(x+72*s,y,(width-74)*s,21*s,hpText,Text,
            Mathf.RoundToInt(12*s),true,TextAnchor.MiddleCenter);
        if(loading)
        {
            Box(x+4*s,y+20*s,(width-8)*s,4*s,Edge);
            Box(x+4*s,y+20*s,(width-8)*s*gun.ReloadProgress,4*s,Gold);
        }
    }

    int displayedSeconds=-1;
    string impulseText;
    void Impulse(VillagePopulation village,float s)
    {
        if(village?.Run!=true || village.clock==null)return;
        int seconds=(int)System.Math.Ceiling(village.clock.Remaining);
        if(displayedSeconds!=seconds)
        {
            displayedSeconds=seconds;
            impulseText=$"ИМПУЛЬС  {seconds/60:00}:{seconds%60:00}";
        }
        float x=(Screen.width-142*s)*.5f,y=Screen.height-49*s;
        var tint=village.PulseWarning>0 ? Gold : Soft;
        Box(x,y,142*s,22*s,Ink);
        Box(x,y+21*s,142*s*village.clock.FractionLeft,2*s,tint);
        Label(x,y,142*s,21*s,impulseText,tint,Mathf.RoundToInt(12*s),true,TextAnchor.MiddleCenter);
    }

    static void Charges(Shotgun gun,float s)
    {
        var program=gun.nodes;
        int count=program?.barrels.Count??gun.Muzzles;
        if(count==0)return;
        float x=Screen.width-150*s,y=Screen.height-49*s;
        bool reload=program?.Reloading??(gun.Remaining>0);
        int next=program?.Next??gun.Next;
        Box(x,y,126*s,22*s,Ink);
        float step=76*s/count;
        for(int i=0;i<count;i++)
        {
            bool ready=program!=null ? program.barrels[i].Ready : gun.Manual ? gun.HasRound(i) : !reload;
            Box(x+5*s+i*step,y+6*s,step*.87f,9*s,ready ? i==next?Mint:Ice : Edge);
        }
        bool empty=program!=null ? next<0 : gun.Manual && gun.Loaded==0;
        if(reload)Box(x+5*s,y+18*s,114*s*(program?.Progress??gun.ReloadProgress),2*s,Gold);
        Label(x+83*s,y,38*s,22*s,empty || reload ? "R" : "Tab",empty?Gold:Soft,
            Mathf.RoundToInt(12*s),true,TextAnchor.MiddleCenter);
    }

    internal void Draw(PlayerController hero,ActorCombat combat,Camera cam,Shotgun gun,bool eyes=false)
    {
        if (!cam || hero.life.Dead || Event.current.type!=EventType.Repaint) return;
        float s=Mathf.Clamp(Screen.height/1000f,.96f,1.8f);
        Vector2 center=eyes ? new Vector2(Screen.width*.5f,Screen.height*.5f) : ScreenPoint(cam,hero.Bounds.center);
        // Вперёд по экрану проходит прицел. Здоровье держим под героем, ниже шкалы рывка.
        var tip=eyes ? new Vector2(102*s,Screen.height-6*s) : ScreenPoint(cam,hero.pos);
        if(!eyes)tip.y=Mathf.Min(Screen.height-8*s,tip.y+90*s);
        bool expanded=combat.population?.projection.Open>0;
        Vitals(hero.life,gun,tip,s,eyes ? expanded : combat.population?.Run==true);
        if(eyes && !expanded)
        {
            Impulse(combat.population,s);
            if(gun!=null)Charges(gun,s);
        }
        if(gun?.nodes?.lastIssue is string issue)
        {
            float width=Mathf.Min(Screen.width-24,Mathf.Max(290,issue.Length*9+28)*s);
            float x=(Screen.width-width)*.5f,y=Screen.height-90*s;
            Box(x,y,width,32*s,Ink);
            Label(x,y,width,32*s,issue,Gold,Mathf.RoundToInt(15*s),true,TextAnchor.MiddleCenter);
        }
        if (hero.DodgeReady<1)
        {
            float y=eyes ? tip.y-50*s : ScreenPoint(cam,hero.pos).y+32*s;
            float x=eyes ? tip.x : center.x;
            Box(x-23*s,y-s,46*s,5*s,Ink);
            Box(x-22*s,y,44*s*hero.DodgeReady,3*s,Mint);
        }
        for(int i=0;i<hits.Length;i++)
        {
            if (hits[i].time<=0) continue;
            var dir=Direction(i,cam.transform.right);
            float weight=hits[i].time/Lifetime;
            var color=new Color(1,.28f,.15f,Mathf.SmoothStep(0,1,weight*2));
            float radius=dir.y<-.65f ? Mathf.Max(115*s,center.y-tip.y+70*s) : 104*s;
            if(eyes)radius=.4f/Mathf.Max(Mathf.Abs(dir.x)/Screen.width,Mathf.Abs(dir.y)/Screen.height);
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
        if (enemy==null || enemy.HiddenFromPlayer || dive<0 && !enemy.Threatens(hero)) return;
        if(Vector3.Dot(enemy.Bounds.center-cam.transform.position,cam.transform.forward)<=0)return;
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
