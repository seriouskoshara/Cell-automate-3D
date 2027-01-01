using UnityEditor;
using UnityEngine;
using static XenoKit;

// Только просмотр. Из игры берём шрифты, словарь и описания программ.
public sealed partial class XenoBench : EditorWindow
{
    const string Folder="Assets/Editor/Xeno/";
    const float Width=1440;
    static readonly string[] pages={"МУТАЦИИ","БОЙ","ТРЕВОГА","СИСТЕМА"};
    static readonly string[] recipes={"Heart","Pulse","Vessel"};
    static readonly string[] keys={"01","02","03","04"};
    XenoKit ui;
    Texture2D heart,dial,mark;
    readonly Texture2D[] worlds=new Texture2D[2];
    float height,beat,countdown=8,combatTime,recoil;
    double last;
    int page=-1,program,hp=84,rounds=2;
    XenoWeapons weapons;
    bool stopped,estonian,applied,night,silenced,guides=true;
    bool settings,clean,reticle=true,showPulse=true;
    int opacity=92;
    XenoText.Vocabulary Words=>estonian?XenoText.Estonian:XenoText.Basque;
    string Heart=>estonian?estonianHeart:basqueHeart;
    static readonly string basqueHeart=XenoText.Encode("bihotza",false).ToUpperInvariant();
    static readonly string estonianHeart=XenoText.Encode("süda",true).ToUpperInvariant();
    float Top=>clean?0:72;
    float Foot=>clean?0:62;
    float Bottom=>height-Foot;
    bool Critical=>hp<=25;
    Color Vitals=>Critical?Alarm:Life;
    int Rate=>hp==0?0:Mathf.RoundToInt(72+(100-hp)*.75f)+(applied?12:0);

    [MenuItem("Tools/Cell Automate 3D/Xeno — стенд интерфейсов")]
    [MenuItem("Tools/Cell Automate 3D/Xeno — прокачка оружия")]
    static void Open()
    {
        var window=GetWindow<XenoBench>("XENO");
        window.minSize=new Vector2(900,540);
        window.Go(-1);
        window.Show();
    }

    void OnEnable()
    {
        wantsMouseMove=true;
        last=EditorApplication.timeSinceStartup;
    }

    void OnDisable()
    {
        ui?.Dispose();
        ui=null;
        weapons=null;
        for(int i=0;i<worlds.Length;i++)
            if(worlds[i])DestroyImmediate(worlds[i]);
    }

    void Update()
    {
        double now=EditorApplication.timeSinceStartup;
        if(now-last<1.0/30)return;
        float dt=Mathf.Clamp((float)(now-last),0,.1f);
        last=now;
        if(copiedUntil>0 && now>=copiedUntil){copiedUntil=0;Repaint();}
        if(stopped || ui==null)return;
        switch(page)
        {
            case 0 when hp>0:beat=Mathf.Repeat(beat+dt*Rate/120f,1);break;
            case 1 when hp>0:
                int second=(int)combatTime;
                combatTime=Mathf.Repeat(combatTime+dt,137);
                if(recoil<=0 && (!showPulse || second==(int)combatTime))return;
                recoil=Mathf.Max(0,recoil-dt*4);
                break;
            case 2 when !silenced && countdown>0:countdown=Mathf.Max(0,countdown-dt);break;
            default:return;
        }
        Repaint();
    }

    void ResetSample()
    {
        program=0;hp=84;rounds=2;
        combatTime=recoil=beat=0;
        countdown=8;
        stopped=applied=night=silenced=settings=example=clean=false;
        guides=reticle=showPulse=true;
        opacity=92;
    }

    void Go(int index)
    {
        if(page==index)return;
        page=index;
        if(index==2){countdown=8;silenced=false;}
    }

    void SelectProgram(int index)
    {
        if(program!=index)applied=false;
        program=index;
    }

    void Confirm()
    {
        if(page==0)applied=!applied;
        if(page==1 && hp>0)
        {
            recoil=rounds>0?1:0;
            rounds=rounds==0?2:rounds-1;
        }
        if(page==2)
        {
            silenced=!silenced;
            if(!silenced)countdown=8;
        }
        if(page==3)example=true;
    }

    void InputKeys()
    {
        var e=Event.current;
        if(e.type!=EventType.KeyDown || e.alt || e.control || e.command)return;
        if(e.keyCode==KeyCode.F2)
        {
            Go(page<0?3:-1);clean=false;e.Use();Repaint();return;
        }
        if(page<0)return;
        switch(e.keyCode)
        {
            case >=KeyCode.Alpha1 and <=KeyCode.Alpha4: Go(e.keyCode-KeyCode.Alpha1);break;
            case KeyCode.Space:stopped=!stopped;break;
            case KeyCode.R:ResetSample();break;
            case KeyCode.F1:clean=!clean;break;
            case KeyCode.Return: case KeyCode.KeypadEnter: Confirm();break;
            case KeyCode.N when page==1:night=!night;break;
            case KeyCode.Tab when page==1:settings=!settings;break;
            case KeyCode.Escape when page==1 && settings:settings=false;break;
            case KeyCode.Escape when clean:clean=false;break;
            case KeyCode.Escape when page==3:example=false;break;
            case KeyCode.T when page==3:Go(2);break;
            case KeyCode.UpArrow when page==0:SelectProgram((program+2)%3);break;
            case KeyCode.DownArrow when page==0:SelectProgram((program+1)%3);break;
            case KeyCode.LeftArrow:hp=Mathf.Max(0,hp-5);break;
            case KeyCode.RightArrow:hp=Mathf.Min(100,hp+5);break;
            default:return;
        }
        e.Use();
        Repaint();
    }

