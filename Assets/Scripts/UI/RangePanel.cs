using UnityEngine;
using static GunPaint;
using Target=WeaponRange.Target;
using Source=RangeCatalog.Source;

// Общий экран для мастерской забега, песочницы и прямого входа по F2.
internal sealed partial class DebrisRange
{
    enum Picker { None, Sample, Body, Coating, Round }
    Picker picker;
    int page,selectedPage,offset;
    bool Overlay=>picker!=Picker.None;
    static readonly string[] Tabs={"Моя сборка","Все эффекты","Обломки"};
    static readonly string[] Targets={"Манекен","Броня","Оболочка","Дерево","Вода","Камень","Житель","Стекло"};
    static readonly string[] Views={"3D","Сбоку","Сверху"};
    static readonly int[] Contraction={0,5,9};
    internal int contraction=2;
    float Shrink=>Contraction[contraction]*.01f;
    bool aiming,dragged;
    Vector2 press;
    internal bool Back()
    {
        if(!Overlay)return false;
        picker=Picker.None;
        return true;
    }

    static bool Key(float x,float y,float width,float height,string name,bool active=false,bool enabled=true,bool main=false)=>
        MenuControls.Key(new Rect(x,y,width,height),name,active,15,enabled,main);

    Target buildTarget=Target.Timber;
    void SelectTab(Tab next)
    {
        if(next==tab)
        {
            if(next==Tab.Effects)Pick(Picker.Sample);
            return;
        }
        if(tab==Tab.Build)buildTarget=targetMode;
        picker=Picker.None;
        aiming=paused=false;
        trigger=-1;
        load=repeat=stepWeapon=false;
        dirty=true;
        tab=next;
        if(tab==Tab.Debris){Replay(mode);return;}
        projection=View.Scene;
        closeUp=false;
        ResetView();
        if(tab==Tab.Effects)
        {
            targetMode=sample.target;
            Pick(Picker.Sample);
        }
        else targetMode=buildTarget;
        resetTarget=true;
    }

    internal void Draw(Rect area)
    {
        Box(area.x,area.y,area.width,area.height,Ink);
        XenoMenu.Backdrop(area);
        var original=GUI.matrix;
        float scale=Mathf.Min(area.width/1160,area.height/754);
        GUI.matrix=original*Matrix4x4.TRS(area.center-new Vector2(580,377)*scale,Quaternion.identity,Vector3.one*scale);
        try
        {
            for(int i=0;i<Tabs.Length;i++)
                if(Key(8+i*180,5,172,42,Tabs[i],(int)tab==i))SelectTab((Tab)i);
            Label(562,4,151,44,"Зазор волны",Soft,15);
            for(int i=0;i<Contraction.Length;i++)
                if(Key(716+i*76,5,70,42,Contraction[i]+"%",i==contraction))
                {contraction=i;dirty=true;}
            if(CanEdit && Key(958,5,193,42,"‹   К верстаку"))ReturnRequested=true;
            GUI.matrix*=Matrix4x4.Translate(new Vector3(0,53,0));
            if(tab==Tab.Debris)DrawDebris();
            else if(bench!=null)
            {
                bool enabled=GUI.enabled;
                GUI.enabled=enabled && !Overlay;
                try {DrawWeapon();}
                finally {GUI.enabled=enabled;}
                if(Overlay)Choose();
            }
        }
        finally {GUI.matrix=original;}
    }

