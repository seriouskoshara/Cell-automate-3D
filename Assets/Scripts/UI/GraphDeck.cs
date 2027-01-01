using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using Node=GunGraph.Node;
using static XenoKit;

internal sealed partial class GraphPanel
{
    const float CardW=194,CardH=78,Pitch=230,Level=142;
    string stockQuery="",query="";
    float stockScroll;
    GUIStyle search;
    bool Search(Rect r,ref string text,string prompt)
    {
        search??=new GUIStyle(GUIStyle.none){fontSize=17,alignment=TextAnchor.MiddleLeft,
            padding=new RectOffset(8,4,0,0),normal={textColor=Bone},focused={textColor=Bone}};
        string previous=text;
        Box(r.x,r.y,r.width,r.height,Surface);
        Box(r.x,r.yMax-1,r.width,1,Line);
        GUI.SetNextControlName(prompt);
        text=GUI.TextField(new Rect(r.x,r.y,r.width-32,r.height),text,40,search);
        if(text.Length==0 && GUI.GetNameOfFocusedControl()!=prompt)
            ui.Text(new Rect(r.x+8,r.y,r.width-18,r.height),prompt,Muted,16);
        if(text.Length>0 && Button(new Rect(r.xMax-32,r.y,32,r.height),"×")){text="";GUI.FocusControl(null);}
        return previous!=text;
    }

    Rect? scrolling;
    float thumbGrab;
    internal void Scroll(Rect r,float content,ref float offset)
    {
        var e=Event.current;
        float max=Mathf.Max(0,content-r.height);
        if(max>0 && Over(r) && e.type==EventType.ScrollWheel){offset+=e.delta.y*23;e.Use();}
        offset=Mathf.Clamp(offset,0,max);
        if(e.rawType==EventType.MouseUp)scrolling=null;
        if(max==0)return;
        float h=Mathf.Max(24,r.height*r.height/content);
        float y=r.y+(r.height-h)*offset/max;
        bool hover=Over(new Rect(r.xMax-9,r.y,11,r.height));
        if(e.type==EventType.MouseDown && e.button==0 && hover)
        {
            scrolling=r;
            float dy=e.mousePosition.y-y;
            thumbGrab=dy>=0 && dy<=h?dy:h*.5f;
        }
        bool active=scrolling.HasValue && scrolling.Value==r;
        Box(r.xMax-6,r.y,4,r.height,Line);
        Box(r.xMax-6,y,4,h,active || hover?Life:Muted);
        if(active && e.type is EventType.MouseDown or EventType.MouseDrag)
        {offset=Mathf.Clamp01((e.mousePosition.y-r.y-thumbGrab)/(r.height-h))*max;e.Use();}
    }
    bool CanTake(K k)=>Sandbox || Free(k)>0;
    int Free(K k)
    {
        int n=weapon.Available(k,barrel,edits);
        foreach(var item in draft.nodes)if(item.kind==k)n--;
        return Mathf.Max(0,n);
    }

