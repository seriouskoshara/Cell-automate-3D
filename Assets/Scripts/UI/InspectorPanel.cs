using System.Linq;
using UnityEngine;
using static GunPaint;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        const float Width=480, Pad=14, Inner=Width-2*Pad, Column=Inner-20;
        enum Page { Overview, Stats, Attack, Behaviour, Relations, Evolution, Surface, Events, Population, Yard, Markers, Tree }
        static readonly (Page id,string title)[] pages={
            (Page.Overview,"Карточка"),(Page.Tree,"Сеть"),(Page.Population,"Список"),(Page.Yard,"Дворы"),(Page.Markers,"Метки")
        };
        bool ShowingCard=>tab<Page.Population;
        static readonly string[] tabs={"Сводка","Параметры","Атака","Поведение","Связи","Эволюция","Покрытия","События"};
        static readonly Color stage=Color.Lerp(Ink,Ice,.12f);
        const TextAnchor Center=TextAnchor.MiddleCenter, Right=TextAnchor.MiddleRight;

        static Rect Panel
        {
            get
            {
                var body=GameTabs.Body;
                var rect=PanelRect(body.width,body.height);
                rect.y+=body.y;
                return rect;
            }
        }

        static Rect PanelRect(float width,float height)
        {
            float scale=Mathf.Min(Mathf.Clamp(height/1000f,1,1.6f),Mathf.Min(width/840f,height/580f));
            return new Rect(10*scale,10*scale,Width*scale,height-20*scale);
        }

        GUIStyle measure;
        readonly GUIContent content=new();
        float cursor,contentHeight;
        Page? previousTab;
        Creature previousFocus;

        static bool Key(Rect r,string text,bool active=false,int size=14)=>MenuControls.Key(r,text,active,size);

        static Rect Cell(Rect row,int i,int count)
        {
            float step=(row.width+4)/count;
            return new Rect(row.x+i*step,row.y,step-4,row.height);
        }

        Rect Take(float height)
        {
            var r=new Rect(0,cursor,Column,height);
            cursor+=height+4;
            return r;
        }

        float Lines(string text,float width)
        {
            measure??=new GUIStyle(GUIStyle.none){fontSize=15,wordWrap=true};
            content.text=text;
            return Mathf.Ceil(measure.CalcHeight(content,width));
        }

        void Heading(string text)
        {
            var r=Take(31);
            XenoMenu.Section(r,text,Gold);
        }

        void Row(string text)
        {
            var r=Take(Lines(text,Column-8)+7);
            Label(4,r.y,Column-8,r.height,text,Soft);
        }

        bool Detail(string text,string value,bool? expanded=null)
        {
            float pad=expanded.HasValue?29:9;
            var r=Take(Mathf.Max(29,8+Mathf.Max(Lines(text,218-pad),Lines(value,Column-234))));
            bool clicked=expanded.HasValue && GUI.Button(r,GUIContent.none,GUIStyle.none);
            bool over=expanded.HasValue && r.Contains(Event.current.mousePosition);
            Box(0,r.y,Column,r.height,over?Edge:expanded==true?Tile:GunPaint.Panel);
            if(expanded==true)Box(0,r.y,2,r.height,Gold);
            if(expanded.HasValue)Label(9,r.y,20,r.height,expanded.Value?"−":"+",Gold,16,true);
            Label(pad,r.y,218-pad,r.height,text,Soft);
            Label(224,r.y,Column-234,r.height,value,expanded==true?Gold:Text,15,false,Right);
            return clicked;
        }

        bool Button(string text,float indent=0)
        {
            indent=Mathf.Min(140,indent);
            var r=Take(Mathf.Max(32,Lines(text,Column-indent-39)+12));
            r.xMin+=indent;
            bool clicked=GUI.Button(r,GUIContent.none,GUIStyle.none);
            MenuControls.Face(r,false,r.Contains(Event.current.mousePosition));
            Label(r.x+10,r.y,r.width-39,r.height,text,Text);
            Label(r.xMax-24,r.y,20,r.height,"›",Gold,20,false,Center);
            return clicked;
        }

        bool Toggle(bool value,string text)
        {
            var r=Take(Mathf.Max(34,Lines(text,Column-60)+12));
            return MenuControls.Toggle(r,value,text);
        }

        string Search(string text)=>GUI.TextField(Take(34),text);

        int Grid(int index,string[] values,int columns)
        {
            Rect row=default;
            for(int i=0;i<values.Length;i++)
            {
                if(i%columns==0)row=Take(31);
                if(Key(Cell(row,i%columns,columns),values[i],i==index,13))index=i;
            }
            return index;
        }

        void Markers()
        {
            Heading("Подсказки в мире");
            Row("Метки рисуются вокруг выбранного существа. Маршруты показывают путь всех активных существ.");
            vision=Toggle(vision,"Радиус обзора");
            hearing=Toggle(hearing,"Источник шума");
            memory=Toggle(memory,"Последнее положение цели");
            paths=Toggle(paths,"Маршруты");
            reach=Toggle(reach,"Зона удара");
            speed=Toggle(speed,"Направление движения");
            links=Toggle(links,"Связи с другими существами");
            meeting=Toggle(meeting,"Место встречи");
        }

        void EmptyPage()
        {
            if(pop.hero!=null && pop.residents.TryGetValue(0,out var player))
            {
                var header=Take(166);
                var portrait=new Rect(7,header.y+7,130,152);
                XenoMenu.Card(header,stage,Edge);
                XenoMenu.Grid(portrait,XenoMenu.Alpha(playerColor,.24f));
                TargetBrackets(portrait,playerColor);
                if(Event.current.type==EventType.Repaint)
                {
                    preview.Select(null,pop.hero);
                    var frame=preview.Render(pop,260,304);
                    if(frame)GUI.DrawTexture(portrait,frame);
                }
                float y=header.y;
                var life=pop.hero.life;
                XenoMenu.Banner(new Rect(154,y+11,102,24),"ИГРОК",playerColor);
                XenoMenu.Script(new Rect(270,y+11,146,24),XenoMenu.Words.health,playerColor);
                Label(154,y+42,265,30,player.fullName,Text,20,true);
                Label(154,y+73,265,23,$"{Years(player.age)}    ·    Дом №{player.lot}",Soft);
                Label(154,y+101,265,26,$"Здоровье    {life.HP:0.#} / {life.Max:0.#}",Text,16,true);
                XenoMenu.Meter(new Rect(154,y+135,255,8),life.HP/life.Max,life.HP<life.Max*.25f?Red:playerColor);
            }
            var actions=Take(39);
            if(Key(Cell(actions,0,2),"Сеть жителей"))OpenTree();
            if(Key(Cell(actions,1,2),"Поиск по деревне"))tab=Page.Population;
            Row("Наведите курсор на жителя или животное. Щелчок закрепит карточку.");
            if(pop.hero==null || pop.active.Count==0)return;
            Heading("Рядом с героем");
            float Distance(Creature c)=>Vector3.Distance(pop.hero.pos,c.position);
            foreach(var a in pop.active.OrderBy(Distance).Take(12))
                if(Button($"{Title(a)}    ·    {Distance(a):0.#} м    ·    {Place(a)}"))Select(a);
        }

        void Portrait(Creature c,Rect rect)
        {
            XenoMenu.Card(rect,stage,Edge);
            XenoMenu.Grid(rect,XenoMenu.Alpha(Ice,.2f));
            preview.Handle(rect);
            if(Event.current.type==EventType.Repaint)
            {
                float density=Mathf.Min(2,1280/Mathf.Max(rect.width,rect.height));
                var model=preview.Render(pop,Mathf.RoundToInt(rect.width*density),Mathf.RoundToInt(rect.height*density));
                if(model)GUI.DrawTexture(rect,model);
                else Label(rect.x,rect.y,rect.width,rect.height,"Нет модели",Soft,14,false,Center);
                Label(rect.x+8,rect.y+3,72,22,c.body?.Actor?"3D":"Снимок",Soft,12,true);
            }
            var bar=new Rect(rect.x,rect.yMax+4,rect.width,29);
            if(Key(Cell(bar,0,2),preview.large?"Свернуть":"Увеличить",false,13))preview.large=!preview.large;
            if(Key(Cell(bar,1,2),"Сброс",false,13))preview.Reset();
        }

        float Profile(Creature c,float height)
        {
            preview.Select(c);
            Label(Pad,96,274,40,c.name??species[(int)c.kind],Text,21,true);
            Label(289,96,66,40,"#"+c.id,Soft,14,false,Right);
            if(pinned!=null)
            {
                if(Key(new Rect(366,101,100,30),"Снять выбор",false,13))Select(null);
            }
            else Label(366,96,100,40,"ЛКМ · выбор",Gold,13,false,Center);
            if(preview.large)
            {
                Portrait(c,new Rect(Pad,141,Inner,height-225));
                Label(Pad,height-44,Inner,32,"ЛКМ · поворот     ПКМ · сдвиг     Колесо · масштаб",Soft,14,false,Center);
                return height;
            }

            float h=Mathf.Clamp(height*.27f,160,262);
            Portrait(c,new Rect(Pad,141,201,h));
            const float x=230,w=Width-Pad-x;
            bool live=c.body!=null && c.Alive;
            Label(x,141,w,23,State(c),live?Mint:c.life.Dead?Red:Soft,15,true);
            string role=c.resident is Resident r?$"{pop.village.data.Get(r.role).label}  ·  {Years(r.age)}":$"Поколение {c.generation}";
            Label(x,165,w,30,role,Text,15);
            if(c.life.UsesTissue)
            {
                Label(x,196,w,22,c.BodyStatus,c.life.Dead?Red:c.Wounded?Gold:Mint,14,true);
                if(c.life.tissue is TissueBody t && !c.life.Dead)
                {
                    string organs=c.Person?$"Мозг {t.ActiveCores(1)}  Сердца {t.ActiveCores(2)}  Лёгкие {t.ActiveCores(4)}":
                        $"Голова {t.ActiveCores(1)}   Корпус {t.ActiveCores(2)}";
                    Label(x,219,w,22,organs,Soft,13);
                }
            }
            else
            {
                float fraction=Mathf.Clamp01(c.life.HP/c.life.Max);
                var health=fraction<.25f?Red:fraction<.55f?Gold:Mint;
                Label(x,200,90,23,"Здоровье",Soft,14);
                Label(x+90,200,w-90,23,$"{c.life.HP:0.#} / {c.life.Max:0.#}",Text,15,true,Right);
                XenoMenu.Meter(new Rect(x,228,w,7),fraction,health);
            }
            Label(x,245,w,24,live?intents[(int)c.intent]:"Последние данные",Text,16,true);
            Label(x,270,w,24,Place(c),Soft);
            if(h>=185)Label(x,294,w,26,Equipment(c),Soft);
            if(live && pop.hero!=null && h>=240)
                Label(x,319,w,24,$"До героя  ·  {Vector3.Distance(pop.hero.pos,c.position):0.#} м",Soft);
            if(h>=216)Label(x,141+h-28,w,24,"ЛКМ · поворот   Колесо · масштаб",Soft,13);
            var bar=new Rect(x,145+h,w,29);
            if(Key(c.lot>=0?Cell(bar,0,2):bar,"На карте"))mapTarget=c;
            if(c.lot>=0 && Key(Cell(bar,1,2),$"Дом №{c.lot}"))VisitYard(c.lot,false);
            var line=new Rect(Pad,186+h,Inner,30);
            for(int i=0;i<tabs.Length;i++)
            {
                if(i==4)line.y+=34;
                var cell=Cell(line,i%4,4);
                if(Key(cell,tabs[i],tab==(Page)i))tab=(Page)i;
            }
            return line.yMax+8;
        }

        void DrawPanel(Rect panel)
        {
            var matrix=GUI.matrix;
            var color=GUI.color;
            float scale=panel.width/Width, height=panel.height/scale;
            GUI.matrix=Matrix4x4.TRS(panel.position,Quaternion.identity,new Vector3(scale,scale,1));
            GUI.color=Color.white;
            try
            {
                XenoMenu.Frame(new Rect(0,0,Width,height),Ice,52);
                XenoMenu.Title(Pad+4,3,145,"Профайлер",XenoMenu.Words.residents,Ice,19);
                Label(166,0,174,52,$"Вблизи  ·  {pop.active.Count}",Soft,15);
                if(Key(new Rect(346,10,120,32),freeze?"Продолжить":"Пауза",freeze))freeze=!freeze;
                var nav=new Rect(Pad,60,Inner,32);
                for(int i=0;i<pages.Length;i++)
                {
                    var (id,title)=pages[i];
                    bool active=id==Page.Overview?ShowingCard:tab==id;
                    if(!Key(Cell(nav,i,pages.Length),title,active,13) || active)continue;
                    if(id==Page.Tree){OpenTree();return;}
                    tab=id;
                }
                var focus=Focus;
                bool card=ShowingCard;
                if(!card)preview.large=false;
                float top=card && focus!=null?Profile(focus,height):100;
                if(top>=height)return;
                if(previousTab!=tab || previousFocus!=(card?focus:null))
                {
                    previousTab=tab;
                    previousFocus=card?focus:null;
                    GUIUtility.keyboardControl=0;
                    scroll=default;
                    contentHeight=0;
                }
                var area=new Rect(Pad,top,Inner,height-top-10);
                var view=new Rect(0,0,Column,Mathf.Max(area.height,contentHeight));
                scroll=GUI.BeginScrollView(area,scroll,view,false,false,GUIStyle.none,GUI.skin.verticalScrollbar);
                cursor=0;
                try
                {
                    if(tab==Page.Yard)YardPage();
                    else if(tab==Page.Population)PopulationPage();
                    else if(tab==Page.Markers)Markers();
                    else if(focus==null)EmptyPage();
                    else Card(focus);
                    contentHeight=cursor;
                }
                finally { GUI.EndScrollView(); }
            }
            finally { GUI.matrix=matrix; GUI.color=color; }
        }
    }
}
