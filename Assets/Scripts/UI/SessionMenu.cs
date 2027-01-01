using UnityEngine;
using static GunPaint;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

internal enum MenuPage { Game, Settings, Materials, Map, Residents, Workshop, Debris, Mutations }

// Общие кнопки для панелей со свободными координатами и с GUILayout.
internal static class MenuControls
{
    static GUIStyle measure;
    static readonly GUIContent content=new();
    internal static bool Key(Rect r,string title,bool active=false,int size=14,bool enabled=true,bool main=false)
    {
        enabled&=GUI.enabled;
        bool over=enabled && r.Contains(Event.current.mousePosition);
        bool pressed=enabled && GUI.Button(r,GUIContent.none,GUIStyle.none);
        Face(r,active,over,enabled,main);
        var color=!enabled?Soft:main?Ink:active?Gold:over?Mint:Text;
        Label(r.x+4,r.y,r.width-8,r.height,title,color,size,active || main,TextAnchor.MiddleCenter);
        return pressed;
    }

    internal static void Face(Rect r,bool active,bool over,bool enabled=true,bool main=false)
    {
        var accent=active || main?Gold:Mint;
        var edge=!enabled?Panel:over?Text:active || main?accent:Edge;
        var fill=!enabled?Panel:main?over?XenoHud.Cream.gamma:Gold:active || over?
            Color.Lerp(Ink,accent,over?.22f:.14f):Tile;
        XenoMenu.Card(r,fill,edge);
        if(active && enabled)Box(r.x,r.y+7,3,r.height-8,accent);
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

    internal static bool Toggle(bool value,string title) =>
        Toggle(Area(title,System.Array.Empty<GUILayoutOption>()),value,title);

    internal static bool Toggle(Rect r,bool value,string title)
    {
        if(GUI.Button(r,GUIContent.none,GUIStyle.none))value=!value;
        bool over=GUI.enabled && r.Contains(Event.current.mousePosition);
        Box(r.x,r.y,r.width,r.height,over?Tile:Panel);
        float x=r.xMax-44,y=r.center.y-8;
        var color=value?Mint:Soft;
        XenoMenu.Card(new Rect(x,y,36,16),value?Color.Lerp(Ink,Mint,.2f):Ink,over?Text:color);
        Box(x+(value?20:4),y+4,12,8,color);
        Label(r.x+9,r.y,r.width-59,r.height,title,value?Text:Soft,14);
        return value;
    }

    static GUIStyle thumb;
    internal static float Slider(float value,float min,float max)
    {
        return Slider(GUILayoutUtility.GetRect(40,26,GUILayout.ExpandWidth(true)),value,min,max);
    }

    internal static float Slider(Rect r,float value,float min,float max)
    {
        thumb??=new GUIStyle(GUIStyle.none){fixedWidth=10,fixedHeight=24};
        float result=GUI.HorizontalSlider(r,value,min,max,GUIStyle.none,thumb);
        if(Event.current.type==EventType.Repaint)
        {
            float t=Mathf.InverseLerp(min,max,result);
            var track=new Rect(r.x+5,r.center.y-4,r.width-10,8);
            XenoMenu.Meter(track,t,Ice);
            float x=track.x+t*track.width;
            Box(x-5,r.center.y-10,10,20,Ink);
            Box(x-3,r.center.y-9,6,18,r.Contains(Event.current.mousePosition)?Gold:Mint);
        }
        return result;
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
    internal static float Height=>Mathf.Round(Mathf.Clamp(Screen.height*.073f,54,Mathf.Clamp(Screen.width/16f,54,82)));
    internal static Rect Body=>new(0,Height,Screen.width,Screen.height-Height);
    static readonly string[] titles={"В игру","Настройки","Материалы и реакции","Карта","Профайлер жителей","Мастерская","Полигон","Мутации"};
    static readonly string[] shortcuts={"Esc","F4","F3","M","F8","G","F2","F7"};
    static readonly float[] widths={.096f,.126f,.173f,.086f,.163f,.134f,.106f,.116f};
    static readonly Color[] accents={Mint,Ice,Mint,Ice,Gold,Copper,Ice,Copper};

    internal static MenuPage? Draw(MenuPage current,bool residents,bool workshop,bool enabled,bool back)
    {
        float h=Height;
        float width=Mathf.Min(Screen.width,h*25);
        float x=(Screen.width-width)*.5f;
        int font=Mathf.RoundToInt(Mathf.Clamp(width/85,11,h*.25f));
        bool keys=width>=1020,script=width>=660;
        Box(0,0,Screen.width,h,Ink);
        Box(0,h-1,Screen.width,1,Edge);
        var words=XenoMenu.Words;
        MenuPage? result=null;
        for(int i=1;i<=titles.Length;i++)
        {
            int k=i%titles.Length;
            var id=(MenuPage)k;
            bool available=enabled && (id!=MenuPage.Residents || residents) && (id!=MenuPage.Workshop || workshop);
            bool active=current==id && k!=0;
            float w=width*widths[k];
            var r=new Rect(x+2,5,w-4,h-10);
            bool over=available && r.Contains(Event.current.mousePosition);
            if(available && GUI.Button(r,GUIContent.none,GUIStyle.none) && !active)result=id;
            Color accent=available?accents[k]:Edge;
            if(active || over || k==0)
                XenoMenu.Card(r,Color.Lerp(Ink,accent,over?.18f:active?.13f:.06f),active || over?accent:Edge);
            else Box(x+1,h*.24f,1,h*.52f,Edge);
            if(active)Box(r.x+7,h-6,r.width-14,3,accent);
            string name=width<500?shortcuts[k]:id switch {
                MenuPage.Game=>width<590?"Esc":current==MenuPage.Game?"В игру":back?"Назад":"Закрыть",
                MenuPage.Residents when width<1390=>"Жители",
                MenuPage.Materials when width<1390=>"Материалы",
                _=>titles[k]
            };
            float tx=x+10;
            if(keys)
            {
                float key=h*.54f;
                XenoMenu.Card(new Rect(tx,h*.28f,key,h*.44f),active?accent:Panel,accent);
                Label(tx,0,key,h,shortcuts[k],active?Ink:accent,font-1,true,TextAnchor.MiddleCenter);
                tx+=key+9;
            }
            if(script)
            {
                string code=id switch {
                    MenuPage.Settings=>words.settings,MenuPage.Materials=>words.materials,
                    MenuPage.Map=>words.map,MenuPage.Residents=>words.residents,
                    MenuPage.Workshop or MenuPage.Debris=>words.workshop,MenuPage.Mutations=>words.residents,_=>words.game
                };
                XenoMenu.Script(new Rect(tx,h*.12f,x+w-tx-3,h*.37f),code,accent,font+1);
            }
            float y=script?h*.43f:0;
            Label(script?tx:x,y,script?x+w-tx-3:w,script?h*.43f:h,name,!available?Soft:active || over?accent:Text,
                font,true,script?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter);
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
    DebrisRange debrisRange;
    MutationRange mutationRange;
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
    internal static void TestGrowth(VillagePopulation.Creature c,int index)
    {
        if(!viewer || viewer.Population==null)return;
        viewer.SwitchMenu(MenuPage.Mutations);
        if(viewer.mutationRange==null)return;
        viewer.Population.InspectGrowth(viewer.mutationRange,c,index);
    }
    internal void CloseMap()
    {
        if(map!=null)SwitchMenu(returnToInspector?MenuPage.Residents:MenuPage.Game);
    }

    MenuPage VisibleMenu=>debrisRange!=null?MenuPage.Debris:menu;

    void OpenRange()
    {
        debrisRange=new DebrisRange(library,reg,fp,graphics.impactWaveStrength){CanEdit=CanEditGun};
        if(fieldWorkshop!=null)fieldWorkshop.OpenRange(debrisRange);
        else if(shooter?.RunGun.nodes is NodeWeapon nodes)debrisRange.OpenGraph(shooter.RunGun,nodes);
        else if(menu==MenuPage.Workshop)shooter.OpenRange(debrisRange);
        else debrisRange.OpenWeapon(shooter?.RunGun,shooter?.RunGun.Next??0);
        debrisRange.SetModel(shooter?.MountedWeapon);
    }

    void SwitchMenu(MenuPage next)
    {
        if(next==VisibleMenu || !ready || !Available(next))return;
        // Из верстака стенд открывается поверх того же черновика.
        // Подтверждение потребуется только при выходе из самой мастерской.
        if(menu==MenuPage.Workshop && next==MenuPage.Debris)
        {
            if(fieldWorkshop?.CanOpenRange==false)return;
            GUIUtility.hotControl=GUIUtility.keyboardControl=0;
            OpenRange();
            return;
        }
        if(menu==MenuPage.Workshop && debrisRange!=null)
        {
            debrisRange.Dispose();
            debrisRange=null;
            GUIUtility.hotControl=GUIUtility.keyboardControl=0;
            if(next==MenuPage.Workshop)return;
        }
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
        debrisRange?.Dispose();
        debrisRange=null;
        var previous=menu;
        if(previous==MenuPage.Mutations){mutationRange?.Dispose();mutationRange=null;}
        if(previous==MenuPage.Materials)
        {
            ui.CloseRules();
            // Подтверждённое при закрытии поле должно попасть в снимок карты или мастерской.
            ApplyEditorChanges();
        }
        returnToInspector=Inspecting && next is MenuPage.Map or MenuPage.Mutations;
        menu=next;
        if(menu==MenuPage.Mutations)mutationRange??=new MutationRange(weaponModel,library);
        if(menu==MenuPage.Debris)OpenRange();
        if(menu==MenuPage.Materials)ui.OpenMaterials(library,selected);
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
            fieldWorkshop=new FieldWorkshop(Population,shooter.RunGun,fp,library,reg,shooter.MountedWeapon);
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
        mutationRange?.Dispose();
        mutationRange=null;
        requestedPage=null;
        if(menu==MenuPage.Game)return;
        if(menu==MenuPage.Materials)ui.CloseRules();
        map?.Dispose();
        map=null;
        debrisRange?.Dispose();
        debrisRange=null;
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
        bool f2=kb?.f2Key.wasPressedThisFrame==true;
        bool f7=kb?.f7Key.wasPressedThisFrame==true;
        bool f3=kb?.f3Key.wasPressedThisFrame==true;
        bool f4=kb?.f4Key.wasPressedThisFrame==true, f8=kb?.f8Key.wasPressedThisFrame==true;
        bool m=kb?.mKey.wasPressedThisFrame==true, g=kb?.gKey.wasPressedThisFrame==true;
        bool esc=kb?.escapeKey.wasPressedThisFrame==true, reload=kb?.lKey.wasPressedThisFrame==true || kb?.rKey.wasPressedThisFrame==true;
        bool held=Mouse.current?.leftButton.isPressed==true || Mouse.current?.rightButton.isPressed==true;
#else
        bool f2=Input.GetKeyDown(KeyCode.F2);
        bool f7=Input.GetKeyDown(KeyCode.F7);
        bool f3=Input.GetKeyDown(KeyCode.F3),f4=Input.GetKeyDown(KeyCode.F4),f8=Input.GetKeyDown(KeyCode.F8);
        bool m=Input.GetKeyDown(KeyCode.M),g=Input.GetKeyDown(KeyCode.G);
        bool esc=Input.GetKeyDown(KeyCode.Escape),reload=Input.GetKeyDown(KeyCode.L) || Input.GetKeyDown(KeyCode.R);
        bool held=Input.GetMouseButton(0) || Input.GetMouseButton(1);
#endif
        releaseMouse&=held;
        var next=requestedPage;
        requestedPage=null;
        if(debrisRange?.ReturnRequested==true)next=MenuPage.Workshop;
        else if(menu==MenuPage.Workshop && debrisRange==null &&
            (fieldWorkshop?.RangeRequested==true || shooter?.RangeRequested==true))next=MenuPage.Debris;
        // Ссылки из песочницы и настроек ЛЭП открывают ту же вкладку с выбранным материалом.
        if(ui.RulesOpen && menu!=MenuPage.Materials)next=MenuPage.Materials;
        if(menu==MenuPage.Materials && !ui.RulesOpen && ui.EditorError==null)next=MenuPage.Game;
        if(fieldWorkshop?.Confirming==true)
        {
            if(esc || g && GUIUtility.keyboardControl==0)fieldWorkshop.RequestClose();
            next=null;
        }
        else
        {
            bool typing=GUIUtility.keyboardControl!=0 || ui.Typing;
            MenuPage? key=f7?MenuPage.Mutations:f2?MenuPage.Debris:f3?MenuPage.Materials:f4?MenuPage.Settings:f8?MenuPage.Residents:!typing && m?MenuPage.Map:
                !typing && g?MenuPage.Workshop:null;
            if(key.HasValue)next=key;
            if(Inspecting && (inspector.mapTarget!=null || inspector.mapPoint.HasValue))next=MenuPage.Map;
            if(esc && (debrisRange?.Back()??fieldWorkshop?.Back())==true)esc=false;
            // Esc в редакторе сначала закрывает список или отменяет ввод в поле.
            if(esc && menu!=MenuPage.Game && !ui.RulesOpen || key==VisibleMenu || map?.CloseRequested==true)
                next=debrisRange!=null && menu==MenuPage.Workshop?MenuPage.Workshop:
                    (map!=null || mutationRange!=null) && returnToInspector?MenuPage.Residents:MenuPage.Game;
            if(reload && !typing)debrisRange?.Reload();
        }
        var previous=menu;
        if(next.HasValue)SwitchMenu(next.Value);
        if(fieldWorkshop!=null)
        {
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
        debrisRange?.Tick(Time.unscaledDeltaTime);
        mutationRange?.Tick(Time.unscaledDeltaTime);
        // Карта, полигон и полевая мастерская изолированы. Остальным вкладкам
        // нужна отрисовка игрового мира даже при нулевом шаге.
        return map!=null || fieldWorkshop!=null || debrisRange!=null || mutationRange!=null;
    }

    void DrawTabs()
    {
        bool back=(map!=null || mutationRange!=null) && returnToInspector || debrisRange!=null && menu==MenuPage.Workshop;
        var next=GameTabs.Draw(VisibleMenu,Population!=null,CanEditGun,fieldWorkshop?.Confirming!=true,back);
        if(next.HasValue)
        {
            if(next==MenuPage.Game && PauseTabs)
            {
                if(Population?.Ended!=true)paused=false;
                releaseMouse=true;
            }
            else requestedPage=next==MenuPage.Game && back?
                (debrisRange!=null?MenuPage.Workshop:MenuPage.Residents):next;
        }
    }

    void DrawMenu()
    {
        using var theme=new XenoMenu.Scope(GUI.skin);
        var area=GameTabs.Body;
        switch(VisibleMenu)
        {
            case MenuPage.Settings: graphicsPanel.Draw(this,ui,buildings?.village!=null?powerLines:null,area);break;
            case MenuPage.Materials:
                if(ui.EditorError!=null)XenoMenu.Banner(area,ui.EditorError,Red);
                break;
            case MenuPage.Debris: debrisRange.Draw(area);break;
            case MenuPage.Mutations: mutationRange.Draw(area);break;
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