    void Tray()
    {
        var e=Event.current;
        Box(0,Top,Deck.width,Deck.height,Ink);
        Box(Deck.xMax-1,Top,1,Deck.height,Line);
        if(socket!=null && !Carrying){Picker();return;}
        bool returning=drag!=null && moving;
        ui.Code(new Rect(17,Top+6,200,34),Sandbox?returning?"УБРАТЬ С ПОЛЯ":"ВСЕ КАРТЫ":returning?"ВЕРНУТЬ В СТОПКУ":"МОИ КАРТЫ",returning?Life:Bone,18);
        if(Search(new Rect(16,Top+48,209,35),ref stockQuery,"Карта, категория, тип"))stockScroll=0;
        var list=new Rect(16,Top+98,222,Deck.height-161);
        var search=new GraphGuide.Query(stockQuery);
        bool Show(K k)=>(k<K.Water || weapon.ids.ContainsKey(k)) &&
            search.Rank(k,weapon.Definition(k).name,null)>=0;
        int count=0;
        foreach(var k in weapon.stock)if(Show(k))count++;
        if(!Carrying)Scroll(list,count*50,ref stockScroll);
        ui.BeginPanel(list);
        int row=0;
        foreach(var k in weapon.stock)
        {
            if(!Show(k))continue;
            float y=1+row++*50-stockScroll;
            if(y>list.height || y+41<0)continue;
            var r=new Rect(0,y,209,40);
            bool over=Over(r) && new Rect(Vector2.zero,list.size).Contains(e.mousePosition);
            bool free=CanTake(k);
            Color hue=GraphGuide.Hue(k);
            ui.Card(r,weapon.Definition(k).name,free?hue:Line,free?hue:Muted,17,over,stack==k);
            Box(3,y+5,4,30,hue);
            if(over && e.type==EventType.MouseDown && e.button==0)
            {
                BeginDrag(e.mousePosition+list.position);
                held=k;
                e.Use();
            }
        }
        if(row==0)ui.Text(new Rect(2,0,207,40),"Нет подходящих карт",Muted,16);
        ui.EndPanel();
        bool filtered=!string.IsNullOrWhiteSpace(stockQuery);
        if(Button(new Rect(16,Floor-50,209,36),Sandbox?filtered?"Найти в каталоге":"Открыть каталог":filtered?"Найти в прокачке":"Купить карты"))
        {
            Switch(true);
            if(filtered)map.FindCards(query=stockQuery,height);
        }
    }

    // Глубина от конечного действия. Общий источник ставится ниже всех потребителей.
    // Цикл в незавершённой схеме не должен блокировать редактор.
    void Arrange()
    {
        var depth=new Dictionary<Node,int>();
        var levels=new List<List<Node>>();
        int Depth(Node n)
        {
            if(depth.TryGetValue(n,out int known))return known;
            depth[n]=-1;
            int level=0;
            foreach(var other in draft.nodes)
                foreach(int wire in other.links)
                    if(GunGraph.Source(wire)==n.id)level=Mathf.Max(level,1+Depth(other));
            return depth[n]=level;
        }
        foreach(var n in draft.nodes)
        {
            int level=Depth(n);
            while(levels.Count<=level)levels.Add(new List<Node>());
            levels[level].Add(n);
        }
        for(int i=0;i<levels.Count;i++)
        {
            var row=levels[i];
            float Anchor(Node n)
            {
                if(i==0)return 0;
                foreach(var dest in levels[i-1])
                    for(int j=0;j<dest.links.Length;j++)
                        if(GunGraph.Source(dest.links[j])==n.id)
                            return dest.pos.x+Pitch*((j+.5f)/dest.links.Length-.5f);
                return 0;
            }
            row.Sort((a,b)=>Anchor(a)!=Anchor(b)?Anchor(a).CompareTo(Anchor(b)):a.id.CompareTo(b.id));
            float start=-(row.Count-1)*Pitch*.5f;
            if(row.Count==1 && i>0)
                foreach(var dest in levels[i-1])
                    if(System.Array.Exists(dest.links,w=>GunGraph.Source(w)==row[0].id)){start=dest.pos.x;break;}
            for(int j=0;j<row.Count;j++)row[j].pos=new Vector2(start+j*Pitch,i*Level);
        }
        draft.arranged=true;
    }

