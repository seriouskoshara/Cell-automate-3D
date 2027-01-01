using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using Op=GunGraph.Op;
using Node=GunGraph.Node;
using static XenoKit;

internal sealed partial class GraphPanel
{
    const float Left=Side+23,Inner=Width-Side-46;
    Rect Details=>new Rect(Left,Top+198,Inner+16,Floor-Top-353);
    const int SettingHeight=66,OperationHeight=35,PortHeight=36,LabelHeight=29;
    static readonly string[] symbols={"","=","+","−","×","÷","мин","макс"};
    int adjusting;
    float settingsScroll;
    Node inspecting;
    void Slider(Node n,int index,float y)
    {
        var setting=n.Def.settings[index];
        int id=index+1,min=setting.min,max=setting.max;
        var r=new Rect(51,y,218,34);
        var e=Event.current;
        bool hot=Over(r) || adjusting==id;
        if(e.type==EventType.MouseDown && e.button==0 && Over(r) && new Rect(Vector2.zero,Details.size).Contains(e.mousePosition))
        {
            adjusting=id;Before();GUI.FocusControl(null);
        }
        if(adjusting==id && e.type is EventType.MouseDown or EventType.MouseDrag or EventType.MouseUp)
        {
            n.values[index]=Mathf.RoundToInt(Mathf.Lerp(min,max,(e.mousePosition.x-r.x)/r.width));
            if(e.type==EventType.MouseUp)adjusting=0;
            Check();e.Use();
        }
        var color=GraphGuide.Hue(n.kind);
        int value=n.values[index];
        float width=r.width*Mathf.InverseLerp(min,max,value);
        if(hot)Box(r.x,r.y,r.width,34,Tint(color,.11f));
        string display=setting.Text(value);
        if(index==1 && (n.kind==K.Filter || n.kind==K.Match && n.value!=2))
            foreach(var pair in weapon.ids)
                if(pair.Value==value){display=value+" "+weapon.Definition(pair.Key).name;break;}
        ui.Text(new Rect(r.x,y,r.width,26),display,color,17,Face.Bold,0);
        Box(r.x,y+29,r.width,3,Line);Box(r.x,y+29,width,3,color);Box(r.x+width-3,y+26,6,9,hot?Bone:color);
    }

    static int Outputs(Node n)=>n.Def.output==P.None?0:n.Def.outputs.Length;
    static bool Bound(Node n,int index)
    {
        int i=n.Def.settings[index].input;
        return i>=0 && n.links[i]!=0;
    }
    // После выбора из нескольких совпадений сразу показываем формулу.
    void FocusParameter(Node n,int input)
    {
        int top=0;
        for(int i=0;i<n.Def.settings.Count;i++)
        {
            if(n.Def.settings[i].input==input)
            {
                selected=inspecting=n;
                settingsScroll=top;
                return;
            }
            top+=SettingHeight+(Bound(n,i)?OperationHeight:0);
        }
    }
    static int SettingsHeight(Node n)
    {
        int h=n.Def.settings.Count*SettingHeight;
        for(int i=0;i<n.Def.settings.Count;i++)if(Bound(n,i))h+=OperationHeight;
        return h;
    }
    static float PortY(Node n,int port)
    {
        float y=SettingsHeight(n)+LabelHeight;
        if(port>=0)return y+port*PortHeight;
        if(n.links.Length>0)y+=LabelHeight+n.links.Length*PortHeight;
        return y+(-1-port)*PortHeight;
    }
    bool SocketAt(Vector2 p,out int port)
    {
        port=0;
        var n=selected;
        if(n==null || !Details.Contains(p) || p.x>Left+Inner)return false;
        float y=p.y-Details.y+settingsScroll;
        for(int i=-Outputs(n);i<n.links.Length;i++)
            if(y>=PortY(n,i) && y<PortY(n,i)+PortHeight){port=i;return true;}
        return false;
    }

