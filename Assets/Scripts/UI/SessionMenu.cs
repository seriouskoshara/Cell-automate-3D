using UnityEngine;
using static GunPaint;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

internal enum MenuPage { Game, Settings, Map, Residents, Workshop }

// Общие кнопки для панелей со свободными координатами и с GUILayout.
internal static class MenuControls
{
    static readonly Color tile=new Color32(38,57,60,255);
    static GUIStyle measure;
    static readonly GUIContent content=new();
    internal static bool Key(Rect r,string title,bool active=false,int size=14)
    {
        bool over=r.Contains(Event.current.mousePosition);
        bool pressed=GUI.Button(r,GUIContent.none,GUIStyle.none);
        Box(r.x,r.y,r.width,r.height,active?Gold:over?Edge:tile);
        Label(r.x+3,r.y,r.width-6,r.height,title,active?Ink:Text,size,active,TextAnchor.MiddleCenter);
        return pressed;
    }

    static Rect Area(string title,GUILayoutOption[] options)
    {
        measure??=new GUIStyle(GUIStyle.none){
            fontSize=14,fixedHeight=31,stretchWidth=true,margin=new RectOffset(2,2,4,4),
            padding=new RectOffset(10,10,0,0)
        };
        content.text=title;
        return GUILayoutUtility.GetRect(content,measure,options);
    }

    internal static bool Button(string title,params GUILayoutOption[] options)=>Key(Area(title,options),title);
    internal static bool Choice(bool selected,string title,params GUILayoutOption[] options)=>
        Key(Area(title,options),title,selected)?!selected:selected;

    internal static bool Toggle(bool value,string title)
    {
        var r=Area(title,System.Array.Empty<GUILayoutOption>());
        if(GUI.Button(r,GUIContent.none,GUIStyle.none))value=!value;
        if(r.Contains(Event.current.mousePosition))Box(r.x,r.y,r.width,r.height,Panel);
        Box(r.x+4,r.center.y-7,30,14,value?Mint:Edge);
        Box(r.x+(value?22:6),r.center.y-5,10,10,value?Ink:Soft);
        Label(r.x+43,r.y,r.width-45,r.height,title,value?Text:Soft);
        return value;
    }

    internal static int Grid(int index,string[] titles,int columns=2)
    {
        Rect row=default;
        for(int i=0;i<titles.Length;i++)
        {
            if(i%columns==0)row=Area("",System.Array.Empty<GUILayoutOption>());
            float step=(row.width+4)/columns;
            if(Key(new Rect(row.x+i%columns*step,row.y,step-4,row.height),titles[i],i==index))
                index=i;
        }
        return index;
    }

    // IMGUI обрезает текстуру до поворота. Сначала отсекаем концы отрезка
    // по границам окна, затем растягиваем короткий штрих из его середины.
    internal static void Line(Vector2 a,Vector2 b,Color tint,float weight,Vector2 size)
    {
        if(Event.current.type!=EventType.Repaint)return;
        var d=b-a;
        float start=0,end=1;
        bool Clip(float pos,float delta,float length)
        {
            if(Mathf.Abs(delta)<.001f)return pos>=0 && pos<=length;
            float t0=-pos/delta,t1=(length-pos)/delta;
            start=Mathf.Max(start,Mathf.Min(t0,t1));
            end=Mathf.Min(end,Mathf.Max(t0,t1));
            return start<end;
        }
        if(!Clip(a.x,d.x,size.x) || !Clip(a.y,d.y,size.y))return;
        var center=a+d*((start+end)*.5f);
        d*=end-start;
        if(d.sqrMagnitude<.25f)return;
        if(Mathf.Abs(d.x)<.01f){Box(center.x-weight/2,center.y-Mathf.Abs(d.y)/2,weight,Mathf.Abs(d.y),tint);return;}
        if(Mathf.Abs(d.y)<.01f){Box(center.x-Mathf.Abs(d.x)/2,center.y-weight/2,Mathf.Abs(d.x),weight,tint);return;}
        var original=GUI.matrix;
        GUI.matrix=Matrix4x4.identity;
        GUIUtility.ScaleAroundPivot(new Vector2(d.magnitude/2,1),center);
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,center);
        GUI.matrix=original*GUI.matrix;
        Box(center.x-1,center.y-weight/2,2,weight,tint);
        GUI.matrix=original;
    }
}

