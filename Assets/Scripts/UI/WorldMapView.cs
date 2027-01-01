using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Object=UnityEngine.Object;

// Экранные координаты идут вниз, мировая ось Z вверх.
internal sealed class MapViewport
{
    readonly Vector2 size;
    internal Vector2 center;
    internal float zoom=1;
    internal Rect panel;
    internal float Scale => zoom*Mathf.Min(panel.width/size.x,panel.height/size.y);

    internal MapViewport(int width,int depth)
    {
        size=new Vector2(width,depth);
        center=size*.5f;
    }

    internal Vector2 ScreenPoint(Vector2 p) => panel.center+Vector2.Scale(p-center,new Vector2(Scale,-Scale));
    internal Vector2 WorldPoint(Vector2 p) => center+Vector2.Scale(p-panel.center,new Vector2(1/Scale,-1/Scale));

    internal Rect ScreenRect(RectInt r)
    {
        Vector2 p=ScreenPoint(new Vector2(r.x,r.yMax));
        return new Rect(p.x,p.y,r.width*Scale,r.height*Scale);
    }

    internal void Focus(Vector2 p,float factor)
    {
        zoom=Mathf.Clamp(factor,1,Mathf.Max(4,Mathf.Max(size.x,size.y)/32));
        Vector2 pad=Vector2.Min(size*.5f,panel.size*(.5f/Scale));
        center=Vector2.Min(size-pad,Vector2.Max(pad,p));
    }

    internal void ZoomAt(Vector2 cursor,float factor)
    {
        var before=WorldPoint(cursor);
        Focus(center,zoom*factor);
        Focus(center+before-WorldPoint(cursor),zoom);
    }

    internal RectInt Visible()
    {
        Vector2 lo=WorldPoint(new Vector2(panel.x,panel.yMax));
        Vector2 hi=WorldPoint(new Vector2(panel.xMax,panel.y));
        int left=Mathf.Max(0,Mathf.FloorToInt(lo.x)), front=Mathf.Max(0,Mathf.FloorToInt(lo.y));
        return new RectInt(left,front,Mathf.Min((int)size.x,Mathf.CeilToInt(hi.x))-left,
            Mathf.Min((int)size.y,Mathf.CeilToInt(hi.y))-front);
    }
}

// Общий вид для Play и предпросмотра в редакторе. Одновременно строится один фрагмент.
public sealed class WorldMapView : IDisposable
{
    readonly WorldMapSource source;
    readonly MapViewport view;
    readonly RectInt full;
    Texture2D overview, detail;
    RectInt detailArea, pending;
    int resolution,pendingStep;
    Task<Color32[]> work;
    CancellationTokenSource cancellation;
    bool dragging, failed;
    double changed;

    public bool CloseRequested { get; private set; }
    public bool Busy => work!=null;
    internal bool Ready => overview;
    internal bool Detailed => resolution==1 && detail && Covers(detailArea,view.Visible());
    bool Surface => source.generator==null || Detailed;
    internal MapViewport View => view;
    internal Vector2? resident;
    internal string residentName;
    internal Func<Vector3Int,bool> selectYard;
    internal readonly System.Collections.Generic.List<(Vector3Int a,Vector3Int b,Color color)> traces=new();
    internal readonly System.Collections.Generic.List<(Vector3Int point,string title,Color tint)> labels=new();
    internal bool fitRoutes;
    internal void CenterSelection()
    {
        var lower=resident.Value;
        var upper=lower;
        if(fitRoutes)
            foreach(var edge in traces)
            {
                lower=Vector2.Min(lower,Vector2.Min(XZ(edge.a),XZ(edge.b)));
                upper=Vector2.Max(upper,Vector2.Max(XZ(edge.a),XZ(edge.b)));
            }
        float side=Mathf.Max(180,Mathf.Max(upper.x-lower.x,upper.y-lower.y)*1.25f);
        view.Focus((lower+upper)*.5f,source.width/side);
    }
    void DrawRoutes()
    {
        if(Event.current.type!=EventType.Repaint)return;
        foreach(var line in traces)
            MenuControls.Line(view.ScreenPoint(XZ(line.a)),view.ScreenPoint(XZ(line.b)),line.color,2,view.panel.size);
    }
    bool centered;
    internal WorldMapView(WorldMapSource source)
    {
        this.source=source;
        view=new MapViewport(source.width,source.depth);
        full=new RectInt(0,0,source.width,source.depth);
        if (source.Village!=null)
            foreach (var place in source.Village.Landmarks())
                labels.Add((place.point,place.title,new Color(.96f,.86f,.62f)));
        Start(full,source.generator==null ? 1 : 8);
    }

#if UNITY_EDITOR
    public static WorldMapView Preview(MaterialLibrary library,BlockModel[] models,int seed,
        bool impact,int occupied,float meters,float playerDiameterCells=5,PowerLineSettings powerLines=null,VillageCatalog settings=null,EstateSettings estates=null)
    {
        using var catalog=new HouseCatalog(library,models);
        var village=new VillagePlan(catalog,library,seed,impact,occupied,playerDiameterCells,powerLines,settings,estates);
        var generator=new ColumnGenerator(seed,VoxelWorld.MapHeight,new GenSettings(),library,village);
        return new WorldMapView(new WorldMapSource(seed,meters,library,generator));
    }
#endif