    bool MatchesSocket(Node n,int port)
    {
        if(socket==null || socket==n || (socketIndex<0)==(port<0))return false;
        return port<0?n.Def.outputs[-1-port]==socket.Def.inputs[socketIndex]:
            n.Def.inputs[port]==socket.Def.outputs[-1-socketIndex];
    }
    void PortRow(Node n,int port)
    {
        var e=Event.current;
        float y=PortY(n,port)-settingsScroll;
        var r=new Rect(0,y,Inner,PortHeight-3);
        bool hover=Over(r) && new Rect(Vector2.zero,Details.size).Contains(e.mousePosition);
        bool output=port<0;
        int j=output?-1-port:port;
        var type=output?n.Def.outputs[j]:n.Def.inputs[j];
        string label=output?n.Def.names[j]:n.Def.labels[j];
        string typeName=GunGraph.PortName(type);
        if(label!=typeName)label+=" · "+typeName;
        var accent=output?GraphGuide.Hue(n.kind):GraphGuide.Hue(GraphGuide.FirstFamily(type));
        string other=null;
        if(!output)
        {
            var parent=draft.Input(n,j);
            if(parent!=null)
            {
                other=weapon.Definition(parent.kind).name;
                accent=GraphGuide.Hue(parent.kind);
                if(type==P.Number)
                    foreach(var s in n.Def.settings)if(s.input==j)
                        other=symbols[(int)n.Operation(j,parent)]+" "+other;
            }
        }
        else
        {
            var targets=receivers[j];
            if(targets.Count==1)
            {
                other=weapon.Definition(targets[0].dest.kind).name;
                accent=GraphGuide.Hue(targets[0].dest.kind);
            }
            else if(targets.Count>1)other="Связей    "+targets.Count;
        }
        bool active=socket==n && socketIndex==port;
        bool match=MatchesSocket(n,port);
        bool fits=moving && (held??drag?.kind) is K k && drag!=n && Fits(k,n,port);
        bool required=!output && !n.Optional(j);
        Box(0,y,Inner,r.height,hover || fits || match?Line:active?Color.Lerp(Ink,accent,.19f):Ink);
        Box(0,y,3,r.height,required && other==null && !active?Alarm:accent);
        ui.Text(new Rect(9,y,158,r.height),label,active?accent:match || fits?Life:Bone,16,Face.Bold);
        string action=required?"Обязательно  ›":output?"Подключить  ›":"Подобрать  ›";
        ui.Text(new Rect(171,y,Inner-180,r.height),active?"Отмена  ×":other??action,
            active || other!=null?accent:required?Alarm:hover?Bone:Muted,16,Face.Body,1);
        if(!hover || e.type!=EventType.MouseDown)return;
        UsePort(n,port,e.mousePosition+Details.position);
    }

    void UsePort(Node n,int port,Vector2 point)
    {
        var e=Event.current;
        bool output=port<0;
        int j=output?-1-port:port;
        if(e.button==1)
        {
            if(Connected(n,port))
            {
                Before();
                if(!output)n.Link(j,0);
                else foreach(var v in draft.nodes)
                    for(int i=0;i<v.links.Length;i++)if(v.links[i]==n.Wire(j))v.Link(i,0);
                Check();
            }
            socket=null;
        }
        else if(e.button==0)
        {
            if(socket==n && socketIndex==port)socket=null;
            else if(MatchesSocket(n,port))Join(n,port);
            else
            {
                BeginDrag(point);
                selected=n;stack=null;
                wiring=true;socket=n;socketIndex=port;
                pickerQuery="";pickerScroll=0;until=0;
            }
        }
        e.Use();
    }

