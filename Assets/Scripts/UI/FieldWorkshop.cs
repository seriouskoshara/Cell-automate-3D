using System;
using Pin=WeaponPreview.Pin;
using UnityEngine;
using static GunPaint;
using Draft = VillagePopulation.Draft;

// Окно забега. В песочнице остаётся полный редактор WeaponWorkshop.
internal sealed partial class FieldWorkshop
{
    readonly Draft draft;
    readonly GraphPanel runPanel;
    GraphPanel graph,sandboxPanel;
    readonly Shotgun live;
    readonly FreeParticles particles;
    readonly MaterialLibrary library;
    readonly MaterialRegistry reg;
    readonly WeaponPreview model;
    static readonly GunCard[] Shells={GunCard.Buckshot,GunCard.Deposit,GunCard.Open,GunCard.Blast,GunCard.Convert,
        GunCard.Spray,GunCard.Generator,GunCard.Displacer,GunCard.Absorber,GunCard.Compressor,
        GunCard.Replicator,GunCard.Reflector};
    static readonly string[] Help={
        "Установите одну особую деталь на колодку. Ищите их в деревне и у заражённых.",
        "Первый выстрел по воде, песку или маслу копирует вещество во второй патрон. Перезарядка очищает образец.",
        "Первое попадание оставляет метку. Удерживайте Q при втором выстреле для доведения к метке.",
        "Укажите гнездо дула, которое выстрел пропустит. Повторный выбор отменяет пропуск.",
        "Два выстрела меняют местами участки мира. Радиус берётся по меньшему заряду. Взамен действий оболочек работает обмен. L сбрасывает первую отметку."
    };
    int index;
    bool report;
    bool oldRange;
    internal bool CanOpenRange=>!Confirming && graph?.error==null;
    internal bool RangeRequested
    {
        get=>graph!=null?graph.range:oldRange;
        set{if(graph!=null)graph.range=value;else oldRange=value;}
    }
    bool confirm,accept,cancel;
    internal bool Confirming=>confirm || graph?.reviewImport==true || graph?.shelfOpen==true || graph?.ChoosingRoute==true;
    string notice="";
    int width,left,height;
    bool narrow;
    RunLoadout Build => draft.build;
    RunParts Owned => draft.parts;
    Shotgun Gun => draft.preview;

    internal FieldWorkshop(VillagePopulation population, Shotgun gun, FreeParticles fp,MaterialLibrary lib,MaterialRegistry registry,BlockModel weapon)
    {
        live=gun;particles=fp;library=lib;reg=registry;
        if(live.nodes!=null){graph=runPanel=new GraphPanel(live.nodes,lib);return;}
        draft=new Draft(population);
        model=new WeaponPreview(weapon,library,reg);
        index=live.Next;
        RebuildInventory();
    }

    internal bool Back()
    {
        if(graph!=null)return graph.Back();
        if(report)report=false;
        else return false;
        return true;
    }

    internal void RequestClose()
    {
        if(graph?.reviewImport==true || graph?.shelfOpen==true || graph?.ChoosingRoute==true){graph.Back();return;}
        if(confirm) { confirm=false;return; }
        if(runPanel?.dirty??draft.dirty)
        {
            if(runPanel!=null)graph=runPanel;
            confirm=true;
        }
        else cancel=true;
    }
    internal bool Finish()
    {
        if(cancel) return true;
        if(!accept) return false;
        accept=false;
        if(graph!=null)
        {
            confirm=false;
            return graph.Commit();
        }
        if(!draft.dirty || draft.Commit(live)) return true;
        notice="Инвентарь изменился. Закройте без сохранения.";
        confirm=false;
        return false;
    }
    internal void OpenRange(DebrisRange range)
    {
        RangeRequested=false;
        if(graph!=null){range.OpenGraph(live,graph.Snapshot());return;}
        dragging=false;
        var copy=Gun.RangeCopy(index);
        copy.handControl=live.handControl;
        copy.runDamage=live.runDamage;
        range.OpenWeapon(copy,index);
    }

    static bool Button(float x,float y,float w,float h,string title,bool active=false,bool enabled=true,bool main=false)
    {
        return MenuControls.Key(new Rect(x,y,w,h),title,active,15,enabled,main);
    }