// Все вкладки используют одну область. Ввод в верхней полосе не попадает в мир.
internal static class GameTabs
{
    internal static float Height=>Mathf.Round(Mathf.Clamp(Screen.height*.058f,46,74));
    internal static Rect Body=>new(0,Height,Screen.width,Screen.height-Height);
    static readonly string[] titles={"В игру","Настройки","Карта","Профайлер жителей","Мастерская"};
    static readonly string[] shortcuts={"Esc","F4","M","F8","G"};
    static readonly float[] widths={.15f,.2f,.15f,.29f,.21f};
    internal static MenuPage? Draw(MenuPage current,bool residents,bool workshop,bool enabled,bool back,
        out bool openMaterials)
    {
        float h=Height;
        bool pause=current==MenuPage.Game;
        float width=Mathf.Min(Screen.width,h*(pause?26:22));
        float x=(Screen.width-width)*.5f;
        float materialsWidth=pause?width*.16f:0;
        width-=materialsWidth;
        openMaterials=false;
        int font=Mathf.RoundToInt(Mathf.Clamp(width/72,13,h*.32f));
        bool keys=width>=860;
        Box(0,0,Screen.width,h,Ink);
        Box(0,h-1,Screen.width,1,Edge);
        MenuPage? result=null;
        for(int i=1;i<=5;i++)
        {
            int k=i%5;
            if(k==0 && pause)
            {
                var button=new Rect(x+2,4,materialsWidth-4,h-8);
                openMaterials=MenuControls.Key(button,"Материалы",false,Mathf.Min(font,
                    Mathf.Max(9,Mathf.FloorToInt(button.width/6))));
                x+=materialsWidth;
            }
            var id=(MenuPage)k;
            bool available=enabled && (id!=MenuPage.Residents || residents) && (id!=MenuPage.Workshop || workshop);
            bool active=current==id && k!=0;
            float w=width*widths[k];
            var r=new Rect(x+2,4,w-4,h-8);
            bool over=available && r.Contains(Event.current.mousePosition);
            if(available && GUI.Button(r,GUIContent.none,GUIStyle.none) && !active)result=id;
            if(active || over)Box(r.x,r.y,r.width,r.height,active?new Color32(60,55,43,255):Panel);
            if(active)Box(r.x,h-4,r.width,3,Gold);
            Color tint=!available?new Color32(116,136,135,255):active?Gold:over?Mint:Text;
            string name=width<760 && k==3?"Жители":k==0 && current!=MenuPage.Game?(back?"Назад":"Закрыть"):titles[k];
            if(width<610 && k==0)name="Esc";
            if(keys)
            {
                float pill=h*.68f;
                Box(x+12,(h-pill*.72f)/2,pill,pill*.72f,active?Gold:Edge);
                Label(x+12,0,pill,h,shortcuts[k],active?Ink:tint,font-2,true,TextAnchor.MiddleCenter);
                Label(x+18+pill,0,w-pill-26,h,name,tint,font,true,TextAnchor.MiddleCenter);
            }
            else Label(x,0,w,h,name,tint,font,true,TextAnchor.MiddleCenter);
            x+=w;
        }
        return result;
    }
}

public partial class WorldController
{
    static WorldController viewer;
    internal static bool MapOpen=>viewer && viewer.menu==MenuPage.Map;
    internal static bool WorldBlocked=>viewer && viewer.paused;
    internal bool SettingsOpen=>menu==MenuPage.Settings;
    internal bool Inspecting=>menu==MenuPage.Residents;
    internal VillagePopulation.Inspector inspector;
    internal FieldWorkshop fieldWorkshop;
    WorldMapView map;
    MenuPage menu;
    MenuPage? requestedPage;
    MenuPage afterWorkshop;
    bool returnToInspector;
    bool savedPause,releaseMouse,savedCursor;
    float savedScale;
    CursorLockMode savedLock;
    bool PauseTabs=>ready && paused && Population?.Ended!=true && !HudHidden && !EditingRules && menu==MenuPage.Game;
    bool CanEditGun=>shooter!=null && Population?.Ended!=true;
    bool Available(MenuPage page)=>page switch {
        MenuPage.Workshop=>CanEditGun, MenuPage.Residents=>Population!=null, _=>true
    };