    void Inspector()
    {
        Box(Side,Top,Width-Side,Floor-Top,Surface);
        Box(Side,Top,1,Floor-Top,Line);
        var n=selected;
        if(n!=inspecting){inspecting=n;settingsScroll=0;}
        if(n!=null || stack.HasValue)
        {
            K key=n!=null?n.kind:stack.Value;
            var d=weapon.Definition(key);
            ui.Code(new Rect(Left,Top+13,Inner-116,28),GraphGuide.Title(key).ToUpperInvariant(),GraphGuide.Hue(key),17);
            ui.Code(new Rect(Left+Inner-111,Top+13,111,28),d.weight==0?"ВСТРОЕНО":n!=null?$"СТВОЛ  {barrel+1:00}":Sandbox?"В КАТАЛОГЕ":"В СТОПКЕ",Muted,15,1);
            ui.Text(new Rect(Left-1,Top+41,Inner,53),d.name,Bone,39,Face.Title,-1,.91f);
            if(d.weight>0)
            {
                ui.Code(new Rect(Left,Top+96,100,23),"ВЕС  "+d.weight,Signal,17);
                ui.Code(new Rect(Left+101,Top+96,Inner-101,23),Sandbox?"КОПИИ БЕЗ ЛИМИТА":$"СВОБОДНО  {Free(key)} / {weapon.Owned(key)}",Life,16,1);
            }
            string hint=d.hint;
            if(weapon.ids.TryGetValue(key,out byte id))
                hint=$"Плотность   {weapon.materials.density[id]:0.####}\nМасса = плотность × объём снаряда.";
            if(n!=null && preview!=null && preview.stages.TryGetValue(n.id,out var stage))
            {
                if(key==K.Divide)hint=$"Сила   {stage.count} × {stage.power:0.##}\nОбъём каждой доли   {stage.volumeScale:0.##%}";
                if(key==K.Multiply)hint=$"Группа даёт {(preview.variable?"до ":"")}{stage.count} снар. Множитель можно подать ещё и на радиус взрыва.";
                if(key==K.Scatter)hint=stage.count==1?"Одна пуля летит по оси прицела при любом разбросе.":$"Полуугол конуса для группы из {stage.count} снарядов. На одну пулю не действует.";
                if(preview.overrides.TryGetValue(n.id,out var replacement))hint=replacement;
            }
            ui.Paragraph(new Rect(Left,Top+(d.weight==0?105:128),Inner,d.weight==0?77:58),hint,Bone,17);
            Box(Left,Details.y-7,Inner,1,Line);
            if(n!=null)Controls(n);
            else
            {
                string used="";
                for(int i=0;i<weapon.barrels.Count;i++)
                    if(Graph(i).nodes.Exists(v=>v.kind==key))used+=(used.Length>0?", ":"")+(i+1);
                ui.Paragraph(new Rect(Left,Details.y+10,Inner,78),used.Length==0?Sandbox?"Можно установить на любой ствол":"Все копии в стопке":"Установлено на стволах   "+used,Muted,17);
                float y=Details.y+67;
                foreach(var setting in d.settings)
                {
                    ui.Text(new Rect(Left,y,170,28),setting.title,Muted,17);
                    ui.Text(new Rect(Left+175,y,Inner-175,28),setting.choices==null?$"{setting.min} – {setting.max}":setting.Text(setting.start),Bone,17,Face.Bold,1);
                    y+=28;
                }
                if(Button(new Rect(Left,Floor-101,Inner,40),"На поле",CanTake(key),main:true))Place(key,null);
            }
        }
        else ui.Paragraph(new Rect(Left,Top+32,Inner,142),"Выберите карту на схеме или слева. Перетащите её на подходящую карту или на свободное место.",Bone,18);
        if(Button(new Rect(Left,Floor-53,Inner,38),"Вернуть дробовик"))
        {
            Before();Reset(edits[barrel]=GunGraph.Basic(material:weapon.materials.startMaterial));selected=draft.Find(2);
        }
    }

    void OperationRow(Node n,int index,float y)
    {
        var s=n.Def.settings[index];
        var op=n.Operation(s.input,draft.Input(n,s.input));
        float step=(Inner+3)/(symbols.Length-1);
        for(int i=1;i<symbols.Length;i++)
        {
            var r=new Rect((i-1)*step,y+SettingHeight-2,step-3,29);
            if(Button(r,symbols[i],active:i==(int)op) && i!=(int)op)
            {
                Before();n.operations[s.input]=op=(Op)i;Check();
            }
        }
        if(Event.current.type!=EventType.Repaint)return;
        var color=Life;
        string expression;
        if(previewValues==null)expression="Проверьте схему";
        else if(previewValues.Variable(n,index))
        {
            var range=previewValues.Bounds(n,index);
            expression=range.min==range.max?$"Итог  {range.min}":$"По событию · {range.min} … {range.max}";
        }
        else
        {
            int result=previewValues.Resolve(n,index,out float b,out float raw);
            string input=b.ToString("G5");
            expression=op==Op.Set?$"Вход  {input}":$"{n.values[index]} {symbols[(int)op]} {input}";
            if(op!=Op.Set || b!=result)expression+=" → "+result;
            if(op==Op.Divide && b==0){expression+=" · деление на 0";color=Signal;}
            else if(raw<s.min || raw>s.max){expression+=" · предел";color=Signal;}
        }
        ui.Text(new Rect(143,y,Inner-143,23),expression,color,16,Face.Bold,1);
    }

