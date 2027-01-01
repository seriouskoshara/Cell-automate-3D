using System;
using System.Collections.Generic;
using UnityEngine;
using static GunPaint;
using static VillagePopulation;
using Pin=WeaponPreview.Pin;

// Ячейки ссылаются на коллекцию черновика. Сортировка не меняет номера пластин или гнёзд.
internal sealed partial class FieldWorkshop
{
    static readonly string[] filters={"Все","Колодка","Дула","Механизмы","Основы","Оболочки","Детали","Новые"};
    const int None=int.MinValue;
    sealed class Entry
    {
        internal int key,group;
        internal GunCard card;
        internal GunPart part;
        internal string title,body;
        internal bool Plate=>key>=0;
    }
    readonly List<Entry> entries=new(), visible=new();
    int selection=None,filter,scrollRow;
    string query="";
    bool dragging,byName,armed;
    Pin partFilter=Pin.None;
    Vector2 pressed;
    ArtifactRack Rack=>draft.Rack;
    Entry Selected=>entries.Find(e=>e.key==selection);
    void RebuildInventory()
    {
        entries.Clear();
        for(int id=Rack.items.Count-1;id>=0;id--)
        {
            var a=Rack.items[id];
            string text="";
            for(int j=0;j<a.Count;j++) text+=(j==0?"":"\n")+(j+1)+".  "+StepName(id,j);
            int g=(int)a.node+1;
            entries.Add(new Entry{key=id,group=g,title=(a.title??"Пластина")+"  №"+(id+1),body=text});
        }
        foreach(var c in Owned.bodies)
            entries.Add(new Entry{key=BodyKey(c),group=4,card=c,title=Material(c),body="Материал патрона"});
        foreach(var c in Shells)
            if(Owned.CanLoad(c))entries.Add(new Entry{key=ShellKey(c),group=5,card=c,title=Card(c),body=GunNames.Help(c)});
        foreach(var p in Owned.owned)
            if(RunParts.Shell(p)==GunCard.Empty)
                entries.Add(new Entry{key=PartKey(p),group=6,part=p,title=new Relic{fixedPart=p}.Title,
                    body=p==GunPart.Slot?"Открыто для обоих патронов":p>=GunPart.Sample && p<=GunPart.Exchange?
                        Help[1+(p-GunPart.Sample)]:p switch {
                        GunPart.Scope=>"Сдвиг камеры ×2. Время наведения 0,2 с.",
                        GunPart.LongScope=>"Сдвиг камеры ×3. Время наведения 0,32 с.",
                        GunPart.Stock=>"Разброс в неподвижной стойке снижается до 0,2°.",
                        GunPart.Damper=>"Разброс в движении 0,8°. Гасит отдачу перед вторым выстрелом.",
                        _=>"Сменная деталь ТОЗ-БМ"}});
        if(byName)entries.Sort((a,b)=>string.Compare(a.Plate?a.body:a.title,b.Plate?b.body:b.title,StringComparison.CurrentCulture));
    }

    bool Location(int id,out int side,out int slot)
    {
        side=slot=-1;
        var type=Rack.items[id].node;
        if(type==GunNode.Mechanism)return Rack.Mounted(id);
        for(int i=0;i<2;i++)for(int j=0;j<3;j++)
            if(Rack.At(type,i,j)==id){side=i;slot=j;return true;}
        return false;
    }
    bool Equipped(Entry e)=>e.group switch
    {
        4=>Build.bases[index]==e.card,5=>Build.shells[index]==e.card,
        6=>e.part==GunPart.Slot || Build.stock==e.part || Build.scope==e.part ||
            Build.rare!=GunRelic.None && (int)e.part==(int)GunPart.Sample+(int)Build.rare-1,
        _=>Location(e.key,out _,out _)
    };

    void Select(Entry e)
    {
        selection=e.key;
        draft.Seen(e.key);
        if(e.group>2)return;
        var target=Rack.items[e.key].node;
        if(node!=target){node=target;socket=0;}
    }
    void Use(Entry e,int target=-1)
    {
        if(e==null || e.part==GunPart.Slot)return;
        if(e.group<=2)
        {
            if(Rack.items[e.key].node!=node)return;
            if(target<0)target=socket;
            if(!draft.Mount(e.key,node,index,target))return;
            socket=target;
            armed=false;
        }
        else if(e.group==3)Rack.Toggle(e.key);
        else if(e.group==4){Build.bases[index]=e.card;Build.manual=true;}
        else if(e.group==5)Build.SetShell(Owned,index,e.card);
        else if(Equipped(e))
        {
            if(Build.scope==e.part)Build.scope=GunPart.None;
            else if(Build.stock==e.part)Build.stock=GunPart.None;
            else Build.rare=GunRelic.None;
        }
        else
        {
            if(e.part>=GunPart.Sample && e.part<=GunPart.Exchange)Build.rare=GunRelic.None;
            Build.Equip(e.part);
        }
        Changed(Equipped(e)?"Установлено   /   "+e.title:"Снято   /   "+e.title);
    }
    void Flip(Entry e)
    {
        if(e==null || !e.Plate)return;
        Rack.Flip(e.key);
        RebuildInventory();
        Changed("Пластина перевёрнута");
    }

