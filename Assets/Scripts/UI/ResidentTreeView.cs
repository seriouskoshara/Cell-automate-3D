using System;
using System.Linq;
using UnityEngine;
using static GunPaint;
using Graph=VillagePopulation.ResidentGraph;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Inspector
    {
        ResidentGraph tree;
        Vector2 treeCenter,treeSize,treeScroll,dragStart;
        float treeZoom,treeListHeight;
        bool whole,dragged,showKin=true,showSocial=true;
        Graph.Node pressedNode;
        string residentQuery="";
        static readonly Color marriage=new Color32(246,160,197,255), dispute=new Color32(255,123,98,255);

        internal void ShowTreeOnFirstVisit()
        {
            if(tree==null && tab==Page.Overview && Focus==null)OpenTree();
        }

        internal void OpenTree(Resident start=null)
        {
            tree??=new ResidentGraph(pop);
            var r=start??pinned?.resident;
            tree.focus=r!=null && tree.nodes.TryGetValue(r.id,out var node)?node:tree.player;
            tab=Page.Tree;
            hover=null;
            treeScroll=treeSize=default;
            residentQuery="";
            whole=false;
            GUIUtility.keyboardControl=0;
        }

        Creature RecordFor(Graph.Node n)
        {
            int id=n.person.id;
            if(id<=0)return null;
            if(pinned?.root==id)return pinned;
            return pop.all.Find(c=>c.id==id)??pop.archive.Find(c=>c.id==id);
        }

        void FocusResident(Graph.Node node,bool center)
        {
            tree.focus=node;
            residentQuery="";
            treeScroll=default;
            GUIUtility.keyboardControl=0;
            if(!whole)treeSize=default;
            else if(center)
            {
                treeCenter=node.at;
                treeZoom=Mathf.Max(treeZoom,.95f);
            }
        }

        void OpenProfile(Graph.Node node)
        {
            var c=RecordFor(node);
            if(c==null)return;
            Select(c);
            tab=Page.Overview;
        }

        bool Visible(Graph.Edge edge)=>showKin && edge.Family || showSocial && !string.IsNullOrEmpty(edge.social);

        Color RelationColor(Graph.Edge e)=>showKin && e.Family?
            (e.kind==Graph.Kind.Spouse?marriage:Gold):e.conflict?dispute:Mint;

        void FitTree(Vector2 size)
        {
            treeSize=size;
            tree.Layout(whole,size.x/size.y,Visible);
            treeCenter=tree.bounds.center-Vector2.up*24;
            float w=tree.bounds.width+Mathf.Abs(skew)*tree.bounds.height;
            treeZoom=Mathf.Min((size.x-40)/w,(size.y-56)/(tree.bounds.height+48),whole?1:1.18f);
        }

        void ZoomTree(Vector2 point,float factor)
        {
            float next=Mathf.Clamp(treeZoom*factor,.055f,1.8f);
            treeCenter+=FlatDelta(point-treeSize*.5f)*(1/treeZoom-1/next);
            treeZoom=next;
        }

        void DrawNode(Graph.Node n,Rect r,bool over)
        {
            bool main=n==tree.focus;
            var person=n.person;
            if(treeZoom<.44f)
            {
                if(!n.Player && !main)return;
                var at=Point(n);
                var marker=new Rect(at.x-13,at.y-12,26,26);
                TargetBrackets(marker,n.Player?playerColor:Gold);
                XenoMenu.Banner(new Rect(Mathf.Clamp(at.x-49,1,treeSize.x-100),Mathf.Clamp(at.y-41,1,treeSize.y-25),98,22),
                    n.Player?"ИГРОК":n.shortName,n.Player?playerColor:Gold,12);
                return;
            }
            var edge=main?null:n.edges.Find(e=>e.Touches(tree.focus));
            bool related=edge!=null && Visible(edge);
            Color tint=n.Player?playerColor:main?Gold:over?Text:related?RelationColor(edge):person.present?Mint:Soft;
            float z=treeZoom;
            XenoMenu.Card(r,Color.Lerp(Ink,tint,(main || over || n.Player) ? .18f : .065f),tint);
            if(main || n.Player || over)
                TargetBrackets(new Rect(r.x-4,r.y-4,r.width+8,r.height+8),tint);
            Box(r.x+5*z,r.y+10*z,3*z,r.height-20*z,tint);
            float x=r.x+15*z,w=r.width-24*z;
            int title=Mathf.Max(11,Mathf.RoundToInt(15*z));
            string relation=n.Player?"ИГРОК   /   ВЫ":main?"ВЫБРАН":
                Spatial?$"{tree.DistanceFromHome(n):0} м от дома игрока":
                related?(showKin?edge.Relation(tree.focus):edge.shortSocial):
                !person.present?"Вне деревни":$"Житель №{person.id}";
            if(relation.Length>23)relation=relation.Substring(0,21)+"…";
            if(z>=.72f)
            {
                Label(x,r.y+3*z,w,23*z,relation,tint,Mathf.RoundToInt(13*z),true);
                Label(x,r.y+24*z,w,24*z,person.fullName,Text,title,true);
                Label(x,r.y+47*z,w,21*z,$"{Years(person.age)}   ·   "+(n.Player?"Дом №0":n.address),Soft,Mathf.RoundToInt(13*z));
            }
            else
            {
                Label(x,r.y+2*z,w,34*z,n.Player?"ИГРОК":n.shortName,n.Player?playerColor:Text,title,true);
                Label(x,r.y+36*z,w,32*z,n.Player?n.shortName:related && relation.Length<15?relation:n.address,tint,10);
            }
        }

        void TreeCanvas(Rect area)
        {
            var e=Event.current;
            XenoMenu.Card(area,Ink,Edge);
            GUI.BeginGroup(area);
            try
            {
                var clip=new Rect(Vector2.zero,area.size);
                var mouse=e.mousePosition;
                Graph.Node under=null;
                if(clip.Contains(mouse))
                {
                    float best=float.MaxValue;
                    foreach(var n in tree.visible)
                    {
                        var r=NodeArea(n);
                        if(!r.Contains(mouse) || (r.center-mouse).sqrMagnitude>=best)continue;
                        under=n;
                        best=(r.center-mouse).sqrMagnitude;
                    }
                }
                int id=GUIUtility.GetControlID("ResidentTree".GetHashCode(),FocusType.Passive,clip);
                if(e.type==EventType.ScrollWheel && clip.Contains(mouse))
                {
                    ZoomTree(mouse,Mathf.Exp(-e.delta.y*.07f));
                    e.Use();
                }
                if(e.type==EventType.MouseDown && e.button<=1 && clip.Contains(mouse))
                {
                    GUIUtility.keyboardControl=0;
                    GUIUtility.hotControl=id;
                    pressedNode=e.button==0?under:null; dragStart=mouse; dragged=false;
                    e.Use();
                }
                if(GUIUtility.hotControl==id)
                {
                    if(e.type==EventType.MouseDrag)
                    {
                        dragged|=(mouse-dragStart).sqrMagnitude>16;
                        if(dragged && e.button==1)skew=Mathf.Clamp(skew+e.delta.x*.003f,-.42f,.42f);
                        else if(dragged)treeCenter-=FlatDelta(e.delta)/treeZoom;
                        e.Use();
                    }
                    if(e.rawType==EventType.MouseUp || e.type==EventType.Ignore)
                    {
                        GUIUtility.hotControl=0;
                        if(!dragged && under!=null && under==pressedNode && e.type==EventType.MouseUp)
                            FocusResident(under,false);
                        pressedNode=null;
                        if(e.type==EventType.MouseUp)e.Use();
                    }
                }
                if(e.type!=EventType.Repaint)return;
                DrawNetwork(under);
                foreach(var n in tree.visible)
                {
                    var r=NodeArea(n);
                    if(r.Overlaps(clip) && !n.Player)DrawNode(n,r,n==under);
                }
                if(whole || tree.visible.Contains(tree.player))
                {
                    var r=NodeArea(tree.player);
                    if(r.Overlaps(clip))DrawNode(tree.player,r,tree.player==under);
                }
                if(under!=null && treeZoom<.72f)
                {
                    float x=Mathf.Clamp(mouse.x+12,0,clip.width-258);
                    float y=Mathf.Clamp(mouse.y+17,0,clip.height-56);
                    XenoMenu.Card(new Rect(x,y,258,56),Tile,Ice);
                    Label(x+10,y,238,29,$"{under.person.fullName}   ·   #{under.person.id}",Text,15,true);
                    Label(x+10,y+25,238,26,$"{Years(under.person.age)}   ·   {under.address}",Soft,14);
                }
            }
            finally {GUI.EndGroup();}
        }

        void TreeList(Rect area)
        {
            var n=tree.focus;
            bool search=residentQuery.Trim().Length!=0;
            float width=area.width-19;
            var view=new Rect(0,0,width,Mathf.Max(area.height,treeListHeight));
            treeScroll=GUI.BeginScrollView(area,treeScroll,view,false,false,GUIStyle.none,GUI.skin.verticalScrollbar);
            float y=0;
            void Entry(Graph.Node node,string info,Color tint)
            {
                float h=Lines(info,width-22)+39;
                var r=new Rect(0,y,width,h);
                if(GUI.Button(r,GUIContent.none,GUIStyle.none))FocusResident(node,true);
                MenuControls.Face(r,false,r.Contains(Event.current.mousePosition));
                Box(0,y,3,h,tint);
                Label(12,y+4,width-35,25,node.person.fullName,node.Player?playerColor:Text,15,true);
                Label(width-26,y+4,20,25,"›",tint,18,true,Center);
                Label(12,y+30,width-22,h-35,info,Soft);
                y+=h+5;
            }
            try
            {
                if(search)
                {
                    string q=residentQuery.Trim().ToLowerInvariant().Replace('ё','е');
                    string house=q.StartsWith("дом")?q.Substring(3):q;
                    bool numbered=int.TryParse(house.TrimStart(' ','№','='),out int address);
                    foreach(var node in tree.nodes.Values)
                    {
                        var r=node.person;
                        if(q.StartsWith("#")?q=="#"+r.id:numbered?r.lot==address:
                            (r.fullName+" "+node.address).ToLowerInvariant().Replace('ё','е').Contains(q))
                            Entry(node,$"{Years(r.age)}   ·   {node.address}",r.present?Mint:Soft);
                    }
                }
                else if(tree.NearHome)
                {
                    foreach(var other in tree.nearby)
                        Entry(other,$"{other.address}   ·   {tree.DistanceFromHome(other):0} м",Ice);
                }
                else foreach(var edge in n.edges)
                {
                    if(!Visible(edge))continue;
                    var target=edge.Other(n);
                    var from=edge.a==n?edge.ab:edge.ba;
                    var to=edge.a==n?edge.ba:edge.ab;
                    string info=edge.Description(n);
                    if(from!=null || to!=null)
                        info+=$"\nДоверие  → {from?.trust.ToString()??"—"}    ← {to?.trust.ToString()??"—"}";
                    Entry(target,info,RelationColor(edge));
                }
                if(y==0)Label(0,0,width,56,search?"Совпадений нет":n.edges.Count>0?
                    "Нет связей с выбранными фильтрами":"Для этого жителя связи не записаны.",Soft);
                treeListHeight=y;
            }
            finally {GUI.EndScrollView();}
        }

        void TreeSidebar(Rect area)
        {
            XenoMenu.Card(area,GunPaint.Panel,Edge);
            float x=area.x+16,w=area.width-32,y=area.y+14;
            XenoMenu.Section(new Rect(x,y,w,26),"Поиск по деревне",Ice);
            var fieldRect=new Rect(x,y+33,w-38,33);
            string next=GUI.TextField(fieldRect,residentQuery);
            if(Key(new Rect(x+w-34,y+33,34,33),"×",false,19))next="";
            if(next!=residentQuery){residentQuery=next;treeScroll=default;}
            if(next.Length==0)Label(x+9,y+33,w-55,33,"Имя, дом или #номер",Soft,14);
            y+=83;
            if(string.IsNullOrWhiteSpace(residentQuery))
            {
                var n=tree.focus;
                var r=n.person;
                var c=RecordFor(n);
                string job=string.IsNullOrEmpty(r.role)?r.origin:pop.village.data.Get(r.role).label;
                float textWidth=w;
                if(c!=null || n.Player && pop.hero?.Actor)
                {
                    var portrait=new Rect(x+w-70,y,70,98);
                    if(c!=null && GUI.Button(portrait,GUIContent.none,GUIStyle.none))OpenProfile(n);
                    XenoMenu.Card(portrait,Ink,n.Player?playerColor:Edge);
                    XenoMenu.Grid(portrait,XenoMenu.Alpha(Ice,.19f));
                    if(Event.current.type==EventType.Repaint)
                    {
                        preview.Select(c,n.Player?pop.hero:null);
                        var frame=preview.Render(pop,140,196);
                        if(frame)GUI.DrawTexture(portrait,frame);
                    }
                    textWidth-=77;
                }
                Label(x,y,textWidth,28,r.fullName,n.Player?playerColor:Gold,r.fullName.Length>16?16:19,true);
                Label(x,y+29,textWidth,22,n.Player?Years(r.age):$"{Years(r.age)}   ·   {n.address}",Soft,14);
                Label(x,y+52,textWidth,22,r.present?job:"Вне деревни",Text,14);
                Label(x,y+75,textWidth,23,n.Player?"ИГРОК   /   ВЫ":c!=null?$"{State(c)}   ·   #{r.id}":$"#{r.id}",n.Player?playerColor:Soft,14,true);
                y+=109;
                var line=new Rect(x,y,w,31);
                if(c!=null && Key(Cell(line,0,2),"Карточка 3D"))OpenProfile(n);
                if(r.lot>=0)
                {
                    if(Key(c!=null?Cell(line,1,2):line,$"Дом №{r.lot}"))VisitYard(r.lot,false);
                    y+=36;
                    if(!tree.NearHome)
                    {
                        if(Key(new Rect(x,y,w,31),"Показать связи на карте"))ShowNetwork(r);
                        y+=42;
                    }
                }
                int count=n.edges.Count(Visible);
                XenoMenu.Section(new Rect(x,y,w,30),tree.NearHome?"Ближайшие дома":count==n.edges.Count?$"Связи   ·   {count}":$"Связи   ·   {count} из {n.edges.Count}",tree.NearHome?playerColor:Gold);
                y+=34;
            }
            TreeList(new Rect(x,y,w,area.yMax-y-10));
        }

        void DrawTree(Rect body)
        {
            var matrix=GUI.matrix;
            float scale=Mathf.Min(Mathf.Clamp(body.height/860f,1,1.75f),Mathf.Min(body.width/990f,body.height/560f));
            GUI.matrix=Matrix4x4.TRS(body.position,Quaternion.identity,new Vector3(scale,scale,1));
            try
            {
                float w=body.width/scale,h=body.height/scale,side=Mathf.Clamp(w*.24f,305,360),right=w-side;
                Box(0,0,w,h,Ink);
                XenoMenu.Grid(new Rect(0,0,w,h),XenoMenu.Alpha(Ice,.10f));
                XenoMenu.Frame(new Rect(0,1,w,62),Ice,62);
                if(Key(new Rect(14,14,123,35),"‹  Профайлер"))tab=Page.Overview;
                XenoMenu.Title(155,8,220,"Сеть жителей",XenoMenu.Words.tree,Ice);
                Label(380,0,w-536,63,$"Жителей   {tree.nodes.Count}    ·    Связей   {tree.edges.Count}",Soft,15);
                if(Key(new Rect(w-139,14,123,35),freeze?"Продолжить":"Пауза",freeze))freeze=!freeze;
                var area=new Rect(12,127,right-24,h-187);
                if(Key(new Rect(14,76,138,36),"Окружение",!whole) && whole){whole=false;FitTree(area.size);}
                if(Key(new Rect(157,76,144,36),"Вся деревня",whole) && !whole){whole=true;FitTree(area.size);}
                if(Key(new Rect(308,76,133,36),"К игроку"))
                {
                    whole=false;
                    FocusResident(tree.player,true);
                }
                Box(322,90,8,8,playerColor);
                if(treeSize!=area.size)FitTree(area.size);
                if(Key(new Rect(right-201,76,36,36),"−",false,20))ZoomTree(treeSize*.5f,.8f);
                if(Key(new Rect(right-161,76,36,36),"+",false,19))ZoomTree(treeSize*.5f,1.25f);
                if(Key(new Rect(right-121,76,107,36),"Вписать"))FitTree(area.size);
                if(right>1020)Label(456,76,right-663,36,"ЛКМ · сдвиг    ПКМ · наклон    Колесо · масштаб",Soft,13);
                else if(right>780)Label(456,76,right-663,36,"ПКМ · наклон",Soft,13);
                TreeCanvas(area);
                float footer=h-47;
                if(Spatial)
                {
                    XenoMenu.Banner(new Rect(14,footer,145,32),"ДОМ ИГРОКА",playerColor);
                    Label(174,footer,right-188,32,"Расстояния по прямой   ·   Выберите соседа, чтобы увидеть его связи",Soft,14);
                }
                else
                {
                    if(Key(new Rect(14,footer,101,32),showKin?"Семья  ✓":"Семья",showKin))
                    {
                        showKin=!showKin;
                        if(!whole)treeSize=default;
                    }
                    if(Key(new Rect(121,footer,112,32),showSocial?"Общение  ✓":"Общение",showSocial))
                    {
                        showSocial=!showSocial;
                        if(!whole)treeSize=default;
                    }
                    void Legend(float at,string title,Color color)
                    {
                        Box(at,footer+14,16,3,color);
                        Label(at+22,footer,94,32,title,Soft,13);
                    }
                    Legend(249,"Родство",Gold);
                    Legend(344,"Брак",marriage);
                    Legend(421,"Знакомство",Mint);
                    Legend(538,"Спор",dispute);
                }
                TreeSidebar(new Rect(right,64,side,h-64));
            }
            finally {GUI.matrix=matrix;}
        }
    }
}
