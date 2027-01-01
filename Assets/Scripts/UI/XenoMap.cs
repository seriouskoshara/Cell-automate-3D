using System.Collections.Generic;
using UnityEngine;
using static XenoUpgrades;

internal sealed partial class XenoWeapons
{
    // Номер быстрого перехода совпадает с порядком чтения на карте.
    static readonly int[] benchOrder={2,3,5,6,0,1,7,4};
    readonly int[] order;
    static readonly float[] spans={346,346,356,280,240,226,228,634};
    const float ZoomIn=2.65f, Reveal=2.3f;
    const float TopInset=85,BottomInset=34;
    const int Columns=4;
    readonly int[] columnStarts=new int[Columns+1];
    readonly int[] rowsPerColumn=new int[Columns];
    int materialCount;
    Rect materialButton;
    readonly struct Place
    {
        internal readonly Vector2 p;
        internal readonly int branch;
        internal readonly float pitch,cardHeight;
        internal Place(float x,float y,float pitch,int branch,float cardHeight=0)
        {
            p=new Vector2(x,y);
            this.pitch=pitch;
            this.cardHeight=cardHeight;
            this.branch=branch;
        }
    }

    readonly Dictionary<Node,Place> places=new();
    readonly List<Node> row=new();
    readonly Rect[] sections;
    float zoom=1,step;
    bool Deep=>zoom>=Reveal;
    Vector2 pan,grab,startPan;
    Node pressed;
    bool dragged;
    Rect View=>new Rect(Margin,Field,Side-2*Margin,Floor-Field);
    Vector2 Scale=>new Vector2(zoom,host==null?1+.63f*(zoom-1):zoom);
    Vector2 Project(Vector2 p)=>View.center+pan+Vector2.Scale(p-View.center,Scale);
    Vector2 Unproject(Vector2 p)=>View.center+Vector2.Scale(p-View.center-pan,new Vector2(1/Scale.x,1/Scale.y));

    // Учитываем высоту заголовка как одну строку. Небольшие семейства
    // занимают свободные места, сохраняя крупные разделы целиком.
    void ArrangeFamilies()
    {
        materialCount=book.all[Matter].nodes.FindAll(n=>n.materialType!=null).Count;
        var sizes=new int[order.Length];
        int total=0;
        for(int i=0;i<order.Length;i++)
        {
            int cards=book.all[i].nodes.Count-(i==Matter?materialCount:0);
            sizes[i]=1+(cards+1)/2+(i==Matter && materialCount>0?1:0);
            total+=sizes[i];
        }
        int limit=(total+Columns-1)/Columns;
        var columns=new List<int>[Columns];
        for(int c=0;c<Columns;c++)columns[c]=new();
        for(int i=0;i<sizes.Length;i++)
        {
            int best=0;
            for(int c=0;c<Columns;c++)
            {
                if(rowsPerColumn[c]+sizes[i]<=limit){best=c;break;}
                if(rowsPerColumn[c]<rowsPerColumn[best])best=c;
            }
            rowsPerColumn[best]+=sizes[i];
            columns[best].Add(i);
        }
        int at=0;
        for(int c=0;c<Columns;c++)
        {
            foreach(int index in columns[c])order[at++]=index;
            columnStarts[c+1]=at;
        }
    }

    void LayoutFamilies()
    {
        float width=View.width/Columns;
        for(int c=0;c<Columns;c++)
        {
            float x=View.x+c*width,y=Field;
            int headings=columnStarts[c+1]-columnStarts[c];
            if(headings==0)continue;
            float pitch=(View.height-46*headings)/Mathf.Max(1,rowsPerColumn[c]-headings);
            float h=Mathf.Min(46,pitch-6);
            for(int k=columnStarts[c];k<columnStarts[c+1];k++)
            {
                int index=order[k];
                float top=y;
                y+=46;
                row.Clear();
                foreach(var n in book.all[index].nodes)if(n.materialType==null)row.Add(n);
                for(int j=0;j<row.Count;j++)
                {
                    float cell=(row.Count%2==1 && j==row.Count-1)?width-12:(width-12)/2;
                    places[row[j]]=new Place(x+6+cell*(j%2+.5f),y+h/2,cell,index,h);
                    if(j%2==1 || j==row.Count-1)y+=pitch;
                }
                if(index==Matter && materialCount>0)
                {
                    materialButton=new Rect(x+11,y,width-22,h);
                    y+=pitch;
                }
                sections[index]=new Rect(x,top,width,y-top);
            }
        }
    }

