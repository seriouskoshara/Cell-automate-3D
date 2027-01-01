using System.Collections.Generic;
using UnityEngine;
using static XenoKit;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using Node=GunGraph.Node;

// Покупки принадлежат забегу. Черновики всех затронутых стволов применяются за один шаг.
internal sealed partial class GraphPanel
{
    internal readonly NodeWeapon weapon;
    readonly MaterialLibrary library;
    XenoKit ui;
    XenoWeapons map;
    readonly Stack<(int index,Dictionary<int,GunGraph> graphs,NodeWeapon.Barrel[] barrels,string previousName)> history=new();
    Dictionary<int,GunGraph> edits=new();
    readonly Dictionary<int,BarrelProgram> compiled=new();
    GunGraph draft;
    Node selected;
    K? stack;
    BarrelProgram preview;
    GunValues previewValues;
    int barrel;
    bool market;
    internal bool dirty=>history.Count>0;
    internal bool range;
    internal string error;
    Vector2 pan;
    float zoom=1,height=900;
    string notice;
    bool warning;
    float until;
    internal const float Top=108;
    const float Width=1728,Side=1360;
    float Floor=>height-44;
    Rect Board=>new(244,Top,Side-244,Floor-Top-56);
    Rect Deck=>new(0,Top,244,Floor-Top);
    static readonly Rect BuilderTab=new(128,0,168,56);
    static readonly Rect MarketTab=new(300,0,168,56);

    internal GraphPanel(NodeWeapon weapon,MaterialLibrary library=null,int index=0)
    {
        this.weapon=weapon;
        this.library=library;
        if(Sandbox)initialBarrels=weapon.barrels.ToArray();
        Select(index);
    }
    internal void Dispose()=>ui?.Dispose();

    internal bool Back()
    {
        if(ChoosingRoute){routeTarget=null;return true;}
        if(shelfOpen){CloseShelf();return true;}
        if(reviewImport){reviewImport=false;return true;}
        if(adjusting!=0){Undo();return true;}
        if(!Carrying && socket==null && !panning)return false;
        CancelDrag();
        socket=null;
        return true;
    }

    GunGraph Graph(int index)=>edits.TryGetValue(index,out var g)?g:weapon.barrels[index].graph;
    void Select(int index)
    {
        barrel=index;
        Reset(edits.TryGetValue(index,out var g)?g:Graph(index).Copy());
        selected=draft.Find(2);
    }
    void Check()
    {
        compiled.Clear();
        error=weapon.Check(barrel,draft,out preview,edits);
        previewValues=preview==null?null:new GunValues(new GunFrame{plan=preview});
        if(error!=null)return;
        if(Sandbox)
        {
            // После повторного открытия могут остаться ошибки в других
            // незавершённых стволах, даже когда история правок ещё пуста.
            for(int i=0;i<weapon.barrels.Count;i++)
                if(i!=barrel && !edits.ContainsKey(i) && weapon.barrels[i].program==null)
                {error=$"Ствол {i+1} · завершите сборку";return;}
        }
        foreach(var pair in edits)
        {
            var p=preview;
            if(pair.Key!=barrel)
            {
                var reason=weapon.Check(pair.Key,pair.Value,out p,edits);
                if(reason!=null){error=$"Ствол {pair.Key+1}   ·   {reason}";return;}
            }
            compiled.Add(pair.Key,p);
        }
    }
    // Снятие и установка при переносе между стволами проверяются и применяются вместе.
    void Write(NodeWeapon gun)
    {
        foreach(var pair in compiled)gun.Install(pair.Key,edits[pair.Key],pair.Value);
    }
    internal bool Commit()
    {
        Check();
        if(error!=null)return false;
        Write(weapon);
        var msg=edits.Count>1?"Сохранено программ   "+edits.Count:"Программа ствола "+(barrel+1)+" сохранена";
        Discard();Notify(msg);return true;
    }
    internal NodeWeapon Snapshot()
    {
        Check();
        if(error!=null)return null;
        var copy=weapon.Preview(0,null);
        Write(copy);
        return copy;
    }
    void Discard()
    {
        history.Clear();edits.Clear();until=0;
        if(Sandbox){RestoreBarrels(initialBarrels);buildName="";}
        Select(Mathf.Min(barrel,weapon.barrels.Count-1));
    }
    void Before(bool structure=false,string previousName=null)
    {
        var old=new Dictionary<int,GunGraph>();
        foreach(var pair in edits)old.Add(pair.Key,pair.Value.Copy());
        history.Push((barrel,old,structure?weapon.barrels.ToArray():null,previousName));until=0;
        if(!structure)edits[barrel]=draft;
    }
    void Reset(GunGraph g)
    {
        draft=g;selected=null;stack=null;socket=null;adjusting=0;
        if(!g.arranged)Arrange();
        FitBoard();
        Check();
    }
    void Undo()
    {
        if(history.Count==0)return;
        until=0;
        var oldPan=pan;float oldZoom=zoom;
        var step=history.Pop();
        bool same=step.barrels==null && step.index==barrel;
        if(step.barrels!=null)RestoreBarrels(step.barrels);
        if(step.previousName!=null)buildName=step.previousName;
        edits=step.graphs;
        Select(step.index);
        if(same){pan=oldPan;zoom=oldZoom;}
    }

