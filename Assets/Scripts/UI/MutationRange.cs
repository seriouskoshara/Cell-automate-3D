using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// The EditorWindow and the session tab own separate instances. The only input from
// the game is an immutable history + a newly built copy of the original look.
public sealed class MutationRange : IDisposable
{
    static readonly string[] bases={"М1","М2","М3","Ж1","Ж2","Ж3","Собака","Ворон"};
    static readonly Color panel=new(.092f,.127f,.144f), accent=new(.44f,.9f,.77f),gold=new(1,.77f,.38f);
    readonly GrowthView view=new(),reference=new();
    readonly GrowthArena arena=new();
    BlockModel source;
    readonly BlockModel rifle;
    int rounds=2;
    readonly BodyMaterials tissues;
    public MutationRange(BlockModel rifle=null,MaterialLibrary library=null)
    {
        this.rifle=rifle;
        tissues=library?library.BodySnapshot():BodyMaterials.Default;
    }
    GrowthBody current,before,after,basis;
    GrowthEvent signal;
    GrowthMotor motor;
    GrowthEffects effects;
    GrowthSeries series;
    readonly List<(GrowthBody body,int h,GrowthEvent signal,GrowthBody child,GrowthBody sibling)> timeline=new();
    int index=1,h=100,pick=2,part,layer,plane,error=-1,position,step,group=-1;
    string seed="777",subject="1",query="",info="";
    Vector2 scroll,partsScroll,pan;
    float yaw=164,pitch=5,zoom=1,time;
    bool play,physics,compare,compatible,catalogue,showRoles=true;
    enum GripPreview { Free, Tool, Rifle }
    GripPreview grip;
    bool imported,settings,chances;
    GrowthTuning tuning=new();
    int direction,angle,length,branches=1,control=-1,anchor,offsetX,offsetY;
    static readonly string[] directions={"Авто","Вперёд","Назад","Вверх","Вниз","Влево","Вправо"};
    readonly List<(GrowthBody body,int h,int generation,bool item)> family=new();
    int member,generation;
    bool item=true;
    bool wholeFamily,allPrograms,inheritDigits;
    int digits;
    GrowthFrames frames;
    GrowthScene scene;
    GrowthView performer,twin;
    bool paused;
    float sceneStart;
    float targetDistance=2;
    string trial="";
    GrowthArchive archive;
    Vector2 archiveList,archiveEvents;
    int selectedRecord;
    bool browsing;
    string archiveMessage;
    Task<GrowthBody> pending;
    int Seed=>int.TryParse(seed,out int s)?s:777;
    int discarded;
    int NextCycle=>discarded+position+1;
    int Actor=>int.TryParse(subject,out int s)?s:1;
    public bool Playing=>play || physics || pending!=null || series?.task?.IsCompleted==false ||
        scene!=null && (!paused || !frames.Complete);
    public void Dispose()
    {
        if(series!=null)series.cancel=true;
        pending=null;play=physics=false;
        StopScene();
        view.Dispose();reference.Dispose();arena.Dispose();
        ResidentModel.Release(source);source=null;
        timeline.Clear();
    }

    void Reset()
    {
        ResidentModel.Release(source);
        source=index<6?ResidentModel.Create(ResidentLook.Generate(Seed,Actor,(ResidentLook.Build)index,55)):
            AnimalModel.Create(index==6?Species.Dog:Species.Crow);
        tissues.Apply(source.library,index<6);
        imported=false;part=0;
        Init(new GrowthBody(source,index<6),100);
    }

    internal void Import(BlockModel original,GrowthBody body,int humanity,GrowthEvent replay=null)
    {
        ResidentModel.Release(source);
        source=original;imported=true;
        part=0;Init(body.Copy(),humanity);
        if(replay!=null){seed=replay.seed.ToString();subject=replay.actor.ToString();Start(replay.Copy());}
    }

    void Init(GrowthBody body,int humanity)
    {
        arena.roles.preferred=0;arena.roles.excluded.Clear();
        timeline.Clear();position=-1;discarded=0;basis=body;h=humanity;
        rounds=2;arena.Reset();family.Clear();member=generation=0;item=true;
        signal=null;before=body;after=body;pending=null;play=physics=false;
        Save(body,null);info="Основа загружена";
    }

    void Show(GrowthBody b)
    {
        current=b;step=b.tick;motor=GrowthMotor.Assess(b,roles:arena.roles);
        UpdateEffects();
    }
    void UpdateEffects()
    {
        arena.CancelAttack();
        bool tool=physics && grip==GripPreview.Tool;
        motor.Equip(current,null,tool,physics && grip==GripPreview.Rifle);
        effects=GrowthEffects.Read(current,motor,.25f,tool);
        motor.learning=effects.learning;
        arena.pace=effects.Speed;
    }
    void Save(GrowthBody b,GrowthEvent e)
    {
        StopScene();
        if(position+1<timeline.Count)timeline.RemoveRange(position+1,timeline.Count-position-1);
        timeline.Add((b,h,e,null,null));position++;
        if(timeline.Count>24){timeline.RemoveAt(0);position--;discarded++;}
        Show(b);
    }