    void Changed(string info="")
    {
        artifactShot=null;
        draft.Refresh();
        model.Invalidate();
        notice=info;
    }

    internal void Draw(Rect area,Vector2? inventoryPointer=null)
    {
        if(graph!=null && !confirm){DrawPrograms(area);return;}
        var matrix=GUI.matrix;
        var old=GUI.color;
        GUI.color=Color.white;
        XenoMenu.Backdrop(area);
        narrow=area.width<area.height*1.14f;
        width=narrow?704:1160;
        left=narrow?672:660;
        height=narrow && !report?1100:736;
        float scale=Mathf.Min(area.width/(width+12),area.height/(height+12));
        GUI.matrix=Matrix4x4.TRS(new Vector3(area.center.x-width*scale/2,area.center.y-height*scale/2,0),Quaternion.identity,Vector3.one*scale);
        try
        {
            if(confirm)
            {
                int x=(width-620)/2,y=height/2-106;
                XenoMenu.Frame(new Rect(x,y,620,212),Gold,60);
                XenoMenu.Title(x+22,y+6,580,"Сохранить сборку?",XenoMenu.Words.workshop,Gold);
                Label(x+22,y+60,576,58,graph!=null?graph.error??"Сохранятся программы всех изменённых стволов. Сделанные покупки останутся в любом случае.":"При применении сохранятся сборка и новые пластины. Если выйти без сохранения, осколки вернутся.",Text,16);
                if(Button(x+20,y+144,164,45,"Применить",enabled:graph?.error==null,main:true)) accept=true;
                if(Button(x+194,y+144,164,45,"Не сохранять")) cancel=true;
                if(Button(x+368,y+144,232,45,"Продолжить сборку")) confirm=false;
                return;
            }
            XenoMenu.Frame(new Rect(0,0,width,height),Copper,62);
            XenoMenu.Title(18,6,137,"ТОЗ-БМ",XenoMenu.Words.workshop,Copper);
            if(report){Report();return;}
            for(int i=0;i<2;i++)
            {
                float x=(narrow?119:161)+i*(narrow?164:222);
                float w=narrow?158:215;
                if(Button(x,9,w,44,"",index==i) && index!=i)
                {
                    index=i;
                    artifactShot=null;
                    branch=0;
                    notice="";
                    model.Invalidate();
                }
                Shell(x+10,12,Gun.Appearance(Gun.Preview(i).round));
                Label(x+36,9,w-40,44,i==0?"Левый  ·  ЛКМ":"Правый  ·  ПКМ",index==i?Gold:Text,15,true);
            }
            if(!narrow)Label(615,0,234,62,Build.manual?"Ручная сборка":"Автосборка",Soft);
            Label(width-(narrow?250:310),0,narrow?115:140,62,$"Осколки  {Rack.shards}",Mint,15,true,TextAnchor.MiddleCenter);
            if(Button(width-(narrow?132:166),10,narrow?116:150,42,"Полигон  ›"))
            {RangeRequested=true;dragging=false;notice="";GUIUtility.keyboardControl=0;}
            var pointer=inventoryPointer??Event.current.mousePosition;
            Assembly(pointer);
            Inventory(pointer);
            int y0=height-64;
            Box(1,y0,width-2,1,Edge);
            Label(18,y0,width-340,60,notice!=""?notice:draft.dirty?
                "Черновик   ·   Изменения ещё не применены":"ЛКМ по модели — поворот. Двойной щелчок — исходный вид.",Soft,14);
            if(Button(width-314,y0+10,137,42,draft.dirty?"Отмена":"Закрыть"))RequestClose();
            if(Button(width-166,y0+10,148,42,"Применить",enabled:draft.dirty,main:draft.dirty))accept=true;
        }
        finally { GUI.matrix=matrix;GUI.color=old; }
    }

    static string Card(GunCard c)=>GunNames.Shell(c);
    string Material(GunCard c)=>c switch
    {
        GunCard.Stone=>"Камень",GunCard.Water=>"Вода",GunCard.Oil=>"Масло",GunCard.Sand=>"Песок",
        _=>GunStep.MaterialName(library.materials[GunMaterial.Resolve(c,library,reg)].name)
    };