    void Pick(Picker which){page=selectedPage;picker=which;offset=0;aiming=false;}
    string MaterialName(int id)=>id>0 && id<library.materials.Count?GunStep.MaterialName(library.materials[id].name):"Нет";
    string Ammo(GunRound r)=>MaterialName(GunMaterial.Resolve(r.body,library,registry));
    void DrawWeapon()
    {
        XenoMenu.Frame(new Rect(6,7,1148,686),Ice,71);
        for(int i=0;i<Targets.Length;i++)
            if(Key(24+i*139,22,133,40,Targets[i],(int)targetMode==i,
                enabled:bench.source!=Source.Touch || (Target)i is Target.Dummy or Target.Armor or Target.Resident))
            {targetMode=(Target)i;resetTarget=true;}
        var viewport=new Rect(26,96,800,500);
        DrawScene(viewport);
        var gun=bench.gun;
        bool demo=tab==Tab.Effects;
        bool sampleShot=bench.source!=Source.Player;
        bool ready=!resetTarget && !bench.pair && (sampleShot?bench.CanSample:gun.Remaining<=0 && gun.Recovery<=0);
        bool paired=gun.Manual;
        var life=bench.Life;
        string result=bench.source==Source.Touch?$"Покрытие  ·  {MaterialName(bench.Substance)}   {bench.ContactAmount:P1}   ·   Касаний {bench.ShotsFired}":
            gun.relic==GunRelic.Exchange?gun.LastSwapStatus:
            bench.Tissue is TissueBody t?$"Попаданий {bench.Hits}    Выбито {t.Removed}    Хватов {t.Hands}    Опор {t.Feet}    {bench.Injury}":
            life!=null?$"Цель  {life.HP:0.#} / {life.Max:0} HP   ·   Попаданий {bench.Hits}    {bench.Injury}":
            targetMode==Target.Hull?(bench.Breached?"Пробоина":$"Урон в центре  {bench.WallDamage} / 255"):
            bench.world.rangeBodies?$"Сжато {bench.world.rangeBodies.AbsorbedCount} клеток   ·   Шар {bench.world.rangeBodies.CompressedSize}":
            $"Выстрелов  {bench.ShotsFired}     Снарядов  {bench.shots.Count}     Частиц  {bench.particles.count}";
        if(bench.Nodes!=null)
        {
            string stats=$"Спусков  {bench.ShotsFired}    Касаний  {bench.shots.GraphContacts}    Взрывов  {bench.shots.GraphBlasts}    В полёте  {bench.shots.GraphCount}";
            if(bench.world.rangeBodies is { } bodies)
                stats+=$"    Сжатие  {bodies.AbsorbedCount} → {bodies.CompressedSize}";
            result=bench.Tissue!=null?stats+"\n"+result:
                stats+"    "+(life!=null?$"Цель  {life.HP:0.#} HP":$"Центр  {(bench.Breached?"открыт":bench.WallDamage+" / 255")}");
        }
        var issue=bench.Nodes?.lastIssue;
        Label(27,596,789,35,issue??result,issue!=null?Gold:Mint,bench.Nodes!=null && bench.Tissue!=null?13:15,true);
        if(Key(26,632,133,41,"Повторить",enabled:bench.ShotsFired>0))repeat=true;
        if(Key(166,632,129,41,paused?"Продолжить":"Пауза",paused))paused=!paused;
        if(Key(302,632,133,41,"Шаг  1/120 с"))stepWeapon=true;
        for(int i=0;i<Speeds.Length;i++)
            if(Key(446+i*75,632,68,41,Speeds[i]+"×",speed==i))speed=i;
        if(Key(747,632,79,41,"Сброс"))resetTarget=true;

        float x=850;
        if(bench.Nodes!=null)
        {
            var nodes=bench.Nodes;
            int next=nodes.Next;
            Label(x,91,280,32,"ПРОГРАММА СТВОЛА",Ice,14,true);
            Label(x,132,280,46,next<0?"Нет заряда":$"Ствол {next+1}  /  {nodes.barrels.Count}",Text,22,true);
            if(next>=0)
            {
                var p=nodes.barrels[next].program;
                Label(x,184,278,96,$"Траекторий   {p.count} × {p.ticks}\nСила на клетку   {p.power:0.##}\nВремя R   {p.seconds:0.00} с",Mint,16);
            }
            Label(x,278,280,68,nodes.Busy?"Идёт очередь":nodes.Reloading?$"Зарядка   {nodes.Remaining:0.00} с":$"Потрачено   {nodes.Pending}\nОбщая R   {nodes.Remaining:0.00} с",Gold,16,true);
            if(Key(x,366,278,51,"Выстрел",enabled:next>=0 && !nodes.Busy,main:true))RequestShot();
            if(Key(x,425,278,40,"R   Зарядить",enabled:nodes.Pending>0 && !nodes.Reloading))load=true;
        }
        else
        {
        var preview=gun.Preview(gun.Next);
        if(demo)
        {
            Label(x,91,280,25,"КАТАЛОГ  /  "+RangeCatalog.Titles[selectedPage].ToUpperInvariant(),Ice,13,true);
            if(Key(x,123,278,43,sample.label+"   ›",main:true))Pick(Picker.Sample);
            bool selectable=bench.source is not (Source.Rifle or Source.Pickup);
            if(Key(x,173,278,36,"Основа   ·   "+Ammo(preview.round),enabled:selectable))Pick(Picker.Body);
            if(Key(x,215,278,36,"Покрытие   ·   "+MaterialName(coating),enabled:!sampleShot))Pick(Picker.Coating);
            Label(x,257,280,66,sample.help??GunNames.Help(sample.shell),Soft,14);
        }
        else
        {
            Label(x,91,278,25,"СБОРКА С ВЕРСТАКА",Ice,14,true);
            int start=paired?0:gun.Next;
            for(int i=0;i<(paired?2:1);i++)
            {
                int slot=start+i;
                var r=gun.Preview(slot);
                var y=124+i*79;
                bool loaded=!gun.Manual || gun.HasRound(slot);
                XenoMenu.Card(new Rect(x,y,278,72),Panel,gun.Next==slot?Mint:Edge);
                Shell(x+10,y+18,gun.Appearance(r.round));
                string name=paired?(i==0?"Левый":"Правый"):$"Патрон {slot+1} / {gun.programs.Length}";
                Label(x+40,y+5,230,31,name+"  ·  "+Ammo(r.round),loaded?Text:Soft,15,true);
                Label(x+40,y+35,230,30,loaded?GunNames.Shell(r.round.payload)+"  ×"+r.Count:"Пусто",loaded?Mint:Soft,15);
            }
            if(!paired && Key(x,207,278,39,"Выбрать патрон   ›"))Pick(Picker.Round);
            Label(x,276,280,43,gun.volley?"Залп из всех стволов":GunNames.Trigger(preview.round),Gold,15,true);
        }

        string state=bench.pair?"Второй выстрел…":gun.Remaining>0?$"Перезарядка   {gun.Remaining:0.00} с":
            !sampleShot && gun.Manual && gun.Loaded==0?"Оба ствола пусты":$"Время   {bench.TimePassed:0.000} с";
        Label(x,324,280,36,state,Gold,16,true);
        if(sampleShot || !paired)
        {
            if(Key(x,366,278,51,sampleShot?"Показать эффект":"Выстрел",enabled:ready,main:true))RequestShot();
        }
        else
        {
            if(Key(x,366,135,51,"Левый",enabled:ready && (!gun.Manual || gun.HasRound(0)),main:true))RequestShot(Shotgun.Left);
            if(Key(x+143,366,135,51,"Правый",enabled:ready && (!gun.Manual || gun.HasRound(1)),main:true))RequestShot(Shotgun.Right);
        }
        if(!sampleShot)
        {
            if(Key(x,425,135,40,"Пара",enabled:ready && paired && (!gun.Manual || gun.Loaded==Shotgun.Both)))RequestShot(pair:true);
            if(Key(x+143,425,135,40,"R   Зарядить",enabled:gun.Manual?gun.Loaded!=Shotgun.Both:gun.Remaining<=0))load=true;
        }
        }
        for(int i=0;i<Views.Length;i++)
            if(Key(x+i*94,482,90,35,Views[i],i==(int)projection)){projection=(View)i;dirty=true;}
        if(Key(x,526,135,37,closeUp?"Вся сцена":"К цели",enabled:projection==View.Scene))
        {closeUp=!closeUp;ResetView();dirty=true;}
        if(Key(x+143,526,135,37,"Сброс вида"))
        {projection=View.Scene;closeUp=false;ResetView();dirty=true;}
        Label(x,574,284,100,bench.Nodes!=null?"ЛКМ по цели — выстрел. Тяните для поворота камеры. На срезе щелчок задаёт прицел.":projection!=View.Scene?
            "Щелчок задаёт прицел на срезе. Для обменника ПКМ задаёт вторую точку.":
            gun.relic==GunRelic.Exchange?"ЛКМ и ПКМ задают две точки. Нажмите «Пара» для обмена. Тяните для поворота камеры.":
            (sampleShot?"Щелчок запускает эффект.":paired?"ЛКМ и ПКМ стреляют из соответствующего ствола.":"Щелчок запускает следующий патрон.")+
            " Тяните для поворота камеры. Колесо меняет масштаб.",Soft,14);
    }