    void Layout()
    {
        float band=host==null?View.height/2:View.height;
        int levels=host==null?4:Mathf.Max(4,(book.all[Matter].tiers-1)*2);
        float stride=(band-TopInset-BottomInset)/levels;
        if(places.Count!=0 && step==stride)return;
        step=stride;
        float x=Margin;
        places.Clear();
        if(host!=null)
        {
            LayoutFamilies();
            LayoutTree(Matter,View,levels);
        }
        else for(int k=0;k<order.Length;k++)
        {
            if(k==4)x=Margin;
            int index=order[k];
            sections[index]=new Rect(x,Field+k/4*band,spans[k],band);
            LayoutTree(index,sections[index],levels);
            x+=spans[k];
        }
        LimitPan();
    }

    void LayoutTree(int index,Rect section,int levels)
    {
        var b=book.all[index];
        for(int tier=-1;tier<b.tiers;tier++)
        {
            row.Clear();
            foreach(var n in b.nodes)if(n.tier==tier && n.host==null && (host==null || n.materialType!=null))row.Add(n);
            if(row.Count==0)continue;
            float width=section.width-18;
            float left=section.x+9;
            float bottom=section.yMax-BottomInset;
            for(int j=0;j<row.Count;j++)
            {
                var n=row[j];
                float pitch=width/row.Count;
                float cx=left+(j+.5f)*pitch;
                float cy=bottom-tier*step;
                if(index==Matter)
                {
                    float shelf=host==null?180:width*.29f;
                    float tree=width-shelf-12;
                    if(tier<0)
                    {
                        int cols=host==null?2:Mathf.Max(2,Mathf.CeilToInt(row.Count/10f));
                        pitch=shelf/cols;
                        cx=left+tree+12+(j%cols+.5f)*pitch;
                        cy=section.y+TopInset+(j/cols)*levels*step/Mathf.Max(1,(row.Count+cols-1)/cols-1);
                    }
                    else if(row.Count>4)
                    {
                        // Нечётные ряды смещены на полкарточки. Общие реагенты
                        // соединяются с продуктами сквозь промежутки между ними.
                        pitch=tree*2/(row.Count+1);
                        cx=left+(j+1)*pitch*.5f;
                        cy=bottom-step*(tier*2+j%2);
                    }
                    else
                    {
                        pitch=tree/row.Count;
                        cx=left+(j+.5f)*pitch;
                        cy=bottom-step*tier*2;
                        if(n.Inputs.Length==1 && places.TryGetValue(n.Inputs[0],out var source))
                        {
                            cx=source.p.x;
                            pitch=source.pitch;
                        }
                    }
                }
                var place=new Place(cx,cy,pitch,index);
                places[n]=place;
                foreach(var option in n.options)places[option]=place;
            }
        }
    }

    Rect Bounds(Node node,Place place)
    {
        Vector2 p=Project(place.p);
        if(node.host!=null)return Leaf(node.host,node.host.options.IndexOf(node),place);
        if(place.cardHeight>0)
        {
            float cell=Mathf.Min((place.pitch-10)*zoom,place.pitch*1.7f);
            float height=Mathf.Min(place.cardHeight*zoom,58);
            return new Rect(p.x-cell*.5f,p.y-height*.5f,cell,height);
        }
        float available=place.pitch*zoom-10;
        float w=Mathf.Min(available,Mathf.Lerp(host==null?142:172,196,(zoom-1)/2));
        if(node.tier<0)w=Mathf.Min(available,145);
        float h=node.tier<0?32:38;
        h+=Mathf.Clamp((zoom-1)*6,0,10);
        return new Rect(p.x-w/2,p.y-h/2,w,h);
    }

    // В просвете между дочерними карточками остаётся место для нити к следующему ярусу.
    Rect Leaf(Node host,int index,Place place)
    {
        int count=host.options.Count;
        var p=Project(place.p);
        float width=Mathf.Min(place.pitch*zoom-16,count*146+34);
        float unit=(width-22)/count;
        float x=p.x-width/2+(index+.5f)*unit+(index>=count/2?22:0);
        if(count==1)x+=14;
        float y=p.y-Mathf.Min(step*.49f,TopInset-43)*Scale.y;
        return new Rect(x-(unit-7)/2,y-19,unit-7,38);
    }