    void Seek(int cursor)
    {
        StopScene();
        pending=null;play=physics=false;position=Mathf.Clamp(cursor,0,timeline.Count-1);
        var record=timeline[position];
        h=record.h;signal=record.signal;
        before=position>0?timeline[position-1].child??timeline[position-1].body:basis;
        after=record.body;Show(record.child??after);info=after.status;
    }
    void Start(GrowthEvent e)
    {
        if(!e.Rule.Allowed(current.human,e.before)){info="Недоступно этому виду при H = "+h;return;}
        if(!GrowthRun.HasTarget(current,e.Rule,e.part,e.before))
        {info=GrowthRun.Rejection(current,e.Rule,e.part,e.before);return;}
        if(e.recipe is "Graft" or "Merge" && string.IsNullOrEmpty(e.tissue))
        {
            int root=e.part;
            if(e.recipe=="Graft" && root==0)
                foreach(var n in current.nodes.Values)if(GrowthRun.HasTarget(current,e.Rule,n.id,e.before)){root=n.id;break;}
            var donor=current.human?ResidentModel.Create(ResidentLook.Generate(Seed,Actor+1,ResidentLook.Build.М3,55)):
                AnimalModel.Create(source.rig.animal);
            current.materials.Apply(donor.library,current.human);
            try{GrowthRun.Offer(e,new GrowthBody(donor,current.human),Actor+1,e.recipe=="Merge"?0:root);}
            finally{ResidentModel.Release(donor);}
            if(string.IsNullOrEmpty(e.tissue)){info="У донора нет этой части";return;}
            if(e.recipe=="Graft")e.part=root;
        }
        StopScene();
        var input=current;
        signal=e;before=input;physics=play=false;
        info="Расчёт · "+e.Rule.title;
        pending=Task.Run(()=>GrowthRun.Apply(input,e));
    }
    void Fire(bool random)
    {
        if(pending!=null)return;
        if(play){play=false;At(after.tick);}
        var r=GrowthCatalog.all[pick];
        GrowthError? chosen=error<0?null:(GrowthError)error;
        if(!random && chosen==GrowthError.Substitute && !GrowthRun.CanSubstitute(r.id))
        {info="Подмена ткани доступна для покровов, пластин и рёбер";return;}
        var e=random?GrowthRun.Draw(current,Seed,Actor,NextCycle,h,tuning,chosen):
            GrowthEvent.Signal(r.id,Seed,Actor,NextCycle,h,part,chosen,tuning);
        if(e==null){info="Нет подходящей части";return;}
        if(!random)
        {
            e.direction=direction;e.angle=angle;e.length=length;e.branches=branches;e.control=control;
            e.anchor=anchor;e.offsetX=offsetX;e.offsetY=offsetY;e.heritable=inheritDigits;e.digits=digits;
            e.forced=true;
        }
        else if(!e.divided && GrowthCatalog.Seed(Seed,Actor,NextCycle,9)%100<tuning.division)
        {e.divided=true;e.after=Mathf.Max(0,e.after-25);}
        Start(e);
    }

    void At(int t)
    {
        if(signal==null || pending!=null)return;
        step=Mathf.Clamp(t,0,after.tick);
        var preview=step==0?before:step==after.tick?after:GrowthRun.Apply(before,signal.Copy(),step);
        int keep=step;Show(preview);step=keep;
        if(step>=after.tick)
        {
            play=false;
            if(signal.divided)
            {
                if(timeline[position].child==null)Split();
                else Show(timeline[position].child);
            }
            if(CanShowScene && (signal.divided || signal.recipe!="Giant"))BeginScene();
        }
    }

    bool CanShowScene=>signal!=null && pending==null && step==after.tick &&
        (timeline[position].sibling!=null ||
         !signal.divided && (signal.recipe=="Giant" ||
            after.human && signal.Rule.kind is GrowthKind.Repair or GrowthKind.Regrow));

    void StopScene()
    {
        scene=null;
        frames?.Dispose();frames=null;
        performer?.Dispose();performer=null;
        twin?.Dispose();twin=null;
    }

    // The movie owns no mutation logic. Scrubbing only resamples poses of
    // the two immutable children produced by the original event.
    void BeginScene()
    {
        StopScene();
        scene=new GrowthScene(before,after,signal);
        sceneStart=signal.divided?GrowthScene.Formed:scene.repair || scene.giant?GrowthScene.SiteCut:GrowthScene.Formed-.35f;
        scene.Sample(sceneStart);
        paused=false;
        frames=new GrowthFrames(source,Task.Factory);
        frames.Add(after);
        performer=new GrowthView(true);
        if(signal.divided)
        {
            var pair=timeline[position];
            frames.Add(pair.child);frames.Add(pair.sibling);
            twin=new GrowthView(true);
        }
    }

    void AdvanceScene(float dt)
    {
        if(!frames.Complete){frames.Pump();return;}
        if(paused)return;
        float next=scene.time+Mathf.Min(.1f,dt);
        if(next>=scene.Duration)StopScene();
        else scene.Sample(next);
    }

    public void Tick(float dt)
    {
        if(pending!=null && pending.IsCompleted)
        {
            var done=pending;pending=null;
            if(done.IsFaulted){info=done.Exception.GetBaseException().Message;signal=null;return;}
            after=done.Result;
            if(after.tick==0){info=after.status;signal=null;return;}
            signal.tick=after.tick;signal.result=after.status;
            h=signal.after;Save(after,signal);
            info=after.status;
            At(0);play=true;
        }
        if(play && signal!=null)
        {
            time+=dt;
            if(time>.07f){time=0;At(step+Math.Max(1,after.tick/25));}
        }
        if(scene!=null && !browsing && !settings)AdvanceScene(dt);
        if(physics && !arena.paused)AdvanceMotion(Mathf.Min(dt,.1f)*arena.rate);
    }

    void AdvanceMotion(float dt)
    {
        while(dt>0)
        {
            float delta=Mathf.Min(dt,1/60f);
            dt-=delta;
            int previous=(int)(arena.input.time*4);
            arena.Advance(current,motor,source.rig,delta);
            if(arena.Attacking)continue;
            if(arena.motion.strikeTarget.HasValue || effects.AlternateStrike)
            {
                effects.DefaultStrike(motor);
                arena.motion.strikeTarget=null;
            }
            if(motor.controlChanged && (int)(arena.input.time*4)!=previous)Reassess();
        }
    }

    void Reassess()
    {
        motor=GrowthMotor.Reassess(current,motor,roles:arena.roles);
        UpdateEffects();
    }

