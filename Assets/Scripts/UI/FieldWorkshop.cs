using System;
using UnityEngine;
using static GunPaint;
using Draft = VillagePopulation.Draft;

// Окно забега. В песочнице остаётся полный редактор WeaponWorkshop.
internal sealed class FieldWorkshop
{
    readonly Draft draft;
    readonly Shotgun live;
    readonly FreeParticles particles;
    readonly MaterialLibrary library;
    readonly MaterialRegistry reg;
    readonly Texture2D atlas;
    static readonly string[] Tabs={"Патроны","Модули","Находки","Полигон","Артефакты"};
    static readonly string[] Parts={"Колодка","Дула","Прицел","Приклад","Особый паз"};
    static readonly GunCard[] Shells={GunCard.Deposit,GunCard.Open,GunCard.Blast,GunCard.Convert,
        GunCard.Spray,GunCard.Generator,GunCard.Displacer,GunCard.Absorber,GunCard.Compressor,
        GunCard.Replicator,GunCard.Reflector};
    static readonly string[] Rare={"Нет","Слепок","Зарубка","Развилка","Обменник"};
    static readonly string[] Help={
        "Установите одну особую деталь на колодку. Ищите их на улице и у заражённых.",
        "Первый выстрел по воде, песку или маслу копирует вещество во второй патрон. L очищает образец.",
        "Первое попадание оставляет метку. Удерживайте ПКМ при втором выстреле для доведения к метке.",
        "Укажите гнездо дула, которое выстрел пропустит. Повторный выбор отменяет пропуск.",
        "Два выстрела меняют местами участки мира. Радиус берётся по меньшему заряду. Взамен действий оболочек работает обмен. L сбрасывает первую отметку."
    };
    int tab,index,part=2,selected;
    bool confirm,accept,cancel;
    internal bool Confirming=>confirm;
    string notice="";
    int width, left, height;
    bool narrow;
    RunLoadout Build => draft.build;
    RunParts Owned => draft.parts;
    Shotgun Gun => draft.preview;

    internal FieldWorkshop(VillagePopulation population, Shotgun gun, FreeParticles fp,MaterialLibrary lib,MaterialRegistry registry)
    {
        live=gun;particles=fp;library=lib;reg=registry;
        draft=new Draft(population);
        atlas=Resources.Load<Texture2D>("TozBench");
        index=live.Next;
        selected=Mathf.Max(0,draft.Count-1);
    }

    internal void RequestClose()
    {
        if(confirm) { confirm=false;return; }
        if(draft.dirty) confirm=true;
        else cancel=true;
    }
    internal bool Finish()
    {
        if(cancel) return true;
        if(!accept) return false;
        accept=false;
        if(!draft.dirty || draft.Commit(live)) return true;
        notice="Состав сумки изменился. Закройте без сохранения.";
        confirm=false;
        return false;
    }
    internal void Reload()
    {
        if(tab==3 && !confirm) reload=true;
    }

    static bool Button(float x,float y,float w,float h,string title,bool active=false,bool enabled=true,bool main=false)
    {
        var rect=new Rect(x,y,w,h);
        bool over=enabled && rect.Contains(Event.current.mousePosition);
        bool clicked=enabled && GUI.Button(rect,GUIContent.none,GUIStyle.none);
        Box(x,y,w,h,active || main ? Gold : over ? Soft : Edge);
        Box(x+1,y+1,w-2,h-2,main ? Gold : active ? new Color32(68,57,38,255) : over ? Edge : Panel);
        Label(x+4,y+1,w-8,h-2,title,!enabled ? new Color32(137,157,154,255) : main ? Ink :
            active ? Gold : Text,15,main || active,TextAnchor.MiddleCenter);
        return clicked;
    }

    void Changed(string info="")
    {
        artifactShot=null;
        reset=true;
        draft.Refresh();
        notice=info;
    }