    void DrawScene(Rect r)
    {
        bool scene=projection==View.Scene,overhead=projection==View.Top;
        Rect picture=scene?r:new Rect(r.x,r.center.y-r.width/6,r.width,r.width/3);
        Box(r.x,r.y,r.width,r.height,Ink);
        if(Event.current.type==EventType.Repaint)
        {
            if(scene){if(view)GUI.DrawTexture(picture,view);}
            else GUI.DrawTexture(picture,bench.View(overhead));
            Cross(bench.aim,Mint);
            if(bench.gun.relic==GunRelic.Exchange)Cross(bench.secondAim,Gold);
        }
        void Cross(Vector3 point,Color color)
        {
            var p=scene && camera?camera.WorldToViewportPoint(point*Unit):
                new Vector3(point.x/96,(overhead?point.z:point.y)/32,1);
            if(p.z<=0 || p.x<0 || p.x>1 || p.y<0 || p.y>1)return;
            float x=picture.x+p.x*picture.width,y=picture.yMax-p.y*picture.height;
            Box(x-11,y-1,8,2,color);Box(x+3,y-1,8,2,color);
            Box(x-1,y-11,2,8,color);Box(x-1,y+3,2,8,color);
        }
        if(!GUI.enabled || resetTarget || !camera)return;
        var ev=Event.current;
        Vector2 mouse=ev.mousePosition;
        if(picture.Contains(mouse))
        {
            if(scene && ev.type==EventType.ScrollWheel)
            {
                magnification=Mathf.Clamp(magnification-ev.delta.y*.08f,.55f,4);
                dirty=true;
                ev.Use();
            }
            if(ev.type==EventType.MouseDown && ev.button<=(bench.Nodes==null?1:0))
            {press=mouse;aiming=true;dragged=false;ev.Use();}
        }
        if(!aiming)return;
        if(ev.type==EventType.MouseDrag && scene)
        {
            dragged|=(mouse-press).sqrMagnitude>16;
            if(dragged)
            {
                azimuth+=ev.delta.x*.55f;
                elevation=Mathf.Clamp(elevation+ev.delta.y*.38f,2,85);
                dirty=true;
            }
            ev.Use();
        }
        if(ev.rawType!=EventType.MouseUp)return;
        aiming=false;
        if(dragged || !picture.Contains(mouse))return;
        float u=(mouse.x-picture.x)/picture.width,v=(picture.yMax-mouse.y)/picture.height;
        bool exchange=bench.gun.relic==GunRelic.Exchange;
        if(!scene)bench.AimAt(u,v,overhead,exchange && ev.button==1);
        else
        {
            var ray=camera.ViewportPointToRay(new Vector3(u,v,0));
            Vector3 at=bench.aim;
            if(bench.Victim!=null && bench.Victim.Bounds.IntersectRay(ray,out float d))
                at=ray.GetPoint(d+.02f)/Unit;
            else
            {
                float plane=bench.Victim!=null?bench.Victim.Bounds.center.x/Unit:targetMode==Target.Pool?60.5f:66.5f;
                if(new Plane(Vector3.right,Vector3.right*(plane*Unit)).Raycast(ray,out var distance))
                {
                    Vector3 p=ray.GetPoint(distance)/Unit;
                    at=new Vector3(plane,Mathf.Clamp(p.y,3.5f,31.5f),Mathf.Clamp(p.z,.5f,31.5f));
                }
            }
            if(exchange && ev.button==1)bench.secondAim=at;
            else bench.aim=at;
            if(!exchange)RequestShot(ev.button==1?Shotgun.Right:Shotgun.Left);
        }
        dirty=true;
        ev.Use();
    }

