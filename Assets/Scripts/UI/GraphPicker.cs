using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;
using Node=GunGraph.Node;
using static XenoKit;

internal sealed partial class GraphPanel
{
    string pickerQuery="";
    float pickerScroll;
    const int ChoiceHeight=65,GroupHeight=31;
    readonly List<(K kind,Node installed,int index,int group,float y)> choices=new();
    readonly HashSet<int> excluded=new();
    Rect PickerList=>new(16,Top+95,222,Deck.height-156);
    P SocketType=>socketIndex<0?socket.Def.outputs[-1-socketIndex]:socket.Def.inputs[socketIndex];

    // Убираем из списка узлы, соединение с которыми замкнёт граф.
    // При выборе входа это его потомки, при выборе выхода — предки.
    void ExcludeCycles()
    {
        excluded.Clear();
        excluded.Add(socket.id);
        bool changed;
        do
        {
            changed=false;
            foreach(var n in draft.nodes)
            foreach(int wire in n.links)
            {
                if(wire==0)continue;
                int source=GunGraph.Source(wire);
                if(socketIndex>=0?excluded.Contains(source):excluded.Contains(n.id))
                    changed|=excluded.Add(socketIndex>=0?n.id:source);
            }
        }while(changed);
    }

    float CollectChoices()
    {
        choices.Clear();
        ExcludeCycles();
        var type=SocketType;
        bool input=socketIndex>=0;
        var search=new GraphGuide.Query(pickerQuery);
        int group=-2;
        float y=0;
        // Сначала показываем готовые выходы в черновике. Для повторного
        // использования значения не нужно покупать вторую копию.
        foreach(var n in draft.nodes)if(!excluded.Contains(n.id))Add(n.kind,n,-1);
        int first=GraphGuide.FirstFamily(type);
        OfferFamily(first);
        for(int i=0;i<map.Categories.Length;i++)if(i!=first)OfferFamily(i);
        return y;

        void OfferFamily(int index)
        {
            foreach(var card in map.Categories[index].nodes)Add(card.key,null,index);
        }
        void Add(K k,Node placed,int family)
        {
            var d=weapon.Definition(k);
            var ports=input?d.outputs:d.inputs;
            if(System.Array.IndexOf(ports,type)<0 || search.Rank(k,d.name,null,!input)<0)return;
            for(int i=0;i<ports.Length;i++)
            {
                if(ports[i]!=type)continue;
                if(placed!=null)
                {
                    if(input && socket.links[socketIndex]==placed.Wire(i))continue;
                    if(!input && placed.links[i]==socket.Wire(-1-socketIndex))continue;
                    if(type==P.Signal && draft.Next(input?placed.Wire(i):socket.Wire(-1-socketIndex))!=null)continue;
                }
                if(group!=family){group=family;y+=GroupHeight;}
                choices.Add((k,placed,i,group,y));
                y+=ChoiceHeight;
            }
        }
    }

    void Picker()
    {
        bool input=socketIndex>=0;
        var type=SocketType;
        var list=PickerList;
        Color accent=input?GraphGuide.Hue(GraphGuide.FirstFamily(type)):GraphGuide.Hue(socket.kind);
        ui.Code(new Rect(16,Top+6,173,35),(input?"ВХОД":"ВЫХОД")+" · "+GunGraph.PortName(type).ToUpperInvariant(),accent,17);
        if(Button(new Rect(193,Top+7,32,31),"×")){ClosePicker();return;}
        if(Search(new Rect(16,Top+48,209,35),ref pickerQuery,"Поиск подходящих карт"))pickerScroll=0;
        float total=CollectChoices();
        Scroll(list,total,ref pickerScroll);
        ui.BeginPanel(list);
        int chosen=-1,previous=-2;
        int spare=weapon.barrels[barrel].capacity-draft.Weight;
        for(int a=0;a<choices.Count;a++)
        {
            var (k,n,i,group,top)=choices[a];
            float y=top-pickerScroll;
            var hue=GraphGuide.Hue(k);
            if(group!=previous)
            {
                previous=group;
                if(y>0 && y-GroupHeight<list.height)ui.Code(new Rect(0,y-GroupHeight,209,GroupHeight),
                    group<0?"НА ПОЛЕ":GunGraph.Families[group].ToUpperInvariant(),group<0?Bone:hue,16);
            }
            if(y+ChoiceHeight<0 || y>list.height)continue;
            var d=weapon.Definition(k);
            bool buy=n==null && !CanTake(k);
            bool heavy=!Sandbox && n==null && spare<d.weight;
            bool locked=buy && weapon.Requirement(k)!=null;
            bool enabled=!heavy && !locked && (!buy || weapon.Points>0);
            string action=n!=null?"Связать":locked?"Закрыто":heavy?"Лимит веса":!buy?"Взять":
                weapon.Points>0?"Купить · 1":"Нет очков";
            string role=input?d.names[i]:d.labels[i];
            string detail=n!=null?$"№{n.id} · {role}":$"{role} · вес {d.weight}";
            Box(0,y,209,60,Surface);
            Box(0,y,3,60,hue);
            ui.Text(new Rect(10,y,191,27),d.name,hue,17,Face.Bold);
            ui.Text(new Rect(10,y+27,96,28),detail,Muted,15);
            if(Button(new Rect(111,y+26,94,29),action,enabled))chosen=a;
        }
        if(choices.Count==0)ui.Text(new Rect(0,0,209,40),"Нет подходящих карт",Muted,16);
        ui.EndPanel();
        if(Button(new Rect(16,Floor-50,209,36),Sandbox?"Все карты":"Мои карты")){ClosePicker();return;}
        if(chosen<0)return;
        GUI.FocusControl(null);
        var choice=choices[chosen];
        if(choice.installed!=null)Join(choice.installed,input?-1-choice.index:choice.index);
        else Place(choice.kind,null,!CanTake(choice.kind),pin:socket,port:socketIndex,counterpart:choice.index);
    }

    void ClosePicker()
    {
        GUI.FocusControl(null);
        socket=null;
    }
}