    int BarrelStart=>Mathf.Clamp(barrel-2,0,Mathf.Max(0,weapon.barrels.Count-5));
    Rect BarrelRect(int i)=>new((weapon.barrels.Count>5?57:16)+(i-BarrelStart)*119,65,112,34);
    int BarrelAt(Vector2 p)
    {
        for(int i=BarrelStart;i<Mathf.Min(BarrelStart+5,weapon.barrels.Count);i++)
            if(BarrelRect(i).Contains(p))return i;
        return -1;
    }
    void Notify(string msg,bool failed=false)
    {
        notice=msg;warning=failed;until=Time.realtimeSinceStartup+2.6f;
    }

    bool Button(Rect r,string text,bool enabled=true,bool active=false,bool main=false)
    {
        bool over=enabled && Over(r);
        bool inInspector=ui.InPanel || r.y>=Top && r.y<Floor && r.x>=Side;
        var bg=main && enabled?over?Bone:Signal:active?Tint(Signal,.15f):over?Line:inInspector?Ink:Surface;
        Box(r.x,r.y,r.width,r.height,bg);
        if(active)Box(r.x,r.yMax-2,r.width,2,Signal);
        ui.Text(new Rect(r.x+7,r.y,r.width-14,r.height),text,!enabled?Muted:main?Ink:active?Signal:Bone,
            r.height>42?20:17,Face.Bold,0,r.width<48?1:.94f);
        return enabled && Hit(r);
    }