    internal void Draw(Rect area)
    {
        var matrix=GUI.matrix;
        var old=GUI.color;
        GUI.color=Color.white;
        Box(area.x,area.y,area.width,area.height,Ink);
        narrow=area.width<area.height*1.1f;
        width=narrow ? 704 : 1040;
        left=narrow ? width : 700;
        height=narrow ? 958 : 740;
        float scale=Mathf.Min(area.width/width,area.height/height);
        GUI.matrix=Matrix4x4.TRS(new Vector3(area.center.x-width*scale/2,area.center.y-height*scale/2,0),Quaternion.identity,Vector3.one*scale);
        try
        {
            Box(0,0,width,height,Ink);
            if(confirm)
            {
                int x=(width-620)/2,y=height/2-106;
                Box(x,y,620,212,Panel);
                Label(x+22,y+12,580,46,"Сохранить сборку?",Gold,23,true);
                Label(x+22,y+60,576,58,"Создание артефактов и расход осколков сохранятся вместе со сборкой. Отмена вернёт исходное состояние.",Text,16);
                if(Button(x+20,y+144,164,45,"Применить",main:true)) accept=true;
                if(Button(x+194,y+144,164,45,"Не сохранять")) cancel=true;
                if(Button(x+368,y+144,232,45,"Продолжить сборку")) confirm=false;
                return;
            }
            Box(0,0,width,62,Panel);
            Label(20,0,118,62,"ТОЗ-БМ",Gold,23,true);
            if(!narrow) Label(143,0,123,62,$"Осколки  {draft.Rack.shards}",Mint,15,true);
            float start=narrow ? 115 : 270;
            float w=(width-start-10)/Tabs.Length;
            for(int i=0;i<Tabs.Length;i++)
                if(Button(start+i*w,11,w-5,40,Tabs[i]+(i==2?" · "+draft.Count:""),tab==i))
                {
                    if(i==3 && tab!=3) reset=true;
                    tab=i;notice="";artifactShot=null;
                }
            if(tab<3) Diagram();
            switch(tab)
            {
                case 0: Cartridges();break;
                case 1: Modules();break;
                case 2: Loot();break;
                case 3: Range();break;
                case 4: Artifacts();break;
            }
            if(tab<3) Report();
            int y0=height-68;
            Box(0,y0,width,68,Panel);
            Label(18,y0+3,width-336,62,notice!="" ? notice : draft.dirty ?
                "Черновик  /  Назначения сохранятся до конца забега" : "Пауза   •   G / Esc  Закрыть",Soft,14);
            if(Button(width-314,y0+12,137,44,draft.dirty ? "Отмена" : "Закрыть")) cancel=true;
            if(Button(width-166,y0+12,148,44,"Применить",enabled:draft.dirty,main:draft.dirty)) accept=true;
        }
        finally { GUI.matrix=matrix;GUI.color=old; }
    }

    // В атласе 11 горизонтальных полос. Ружьё, семь накладок и три состояния мишени.
    void Layer(Rect area,int layer)
    {
        if(atlas && Event.current.type==EventType.Repaint)
            GUI.DrawTextureWithTexCoords(area,atlas,new Rect(0,(10-layer)/11f,1,1/11f));
    }

    void Diagram()
    {
        Box(0,62,width,239,new Color32(23,41,46,255));
        var grid=new Color(.65f,.85f,.81f,.08f);
        for(int x=0;x<width;x+=26) Box(x,62,1,239,grid);
        for(int y=68;y<301;y+=26) Box(0,y,width,1,grid);
        int size=Mathf.Min(width-12,878);
        var area=new Rect((width-size)/2,105,size,size*84/320f);
        Layer(area,0);
        if(Owned.Slots==3) Layer(area,1);
        if(Gun.scope) Layer(area,2);
        if(Gun.precision || Gun.damper) Layer(area,3);
        if(Gun.fastReload) Layer(area,4);
        var active=Gun.Preview(index);
        if(active.Count>1) Layer(area,5);
        if(active.round.trail!=BarrelBlock.Empty) Layer(area,6);
        if(Gun.Shield) Layer(area,7);
        void Pin(int i,float fraction,bool top,int reach)
        {
            float x=area.x+size*fraction;
            Box(x,top ? 106 : 254-reach,1,reach,Soft);
            if(Button(x-61,top ? 72 : 254,122,34,Parts[i],tab==1 && part==i))
            { if(i<2) EditNode((GunNode)i);else {tab=1;part=i;} notice=""; }
        }
        Pin(3,.14f,true,69);
        Pin(2,.50f,true,Gun.scope?12:37);
        Pin(0,.35f,false,39);
        Pin(1,.82f,false,61);
        Pin(4,.80f,true,40);
        if(Build.rare!=GunRelic.None)
            Label(area.x+size*.48f,245,155,48,Rare[(int)Build.rare],Mint,16,true,TextAnchor.MiddleCenter);
    }