    void Choose()
    {
        Box(0,0,1160,700,new Color(0,0,0,.8f));
        XenoMenu.Frame(new Rect(57,30,1046,635),Mint,70);
        bool effects=picker==Picker.Sample;
        string title=picker switch {Picker.Sample=>"Каталог эффектов",Picker.Body=>"Материал снаряда",
            Picker.Coating=>"Контактное покрытие",_=>"С какого патрона начать"};
        Label(85,39,770,50,title,Text,23,true);
        if(Key(948,47,126,37,"Закрыть")){Back();return;}
        if(effects)
            for(int i=0;i<RangeCatalog.Titles.Length;i++)
                if(Key(82+i*167,112,159,40,RangeCatalog.Titles[i],page==i))
                {page=i;offset=0;}
        var list=catalog.pages[page];
        int start=picker==Picker.Body?1:0;
        int count=effects?list.Count:picker==Picker.Round?build.programs.Length:
            Mathf.Min(registry.n,library.materials.Count)-start;
        const int length=21;
        int end=Mathf.Min(count,offset+length);
        for(int i=offset;i<end;i++)
        {
            int id=i+start;
            float x=82+(i-offset)%3*335,y=169+(i-offset)/3*59;
            bool active;
            string label;
            if(effects){label=list[i].label;active=list[i]==sample;}
            else if(picker==Picker.Round)
            {
                var r=build.Preview(i);
                label=$"{i+1}   ·   {Ammo(r.round)}   /   {GunNames.Shell(r.round.payload)}";
                active=i==first;
            }
            else
            {
                label=MaterialName(id);
                active=picker==Picker.Body?id==GunMaterial.Resolve(bench.gun.Preview(0).round.body,library,registry):id==coating;
            }
            if(!Key(x,y,321,49,label,active))continue;
            if(effects){selectedPage=page;SelectSample(list[i]);}
            else if(picker==Picker.Round)first=i;
            else if(picker==Picker.Body)basis=(byte)id;
            else coating=(byte)id;
            resetTarget=true;
            if(tab==Tab.Effects)RequestShot(pair:sample.Pair);
            Back();
            return;
        }
        if(Key(82,602,126,38,"‹   Назад",enabled:offset>0))offset-=length;
        Label(224,601,690,40,$"{offset+1}–{end} из {count}",Soft,15,false,TextAnchor.MiddleCenter);
        if(Key(948,602,126,38,"Далее   ›",enabled:end<count))offset+=length;
    }
}
