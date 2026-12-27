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
            if(r!=null && tree.nodes.TryGetValue(r.id,out var node))tree.focus=node;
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
            treeCenter=tree.bounds.center;
            treeZoom=Mathf.Min((size.x-52)/tree.bounds.width,(size.y-64)/tree.bounds.height,whole?1:1.28f);
        }

        void ZoomTree(Vector2 point,float factor)
        {
            float next=Mathf.Clamp(treeZoom*factor,.055f,1.8f);
            treeCenter+=(point-treeSize*.5f)*(1/treeZoom-1/next);
            treeZoom=next;
        }

        void Line(Vector2 a,Vector2 b,Color tint,float weight)=>MenuControls.Line(a,b,tint,weight,treeSize);

        Vector2 Point(Graph.Node node)=>treeSize*.5f+(node.at-treeCenter)*treeZoom;
        Rect NodeArea(Graph.Node n)
        {
            var size=new Vector2(Graph.CardWidth,Graph.CardHeight)*treeZoom;
            return new Rect(Point(n)-size*.5f,size);
        }

        void DrawLink(Graph.Edge edge,bool highlighted)
        {
            if(!Visible(edge))return;
            var a=Point(whole?edge.a:tree.focus);
            var b=Point(whole?edge.b:edge.Other(tree.focus));
            var color=RelationColor(edge);
            color.a=highlighted?.94f:edge.Family?.68f:.15f;
            float weight=highlighted?2.4f:edge.Family?1.6f:1;
            if(!whole && edge.kind!=Graph.Kind.Parent)
            {
                float sign=Mathf.Sign(b.x-a.x);
                float dy=b.y-a.y;
                float rise=Mathf.Clamp(dy*.22f,-28*treeZoom,28*treeZoom);
                a+=new Vector2(sign*Graph.CardWidth*.49f*treeZoom,rise);
                b.x-=sign*Graph.CardWidth*.49f*treeZoom;
                if(Mathf.Abs(b.y-a.y)>96*treeZoom)
                {
                    var elbow=new Vector2(b.x-sign*15*treeZoom,a.y-rise+Mathf.Sign(dy)*100*treeZoom);
                    Line(a,elbow,color,weight);
                    a=elbow;
                }
            }
            if(edge.kind==Graph.Kind.Parent)
            {
                float y=(a.y+b.y)*.5f;
                Line(a,new Vector2(a.x,y),color,weight);
                Line(new Vector2(a.x,y),new Vector2(b.x,y),color,weight);
                Line(new Vector2(b.x,y),b,color,weight);
            }
            else if(showKin && edge.kind==Graph.Kind.Spouse)
            {
                Line(a+Vector2.up*2,b+Vector2.up*2,color,weight);
                Line(a-Vector2.up*2,b-Vector2.up*2,color,weight);
            }
            else Line(a,b,color,weight);
        }

        void DrawNode(Graph.Node n,Rect r,bool over)
        {
            var person=n.person;
            bool main=n==tree.focus;
            var edge=main?null:n.edges.Find(e=>e.Touches(tree.focus));
            bool related=edge!=null && Visible(edge);
            Color tint=main?Gold:related?RelationColor(edge):Soft;
            if(over)tint=Text;
            Box(r.x,r.y,r.width,r.height,main || over || related?tint:Edge);
            float border=main || over?2:1;
            Box(r.x+border,r.y+border,r.width-border*2,r.height-border*2,
                main?new Color32(66,56,39,255):over?stage:GunPaint.Panel);
            if(treeZoom<.46f)
            {
                if(r.height>=13)
                {
                    int size=Mathf.Clamp((int)(r.height*.42f),10,14);
                    int letters=(int)((r.width-4)/(size*.6f));
                    string name=n.shortName.Length<=letters?n.shortName:n.firstName.Length<=letters?n.firstName:n.initials;
                    Label(r.x+1,r.y,r.width-2,r.height,name,tint,size,true,Center);
                }
                return;
            }
            float z=treeZoom;
            Box(r.x,r.y,4*z,r.height,tint);
            float x=r.x+13*z, w=r.width-24*z;
            int title=Mathf.Max(10,Mathf.RoundToInt(15*z));
            if(z>=.72f)
            {
                Label(x,r.y+5*z,w,24*z,person.fullName,main?Gold:Text,title,true);
                Label(x,r.y+28*z,w,19*z,$"{Years(person.age)}   ·   {n.address}",Soft,Mathf.RoundToInt(13*z));
                string reason=main?"В центре":related?(showKin?edge.Relation(tree.focus):edge.shortSocial):
                    person.id==0?"Вы":!person.present?"Вне деревни":$"Житель №{person.id}";
                if(reason.Length>24)reason=reason.Substring(0,22)+"…";
                Label(x,r.y+48*z,w,21*z,reason,tint,Mathf.RoundToInt(13*z),true);
            }
            else
            {
                Label(x,r.y+4*z,w,34*z,n.shortName,Text,title,true);
                string compact=related?(showKin?edge.Relation(tree.focus):edge.shortSocial):n.address;
                if(compact.Length>16)compact=compact.Substring(0,14)+"…";
                Label(x,r.y+38*z,w,31*z,compact,tint,10);
            }
        }

        void TreeCanvas(Rect area)
        {
            if(treeSize!=area.size)FitTree(area.size);
            var e=Event.current;
            Box(area.x,area.y,area.width,area.height,new Color32(17,28,32,255));
            GUI.BeginGroup(area);
            try
            {
                var clip=new Rect(Vector2.zero,area.size);
                var mouse=e.mousePosition;
                var under=clip.Contains(mouse)?tree.visible.Find(n=>NodeArea(n).Contains(mouse)):null;
                int id=GUIUtility.GetControlID("ResidentTree".GetHashCode(),FocusType.Passive,clip);
                if(e.type==EventType.ScrollWheel && clip.Contains(mouse))
                {
                    ZoomTree(mouse,Mathf.Exp(-e.delta.y*.07f));
                    e.Use();
                }
                if(e.type==EventType.MouseDown && e.button==0 && clip.Contains(mouse))
                {
                    GUIUtility.keyboardControl=0;
                    GUIUtility.hotControl=id;
                    pressedNode=under; dragStart=mouse; dragged=false;
                    e.Use();
                }
                if(GUIUtility.hotControl==id)
                {
                    if(e.type==EventType.MouseDrag)
                    {
                        dragged|=(mouse-dragStart).sqrMagnitude>16;
                        if(dragged)treeCenter-=e.delta/treeZoom;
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
                float spacing=36;
                float left=area.width*.5f-treeCenter.x*treeZoom,top=area.height*.5f-treeCenter.y*treeZoom;
                var dot=new Color(1,1,1,.09f);
                for(float x=left%spacing;x<area.width;x+=spacing)
                for(float y=top%spacing;y<area.height;y+=spacing)Box(x,y,2,2,dot);
                if(whole)foreach(var edge in tree.edges)
                    if(!edge.Touches(tree.focus) && (edge.kind!=Graph.Kind.Sibling || !showKin))DrawLink(edge,false);
                foreach(var edge in tree.focus.edges)DrawLink(edge,true);
                foreach(var n in tree.visible)
                {
                    var r=NodeArea(n);
                    if(r.Overlaps(clip))DrawNode(n,r,n==under);
                }
                if(under!=null && treeZoom<.72f)
                {
                    float x=Mathf.Clamp(mouse.x+12,0,clip.width-258);
                    float y=Mathf.Clamp(mouse.y+17,0,clip.height-56);
                    Box(x,y,258,56,Edge);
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
                Box(0,y,width,h,r.Contains(Event.current.mousePosition)?Edge:tile);
                Box(0,y,3,h,tint);
                Label(12,y+4,width-35,25,node.person.fullName,Text,15,true);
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
            Box(area.x,area.y,area.width,area.height,GunPaint.Panel);
            float x=area.x+16,w=area.width-32,y=area.y+14;
            Label(x,y,w,26,"Найти жителя",Text,17,true);
            var fieldRect=new Rect(x,y+33,w-38,33);
            string next=GUI.TextField(fieldRect,residentQuery,SearchStyle);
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
                if(c!=null)
                {
                    var portrait=new Rect(x+w-70,y,70,98);
                    if(GUI.Button(portrait,GUIContent.none,GUIStyle.none))OpenProfile(n);
                    Box(portrait.x,y,70,98,portrait.Contains(Event.current.mousePosition)?Edge:stage);
                    if(Event.current.type==EventType.Repaint)
                    {
                        preview.Select(c);
                        var frame=preview.Render(pop,140,196);
                        if(frame)GUI.DrawTexture(portrait,frame);
                    }
                    textWidth-=77;
                }
                Label(x,y,textWidth,28,r.fullName,Gold,r.fullName.Length>16?16:19,true);
                Label(x,y+29,textWidth,22,$"{Years(r.age)}   ·   {n.address}",Soft,14);
                Label(x,y+52,textWidth,22,r.present?job:"Вне деревни",Text,14);
                Label(x,y+75,textWidth,23,c!=null?$"{State(c)}   ·   #{r.id}":$"#{r.id}",Soft,14);
                y+=109;
                var line=new Rect(x,y,w,31);
                if(c!=null && Key(Cell(line,0,2),"Карточка 3D"))OpenProfile(n);
                if(r.lot>=0)
                {
                    if(Key(c!=null?Cell(line,1,2):line,$"Дом №{r.lot}"))VisitYard(r.lot,false);
                    y+=36;
                    if(Key(new Rect(x,y,w,31),"Показать связи на карте"))ShowNetwork(r);
                    y+=42;
                }
                int count=n.edges.Count(Visible);
                Label(x,y,w,30,count==n.edges.Count?$"Связи   ·   {count}":$"Связи   ·   {count} из {n.edges.Count}",Text,17,true);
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
                Box(0,0,w,63,GunPaint.Panel);
                if(Key(new Rect(14,14,123,35),"‹  Профайлер"))tab=Page.Overview;
                Label(155,0,255,63,"Дерево жителей",Text,22,true);
                Label(380,0,w-536,63,$"Жителей   {tree.nodes.Count}    ·    Связей   {tree.edges.Count}",Soft,15);
                if(Key(new Rect(w-139,14,123,35),freeze?"Продолжить":"Пауза",freeze))freeze=!freeze;
                var area=new Rect(12,127,right-24,h-187);
                if(Key(new Rect(14,76,138,36),"Окружение",!whole) && whole){whole=false;FitTree(area.size);}
                if(Key(new Rect(157,76,144,36),"Вся деревня",whole) && !whole){whole=true;FitTree(area.size);}
                if(Key(new Rect(right-201,76,36,36),"−",false,20))ZoomTree(treeSize*.5f,.8f);
                if(Key(new Rect(right-161,76,36,36),"+",false,19))ZoomTree(treeSize*.5f,1.25f);
                if(Key(new Rect(right-121,76,107,36),"Вписать"))FitTree(area.size);
                if(right>820)Label(322,76,right-534,36,"ЛКМ · сдвиг    Колесо · масштаб",Soft,14);
                TreeCanvas(area);
                float footer=h-47;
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
                TreeSidebar(new Rect(right,64,side,h-64));
            }
            finally {GUI.matrix=matrix;}
        }
    }
}