    void Assembly(Vector2 pointer)
    {
        int h=narrow?226:276;
        Pin active=filter switch {1=>Pin.Receiver,2=>Pin.Barrel,3=>Pin.Mechanism,6=>partFilter,_=>Pin.None};
        var pin=model.Draw(new Rect(16,74,left,h),Gun,index,active);
        if(pin!=Pin.None)
        {
            switch(pin)
            {
                case Pin.Receiver: Browse(1);break;
                case Pin.Barrel: Browse(2);break;
                case Pin.Mechanism: Browse(3);break;
                default: Browse(6,pin);break;
            }
        }
        int y=74+h+9;
        float half=(left-8)*.5f;
        if(Button(16,y,half,41,"Основа    /    "+Material(Build.bases[index])+"   ›",filter==4))Browse(4);
        if(Button(24+half,y,half,41,"Оболочка    /    "+Card(Build.shells[index])+"   ›",filter==5))Browse(5);
        y+=50;
        int stride=narrow?61:74;
        for(int i=0;i<2;i++)
            SocketRow(new Rect(16,y+i*stride,left,stride-6),(GunNode)i,pointer);
        y+=2*stride+3;
        float energy=Gun.ContactPreview(index).energy;
        int damage=particles.HullDamage(energy);
        var shot=Gun.Preview(index);
        var r=shot.round;
        var tint=damage>0?Mint:Gold;
        Label(17,y,327,25,$"Пробитие   {energy:0.#} / {particles.HullThreshold:0.#}",tint,17,true);
        XenoMenu.Meter(new Rect(17,y+31,264,6),energy/Mathf.Max(1,particles.HullThreshold),tint);
        if(Button(305,y,146,40,"Расчёт выстрела"))
        {report=true;dragging=false;GUIUtility.keyboardControl=0;}
        if(Button(459,y,left-443,40,"Пара для прорыва",enabled:Owned.CanBreach))
        {
            draft.BreachPair();
            Changed("Пара собрана. Снятые пластины вернулись в инвентарь.");
        }
        string hit=r.payload==GunCard.Open?"Выпуск у дула":r.payload==GunCard.Exchange?"Обмен областей":
            $"Удар {shot.Count} × {r.ImpactDamage:0.##} HP"+(r.BlastDamage>0?$"   +   Взрыв {r.BlastDamage:0.#} HP":"");
        Label(17,y+42,left,27,hit+"    ·    "+(Owned.CanBreach?damage>0?
            $"До пролома клетки {Mathf.CeilToInt(255f/damage)} попад.":"Порог пробития не достигнут":Owned.Missing),Soft,14);
    }

    GunNode node=GunNode.Barrel;
    Shotgun.Shot artifactShot;
    int socket,branch;
    string StepName(int id,int n)
    {
        var step=draft.Rack.Step(id,n);
        if(step.op is GunOp.Trail or GunOp.SideTrail or GunOp.Seek && (int)step.value>=library.materials.Count) return "След отсутствует";
        return step.Title(library);
    }