    void LimitPan()
    {
        var allowance=Vector2.Scale(View.size*.5f,Scale-Vector2.one);
        pan.x=Mathf.Clamp(pan.x,-allowance.x,allowance.x);
        pan.y=Mathf.Clamp(pan.y,-allowance.y,allowance.y);
    }

    void ScaleAt(float factor,Vector2 cursor)
    {
        var anchor=Unproject(cursor);
        zoom=Mathf.Clamp(factor,1,4.5f);
        pan+=cursor-Project(anchor);
        LimitPan();
    }

    void Fit(){zoom=1;pan=Vector2.zero;}
    internal void Overview()
    {
        matches.Clear();
        host?.ClearSearch();
        if(OnMaterials)
        {
            var item=lastCard??book.all[order[0]].selected;
            Select(GunGraph.Family(item.key),item);
        }
        Fit();
    }

    Node CategoryCard(int index)
    {
        var b=book.all[index];
        return host!=null && b.selected.materialType!=null?b.nodes.Find(n=>n.materialType==null):b.selected;
    }

    void Frame(int index,Node node=null)
    {
        Select(index,node??CategoryCard(index));
        zoom=Mathf.Min(2.58f,View.width/sections[index].width,View.height/sections[index].height);
        pan=Vector2.Scale(View.center-sections[index].center,Scale);
        LimitPan();
    }

    void Focus(Node node,float factor)
    {
        zoom=factor;
        pan=Vector2.Scale(View.center-places[node].p,Scale);
        LimitPan();
    }

    void Select(int index,Node node,bool reveal=false)
    {
        if(host!=null && OnMaterials!=(node.materialType!=null))
        {
            if(OnMaterials)lastMaterial=Selected;
            else lastCard=Selected;
            Fit();
        }
        current=index;
        Active.selected=node;
        if(!reveal)return;
        if(node.host!=null && !Deep){Focus(node,ZoomIn);return;}
        var r=Bounds(node,places[node]);
        if(r.xMin<View.xMin || r.xMax>View.xMax || r.yMin<View.yMin || r.yMax>View.yMax)
            Focus(node,zoom);
    }

    bool Visible(Node n)=>host==null?Deep || n.host==null:OnMaterials==(n.materialType!=null);
    Rect MaterialLink=>new Rect(Project(materialButton.position),Vector2.Scale(materialButton.size,Scale));

    Node Under(Vector2 p)
    {
        if(!View.Contains(p))return null;
        foreach(var pair in places)
            if(Visible(pair.Key) && Bounds(pair.Key,pair.Value).Contains(p))return pair.Key;
        return null;
    }

    readonly List<Node> matches=new();
    int match;
    internal string Results=>matches.Count==0?"0":$"{match+1}/{matches.Count}";
    internal void FindCards(string query,float h)
    {
        height=h;
        Layout();
        Search(query);
    }
    internal void Search(string query,bool next=false)
    {
        if(!next)
        {
            matches.Clear();
            if(string.IsNullOrWhiteSpace(query)){Fit();return;}
            string word=query.Trim();
            var search=new GraphGuide.Query(word);
            match=0;
            if(search.type==GunGraph.Port.None)foreach(int index in order)
                if(book.all[index].title.Equals(word,System.StringComparison.OrdinalIgnoreCase))
                {
                    foreach(var n in book.all[index].nodes)if(n.materialType==null)matches.Add(n);
                    Frame(index,matches[0]);
                    return;
                }
            int first=search.type==GunGraph.Port.None?-1:GraphGuide.FirstFamily(search.type);
            for(int rank=0;rank<4;rank++)
            {
                if(first>=0)Scan(first);
                foreach(int index in order)if(index!=first)Scan(index);
                void Scan(int index)
                {
                    foreach(var n in book.all[index].nodes)
                        if(search.Rank(n.key,n.name,n.hint)==rank)matches.Add(n);
                }
            }
            if(first>=0 && matches.Count>0 && matches[0].materialType==null && places[matches[0]].branch==first)
            {
                Frame(first,matches[0]);
                return;
            }
        }
        if(matches.Count==0)return;
        if(next)match=(match+1)%matches.Count;
        var found=matches[match];
        Select(places[found].branch,found);
        Focus(found,ZoomIn);
    }