    static Pin PartOf(GunPart part)=>part switch
    {
        GunPart.Stock or GunPart.Damper=>Pin.Stock,
        GunPart.Scope or GunPart.LongScope=>Pin.Optic,
        >=GunPart.Sample and <=GunPart.Exchange=>Pin.Special,
        _=>Pin.None
    };

    void Browse(int group,Pin part=Pin.None)
    {
        filter=group;
        partFilter=part;
        selection=None;
        dragging=armed=false;
        scrollRow=0;
        query=notice="";
        GUIUtility.keyboardControl=0;
        if(group is 1 or 2)
        {
            node=(GunNode)(group-1);
            socket=0;
            for(int i=0;i<(node==GunNode.Barrel?3:Owned.Slots);i++)
                if(Rack.At(node,index,i)<0){socket=i;break;}
        }
        foreach(var e in entries)
            if((group==6 && part!=Pin.None && PartOf(e.part)==part || group is 4 or 5 && e.group==group) &&
                Equipped(e)){selection=e.key;break;}
    }

    void SocketRow(Rect row,GunNode type,Vector2 pointer)
    {
        bool receiver=type==GunNode.Receiver;
        bool fork=!receiver && Build.rare==GunRelic.Fork;
        if(Button(row.x,row.y,105,row.height,receiver?"Колодка":"Дуло",filter==(int)type+1))
            Browse((int)type+1);
        float step=(row.width-108)/3;
        var ev=Event.current;
        for(int s=0;s<3;s++)
        {
            int id=Rack.At(type,index,s);
            bool open=!receiver || s<Owned.Slots;
            bool active=node==type && socket==s && (filter==(int)type+1 || Selected?.group<=2);
            var cell=new Rect(row.x+112+s*step,row.y,step-4,row.height);
            bool over=cell.Contains(pointer);
            bool compatible=open && type==node && Selected?.group<=2;
            if(dragging && over && ev.type==EventType.MouseUp && ev.button==0)
            {
                if(compatible)Use(Selected,s);
                else notice=open?"Пластина подходит к другому узлу.":"Для этого гнезда нужно расширение.";
                dragging=false;
                ev.Use();
            }
            int strip=fork?21:0;
            if(Button(cell.x,cell.y,cell.width,cell.height-strip,"",active || dragging && compatible,open))
            {
                if(armed && compatible && selection!=id)Use(Selected,s);
                else
                {
                    Browse((int)type+1);
                    socket=s;
                    if(id>=0)Select(entries.Find(a=>a.key==id));
                }
            }
            var tint=!open?Soft:active?Gold:id<0?Soft:Mint;
            Label(cell.x+9,cell.y+2,cell.width-16,21,"0"+(s+1)+(id<0?"":"    ·    №"+(id+1)+(Rack.Reversed(id)?"   оборот":"")),tint,12,true);
            var text=id>=0?StepName(id,0)+(Rack.items[id].Count>1?"   +"+(Rack.items[id].Count-1):""):
                open?"Свободно  +":"Нужно расширение";
            Label(cell.x+9,cell.y+21,cell.width-14,cell.height-23-strip,text,open?Text:Soft,narrow || fork?12:14,true);
            if(!fork)continue;
            bool skip=Build.bypassRound==index && Build.bypassBlock==s;
            if(MenuControls.Key(new Rect(cell.x,cell.yMax-strip,cell.width,strip),skip?"Пропуск включён":"Пропустить",skip,12))
            {
                Build.bypassRound=skip?-1:index;
                Build.bypassBlock=skip?-1:s;
                Changed();
            }
        }
    }