    void FitBoard()
    {
        Vector2 min=draft.nodes[0].pos,max=min;
        foreach(var n in draft.nodes){min=Vector2.Min(min,n.pos);max=Vector2.Max(max,n.pos);}
        zoom=Mathf.Min(1.13f,(Board.width-64)/(max.x-min.x+CardW),(Board.height-68)/(max.y-min.y+CardH));
        pan=-(min+max)*(.5f*zoom);
    }
    void Zoom(float value,Vector2 point)
    {
        var pivot=point-Board.center;
        float old=zoom;zoom=Mathf.Clamp(value,.19f,2.4f);
        pan=pivot-(pivot-pan)*(zoom/old);
    }
    Vector2 World(Vector2 point)=>(point-Board.center-pan)/zoom;
    Rect CardRect(Node n)
    {
        Vector2 size=new Vector2(CardW,CardH)*zoom;
        return new Rect(Board.center+pan+n.pos*zoom-size*.5f,size);
    }
    Node At(Vector2 point,Node skip=null)
    {
        if(Board.Contains(point))
            foreach(var n in draft.nodes)if(n!=skip && CardRect(n).Contains(point))return n;
        return null;
    }
    bool Clear(Node node,Vector2 p)
    {
        var space=new Vector2(CardW+12,CardH+12);
        foreach(var other in draft.nodes)
            if(other!=node && Mathf.Abs(other.pos.x-p.x)<space.x && Mathf.Abs(other.pos.y-p.y)<space.y)return false;
        return true;
    }
    Vector2 ClampToBoard(Vector2 point)
    {
        var margin=new Vector2(CardW/2+6,CardH/2+12);
        return Vector2.Max(World(Board.min)+margin,Vector2.Min(World(Board.max)-margin,point));
    }
    void Move(Node node,Vector2 at)
    {
        at=ClampToBoard(at);
        if(!Clear(node,at)){Notify("Мало места для карты",true);return;}
        Before();node.pos=at;
    }
    // У общего выхода получатели могут находиться на разных уровнях.
    void RouteWire(Vector2 from,Vector2 to,Color color,bool lit,Node src,Node dest)
    {
        float margin=Pitch*.5f*zoom;
        // При ручной раскладке получатель может оказаться ниже источника.
        // Выходим за верхнюю кромку и подходим к входу снизу даже в этом случае.
        if(from.y<=to.y+18*zoom)
        {
            var a=CardRect(src);
            var b=CardRect(dest);
            float left=Mathf.Min(a.x,b.x)-17*zoom,right=Mathf.Max(a.xMax,b.xMax)+17*zoom;
            float side=a.xMax+16*zoom<b.x?(a.xMax+b.x)/2:
                b.xMax+16*zoom<a.x?(b.xMax+a.x)/2:
                from.x+to.x>left+right?right:left;
            var turn=new Vector2(side,from.y-32*zoom);
            var back=new Vector2(side,to.y+32*zoom);
            ui.threads.Add(from,turn,color,lit);
            ui.threads.Add(turn,back,color,lit,true);
            ui.threads.Add(back,to,color,lit);
            return;
        }
        while(from.y-to.y>Level*zoom)
        {
            Vector2 via=to;
            foreach(var node in draft.nodes)
            {
                var middle=CardRect(node).center;
                if(middle.y>=from.y-CardH*.5f*zoom || middle.y<=to.y+CardH*.5f*zoom || middle.y<=via.y)continue;
                float t=Mathf.InverseLerp(from.y,to.y,middle.y);
                float x=Mathf.SmoothStep(from.x,to.x,t);
                if(Mathf.Abs(x-middle.x)<margin)
                    via=middle+Vector2.right*(x<middle.x?-margin:margin);
            }
            if(via==to)break;
            ui.threads.Add(from,via,color,lit);
            from=via;
        }
        ui.threads.Add(from,to,color,lit,true);
    }
    void Canvas()
    {
        var e=Event.current;
        if(!Carrying && adjusting==0 && e.type==EventType.KeyDown && GUIUtility.keyboardControl==0)
        {
            if(e.control && e.keyCode==KeyCode.Z){Undo();e.Use();}
            else if(e.keyCode==KeyCode.Delete && selected?.Def.weight>0){Return(selected);e.Use();}
            else if(e.keyCode==KeyCode.Home || e.keyCode==KeyCode.Alpha0){FitBoard();e.Use();}
        }
        var p=e.mousePosition;
        var hot=At(p,moving?drag:null);
        bool overPort=BoardPort(p,out var hovered,out int slot);
        if(Board.Contains(p) && !Carrying)
        {
            if(e.type==EventType.ScrollWheel){Zoom(zoom*Mathf.Pow(1.075f,-e.delta.y),p);e.Use();}
            if(e.type==EventType.MouseDown)
            {
                GUI.FocusControl(null);
                if(overPort && e.button<=1){UsePort(hovered,slot,p);return;}
                if(socket!=null && e.button==0 && hot!=null)FinishWire(hot);
                else if(socket!=null)socket=null;
                else if(e.button==0 && hot!=null){BeginDrag(p);drag=hot;}
                else {panning=true;press=p;startPan=pan;}
                e.Use();
            }
        }
        if(e.type!=EventType.Repaint)return;
        ui.Grid(Board,Tint(Line,.17f),44*zoom);
        var focus=hot??selected;
        ui.threads.Begin(Board);
        wiredOutputs.Clear();
        foreach(var n in draft.nodes)
        for(int i=0;i<n.links.Length;i++)
        {
            var src=draft.Input(n,i);
            if(src==null)continue;
            int output=-1-GunGraph.Socket(n.links[i]);
            wiredOutputs.Add(n.links[i]);
            bool lit=overPort?(hovered==src && slot==output || hovered==n && slot==i):src==focus || n==focus;
            var from=PinPoint(src,output);
            var to=PinPoint(n,i);
            var hue=PortColor(n.Def.inputs[i]);
            RouteWire(from,to,lit?hue:Tint(hue,overPort?.27f:.78f),lit,src,n);
        }
        if(socket!=null)
        {
            if(Board.Contains(p) || wiring)
            {
                var start=PinPoint(socket,socketIndex);
                var end=overPort && MatchesSocket(hovered,slot)?PinPoint(hovered,slot):p;
                ui.threads.Add(socketIndex<0?start:end,socketIndex<0?end:start,PortColor(SocketType),true,true);
            }
        }
        ui.threads.Paint(Board);
        foreach(var n in draft.nodes)
        {
            var r=CardRect(n);
            if(!r.Overlaps(Board))continue;
            bool missing=false;
            for(int j=0;j<n.links.Length;j++)if(!n.Optional(j) && n.links[j]==0)missing=true;
            bool dim=socket!=null?n!=socket && !Compatible(n,out _,out _):
                moving && held.HasValue && !CanAttach(held.Value,n);
            DrawNode(n,r,dim,missing,hot==n,hovered==n?slot:int.MinValue);
        }
        if(overPort && (!moving || wiring))PortHint(hovered,slot,p);
    }