    void Init()
    {
        ui=new XenoKit();
        heart=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"Heart.png");
        // Три створки и ядро. Маски неизменны между кадрами и не попадают в проект.
        mark=ui.Mask(192,192,(x,y)=>{
            float dx=x-95.5f,dy=y-95.5f,r=Mathf.Sqrt(dx*dx+dy*dy);
            if(r<17)return 1;
            float a=Mathf.Atan2(dy,dx);
            float phase=Mathf.Repeat(a+.011f*r,Mathf.PI*2/3);
            return Mathf.Min(Mathf.Min(90-r,r-27),Mathf.Min(phase-.15f,1.94f-phase)*r);
        });
        dial=ui.Mask(1200,1200,(x,y)=>{
            float dx=x-599.5f,dy=y-599.5f,r=Mathf.Sqrt(dx*dx+dy*dy);
            float angle=Mathf.Atan2(dy,dx)/Mathf.PI*180+180;
            float outer=1.6f-Mathf.Abs(r-573);
            float inner=1.6f-Mathf.Abs(r-489);
            float sector=Mathf.Repeat(angle+15,30)-15;
            float tick=Mathf.Repeat(angle+1.5f,3)-1.5f;
            if(r>516 && r<565 && Mathf.Abs(sector)<.22f)return .95f;
            if(r>544 && r<564 && Mathf.Abs(tick)<.13f)return .66f;
            if(r>504 && r<511 && Mathf.Repeat(angle+5,90)<31)return .76f;
            if(r>425 && r<428 && Mathf.Repeat(angle,3)<1.5f)return .4f;
            return Mathf.Max(outer*.33f,inner*.23f);
        });
    }

    void OnGUI()
    {
        if(ui==null)Init();
        InputKeys();
        Draw(position.width,position.height);
        if(Event.current.type==EventType.MouseMove || Event.current.type==EventType.Used || GUI.changed)Repaint();
    }

    void Draw(float w,float h)
    {
        if(page<0)
        {
            weapons??=new XenoWeapons(ui,AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
            if(weapons.Draw(w,h,EditorGUIUtility.pixelsPerPoint))Go(3);
            return;
        }
        float minHeight=676+Top+Foot;
        float s=Mathf.Min(w/Width,h/minHeight);
        if(s<=0)return;
        height=Mathf.Clamp(h/s,minHeight,clean?900:960);
        var original=GUI.matrix;
        var tint=GUI.color;
        GUI.color=Color.white;
        Box(0,0,w,h,Ink);
        GUI.matrix=original*Matrix4x4.TRS(new Vector3((w-s*Width)*.5f,(h-s*height)*.5f),
            Quaternion.identity,new Vector3(s,s,1));
        try
        {
            if(!clean)Header();
            switch(page)
            {
                case 0: Mutation();break;
                case 1: Combat();break;
                case 2: Warning();break;
                case 3: Reference();break;
            }
            if(!clean)Footer();
        }
        finally { GUI.matrix=original;GUI.color=tint; }
    }

    void Header()
    {
        Box(0,Top-1,Width,1,Line);
        Image(new Rect(30,13,46,46),mark,Signal);
        ui.Text(new Rect(84,4,126,60),"XENO",Bone,42,Face.Number);
        Box(215,20,1,32,Line);
        for(int i=0;i<4;i++)
        {
            float x=251+198*i;
            var r=new Rect(x,0,178,Top);
            if(Hit(r))Go(i);
            bool on=i==page;
            Color accent=on?Signal:Over(r)?Bone:Muted;
            ui.Code(new Rect(x+12,1,38,Top),keys[i],accent,17);
            ui.Text(new Rect(x+51,1,125,Top),pages[i],accent,18,Face.Bold);
            if(on)
            {
                Box(x+8,Top-4,153,4,Signal);
                ui.Stripes(new Rect(x+160,Top-4,16,4),Signal,7);
            }
        }
        ui.Code(new Rect(1040,0,210,Top),estonian?"ЭСТОНСКИЙ":"БАСКСКИЙ",Muted,16,1);
        for(int i=0;i<2;i++)
        {
            var r=new Rect(1268+i*70,18,66,36);
            if(Hit(r))estonian=i==1;
            bool on=estonian==(i==1);
            if(on || Over(r))Box(r.x,r.y,r.width,r.height,on?Bone:Surface);
            ui.Code(r,i==1?"ET":"EU",on?Ink:Muted,18,0);
        }
    }

    bool Tool(float x,float y,float width,string key,string title)
    {
        var r=new Rect(x,y,width,40);
        var c=Over(r)?Signal:Bone;
        ui.Keycap(new Rect(x,y+7,key.Length*9+16,26),key,c);
        ui.Text(new Rect(x+key.Length*9+25,y,width-26-key.Length*9,40),title,c,16,Face.Bold);
        return Hit(r);
    }

    void Footer()
    {
        Box(0,Bottom,Width,Foot,Ink);
        Box(0,Bottom,Width,1,Line);
        float y=Bottom+11;
        ui.Code(new Rect(36,y,160,40),"1–4   ЭКРАНЫ",Muted);
        if(Tool(154,y,156,"F1","ЧИСТЫЙ ВИД"))clean=true;
        if(Tool(317,y,133,"F2","ОРУЖИЕ"))Go(-1);
        ui.Code(new Rect(330,y,220,40),"ЗДОРОВЬЕ",Bone,16,1);
        hp=ui.Slider(new Rect(570,y+6,246,28),hp,Vitals);
        ui.Code(new Rect(834,y,81,40),$"{hp:000} HP",Vitals,18);
        if(Tool(1010,y,210,"SPACE",stopped?"ПРОДОЛЖИТЬ":"ПАУЗА"))stopped=!stopped;
        if(Tool(1284,y,130,"R","СБРОС"))ResetSample();
    }
}
