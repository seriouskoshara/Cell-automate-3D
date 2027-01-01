using System.Collections.Generic;
using UnityEngine;
using static XenoKit;
using static XenoUpgrades;

// Выбранный узел остаётся в панели при перемещении и масштабировании.
internal sealed partial class XenoWeapons
{
    const float Left=Side+23,Inner=Width-Side-46;
    readonly List<Node> nextNodes=new();
    Rect PurchaseRect=>new Rect(Left,Floor-76,Inner,54);

    float detailsScroll;
    Node lastDetails;

    void Panel()
    {
        var n=Selected;
        var find=GunGraph.Port.None;
        Box(Side,Field,Width-Side,View.height,Surface);
        Box(Side,Field,1,View.height,Line);
        Color hue=host==null?Muted:GraphGuide.Hue(n.key);
        ui.Code(new Rect(Left,Field+16,Inner-114,25),(n.family??Active.title).ToUpperInvariant(),hue,16);
        ui.Text(new Rect(Left+Inner-111,Field+16,111,25),Active.script,host==null?Signal:hue,19,Face.Gothic,1);
        ui.Text(new Rect(Left-1,Field+48,Inner,57),n.name,Bone,40,Face.Title,-1,.91f);
        ui.Code(new Rect(Left,Field+108,Inner,23),State(n).ToUpperInvariant(),Tone(n),17);
        ui.Code(new Rect(Left,Field+108,Inner,23),host?.Sandbox==true?"БЕЗ ЛИМИТА":host!=null?$"В КОЛЛЕКЦИИ  {host.weapon.Owned(n.key)}":n.tier<0?"БАЗА":$"УРОВЕНЬ  {n.tier+1:00}",Muted,15,1);
        float y=Field+151;
        if(n.materialType==null)
        {
            ui.Paragraph(new Rect(Left,y,Inner,82),n.hint,Bone,18);
            y+=96;
        }
        nextNodes.Clear();
        foreach(var other in Active.nodes)
        {
            if(other.host!=null)continue;
            foreach(var route in other.routes)
                if(System.Array.IndexOf(route,n)>=0){nextNodes.Add(other);break;}
        }
        var def=host!=null?host.weapon.Definition(n.key):n.family!=null?GunGraph.Catalog[n.key]:null;
        var settings=def?.settings;
        bool showPorts=host!=null && def!=null;
        int properties=(n.weight>0?1:0)+(n.materialType!=null?3:settings?.Count??0);
        int sections=(n.routes.Count>0?1:0)+(n.options.Count>0?1:0)+(nextNodes.Count>0?1:0);
        if(showPorts)
        {
            sections+=def.inputs.Length>0?2:1;
            properties+=def.inputs.Length+def.outputs.Length;
        }
        float rows=properties*28+n.routes.Count*36+(n.options.Count+nextNodes.Count)*32;
        float spacing=rows>0?Mathf.Min(1,(PurchaseRect.y-y-23-sections*55)/rows):1;
        if(host!=null)
        {
            if(lastDetails!=n){lastDetails=n;detailsScroll=0;}
            spacing=Mathf.Max(.84f,spacing);
            var view=new Rect(0,y,Width-6,PurchaseRect.y-y-10);
            host.Scroll(new Rect(Left,y,Width-Left-6,view.height),rows*spacing+sections*55+12,ref detailsScroll);
            GUI.BeginGroup(view);
            y=-detailsScroll;
        }
        Rule();
        if(n.weight>0)Property("Вес карты",n.weight.ToString());
        if(n.materialType!=null)
        {
            Property("Тип",n.materialType);
            Property("Плотность",n.density);
            Property("Базовый урон",n.impact);
        }
        else if(settings!=null)
        {
            foreach(var setting in settings)
                Property(setting.title,setting.choices==null?$"{setting.min} – {setting.max}":setting.Text(setting.start));
        }
        if(n.routes.Count>0)
        {
            Section(n.reverse?"ОБРАТНЫЕ РЕАКЦИИ":host?.Sandbox==true?"РЕЦЕПТЫ":host!=null && current!=Matter?"СВЯЗАНО С":n.routes.Count>1?"ЛЮБОЙ ИЗ РЕЦЕПТОВ":"ТРЕБУЕТСЯ");
            foreach(var route in n.routes)
            {
                bool two=route.Length>1;
                float span=two?(Inner-26)/2:Inner;
                float line=36*spacing;
                if(two)ui.Code(new Rect(Left+span,y,26,line-5),"+",Muted,19,0);
                for(int i=0;i<route.Length;i++)
                {
                    var r=new Rect(Left+i*(span+26),y,span,line-5);
                    var item=route[i];
                    Box(r.x,r.y,r.width,r.height,Over(r)?Line:Ink);
                    ui.Text(new Rect(r.x+6,y,r.width-12,r.height),item.name,item.owned?Life:Bone,16,Face.Bold,0);
                    if(Hit(r))Select(current,item,true);
                }
                y+=line;
            }
        }
        Related("ВЛОЖЕННЫЕ КАРТЫ",n.options);
        Related(host==null?"ОТКРЫВАЕТ":current==Matter?"УЧАСТВУЕТ В СОЗДАНИИ":"ДАЛЬШЕ ПО ВЕТКЕ",nextNodes);
        if(showPorts)
        {
            if(def.inputs.Length>0)Section("ВХОДЫ    ·    НАЙТИ КАРТЫ");
            for(int i=0;i<def.inputs.Length;i++)
            {
                var type=def.inputs[i];
                string title=GunGraph.PortName(type);
                var rect=new Rect(Left,y,Inner,28*spacing);
                if(Over(rect))Box(rect.x,rect.y,rect.width,rect.height,Line);
                string role=def.labels[i]==title?def.Optional(i)?"По желанию":"Обязательно":def.labels[i];
                Property(role,title+"  ›",GraphGuide.Hue(GraphGuide.FirstFamily(type)));
                if(Hit(rect))find=type;
            }
            Section("ВЫХОДЫ");
            for(int i=0;i<def.outputs.Length;i++)
            {
                string title=GunGraph.PortName(def.outputs[i]);
                Property(def.names[i]==title?"Результат":def.names[i],title,hue);
            }
        }
        else if(n.options.Count==0 && nextNodes.Count==0 && n.routes.Count==0)
            ui.Text(new Rect(Left,y+20,Inner,32),"Нет предварительных условий",Muted,17);
        if(host!=null)GUI.EndGroup();
        if(find!=GunGraph.Port.None)host.FindSources(find);
        Purchase(n);

        void Rule()
        {
            Box(Left,y,Inner,1,Line);
            y+=11;
        }
        void Section(string title)
        {
            y+=12;
            Rule();
            ui.Code(new Rect(Left,y,Inner,25),title,Muted,15);
            y+=32;
        }
        void Property(string label,string value,Color? tone=null)
        {
            float line=28*spacing;
            ui.Text(new Rect(Left,y,Inner*.54f,line),label,Muted,17);
            ui.Text(new Rect(Left+Inner*.54f,y,Inner*.46f,line),value,tone??Bone,17,Face.Bold,1);
            y+=line;
        }
        void Related(string title,List<Node> items)
        {
            if(items.Count==0)return;
            Section(title);
            float line=32*spacing;
            foreach(var item in items)
            {
                var r=new Rect(Left,y,Inner,line);
                if(Over(r))Box(Left-5,y,Inner+10,line,Line);
                ui.Text(new Rect(Left,y,Inner-90,line),item.name,Bone,17);
                ui.Code(new Rect(Left+Inner-88,y,88,line),State(item),Tone(item),15,1);
                if(Hit(r))Select(current,item,true);
                y+=line;
            }
        }
    }

    static string State(Node n)=>n.owned?"Открыто":n.Ready?"Доступно":"Закрыто";

    void Purchase(Node n)
    {
        var r=PurchaseRect;
        bool sandbox=host?.Sandbox==true;
        bool available=(host!=null || !n.owned) && n.Ready && (sandbox || book.points>0);
        var bg=available?Over(r)?Bone:Signal:Ink;
        Box(r.x,r.y,r.width,r.height,bg);
        if(available)
        {
            ui.Text(new Rect(r.x+17,r.y,176,r.height),sandbox?"На поле":host==null?"Открыть":n.owned?"Купить копию":"Купить",Ink,21,Face.Bold);
            ui.Code(new Rect(r.xMax-148,r.y,131,r.height),sandbox?"БЕСПЛАТНО":"1 ОЧКО",Ink,18,1);
            if(host!=null)host.Offer(n.key,r);
            else if(Hit(r))book.Buy(n);
        }
        else ui.Text(r,host==null && n.owned?"Уже открыто":n.Ready?"Не хватает очков":"Условия не выполнены",
            host==null && n.owned?Life:Muted,18,Face.Bold,0);
    }
}