    static string Card(GunCard c)=>GunNames.Shell(c);
    string Material(GunCard c)=>c switch
    {
        GunCard.Stone=>"Камень",GunCard.Water=>"Вода",GunCard.Oil=>"Масло",GunCard.Sand=>"Песок",
        _=>library.materials[GunMaterial.Resolve(c,library,reg)].name
    };

    void EditNode(GunNode n)
    {
        node=n;tab=4;artifact=-1;socket=0;branch=0;artifactShot=null;notice="";
    }

    void Cartridges()
    {
        Label(20,309,400,32,"ОСНОВА И ОБОЛОЧКА",Gold,16,true);
        Label(350,309,325,32,(Build.manual?"Ручная сборка":"Автосборка")+"    /    Далее в бою 0"+(live.Next+1),Soft,14,false,TextAnchor.MiddleRight);
        for(int i=0;i<2;i++)
        {
            var a=Gun.Preview(i);
            float x=20+i*335;
            if(Button(x,348,324,62,"",i==index))
            {index=i;artifactShot=null;notice="";}
            Shell(x+15,360,Gun.Appearance(a.round));
            Label(x+48,351,210,26,i==0?"01   Левый":"02   Правый",Text,16,true);
            Label(x+48,377,266,29,Material(a.round.body)+" · "+Card(a.round.payload),Soft,14);
            Label(x+254,351,55,26,"×"+a.Count,Gold,16,true,TextAnchor.MiddleRight);
        }
        void Pick(int x,string title,string current,Action<int> change)
        {
            Label(x,420,315,30,title,Soft,14,true);
            if(Button(x,455,44,43,"‹")) change(-1);
            if(Button(x+278,455,44,43,"›")) change(1);
            Label(x+46,455,231,43,current,Text,17,true,TextAnchor.MiddleCenter);
        }
        Pick(20,"МАТЕРИАЛ   /   "+Owned.bodies.Count,Material(Build.bases[index]),dir=>{
            int n=Owned.bodies.Count;
            Build.bases[index]=Owned.bodies[(Owned.bodies.IndexOf(Build.bases[index])+n+dir)%n];
            Build.manual=true;
            Changed();
        });
        Pick(355,"ОБОЛОЧКА   /   "+Array.FindAll(Shells,Owned.CanLoad).Length,Card(Build.shells[index]),dir=>{
            int n=Shells.Length, k=Array.IndexOf(Shells,Build.shells[index]);
            do k=(k+dir+n)%n; while(!Owned.CanLoad(Shells[k]));
            Build.SetShell(Owned,index,Shells[k]);
            Changed();
        });
        var round=Gun.Preview(index).round;
        Label(20,501,650,44,GunNames.Trigger(round)+"   /   "+GunNames.Help(round.payload),Mint,14);
        if(Button(20,552,322,44,"Колодка   →   комплекты")) EditNode(GunNode.Receiver);
        if(Button(355,552,322,44,"Дуло   →   порядок")) EditNode(GunNode.Barrel);
        if(Button(20,610,657,42,"Собрать пару для прорыва   /   "+(Owned.CanBreach ? "готова" : Owned.Missing)))
        {
            draft.BreachPair();
            Changed("Установлены уличные усилители. Остальные комплекты в коллекции.");
        }
    }

