using System.Collections.Generic;
using UnityEngine;
using static XenoKit;
using static XenoUpgrades;

internal sealed partial class XenoWeapons
{
    readonly HashSet<Node> pathNodes=new();
    static readonly Color strand=new Color32(98,89,113,255);

    Rect Heading(int index)
    {
        var section=sections[index];
        Vector2 start=Project(section.position);
        return new Rect(start.x+10,start.y+5,section.width*zoom-20,36);
    }

    void Diagram()
    {
        if(Event.current.type!=EventType.Repaint)return;
        var hot=Under(Event.current.mousePosition);
        var focus=hot??(Deep?Selected:Selected.Anchor);
        pathNodes.Clear();
        MarkPath(focus);

        CatalogTitles();
        if(host==null || OnMaterials)DrawLinks(focus);
        foreach(var pair in places)
        {
            var n=pair.Key;
            if(!Visible(n))continue;
            var r=Bounds(n,pair.Value);
            if(r.Overlaps(View))Card(n,r,hot==n,n==(Deep?Selected:Selected.Anchor));
        }
    }

    void DrawLinks(Node focus)
    {
        ui.threads.Begin(View);
        // Светлая нить всегда проходит поверх остальных путей.
        for(int pass=0;pass<2;pass++)
        foreach(var pair in places)
        {
            var n=pair.Key;
            if(!Visible(n))continue;
            foreach(var input in n.Inputs)
            {
                if(n.host==null && input.tier>=n.tier)continue;
                bool lit=pathNodes.Contains(n) || input==focus;
                if(lit!=(pass==1))continue;
                var color=lit?Bone:!input.owned?strand:n.owned?Tint(Life,.66f):Tint(Signal,.7f);
                Link(input,n,pair.Value,color,lit?2.2f:1.4f);
            }
        }
        ui.threads.Paint(View);
    }

    void CatalogTitles()
    {
        int ownedMaterials=0;
        if(host!=null)foreach(var n in book.all[Matter].nodes)
            if(n.materialType!=null && n.owned)ownedMaterials++;
        if(OnMaterials)
        {
            float y=Project(View.position).y+4;
            ui.Text(new Rect(Margin+12,y,720,40),"МАТЕРИЯ    /    РЕАКЦИИ",GraphGuide.Hue(Matter),19,Face.Bold);
            ui.Code(new Rect(Side-300,y,270,40),host.Sandbox?$"ВЕЩЕСТВ   {materialCount}":$"ВЕЩЕСТВ   {ownedMaterials}/{materialCount}",Life,16,1);
            return;
        }
        if(host!=null)for(int c=1;c<Columns;c++)
            Box(Project(new Vector2(View.x+View.width*c/Columns,Field)).x,Field+9,1,View.height-18,Tint(Line,.6f));
        for(int k=0;k<order.Length;k++)
        {
            int index=order[k];
            var r=Heading(index);
            if(host==null && k%4!=0)Box(r.x-10,r.y+4,1,sections[index].height*Scale.y-19,Tint(Line,.42f));
            if(!r.Overlaps(View))continue;
            var b=book.all[index];
            bool active=current==index || Over(r);
            float x=Mathf.Max(r.x,Margin+2);
            float w=Mathf.Min(r.xMax,Side-Margin)-x;
            if(w<112)continue;
            var hue=host==null?Signal:GraphGuide.Hue(index);
            if(host!=null && active)Box(x,r.y,w,35,Tint(hue,.10f));
            ui.Code(new Rect(x,r.y,28,34),(k+1).ToString("00"),hue,15);
            ui.Text(new Rect(x+30,r.y,w-88,34),b.title.ToUpperInvariant(),host!=null || active?hue:Bone,18,Face.Bold,-1,.91f);
            int opened=b.Opened(),count=b.nodes.Count;
            if(index==Matter){opened-=ownedMaterials;count-=materialCount;}
            ui.Code(new Rect(x+w-56,r.y,56,34),host?.Sandbox==true?count.ToString():$"{opened}/{count}",Muted,15,1);
            Box(x,r.yMax,w,active?2:1,active?hue:host==null?Line:Tint(hue,.45f));
        }
        var link=MaterialLink;
        if(materialCount==0 || !link.Overlaps(View))return;
        Box(link.x,link.y,link.width,link.height,Over(link)?Line:Surface);
        ui.Text(new Rect(link.x+13,link.y,link.width-86,link.height),"Вещества и реакции",Bone,17,Face.Bold);
        ui.Code(new Rect(link.xMax-88,link.y,76,link.height),host.Sandbox?$"{materialCount}  ›":$"{ownedMaterials}/{materialCount}  ›",GraphGuide.Hue(Matter),16,1);
    }

