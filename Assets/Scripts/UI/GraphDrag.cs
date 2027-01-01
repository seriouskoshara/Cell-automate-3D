using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using Node=GunGraph.Node;
using static XenoKit;

// Захватываем только намерение. Изменяем очки и черновик после проверки места сброса.
internal sealed partial class GraphPanel
{
    Node drag,socket;
    int socketIndex,upgrade;
    K? held;
    bool shopping,moving,panning,wiring;
    Vector2 press,startPan;
    Rect offer;
    internal bool Carrying=>held.HasValue || drag!=null || upgrade!=0 || wiring;

    void BeginDrag(Vector2 start)
    {
        GUI.FocusControl(null);
        socket=null;
        press=start;
        moving=false;
    }
    void CancelDrag()
    {
        if(shopping && moving)market=true;
        held=null;drag=null;upgrade=0;
        panning=shopping=moving=wiring=false;
    }
    internal bool StartShop(K k)
    {
        if(!Sandbox && weapon.Points==0 || weapon.Requirement(k)!=null)return false;
        BeginDrag(Event.current.mousePosition);
        held=k;shopping=moving=true;
        if(BuilderTab.Contains(press))market=false;
        return true;
    }
    internal void Offer(K k,Rect button)
    {
        var e=Event.current;
        if(e.type!=EventType.MouseDown || e.button!=0 || !Over(button))return;
        BeginDrag(e.mousePosition);
        held=k;shopping=true;offer=button;e.Use();
    }
    internal bool Buy(K k)
    {
        if(Sandbox)
        {
            if(!Place(k,null))return false;
            Switch(false);
            return true;
        }
        if(!weapon.Buy(k)){Notify(weapon.Requirement(k)??"Не хватает очков",true);return false;}
        Check();stockQuery="";stockScroll=0;
        map.Sync();
        Notify(weapon.Definition(k).name+"    +1     ·     В стопке   "+Free(k));
        return true;
    }
    static Rect UpgradeArea(int id)=>id==1?new Rect(1052,65,191,34):new Rect(1252,65,240,34);
    void UpgradeButton(int id,string title)
    {
        var r=UpgradeArea(id);
        var e=Event.current;
        bool enabled=weapon.Points>0;
        if(enabled && e.type==EventType.MouseDown && e.button==0 && Over(r))
        {
            BeginDrag(e.mousePosition);upgrade=id;e.Use();
        }
        Button(r,title,enabled,upgrade==id);
    }
    void Upgrade(int id,int target)
    {
        if(id==1 && weapon.Expand(target))Notify($"Вместимость ствола {target+1} увеличена");
        if(id==2 && weapon.Grow())Notify($"Добавлен ствол {weapon.barrels.Count} с картой «Шар»");
        map.Sync();Check();
    }
    void HandleDrag()
    {
        var e=Event.current;
        var p=e.mousePosition;
        if(!Carrying && !panning)return;
        if(e.type==EventType.MouseDrag)
        {
            if(panning)pan=startPan+p-press;
            else if((press-p).sqrMagnitude>16)moving=true;
            if(moving && shopping && BuilderTab.Contains(p))market=false;
            e.Use();
        }
        if(e.rawType!=EventType.MouseUp)return;
        if(!panning)Drop(p);
        CancelDrag();
        e.Use();
    }
    void Drop(Vector2 p)
    {
        int destination=BarrelAt(p);
        if(upgrade!=0)
        {
            if(UpgradeArea(upgrade).Contains(p))Upgrade(upgrade,barrel);
            else if(moving && destination>=0)Upgrade(upgrade,destination);
            return;
        }
        if(wiring)
        {
            if(!moving)return;
            if(BoardPort(p,out var end,out int pin))
            {
                if(MatchesSocket(end,pin))Join(end,pin);
                else {socket=null;Notify("Нужны вход и выход одного типа",true);}
            }
            else if(At(p) is Node target)FinishWire(target);
            else if(Board.Contains(p))Notify("Слева выберите карту и нужный разъём");
            else socket=null;
            return;
        }
        K key=drag!=null?drag.kind:held.Value;
        if(!moving)
        {
            if(shopping){if(offer.Contains(p))Buy(key);}
            else {selected=drag;stack=held;settingsScroll=0;}
            return;
        }
        if(market && new Rect(0,Floor,Width,height-Floor).Contains(p) || !market && Deck.Contains(p))
        {
            if(drag!=null)Return(drag);
            else if(shopping){Buy(key);shopping=false;}
            return;
        }
        bool success=false;
        if(destination>=0)
        {
            if(drag==null || drag.Def.weight>0 && destination!=barrel)
                success=Place(key,null,shopping,destination,drag);
        }
        else if(!market)
        {
            bool explicitPort=SocketAt(p,out var port);
            if(!Board.Contains(p) && !explicitPort)return;
            var target=explicitPort?selected:At(p,drag);
            if(!explicitPort && BoardPort(p,out var card,out int slot))
            {target=card;port=slot;explicitPort=true;}
            if(target==drag && drag!=null)return;
            if(target!=null)
            {
                if(ChooseRoute(key,target,explicitPort,port))return;
                success=ApplyRoute(key,drag,shopping,target,routes[0]);
            }
            else if(drag==null)success=Place(key,ClampToBoard(World(p)),shopping);
            else Move(drag,drag.pos+(p-press)/zoom);
        }
        if(success){market=shopping=false;Notify($"{weapon.Definition(key).name}   ·   Ствол {barrel+1}");}
    }
    void Ghost()
    {
        if(!moving || !Carrying || wiring)return;
        var p=Event.current.mousePosition;
        var key=drag!=null?drag.kind:held.GetValueOrDefault();
        string text=upgrade==1?"Вес +1":upgrade==2?"Новый ствол":weapon.Definition(key).name;
        p.x=Mathf.Clamp(p.x,110,Width-110);
        p.y+=p.y>Floor-50?-43:43;
        ui.Card(new Rect(p.x-100,p.y-21,200,42),text,upgrade==0?GraphGuide.Hue(key):Signal,Bone,18,false,true);
    }