    static void Fill(Rect r,Color color)
    {
        var old=GUI.color;GUI.color=color;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;
    }
    static void Text(Rect r,string value,int size=13,Color? c=null)
    {
        var style=new GUIStyle(GUI.skin.label){fontSize=size,alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip};
        style.normal.textColor=c??new Color(.86f,.91f,.92f);
        GUI.Label(r,value,style);
    }
    static bool Key(Rect r,string label,bool active=false)
    {
        Color old=GUI.backgroundColor;
        if(active)GUI.backgroundColor=accent;
        bool pressed=GUI.Button(r,label);
        GUI.backgroundColor=old;return pressed;
    }
    bool lowAttack;
    float targetHeight=1.8f,strikeDistance=5;
    Vector3 PreviewTarget=>new Vector3(0,targetHeight,strikeDistance)/(.25f*current.scale);
    void Balancer()
    {
        var t=arena.tuning;
        if(Key(new Rect(12,43,112,25),"Роли частей",showRoles)){showRoles=true;layer=10;}
        if(Key(new Rect(128,43,112,25),"Анимация",!showRoles))showRoles=false;
        float y=76;
        bool changed=false;
        void Section(string title)
        {
            Text(new Rect(12,y,228,24),title,14,accent);
            y+=28;
        }
        void Slider(string title,ref float value,float min,float max,bool metres=false)
        {
            Text(new Rect(12,y,170,21),title);
            Text(new Rect(185,y,55,21),metres?$"{value:F2} м":$"×{value:F2}",13,gold);
            float next=Mathf.Round(GUI.HorizontalSlider(new Rect(14,y+22,224,18),value,min,max)*20)/20;
            if(next!=value){value=next;changed=true;}
            y+=showRoles?39:34;
        }
        if(showRoles)
        {
            var r=arena.roles;
            Section("ВЫБОР ОПОР");
            Slider("Кисти и предплечья",ref r.hands,0,2);
            Slider("Другие отростки",ref r.limbs,0,2);
            string gripLabel=grip switch
            {
                GripPreview.Tool=>$"Инструмент   •   #{motor.hand}",
                GripPreview.Rifle=>$"Ружьё   •   #{motor.hand} + #{motor.supportHand}",
                _=>"Свободные руки"
            };
            if(Key(new Rect(12,y,228,24),gripLabel,grip!=GripPreview.Free))
            {
                grip=(GripPreview)(((int)grip+1)%3);
                changed=true;
            }
            y+=29;
            Section("ВЫБОР АТАКИ");
            Slider("Дальность",ref r.reach,0,2);
            Slider("Сила",ref r.force,0,2);
            Slider("Цена снятия с опоры",ref r.reserve,0,2);
            bool selected=current.nodes.TryGetValue(part,out var n) && current.Usable(part);
            Text(new Rect(12,y,230,23),selected?$"#{part}   {n.title}":"Выберите часть на модели",13,gold);
            y+=26;
            bool excluded=r.excluded.Contains(part);
            bool enabled=GUI.enabled;
            GUI.enabled=enabled && selected && (excluded || GrowthMotor.SupportEnd(current,n));
            if(Key(new Rect(12,y,228,24),excluded?"Разрешить опору":"Запретить опору",excluded))
            {
                if(excluded)r.excluded.Remove(part);else r.excluded.Add(part);
                changed=true;
            }
            y+=29;
            GUI.enabled=enabled && selected;
            if(Key(new Rect(12,y,142,24),"Удар этой частью",r.preferred!=0 && r.preferred==part))
            {r.preferred=part;changed=true;}
            GUI.enabled=enabled;
            if(Key(new Rect(158,y,82,24),"Авто",r.preferred==0)){r.preferred=0;changed=true;}
            y+=30;
            if(changed)Reassess();
            Text(new Rect(12,y,228,22),motor.attacker==0?"Нет доступной атаки":
                $"Удар #{motor.attacker}   {current.nodes[motor.attacker].title}",13,accent);
            y+=22;
            Text(new Rect(12,y,228,22),r.preferred!=0 && r.preferred!=motor.attacker?$"#{r.preferred} недоступна для удара":
                motor.attackSupport>0?$"Разгрузить опору #{motor.attackSupport}":motor.attacker>0?"Свободная атака":"",12);
            y+=24;
            Text(new Rect(12,y,228,22),motor.supports>0?"Опоры   "+string.Join(", ",motor.planted):"Нет доступных опор",12,accent);
            y+=24;
            Text(new Rect(12,y,228,22),$"{motor.Gait}   ×{motor.MoveFactor*effects.Speed:F2}   •   ! удар",12);
            y+=28;
        }
        else
        {
            Section("ОПОРЫ");
            Slider("Ширина постановки",ref arena.roles.spread,0,1.5f);
            Slider("Поджатие опор",ref arena.roles.stance,0,1.5f);
            if(changed)Reassess();
            Slider("Поиск по высоте",ref t.probe,0,2);
            Slider("Подъём стопы",ref t.lift,0,2);
            Slider("Сгиб под нагрузкой",ref t.flexion,0,1.5f);
            y+=5;
            Section("ШАГ И БЕГ");
            Slider("Длина шага",ref t.stride,.5f,1.5f);
            Slider("Скорость движения",ref t.speed,.25f,2);
            Slider("Свободный взмах",ref t.swing,0,1.5f);
            if(Key(new Rect(12,y,228,25),arena.run?"Повторить бег":"Повторить шаг"))
            {arena.Reset();arena.walking=true;}
            y+=35;
            Section("ВЫПАД");
            Slider("Длительность",ref t.duration,.5f,2);
            Slider("Амплитуда",ref t.amplitude,0,1);
            Slider("Высота цели",ref targetHeight,.25f,4,true);
            Slider("Дистанция",ref strikeDistance,.5f,12,true);
            if(Key(new Rect(12,y,109,25),"По цели",lowAttack))lowAttack=!lowAttack;
            if(Key(new Rect(125,y,115,25),$"Удар  {.72f*t.duration:F2} с"))PreviewAttack();
            y+=31;
        }
        if(Key(new Rect(12,y,228,25),"Сбросить настройки"))
        {
            grip=GripPreview.Free;
            lowAttack=false;targetHeight=1.8f;strikeDistance=5;
            arena.tuning=new GrowthArena.Tuning();arena.roles=new GrowthMotor.Roles();
            arena.Reset();Reassess();
        }
        Text(new Rect(12,y+30,230,22),"Только для предпросмотра",12,gold);
    }

    void PreviewAttack()
    {
        arena.CancelAttack();
        if(motor.attacker==0){arena.result="Нет доступной атаки";return;}
        effects.DefaultStrike(motor);
        if(lowAttack)
        {
            var target=PreviewTarget;
            if(grip==GripPreview.Rifle || !effects.Aim(motor,target,.35f/(.25f*current.scale)))
            {arena.result="Цель вне досягаемости";return;}
            arena.motion.strikeTarget=target;
        }
        arena.result="";
        arena.Attack();
    }