    internal void ClearSearch()=>query="";
    internal void FindSources(P type)=>map.Search(query=GunGraph.PortName(type));
    void Switch(bool shop,bool materials=false)
    {
        market=shop;socket=null;until=0;
        GUI.FocusControl(null);
        if(!shop)return;
        query="";
        map.Sync();
        if(materials)map.ShowMaterials(height);
        else map.Overview();
    }
    void Header()
    {
        Box(0,0,Width,Top,Ink);
        ui.Text(new Rect(22,0,92,55),"XENO",Signal,32,Face.Number);
        if(Button(BuilderTab,"Сборщик",true,!market))Switch(false);
        if(Button(MarketTab,Sandbox?"Каталог":"Прокачка",true,market && !map.OnMaterials))Switch(true);
        if(Button(new Rect(472,0,162,56),"Материалы",true,market && map.OnMaterials))Switch(true,materials:true);
        if(market)
        {
            if(Search(new Rect(666,10,294,36),ref query,"Карта, категория или тип выхода"))map.Search(query);
            if(query.Length>0)
            {
                ui.Code(new Rect(970,0,86,56),map.Results,Life,17,0);
                if(Button(new Rect(1063,10,110,36),"Далее"))map.Search(query,true);
            }
        }
        else
        {
            if(Button(new Rect(669,10,188,36),"Упорядочить")){Before();Arrange();FitBoard();}
            if(Button(new Rect(865,10,178,36),"Отменить шаг",dirty))Undo();
            if(Button(new Rect(1051,10,188,36),"Сбросить правки",dirty))Discard();
        }
        Modes();
        if(Button(new Rect(1524,10,182,36),"Полигон",error==null))range=true;

        Box(0,56,Width,1,Line);
        if(weapon.barrels.Count>5 && Button(new Rect(14,65,36,34),"‹",barrel>0))Select(barrel-1);
        for(int i=BarrelStart;i<Mathf.Min(BarrelStart+5,weapon.barrels.Count);i++)
        {
            var b=weapon.barrels[i];
            string state=Sandbox || b.Ready?"Ствол "+(i+1):$"{i+1}   {b.remaining:0.0} с";
            if(edits.ContainsKey(i))state+=" *";
            if(Button(BarrelRect(i),state,true,i==barrel,Carrying && Over(BarrelRect(i))) && i!=barrel)Select(i);
        }
        if(weapon.barrels.Count>5 && Button(new Rect(652,65,36,34),"›",barrel+1<weapon.barrels.Count))Select(barrel+1);
        int weight=draft.Weight,max=weapon.barrels[barrel].capacity;
        Box(0,Top-1,Width,1,Line);
        if(Sandbox){SandboxHeader(weight);return;}
        var tone=weight>max?Alarm:Life;
        ui.Code(new Rect(702,64,117,36),$"ОЧКИ  {weapon.Points}",Life,18);
        ui.Code(new Rect(834,64,128,36),$"ВЕС  {weight} / {max}",tone,17);
        Meter(new Rect(966,77,72,10),(float)weight/max,tone,Mathf.Min(12,max));
        UpgradeButton(1,"Лимит +1   ·   1 очко");
        UpgradeButton(2,"Новый ствол   ·   1 очко");
        ui.Code(new Rect(1506,64,199,36),weapon.Next<0?$"ПЕРЕЗАРЯДКА  {weapon.Remaining:0.0} с":"СЛЕДУЮЩИЙ   "+(weapon.Next+1),Muted,16,1);
    }

