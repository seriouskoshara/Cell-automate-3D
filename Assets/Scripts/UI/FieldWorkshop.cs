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
    static readonly string[] Tabs={"Патроны","Модули","Находки","Полигон"};
    static readonly string[] Parts={"Колодка","Стволы","Прицел","Приклад","Артефакт"};
    static readonly GunCard[] Cards={ GunCard.Power,GunCard.Blast,GunCard.Speed,GunCard.Deposit,GunCard.Timer,GunCard.Empty };
    static readonly string[] Rare={"Нет","Слепок","Зарубка","Развилка"};
    static readonly string[] Help={
        "Установите один редкий артефакт на колодку. Ищите их на улице и у заражённых.",
        "Первый выстрел по воде, песку или маслу копирует вещество во второй патрон. L очищает образец.",
        "Первое попадание оставляет метку. Удерживайте Shift при втором выстреле для доведения к метке.",
        "Один патрон пропускает указанный блок. Другой проходит все секции ствола."
    };
    int tab, index, slot=1, part, section, selected, target, damage;
    readonly BenchTarget dummy=new();
    bool mannequin;
    bool confirm,accept,cancel;
    string notice="", hit="";
    float available,flash;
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
        index=target=live.Next;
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
        if(tab!=3 || confirm || Time.unscaledTime<available) return;
        target=0;
        available=Time.unscaledTime+Gun.BaseReload;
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
        draft.Refresh();
        notice=info;
    }

    internal void Draw()
    {
        var matrix=GUI.matrix;
        var old=GUI.color;
        GUI.color=Color.white;
        Box(0,0,Screen.width,Screen.height,Ink);
        narrow=Screen.width<Screen.height*1.1f;
        width=narrow ? 704 : 1040;
        left=narrow ? width : 700;
        height=narrow ? 958 : 740;
        float scale=Mathf.Min((float)Screen.width/width,(float)Screen.height/height);
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-width*scale)/2,(Screen.height-height*scale)/2,0),Quaternion.identity,Vector3.one*scale);
        try
        {
            Box(0,0,width,height,Ink);
            if(confirm)
            {
                int x=(width-620)/2,y=height/2-106;
                Box(x,y,620,212,Panel);
                Label(x+22,y+12,580,46,"Сохранить сборку?",Gold,23,true);
                Label(x+22,y+60,576,58,"Назначение находок закрепится до конца забега. Установленные карты и сменные блоки можно будет переставить.",Text,16);
                if(Button(x+20,y+144,164,45,"Применить",main:true)) accept=true;
                if(Button(x+194,y+144,164,45,"Отменить")) cancel=true;
                if(Button(x+368,y+144,232,45,"Продолжить сборку")) confirm=false;
                return;
            }
            Box(0,0,width,62,Panel);
            Label(20,0,118,62,"ТОЗ-БМ",Gold,23,true);
            if(!narrow) Label(143,0,205,62,"ПОЛЕВАЯ МАСТЕРСКАЯ",Soft,13,true);
            float start=narrow ? 125 : 405;
            float w=(width-start-15)/4;
            for(int i=0;i<4;i++)
                if(Button(start+i*w,11,w-6,40,Tabs[i]+(i==2?" · "+draft.Count:""),tab==i))
                {
                    if(i==3 && tab!=3) target=index;
                    tab=i;notice="";
                }
            if(tab==3) Landscape(); else Diagram();
            switch(tab)
            {
                case 0: Cartridges();break;
                case 1: Modules();break;
                case 2: Loot();break;
                case 3: Range();break;
            }
            Report();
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
        if(Gun.precision) Layer(area,3);
        if(Gun.fastReload) Layer(area,4);
        if(Array.IndexOf(Gun.blocks,BarrelBlock.Split)>=0) Layer(area,5);
        if(Array.Exists(Gun.blocks,b=>(int)b<0)) Layer(area,6);
        if(Gun.Shield) Layer(area,7);
        void Pin(int i,float fraction,bool top,int reach)
        {
            float x=area.x+size*fraction;
            Box(x,top ? 106 : 254-reach,1,reach,Soft);
            if(Button(x-61,top ? 72 : 254,122,34,Parts[i],tab==1 && part==i))
            { tab=1;part=i;notice=""; }
        }
        Pin(3,.14f,true,69);
        Pin(2,.50f,true,Gun.scope?12:37);
        Pin(0,.35f,false,39);
        Pin(1,.82f,false,61);
        Pin(4,.80f,true,40);
        if(Build.rare!=GunRelic.None)
            Label(area.x+size*.48f,245,155,48,Rare[(int)Build.rare],Mint,16,true,TextAnchor.MiddleCenter);
    }

    static string Card(GunCard c) => c switch
    {
        GunCard.Power=>"Сила", GunCard.Blast=>"Взрыв", GunCard.Speed=>"Разгон",
        GunCard.Deposit=>"Создать", GunCard.Timer=>"Таймер", _=>"Пусто"
    };

    void Rounds(bool range)
    {
        Label(21,306,330,38,range ? "ПОЛИГОН   /   ОЧЕРЕДЬ" : "ОЧЕРЕДЬ ПАТРОНОВ",Text,17,true);
        Label(350,306,325,38,range ? "Прямой контакт  •  одно попадание" :
            (Build.manual ? "Ручная сборка" : "Автосборка")+"   /   Далее в бою 0"+(live.Next+1),Soft,14,false,TextAnchor.MiddleRight);
        for(int i=0;i<2;i++)
        {
            var a=Gun.Preview(i);
            float x=20+i*335;
            if(Button(x,348,324,62,"",i==(range ? target : index),!range || Time.unscaledTime>=available))
            {
                if(range) target=i; else index=i;
                notice="";
            }
            Shell(x+15,360,a.round.payload==GunCard.Blast);
            Label(x+48,351,210,26,i==0?"01   Левый":"02   Правый",Text,16,true);
            string body=Material(a.round.body);
            if(a.round.payload!=GunCard.Empty) body+=" · "+Card(a.round.payload);
            Label(x+48,377,208,29,body+(a.Count>1?" ×"+a.Count:""),Soft,14);
            Label(x+257,348,54,62,a.round.ContactEnergy.ToString("0"),Gold,21,true,TextAnchor.MiddleRight);
        }
    }

    string Material(GunCard c) => c switch
    {
        GunCard.Stone=>"Камень",GunCard.Water=>"Вода",GunCard.Oil=>"Масло",GunCard.Sand=>"Песок",
        _=>library.materials[GunMaterial.Resolve(c,library,reg)].name
    };

    static readonly GunCard[] Bodies={GunCard.Stone,GunCard.Water,GunCard.Oil,GunCard.Sand};
    void Cartridges()
    {
        Rounds(false);
        var row=Build.cards[index];
        slot=Mathf.Clamp(slot,1,Owned.Slots);
        if(Button(20,422,210,38,"Тело · "+Material(row[0])+"   ›"))
        {
            row[0]=Bodies[(Array.IndexOf(Bodies,row[0])+1)%Bodies.Length];
            Build.manual=true;
            Changed("Материал тела применяется только к этому патрону.");
        }
        byte fire=reg.surfaces.fire;
        if(Button(239,422,202,38,Build.effects[index]==0 ? "Покрытие · нет" : "Покрытие · огонь",Build.effects[index]!=0,fire!=0))
        {
            Build.effects[index]=Build.effects[index]==0 ? fire : (byte)0;
            Build.manual=true;Changed();
        }
        if(Button(450,422,229,38,"Собрать для прорыва"))
        {
            draft.BreachPair();
            notice=Owned.CanBreach ? "Пара собрана. Блоки сняты. Проверьте и примените." : Owned.Missing;
        }
        float step=668f/Owned.Slots;
        for(int j=1;j<=Owned.Slots;j++)
            if(Button(20+(j-1)*step,472,step-9,48,$"0{j}     {Card(row[j])}",slot==j))
            {slot=j;notice="";}
        for(int n=0;n<Cards.Length;n++)
        {
            var c=Cards[n];
            bool open=c switch
            {
                GunCard.Power=>Owned.power>0,
                GunCard.Blast=>Owned.Has(GunPart.Blast),
                GunCard.Timer=>Owned.Has(GunPart.Timer),
                _=>true
            };
            if(Button(20+n*111,532,104,39,Card(c),row[slot]==c,open) && row[slot]!=c)
            {
                if(Build.SetCard(Owned,index,slot,c)) Changed();
                else notice="Не хватает уровня силы. Снимите карту или установите ещё одну деталь.";
            }
        }
        bool invalid=Array.IndexOf(row,GunCard.Timer)>0 && Gun.Preview(index).round.trigger!=GunCard.Timer;
        string help=invalid ? "Поставьте после таймера взрыв или создание материала." : row[slot] switch
        {
            GunCard.Power=>"×1,5 к разрушению мира. Прямой урон по HP прежний.",
            GunCard.Blast=>"Взрыв удваивает энергию. Радиус 4 клетки, опасен для стрелка.",
            GunCard.Speed=>"Скорость +30%. Дальность задаёт прицел.",
            GunCard.Deposit=>"Оставляет материал тела в свободной клетке.",
            GunCard.Timer=>"Действие через 0,3 с. Ранний контакт отменяет таймер.",
            _=>"Выберите слот и карту. Сила и взрыв открываются через находки."
        };
        Label(21,577,656,42,help,invalid ? Red : Soft);
        Label(21,621,658,36,$"Сила {Owned.power}/3    •    Взрыв {(Owned.Has(GunPart.Blast)?"открыт":"закрыт")}    •    "+
            (Owned.CanBreach?"Комплект для прорыва есть":Owned.Missing),Owned.CanBreach ? Mint : Gold,14,true);
    }
    void Modules()
    {
        Label(20,309,660,38,Parts[part].ToUpperInvariant()+"    /    ОБА ПАТРОНА",Gold,17,true);
        void Choice(string a,string b,bool value,GunPart unlock,Action<bool> select,int y)
        {
            if(Button(20,y,325,45,a,!value)) { select(false);Changed(); }
            if(Button(354,y,325,45,b,value))
            {
                if(Owned.Has(unlock)) { select(true);Changed(); }
                else notice="Сначала установите находку в разделе «Находки».";
            }
        }
        switch(part)
        {
            case 0:
                Choice("Ручная · 1,6 с","Ускоритель · 0,75 с",Build.fast,GunPart.Reload,v=>Build.fast=v,359);
                Label(20,425,649,42,$"Два патрона    /    По {Owned.Slots} слота    /    Сила {Owned.power} из 3",Text,17,true);
                Label(20,475,646,120,"Перелом возвращает очередь к первому патрону."+
                    (Gun.coldGrip?"\nХолодное цевьё · обычный темп при горении.":"")+
                    (Gun.reserve?"\nЗапасной ход · после ранения −0,3 с раз в 8 с.":"")+
                    (Gun.brace?"\nУпор · при точном наведении толчки вдвое слабее.":""),Soft);
                break;
            case 1:
                Choice("Без щита","Щит от обломков",Build.shield,GunPart.Shield,v=>Build.shield=v,355);
                Label(20,408,658,36,"БЛОКИ   /   Порядок от колодки к срезу",Soft,14,true);
                for(int j=0;j<3;j++)
                    if(Button(20+222*j,450,215,48,$"{j+1}   {Block(Gun.blocks[j])}",section==j)) section=j;
                if(Button(20,510,165,42,"Снять")) Put(BarrelBlock.Empty);
                if(Button(194,510,186,42,"Деление ×4",enabled:Owned.Has(GunPart.Split))) Put(BarrelBlock.Split);
                if(Button(389,510,290,42,"След · сменить вещество",enabled:Owned.trails.Count>0))
                {
                    int old=Owned.trails.IndexOf((byte)-(int)Build.blocks[section]);
                    Put(GunMaterial.Trail(Owned.trails[(old+1)%Owned.trails.Count]));
                }
                Label(20,566,656,82,"Деление даёт четыре пули по четверти урона. След создаёт вещество через каждые три клетки. Используется последний след.",Soft);
                break;
            case 2:
                Choice("Охотничий · 110 кл.","Дальний · 220 кл.",Build.scope,GunPart.Scope,v=>Build.scope=v,359);
                Label(20,422,650,80,"Открытая мушка сразу наводится с Shift. Дальний прицел выходит на точную дугу через 0,2 с. Ищите его у домов охотников.",Soft);
                break;
            case 3:
                Choice("Орех · 1,2°","Стабилизатор · 0,2°",Build.stock,GunPart.Stock,v=>Build.stock=v,359);
                Label(20,422,650,80,"Остановитесь на 0,3 с для стабилизации. Дуга станет уже. В движении разброс вернётся к 1,2°. Ищите деталь у мастерских.",Soft);
                break;
            case 4:
                for(int i=0;i<4;i++)
                {
                    bool owned=i==0 || Owned.Has(i==1 ? GunPart.Sample : i==2 ? GunPart.Mark : GunPart.Fork);
                    if(Button(20+i*167,357,158,43,Rare[i],(int)Build.rare==i,owned))
                    {
                        Build.rare=(GunRelic)i;
                        Changed();
                    }
                }
                Label(20,412,650,70,Help[(int)Build.rare],Soft);
                if(Build.rare==GunRelic.Fork)
                {
                    Label(20,480,645,36,"КАКОЙ БЛОК ПРОПУСТИТЬ",Gold,14,true);
                    for(int i=0;i<3;i++)
                        if(Button(20+222*i,523,215,42,Block(Build.blocks[i]),Build.bypassBlock==i,
                            Build.blocks[i]!=BarrelBlock.Empty))
                        {
                            Build.bypassBlock=i;
                            if(Build.bypassRound<0) Build.bypassRound=1;
                            Changed();
                        }
                    if(Build.bypassBlock<0)
                        Label(20,583,650,38,"Сначала выберите непустую секцию ствола.",Soft);
                    else
                    {
                        for(int i=0;i<2;i++)
                            if(Button(20+222*i,580,215,42,i==0?"Обход · левый":"Обход · правый",Build.bypassRound==i))
                            {Build.bypassRound=i;Changed();}
                        if(Button(464,580,215,42,"Отключить обход")) {Build.bypassBlock=-1;Changed();}
                    }
                }
                else Label(20,499,650,90,"Слепок · за уличными деталями. Зарубка · заражённый с реакцией. Развилка · вторая ступень деления одной семьи.",Soft);
                break;
        }
    }

    string Block(BarrelBlock b) => b==BarrelBlock.Empty ? "Пусто" : b==BarrelBlock.Split ?
        "Деление ×4" : "След "+library.materials[GunMaterial.Resolve(b,library,reg)].name;
    void Put(BarrelBlock b)
    {
        int old=Array.IndexOf(Build.blocks,b);
        if(b!=BarrelBlock.Empty && old>=0) Build.blocks[old]=Build.blocks[section];
        Build.blocks[section]=b;
        Changed();
    }

    void Loot()
    {
        Label(20,313,640,35,"НАХОДКИ   /   ПРИМЕРКА",Text,17,true);
        if(draft.Count==0)
        {
            Label(20,378,639,95,"Сумка пуста. На главной улице лежат детали для прорыва. У заражённых и в домах можно найти улучшения.",Soft,17);
            Label(20,496,640,52,draft.HeroSummary,Mint);
            return;
        }
        if(Button(20,359,54,49,"‹",enabled:selected>0)) {selected--;notice="";}
        if(Button(624,359,54,49,"›",enabled:selected+1<draft.Count)) {selected++;notice="";}
        var item=draft.Item(selected);
        var chosen=draft.choices[selected];
        Label(80,359,538,49,$"{selected+1} / {draft.Count}     {item.Title}",Gold,19,true,TextAnchor.MiddleCenter);
        bool gun=draft.Allowed(selected,1),hero=draft.Allowed(selected,2);
        string name=item.WeaponText;
        if(item.Part==GunPart.Trail && item.substance!=0) name+=" · "+library.materials[item.substance].name;
        if(Button(20,421,326,76,"ТОЗ-БМ\n"+(gun ? name : "Уже открыто / предел"),chosen==1,gun))
            draft.Choose(selected,1);
        if(Button(354,421,325,76,"Герой\n"+(hero ? item.HeroText : item.WeaponOnly ? "Только для оружия" :
            item.kind==Mutation.Emitter ? "Нет покрытия" : "Достигнут предел"),chosen==2,hero))
            draft.Choose(selected,2);
        if(Button(20,510,326,41,"Оставить в сумке",chosen==0)) draft.Choose(selected,0);
        if(!gun && !hero && !item.WeaponOnly && Button(354,510,325,41,"Лечение · +10 HP",chosen==3,
            draft.Allowed(selected,3))) draft.Choose(selected,3);
        Label(20,560,656,42,draft.HeroSummary,Mint,15,true);
        int assigned=0;
        foreach(byte choice in draft.choices) if(choice!=0) assigned++;
        Label(20,609,656,50,$"После применения будет потрачено {assigned} из {draft.Count}. Нераспределённые находки останутся в сумке.",Soft);
    }

    void Landscape()
    {
        Layer(new Rect(0,62,width,238),damage==0?8:damage<255?9:10);
        if(mannequin)
        {
            float x=width*.795f;
            Box(x-4,117,43,43,Ink);
            Box(x,121,35,35,dummy.life.Dead ? Edge : Gold);
            Box(x-20,157,75,60,Ink);
            Box(x-15,162,65,50,dummy.armored ? Edge : Panel);
            Box(x+2,170,31,31,Red);
            Box(x+9,177,17,17,Text);
            Box(x+14,182,7,7,Red);
            Box(x+12,217,12,43,Ink);
            Box(x-11,257,58,8,Ink);
        }
        if(Time.unscaledTime<flash)
        {
            Box(width*.24f,154,width*.57f,3,Gold);
            Box(width*.802f,147,14,17,Text);
        }
    }

    void Range()
    {
        Rounds(true);
        if(Button(20,421,137,37,"Оболочка",!mannequin)) {mannequin=false;hit="";}
        if(Button(164,421,135,37,"Манекен",mannequin)) {mannequin=true;hit="";}
        if(mannequin && Button(306,421,144,37,"Броня 25%",dummy.armored))
        {
            dummy.Reset(!dummy.armored);
            hit="";
        }
        string status=mannequin ? $"{dummy.life.HP:0.##} / 100 HP" :
            damage==255 ? "Клетка разрушена" : $"Повреждение клетки    {damage} / 255";
        Label(320,418,358,43,status,Text,17,true,TextAnchor.MiddleRight);
        bool broken=mannequin ? dummy.life.Dead : damage==255;
        Box(20,469,658,9,Edge);
        Box(20,469,658*(mannequin ? dummy.life.HP/dummy.life.Max : damage/255f),9,Mint);
        bool ready=Time.unscaledTime>=available;
        if(Button(20,502,240,46,broken ? "Новая мишень" : ready ? "Выстрел  0"+(target+1) :
            $"Зарядка {available-Time.unscaledTime:0.0}",enabled:ready,main:ready))
        {
            if(broken) ResetTarget();
            else
            {
                var shot=Gun.Preview(target);
                float e=shot.round.ContactEnergy;
                if(mannequin) hit=dummy.Hit(shot.round,library,reg);
                else
                {
                    int add=Mathf.Min(255-damage,particles.HullDamage(e));
                    damage+=add;
                    hit=$"Патрон 0{target+1}   /   Энергия {e:0}   /   "+(add==0?"Нет урона":$"Повреждение +{add}");
                }
                flash=Time.unscaledTime+.12f;
                target=1-target;
                available=Time.unscaledTime+(target==0 ? Gun.BaseReload : .22f);
            }
        }
        if(Button(273,502,210,46,"L   Перезарядить",enabled:ready)) Reload();
        if(Button(496,502,183,46,"Сброс мишени")) ResetTarget();
        Label(20,555,655,38,hit,Gold,16,true);
        Label(20,597,655,61,mannequin ?
            "Одна пуля в упор. Броня уменьшает прямой урон. Учитывается мгновенный взрыв, без последующего горения и реакций в полёте." :
            "Один точный контакт по образцу оболочки. Остальные пули веера и соседние слои не учитываются. Испытания не меняют мир.",Soft);
    }

    void ResetTarget()
    {
        if(mannequin) dummy.Reset(dummy.armored);
        else damage=0;
        hit="";
    }

    void Report()
    {
        int i=tab==3 ? target : index;
        var a=Gun.Preview(i);
        var r=a.round;
        float e=r.ContactEnergy;
        int add=particles.HullDamage(e);
        string result=add>0 ? $"Попаданий в целую клетку · {Mathf.CeilToInt(255f/add)}" :
            particles.hull==0 ? "Оболочка недоступна" : $"Не хватает {particles.HullThreshold-e:0} ед.";
        int x=narrow?20:720,y=narrow?686:315;
        Box(x-10,y-4,narrow?684:320,narrow?197:352,Panel);
        Label(x+8,y+5,284,30,$"ОБОЛОЧКА   /   ПАТРОН 0{i+1}",Soft,13,true);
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
        Label(sx,sy,304,27,$"Прямой урон     {a.Count} × {r.ImpactDamage:0.##} HP",Text,16,true);
        Label(sx,sy+28,319,25,r.BlastDamage>0 ? $"Взрыв до {r.BlastDamage:0.##} HP   ·   "+(r.trigger==GunCard.Timer?"таймер":"контакт") : "Без взрыва",Soft);
        Label(sx,sy+54,305,25,$"Дальность {r.range:0} кл.   /   {r.speed:0.#} кл/с",Soft);
        Label(sx,sy+80,305,25,$"Разброс {r.spread:0.0}°   /   Перелом {Gun.BaseReload:0.##} с",Soft);
        string path="Ствол    1";
        Gun.Preview(i,(j,round,n)=>{
            if(j>=0 && Gun.blocks[j]!=BarrelBlock.Empty) path+="  ›  "+(Gun.bypassRound==i && j==Gun.bypassBlock ? "обход" :
                Gun.blocks[j]==BarrelBlock.Split ? n.ToString() : Block(Gun.blocks[j]));
        });
        Label(sx,sy+107,293,33,path=="Ствол    1" ? "Ствол  ·  без блоков" : path,Gold,13,true);
        if(Button(narrow?x+8:sx,narrow?y+145:sy+145,283,41,tab==3?"К патронам":"Испытать патрон",main:true))
        {
            if(tab==3) tab=0;
            else {tab=3;target=index;}
            notice="";
        }
    }
}