    void ShotReport(int bottom)
    {
        int floor=height-68;
        XenoMenu.Card(new Rect(20,bottom,width-40,floor-bottom-12),Panel,Edge);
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
        Label(281,bottom+7,width-316,36,Material(r0.body)+"    /    "+
            (r0.payload==GunCard.Empty?"Прямой удар":Card(r0.payload))+
            ("  ·  "+GunNames.Trigger(r0)),Text,16,true);
        float step=(width-60)/4f;
        void Value(int cell,string name,string value)
        {
            float x=32+cell%4*step,y=bottom+50+cell/4*58;
            Box(x,y,step-5,53,Tile);
            Label(x+10,y+2,step-20,20,name,Soft,13);
            Label(x+10,y+22,step-20,27,value,Text,17,true);
        }
        Value(0,"Удар",$"{r0.ImpactDamage:0.##} HP");
        Value(1,"Взрыв",$"{r0.BlastDamage:0.##} HP");
        Value(2,"Радиус",$"{r0.radius:0.###} кл.");
        Value(3,"Сила",$"{r0.power:0.#}");
        Value(4,"Скорость",$"{r0.speed:0.#} кл/с");
        Value(5,"Масса",$"{r0.Mass:0.##}");
        Value(6,"Объём",$"{r0.volume:0.###}");
        Value(7,"Разброс",$"{r0.spread:0.##}°");
        Label(32,bottom+165,width-64,26,$"Прочность {r0.toughness:0.##}    ·    Упругость {r0.elasticity:0.##}    ·    Покрытие ×{r0.Coating:0.##}    ·    Пауза {r0.delay:0.###} с",Text,14);
        Label(32,bottom+191,width-64,24,$"Частота ×{r0.Rate:0.##}    ·    Время ×{r0.Duration:0.##}",Soft,14);
        string traces="";
        int swatches=0;
        bool immediate=r0.payload==GunCard.Open || r0.trigger==GunCard.Immediate;
        if(!immediate && r0.trails!=null)foreach(var dose in r0.trails)
        {
            byte material=GunMaterial.Resolve(dose.type,library,reg);
            if(swatches<8)
            {
                Box(32+swatches*14,bottom+225,10,10,ShotAppearance.Neon(library.materials[material].color,Color.cyan));
                swatches++;
            }
            traces+=(traces==""?"":"   +   ")+(dose.side?"↔ ":"")+GunStep.MaterialName(library.materials[material].name)+" ×"+dose.amount.ToString("0.#####");
        }
        string note=immediate?"Выпуск у дула без следов полёта":
            traces==""?"Без следов":($"Шаг {3/r0.Rate:0.##} кл.   /   "+traces);
        if(r0.onImpact!=null)
        {
            note+="\nПри ударе";
            foreach(var effect in r0.onImpact)note+=" → "+effect.Title(library);
        }
        Label(32+14*swatches,bottom+216,width-64-14*swatches,floor-bottom-232,note,Mint,14,false,TextAnchor.UpperLeft);
    }

    void Report()
    {
        Label(155,0,width-350,62,index==0?"ЛЕВЫЙ СТВОЛ":"ПРАВЫЙ СТВОЛ",Gold,16,true);
        if(Button(width-185,10,166,42,"‹   К сборке"))report=false;
        var a=Gun.Preview(index);
        var r=a.round;
        var e=Gun.ContactPreview(index).energy;
        int add=particles.HullDamage(e);
        const int y=74;
        XenoMenu.Section(new Rect(24,y,width-48,36),"Действие патрона",Gold);
        Label(26,y+42,width-52,36,Material(r.body)+"   /   "+Card(r.payload)+"    ·    "+GunNames.Trigger(r),Text,20,true);
        Label(26,y+80,width-52,59,GunNames.Help(r.payload),Soft,16);
        string info=add>0?$"Попаданий для пролома клетки   {Mathf.CeilToInt(255f/add)}":
            particles.hull==0?"Оболочка недоступна":$"Не хватает {particles.HullThreshold-e:0.#} ед.";
        Label(26,y+142,width-52,35,$"Пробитие   {e:0.#} / {particles.HullThreshold:0.#}     ·     "+info,add>0?Mint:Gold,17,true);
        Label(26,y+179,width-52,32,$"Перезарядка {Gun.BaseReload:0.##} с     ·     Сдвиг камеры ×{Gun.CameraPan:0}     ·     Наведение {Gun.FocusTime:0.##} с",Text);
        var special=r.payload switch
        {
            GunCard.Compressor=>$"Захват {r.CompressionRadius:0.##} кл.   ·   Ядро {r.volume:0.###}   ·   Сжатие 2 к 1",
            GunCard.Absorber=>$"Предел поглощения   {Mathf.FloorToInt(16*r.volume)} клеток",
            GunCard.Exchange=>"Радиус по меньшему патрону",
            _=>$"Пуль за выстрел   {a.Count}"
        };
        Label(26,y+215,width-52,40,special,Mint,16);
        ShotReport(y+258);
        if(Button(width-215,height-59,195,43,"На полигон",main:true))
        {RangeRequested=true;report=false;}
    }

    internal void Dispose()
    {
        sandboxPanel?.RememberExperiment(live.nodes);
        sandboxPanel?.Dispose();
        runPanel?.Dispose();
        model?.Dispose();
    }
}