    void Modules()
    {
        for(int i=0;i<Parts.Length;i++)
            if(Button(20+i*133,326,128,40,Parts[i],part==i))
            {
                if(i<2) EditNode((GunNode)i);
                else part=i;
            }
        if(part==2 || part==3)
        {
            bool optics=part==2;
            var current=optics ? Build.scope : Build.stock;
            for(int i=0;i<3;i++)
            {
                var id=i==0 ? GunPart.None : optics ? (i==1 ? GunPart.Scope : GunPart.LongScope) :
                    i==1 ? GunPart.Stock : GunPart.Damper;
                string name=i==0 ? "Штатный" : optics ? (i==1 ? "Дальний" : "Оптика ×3") :
                    i==1 ? "Стабилизатор" : "Амортизатор";
                bool found=i==0 || Owned.Has(id);
                if(Button(20+i*221,391,214,44,found ? name : "◇  "+name,current==id,found))
                {
                    if(optics) Build.scope=id; else Build.stock=id;
                    Changed();
                }
            }
            Label(21,442,656,64,optics ?
                $"Сдвиг камеры ×{Gun.CameraPan:0}   /   Наведение {Gun.FocusTime:0.##} с. Дальний прицел даёт ×2, оптика ×3 требует больше времени." :
                "С плеча 1,2°. Стабилизатор даёт 0,2° стоя. Амортизатор даёт 0,8° в движении и гасит отдачу перед вторым выстрелом.",Soft);
            if(Button(20,526,322,43,"Ускоритель перелома",Build.fast,Owned.Has(GunPart.Reload)))
            { Build.fast=!Build.fast;Changed(); }
            if(Button(355,526,322,43,"Щит от обломков",Build.shield,Owned.Has(GunPart.Shield)))
            { Build.shield=!Build.shield;Changed(); }
            Label(20,583,655,68,"Пассивные детали   /   "+(Gun.coldGrip?"Цевьё   ":"")+(Gun.brace?"Упор   ":"")+
                (Gun.reserve?"Резерв   ":"")+(!Gun.coldGrip && !Gun.brace && !Gun.reserve?"нет":"")+
                "\nНедоступные детали можно найти в деревне и у противников.",Soft);
            return;
        }
        for(int i=0;i<Rare.Length;i++)
        {
            bool found=i==0 || Owned.Has(GunPart.Sample+i-1);
            if(Button(20+i*133,392,128,42,Rare[i],(int)Build.rare==i,found))
            { Build.rare=(GunRelic)i;Changed(); }
        }
        Label(20,447,648,70,Help[(int)Build.rare],Soft,16);
        if(Build.rare!=GunRelic.Fork) return;
        for(int side=0;side<2;side++)
        for(int j=0;j<3;j++)
        {
            bool active=Build.bypassRound==side && Build.bypassBlock==j;
            if(Button(20+j*221,524+side*53,214,43,(side==0?"Левое":"Правое")+"  /  пропуск "+(j+1),active))
            {
                Build.bypassRound=active ? -1 : side;
                Build.bypassBlock=active ? -1 : j;
                Changed();
            }
        }
    }

    void Loot()
    {
        int n=draft.Count;
        Label(20,318,656,36,"ДЕТАЛИ В СУМКЕ    /    "+n,Gold,16,true);
        if(n>0)
        {
            var item=draft.Item(selected);
            bool used=draft.choices[selected]!=0;
            if(Button(20,370,52,48,"‹",enabled:n>1)) selected=(selected+n-1)%n;
            if(Button(625,370,52,48,"›",enabled:n>1)) selected=(selected+1)%n;
            Label(83,370,530,48,$"{selected+1} / {n}     "+item.WeaponText,Text,18,true,TextAnchor.MiddleCenter);
            if(Button(20,435,322,44,used?"Вернуть в сумку":"Установить",used,used || draft.Allowed(selected,1)))
            {
                draft.Choose(selected,used ? 0 : 1);
                Changed();
            }
            if(Button(355,435,322,44,"Установить всё"))
            {
                for(int i=0;i<n;i++) draft.Choose(i,1);
                Changed();
            }
        }
        else Label(20,366,655,80,"Сумка пуста. Основы и оболочки ищите в «Патронах», комплекты — в «Артефактах».",Soft,16);
        Label(20,498,654,74,$"Материалов {Owned.bodies.Count}   /   Оболочек {Array.FindAll(Shells,Owned.CanLoad).Length-1}   /   Комплектов {draft.Rack.items.Count}\nКаждый погибший противник даёт один осколок для сборки.",Mint);
        if(Button(20,588,322,46,"Открыть артефакты")) EditNode(GunNode.Barrel);
        if(Button(355,588,322,46,"К патронам")) tab=0;
    }

    GunNode node=GunNode.Barrel;
    Shotgun.Shot artifactShot;
    int socket,artifact=-1,branch;
    bool details;
    string StepName(int id,int n)
    {
        var step=draft.Rack.Step(id,n);
        if(step.op is GunOp.Trail or GunOp.SideTrail or GunOp.Seek && (int)step.value>=library.materials.Count) return "След отсутствует";
        return step.Title(library);
    }