    // Неотрицательный номер — вход. Для выхода храним -1 - номер гнезда.
    bool CanAttach(K key,Node target)
    {
        for(int i=-target.Def.outputs.Length;i<target.links.Length;i++)
            if(Fits(key,target,i))return true;
        return false;
    }
    bool Fits(K k,Node node,int port)
    {
        var def=weapon.Definition(k);
        return port>=0?System.Array.IndexOf(def.outputs,node.Def.inputs[port])>=0:
            System.Array.IndexOf(def.inputs,node.Def.outputs[-port-1])>=0;
    }
    void Attach(Node n,Node target,int port,int counterpart=-1)
    {
        if(port>=0)
        {
            var type=target.Def.inputs[port];
            int old=target.links[port];
            int pass=System.Array.IndexOf(n.Def.inputs,type);
            // Вставляем в цепь только свободный выход. У общей карты старые
            // получатели должны сохранить и вход, и вычисляемое значение.
            if(old!=0 && draft.Find(old)!=n && n.Def.output==type && pass>=0 && n.links[pass]==0 &&
                !draft.nodes.Exists(other=>System.Array.IndexOf(other.links,n.id)>=0))n.Link(pass,old);
            Connect(target,port,n.Wire(counterpart>=0?counterpart:System.Array.IndexOf(n.Def.outputs,type)));
        }
        else
        {
            int source=target.Wire(-port-1);
            var type=target.Output(source);
            int input=System.Array.IndexOf(n.Def.inputs,type);
            if(counterpart>=0)input=counterpart;
            else for(int j=0;j<n.links.Length;j++)if(n.links[j]==0 && n.Def.inputs[j]==type){input=j;break;}
            // Сохраняем продолжение на первом выходе вставленной развилки.
            if(type==P.Signal && n.Def.output==type && draft.Next(n.id)==null)
                foreach(var other in draft.nodes)
                    for(int i=0;i<other.links.Length;i++)
                        if(other!=n && other.links[i]==source)other.Link(i,n.id);
            Connect(n,input,source);
        }
    }
    void Connect(Node dest,int input,int source)
    {
        if(source!=0 && !GunGraph.Shared(dest.Def.inputs[input]))
            foreach(var old in draft.nodes)for(int j=0;j<old.links.Length;j++)if(old.links[j]==source)old.Link(j,0);
        dest.Link(input,source);
        FocusParameter(dest,input);
    }
    bool Place(K k,Vector2? drop,bool buy=false,int destination=-1,Node transfer=null,Node pin=null,int port=0,int counterpart=-1)
    {
        if(!buy && transfer==null && !CanTake(k)){Notify("Все копии уже на оружии",true);return false;}
        int target=destination<0?barrel:destination;
        if(!Sandbox && Graph(target).Weight+weapon.Definition(k).weight>weapon.barrels[target].capacity)
        {Notify($"Ствол {target+1} перегружен. Снимите карту или увеличьте вместимость.",true);return false;}
        if(!Sandbox && buy && !Buy(k))return false;
        Before();
        if(transfer!=null)draft.Remove(transfer);
        if(target!=barrel)
        {
            Select(target);
            edits[target]=draft;
        }
        var n=draft.Add(k,0,0);
        if(transfer!=null)n.values=(int[])transfer.values.Clone();
        selected=n;stack=null;socket=null;
        if(pin!=null)Attach(n,pin,port,counterpart);
        if(drop.HasValue && Clear(n,drop.Value))n.pos=drop.Value;
        else {Arrange();FitBoard();}
        Check();return true;
    }
    void Return(Node n)
    {
        if(n==null || n.Def.weight==0)return;
        Before();draft.Remove(n);selected=null;stack=n.kind;socket=null;Check();
    }