    void Inventory(Vector2 pointer)
    {
        var ev=Event.current;
        float x=narrow?16:708,y=narrow?561:74;
        float w=width-x-16,bottom=height-76;
        string heading=partFilter switch {Pin.Stock=>"Приклад",Pin.Optic=>"Прицел",Pin.Special=>"Особый паз",
            _=>filter==1?"Пластины колодки":filter==2?"Пластины дула":"Инвентарь"};
        XenoMenu.Section(new Rect(x,y,w,34),heading,Gold);
        if(filter is 1 or 2 && Button(x+w-208,y,208,31,"Создать   ·   1 осколок",enabled:Rack.shards>=ArtifactRack.Cost))
        {
            int id=draft.CreateArtifact(node);
            byName=false;
            RebuildInventory();
            Browse((int)node+1);
            Select(entries.Find(e=>e.key==id));
            armed=true;
            Changed("Создана пластина №"+(id+1));
        }
        y+=41;
        float step=(w+4)/4;
        for(int i=0;i<filters.Length;i++)
        {
            string label=i==7 && draft.Unread>0?"Новые · "+draft.Unread:filters[i];
            if(MenuControls.Key(new Rect(x+i%4*step,y+i/4*35,step-4,31),label,filter==i,13))Browse(i);
        }
        y+=72;
        var search=new Rect(x,y,w-144,31);
        var next=GUI.TextField(search,query,36);
        if(query.Length==0)Label(x+9,y,search.width-14,30,"Название или свойство",Soft,13);
        if(next!=query){query=next;scrollRow=0;selection=None;armed=false;}
        if(MenuControls.Key(new Rect(x+w-139,y,139,31),byName?"По свойству":"По номеру"))
        {byName=!byName;RebuildInventory();scrollRow=0;}
        visible.Clear();
        foreach(var e in entries)
        {
            if(filter==7 ? !draft.IsNew(e.key) && selection!=e.key : filter!=0 && e.group!=filter)continue;
            if(partFilter!=Pin.None && PartOf(e.part)!=partFilter)continue;
            if(query.Length>0 && e.title.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)<0 &&
                e.body.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)<0)continue;
            visible.Add(e);
        }
        y+=39;
        int cols=narrow?6:4,rows=narrow?2:4;
        float cw=(w+4)/cols,ch=(bottom-y-174)/rows;
        int max=Math.Max(0,(visible.Count+cols-1)/cols-rows);
        if(ev.type==EventType.ScrollWheel && new Rect(x,y,w,rows*ch).Contains(pointer))
        {scrollRow+=Math.Sign(ev.delta.y);ev.Use();}
        scrollRow=Mathf.Clamp(scrollRow,0,max);
        Entry hover=null;
        for(int i=0;i<cols*rows;i++)
        {
            var r=new Rect(x+i%cols*cw,y+i/cols*ch,cw-4,ch-4);
            int at=scrollRow*cols+i;
            if(at>=visible.Count)break;
            var e=visible[at];
            bool over=r.Contains(pointer);
            if(over)
            {
                hover=e;
                if(ev.type==EventType.MouseDown && ev.button<=1)
                {
                    GUIUtility.keyboardControl=0;
                    Select(e);
                    armed=e.group<=2;
                    if(ev.button==1)Flip(e);
                    else if(ev.clickCount==2)Use(e);
                    else {pressed=pointer;dragging=armed;}
                    ev.Use();
                }
            }
            MenuControls.Face(r,e.key==selection,over);
            PlateImage(new Rect(r.x+4,r.y+4,r.width-8,r.height-9),e);
            if(draft.IsNew(e.key))Box(r.x+6,r.y+5,6,6,Gold);
            if(Equipped(e))Box(r.x+3,r.yMax-4,r.width-6,3,Mint);
        }
        if(visible.Count==0)
        {
            string hint=query!=""?"Совпадений нет":filter==7?"Новых предметов нет":
                partFilter==Pin.Special?Help[0]:filter==1 || filter==2?"Нет пластин. Создайте пластину за осколок или найдите её в деревне.":
                "Подходящих предметов пока нет";
            Label(x+20,y,w-40,ch*rows,hint,Soft,16,false,TextAnchor.MiddleCenter);
        }
        y=bottom-171;
        var current=Selected;
        var info=dragging?current:hover??current;
        XenoMenu.Card(new Rect(x,y,w,124),Panel,Edge);
        if(max>0)
        {
            if(MenuControls.Key(new Rect(x+w-76,y+6,32,28),"↑",enabled:scrollRow>0))scrollRow--;
            if(MenuControls.Key(new Rect(x+w-39,y+6,32,28),"↓",enabled:scrollRow<max))scrollRow++;
        }
        if(info==null)
        {
            Label(x+12,y+5,w-96,30,$"Предметов   {visible.Count}",Mint,16,true);
            Label(x+12,y+39,w-24,75,filter==0?"Выберите узел на ружье. В разделах «Колодка» и «Дула» можно создать пластину за осколок. Золотая метка — новая находка, бирюзовая — установленный предмет.":
                filter is 1 or 2?"Перетащите пластину в гнездо или выберите её и нажмите на гнездо. ПКМ меняет порядок свойств.":
                "Наведите курсор на предмет, чтобы узнать его свойства. Двойной щелчок устанавливает предмет.",Soft,14);
        }
        else
        {
            string where=Equipped(info)?"Установлено":filters[info.group];
            if(info.group<=2 && Location(info.key,out int side,out int slot))
                where=(side==0?"Левый":"Правый")+"  ·  "+(slot+1);
            if(info.Plate && Rack.Reversed(info.key))where+="  ·  оборот";
            Label(x+12,y+2,w-96,34,info.title+"    /    "+where,Mint,14,true);
            Label(x+12,y+36,w-24,83,info.body,Text,14);
        }
        y=bottom-40;
        bool equipped=current!=null && Equipped(current);
        bool inUse=equipped && (current.group is 4 or 5 || current.part==GunPart.Slot);
        bool mounted=current?.group<=2 && equipped;
        string action=inUse?"Выбрано":equipped && current.group is 3 or 6?"Снять":current?.group<=2?
            (index==0?"В левый":"В правый")+"  ·  "+(socket+1):"Установить";
        bool usable=current!=null && !inUse && !(mounted && Rack.At(node,index,socket)==selection);
        bool sockets=current?.group<=2;
        if(Button(x,y,sockets?w*.43f-4:w,40,action,enabled:usable,main:usable))Use(current);
        if(sockets && Button(x+w*.43f,y,w*.33f-4,40,"Перевернуть",enabled:Rack.items[selection].Count>1))Flip(current);
        if(sockets && Button(x+w*.76f,y,w*.24f,40,"Снять",enabled:mounted))
        {
            Location(selection,out int side,out int slot);
            if(draft.Mount(-1,node,side,slot))Changed("Пластина снята");
        }
        if(ev.rawType==EventType.MouseUp || ev.type==EventType.Ignore)dragging=false;
        if(dragging && (pointer-pressed).sqrMagnitude>16 && current!=null)
            PlateImage(new Rect(pointer.x-31,pointer.y-20,62,40),current);
    }

    readonly Texture2D inventoryAtlas=Resources.Load<Texture2D>("Inventory");
    void PlateImage(Rect rect,Entry e)
    {
        if(Event.current.type!=EventType.Repaint)return;
        bool compact=rect.width<70;
        float bottom=compact?0:16;
        void Sprite(Texture2D sheet,Rect uv,float aspect,Color tint)
        {
            float h=Mathf.Min(rect.height-bottom,rect.width/aspect);
            var old=GUI.color;
            GUI.color=tint;
            GUI.DrawTextureWithTexCoords(new Rect(rect.center.x-h*aspect*.5f,
                rect.center.y-(bottom+h)*.5f,h*aspect,h),sheet,uv);
            GUI.color=old;
        }
        bool icon=true;
        string title=e.title;
        if(e.Plate && inventoryAtlas)
        {
            Sprite(inventoryAtlas,Rack.Reversed(e.key)?new Rect(1,1,-1,-.5f):new Rect(0,.5f,1,.5f),40f/24,
                e.group==1?new Color(1,.83f,.62f):e.group==3?new Color(.74f,.79f,1):Color.white);
            title=Rack.items[e.key].title??(Rack.Step(e.key,0).op switch
            {
                GunOp.Reload=>"Ускоритель",GunOp.Shield=>"Щит",GunOp.Cold=>"Цевьё",
                GunOp.Brace=>"Упор",GunOp.Reserve=>"Резерв",
                GunOp.Stability=>$"Устойч. ×{Rack.Step(e.key,0).value:0.##}",
                _=>StepName(e.key,0)
            });
            if(title.Length>13)title=title.Substring(0,12)+"…";
            if(!compact)
            {
                Box(rect.xMax-27,rect.y,28,16,Ink);
                Label(rect.xMax-27,rect.y,28,16,(e.key+1).ToString(),Text,11,true,TextAnchor.MiddleCenter);
            }
        }
        else if(e.group==4 && inventoryAtlas)
        {
            int mat=GunMaterial.Resolve(e.card,library,reg);
            var color=library.materials[mat].color;
            color.a=Mathf.Max(.72f,color.a);
            Sprite(inventoryAtlas,new Rect(0,0,1,.5f),40f/24,color);
        }
        else
        {
            icon=false;
            if(e.part==GunPart.Exchange)title="Обменник";
        }
        if(!compact || !icon)
            Label(rect.x,icon?rect.yMax-bottom:rect.y,rect.width,icon?bottom:rect.height,title,
                icon?Soft:Text,icon?12:13,!icon,TextAnchor.MiddleCenter);
    }
}