    void Artifacts()
    {
        var rack=draft.Rack;
        int sideWidth=(width-50)/2;
        int right=30+sideWidth;
        int perSlot=narrow ? 111 : 85;
        int floor=height-68;
        int Row(int slot)=>177+perSlot*slot;
        int total=0,number=0;
        for(int i=0;i<rack.items.Count;i++)
        {
            if(rack.items[i].node!=node) continue;
            total++;
            if(artifact<0 || rack.items[artifact].node!=node) artifact=i;
            if(artifact==i) number=total;
        }
        Label(20,68,sideWidth,36,"ПОРЯДОК СРАБАТЫВАНИЯ   ↓",Gold,15,true);
        Label(right,68,sideWidth,36,$"ОСКОЛКИ   {rack.shards}     /     1 ЗА ПРОТИВНИКА",Mint,15,true);
        for(int i=0;i<2;i++)
        {
            float w=(sideWidth-6)/2f;
            if(Button(20+i*(w+6),108,w,42,i==0?"01    Левый":"02    Правый",index==i))
            { index=i;branch=0;notice="";artifactShot=null; }
            if(Button(right+i*(w+6),108,w,42,i==0?"Колодка":"Дуло",(int)node==i))
            { node=(GunNode)i;artifact=-1;socket=0;notice="";return; }
        }
        for(int s=0;s<ArtifactRack.Slots;s++)
        {
            int id=rack.At(node,index,s);
            float y=Row(s);
            bool locked=node==GunNode.Receiver && s>=Owned.Slots;
            if(Button(20,y,sideWidth,perSlot-7,"",socket==s,!locked))
            {
                socket=s;
                if(id>=0) artifact=id;
                notice="";
            }
            Label(31,y+4,43,perSlot-16,$"0{s+1}",socket==s?Gold:Soft,18,true);
            if(id<0) Label(80,y+4,sideWidth-65,perSlot-16,locked?"Третье гнездо ищите на улице":"Свободно",Soft);
            else
            {
                Label(76,y+4,sideWidth-66,23,$"№{id+1}     "+(rack.Reversed(id)?"Оборот":"Лицевая сторона"),Mint,13,true);
                string path=StepName(id,0);
                for(int j=1;j<rack.items[id].Count;j++) path+="  →  "+StepName(id,j);
                Label(76,y+26,sideWidth-67,perSlot-37,path,Text,14);
            }
        }
        int controls=Row(3)+3;
        int installed=rack.At(node,index,socket);
        if(Button(20,controls,sideWidth*.62f,39,"Перевернуть",enabled:installed>=0))
        {
            Build.manual=true;
            rack.Flip(installed);
            artifact=installed;
            Changed("Порядок свойств обращён. Параметры пересчитаны.");
        }
        if(Button(26+sideWidth*.62f,controls,sideWidth*.38f-6,39,"Снять",enabled:installed>=0))
        {
            artifact=installed;
            Build.manual=true;
            rack.Put(node,index,socket,-1);
            Changed("Артефакт остался в коллекции.");
        }
        int bottom=controls+48;
        if(Button(right,177,sideWidth,43,"Создать   ·   1 осколок",enabled:rack.shards>=ArtifactRack.Cost,main:rack.shards>=ArtifactRack.Cost))
        {
            artifact=draft.CreateArtifact(node);
            notice="Комплект создан. Установите его в выбранное гнездо.";
            return;
        }
        if(total==0)
        {
            Label(right,234,sideWidth,118,"Для этого узла пока нет комплектов. Убивайте противников и тратьте осколки на случайные свойства. При отмене вернутся и осколки, и прежняя сборка.",Soft,16);
        }
        else
        {
            if(Button(right,232,44,37,"‹",enabled:total>1) || Button(right+sideWidth-44,232,44,37,"›",enabled:total>1))
            {
                int step=Event.current.mousePosition.x<right+sideWidth/2 ? -1 : 1;
                do artifact=(artifact+step+rack.items.Count)%rack.items.Count;
                while(rack.items[artifact].node!=node);
                return;
            }
            Label(right+45,230,sideWidth-90,40,$"№{artifact+1}     •     {number} / {total}",Gold,17,true,TextAnchor.MiddleCenter);
            var item=rack.items[artifact];
            for(int j=0;j<item.Count;j++)
            {
                int y=277+j*(narrow?44:31);
                Box(right,y,sideWidth,narrow?40:28,Panel);
                Label(right+12,y,sideWidth-24,narrow?40:28,$"{j+1}    {StepName(artifact,j)}",Text,15,true);
            }
            string where="В коллекции";
            bool mounted=false;
            for(int r=0;r<2;r++)
            for(int s=0;s<ArtifactRack.Slots;s++)
                if(rack.At(node,r,s)==artifact)
                { where=(r==0?"Слева":"Справа")+"   /   гнездо "+(s+1);mounted=true; }
            Label(right,controls-37,sideWidth,33,where,Soft,14);
            string action=mounted && installed>=0 ? "Поменять местами" : mounted ? "Перенести" : "Установить";
            bool available=node!=GunNode.Receiver || socket<Owned.Slots;
            if(Button(right,controls,sideWidth,39,installed==artifact ? "Установлен" : action+"   →   0"+(socket+1),
                enabled:available && installed!=artifact,main:available && installed!=artifact))
            {
                Build.manual=true;
                rack.Put(node,index,socket,artifact);
                Changed("Гнездо "+(socket+1)+"  •  №"+(artifact+1));
            }
        }
        Box(20,bottom,width-40,floor-bottom-12,Panel);
        var shot=artifactShot??=Gun.Build(index);
        branch=Mathf.Clamp(branch,0,shot.Count-1);
        if(Button(30,bottom+9,38,32,"‹",enabled:branch>0)) branch--;
        if(Button(205,bottom+9,38,32,"›",enabled:branch+1<shot.Count)) branch++;
        Label(70,bottom+7,134,36,$"Пуля {branch+1} / {shot.Count}",Gold,15,true,TextAnchor.MiddleCenter);
        var r0=shot.Branch(branch);
        var appearance=Gun.Appearance(r0);
        Box(254,bottom+15,18,18,appearance.edge);
        Box(257,bottom+18,12,12,appearance.Coated?appearance.coat:Ink);
        Box(259,bottom+20,8,8,appearance.core);
        if(Button(width-149,bottom+9,118,32,details ? "Следы" : "Свойства",details)) details=!details;
        Label(281,bottom+7,width-441,36,Material(r0.body)+"    /    "+
            (r0.payload==GunCard.Empty?"Прямой удар":Card(r0.payload))+
            ("  ·  "+GunNames.Trigger(r0)),Text,16,true);
        if(details)
        {
            Label(32,bottom+46,width-68,32,$"Скорость {r0.speed:0.#}   •   Масса {r0.Mass:0.##}   •   Прочность {r0.toughness:0.##}   •   Упругость {r0.elasticity:0.##}   •   Разброс {r0.spread:0.##}°",Text,14);
            string stage="";
            if(r0.onImpact!=null) foreach(var step in r0.onImpact) stage+=(stage=="" ? "При ударе " : " → ")+step.Title(library);
            Label(32,bottom+81,width-68,floor-bottom-102,$"Покрытие ×{r0.Coating:0.##}   •   Частота ×{r0.Rate:0.##}   •   Время ×{r0.Duration:0.##}   •   Пауза {r0.delay:0.###} с\n"+stage,Mint,14);
        }
        else if(r0.payload==GunCard.Open)
            Label(32,bottom+46,width-68,32,$"Сразу у дула   /   Объём {r0.volume:0.###}   /   Без таймера и следов полёта",Text);
        else
        {
            Label(32,bottom+46,width-68,32,$"Удар {r0.ImpactDamage:0.##} HP    •    Взрыв {r0.BlastDamage:0.##} HP    •    Радиус {r0.radius:0.###}    •    Объём {r0.volume:0.###}    •    Сила {r0.power:0.#}",Text);
            string traces="";
            int swatches=0;
            if(r0.trails!=null) foreach(var dose in r0.trails)
            {
                byte material=GunMaterial.Resolve(dose.type,library,reg);
                if(swatches<8 && r0.trigger!=GunCard.Immediate)
                {
                    Box(32+swatches*14,bottom+90,10,10,ShotAppearance.Neon(library.materials[material].color,Color.cyan));
                    swatches++;
                }
                traces+=(traces==""?"":"   +   ")+(dose.side?"↔ ":"")+library.materials[material].name+" ×"+dose.amount.ToString("0.#####");
            }
            Label(32+14*swatches,bottom+81,width-68-14*swatches,floor-bottom-102,r0.trigger==GunCard.Immediate ? "Выпуск у дула без следов полёта" :
                traces==""?"Без следов":($"Шаг {3/r0.Rate:0.##} кл.   /   "+traces),Mint,14);
        }
    }