    void Summary()
    {
        float y=Board.yMax;
        Box(Board.x,y,Board.width,56,Ink);
        Box(Board.x,y,Board.width,1,Line);
        string reason=error??(dirty?null:weapon.lastIssue);
        if(reason!=null){ui.Text(new Rect(264,y,1074,55),reason,Alarm,18,Face.Bold);return;}
        var p=preview;
        string Span(float min,float max)=>p.variable?$"до {max:0.##}":min==max?$"{max:0.##}":$"{min:0.##}–{max:0.##}";
        if(p.maxShots>0)
        {
            string count=p.maxShots==p.count*p.ticks && !p.variable?p.count+" × "+p.ticks:"до "+p.maxShots;
            ui.Text(new Rect(265,y,165,55),"Залп    "+count,Bone,17,Face.Bold);
            ui.Text(new Rect(448,y,230,55),"Сила на клетку   "+Span(p.lowPower,p.highPower),Life,17);
            ui.Text(new Rect(695,y,185,55),"Масса   "+Span(p.lowMass,p.highMass),Bone,17);
        }
        else ui.Text(new Rect(265,y,550,55),"Действие у дула",Life);
        ui.Text(new Rect(895,y,180,55),$"Серия   {p.series:0.00} с",Bone,17);
        ui.Text(new Rect(1095,y,244,55),$"Перезарядка   {p.seconds:0.00} с",Signal,17,Face.Bold,1);
    }
}