    internal void Inspect(bool open)
    {
        if(open)SwitchMenu(MenuPage.Residents);
        else if(Inspecting)LeaveMenu();
    }
    internal void OpenMap()=>SwitchMenu(MenuPage.Map);
    internal void CloseMap()
    {
        if(map!=null)SwitchMenu(returnToInspector?MenuPage.Residents:MenuPage.Game);
    }

    // Состояние игры сохраняем на входе в меню, а не при каждом переходе.
    // Инспектор живёт до выхода, чтобы сохранить выбор, ракурс и поиск.
    void SwitchMenu(MenuPage next)
    {
        if(next==menu || !ready || !Available(next) || EditingRules && next!=MenuPage.Game)return;
        if(fieldWorkshop!=null)
        {
            afterWorkshop=next;
            fieldWorkshop.RequestClose();
            return;
        }
        if(next==MenuPage.Game){LeaveMenu();return;}
        JoinSimulation();
        shooter?.StopAiming();
        player?.CancelShiftTap();
        if(menu==MenuPage.Game)
        {
            savedPause=paused;
            savedScale=Time.timeScale;
            savedLock=Cursor.lockState;
            savedCursor=Cursor.visible;
            viewer=this;
        }
        Cursor.lockState=CursorLockMode.None;
        Cursor.visible=true;
        GUIUtility.keyboardControl=0;
        GUIUtility.hotControl=0;
        map?.Dispose();
        map=null;
        var previous=menu;
        returnToInspector=Inspecting && next==MenuPage.Map;
        menu=next;
        pointerOverUI=true;
        if(shooter!=null)shooter.Editing=menu==MenuPage.Workshop && Population?.Run!=true;
        if(Inspecting || menu==MenuPage.Map && Population!=null)
            inspector??=new VillagePopulation.Inspector(Population,showEnemyPaths,savedPause);
        if(Inspecting && (previous!=MenuPage.Game || savedPause))inspector.ShowTreeOnFirstVisit();
        if(Population!=null)Population.debug=Inspecting?inspector:null;
        if(menu==MenuPage.Map)
        {
            Vector2? point=player==null?null:new Vector2(player.pos.x,player.pos.z)/voxelSize;
            map=new WorldMapView(new WorldMapSource(currentSeed,voxelSize,library,terrain,w,store,point,buildings?.Home));
            if(inspector!=null)
            {
                map.selectYard=cell=>{
                    if(!inspector.ChooseYard(cell))return false;
                    returnToInspector=true;
                    return true;
                };
                if(inspector.mapTarget!=null || inspector.mapPoint.HasValue)inspector.ApplyMapSelection(map);
            }
        }
        if(menu==MenuPage.Workshop && Population?.Run==true)
        {
            fieldWorkshop=new FieldWorkshop(Population,shooter.RunGun,fp,library,reg);
            afterWorkshop=MenuPage.Game;
        }
        UpdateMenuPause();
    }

    void UpdateMenuPause()
    {
        paused=!Inspecting || inspector.freeze || Population.Ended;
        Time.timeScale=paused?0:savedScale;
        Listen();
    }

    void LeaveMenu()
    {
        requestedPage=null;
        if(menu==MenuPage.Game)return;
        map?.Dispose();
        map=null;
        fieldWorkshop?.Dispose();
        fieldWorkshop=null;
        if(shooter!=null)shooter.Editing=false;
        if(Population!=null)Population.debug=null;
        inspector?.Dispose();
        inspector=null;
        viewer=null;
        menu=MenuPage.Game;
        paused=savedPause || Population?.Ended==true;
        Time.timeScale=savedScale;
        Cursor.lockState=savedLock;
        Cursor.visible=savedCursor;
        GUIUtility.keyboardControl=GUIUtility.hotControl=0;
        releaseMouse=true;
        pointerOverUI=false;
        Listen();
    }

