using UnityEngine;

internal sealed class XenoHud
{
    internal struct Readout
    {
        internal float open,fraction,bearing,rate;
        internal int seconds,cycle,enemies,shards,unread,metres;
        internal bool alert,workshop,risk,blocked,program;
        internal string goal,hull,status;
    }

    // Цвета вершин в линейном пространстве рендера.
    internal static readonly Color Amber=new(1,.49f,.07f), Mint=new(.18f,.96f,.75f),
        Ice=new(.21f,.70f,1), Copper=new(1,.30f,.065f),
        Cream=new(1,.9f,.68f), Alert=new(1,.115f,.047f);
    static readonly Color ink=new(.002f,.009f,.014f), pale=new(.6f,.74f,.72f);
    readonly XenoCanvas g=new();
    XenoText.Vocabulary words;
    float open,detail;
    static Color Fade(Color c,float alpha) { c.a=alpha; return c; }
    internal void Dispose()=>g.Dispose();

    internal void DrawImage(RenderTexture target,RenderOptions options,ActorLife life,Shotgun gun,Readout data)
    {
        open=detail=0;
        g.opacity=1;
        g.Begin(target.width,target.height);
        try { Windows(options,life,gun,data,default); }
        finally { g.End(); }
    }

    internal void DrawTab(Camera cam,RenderOptions options,ActorLife life,Shotgun gun,Readout data,XenoProjector.Beam pose)
    {
        open=data.open;
        detail=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.58f,1,open));
        g.opacity=open*(1-options.tabTransparency*.01f);
        if(g.opacity<=0) return;
        var layout=new XenoProjection.Layout(cam,pose);
        g.Begin(cam.pixelWidth,cam.pixelHeight);
        try { Windows(options,life,gun,data,layout); }
        finally { g.End(); }
    }

    void Windows(RenderOptions options,ActorLife life,Shotgun gun,Readout data,XenoProjection.Layout layout)
    {
        words=options.xenoEstonian ? XenoText.Estonian : XenoText.Basque;
        Panel(-1,false,data.alert?Alert:Amber);
        Pulse(data);
        Panel(-1,true,life.HP<=life.Max*.25f?Alert:Mint);
        Health(life,data);
        Panel(1,false,Ice);
        Target(data);
        Panel(1,true,data.risk || data.blocked?Alert:Copper);
        Charge(gun,data);

        void Panel(int side,bool lower,Color color)
        {
            // Один и тот же рисунок для линз и режима чтения. В атласе
            // 2 × 2 окна по 320 × 110 с полями для свечения рамки.
            g.Plane(open>0 ? layout.Panel(side,lower,open) :
                Matrix4x4.TRS(new Vector3(side<0?20:660,lower?236:16),Quaternion.identity,new Vector3(2,2,1)));
            Frame(side,color);
        }
    }

    void Frame(int side,Color color)
    {
        float height=94+62*open;
        float X(float x)=>side<0 ? x : 300-x;
        Color bg=Fade(ink,.55f+.12f*open);
        Color border=Fade(color,.72f);
        g.Quad(new(X(24),0),new(X(300),0),new(X(300),24),new(X(0),24),bg);
        g.Rect(0,24,300,height-36,bg);
        g.Quad(new(X(0),height-12),new(X(300),height-12),new(X(288),height),new(X(0),height),bg);
        // Локальное свечение рамки. Остальной кадр и настройки bloom не меняются.
        var glow=Fade(color,.075f);
        g.Line(X(24),0,X(300),0,10,glow,true);
        g.Line(X(0),24,X(24),0,8,glow,true);
        g.Line(X(0),height,X(288),height,8,glow,true);
        g.Line(X(300),height-12,X(300),0,8,glow,true);
        g.Line(X(0),24,X(0),height,8,glow,true);
        g.Line(X(0),24,X(24),0,3,color);
        g.Line(X(24),0,X(300),0,2,color);
        g.Line(X(0),24,X(0),height,1,border);
        g.Line(X(0),height,X(288),height,1,border);
        g.Line(X(288),height,X(300),height-12,1,border);
        g.Line(X(300),height-12,X(300),0,1,border);
        g.Line(X(300),8,X(300),29,4,color);
        for(int i=0;i<3;i++)
        {
            float x=250+i*13;
            g.Quad(new(X(x),-2),new(X(x+8),-2),new(X(x+5),3),new(X(x-3),3),color);
        }
        if(detail>0) g.Rect(19,94,262,1,Fade(color,.45f*detail));
    }

    void Heading(string glyphs,string label,Color color,float width=120)
    {
        g.Text(glyphs,18,23-9*detail,width,25,color,-1,open>.8f?g.Mincho:g.Gothic);
        if(detail>0) g.Text(label,19,45,width,11,Fade(Cream,detail));
    }

    void Bar(float x,float y,float width,float height,float fill,Color color)
    {
        const int n=20;
        float step=width/n;
        for(int i=0;i<n;i++)
            g.Rect(x+i*step,y,step-2,height,Fade(color,Mathf.Lerp(.12f,1,Mathf.Clamp01(n*fill-i))));
    }

    void Pulse(Readout data)
    {
        var accent=data.alert?Alert:Amber;
        Bar(19,68,264,11,data.fraction,accent);
        int minutes=data.seconds/60,seconds=data.seconds%60;
        if(minutes<100)
        {
            Digit(155,minutes/10,accent);
            Digit(185,minutes%10,accent);
            g.Rect(215,24,4,5,accent);
            g.Rect(215,40,4,5,accent);
            Digit(225,seconds/10,accent);
            Digit(255,seconds%10,accent);
        }
        else g.Text($"{minutes}:{seconds:00}",146,14,135,40,accent,1);
        Heading(data.alert?words.danger:words.pulse,"ДО ИМПУЛЬСА",accent);
        if(detail<=0) return;
        g.Text(words.cycle,19,110,67,13,Fade(accent,detail),-1,g.Stencil);
        g.Text(words.enemies,151,110,79,13,Fade(accent,detail),-1,g.Stencil);
        g.Text("ЦИКЛ",19,131,70,10,Fade(Cream,detail));
        g.Text("ВРАГИ",151,131,73,10,Fade(Cream,detail));
        g.Text(data.cycle.ToString("00"),89,115,38,21,Fade(Cream,detail),1);
        g.Text(data.enemies.ToString(),230,115,51,21,Fade(Cream,detail),1);
    }

    static readonly int[] masks={63,6,91,79,102,109,125,7,127,111};
    void Digit(float x,int digit,Color color)
    {
        int bits=masks[digit];
        void Segment(int bit,float x1,float y1,float x2,float y2)
        {
            if((bits & bit)!=0) g.Line(x+x1,y1,x+x2,y2,4.6f,color);
        }
        Segment(1,4,14,21,14);
        Segment(2,23,17,22,32);
        Segment(4,22,37,21,52);
        Segment(8,2,55,19,55);
        Segment(16,0,52,1,37);
        Segment(32,1,32,2,17);
        Segment(64,3,34.5f,20,34.5f);
    }

    void Health(ActorLife life,Readout data)
    {
        float health=life.HP/life.Max;
        Color accent=health<=.25f?Alert:Mint;
        Bar(113,66,170,15,health,accent);
        g.Line(19,74,34,74,2.4f,accent);
        g.Line(34,74,40,68,2.4f,accent);
        g.Line(40,68,46,74,2.4f,accent);
        g.Line(46,74,54,74,2.4f,accent);
        g.Line(54,74,59,59,2.4f,accent);
        g.Line(59,59,65,86,2.4f,accent);
        g.Line(65,86,71,68,2.4f,accent);
        g.Line(71,68,77,74,2.4f,accent);
        g.Line(77,74,96,74,2.4f,accent);
        Heading(words.health,"ЗДОРОВЬЕ",accent);
        g.Text(Mathf.CeilToInt(life.HP).ToString(),139,15,90,38,Cream,1);
        g.Text($"/{life.Max:0}",232,34,50,18,Cream);
        if(detail<=0) return;
        g.Text(words.shards,19,110,87,13,Fade(accent,detail),-1,g.Stencil);
        g.Text(data.program?"РАЗВИТИЕ":"ОСКОЛКИ",19,131,83,10,Fade(Cream,detail));
        g.Text(data.shards.ToString("00"),99,115,43,21,Fade(Cream,detail),1);
        g.Text("G   МАСТЕРСКАЯ",157,110,124,11,Fade(accent,detail),1);
        g.Text(data.program?"ОЧКИ":$"НОВЫХ   {data.unread}",157,130,124,11,Fade(Cream,detail),1);
    }

    void Target(Readout data)
    {
        if(!data.workshop)
        {
            // Отсчёт от направления взгляда, цель за спиной — у края шкалы.
            float t=.5f+.5f*data.bearing/Mathf.PI;
            for(int i=0;i<=24;i++)
            {
                float tick=i%6==0 ? 13 : 6;
                g.Rect(19+10.84f*i,80-tick,2,tick,Ice);
            }
            float marker=20+260*t;
            g.Quad(new(marker-7,62),new(marker+7,62),new(marker,76),new(marker,76),Ice);
            var p=new Vector2(266,35);
            var d=g.LocalDirection(p,new Vector2(Mathf.Sin(data.bearing),-Mathf.Cos(data.bearing)));
            var r=Vector2.Perpendicular(d);
            g.Quad(p+d*19,p-d*13+r*13,p-d*6,p-d*13-r*13,Ice);
            g.Line(p.x-d.x*5,p.y-d.y*5,p.x-d.x*19,p.y-d.y*19,3,Ice);
            g.Text(data.metres.ToString(),138,15,80,37,Cream,1);
            g.Text("М",222,37,18,14,Cream);
        }
        else
        {
            g.Text("G",174,13,105,42,Cream,1);
            g.Text("МАСТЕРСКАЯ",19,66,262,14,Ice,0);
        }
        Heading(words.target,"ЦЕЛЬ",Ice);
        if(detail<=0) return;
        g.Quad(new(19,125),new(27,117),new(35,125),new(27,133),Fade(Ice,detail));
        g.Text(data.goal.ToUpperInvariant(),44,114,237,19,Fade(Cream,detail));
    }

    void Charge(Shotgun gun,Readout data)
    {
        if(gun.nodes is NodeWeapon weapon)
        {
            int current=weapon.Next;
            var status=weapon.Busy?"ОЧЕРЕДЬ":weapon.Reloading?"ЗАРЯДКА":current<0?"ПУСТО":"СТВОЛ "+(current+1);
            Heading(words.charge,status,Copper,132);
            g.Text(weapon.Reloading?(data.rate>0?$"{weapon.Remaining/data.rate:0.0} С":"СТОП"):
                current<0?"R":$"{current+1} / {weapon.barrels.Count}",155,17,126,32,Cream,1);
            float width=262f/weapon.barrels.Count;
            for(int i=0;i<weapon.barrels.Count;i++)
                g.Rect(19+width*i,65,width*.9f,15,i==current?Mint:weapon.barrels[i].Ready?Copper:Fade(pale,.26f));
            if(data.hull!=null)g.Text(data.hull,12,96,276,14,data.blocked?Alert:Mint,0);
            if(detail>0)g.Text($"ЛКМ   ОГОНЬ       R   {weapon.Remaining:0.00} С",19,126,262,13,Fade(Cream,detail));
            return;
        }
        bool loading=gun.Remaining>0;
        var next=gun.Preview(gun.Next);
        var round=next.round;
        Color accent=data.risk || data.blocked ? Alert : Copper;
        bool shot=round.payload==GunCard.Buckshot;
        for(int i=0;i<2;i++)
        {
            float x=i==0 ? 62 : 160;
            bool pending=(gun.PendingLoad&(1<<i))!=0;
            Color fill=gun.HasRound(i) ? accent : Fade(accent,.15f);
            float inset=i==0?8:-8;
            g.Quad(new(x,65),new(x+78,65),new(x+78-inset,80),new(x-inset,80),fill);
            if(pending)
                g.Rect(x+(i==0?0:8),70,70*gun.ReloadProgress,5,Mint);
        }
        if(loading) g.Rect(19,87,262*gun.ReloadProgress,2.4f,Mint);
        string label=(data.hull ?? data.status)?.ToUpperInvariant();
        Heading(data.risk ? words.danger : shot ? words.shot : words.charge,label,accent,132);
        string value=loading ? data.rate<=.001f ? "СТОП" : $"{gun.TimeToClose/data.rate:0.0} С" :
            data.risk ? "!" : gun.Loaded==0 ? "R" :
            shot ? $"{next.Count} × {round.ImpactDamage:0.#}" : GunNames.Shell(round.payload).ToUpperInvariant();
        g.Text(value,155,17,126,32,Cream,1);
        g.Text("ЛКМ",15,66,38,12,gun.HasRound(0)?accent:pale);
        g.Text("ПКМ",247,66,38,12,gun.HasRound(1)?accent:pale,1);
        if(data.hull!=null && detail<1)
            g.Text(data.hull,12,99,276,15,Fade(data.blocked?Alert:Mint,1-detail),0);
        if(detail<=0) return;
        g.Text(words.left,19,107,97,13,Fade(accent,detail),-1,g.Stencil);
        g.Text(words.right,184,107,97,13,Fade(accent,detail),1,g.Stencil);
        for(int i=0;i<2;i++)
        {
            bool ready=gun.HasRound(i);
            var payload=gun.Preview(i).round.payload;
            string state=ready ? payload==round.payload ? "ГОТОВ" : GunNames.Shell(payload).ToUpperInvariant() :
                (gun.PendingLoad&(1<<i))!=0 ? "ЗАРЯДКА" : "ПУСТО";
            g.Text((i==0?"ЛЕВЫЙ · ":"ПРАВЫЙ · ")+state,i==0?19:155,130,126,11,
                Fade(ready?Cream:pale,detail),i==0?-1:1);
        }
    }
}
