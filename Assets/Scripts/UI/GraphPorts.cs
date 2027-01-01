using System.Collections.Generic;
using UnityEngine;
using static XenoKit;
using Node=GunGraph.Node;
using K=GunGraph.Kind;

internal sealed partial class GraphPanel
{
    // Как в инспекторе, вход i кодируется i, выход j кодируется -1-j.
    const float PortBand=14;
    readonly HashSet<int> wiredOutputs=new();
    readonly List<(int port,int other)> routes=new();
    Node routeTarget,routeSource;
    K routeKind;
    bool routeBuy;
    float routeScroll;
    internal bool ChoosingRoute=>routeTarget!=null;

    // При сбросе на корпус учитываем оба направления. До выбора нет
    // ни покупки, ни изменения схемы.
    bool ChooseRoute(K key,Node target,bool exact,int port)
    {
        routes.Clear();
        var d=weapon.Definition(key);
        for(int i=0;i<target.links.Length;i++)
            if(!exact || port==i)
                for(int j=0;j<d.outputs.Length;j++)
                    if(target.Def.inputs[i]==d.outputs[j])routes.Add((i,j));
        for(int i=0;i<target.Def.outputs.Length;i++)
            if(!exact || port==-1-i)
                for(int j=0;j<d.inputs.Length;j++)
                    if(target.Def.outputs[i]==d.inputs[j])routes.Add((-1-i,j));
        if(drag!=null)
            routes.RemoveAll(pair=>pair.port>=0?DependsOn(drag,target):DependsOn(target,drag));
        if(routes.Count==1)return false;
        if(routes.Count==0){Notify("Нет совместимого разъёма",true);return true;}
        routeTarget=target;routeSource=drag;routeKind=key;
        routeBuy=shopping;shopping=false;routeScroll=0;
        return true;
    }

    readonly HashSet<int> ancestors=new();
    bool DependsOn(Node source,Node other)
    {
        ancestors.Clear();
        return Visit(source);
        bool Visit(Node n)
        {
            if(n==other)return true;
            if(!ancestors.Add(n.id))return false;
            foreach(int wire in n.links)
                if(wire!=0 && draft.Find(wire) is Node parent && Visit(parent))return true;
            return false;
        }
    }

    bool ApplyRoute(K key,Node source,bool buy,Node target,(int port,int other) pair)
    {
        if(source==null)return Place(key,null,buy,pin:target,port:pair.port,counterpart:pair.other);
        Before();selected=source;stack=null;
        Attach(source,target,pair.port,pair.other);
        Arrange();FitBoard();Check();return true;
    }

    void RouteMenu()
    {
        float x=Width/2-420,h=Mathf.Min(6,routes.Count)*62,y=(height-h-145)/2;
        Box(x,y,840,h+145,Surface);
        Box(x,y,840,3,Sensor);
        ui.Text(new Rect(x+24,y+12,600,52),"Выберите соединение",Bone,29,Face.Title);
        var area=new Rect(x+24,y+70,792,h);
        Scroll(area,routes.Count*62,ref routeScroll);
        ui.BeginPanel(area);
        var a=weapon.Definition(routeKind);
        var b=weapon.Definition(routeTarget.kind);
        int chosen=-1;
        for(int i=0;i<routes.Count;i++)
        {
            float top=i*62-routeScroll;
            if(top+58<0 || top>h)continue;
            var (port,other)=routes[i];
            bool input=port>=0;
            int j=input?port:-1-port;
            var type=input?b.inputs[j]:b.outputs[j];
            string left=input?a.name+" / "+a.names[other]:b.name+" / "+b.names[j];
            string right=input?b.name+" / "+b.labels[j]:a.name+" / "+a.labels[other];
            var rect=new Rect(0,top,778,57);
            Box(0,top,778,57,Over(rect)?Line:Ink);
            Dot(new Vector2(18,top+28),13,PortColor(type));
            ui.Text(new Rect(35,top,310,57),left,Bone,18,Face.Bold);
            ui.Text(new Rect(350,top,84,57),GunGraph.PortName(type)+" ›",PortColor(type),16,Face.Bold,0);
            ui.Text(new Rect(453,top,312,57),right,Bone,18,Face.Bold);
            if(Hit(rect))chosen=i;
        }
        ui.EndPanel();
        if(Button(new Rect(x+607,y+h+83,185,42),"Отмена"))routeTarget=null;
        else if(chosen>=0)
        {
            ApplyRoute(routeKind,routeSource,routeBuy,routeTarget,routes[chosen]);
            routeTarget=null;
        }
    }

    bool Connected(Node n,int port)
    {
        if(port>=0)return n.links[port]!=0;
        int wire=n.Wire(-1-port);
        foreach(var dest in draft.nodes)
            if(System.Array.IndexOf(dest.links,wire)>=0)return true;
        return false;
    }

    Vector2 PinPoint(Node n,int port)
    {
        var r=CardRect(n);
        bool output=port<0;
        int count=output?n.Def.outputs.Length:n.links.Length;
        float width=CardW*zoom/count;
        return new Vector2(r.x+((output?-1-port:port)+.5f)*width,output?r.y:r.yMax);
    }

    bool BoardPort(Vector2 point,out Node card,out int port)
    {
        card=null;port=0;
        if(!Board.Contains(point))return false;
        foreach(var n in draft.nodes)
        {
            var r=CardRect(n);
            float left=r.x;
            if(point.x<left || point.x>=r.xMax)continue;
            bool output=point.y<r.center.y;
            int count=output?n.Def.outputs.Length:n.links.Length;
            float offset=output?point.y-r.y:r.yMax-point.y;
            if(count==0 || offset< -Mathf.Max(7,10*zoom) || offset>PortBand*zoom)continue;
            int index=Mathf.Min(count-1,(int)((point.x-left)*count/(r.xMax-left)));
            float center=left+(index+.5f)*(r.xMax-left)/count;
            if(Mathf.Abs(point.x-center)>Mathf.Max(10,14*zoom))continue;
            card=n;port=output?-1-index:index;
            return true;
        }
        return false;
    }