    void Input()
    {
        var e=Event.current;
        int id=GUIUtility.GetControlID("XenoWeaponMap".GetHashCode(),FocusType.Passive);
        var p=e.mousePosition;
        switch(e.GetTypeForControl(id))
        {
            case EventType.ScrollWheel when View.Contains(p):
                ScaleAt(zoom*Mathf.Pow(1.075f,-e.delta.y),p);
                e.Use();
                return;
            case EventType.MouseDown when View.Contains(p) && e.button<=2:
                GUI.FocusControl(null);
                GUIUtility.hotControl=id;
                grab=p;
                startPan=pan;
                dragged=false;
                pressed=e.button==0?Under(p):null;
                if(e.clickCount==2 && e.button==0)
                {
                    if(pressed!=null)
                    {
                        Select(places[pressed].branch,pressed);
                        Focus(pressed,Mathf.Max(ZoomIn,zoom));
                    }
                    else ScaleAt(zoom*1.6f,p);
                    pressed=null;
                }
                e.Use();
                return;
            case EventType.MouseDrag when GUIUtility.hotControl==id:
                if((p-grab).sqrMagnitude>16)dragged=true;
                if(dragged && host!=null && pressed!=null)
                {
                    if(host.StartShop(pressed.key))
                    {
                        GUIUtility.hotControl=0;
                        Select(places[pressed].branch,pressed);
                        pressed=null;
                        e.Use();
                        return;
                    }
                }
                if(dragged){pan=startPan+p-grab;LimitPan();}
                e.Use();
                return;
            case EventType.MouseUp when GUIUtility.hotControl==id:
                GUIUtility.hotControl=0;
                if(!dragged && pressed!=null && pressed==Under(p))
                {
                    var place=places[pressed];
                    Select(place.branch,pressed);
                }
                else if(!dragged && pressed==null && e.button==0 && View.Contains(p))
                {
                    if(host!=null && !OnMaterials && materialCount>0 && MaterialLink.Contains(grab) && MaterialLink.Contains(p))
                        ShowMaterials(height);
                    else if(!OnMaterials)
                        foreach(var i in order)
                            if(Heading(i).Contains(grab) && Heading(i).Contains(p)){Frame(i);break;}
                }
                pressed=null;
                e.Use();
                return;
        }
        if(e.type!=EventType.KeyDown || host!=null && GUIUtility.keyboardControl!=0 || e.command || e.control || e.alt)return;
        switch(e.keyCode)
        {
            case >=KeyCode.Alpha1 and <=KeyCode.Alpha9:
                int key=e.keyCode-KeyCode.Alpha1+(e.shift && host!=null?9:0);
                if(key>=order.Length)return;
                Frame(order[key]);
                break;
            case KeyCode.Tab:case KeyCode.F:Focus(Selected,Mathf.Max(zoom,ZoomIn));break;
            case KeyCode.Escape:case KeyCode.Alpha0:case KeyCode.Home:Overview();break;
            case KeyCode.Equals:case KeyCode.Plus:case KeyCode.KeypadPlus:ScaleAt(zoom*1.26f,View.center);break;
            case KeyCode.Minus:case KeyCode.KeypadMinus:ScaleAt(zoom/1.26f,View.center);break;
            case KeyCode.LeftArrow:case KeyCode.RightArrow:
                int next=order[(System.Array.IndexOf(order,current)+order.Length+(e.keyCode==KeyCode.LeftArrow?-1:1))%order.Length];
                Select(next,CategoryCard(next),true);
                break;
            case KeyCode.UpArrow:case KeyCode.DownArrow:
                var list=Active.nodes;
                int dir=e.keyCode==KeyCode.UpArrow?1:-1;
                int at=list.IndexOf(Selected);
                do at=(at+dir+list.Count)%list.Count;
                while(!Visible(list[at]));
                Select(current,list[at],true);
                break;
            case KeyCode.Return:case KeyCode.KeypadEnter:
                if(host==null)book.Buy(Selected);
                else host.Buy(Selected.key);
                break;
            case KeyCode.Z when host==null:book.Undo();break;
            case KeyCode.R when host==null:book.Reset();Select(current,Selected,true);break;
            case KeyCode.P when host==null:TopUp();break;
            default:return;
        }
        e.Use();
    }
}