    void MarkPath(Node n)
    {
        if(!pathNodes.Add(n))return;
        foreach(var p in n.Inputs)MarkPath(p);
    }

    // Касательные у обеих карточек вертикальны. Длинные связи у материалов
    // изгибаются в промежутке между ярусами, не пересекая подписи.
    void Link(Node parent,Node n,Place place,Color color,float weight)
    {
        var origin=places[parent];
        Rect a=Bounds(parent,origin),b=Bounds(n,place);
        if(a.y<View.y || b.yMax>Floor || Mathf.Max(a.xMax,b.xMax)<View.x ||
            Mathf.Min(a.x,b.x)>View.xMax)return;
        float start=a.y,end=b.yMax;
        float x=a.center.x,u=b.center.x;
        if(n.host!=null)
        {
            x+=Mathf.Clamp((u-x)*.68f,-a.width*.46f,a.width*.46f);
        }
        else
        {
            if(n.Inputs.Length>1)
            {
                bool left=places[n.Inputs[0]].p.x<places[n.Inputs[1]].p.x;
                if(place.branch!=Matter || n.tier==1 && Mathf.Abs(place.p.y-(MatterBottom-2*step))<1)
                    u+=((parent==n.Inputs[0])==left?-1:1)*b.width*.14f;
            }
            if(Deep && parent.options.Count>0)
            {
                var slot=Leaf(parent,parent.options.Count/2,origin);
                float gap=slot.x-14;
                float above=slot.y-4;
                Curve(Mathf.Clamp(gap,a.x+9,a.xMax-9),start,gap,slot.yMax+2,color,weight);
                Segment(gap,slot.yMax+2,above,color,weight);
                start=above;
                x=gap;
            }
            else x+=Mathf.Clamp((u-x)*.23f,-a.width*.24f,a.width*.24f);
        }
        if(place.branch==Matter && n.tier==1)
        {
            float mid=Project(new Vector2(0,MatterBottom-1.5f*step)).y;
            float radius=step*Scale.y*.5f-a.height/2;
            Segment(a.center.x,start,mid+radius,color,weight);
            Segment(u,mid-radius,end,color,weight);
            x=a.center.x;
            start=mid+radius;
            end=mid-radius;
        }
        Curve(x,start,u,end,color,weight);
    }

    float MatterBottom=>(host==null?sections[Matter].yMax:View.yMax)-BottomInset;

    void Segment(float x,float y,float end,Color c,float weight)
    {
        if(y>end)Curve(x,y,x,end,c,weight);
    }

    void Curve(float x,float y,float u,float v,Color c,float weight)=>
        ui.threads.Add(new Vector2(x,y),new Vector2(u,v),c,weight>2);

    void Card(Node n,Rect r,bool hover,bool selected)
    {
        Color color=Tone(n);
        var label=n.owned?Life:n.Ready?Signal:new Color32(194,186,203,255);
        int size=zoom<1.38f?16:zoom<2.1f?17:18;
        if(n.tier<0 || n.host!=null)size--;
        if(host!=null)
        {
            var hue=GraphGuide.Hue(n.key);
            bool dim=matches.Count>0 && !matches.Contains(n);
            color=dim?Line:selected || hover || n.owned?hue:Color.Lerp(Line,hue,n.Ready?.34f:.06f);
            label=dim?Muted:n.Ready || n.owned?hue:Muted;
            ui.Card(r,n.name,color,label,size,hover,selected,dim || n.Ready && !n.owned?null:n.owned);
            return;
        }
        ui.Card(r,n.name,color,label,size,hover,selected);
    }
}