    void DrawNode(Node n,Rect r,bool dim,bool missing,bool hot,int hovered)
    {
        Color hue=GraphGuide.Hue(n.kind);
        ui.Card(r,"",dim?Line:missing?Alarm:hue,Bone,14,hot,n==selected);
        float band=10*zoom;
        float mid=r.height-band*2;
        float edge=Mathf.Max(2,2*zoom);
        Box(r.x+edge,r.y+band,r.width-2*edge,mid,Color.Lerp(Ink,hue,dim?.025f:.14f));
        int Font(float value)=>Mathf.Clamp(Mathf.RoundToInt(value*zoom),10,30);
        bool replaced=preview?.overrides.ContainsKey(n.id)==true;
        ui.Text(new Rect(r.x+5,r.y+band,r.width-10,mid*.43f),
            replaced?"ЗАМЕНЕНО В ВЕТВИ":GraphGuide.Title(n.kind).ToUpperInvariant(),
            dim?Muted:replaced?Signal:hue,Mathf.Max(12,Font(15)),Face.Mono,0);
        ui.Text(new Rect(r.x+6,r.y+band+mid*.39f,r.width-12,mid*.56f),
            weapon.Definition(n.kind).name,dim?Muted:Bone,Mathf.Max(16,Font(22)),Face.Bold,0);
        Row(true,n.Def.outputs);
        Row(false,n.Def.inputs);

        void Row(bool output,GunGraph.Port[] types)
        {
            if(types.Length==0)return;
            float w=r.width/types.Length;
            for(int i=0;i<types.Length;i++)
            {
                int port=output?-1-i:i;
                var p=PinPoint(n,port);
                bool used=output?wiredOutputs.Contains(n.Wire(i)):n.links[i]!=0;
                bool match=MatchesSocket(n,port) || moving && drag!=n && (held??drag?.kind) is K k && Fits(k,n,port);
                bool active=socket==n && socketIndex==port;
                bool over=hovered==port;
                bool required=!output && !used && !n.Optional(i);
                Color ink=PortColor(types[i]);
                if(socket!=null && !match && !active)ink=Color.Lerp(ink,Ink,.68f);
                float size=Mathf.Min(w*.75f,Mathf.Max(10,zoom*(over || active?19:15)));
                if(over || active || match || required)
                    Dot(p,size+7,over || active?Bone:match?Life:Alarm);
                Dot(p,size+3,Ink);
                Dot(p,size,ink);
                if(!used && !active)Dot(p,size*.5f,Ink);
            }
        }
    }

    static Color PortColor(GunGraph.Port type)=>type switch
    {
        GunGraph.Port.Signal=>Rgb(0xFF758A),
        GunGraph.Port.Options=>Rgb(0xFF963F),
        GunGraph.Port.Number=>Rgb(0xFFEA64),
        GunGraph.Port.Shape=>Rgb(0x5DCCFF),
        GunGraph.Port.Material=>Rgb(0x77E887),
        GunGraph.Port.Filter=>Rgb(0x27EDD5),
        GunGraph.Port.Test=>Rgb(0xC393FF),
        GunGraph.Port.Sample=>Rgb(0xB5EF51),
        GunGraph.Port.Projectile=>Rgb(0xFF82DD),
        GunGraph.Port.Distribution=>Rgb(0xDBAC79),
        GunGraph.Port.Point=>Rgb(0xEEEEFF),
        GunGraph.Port.Direction=>Rgb(0x828AFF),
        GunGraph.Port.Body=>Rgb(0xFF6040),
        _=>Muted
    };

    static void Dot(Vector2 p,float size,Color color)
    {
        GUI.DrawTexture(new Rect(p.x-size/2,p.y-size/2,size,size),Texture2D.whiteTexture,
            ScaleMode.StretchToFill,true,0,color,0,size/2);
    }

    void PortHint(Node n,int port,Vector2 point)
    {
        bool output=port<0;
        int i=output?-1-port:port;
        string label=output?n.Def.names[i]:n.Def.labels[i];
        var kind=output?n.Def.outputs[i]:n.Def.inputs[i];
        string type=GunGraph.PortName(kind);
        string text=(output?"Выход":"Вход")+"   ·   "+label+(label==type?"":"   ·   "+type);
        string detail;
        if(Connected(n,port))
            detail=output?"ПКМ — снять все связи выхода":
                "Откуда   ·   "+weapon.Definition(draft.Input(n,i).kind).name+"   ·   ПКМ — отключить";
        else if(kind==GunGraph.Port.Body)
            detail=output?"Для карты «Самонаведение тела»":"Нужно тело из карты «Сжатие вещества»";
        else if(n.kind==K.GuideBody && !output && i==0)detail="Подайте сигнал после сжатия";
        else detail=!output && !n.Optional(i)?"Обязательный вход":"Щелчок — подбор   ·   Тяните для связи";
        float x=Mathf.Clamp(point.x+14,Board.x+4,Board.xMax-370);
        float y=point.y+88<Board.yMax?point.y+18:point.y-82;
        Box(x,y,366,64,Surface);
        Box(x,y,3,64,PortColor(kind));
        ui.Text(new Rect(x+12,y+4,342,28),text,Bone,17,Face.Bold);
        ui.Text(new Rect(x+12,y+31,342,26),detail,Muted,16);
    }
}