    WeaponRange range;
    WeaponRange.Target rangeMode;
    bool paused,top,slow,fire,pair,reload,reset;
    static readonly string[] Targets={"Манекен","Броня","Оболочка","Дерево","Вода","Камень"};

    internal void Tick(float dt)
    {
        if(tab!=3 || confirm) return;
        if(reset || range==null)
        {
            Dispose();
            range=new WeaponRange(library,reg,Build,Owned,rangeMode);
            range.gun.SelectForRange(index);
            reset=false;
        }
        if(reload) {range.gun.Reload();range.pair=false;}
        if(fire || pair)
        {
            if(pair) range.gun.SelectForRange(0);
            range.pair=range.Shoot() && pair;
            paused=false;
        }
        fire=pair=reload=false;
        if(!paused) range.Tick(slow ? dt*.2f : dt);
    }
    internal void Dispose() { range?.Dispose();range=null; }

    void Range()
    {
        float w=(width-40)/5f;
        float itemWidth=(width-40)/Targets.Length;
        for(int i=0;i<Targets.Length;i++)
            if(Button(20+i*itemWidth,79,itemWidth-5,41,Targets[i],(int)rangeMode==i))
            {rangeMode=(WeaponRange.Target)i;reset=true;}
        if(range==null) return;
        float wide=width-40,high=wide/3;
        var rect=new Rect(20,136,wide,high);
        var gun=range.gun;
        bool exchange=gun.relic==GunRelic.Exchange;
        var ev=Event.current;
        if(ev.type==EventType.MouseDown && ev.button<=1 && rect.Contains(ev.mousePosition))
        {
            range.AimAt((ev.mousePosition.x-rect.x)/wide,(rect.yMax-ev.mousePosition.y)/high,top,exchange && ev.button==1);
            ev.Use();
        }
        if(ev.type==EventType.Repaint)
        {
            GUI.DrawTexture(rect,range.View(top));
            void Cross(Vector3 point,Color color)
            {
                float cx=rect.x+point.x*wide/96;
                float cy=rect.yMax-(top ? point.z : point.y)*high/32;
                Box(cx-11,cy-1,8,2,color);
                Box(cx+3,cy-1,8,2,color);
                Box(cx-1,cy-11,2,8,color);
                Box(cx-1,cy+3,2,8,color);
            }
            Cross(range.aim,Mint);
            if(exchange) Cross(range.secondAim,Gold);
        }
        int y=(int)rect.yMax+8;
        var life=range.Life;
        string result=exchange ? gun.LastSwapStatus : life!=null ? $"Цель   {life.HP:0.#} / {life.Max:0} HP   ·   Попаданий {range.Hits}" :
            rangeMode==WeaponRange.Target.Hull ? (range.Breached ? "Есть пробоина" : $"Повреждение в центре   {range.WallDamage} / 255") :
            range.world.rangeBodies ? $"Сжато {range.world.rangeBodies.AbsorbedCount} кл.   ·   В теле {range.world.rangeBodies.CompressedSize} кл." :
            rangeMode==WeaponRange.Target.Stone ? "Камень   /   толщина 20 клеток" : "Клеточная симуляция";
        Label(20,y,width*.58f,33,result,Mint,16,true);
        Label(width*.55f,y,width*.45f-20,33,$"{range.TimePassed:0.00} с    /    Пуль {range.shots.Count}    /    Частиц {range.particles.count}",Soft,14,false,TextAnchor.MiddleRight);
        y+=41;
        bool ready=gun.Remaining<=0 && gun.Recovery<=0 && !range.pair;
        string shot=gun.Remaining>0 ? $"Перелом {gun.Remaining:0.0} с" : "Выстрел   0"+(gun.Next+1);
        if(Button(20,y,w-5,46,shot,enabled:ready,main:ready)) fire=true;
        if(Button(20+w,y,w-5,46,"Пара",enabled:ready && gun.Next==0)) pair=true;
        if(Button(20+2*w,y,w-5,46,"L  Зарядить",enabled:gun.Remaining<=0)) reload=true;
        if(Button(20+3*w,y,w-5,46,"Сбросить")) reset=true;
        if(Button(20+4*w,y,w-5,46,top?"Вид сбоку":"Вид сверху")) top=!top;
        y+=55;
        if(Button(20,y,w-5,41,paused?"Продолжить":"Пауза",paused)) paused=!paused;
        if(Button(20+w,y,w-5,41,"×0,2",slow)) slow=!slow;
        if(Button(20+2*w,y,w-5,41,"Патроны")) tab=0;
        var next=gun.Preview(gun.Next);
        Label(20+3*w,y,2*w-7,41,Material(next.round.body)+"   /   "+Card(next.round.payload)+" ×"+next.Count,Text,14,true);
        Label(20,y+45,width-40,30,exchange ? "ЛКМ   первая точка   /   ПКМ   вторая точка   /   Пара   запуск обмена" :
            rangeMode==WeaponRange.Target.Stone ? "ЛКМ   прицел и срез стены   /   Красный   повреждение   /   Бирюзовый   тело" :
            "ЛКМ   навести прицел   /   Сбросить   восстановить мишень",Soft,14);
    }