    void Catalogue(float height)
    {
        if(Key(new Rect(12,44,106,25),imported?"Из истории":bases[index])){index=(index+1)%bases.Length;Reset();}
        if(Key(new Rect(124,44,116,25),"Новая основа"))Reset();
        Text(new Rect(13,73,55,23),"Семя");
        seed=GUI.TextField(new Rect(65,73,75,23),seed,10);
        Text(new Rect(149,73,22,23),"ID");
        subject=GUI.TextField(new Rect(171,73,69,23),subject,9);
        Text(new Rect(13,101,64,23),"H  "+h,14,gold);
        h=Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(71,108,167,18),h,0,100));
        if(Key(new Rect(12,133,228,25),group==-1?"Все группы":GrowthCatalog.groups[group]))
        {group=(group+2)%(GrowthCatalog.groups.Length+1)-1;scroll=Vector2.zero;}
        query=GUI.TextField(new Rect(12,164,159,24),query);
        if(Key(new Rect(176,164,64,24),compatible?"Можно":"Все",compatible))compatible=!compatible;
        var a=GrowthCatalog.all;
        var ids=new List<int>();
        for(int i=0;i<a.Length;i++)
            if((group<0 || a[i].group==GrowthCatalog.groups[group]) &&
                (!compatible || a[i].Allowed(current.human,h) && GrowthRun.HasTarget(current,a[i],part,h) &&
                    (error!=(int)GrowthError.Substitute || GrowthRun.CanSubstitute(a[i].id))) &&
                (a[i].title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                a[i].id.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))ids.Add(i);
        scroll=GUI.BeginScrollView(new Rect(8,195,240,height-332),scroll,new Rect(0,0,219,ids.Count*27));
        int row=0;
        foreach(int i in ids)
        {
            var r=a[i];
            if(Key(new Rect(1,row++*27,218,25),(!r.Allowed(current.human,h)?"× ":"")+r.title,i==pick))pick=i;
        }
        GUI.EndScrollView();
        Text(new Rect(13,height-133,232,24),a[pick].title+"  −"+a[pick].cost,13,gold);
        if(Key(new Rect(12,height-104,228,24),"Ошибка · "+(error<0?"по H":GrowthCatalog.errors[error])))
            error=(error+2)%(GrowthCatalog.errors.Length+1)-1;
        if(Key(new Rect(12,height-74,228,30),"Подать сигнал",true))Fire(false);
        if(Key(new Rect(12,height-39,228,26),"Случайный импульс"))Fire(true);
    }

    public void Draw(Rect area)
    {
        if(!source)Reset();
        var old=GUI.matrix;
        float scale=Mathf.Min(1,area.width/1000f,area.height/(physics?715f:635f));
        if(scale<=0)return;
        GUI.BeginGroup(area);
        GUIUtility.ScaleAroundPivot(new Vector2(scale,scale),Vector2.zero);
        float w=area.width/scale,height=area.height/scale;
        Fill(new Rect(0,0,w,height),new Color(.039f,.063f,.075f));
        Fill(new Rect(0,0,254,height),panel);
        Fill(new Rect(w-260,0,260,height),panel);
        if(physics)
        {
            if(Key(new Rect(10,9,80,25),"Балансер",!catalogue))catalogue=false;
            if(Key(new Rect(94,9,76,25),"Мутации",catalogue))catalogue=true;
        }
        else Text(new Rect(14,7,145,30),"ПОЛИГОН",17,accent);
        if(Key(physics?new Rect(174,9,68,25):new Rect(130,9,110,25),"Журнал",browsing))
        {
            browsing=!browsing;
            if(browsing)
            {
                archive=null;selectedRecord=0;archiveList=archiveEvents=Vector2.zero;
                try{archive=GrowthArchive.Read(GrowthArchive.PathName);}
                catch(System.IO.FileNotFoundException){archiveMessage="Нет сохранённого забега с мутациями";}
                catch(Exception ex){archiveMessage=ex.Message;}
            }
        }
        if(physics && !catalogue)Balancer();
        else Catalogue(height);
        float x=w-247;
        string size=current.SizeFactor>1?$"   ×{current.SizeFactor:G4}":"";
        Text(new Rect(x,8,232,27),"АНАТОМИЯ   /   "+current.nodes.Count+size,15,accent);
        if(Key(new Rect(x,42,232,24),"Обычные веса зоны",part==0))part=0;
        float listHeight=height-540;
        partsScroll=GUI.BeginScrollView(new Rect(x,72,235,listHeight),partsScroll,new Rect(0,0,210,current.nodes.Count*25));
        int row=0;
        foreach(var n in current.nodes.Values)
            if(Key(new Rect(0,25*row++,210,24),$"{n.id}  {n.title}"+(n.present?"":" ×"),n.id==part))part=n.id;
        GUI.EndScrollView();
        float y=height-462;
        void Line(string message,Color? tint=null){Text(new Rect(x,y,238,21),message,12,tint);y+=21;}
        int selected=part!=0?part:signal?.part??0;
        if(current.nodes.TryGetValue(selected,out var node))
        {
            Line($"#{node.id}  {node.title}  ←  {node.parent}",gold);
            Line($"Размер {node.bounds.size*current.SizeFactor:F2}");
            Line($"Контроль {node.control:P0}  •  рана {node.injury:P0}");
            Line(!node.mature?"Ветвь ещё не сформирована":node.capacity>0?$"Запас {node.fill:F1} / {node.capacity:F1}":$"Сила ×{node.force:0.00}  •  броня {node.armor:P0}");
        }
        else{Line("Выберите участок модели",gold);y+=63;}
        if(Key(new Rect(x,y,110,24),"Ранить") && node!=null && pending==null)
        {
            var b=current.Copy();b.nodes[selected].injury=Mathf.Min(1,node.injury+.35f);
            Edit(b,selected);
        }
        if(Key(new Rect(x+115,y,115,24),"Отделить") && node!=null && pending==null)
        {var b=current.Copy();b.detached=GrowthRun.Branch(b,selected);b.Sever(selected);Edit(b,selected);}
        y+=31;
        Line($"Запечено опор {motor.supports}   •   угол {motor.angle:0.#}°",accent);
        Line($"Высота {motor.Height:0.0} кл.   •   запас {motor.margin:0.00} кл.");
        Line($"Хват #{motor.hand}   •   контроль {motor.gripQuality:P0}");
        Line(motor.reason);
        if(physics && motor.weakBone!=0)
        {
            Line($"Нагрузка на кость #{motor.weakBone}   {motor.loadRatio:P0}",gold);
            if(!float.IsInfinity(motor.fractureSpeed))
                Line($"Порог перелома   {motor.fractureSpeed:F1} м/с",gold);
        }
        Line(physics?$"{motor.Gait}   •   под весом {arena.motion.Loaded} из {motor.supports}":
            $"Блоков {current.blocks.Count}   •   прыжок ×{effects.jump:0.00}");
        Line($"Масса ×{effects.mass:F2}   •   скорость ×{effects.Speed*motor.MoveFactor:F2}",accent);
        Line($"Удар ×{effects.power:F2}   •   период ×{effects.period:F2}",accent);
        if(Key(new Rect(x,y,112,25),"Движение",physics) && pending==null)
        {
            physics=!physics;play=false;
            if(physics)
            {
                catalogue=browsing=settings=false;
                StopScene();
                if(showRoles && layer==0)layer=10;
                current=current.Copy();arena.Reset();Reassess();if(yaw==164)yaw=120;
            }
            else UpdateEffects();
        }
        if(Key(new Rect(x+116,y,114,25),"Освоить 10 с"))
        {
            current=current.Copy();
            if(physics)arena.motion.FollowCopy(current);
            Reassess();
            motor.Practice(current,10);Reassess();
        }
        y+=33;
        Line(signal==null?"Событие не выбрано":$"H {signal.before} → {signal.after}   •   {GrowthCatalog.errors[(int)signal.error]}",gold);
        string fusion=signal?.recipe switch
        {
            "GroundSpur" or "Root"=>"Земля · шипы под ногами цели",
            "WallHook" or "Sucker"=>"Стена · гарпун притягивает цель",
            "Mycelium"=>"Земля и стены · шипы и гарпун",
            "ToolGraft"=>"Кисть · прирастает орудие в руке",
            _=>null
        };
        if(fusion!=null && y+21<=height-64)Line(fusion,accent);
        foreach(var line in after.log)if(y+21<=height-64)Line(line);
        if(after.conflict!=null && y+21<=height-64)Line(after.conflict,gold);
        if(Key(new Rect(x,height-63,230,25),series?.task?.IsCompleted==false?"Остановить серию":"Прогон 300 опытов"))
        {
            if(series?.task?.IsCompleted==false)series.cancel=true;
            else{
                var dog=AnimalModel.Create(Species.Dog);
                var human=ResidentModel.Create(ResidentLook.Generate(Seed,Actor,ResidentLook.Build.М2,55));
                tissues.Apply(human.library,true);tissues.Apply(dog.library,false);
                series=new GrowthSeries();series.Start(new GrowthBody(human),new GrowthBody(dog,false),Seed,300);
                ResidentModel.Release(human);ResidentModel.Release(dog);
            }
        }
        Text(new Rect(x,height-38,238,26),series==null?"Отчёты в Logs / Growth":series.task.IsFaulted?"Ошибка записи":$"{series.completed}/{series.total}  отказ {series.denied}  сбои {series.failed}",13,accent);

        if(browsing)Journal(w-514,height);
        else if(settings)Options(w-514,height);
        else DrawCenter(w-514,height,selected);
        GUI.matrix=old;GUI.EndGroup();
    }

    void Journal(float width,float height)
    {
        float x=274,w=width-36;
        Text(new Rect(x,18,w-100,26),"ПОСЛЕДНИЙ ЗАБЕГ   "+archive?.date,15,accent);
        if(Key(new Rect(x+w-96,17,96,26),"К модели"))browsing=false;
        if(archive==null){Text(new Rect(x,60,w,32),archiveMessage,13,gold);return;}
        int count=archive.records.Count;
        float top=height*.4f;
        archiveList=GUI.BeginScrollView(new Rect(x,53,w,top-59),archiveList,new Rect(0,0,w-20,28*count));
        int begin=Mathf.Max(0,(int)archiveList.y/28);
        for(int i=begin;i<Math.Min(count,begin+(int)(top/28)+1);i++)
        {
            var a=archive.records[i];
            string state=a.retired?"архив":a.dead?"погиб":"жив";
            if(Key(new Rect(0,i*28,w-23,26),$"#{a.id}  {a.name}   •   G{a.generation}   •   H {a.humanity}   •   {state}",selectedRecord==i))
            {selectedRecord=i;archiveEvents=Vector2.zero;}
        }
        GUI.EndScrollView();
        var entry=archive.records[selectedRecord];
        Text(new Rect(x,top,w,27),$"#{entry.id}   •   родитель #{entry.parent}   •   семя {archive.seed}",14,gold);
        int requested=-2;
        if(Key(new Rect(x,top+31,w,26),"Открыть последнее состояние"))requested=-1;
        float y=top+65;
        archiveEvents=GUI.BeginScrollView(new Rect(x,y,w,height-y-12),archiveEvents,
            new Rect(0,0,w-20,29*entry.history.Length+25*entry.notes.Length));
        y=0;
        for(int i=0;i<entry.history.Length;i++)
        {
            var e=entry.history[i];
            if(Key(new Rect(0,y,w-23,26),$"Цикл {e.cycle}    {e.Rule.title}    H {e.before} → {e.after}    •    повтор"))requested=i;
            y+=29;
        }
        foreach(var note in entry.notes){Text(new Rect(2,y,w-22,23),note,12);y+=25;}
        GUI.EndScrollView();
        if(requested==-2)return;
        BlockModel model=null;
        try
        {
            model=entry.species==Species.Human?ResidentModel.Create(entry.look,entry.Morph):AnimalModel.Create(entry.species);
            tissues.Apply(model.library,entry.species==Species.Human);
            var b=entry.Build(model,requested,out var ev);
            seed=archive.seed.ToString();subject=entry.id.ToString();
            Import(model,b,requested<0?entry.humanity:ev.before,requested<0?null:ev);
            model=null;settings=browsing=false;
        }
        catch(Exception ex){archiveMessage=ex.Message;archive=null;}
        finally{ResidentModel.Release(model);}
    }

    void Split()
    {
        if(family.Count==0)family.Add((current,h,generation,item));
        family[member]=(current,h,generation,item);
        int start=wholeFamily?0:member,stop=wholeFamily?family.Count:member+1;
        for(int i=start;i<stop;i++)
        {
            if(family.Count>=16){info="Предел стенда · 16 ветвей";break;}
            var old=family[i];
            var left=old.body.Copy();var right=old.body.Copy();
            VillagePopulation.Inherit(left,-1);VillagePopulation.Inherit(right,1);
            int nextH=i==member?h:Math.Max(0,old.h-25);
            family[i]=(left,nextH,old.generation+1,false);
            family.Add((right,nextH,old.generation+1,old.item));
            if(i==member)timeline[position]=(after,h,signal,left,right);
        }
        var child=family[member];
        if(timeline[position].child==null)
        {
            timeline[position]=(after,h,signal,child.body,null);
            info="Предел стенда · 16 ветвей";
        }
        generation=child.generation;item=child.item;
        Show(child.body);step=after.tick;
        if(timeline[position].sibling==null)return;
        info=$"Митоз  •  {family.Count} ветвей   •   предметов {family.FindAll(b=>b.item).Count}";
    }

    void NextMember()
    {
        if(pending!=null || family.Count==0)return;
        family[member]=(current,h,generation,item);
        member=(member+1)%family.Count;
        var child=family[member];
        generation=child.generation;item=child.item;h=child.h;
        physics=play=false;signal=null;before=current;after=child.body;
        Save(after,null);info="Выбрана ветвь "+(member+1);
    }

    void Options(float width,float height)
    {
        float x=274,w=width-40,y=17;
        Text(new Rect(x,y,w-242,29),chances?"ШАНСЫ РОСТА":"УСЛОВИЯ ОПЫТА",16,accent);
        if(Key(new Rect(x+w-237,y,134,26),chances?"Условия":"Шансы роста",chances))chances=!chances;
        if(Key(new Rect(x+w-97,y,97,27),"К модели"))settings=false;
        y+=40;
        if(chances)
        {
            void Percent(string name,ref int value)
            {
                Text(new Rect(x,y,234,24),name+"   "+value+"%",13);
                value=Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(x+238,y+7,w-244,20),value,0,100));
                y+=28;
            }
            void Section(string label){Text(new Rect(x,y,w,24),label,13,accent);y+=26;}
            Section("СЛУЧАЙНЫЙ ИМПУЛЬС   •   сначала проверка тела");
            Percent("Если мало опор",ref tuning.support);
            Percent("Если не хватает хвата",ref tuning.grip);
            Percent("Контроль при компенсации",ref tuning.coordination);
            Percent("Развить сочетание",ref tuning.combo);
            Percent("Шанс митоза",ref tuning.division);
            Section("ОШИБКА ПО H   •   после вычета цены");
            Percent("При H = 100",ref tuning.highH);
            Percent("При H = 0",ref tuning.lowH);
            Section("ПРИ ОШИБКЕ   •   только для совместимых программ");
            Percent("Сначала подмена ткани",ref tuning.substitution);
            Percent("Иначе смещение",ref tuning.position);
            Section("ФОРМА   •   в том числе при ручном выборе");
            Percent("Подгонка по размеру",ref tuning.fit);
            Percent("Нога от бедра",ref tuning.thigh);
            Text(new Rect(x,y,w,25),$"Сейчас опор {motor.supports}    •    хват {motor.gripQuality:P0}    •    вторая кисть {motor.supportQuality:P0}",13,gold);
            y+=28;
            if(Key(new Rect(x,y,w*.55f,26),"Вернуть исходные шансы"))tuning=new GrowthTuning();
            if(Key(new Rect(x+w*.57f,y,w*.43f,26),"Случайный импульс") && pending==null)
            {settings=false;Fire(true);}
            y+=31;
            Text(new Rect(x,y,w,22),"Только этот полигон. Для броска выберите «Ошибка · по H».",12);
            return;
        }
        if(Key(new Rect(x,y,w*.55f,26),"Направление · "+directions[direction]))direction=(direction+1)%directions.Length;
        if(Key(new Rect(x+w*.57f,y,w*.43f,26),"Сброс условий"))
        {direction=angle=length=offsetX=offsetY=anchor=digits=0;inheritDigits=false;branches=1;control=-1;error=-1;}
        y+=36;
        void Slider(string name,ref int value,int min,int max)
        {
            Text(new Rect(x,y,190,24),name+"   "+(value<0 && min==-1 || value==0 && min==0?"авто":value.ToString()));
            value=Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(x+195,y+7,w-199,20),value,min,max));
            y+=28;
        }
        Slider("Угол, °",ref angle,-90,90);
        Slider("Длина, 1/16",ref length,0,64);
        if(GrowthRun.CanBranch(GrowthCatalog.all[pick].id))Slider("Ветви",ref branches,1,3);
        else{Text(new Rect(x,y,w,22),"Число ветвей задано анатомией",12);y+=28;}
        Slider("Контроль, %",ref control,-1,100);
        Slider("Сдвиг X",ref offsetX,-30,30);
        Slider("Сдвиг Y",ref offsetY,-40,40);
        Slider("Крепление при утрате",ref anchor,0,Math.Max(14,current.next-1));
        if(Key(new Rect(x,y,w*.49f,24),"Пальцев   "+(digits==0?"авто":digits.ToString())))digits=(digits+1)%9;
        if(Key(new Rect(x+w*.51f,y,w*.49f,24),"Наследовать",inheritDigits))inheritDigits=!inheritDigits;
        y+=29;
        if(Key(new Rect(x,y,w*.54f,26),wholeFamily?"Делить все ветви":"Делить одну ветвь",wholeFamily))wholeFamily=!wholeFamily;
        if(Key(new Rect(x+w*.56f,y,w*.44f,26),"Митоз") && pending==null)
        {
            Start(GrowthEvent.Signal("Mitosis",Seed,Actor,NextCycle,h,0,GrowthError.None));
            settings=false;
        }
        y+=34;
        if(Key(new Rect(x,y,w*.54f,26),"Четыре ноги на спине") && pending==null && current.human)
        {
            var b=current;
            for(int i=0;i<4;i++)
            {
                var e=GrowthEvent.Signal("Leg",Seed,Actor,NextCycle,h,14,GrowthError.None);
                e.direction=2;e.control=100;e.offsetX=(i%2*2-1)*15;e.offsetY=(i/2*2-1)*19;
                var next=GrowthRun.Apply(b,e);
                if(next.tick==0){info=next.status;break;}
                b=next;h=e.after;
            }
            Edit(b);settings=false;yaw=73;
        }
        if(Key(new Rect(x+w*.56f,y,w*.44f,26),"Разрядить орган") && current.nodes.TryGetValue(part,out var organ))
        {
            var b=current.Copy();b.nodes[organ.id].fill=0;Edit(b);trial="Содержимое удалено";
        }
        y+=42;
        Text(new Rect(x,y,w,24),"ПРОБА ХВАТА И ДОСЯГАЕМОСТИ",14,accent);
        y+=30;
        Text(new Rect(x,y,195,23),$"Цель  {targetDistance*.3f:0.00} м");
        targetDistance=GUI.HorizontalSlider(new Rect(x+195,y+7,w-199,20),targetDistance,.2f,9);y+=32;
        if(Key(new Rect(x,y,w*.49f,26),"Дотянуться"))
            trial=motor.reach>=targetDistance?"Цель в пределах досягаемости":"До цели не хватает длины";
        if(Key(new Rect(x+w*.51f,y,w*.49f,26),rounds>0?"Спуск   •   "+rounds:"Перезарядить"))
        {
            if(!item)trial="Предмет у другой ветви";
            else if(GrowthWeaponTrial.Attempt(source,rifle,current,motor,rounds,out trial))rounds=rounds==0?2:rounds-1;
        }
        y+=34;
        Text(new Rect(x,y,w,24),trial,13,gold);y+=32;
        Text(new Rect(x,y,w,24),"Задано на стенде   •   ограничение 16 ветвей",12);y+=28;
        if(Key(new Rect(x,y,w*.43f,26),allPrograms?"Весь каталог":"Одна программа"))allPrograms=!allPrograms;
        if(Key(new Rect(x+w*.45f,y,w*.55f,26),"Матрица   × "+(allPrograms?300*GrowthCatalog.all.Length:300)) &&
            series?.task?.IsCompleted!=false)
        {
            var builds=GrowthSeries.Actors(Seed,tissues);
            var dog=AnimalModel.Create(Species.Dog);
            tissues.Apply(dog.library,false);
            series=new GrowthSeries();
            series.Start(builds[1],new GrowthBody(dog,false),Seed,allPrograms?300*GrowthCatalog.all.Length:300,
                builds,allPrograms?null:GrowthCatalog.all[pick]);
            ResidentModel.Release(dog);
        }
        if(series?.failure!=null && Key(new Rect(x,y+30,w,24),"Повторить первый сбой"))
        {
            var record=series.failure.Copy();
            index=record.recipe=="CrossHand"?6:series.failedBuild;
            Reset();h=record.before;
            if(record.Rule.kind==GrowthKind.Regrow){var b=current.Copy();b.Sever(13);Edit(b);}
            Start(record);settings=false;
        }
    }

    void Edit(GrowthBody b,int hit=0)
    {
        bool moving=physics && hit>0;
        var previous=motor;
        play=physics=false;signal=null;before=current;after=b;Save(b,null);info=b.status;
        if(!moving)return;
        physics=true;
        current=b.Copy();
        current.detached=b.detached;
        motor=previous;
        Reassess();
        arena.motion.FollowCopy(current);
        arena.Hit(source.rig,current,current.nodes[hit]);
    }
    void DrawScene(float x,float w,float height)
    {
        var area=new Rect(x,52,w,height-144);
        Fill(area,new Color(.074f,.082f,.094f));
        Text(new Rect(x+6,10,w-124,30),scene.split?scene.DivisionLabel:scene.giant?
            $"ГИГАНТИЗМ   /   ×{before.SizeFactor:G4} → ×{after.SizeFactor:G4}":
            scene.repair?"ЗАЖИВЛЕНИЕ":"ВОССТАНОВЛЕНИЕ КОНЕЧНОСТИ",15,accent);
        if(Key(new Rect(x+w-116,10,110,27),"К модели")){StopScene();return;}
        if(!frames.Complete)
        {
            Text(new Rect(x+16,area.center.y-16,w-32,32),"Подготовка тканей…",15,gold);
            return;
        }
        if(Event.current.type==EventType.Repaint)
        {
            var pair=timeline[position];
            int width=(int)area.width,size=(int)area.height;
            var texture=scene.split && scene.time>=GrowthScene.Separate?
                performer.Twins(twin,width,size,frames,pair.child,pair.sibling,scene):
                performer.Portrait(width,size,frames,after,scene);
            if(texture)GUI.DrawTexture(area,texture);
        }
        float y=height-78;
        float t=GUI.HorizontalSlider(new Rect(x+4,y,w-8,20),scene.time,sceneStart,scene.Duration);
        if(!Mathf.Approximately(t,scene.time)){paused=true;scene.Sample(t);}
        if(Key(new Rect(x,y+28,110,26),"С начала")){paused=false;scene.Sample(sceneStart);}
        if(Key(new Rect(x+116,y+28,118,26),paused?"Продолжить":"Пауза"))paused=!paused;
        Text(new Rect(x+248,y+28,w-250,26),$"{scene.time-sceneStart:F2} / {scene.Duration-sceneStart:F2} с",14,gold);
    }

    void DrawCenter(float width,float height,int selected)
    {
        float x=262,w=width-16;
        if(scene!=null){DrawScene(x,w,height);return;}
        if(Key(new Rect(x,10,120,26),GrowthView.layers[layer]))layer=(layer+1)%GrowthView.layers.Length;
        if(Key(new Rect(x+126,10,82,26),"Сравнить",compare))compare=!compare;
        if(Key(new Rect(x+214,10,70,26),"Фас")){yaw=180;pitch=0;pan=Vector2.zero;zoom=1;}
        if(Key(new Rect(x+290,10,65,26),"Бок")){yaw=90;pitch=0;}
        if(Key(new Rect(x+361,10,68,26),"Сверху"))pitch=90;
        if(Key(new Rect(x+w-37,10,37,26),"•••"))settings=true;
        if(layer>=6 && layer<=8)
            plane=Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(x+6,47,w-12,18),plane,layer==7?0:-100,layer==7?256:100));
        else if(physics)
        {
            if(Key(new Rect(x,41,151,23),GrowthArena.names[arena.room]))arena.Cycle();
            if(Key(new Rect(x+158,41,125,23),arena.walking?"Остановиться":"Идти к метке"))
            {arena.walking=!arena.walking;arena.result="";}
            if(Key(new Rect(x+290,41,112,23),"В начало"))arena.Reset();
        }
        else if(CanShowScene)
        {
            if(Key(new Rect(x+2,40,152,23),"Повторить сцену")){BeginScene();return;}
        }
        else Text(new Rect(x+5,40,w,22),"ЛКМ  выбор    Shift + ЛКМ  выстрел    ПКМ  вращение    СКМ  сдвиг",12);
        var rect=new Rect(x,66,w,height-192);
        var e=Event.current;
        if(rect.Contains(e.mousePosition))
        {
            if(e.type==EventType.ScrollWheel){zoom=Mathf.Clamp(zoom-e.delta.y*.07f,.4f,6);e.Use();}
            if(e.type==EventType.MouseDrag && e.button==1)
            {yaw+=e.delta.x;pitch=Mathf.Clamp(pitch+e.delta.y,-90,90);e.Use();}
            if(e.type==EventType.MouseDrag && e.button==2)
            {pan+=new Vector2(e.delta.x/w,e.delta.y/rect.height);e.Use();}
        }
        var rot=Quaternion.Euler(pitch,yaw,0);
        bool detached=current.detached!=null && !compare && !physics;
        var sibling=!physics && step==after.tick?timeline[position].sibling:null;
        var fullSize=!physics && pending==null && signal?.recipe=="Giant" && !signal.divided?after:null;
        if(detached || compare || sibling!=null)
        {
            rect.width*=.5f;
            reference.Draw(rect,source,detached?current.detached:compare?before:sibling,rot,zoom,pan,layer,plane,selected,
                fullSize:compare?fullSize:null);
            if(detached)Text(new Rect(rect.x+8,rect.y+4,rect.width-16,24),"Отделившаяся ткань",13,gold);
            rect.x+=rect.width;
        }
        if(family.Count>0 && Key(new Rect(rect.x+5,rect.y+4,Mathf.Min(rect.width-10,230),23),
            $"Ветвь {member+1}/{family.Count}   •   G{generation}"+(item?"   •   предмет":"")))NextMember();
        bool shot=e.shift && e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition);
        arena.previewTarget=physics && lowAttack?arena.motion.strikeTarget??PreviewTarget:null;
        int hit=view.Draw(rect,source,current,rot,zoom,pan,layer,plane,selected,motor,physics?arena:null,fullSize);
        if(hit>0)part=hit;
        if(shot && pending==null)
        {
            if(hit==0)info="Пробный выстрел   •   промах";
            else
            {
                var shotBody=current.Copy();var n=shotBody.nodes[hit];
                float armor=n.kind is GrowthKind.Armor or GrowthKind.Plate?n.armor:0;
                float loss=.45f*(1-Mathf.Clamp01(armor*(1-n.injury)));
                n.injury=Mathf.Clamp01(n.injury+loss);
                if(n.injury>=1 && (n.hand || n.foot || n.id>=32))
                {
                    shotBody.detached=GrowthRun.Branch(shotBody,hit);
                    shotBody.Sever(hit);
                }
                shotBody.status=$"Пробный выстрел   •   #{hit}   {n.title}   +{loss:P0}";
                Edit(shotBody,hit);
            }
        }
        float y=height-117;
        if(physics)
        {
            float cell=w/4;
            Text(new Rect(x,y,w,24),string.IsNullOrEmpty(arena.result)?"Движение   •   "+GrowthArena.names[arena.room]:arena.result,14,gold);
            y+=28;
            if(Key(new Rect(x,y,cell-4,24),arena.paused?"Продолжить":"Пауза",arena.paused))arena.paused=!arena.paused;
            if(Key(new Rect(x+cell,y,cell-4,24),"+1 кадр")){arena.paused=true;AdvanceMotion(1/60f);}
            if(Key(new Rect(x+2*cell,y,cell-4,24),arena.rate==1?"Темп ×1":"Темп ×0,25",arena.rate!=1))
                arena.rate=arena.rate==1?.25f:1;
            if(Key(new Rect(x+3*cell,y,cell-4,24),"Опоры",layer==10))layer=layer==10?0:10;
            y+=29;
            if(Key(new Rect(x,y,cell-4,24),arena.run?"Бег":"Шаг",arena.run))arena.run=!arena.run;
            if(Key(new Rect(x+cell,y,cell-4,24),"Поворот 90°"))arena.Pivot();
            if(Key(new Rect(x+2*cell,y,cell-4,24),"Выпад"))PreviewAttack();
            if(Key(new Rect(x+3*cell,y,cell-4,24),"К росту")){physics=false;UpdateEffects();}
            string action=motor.attacker>0?$"удар #{motor.attacker}":"нет удара";
            Text(new Rect(x,y+27,w,24),$"Под нагрузкой {arena.motion.Loaded}/{motor.supports}   •   {action}   •   {arena.input.time:0.00} с",12,accent);
            return;
        }
        Text(new Rect(x,y,w,24),info,14,gold);
        Text(new Rect(x,y+26,134,25),$"Такт {step} / {after.tick}",13,accent);
        float t=GUI.HorizontalSlider(new Rect(x+133,y+34,w-141,18),step,0,Math.Max(1,after.tick));
        if(Mathf.RoundToInt(t)!=step){play=false;At(Mathf.RoundToInt(t));}
        y+=55;
        float b=w/6;
        if(Key(new Rect(x,y,b-4,24),"С начала")){play=false;At(0);}
        if(Key(new Rect(x+b,y,b-4,24),"−1")){play=false;At(step-1);}
        if(Key(new Rect(x+2*b,y,b-4,24),play?"Пауза":"Рост",play) && signal!=null)
        {if(step==after.tick)At(0);play=!play;physics=false;}
        if(Key(new Rect(x+3*b,y,b-4,24),"+1")){play=false;At(step+1);}
        if(Key(new Rect(x+4*b,y,b-4,24),"+5")){play=false;At(step+5);}
        if(Key(new Rect(x+5*b,y,b-4,24),"До конца"))At(after.tick);
        y+=29;
        if(Key(new Rect(x,y,b-4,24),"Назад"))Seek(position-1);
        if(Key(new Rect(x+b,y,b-4,24),"Вперёд"))Seek(position+1);
        Text(new Rect(x+b*2+4,y,b*4-4,24),$"{position+1} / {timeline.Count}   •   "+(signal?.Rule.title??"Состояние тела"));
    }
}