    // По точному разъёму можно как тащить нить, так и соединять двумя щелчками.
    bool Compatible(Node n,out int port,out int count)
    {
        port=count=0;
        if(n==socket || socket==null)return false;
        if(socketIndex>=0)
        {
            for(int i=0;i<n.Def.outputs.Length;i++)
                if(n.Def.outputs[i]==socket.Def.inputs[socketIndex]){port=-1-i;count++;}
        }
        else
        {
            for(int i=0;i<n.links.Length;i++)
                if(n.Def.inputs[i]==socket.Def.outputs[-1-socketIndex]){port=i;count++;}
        }
        return count>0;
    }
    void FinishWire(Node target)
    {
        if(!Compatible(target,out int port,out int count)){Notify("Выберите разъём того же типа",true);return;}
        if(count==1)Join(target,port);
        else
        {
            selected=inspecting=target;
            int first=0;
            for(int i=0;i<target.links.Length;i++)if(MatchesSocket(target,i)){first=i;break;}
            settingsScroll=Mathf.Max(0,PortY(target,socketIndex<0?first:-1)-LabelHeight);
            Notify("Укажите нужный разъём справа");
        }
    }
    void Join(Node target,int port)
    {
        var dest=port>=0?target:socket;
        int input=port>=0?port:socketIndex;
        int source=port>=0?socket.Wire(-1-socketIndex):target.Wire(-1-port);
        if(DependsOn(port>=0?socket:target,dest))
        {socket=null;Notify("Эта связь замкнёт цепь",true);return;}
        socket=null;selected=target;until=0;
        if(dest.links[input]!=source)
        {
            if(dest.Def.inputs[input]==P.Signal && draft.Next(source)!=null)
            {
                Notify("Сигнал уже подключён. Для двух действий добавьте «Обе ветви»",true);
                return;
            }
            Before();Connect(dest,input,source);Arrange();FitBoard();Check();
        }
        else FocusParameter(dest,input);
    }
}