    void Report()
    {
        int i=index;
        var a=Gun.Preview(i);
        var r=a.round;
        float e=Gun.ContactPreview(i).energy;
        int add=particles.HullDamage(e);
        string result=add>0 ? $"Попаданий в целую клетку · {Mathf.CeilToInt(255f/add)}" :
            particles.hull==0 ? "Оболочка недоступна" : $"Не хватает {particles.HullThreshold-e:0} ед.";
        int x=narrow?20:720,y=narrow?686:315;
        Box(x-10,y-4,narrow?684:320,narrow?197:352,Panel);
        Label(x+8,y+5,284,30,$"ПРОРЫВ HULL   /   ПАТРОН 0{i+1}",Soft,13,true);
        Label(x+8,y+40,286,42,$"{e:0} / {particles.HullThreshold:0}     "+(add>0?"Есть урон":"Нет урона"),add>0?Mint:Red,21,true);
        float ceiling=Mathf.Max(160,e,particles.HullThreshold*1.25f);
        Box(x+8,y+91,282,7,Edge);
        if(particles.hull!=0)
        {
            Box(x+8,y+91,282*e/ceiling,7,add>0?Mint:Red);
            Box(x+8+282*particles.HullThreshold/ceiling,y+87,2,15,Text);
        }
        Label(x+8,y+105,284,37,result,Soft,14);
        int sx=narrow ? x+341 : x+8,sy=narrow ? y+8 : y+146;
        Label(sx,sy,304,27,r.payload==GunCard.Exchange ? "Две отметки для обмена" :
            r.payload==GunCard.Open ? "Свободный выпуск у дула" :
            $"Удар {r.ImpactDamage:0.##} HP  /  пуля 1 из {a.Count}",Text,16,true);
        string amount=r.payload switch
        {
            GunCard.Compressor=>$"Захват {r.CompressionRadius:0.##} кл.   /   Ядро {r.volume:0.###}",
            GunCard.Absorber=>$"Сила {r.power:0.#}   /   До {Mathf.FloorToInt(16*r.volume)} клеток",
            GunCard.Exchange=>"Радиус по меньшему патрону",
            GunCard.Convert=>$"Объём {r.volume:0.###}   /   Без пробития",
            GunCard.Blast=>$"Взрыв до {r.BlastDamage:0.##} HP   /   Объём {r.volume:0.###}",
            _=>$"Сила {r.power:0.#}   /   Объём {r.volume:0.###}"
        };
        Label(sx,sy+28,310,25,amount,Soft);
        Label(sx,sy+54,305,25,r.payload==GunCard.Compressor ? $"Радиус тела до {r.radius:0.##} кл.   /   Сжатие 2 к 1" :
            $"Радиус {r.radius:0.##} кл.   /   {r.speed:0.#} кл/с",Soft);
        Label(sx,sy+80,305,25,$"Разброс {r.spread:0.0}°   /   Перелом {Gun.BaseReload:0.##} с",Soft);
        Label(sx,sy+107,293,33,Card(r.payload)+"    /    ×"+a.Count,Gold,13,true);
        if(Button(narrow?x+8:sx,narrow?y+145:sy+145,283,41,"Испытать патрон",main:true))
        {
            tab=3;reset=true;
            notice="";
        }
    }
}