    void Start(RectInt area,int step)
    {
        pending=area;
        pendingStep=step;
        cancellation=new CancellationTokenSource();
        var token=cancellation.Token;
        work=Task.Run(()=>source.Raster(area,step,token),token);
    }

    static void Release(Texture2D t)
    {
        if (!t) return;
        if (Application.isPlaying) Object.Destroy(t);
        else Object.DestroyImmediate(t);
    }

    public void Dispose()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation=null;
        work=null;
        Release(overview);
        Release(detail);
        detail=overview=null;
    }

    static bool Covers(RectInt a,RectInt b) => a.x<=b.x && a.y<=b.y && a.xMax>=b.xMax && a.yMax>=b.yMax;

    internal void Refresh()
    {
        if (failed) return;
        var visible=view.Visible();
        int span=Math.Max(visible.width,visible.height);
        int step=span>4096 ? 8 : span>2048 ? 4 : span>576 ? 2 : 1;
        if (work!=null)
        {
            if (overview && (pendingStep!=step || !Covers(pending,visible))) cancellation.Cancel();
            if (!work.IsCompleted) return;
            try
            {
                var pixels=work.GetAwaiter().GetResult();
                if (!cancellation.IsCancellationRequested)
                {
                    var tex=new Texture2D(pending.width/pendingStep,pending.height/pendingStep,TextureFormat.RGBA32,false)
                    {
                        name="Карта мира", hideFlags=HideFlags.HideAndDontSave,
                        wrapMode=TextureWrapMode.Clamp,
                        filterMode=pendingStep==1 ? FilterMode.Point : FilterMode.Bilinear
                    };
                    tex.SetPixels32(pixels);
                    tex.Apply(false,true);
                    if (!overview) overview=tex;
                    else
                    {
                        Release(detail);
                        detail=tex;
                        detailArea=pending;
                        resolution=pendingStep;
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { failed=true; Debug.LogException(ex); }
            finally { work=null; cancellation.Dispose(); cancellation=null; }
        }
        if (!overview || source.generator==null || step==8 || dragging ||
            (resolution==step && Covers(detailArea,visible)) || Time.realtimeSinceStartupAsDouble-changed<.12) return;
        // Выравнивание по чанкам и запас по краям для небольших сдвигов.
        int x=Math.Max(0,(visible.x&~63)-64), z=Math.Max(0,(visible.y&~63)-64);
        int right=Math.Min(full.width,((visible.xMax+63)&~63)+64);
        int back=Math.Min(full.height,((visible.yMax+63)&~63)+64);
        Start(new RectInt(x,z,right-x,back-z),step);
    }

    static readonly Color Ink=GunPaint.Ink, Panel=GunPaint.Panel, Edge=GunPaint.Edge,
        Light=GunPaint.Text, Muted=GunPaint.Soft, Gold=GunPaint.Gold, Cyan=GunPaint.Mint;
    GUIStyle text,title;
    static void Fill(Rect r,Color color)
    {
        Color old=GUI.color;
        GUI.color=color;
        GUI.DrawTexture(r,Texture2D.whiteTexture);
        GUI.color=old;
    }
    static void Outline(Rect r,Color c)
    {
        Fill(new Rect(r.x,r.y,r.width,1),c); Fill(new Rect(r.x,r.yMax-1,r.width,1),c);
        Fill(new Rect(r.x,r.y,1,r.height),c); Fill(new Rect(r.xMax-1,r.y,1,r.height),c);
    }
    void Label(Rect r,string value,Color color,bool bold=false)
    {
        var style=bold ? title : text;
        style.normal.textColor=color;
        GUI.Label(r,value,style);
    }
    bool Button(Rect r,string name)
    {
        return MenuControls.Key(r,name,false,13);
    }
    static Vector2 XZ(Vector3Int p) => new Vector2(p.x+.5f,p.z+.5f);

    readonly System.Collections.Generic.List<(Vector2 point,Color color,string name,int offset)> markers=new();
    readonly System.Collections.Generic.List<Rect> captions=new();

    void Marker(Vector2 world,Color color,string name,int offset=0)
    {
        var p=view.ScreenPoint(world);
        if(view.panel.Contains(p))markers.Add((p,color,name,offset));
    }

    // У одного двора могут одновременно находиться герой, жильцы и несколько компаний.
    // Сначала размещаем все подписи, оставляя видимыми точки на карте.
    Rect Caption(Vector2 p,string name,int offset)
    {
        float width=Mathf.Min(view.panel.width,text.CalcSize(new GUIContent(name)).x+16);
        for(int i=0;i<markers.Count*2+3;i++)
        for(int side=0;side<2;side++)
        {
            float dy=(i%2==0?1:-1)*((i+1)/2)*26;
            var r=new Rect(side==0?p.x+11:p.x-width-11,p.y-11+offset+dy,width,22);
            r.x=Mathf.Clamp(r.x,0,view.panel.width-width);
            r.y=Mathf.Clamp(r.y,0,Mathf.Max(0,view.panel.height-22));
            bool free=true;
            foreach(var m in markers)
                if(r.Overlaps(new Rect(m.point.x-8,m.point.y-8,16,16))){free=false;break;}
            if(!free)continue;
            var padding=new Rect(r.x-3,r.y-3,r.width+6,r.height+6);
            foreach(var other in captions)if(padding.Overlaps(other)){free=false;break;}
            if(free)return r;
        }
        return default;
    }

    void DrawMarkers()
    {
        captions.Clear();
        foreach(var m in markers)
        {
            var r=Caption(m.point,m.name,m.offset);
            captions.Add(r);
            if(r.width>0 && Mathf.Abs(r.center.y-m.point.y)>15)
                MenuControls.Line(m.point,new Vector2(Mathf.Clamp(m.point.x,r.x,r.xMax),r.center.y),m.color,1,view.panel.size);
        }
        for(int i=0;i<markers.Count;i++)
        {
            var m=markers[i];
            Fill(new Rect(m.point.x-6,m.point.y-6,12,12),Ink);
            Fill(new Rect(m.point.x-4,m.point.y-4,8,8),m.color);
            var r=captions[i];
            if(r.width<=0)continue;
            XenoMenu.Card(r,Ink,XenoMenu.Alpha(m.color,.65f));
            r.xMin+=8;
            Label(r,m.name,m.color);
        }
    }

    void Navigate()
    {
        Event e=Event.current;
        if (e.type==EventType.ScrollWheel && view.panel.Contains(e.mousePosition))
        {
            view.ZoomAt(e.mousePosition,Mathf.Pow(1.18f,-Mathf.Clamp(e.delta.y,-4,4)));
            changed=Time.realtimeSinceStartupAsDouble;
            e.Use();
        }
        if (selectYard!=null && e.type==EventType.MouseDown && e.button==1 && view.panel.Contains(e.mousePosition))
        {
            var p=view.WorldPoint(e.mousePosition);
            CloseRequested=selectYard(new Vector3Int(Mathf.FloorToInt(p.x),VillagePlan.Ground,Mathf.FloorToInt(p.y)));
            e.Use();
        }
        if (e.type==EventType.MouseDown && e.button==0 && view.panel.Contains(e.mousePosition))
        {
            dragging=true;
            if (e.clickCount==2) view.ZoomAt(e.mousePosition,2);
            e.Use();
        }
        if (e.type==EventType.MouseDrag && dragging)
        {
            view.Focus(view.center+new Vector2(-e.delta.x,e.delta.y)/view.Scale,view.zoom);
            changed=Time.realtimeSinceStartupAsDouble;
            e.Use();
        }
        if (e.rawType==EventType.MouseUp || e.type==EventType.MouseLeaveWindow) dragging=false;
    }

    string Status(Vector2 world)
    {
        int x=Mathf.FloorToInt(world.x),z=Mathf.FloorToInt(world.y);
        var cell=new Vector2Int(x,z);
        if (!full.Contains(cell)) return "Колесо — масштаб     ЛКМ — перемещение";
        string info=$"X {x}    Z {z}";
        if (Surface)
            info+=source.loaded.Contains(cell) ? "    ·    Снимок сетки" : "    ·    Исходная поверхность";
        var h=source.Village?.Lot(x,z);
        if (h==null && source.home?.Contains(x,z)==true) h=source.home;
        if (h==null)
        {
            string landmark=Surface ? null : source.Village?.Landmark(x,z);
            return landmark==null ? info : info+"    ·    "+landmark;
        }
        string state=h.condition switch
        {
            HousePlan.Condition.InUse=>"Обжитой дом", HousePlan.Condition.Empty=>"Пустующий дом",
            HousePlan.Condition.Abandoned=>"Заброшенный дом",HousePlan.Condition.Ruin=>"Руины",_=>"Пустырь"
        };
        if (h.estate!=null && h.condition is HousePlan.Condition.Abandoned or HousePlan.Condition.Ruin)
            state+=$"    ·    Без жильцов {h.estate.years} г.    ·    {EstatePlan.Causes[(int)h.estate.cause]}";
        if (h.HasRoof && h.Contains(x,z))
        {
            state+=$"    ·    Внутри {h.layout.insideArea:F1} м²";
            var p=h.Local(new Vector3Int(x,0,z));
            if(h.estate!=null){
                state+="    ·    "+h.estate.Title;
                var r=h.estate.At(p.x+h.X,p.z+h.Z);
                if(r!=null)state+=$"    ·    {r.title} {r.Area:F1} м²";
            }
            else if (h.layout.At(p.x,p.z) is HousePlan.Room room)
            {
                string name=room switch
                {
                    HousePlan.Room.Bedroom=>"Спальня",HousePlan.Room.Kitchen=>"Кухня",
                    HousePlan.Room.Living=>"Гостиная",HousePlan.Room.Corridor=>"Коридор",
                    HousePlan.Room.Store=>h.household==HousePlan.Household.Workshop &&
                        h.condition==HousePlan.Condition.InUse ? "Мастерская" : "Кладовая",
                    _=>"Прихожая"
                };
                state+=$"    ·    {name} {h.layout.Area(room):F1} м²";
            }
        }
        return info+"    ·    "+state;
    }

    public void Draw(Rect bounds,bool inGame)
    {
        text??=new GUIStyle(GUIStyle.none) { font=GUI.skin.label.font,fontSize=13,alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip };
        title??=new GUIStyle(text) { fontSize=16,fontStyle=FontStyle.Bold };
        GUI.BeginGroup(bounds);
        float w=bounds.width,h=bounds.height;
        bool wide=w>=860 && h>=500;
        float left=wide ? 216 : 0;
        Fill(new Rect(0,0,w,h),Ink);
        XenoMenu.Frame(new Rect(0,1,w,53),GunPaint.Ice);
        if (w>=510) XenoMenu.Title(18,4,130,"Карта мира",XenoMenu.Words.map,GunPaint.Ice,17);
        if (w>=790) Label(new Rect(153,0,202,54),$"Семя {source.seed}",Muted);
        float right=w-12;
        bool Action(string caption,float width)
        {
            right-=width;
            var clicked=Button(new Rect(right,11,width,32),caption);
            right-=6;
            return clicked;
        }
        view.panel=new Rect(left+10,64,Mathf.Max(1,w-left-20),Mathf.Max(1,h-110));
        if(resident.HasValue && !centered)
        {
            CenterSelection();
            centered=true;
        }
        view.Focus(view.center,view.zoom);
        if (inGame && selectYard!=null && w>=980)
            Label(new Rect(342,0,270,54),"ПКМ по участку  ·  открыть двор",Muted);
        if (Action("+",34)) view.ZoomAt(view.panel.center,1.6f);
        if (Action("−",34)) view.ZoomAt(view.panel.center,1/1.6f);
        if (Action("Вся карта",88)) view.Focus(view.center,1);
        if (source.player.HasValue && w>320 && Action("Игрок",66))
            view.Focus(source.player.Value,Mathf.Max(2,source.width/240f));
        if (source.home!=null && w>560 && Action("Дом",60))
            view.Focus(XZ(source.home.center),Mathf.Max(2,source.width/180f));
        Navigate();
        if (Event.current.type==EventType.Repaint) Refresh();
        var cursor=Event.current.mousePosition;
        if (wide) Sidebar(h);
        Rect clip=view.panel;
        GUI.BeginGroup(clip);
        view.panel=new Rect(Vector2.zero,clip.size);
        XenoMenu.Grid(view.panel,XenoMenu.Alpha(GunPaint.Ice,.18f));
        if (overview)
        {
            GUI.DrawTexture(view.ScreenRect(full),overview);
            if (detail && view.zoom>1 && Covers(detailArea,view.Visible()))
                GUI.DrawTexture(view.ScreenRect(detailArea),detail);
            if (source.generator!=null && source.loaded.width>0) Outline(view.ScreenRect(source.loaded),Cyan);
            DrawRoutes();
            markers.Clear();
            bool together=source.home!=null && source.player.HasValue &&
                Vector2.Distance(XZ(source.home.center),source.player.Value)*view.Scale<16;
            if (source.home!=null && !together) Marker(XZ(source.home.center),Gold,"Дом",-14);
            if (source.player.HasValue) Marker(source.player.Value,Cyan,together ? "Вы · дом" : "Вы",together ? -20 : 10);
            if (resident.HasValue) Marker(resident.Value,new Color(1,.48f,.3f),residentName,-34);
            foreach(var tag in labels) Marker(XZ(tag.point),tag.tint,tag.title);
            if(Event.current.type==EventType.Repaint)DrawMarkers();
        }
        else Label(new Rect(view.panel.center.x-84,view.panel.center.y-16,270,32),failed ? "Ошибка построения" : "Строим карту…",Light,true);
        view.panel=clip;
        GUI.EndGroup();
        Outline(view.panel,Edge);
        for(int i=0;i<4;i++)
        {
            bool leftEdge=i%2==0,top=i<2;
            float x=leftEdge?clip.x:clip.xMax, y=top?clip.y:clip.yMax;
            Fill(new Rect(leftEdge?x:x-16,top?y:y-2,16,2),GunPaint.Ice);
            Fill(new Rect(leftEdge?x:x-2,top?y:y-16,2,16),GunPaint.Ice);
        }
        Label(new Rect(left+12,h-43,w-left-182,38),Status(view.WorldPoint(cursor)),Light);
        Label(new Rect(w-158,h-43,150,38),failed ? "Ошибка карты" : Busy ? "Обновление…" : $"Масштаб  ×{view.zoom:0.#}",Gold);
        GUI.EndGroup();
    }

    void Sidebar(float height)
    {
        XenoMenu.Card(new Rect(0,60,216,height-60),Panel,Edge);
        Label(new Rect(16,68,190,25),$"{source.width*source.meters:0.#} × {source.depth*source.meters:0.#} м",Light,true);
        Label(new Rect(16,94,185,24),"Север ↑    +Z",Muted);
        Fill(new Rect(16,122,184,1),Edge);
        float y=132;
        void Key(Color c,string name)
        {
            Fill(new Rect(17,y+6,13,11),c);
            Label(new Rect(39,y,174,23),name,Light);
            y+=24;
        }
        if (source.player.HasValue) Key(Cyan,source.generator!=null ? "Игрок и окно" : "Игрок");
        if (Surface)
        {
            Key(MapColors.Timber,"Дерево");
            Key(MapColors.Rock,"Камень");
            Key(MapColors.Soil,"Грунт");
            if (source.Village!=null) Key(MapColors.Asphalt,"Асфальт");
            Key(MapColors.Forest,"Листва");
            Key(MapColors.Meadow,"Трава");
        }
        else if (source.Village!=null)
        {
            Key(Gold,"Дом героя");
            Key(MapColors.Roof,"Обжитой дом");
            Key(MapColors.Empty,"Пустующий дом");
            Key(MapColors.Abandoned,"Заброшенный дом");
            Key(MapColors.Ruin,"Руины и постройки");
            Key(MapColors.Asphalt,"Асфальт");
            Key(MapColors.Road,"Просёлок");
            Key(MapColors.Trail,"Тропинка");
            if (source.Village.ImpactMode) Key(MapColors.Wall,"Стены");
            Key(MapColors.Forest,"Лес");
        }
        else
        {
            Key(MapColors.Highland,"Возвышенности");
            Key(MapColors.Lowland,"Низины");
            Key(MapColors.Sand,"Песок");
        }
        Key(MapColors.Water,"Вода");
        if (height>=y+194)
        {
            Label(new Rect(16, height-189,185,24),Surface ? "Поверхность" : "План мира",Light,true);
            Label(new Rect(16,height-162,185,22),source.generator==null ? "Снимок сетки" :
                source.loaded.width>0 ? "За окном — генерация" : "Исходная генерация",Muted);
        }
        if(height>=y+120)Label(new Rect(16,height-120,190,24),"Колесо   ·   масштаб",Muted);
        if(height>=y+120)Label(new Rect(16,height-97,190,24),"ЛКМ   ·   перемещение",Muted);
        float pixels=view.Scale/source.meters;
        float step=Mathf.Pow(10,Mathf.Floor(Mathf.Log10(160/pixels)));
        if (step*pixels*5<=160) step*=5;
        else if (step*pixels*2<=160) step*=2;
        Fill(new Rect(16,height-30,step*pixels,2),Light);
        Label(new Rect(16,height-58,180,24),$"{step:0.##} м",Light);
    }
}