    readonly List<List<(Node dest,int input)>> receivers=new();
    int CollectReceivers(Node n)
    {
        int height=0;
        while(receivers.Count<Outputs(n))receivers.Add(new());
        foreach(var list in receivers)list.Clear();
        foreach(var dest in draft.nodes)
            for(int i=0;i<dest.links.Length;i++)
            {
                int wire=dest.links[i];
                if(GunGraph.Source(wire)==n.id && GunGraph.Socket(wire)<Outputs(n))receivers[GunGraph.Socket(wire)].Add((dest,i));
            }
        foreach(var list in receivers)
            if(list.Count>1)height+=LabelHeight+PortHeight*list.Count;
        return height;
    }
    void ReceiverList(Node n,float y)
    {
        var e=Event.current;
        for(int j=0;j<Outputs(n);j++)
        {
            var targets=receivers[j];
            if(targets.Count<2)continue;
            string label=n.Def.names[j];
            ui.Code(new Rect(0,y,Inner,LabelHeight),"ПОЛУЧАТЕЛИ   ·   "+label,GraphGuide.Hue(n.kind),15);
            y+=LabelHeight;
            foreach(var (dest,i) in targets)
            {
                var row=new Rect(0,y,Inner,PortHeight-3);
                bool over=Over(row) && new Rect(Vector2.zero,Details.size).Contains(e.mousePosition);
                bool remove=over && e.mousePosition.x>=Inner-36;
                Box(0,y,Inner,row.height,over?Line:Ink);
                ui.Text(new Rect(8,y,162,row.height),weapon.Definition(dest.kind).name,GraphGuide.Hue(dest.kind),15,Face.Bold);
                ui.Text(new Rect(173,y,Inner-212,row.height),dest.Def.labels[i],Bone,15,Face.Body,1);
                ui.Text(new Rect(Inner-36,y,36,row.height),"×",remove?Alarm:Muted,21,Face.Bold,0);
                y+=PortHeight;
                if(!over || e.type!=EventType.MouseDown || e.button>1)continue;
                socket=null;
                if(remove || e.button==1){Before();dest.Link(i,0);Check();}
                else
                {
                    selected=inspecting=dest;
                    settingsScroll=PortY(dest,i)-LabelHeight;
                    FocusParameter(dest,i);
                }
                e.Use();
            }
        }
    }
    void Controls(Node n)
    {
        var d=n.Def;
        int outputs=Outputs(n);
        float content=SettingsHeight(n)+(n.links.Length+outputs)*PortHeight+
            (n.links.Length>0?LabelHeight:0)+(outputs>0?LabelHeight:0);
        float total=content+CollectReceivers(n);
        if(!Carrying && adjusting==0)Scroll(Details,total,ref settingsScroll);
        ui.BeginPanel(Details);
        float y=-settingsScroll;
        bool wired=false;
        for(int i=0;i<d.settings.Count;i++)
        {
            var setting=d.settings[i];
            bool input=Bound(n,i);
            ui.Text(new Rect(1,y,input?139:Inner,23),setting.title,input?Bone:Muted,17,Face.Bold);
            if(input && n.Operation(setting.input,draft.Input(n,setting.input))==Op.Set)
                ui.Text(new Rect(0,y+23,Inner,34),$"Без провода   {n.values[i]}",Muted,16,Face.Body,0);
            else
            {
                int delta=i==0 && n.kind==K.Scatter?25:i==0 && n.kind==K.Rotate?5:1;
                if(Button(new Rect(0,y+23,40,34),"−",n.values[i]>setting.min))
                {Before();n.values[i]=Mathf.Max(setting.min,n.values[i]-delta);Check();}
                Slider(n,i,y+23);
                if(Button(new Rect(Inner-40,y+23,40,34),"+",n.values[i]<setting.max))
                {Before();n.values[i]=Mathf.Min(setting.max,n.values[i]+delta);Check();}
            }
            if(input){OperationRow(n,i,y);wired=true;}
            y+=SettingHeight+(input?OperationHeight:0);
        }
        if(n.links.Length>0)ui.Code(new Rect(0,PortY(n,0)-LabelHeight-settingsScroll,Inner,LabelHeight),"ВХОДЫ",Muted,16);
        if(outputs>0)ui.Code(new Rect(0,PortY(n,-1)-LabelHeight-settingsScroll,Inner,LabelHeight),"ВЫХОДЫ",Muted,16);
        for(int i=0;i<n.links.Length;i++)PortRow(n,i);
        for(int i=0;i<outputs;i++)PortRow(n,-1-i);
        if(total>content)ReceiverList(n,content-settingsScroll);
        ui.EndPanel();
        ui.Paragraph(new Rect(Left,Floor-148,Inner,43),socket!=null?
            Sandbox?"Выберите карту слева или на поле. Все копии бесплатны.":"Выберите карту слева или на поле. Цена новой карты — 1 очко.":total>content?
            "Строка открывает получателя. × снимает одну связь, ПКМ по выходу — все.":wired?
            "«=» берёт число с провода. Остальные знаки применяют его к ползунку.":
            "Щёлкните по разъёму для подбора карт. ПКМ снимает связь.",Muted,16);
        if(d.weight>0 && Button(new Rect(Left,Floor-101,Inner,40),Sandbox?"Убрать с поля   ·   Del":"В стопку   ·   Del"))Return(n);
    }
}