    bool HandleMenu()
    {
#if ENABLE_INPUT_SYSTEM
        var kb=Keyboard.current;
        bool f4=kb?.f4Key.wasPressedThisFrame==true, f8=kb?.f8Key.wasPressedThisFrame==true;
        bool m=kb?.mKey.wasPressedThisFrame==true, g=kb?.gKey.wasPressedThisFrame==true;
        bool esc=kb?.escapeKey.wasPressedThisFrame==true, reload=kb?.lKey.wasPressedThisFrame==true;
        bool held=Mouse.current?.leftButton.isPressed==true || Mouse.current?.rightButton.isPressed==true;
#else
        bool f4=Input.GetKeyDown(KeyCode.F4),f8=Input.GetKeyDown(KeyCode.F8);
        bool m=Input.GetKeyDown(KeyCode.M),g=Input.GetKeyDown(KeyCode.G);
        bool esc=Input.GetKeyDown(KeyCode.Escape),reload=Input.GetKeyDown(KeyCode.L);
        bool held=Input.GetMouseButton(0) || Input.GetMouseButton(1);
#endif
        releaseMouse&=held;
        var next=requestedPage;
        requestedPage=null;
        if(EditingRules)
        {
            if(menu!=MenuPage.Game)LeaveMenu();
            return false;
        }
        if(fieldWorkshop?.Confirming==true)
        {
            if(esc || g)fieldWorkshop.RequestClose();
            next=null;
        }
        else
        {
            bool typing=GUIUtility.keyboardControl!=0;
            MenuPage? key=f4?MenuPage.Settings:f8?MenuPage.Residents:!typing && m?MenuPage.Map:
                !typing && g?MenuPage.Workshop:null;
            if(key.HasValue)next=key;
            if(Inspecting && (inspector.mapTarget!=null || inspector.mapPoint.HasValue))next=MenuPage.Map;
            if(esc && menu!=MenuPage.Game || key==menu || map?.CloseRequested==true)
                next=map!=null && returnToInspector?MenuPage.Residents:MenuPage.Game;
            if(reload && !typing)fieldWorkshop?.Reload();
        }
        var previous=menu;
        if(next.HasValue)SwitchMenu(next.Value);
        if(fieldWorkshop!=null)
        {
            fieldWorkshop.Tick(Time.unscaledDeltaTime);
            if(fieldWorkshop.Finish())
            {
                fieldWorkshop.Dispose();
                fieldWorkshop=null;
                SwitchMenu(afterWorkshop);
            }
            else if(!fieldWorkshop.Confirming)afterWorkshop=MenuPage.Game;
        }
        if(menu==MenuPage.Game)return previous!=MenuPage.Game;
        if(Inspecting)
        {
            JoinSimulation();
            UpdateMenuPause();
        }
        // Карта и полевая мастерская работают со снимками. Остальным вкладкам
        // нужна отрисовка игрового мира даже при нулевом шаге.
        return map!=null || fieldWorkshop!=null;
    }

    void DrawTabs()
    {
        bool back=map!=null && returnToInspector;
        var next=GameTabs.Draw(menu,Population!=null,CanEditGun,fieldWorkshop?.Confirming!=true,back,
            out bool openMaterials);
        if(openMaterials)
        {
            shooter?.StopAiming();
            ui.OpenMaterials(library,selected);
            return;
        }
        if(next.HasValue)
        {
            if(next==MenuPage.Game && PauseTabs)
            {
                if(Population?.Ended!=true)paused=false;
                releaseMouse=true;
            }
            else requestedPage=next==MenuPage.Game && back?MenuPage.Residents:next;
        }
    }

    void DrawMenu()
    {
        var area=GameTabs.Body;
        switch(menu)
        {
            case MenuPage.Settings: graphicsPanel.Draw(this,ui,buildings?.village!=null?powerLines:null,area);break;
            case MenuPage.Map: map.Draw(area,true);break;
            case MenuPage.Residents: inspector.Draw(camCtl.cam);break;
            case MenuPage.Workshop:
                if(fieldWorkshop!=null)fieldWorkshop.Draw(area);
                else shooter.Draw(area);
                break;
        }
        DrawTabs();
    }
}