    void Footer()
    {
        Box(0,Floor,Width,height-Floor,Ink);
        Box(0,Floor,Width,1,Line);
        if(Button(new Rect(16,Floor+5,38,34),"−"))Scale(.8f);
        if(Button(new Rect(59,Floor+5,89,34),(market?map.Percent:Mathf.RoundToInt(100*zoom))+" %"))Scale(0);
        if(Button(new Rect(153,Floor+5,38,34),"+"))Scale(1.25f);
        bool show=Time.realtimeSinceStartup<until;
        if(Carrying && moving)
        {
            string hint=upgrade!=0?"Перетащите на нужный ствол":
                market && Sandbox?"Сюда — добавить на поле. Для точной установки тяните на вкладку «Сборщик» или на ствол.":
                market?"Сюда — купить в стопку за 1 очко. Для установки тяните на вкладку «Сборщик» или на ствол.":
                Sandbox?"На карту — соединить. На поле — поставить. В каталог — убрать. Esc — отменить.":
                "На карту — соединить. На поле — поставить. В стопку — вернуть. Esc — отменить.";
            if(market && upgrade==0)Box(0,Floor,Width,44,Over(new Rect(0,Floor,Width,44))?Line:Surface);
            ui.Text(new Rect(208,Floor,1300,44),hint,Life,18,Face.Bold,0);
        }
        else if(show)ui.Text(new Rect(217,Floor,1118,44),notice,warning?Alarm:Life,18,Face.Bold);
        else if(market && Sandbox && error!=null)
            ui.Text(new Rect(217,Floor,1485,44),"Проверьте сборку   ·   "+error,Alarm,18,Face.Bold);
        else if(market)
        {
            ui.Text(new Rect(218,Floor,888,44),"1–9 или Shift + 1–8 — категория     ·     0 — обзор     ·     Колесо — масштаб",Muted,17);
            if(Sandbox)
            {
                ui.Code(new Rect(1120,Floor,578,44),"ПЕСОЧНИЦА    ·    ВСЕ КАРТЫ ДОСТУПНЫ",Sensor,16,1);
                return;
            }
            CardMark(new Rect(1214,Floor,22,44),true);
            ui.Code(new Rect(1236,Floor,80,44),"КУПЛЕНО",Life,16,1);
            ui.Code(new Rect(1330,Floor,156,44),"ДОСТУПНО",Bone,16,1);
            CardMark(new Rect(1587,Floor,22,44),false);
            ui.Code(new Rect(1510,Floor,174,44),"ЗАКРЫТО",Muted,16,1);
        }
        else ui.Text(new Rect(217,Floor,1118,44),socket!=null?
            "Слева — подходящие карты. На поле — совместимые разъёмы. Esc — отменить.":
            Sandbox?"В забег сборка попадёт только после импорта. Черновик хранится до конца забега.":
            "Выходы сверху, входы снизу    ·    Тяните за разъём, чтобы соединить    ·    ПКМ — снять связь",Muted,17);
        if(Sandbox && !market && !Carrying)
        {
            if(weapon.barrels.Count>1)
            {
                if(Button(new Rect(Side,Floor+3,Width-Side,39),"Убрать ствол "+(barrel+1)))RemoveBarrel();
            }
            else ui.Code(new Rect(Side,Floor,Width-Side-21,44),"ПЕСОЧНИЦА   ·   БЕЗ ОЧКОВ",Sensor,17,1);
            return;
        }
        if(!market && !Carrying)
        {
            if(Button(new Rect(Side,Floor+3,Width-Side,39),dirty?edits.Count>1?"Применить всё":"Применить":"Нет изменений",
                dirty && error==null,main:true))Commit();
        }
        void Scale(float by)
        {
            if(market)map.ZoomBy(by);
            else if(by==0)FitBoard();
            else Zoom(zoom*by,Board.center);
        }
    }

    internal void Draw(Rect area)
    {
        if(area.width<=0 || area.height<=0)return;
        var old=GUI.matrix;
        var tint=GUI.color;
        ui??=new XenoKit();
        map??=new XenoWeapons(ui,library,this);
        float s=Mathf.Min(area.width/Width,area.height/900);
        height=Mathf.Clamp(area.height/s,900,1152);
        ui.pixels=s;
        GUI.color=Color.white;
        Box(area.x,area.y,area.width,area.height,Ink);
        GUI.matrix=old*Matrix4x4.TRS(area.center-new Vector2(Width,height)*(.5f*s),Quaternion.identity,new Vector3(s,s,1));
        try
        {
            // Отсекаем части масштабируемого дерева за границами окна.
            GUI.BeginGroup(new Rect(0,0,Width,height));
            try
            {
                Box(0,0,Width,height,Ink);
                if(ChoosingRoute){RouteMenu();return;}
                if(shelfOpen){DrawShelf();return;}
                if(reviewImport){ImportDialog();return;}
                HandleDrag();
                if(market)map.DrawLive(height);
                else
                {
                    Canvas();
                    Tray();
                    Inspector();
                    Summary();
                }
                Header();
                Footer();
                Ghost();
            }
            finally{GUI.EndGroup();}
        }
        finally{GUI.matrix=old;GUI.color=tint;}
    }
}
